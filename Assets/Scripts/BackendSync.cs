using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

/// <summary>
/// Offline-first session recorder and telemetry client.
///
/// Training starts and ends from the main menu. Each drill opens its own
/// attempt within that training session and records a result at debrief.
///
/// Every request is written to a local queue before transmission, so start / event / complete
/// payloads replay in order when the backend becomes reachable again.
/// </summary>
public class BackendSync : MonoBehaviour
{
    public static BackendSync Instance;
    public const string ProductionBackendUrl = "https://coal-mine-training.vercel.app";

    [Header("Backend Settings")]
    [Tooltip("Fallback URL if CMVR_BackendUrl is not set in the Main Menu Server Config.")]
    public string backendUrl = ProductionBackendUrl;

    [SerializeField] private int requestTimeoutSeconds = 8;
    [SerializeField] private int eventBatchSize = 8;
    [SerializeField] private float phoneHomeSeconds = 25f;

    [Header("Session")]
    [Tooltip("Fallback trainee id. The live value is read from PlayerPrefs CMVR_TraineeId.")]
    public string traineeId = "EMP-1042";

    private const string PrefTraineeId = "CMVR_TraineeId";
    private const string PrefBackendUrl = "CMVR_BackendUrl";
    private const string PrefActiveSession = "CMVR_ActiveSessionState";

    private string queueFilePath;
    private string historyFilePath;
    private string auditFilePath;

    private bool isFlushingQueue;
    private float nextHousekeeping;
    private int eventCounter;

    private readonly List<string> pendingQueueLines = new List<string>();
    private readonly List<SessionEvent> pendingEvents = new List<SessionEvent>();

    // ------------------------------------------------------------------
    //  Payload types
    // ------------------------------------------------------------------
    [Serializable]
    public class SessionStartPayload
    {
        public string sessionId;
        public string trainingSessionId;
        public string traineeId;
        public string mode;
        public string scenario;
        public string scenarioTitle;
        public string deviceModel;
        public string deviceOs;
        public string appVersion;
        public string controlMode;
        public string startedAt;
    }

    [Serializable]
    public class SessionEvent
    {
        public string eventId;
        public string at;
        public float elapsedSeconds;
        public string phase;
        public string type;
        public string severity;
        public string title;
        public string detail;
        public int points;
    }

    [Serializable]
    public class SessionEventsPayload
    {
        public List<SessionEvent> events = new List<SessionEvent>();
    }

    [Serializable]
    public class SessionCompetency
    {
        public string code;
        public string title;
        public bool correct;
        public float points;
        public float maxPoints;
        public string note;
    }

    [Serializable]
    public class SessionCompletePayload
    {
        public string sessionId;
        public string traineeId;
        public string mode;
        public string scenario;
        public string scenarioTitle;
        public string status;
        public int score;
        public int totalAnswered;
        public float percentage;
        public float passMark;
        public bool passed;
        public string startedAt;
        public string completedAt;
        public float durationSeconds;
        public int errorCount;
        public string outcomeSummary;
        public List<SessionCompetency> competencies = new List<SessionCompetency>();
        public List<SessionEvent> events = new List<SessionEvent>();
    }

    [Serializable]
    private class QueueEntry
    {
        public string method;
        public string path;
        public string body;
    }

    [Serializable]
    private class ActiveSessionState
    {
        public string sessionId;
        public string trainingSessionId;
        public string scenario;
        public string scenarioTitle;
        public string mode;
        public string controlMode;
        public string startedAt;
        public bool ended;
    }

    [Serializable]
    public class TraineeProfile
    {
        public string id;
        public string name;
    }

    [Serializable]
    private class TraineeRoster
    {
        public List<TraineeProfile> profiles = new List<TraineeProfile>();
    }

    [Serializable]
    private class TrainingSession
    {
        public string sessionId;
        public string traineeId;
        public string traineeName;
        public string startedAt;
        public string completedAt;
        public int completedRuns;
        public int abandonedRuns;
    }

    private const string TrainingPref = "CMVR_TrainingSession";
    private const string RosterPref = "CMVR_TraineeRoster";
    private TrainingSession training;
    private string attemptTrainingId;

    public bool HasTraining => training != null && string.IsNullOrEmpty(training.completedAt);
    public bool NeedsTrainingResume { get; private set; }
    public void ResumeTraining() { NeedsTrainingResume = false; }
    public string TrainingId => training?.sessionId;
    public string TrainingTrainee => training?.traineeName + " · " + training?.traineeId;
    public TimeSpan TrainingElapsed
    {
        get
        {
            if (!HasTraining || !DateTime.TryParse(training.startedAt, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime start))
                return TimeSpan.Zero;
            return TimeSpan.FromSeconds(Math.Max(0, (DateTime.UtcNow - start).TotalSeconds));
        }
    }

    public int CompletedRuns => training?.completedRuns ?? 0;
    public int AbandonedRuns => training?.abandonedRuns ?? 0;

    public static List<TraineeProfile> GetTrainees()
    {
        return (JsonUtility.FromJson<TraineeRoster>(PlayerPrefs.GetString(RosterPref, "{}"))
                ?? new TraineeRoster()).profiles ?? new List<TraineeProfile>();
    }

    public void StartTraining(TraineeProfile profile)
    {
        if (HasTraining) return;
        if (HasActiveSession) AbandonSession("A new training session replaced an unfinished drill.");

        List<TraineeProfile> profiles = GetTrainees();
        if (!profiles.Exists(item => item.id == profile.id))
        {
            profiles.Add(profile);
            PlayerPrefs.SetString(RosterPref, JsonUtility.ToJson(new TraineeRoster { profiles = profiles }));
        }

        training = new TrainingSession
        {
            sessionId = "CMVR-TRAINING-" + Guid.NewGuid().ToString("N"),
            traineeId = profile.id,
            traineeName = profile.name,
            startedAt = IsoNow()
        };
        PlayerPrefs.SetString(PrefTraineeId, profile.id);
        PersistTraining();
        QueueTraining();
    }

    public void FinishTraining()
    {
        if (!HasTraining) return;
        if (HasActiveSession && attemptTrainingId == TrainingId)
            AbandonSession("Training ended with an unfinished drill.");
        NeedsTrainingResume = false;
        training.completedAt = IsoNow();
        PersistTraining();
        QueueTraining();
    }

    private void PersistTraining()
    {
        PlayerPrefs.SetString(TrainingPref, JsonUtility.ToJson(training));
        PlayerPrefs.Save();
    }

    private void QueueTraining()
    {
        // Only the employee ID is sent to the dashboard API. The name stays on the device.
        var payload = new TrainingSession
        {
            sessionId = training.sessionId,
            traineeId = training.traineeId,
            startedAt = training.startedAt,
            completedAt = training.completedAt
        };
        Enqueue("POST", "/api/training-sessions", JsonUtility.ToJson(payload));
    }

    private void RecordRunResult(bool completed)
    {
        if (!HasTraining || attemptTrainingId != TrainingId) return;
        if (completed) training.completedRuns++;
        else training.abandonedRuns++;
        PersistTraining();
    }

    private string CurrentTraineeId()
    {
        return HasTraining ? training.traineeId :
            PlayerPrefs.GetString(PrefTraineeId, string.IsNullOrEmpty(traineeId) ? "EMP-1042" : traineeId);
    }

    // ------------------------------------------------------------------
    //  Public accessors
    // ------------------------------------------------------------------
    public string ActiveSessionId { get; private set; }
    public string ActiveScenario { get; private set; }
    public string ActiveScenarioTitle { get; private set; }
    public string ActiveMode { get; private set; }
    public string ActiveControlMode { get; private set; }
    public string LastCompletedSessionId { get; private set; }

    public bool HasActiveSession
    {
        get { return !string.IsNullOrEmpty(ActiveSessionId) && !sessionEnded; }
    }

    private bool sessionEnded;
    private DateTime sessionStartedUtc;

    // ------------------------------------------------------------------
    //  Lifecycle
    // ------------------------------------------------------------------
    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);

            queueFilePath = Path.Combine(Application.persistentDataPath, "offline_queue.jsonl");
            historyFilePath = Path.Combine(Application.persistentDataPath, "offline_scores.json");
            auditFilePath = Path.Combine(Application.persistentDataPath, "session_audit.jsonl");

            LoadQueueFile();
            training = JsonUtility.FromJson<TrainingSession>(PlayerPrefs.GetString(TrainingPref, "{}"));
            if (string.IsNullOrEmpty(training?.sessionId)) training = null;
            NeedsTrainingResume = HasTraining;
            RestoreActiveSession();
            if (training != null) QueueTraining();
            if (HasTraining && HasActiveSession && attemptTrainingId == TrainingId)
                AbandonSession("The app closed before this drill finished.");
            StartCoroutine(FlushQueue());
        }
        else
        {
            Destroy(gameObject);
        }
    }

    /// <summary>
    /// Guarantees a live BackendSync in every scene (the VR scene has one serialised, but
    /// ARMode and BlastingMode can be launched directly from the menu without ever loading VR).
    /// </summary>
    public static BackendSync EnsureInstance()
    {
        if (Instance != null) return Instance;

        GameObject existing = GameObject.Find("BackendSync");
        if (existing == null) existing = new GameObject("BackendSync");

        BackendSync sync = existing.GetComponent<BackendSync>();
        if (sync == null) sync = existing.AddComponent<BackendSync>();
        return sync;
    }

    void Update()
    {
        if (Time.unscaledTime < nextHousekeeping) return;
        nextHousekeeping = Time.unscaledTime + phoneHomeSeconds;

        if (pendingEvents.Count > 0) FlushPendingEvents();
        else if (!isFlushingQueue && pendingQueueLines.Count > 0) StartCoroutine(FlushQueue());
    }

    void OnApplicationPause(bool paused)
    {
        if (!paused) return;
        if (pendingEvents.Count > 0) FlushPendingEvents();
        if (!isFlushingQueue && pendingQueueLines.Count > 0) StartCoroutine(FlushQueue());
    }

    void OnApplicationQuit()
    {
        if (pendingEvents.Count > 0) FlushPendingEvents();
    }

    // ------------------------------------------------------------------
    //  Session lifecycle
    // ------------------------------------------------------------------
    /// <summary>
    /// Starts a new recorded session. Returns the generated session id immediately; the start
    /// payload is queued locally and sent in the background.
    /// </summary>
    public string BeginSession(string scenario, string mode, string scenarioTitle, string controlMode = "", bool forceNew = false)
    {
        scenario = string.IsNullOrEmpty(scenario) ? "UNKNOWN" : scenario.Trim();
        mode = NormalizeMode(mode);
        scenarioTitle = string.IsNullOrEmpty(scenarioTitle) ? DefaultScenarioTitle(scenario) : scenarioTitle;

        if (!forceNew && HasActiveSession && ActiveScenario == scenario &&
            (DateTime.UtcNow - sessionStartedUtc).TotalHours < 6)
            return ActiveSessionId;

        if (HasActiveSession)
        {
            // A previous drill was still open (for example the app was force-closed).
            AbandonSession("A new training session replaced an unfinished session.", 0, 0, 0f);
        }

        ActiveSessionId = GenerateSessionId(scenario);
        attemptTrainingId = HasTraining ? TrainingId : null;
        ActiveScenario = scenario;
        ActiveScenarioTitle = scenarioTitle;
        ActiveMode = mode;
        ActiveControlMode = controlMode ?? string.Empty;
        sessionStartedUtc = DateTime.UtcNow;
        sessionEnded = false;
        LastCompletedSessionId = null;
        pendingEvents.Clear();

        PersistActiveSession();

        SessionStartPayload start = new SessionStartPayload
        {
            sessionId = ActiveSessionId,
            trainingSessionId = attemptTrainingId,
            traineeId = CurrentTraineeId(),
            mode = ActiveMode,
            scenario = ActiveScenario,
            scenarioTitle = ActiveScenarioTitle,
            deviceModel = string.IsNullOrEmpty(SystemInfo.deviceModel) ? "Unknown Device" : SystemInfo.deviceModel,
            deviceOs = SystemInfo.operatingSystem,
            appVersion = Application.version,
            controlMode = ActiveControlMode,
            startedAt = IsoNow()
        };

        string json = JsonUtility.ToJson(start);
        AppendAudit("start", json);
        Enqueue("POST", "/api/sessions/start", json);

        Debug.Log($"[BackendSync] Session started: {ActiveSessionId} | {ActiveScenario} | {ActiveMode}");
        return ActiveSessionId;
    }

    /// <summary>
    /// Reuses the session started by the main menu, or creates one when a scene is launched
    /// directly in the editor / a dev build.
    /// </summary>
    public string EnsureActiveSession(string scenario, string mode, string scenarioTitle, string controlMode = "")
    {
        if (HasActiveSession && ActiveScenario == scenario &&
            (DateTime.UtcNow - sessionStartedUtc).TotalHours < 6)
            return ActiveSessionId;

        return BeginSession(scenario, mode, scenarioTitle, controlMode, true);
    }

    /// <summary>
    /// Appends a telemetry event. Events are buffered and queued in small batches so a long
    /// session does not generate one HTTP request per interaction.
    /// </summary>
    public void LogEvent(string phase, string type, string title, string detail = "",
                         string severity = "info", int points = 0)
    {
        if (!HasActiveSession) return;

        eventCounter++;
        SessionEvent evt = new SessionEvent
        {
            eventId = "evt-" + DateTime.UtcNow.ToString("yyMMddHHmmss") + "-" + eventCounter.ToString("D4"),
            at = IsoNow(),
            elapsedSeconds = ElapsedSeconds(),
            phase = phase ?? string.Empty,
            type = string.IsNullOrEmpty(type) ? "event" : type,
            severity = string.IsNullOrEmpty(severity) ? "info" : severity,
            title = title ?? string.Empty,
            detail = detail ?? string.Empty,
            points = points
        };

        pendingEvents.Add(evt);
        AppendAudit("event", JsonUtility.ToJson(evt));

        if (pendingEvents.Count >= Mathf.Max(1, eventBatchSize)) FlushPendingEvents();
    }

    /// <summary>
    /// Completes the active session and queues the final payload.
    /// </summary>
    public string EndSession(int finalScore, int totalQuestions, float durationSeconds, float passMark,
                             bool passed, SessionCompetency[] competencies, string outcomeSummary = "",
                             int errorCount = 0)
    {
        if (!HasActiveSession) return ActiveSessionId;

        FlushPendingEvents();

        int total = Mathf.Max(0, totalQuestions);
        int score = Mathf.Max(0, finalScore);
        float pct = total > 0 ? (float)score / total * 100f : 0f;

        SessionCompletePayload payload = new SessionCompletePayload
        {
            sessionId = ActiveSessionId,
            traineeId = CurrentTraineeId(),
            mode = ActiveMode,
            scenario = ActiveScenario,
            scenarioTitle = ActiveScenarioTitle,
            status = "completed",
            score = score,
            totalAnswered = total,
            percentage = Mathf.Clamp(pct, 0f, 100f),
            passMark = passMark,
            passed = passed,
            startedAt = ToIso(sessionStartedUtc),
            completedAt = IsoNow(),
            durationSeconds = Mathf.Max(0f, durationSeconds),
            errorCount = Mathf.Max(0, errorCount),
            outcomeSummary = outcomeSummary ?? string.Empty,
            competencies = new List<SessionCompetency>(competencies ?? new SessionCompetency[0])
        };

        string json = JsonUtility.ToJson(payload);
        AppendAudit("complete", json);
        AppendHistory(json);
        Enqueue("POST", "/api/sessions/" + UnityWebRequest.EscapeURL(ActiveSessionId) + "/complete", json);

        LastCompletedSessionId = ActiveSessionId;
        sessionEnded = true;
        PersistActiveSession();
        RecordRunResult(true);

        Debug.Log($"[BackendSync] Session completed: {ActiveSessionId} | {score}/{total} | {(passed ? "PASS" : "FAIL")}");
        return ActiveSessionId;
    }

    /// <summary>
    /// Marks an early-exit session as abandoned. Partial telemetry is preserved.
    /// </summary>
    public void AbandonSession(string reason, int score = 0, int total = 0, float durationSeconds = 0f)
    {
        if (!HasActiveSession) return;

        FlushPendingEvents();

        SessionCompletePayload payload = new SessionCompletePayload
        {
            sessionId = ActiveSessionId,
            traineeId = CurrentTraineeId(),
            mode = ActiveMode,
            scenario = ActiveScenario,
            scenarioTitle = ActiveScenarioTitle,
            status = "abandoned",
            score = Mathf.Max(0, score),
            totalAnswered = Mathf.Max(0, total),
            percentage = total > 0 ? Mathf.Clamp((float)score / total * 100f, 0f, 100f) : 0f,
            passMark = 0.7f,
            passed = false,
            startedAt = ToIso(sessionStartedUtc),
            completedAt = IsoNow(),
            durationSeconds = Mathf.Max(0f, durationSeconds),
            errorCount = 0,
            outcomeSummary = string.IsNullOrEmpty(reason) ? "Session abandoned before completion." : reason
        };

        string json = JsonUtility.ToJson(payload);
        AppendAudit("abandon", json);
        Enqueue("POST", "/api/sessions/" + UnityWebRequest.EscapeURL(ActiveSessionId) + "/abandon", json);

        sessionEnded = true;
        PersistActiveSession();
        RecordRunResult(false);
        Debug.Log($"[BackendSync] Session abandoned: {ActiveSessionId} | {reason}");
    }

    // ------------------------------------------------------------------
    //  Backwards-compatible score API (older call sites / builds)
    // ------------------------------------------------------------------
    public void SaveAndSyncScore(int finalScore, int totalQuestions)
    {
        string scenario = DetectCurrentScenario();
        string mode = DetectCurrentMode();
        EnsureActiveSession(scenario, mode, DefaultScenarioTitle(scenario), GetControlMode());
        EndSession(finalScore, totalQuestions, ElapsedSeconds(), 0.7f, Percentage(finalScore, totalQuestions) >= 0.7f,
                   EmptyCompetencies(), "Score-only completion (legacy call site).");
    }

    public void SaveAndSyncScore(int finalScore, int totalQuestions, string modeOrScenario)
    {
        string scenario = DetectCurrentScenario();
        string mode = DetectCurrentMode();
        if (!string.IsNullOrEmpty(modeOrScenario))
        {
            if (modeOrScenario.Equals("AR", StringComparison.OrdinalIgnoreCase) ||
                modeOrScenario.Equals("VR", StringComparison.OrdinalIgnoreCase))
                mode = NormalizeMode(modeOrScenario);
            else
                scenario = modeOrScenario.Trim();
        }

        EnsureActiveSession(scenario, mode, DefaultScenarioTitle(scenario), GetControlMode());
        EndSession(finalScore, totalQuestions, ElapsedSeconds(), 0.7f, Percentage(finalScore, totalQuestions) >= 0.7f,
                   EmptyCompetencies(), "Score-only completion (legacy call site).");
    }

    /// <summary>Manual retry hook used by the Main Menu Server Config modal.</summary>
    public void TriggerManualSync()
    {
        if (pendingEvents.Count > 0) FlushPendingEvents();
        if (!isFlushingQueue) StartCoroutine(FlushQueue());
    }

    public string GetReportUrl(string sessionId)
    {
        string id = string.IsNullOrEmpty(sessionId) ? ActiveSessionId : sessionId;
        if (string.IsNullOrEmpty(id)) return string.Empty;
        return ResolveBaseUrl() + "/api/sessions/" + UnityWebRequest.EscapeURL(id) + "/report.pdf";
    }

    public string GetReportUrl()
    {
        return GetReportUrl(string.IsNullOrEmpty(LastCompletedSessionId) ? ActiveSessionId : LastCompletedSessionId);
    }

    // ------------------------------------------------------------------
    //  Queue / event batching
    // ------------------------------------------------------------------
    private void FlushPendingEvents()
    {
        if (!HasActiveSession || pendingEvents.Count == 0) return;

        SessionEventsPayload bundle = new SessionEventsPayload();
        bundle.events.AddRange(pendingEvents);
        string json = JsonUtility.ToJson(bundle);
        Enqueue("POST", "/api/sessions/" + UnityWebRequest.EscapeURL(ActiveSessionId) + "/events", json);
        pendingEvents.Clear();

        if (!isFlushingQueue) StartCoroutine(FlushQueue());
    }

    private void Enqueue(string method, string path, string body)
    {
        QueueEntry entry = new QueueEntry
        {
            method = string.IsNullOrEmpty(method) ? "POST" : method,
            path = path,
            body = body
        };

        string line = JsonUtility.ToJson(entry);
        pendingQueueLines.Add(line);

        try
        {
            File.AppendAllText(queueFilePath, line + "\n");
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[BackendSync] Could not persist offline queue: " + ex.Message);
        }

        if (!isFlushingQueue) StartCoroutine(FlushQueue());
    }

    private void LoadQueueFile()
    {
        pendingQueueLines.Clear();
        if (!File.Exists(queueFilePath)) return;

        try
        {
            string[] lines = File.ReadAllLines(queueFilePath);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!string.IsNullOrEmpty(lines[i].Trim())) pendingQueueLines.Add(lines[i].Trim());
            }
            Debug.Log($"[BackendSync] Loaded {pendingQueueLines.Count} queued request(s).");
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[BackendSync] Could not read offline queue: " + ex.Message);
        }
    }

    private void PersistQueue()
    {
        try
        {
            if (pendingQueueLines.Count == 0)
            {
                if (File.Exists(queueFilePath)) File.Delete(queueFilePath);
            }
            else
            {
                File.WriteAllLines(queueFilePath, pendingQueueLines.ToArray());
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[BackendSync] Failed updating offline queue file: " + ex.Message);
        }
    }

    private IEnumerator FlushQueue()
    {
        if (isFlushingQueue) yield break;
        if (pendingQueueLines.Count == 0) yield break;

        isFlushingQueue = true;
        int snapshotCount = pendingQueueLines.Count;
        List<int> sentIndices = new List<int>();
        bool networkFailed = false;

        for (int i = 0; i < snapshotCount; i++)
        {
            if (networkFailed) break;

            string line = pendingQueueLines[i];
            if (string.IsNullOrEmpty(line)) { sentIndices.Add(i); continue; }

            QueueEntry entry = ParseEntry(line);
            string endpoint = ResolveEndpoint(entry.path);
            string method = string.IsNullOrEmpty(entry.method) ? "POST" : entry.method;

            using (UnityWebRequest request = new UnityWebRequest(endpoint, method))
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(entry.body ?? string.Empty));
                    request.SetRequestHeader("Content-Type", "application/json");
                }
                request.downloadHandler = new DownloadHandlerBuffer();
                request.timeout = requestTimeoutSeconds;

                yield return request.SendWebRequest();

                bool ok = request.result == UnityWebRequest.Result.Success ||
                          (request.responseCode >= 200 && request.responseCode < 300);

                if (ok)
                {
                    sentIndices.Add(i);
                }
                else if (request.responseCode >= 400 && request.responseCode < 500 &&
                    request.responseCode != 429 &&
                    !(request.responseCode == 404 && entry.path == "/api/training-sessions"))
                {
                    // The server rejected this payload (validation/route error). Replaying cannot
                    // fix it, so drop it and keep the rest of the queue moving.
                    Debug.LogWarning($"[BackendSync] Dropped rejected request ({request.responseCode}) {endpoint}: {request.error}");
                    sentIndices.Add(i);
                }
                else
                {
                    Debug.LogWarning($"[BackendSync] Offline or unreachable ({endpoint}): {request.error}");
                    networkFailed = true;
                }
            }
        }

        // Remove from the tail so indices of the items still pending stay valid.
        for (int i = sentIndices.Count - 1; i >= 0; i--)
        {
            int index = sentIndices[i];
            if (index >= 0 && index < pendingQueueLines.Count) pendingQueueLines.RemoveAt(index);
        }

        PersistQueue();
        isFlushingQueue = false;

        // New requests may have been appended while this coroutine was running.
        if (!networkFailed && pendingQueueLines.Count > 0) StartCoroutine(FlushQueue());
    }

    private QueueEntry ParseEntry(string line)
    {
        QueueEntry entry = null;
        try { entry = JsonUtility.FromJson<QueueEntry>(line); }
        catch { entry = null; }

        if (entry != null && !string.IsNullOrEmpty(entry.path) && entry.body != null)
            return entry;

        // Legacy queue line: a raw SessionData JSON body for POST /api/sessions.
        return new QueueEntry { method = "POST", path = "/api/sessions", body = line };
    }

    // ------------------------------------------------------------------
    //  Active session persistence
    // ------------------------------------------------------------------
    private void PersistActiveSession()
    {
        ActiveSessionState state = new ActiveSessionState
        {
            sessionId = ActiveSessionId,
            trainingSessionId = attemptTrainingId,
            scenario = ActiveScenario,
            scenarioTitle = ActiveScenarioTitle,
            mode = ActiveMode,
            controlMode = ActiveControlMode,
            startedAt = ToIso(sessionStartedUtc),
            ended = sessionEnded
        };
        PlayerPrefs.SetString(PrefActiveSession, JsonUtility.ToJson(state));
        PlayerPrefs.Save();
    }

    private void RestoreActiveSession()
    {
        string raw = PlayerPrefs.GetString(PrefActiveSession, string.Empty);
        if (string.IsNullOrEmpty(raw)) return;

        try
        {
            ActiveSessionState state = JsonUtility.FromJson<ActiveSessionState>(raw);
            if (state == null || string.IsNullOrEmpty(state.sessionId)) return;
            ActiveSessionId = state.sessionId;
            attemptTrainingId = state.trainingSessionId;
            ActiveScenario = state.scenario;
            ActiveScenarioTitle = state.scenarioTitle;
            ActiveMode = state.mode;
            ActiveControlMode = state.controlMode;
            sessionEnded = state.ended;
            DateTime parsed;
            if (DateTime.TryParse(state.startedAt, CultureInfo.InvariantCulture,
                                 DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out parsed))
                sessionStartedUtc = parsed;
            else
                sessionStartedUtc = DateTime.UtcNow;

            LastCompletedSessionId = sessionEnded ? ActiveSessionId : null;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[BackendSync] Could not restore active session: " + ex.Message);
        }
    }

    // ------------------------------------------------------------------
    //  Audit files
    // ------------------------------------------------------------------
    private void AppendAudit(string type, string body)
    {
        if (string.IsNullOrEmpty(auditFilePath)) return;
        try
        {
            string line = "{\"type\":\"" + type + "\",\"at\":\"" + IsoNow() + "\",\"body\":" + body + "}\n";
            File.AppendAllText(auditFilePath, line);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[BackendSync] Audit write failed: " + ex.Message);
        }
    }

    private void AppendHistory(string body)
    {
        if (string.IsNullOrEmpty(historyFilePath)) return;
        try { File.AppendAllText(historyFilePath, body + "\n"); }
        catch (Exception ex) { Debug.LogWarning("[BackendSync] History write failed: " + ex.Message); }
    }

    // ------------------------------------------------------------------
    //  URL / scenario helpers
    // ------------------------------------------------------------------
    public static string GetConfiguredBackendUrl(string fallback)
    {
        string savedBase = PlayerPrefs.GetString(PrefBackendUrl, string.Empty).Trim();
        string rawUrl = !string.IsNullOrEmpty(savedBase) ? savedBase : (fallback ?? string.Empty).Trim();
        // Older installations saved the development server as their default.
        // Move those to production while retaining explicitly configured remote servers.
        string candidate = rawUrl.IndexOf("://", StringComparison.Ordinal) >= 0 ? rawUrl : "http://" + rawUrl;
        if (string.IsNullOrEmpty(rawUrl) ||
            (Uri.TryCreate(candidate, UriKind.Absolute, out Uri uri) && uri.IsLoopback && uri.Port == 3000))
        {
            rawUrl = ProductionBackendUrl;
            if (!string.IsNullOrEmpty(savedBase))
            {
                PlayerPrefs.SetString(PrefBackendUrl, rawUrl);
                PlayerPrefs.Save();
            }
        }
        return rawUrl;
    }

    private string ResolveBaseUrl()
    {
        string rawUrl = GetConfiguredBackendUrl(backendUrl);

        if (!rawUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !rawUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            rawUrl = "http://" + rawUrl;

        rawUrl = rawUrl.TrimEnd('/');

        const string sessionsSuffix = "/api/sessions";
        if (rawUrl.EndsWith(sessionsSuffix, StringComparison.OrdinalIgnoreCase))
            rawUrl = rawUrl.Substring(0, rawUrl.Length - sessionsSuffix.Length).TrimEnd('/');

        return rawUrl;
    }

    private string ResolveEndpoint(string path)
    {
        string baseUrl = ResolveBaseUrl();
        if (string.IsNullOrEmpty(path)) return baseUrl;
        return baseUrl + (path.StartsWith("/") ? path : "/" + path);
    }

    private string DetectCurrentMode()
    {
        string sceneName = SceneManager.GetActiveScene().name;
        if (!string.IsNullOrEmpty(sceneName) &&
            sceneName.IndexOf("AR", StringComparison.OrdinalIgnoreCase) >= 0)
            return "AR";
        return "VR";
    }

    private string DetectCurrentScenario()
    {
        string sceneName = SceneManager.GetActiveScene().name;
        if (string.IsNullOrEmpty(sceneName)) return "UNKNOWN";
        if (sceneName.IndexOf("Blast", StringComparison.OrdinalIgnoreCase) >= 0) return "S02_BLASTING";
        if (sceneName.IndexOf("AR", StringComparison.OrdinalIgnoreCase) >= 0) return "AR_PPE_INSPECTION";
        if (sceneName.IndexOf("VR", StringComparison.OrdinalIgnoreCase) >= 0) return "S01_ROOF_GAS_SMOKE";
        return sceneName.ToUpperInvariant();
    }

    private string GetControlMode()
    {
        if (!string.IsNullOrEmpty(ActiveControlMode)) return ActiveControlMode;
        return PlayerPrefs.GetInt("CMVR_UseMarker", 0) == 1 ? "AR_MARKER" : "STANDARD";
    }

    private static string NormalizeMode(string mode)
    {
        return (!string.IsNullOrEmpty(mode) && mode.Equals("AR", StringComparison.OrdinalIgnoreCase)) ? "AR" : "VR";
    }

    public static string DefaultScenarioTitle(string scenario)
    {
        if (string.IsNullOrEmpty(scenario)) return "Training Session";
        if (scenario.StartsWith("S01", StringComparison.OrdinalIgnoreCase)) return "Roof Fall, Toxic Gas & Smoke Maze";
        if (scenario.StartsWith("S02", StringComparison.OrdinalIgnoreCase)) return "Controlled Blasting & Misfire Protocol";
        if (scenario.StartsWith("AR", StringComparison.OrdinalIgnoreCase)) return "PPE & Hazard Sign Inspection";
        return scenario;
    }

    private static string GenerateSessionId(string scenario)
    {
        string prefix = "GEN";
        if (!string.IsNullOrEmpty(scenario))
        {
            if (scenario.StartsWith("S01", StringComparison.OrdinalIgnoreCase)) prefix = "S01";
            else if (scenario.StartsWith("S02", StringComparison.OrdinalIgnoreCase)) prefix = "S02";
            else if (scenario.StartsWith("AR", StringComparison.OrdinalIgnoreCase)) prefix = "AR";
        }

        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string rand = Guid.NewGuid().ToString("N");
        return "CMVR-" + prefix + "-" + stamp + "-" + rand;
    }

    private float ElapsedSeconds()
    {
        return Mathf.Max(0f, (float)(DateTime.UtcNow - sessionStartedUtc).TotalSeconds);
    }

    private static float Percentage(int score, int total)
    {
        return total > 0 ? Mathf.Clamp01((float)score / total) : 0f;
    }

    private static SessionCompetency[] EmptyCompetencies()
    {
        return new SessionCompetency[0];
    }

    private static string IsoNow()
    {
        return DateTime.UtcNow.ToString("o");
    }

    private static string ToIso(DateTime utc)
    {
        return utc.ToUniversalTime().ToString("o");
    }
}
