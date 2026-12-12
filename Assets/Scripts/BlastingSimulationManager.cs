// =====================================================================
//  BlastingSimulationManager.cs - Scenario 2: Controlled Blasting & Misfire Protocol (v6)
//
//  Drop-in replacement. Put it on an empty GameObject in the BlastingMode scene
//  (Main Camera optional). Everything is built at runtime: no assets needed.
//
//  Drill flow (tap objects, drag to look):
//   1. Circuit continuity  - tap the galvanometer, read the live needle, answer the
//                            DGMS tolerance (2 - 8 ohm) question
//   2. Siren & clearance   - tap the 3 sentry posts, then the siren
//   3. Detonation          - insert the firing key, confirm pre-fire checks, fire
//   4. Misfire protocol    - short-circuit the lead-in wires, wait out the
//                            cooling period, inspect the face, answer
//   5. Debrief certificate - DGMS competency certificate, PASS/FAIL, sync, return
//
//  v6 CHANGES (hyper-real gallery + obsidian-glass pass)
//   - The box gallery is replaced by a continuous vertex-displaced coal/rock cave shell
//     (CmvrCaveKit, defined at the end of MineSimulationManager.cs): strata ledges, rubble
//     corners, drainage channel with wet patches, fractured roof and a blasting face that
//     stays flat round the shot holes. Vertex-colour AO, procedural normal and
//     metallic/smoothness maps on every material.
//   - Dressing: rough-hewn timber sets with crown wedges, weld-mesh lagging, rock bolts,
//     track on ballast, flanged air main with gauge and valve, vent duct, armoured cable on
//     porcelain insulators, 2700 K bulkhead lamps with soft halos (they follow
//     the post-blast flicker), floating coal-dust motes that thicken after the shot.
//   - Glowing detonator lead tails at every charged hole; a detailed exploder with rubber
//     bumpers, carry handle, brass line terminals, brass key cylinder, READY lamp
//     (green SAFE / amber ARMED / dark FIRED) and a T-handle firing plunger.
//   - Gyroscope look (useGyro, gyroSensitivity): the Input System gyroscope is enabled in
//     Start and disabled in OnDestroy, remapped for portrait / landscape, and added on top of
//     drag-to-look. Paused while a decision card or the certificate is open.
//   - 5500 K helmet cap lamp that lags and sways, tri-light ambient, warm reflection cubemap.
//   - Haptics: new Confirm (correct answer), Warning (wrong answer) and Impact (second
//     pressure wave after the detonation rumble) VibrationEffect waveforms.
//   - HUD and certificate restyled to Obsidian Glass: frosted #0E1520 plates, 1.5 px glass
//     rim, top specular, amber hairline accents, emerald / crimson / cyan telemetry colours.
//     No rivets, no hazard stripes. Trainee ID still comes from PlayerPrefs "CMVR_TraineeId".
//   - All questions, scoring, timers, phases and BackendSync behaviour are unchanged.
//   - BUILD NOTE: also include "Universal Render Pipeline/Particles/Lit" and
//     ".../Particles/Unlit" in Always Included Shaders for AO and additive glow.
//
//  v2 CHANGES
//   - No personal names: traineeName defaults to "OPERATOR" and the active Trainee ID
//     is read from PlayerPrefs "CMVR_TraineeId" (set on the Mine Dispatch Console).
//   - Android haptics (VibrationEffect waveforms): galvanometer probe contact, sentry
//     clearance, exploder key turn, heavy blast rumble, wire clamp, invalid actions,
//     misfire lockdown, pass / fail.
//   - MENU button and BACK share one prompt: "Tap MENU or BACK again to return to Dispatch".
//   - Live galvanometer: the needle and the console readout jitter +/-0.15 ohm and settle
//     on circuitResistance; the decision card tests the DGMS 2 - 8 ohm tolerance band.
//   - Scenario-tagged results: "S02_BLASTING" is written to PlayerPrefs and passed to
//     BackendSync (scenario-aware overload when available, else the classic
//     SaveAndSyncScore(int, int)), so the Trainer Dashboard can tell the drills apart.
//   - Shared "Mine Dispatch & Underground Telemetry" UI language, 110-unit touch targets,
//     0.96x press spring, safe-area layout, synchronised flash + sound + haptic on every
//     critical transition, and a DGMS Competency Assessment Certificate debrief.
//   - Memory hygiene: every runtime Texture2D, Sprite, Material and AudioClip is tracked
//     and destroyed in OnDestroy().
//
//  Notes:
//   - Training simulation only. Wording is DGMS-aligned practice, not legal text.
//   - The cooling period is accelerated (cooldownSeconds) for the drill.
//   - BackendSync is called by reflection, so the scene compiles with or
//     without that class. Result is also stored in PlayerPrefs.
// =====================================================================
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

public class BlastingSimulationManager : MonoBehaviour
{
    [Header("Session")]
    [Tooltip("Neutral role label printed on the certificate. Never a personal name.")]
    [SerializeField] private string traineeName = "OPERATOR";
    [Tooltip("Fallback Trainee ID. The live value comes from PlayerPrefs CMVR_TraineeId (Mine Dispatch Console).")]
    [SerializeField] private string traineeId = "EMP-1042";
    [SerializeField] private string mainMenuSceneName = "MainMenu";
    [Tooltip("Scenario code sent with the result so the Trainer Dashboard can tell the drills apart.")]
    [SerializeField] private string scenarioCode = "S02_BLASTING";

    [Header("Blasting Parameters")]
    [SerializeField] private float circuitResistance = 4.2f;   // ohms the galvanometer settles on
    [SerializeField] private float okMinOhm = 2f;
    [SerializeField] private float okMaxOhm = 8f;
    [Tooltip("Peak +/- ohm jitter of the live galvanometer reading before it settles.")]
    [SerializeField] private float resistanceJitter = 0.15f;
    [SerializeField] private float cooldownSeconds = 20f;      // real rule is far longer; accelerated for the drill
    [SerializeField, Range(0.5f, 1f)] private float passPercent = 0.75f;

    [Header("Controls")]
    [SerializeField] private float lookSensitivity = 0.12f;
    [Tooltip("Physically look around the gallery by turning the phone (added on top of drag-to-look).")]
    [SerializeField] private bool useGyro = true;
    [SerializeField] private float gyroSensitivity = 1.0f;
    [SerializeField] private bool forcePortrait = true;
    [SerializeField] private bool enableHaptics = true;

    // ---------------- types ----------------
    enum Phase { CircuitCheck, SirenClearance, Detonation, Misfire, Debrief }
    class Hot { public string hint; public System.Action tap; public Material mat; public bool guide, lit; public Color glow = new Color(0.988f, 0.780f, 0.129f); }
    class Entry { public string label; public int pts; public bool tried; }
    class Quiz { public string tag, text, why; public string[] opts; public int ok; }
    class PressFx { public RectTransform rt; public Selectable sel; public bool down; public float k = 1f, v; }
    enum Haptic { Tick, Confirm, Warning, Impact, Probe, Clear, KeyTurn, Detonation, Clamp, Invalid, Alarm, Success, Failure }

    const int L_CIRCUIT = 0, L_FAULT = 1, L_CLEAR = 2, L_RADIUS = 3, L_PREFIRE = 4, L_SHORT = 5, L_MISFIRE = 6, L_DISC = 7;
    const float TouchMin = 110f;   // 48 dp on the 1080-wide reference canvas

    // PlayerPrefs keys shared with the Mine Dispatch Console / BackendSync.
    const string TraineeIdPrefKey = "CMVR_TraineeId";
    const string LastScenarioPrefKey = "CMVR_LastScenario";
    const string DefaultTraineeId = "EMP-1042";

    // ---------------- unified palette ----------------
    // "Obsidian Glass & Precision Telemetry" palette (shared with the v6 Dispatch home screen).
    static readonly Color ColPanel = new Color(0.055f, 0.082f, 0.125f, 0.84f);   // #0E1520 frosted glass
    static readonly Color ColPanel2 = new Color(0.086f, 0.118f, 0.165f, 0.96f);
    static readonly Color ColEdge = new Color(1f, 1f, 1f, 0.14f);                // 1.5 px glass rim
    static readonly Color ColYellow = new Color(0.984f, 0.749f, 0.141f, 1f);     // #FBBF24 solar amber
    static readonly Color ColBlue = new Color(0.220f, 0.741f, 0.973f, 1f);       // #38BDF8 telemetry cyan
    static readonly Color ColGreen = new Color(0.063f, 0.725f, 0.506f, 1f);      // #10B981 emerald
    static readonly Color ColRed = new Color(0.937f, 0.267f, 0.267f, 1f);        // #EF4444 hazard
    static readonly Color ColText = new Color(0.90f, 0.93f, 0.96f, 1f);
    static readonly Color ColMuted = new Color(0.62f, 0.69f, 0.77f, 1f);
    static readonly Color ColGreenBtn = new Color(0.035f, 0.44f, 0.31f, 1f);
    static readonly Color ColCyanBtn = new Color(0.031f, 0.42f, 0.62f, 1f);
    static readonly Color ColRedBtn = new Color(0.5f, 0.12f, 0.12f, 0.95f);

    // ---------------- state ----------------
    Phase phase = Phase.CircuitCheck;
    Camera cam;
    Transform worldRoot;
    Vector3 camGoal = new Vector3(0f, 1.65f, 3.5f);
    float baseYaw, baseYawGoal, lookYaw, lookPitch, shake, elapsed, lastBack = -10f, cooldownLeft;
    bool busy, cardOpen, certOpen, circuitOk, sirenDone, keyIn, fired, shorted, cooled, preFireOk, down, dragged, downBlocked, cooling;
    bool circuitTesting;
    float liveOhm;
    int postsCleared, violations;
    Vector2 downPos;

    readonly Dictionary<Collider, Hot> hots = new Dictionary<Collider, Hot>();
    readonly List<Hot> hotList = new List<Hot>();
    readonly List<Light> lamps = new List<Light>();
    readonly Entry[] ledger =
    {
        new Entry { label = "Circuit continuity tested" },
        new Entry { label = "Fault / tolerance decision (2 - 8 ohm)" },
        new Entry { label = "Danger zone cleared (3 sentry posts)" },
        new Entry { label = "Danger radius and warning siren" },
        new Entry { label = "Pre-firing safety confirmation" },
        new Entry { label = "Wires short-circuited after misfire" },
        new Entry { label = "Misfire approach decision" },
        new Entry { label = "No procedure violations" }
    };

    // Every runtime Texture2D / Sprite / Material / AudioClip, destroyed in OnDestroy().
    readonly List<Object> runtimeAssets = new List<Object>();

    // scene objects
    Hot hGalv, hSiren, hKey, hHandle, hWires, hFace;
    readonly Hot[] hPosts = new Hot[3];
    readonly Material[] postMats = new Material[3];
    Transform needle, keyObj, handleObj, wiresObj;
    GameObject misfireFx;
    Material mTimber, mSteel, mDark, mYellow, mLamp, exploderLedMat;

    // v6 realism layer (CmvrCaveKit, defined in MineSimulationManager.cs)
    CmvrCaveKit.Library lib;
    CmvrCaveKit.Dresser dresser;
    CmvrCaveKit.Tunnel gallery;
    readonly CmvrCaveKit.GlowSet glows = new CmvrCaveKit.GlowSet();
    ParticleSystem dustMotes;
    Light capLamp;
    Quaternion capLampRot = Quaternion.identity;
    float capLampSway;
    UnityEngine.InputSystem.Gyroscope gyro;
    static readonly Color TungstenWarm = CmvrCaveKit.Kelvin(2700f);
    static readonly Color CapLampLed = CmvrCaveKit.Kelvin(5500f);
    Mesh cubeMesh, cylMesh, sphMesh;   // Unity built-in primitive meshes: shared, never destroyed
    ParticleSystem dust;
    Texture2D softTex;

    // audio
    AudioSource sfx, loopSrc;
    AudioClip cClick, cOk, cBad, cSiren, cBoom, cTick, cBuzz;

    // ui
    Sprite sprRound, sprOutline;
    Texture2D stripeTex;
    RectTransform rootRT, safeRT, menuBtnRT, cardPanel, certPanel;
    CanvasGroup toastGroup, cooldownGroup;
    TextMeshProUGUI phaseT, timerT, scoreT, objT, boardT, hintT, toastT, bigT, cdText;
    Image flash, fade, cdFill, toastEdge, objGlow;
    GameObject cardRoot, certRoot;
    TextMeshProUGUI cardTag, cardText, cardResult;
    Button[] optBtn = new Button[3];
    TextMeshProUGUI[] optTxt = new TextMeshProUGUI[3];
    Button contBtn;
    TextMeshProUGUI certStatus, certStats, certSync, certStampText;
    Image certStampFrame, certSyncLed, certSyncPill;
    readonly TextMeshProUGUI[] certRowBadge = new TextMeshProUGUI[8];
    readonly Image[] certRowChip = new Image[8];
    readonly List<PressFx> pressFx = new List<PressFx>();
    Coroutine toastCo, flashCo;
    float objGlowBoost;
    Rect lastSafe;
    int lastW, lastH;

    // =================================================================
    //  LIFECYCLE
    // =================================================================
    void Start()
    {
        Screen.sleepTimeout = SleepTimeout.NeverSleep;
        Application.targetFrameRate = 60;
        Time.timeScale = 1f;
        if (forcePortrait) Screen.orientation = ScreenOrientation.Portrait;

        // Active Trainee ID from the Mine Dispatch Console; neutral fallbacks only.
        string fallback = string.IsNullOrEmpty(traineeId) ? DefaultTraineeId : traineeId;
        traineeId = PlayerPrefs.GetString(TraineeIdPrefKey, fallback);
        if (string.IsNullOrEmpty(traineeId)) traineeId = fallback;
        if (string.IsNullOrEmpty(traineeName)) traineeName = "OPERATOR";
        liveOhm = 0f;

        BackendSync sessionRecorder = BackendSync.EnsureInstance();
        sessionRecorder.traineeId = traineeId;
        sessionRecorder.EnsureActiveSession(scenarioCode, "VR", "Controlled Blasting & Misfire Protocol", string.Empty);

        SetupCamera();
        EnsureEventSystem();
        gyro = UnityEngine.InputSystem.Gyroscope.current;
        if (useGyro && gyro != null && !gyro.enabled) InputSystem.EnableDevice(gyro);
        cubeMesh = Prim(PrimitiveType.Cube);
        cylMesh = Prim(PrimitiveType.Cylinder);
        sphMesh = Prim(PrimitiveType.Sphere);
        sprRound = TrackSprite(RoundSprite(64, 22, 22, 0f));
        sprOutline = TrackSprite(RoundSprite(64, 22, 22, 1.5f));
        stripeTex = Track(StripeTex());
        softTex = Track(SoftTex());
        BuildAudio();
        BuildWorld();
        BuildHud();
        BuildCard();
        BuildCert();
        StartCoroutine(Intro());
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (phase != Phase.Debrief) elapsed += dt;
        if (Screen.safeArea != lastSafe || Screen.width != lastW || Screen.height != lastH) ApplySafeArea();

        HandleInput();
        UpdateCooldown(dt);
        UpdateGuides();
        UpdateHint();
        UpdateHud();
        UpdatePressFx(Time.unscaledDeltaTime);
        UpdateObjectiveGlow(dt);

        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) RequestExit();
    }

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        Transform t = cam.transform;
        t.position = Vector3.Lerp(t.position, camGoal, 1f - Mathf.Exp(-3f * dt));
        baseYaw = Mathf.LerpAngle(baseYaw, baseYawGoal, 1f - Mathf.Exp(-3f * dt));
        shake = Mathf.MoveTowards(shake, 0f, dt * 0.6f);
        float n = Time.time * 30f;
        Vector3 sh = new Vector3(Mathf.PerlinNoise(n, 0f) - 0.5f, Mathf.PerlinNoise(0f, n) - 0.5f, 0f) * shake * 2f;
        t.rotation = Quaternion.Euler(lookPitch + sh.y * 6f, baseYaw + lookYaw + sh.x * 6f, 0f);

        // Helmet-mounted cap lamp: lags the head slightly and sways, instead of being screen-locked.
        if (capLamp != null)
        {
            capLampRot = Quaternion.Slerp(capLampRot, t.rotation, 1f - Mathf.Exp(-10f * dt));
            capLampSway += dt * 1.4f;
            capLamp.transform.rotation = capLampRot * Quaternion.Euler(Mathf.Sin(capLampSway) * 0.3f, Mathf.Sin(capLampSway * 0.5f) * 0.45f, 0f);
        }
        glows.Update(cam, 1f);
    }

    void OnDestroy()
    {
        StopAllCoroutines();
        if (gyro != null && gyro.added && gyro.enabled) InputSystem.DisableDevice(gyro);
        if (sfx != null) sfx.Stop();
        if (loopSrc != null) loopSrc.Stop();
        for (int i = 0; i < runtimeAssets.Count; i++)
            if (runtimeAssets[i] != null) Destroy(runtimeAssets[i]);
        runtimeAssets.Clear();
    }

    T Track<T>(T asset) where T : Object
    {
        if (asset != null) runtimeAssets.Add(asset);
        return asset;
    }

    Sprite TrackSprite(Sprite s)
    {
        if (s == null) return null;
        runtimeAssets.Add(s.texture);
        runtimeAssets.Add(s);
        return s;
    }

    void SetupCamera()
    {
        cam = Camera.main;
        if (cam == null)
        {
            GameObject g = new GameObject("Main Camera");
            g.tag = "MainCamera";
            cam = g.AddComponent<Camera>();
        }
        if (cam.GetComponent<AudioListener>() == null) cam.gameObject.AddComponent<AudioListener>();
        cam.transform.position = camGoal;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.02f, 0.025f, 0.03f);
        cam.nearClipPlane = 0.05f;
        cam.fieldOfView = 68f;

        // remove leftover directional lights from the default scene
        foreach (GameObject go in SceneManager.GetActiveScene().GetRootGameObjects())
            foreach (Light l in go.GetComponentsInChildren<Light>(true))
                if (l.type == LightType.Directional) l.enabled = false;

        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.135f, 0.122f, 0.105f);
        RenderSettings.ambientEquatorColor = new Color(0.11f, 0.1f, 0.088f);
        RenderSettings.ambientGroundColor = new Color(0.06f, 0.055f, 0.05f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(0.035f, 0.03f, 0.025f);
        RenderSettings.fogDensity = 0.03f;
        CmvrCaveKit.ApplyUndergroundReflections(runtimeAssets, new Color(0.32f, 0.22f, 0.12f), new Color(0.02f, 0.018f, 0.016f), 0.55f);

        // Helmet cap lamp: 5500 K cool-white LED against the 2700 K tungsten bulkheads.
        GameObject lampObj = new GameObject("CapLamp");
        lampObj.transform.SetParent(cam.transform, false);
        lampObj.transform.localPosition = new Vector3(0f, 0.12f, 0.05f);
        capLamp = lampObj.AddComponent<Light>();
        capLamp.type = LightType.Spot;
        capLamp.range = 9f;
        capLamp.spotAngle = 50f;
        capLamp.innerSpotAngle = 20f;
        capLamp.intensity = 1.1f;
        capLamp.color = CapLampLed;
        capLamp.shadows = LightShadows.None;
        capLampRot = cam.transform.rotation;
    }

    void EnsureEventSystem()
    {
        if (EventSystem.current != null) return;
        GameObject es = new GameObject("EventSystem");
        es.AddComponent<EventSystem>();
        es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
    }

    // =================================================================
    //  WORLD (all procedural)
    // =================================================================
    Mesh Prim(PrimitiveType t)
    {
        GameObject g = GameObject.CreatePrimitive(t);
        Mesh m = g.GetComponent<MeshFilter>().sharedMesh;   // built-in resource mesh
        Destroy(g);
        return m;
    }

    Material Mat(Color c, Texture2D tex = null, float smooth = 0.2f, float metal = 0f, float emit = 0f)
    {
        Shader s = Shader.Find("Universal Render Pipeline/Lit");
        if (s == null) s = Shader.Find("Standard");
        Material m = Track(new Material(s));
        m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        if (tex != null) { m.SetTexture("_BaseMap", tex); m.mainTexture = tex; }
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", c * emit);
        return m;
    }

    GameObject Obj(string n, Transform p, Mesh mesh, Vector3 pos, Vector3 euler, Vector3 scale, Material mat)
    {
        GameObject g = new GameObject(n);
        g.transform.SetParent(p, false);
        g.transform.localPosition = pos;
        g.transform.localRotation = Quaternion.Euler(euler);
        g.transform.localScale = scale;
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer r = g.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return g;
    }

    GameObject Box(string n, Transform p, Vector3 pos, Vector3 scale, Material mat) { return Obj(n, p, cubeMesh, pos, Vector3.zero, scale, mat); }
    GameObject Cyl(string n, Transform p, Vector3 pos, Vector3 euler, float radius, float len, Material mat) { return Obj(n, p, cylMesh, pos, euler, new Vector3(radius * 2f, len * 0.5f, radius * 2f), mat); }

    GameObject Rod(string n, Transform p, Vector3 a, Vector3 b, float th, Material mat)
    {
        Vector3 d = b - a;
        if (d.sqrMagnitude < 1e-6f) return null;
        Vector3 up = Mathf.Abs(Vector3.Dot(d.normalized, Vector3.up)) > 0.99f ? Vector3.right : Vector3.up;
        GameObject g = Obj(n, p, cubeMesh, (a + b) * 0.5f, Vector3.zero, new Vector3(th, th, d.magnitude), mat);
        g.transform.localRotation = Quaternion.LookRotation(d, up);
        return g;
    }

    Hot AddHot(GameObject g, string hint, System.Action tap, Material m, float pad = 0f)
    {
        Collider c = g.GetComponent<Collider>();
        if (c == null) c = g.AddComponent<BoxCollider>();
        Hot h = new Hot { hint = hint, tap = tap, mat = m };
        hots[c] = h;
        hotList.Add(h);
        if (pad > 0f)
        {
            // oversized invisible collider so small objects are easy to tap
            GameObject pg = new GameObject("TapPad");
            pg.transform.SetParent(worldRoot, false);
            pg.transform.position = g.transform.position;
            BoxCollider bc = pg.AddComponent<BoxCollider>();
            bc.size = Vector3.one * pad;
            hots[bc] = h;
        }
        return h;
    }

    // v6: the blasting gallery is a continuous vertex-displaced coal/rock shell (CmvrCaveKit) with
    // PBR materials, rough-hewn timber sets with crown wedges, weld-mesh lagging, rock bolts,
    // track on ballast, a flanged air main with gauge and valve, a forcing vent duct, armoured
    // cable on porcelain insulators, 2700 K bulkhead lamps with soft halos, and
    // floating coal-dust motes. Interactive props keep their original positions and colliders.
    void BuildWorld()
    {
        worldRoot = new GameObject("BlastingWorld").transform;
        Transform r = worldRoot;
        Transform statics = new GameObject("StaticGeometry").transform;
        statics.SetParent(r, false);

        lib = CmvrCaveKit.BuildLibrary(runtimeAssets);
        dresser = new CmvrCaveKit.Dresser(runtimeAssets, lib, statics);
        mTimber = lib.timberM;
        mSteel = lib.darkM;
        mDark = Mat(new Color(0.05f, 0.05f, 0.06f), null, 0.3f);
        mYellow = Mat(new Color(0.9f, 0.68f, 0.05f), null, 0.3f);
        mLamp = Mat(new Color(1f, 0.85f, 0.55f), null, 0.2f, 0f, 2.2f);

        // Collision-only floor (tap rays and the hint ray stop here); the displaced shell is what you see.
        GameObject floorCol = new GameObject("FloorCollider");
        floorCol.transform.SetParent(r, false);
        floorCol.transform.localPosition = new Vector3(0f, -0.25f, 1f);
        floorCol.AddComponent<BoxCollider>().size = new Vector3(5.6f, 0.5f, 34f);

        // Gallery shell, z = -14.1 (back wall) .. 15.45 (blasting face, flat round the shot holes).
        gallery = new CmvrCaveKit.Tunnel
        {
            origin = new Vector3(0f, 0f, -14.1f),
            axis = Vector3.forward,
            length = 29.55f,
            halfWidth = 2.25f,
            shoulderY = 3.0f,
            crownY = 3.45f,
            seed = 707,
            capStart = true,
            capEnd = true,
            capRelief = 0.3f,
            capFlatRadius = 1.7f,
            drainOffset = -1.85f,
            puddles = 0.32f
        };
        CmvrCaveKit.Spawn("GalleryShell", statics, gallery.Build(runtimeAssets, "BlastingGalleryShell"), lib.Shell(), Vector3.zero, Quaternion.identity, Vector3.one);

        DressGalleryGeology(statics);

        // Rough-hewn timber sets with weld-mesh lagging over the caps, rock bolts in each bay.
        Mesh lagging = CmvrCaveKit.MeshLagging(runtimeAssets, 2.2f, 2.94f, 0.22f, 0f, 1.9f, 4f);
        int setIdx = 0;
        for (float z = -12f; z <= 12f; z += 4f, setIdx++)
        {
            dresser.TimberSet(new Vector3(0f, 0f, z), gallery, 1.95f, 2.72f, 2.2f, setIdx);
            if (z + 4f <= 12f) CmvrCaveKit.Spawn("WeldMeshLagging", statics, lagging, lib.galvMesh, new Vector3(0f, 0f, z), Quaternion.identity);
            float a = z + 2f - gallery.origin.z;
            if (z + 2f < 14f)
            {
                dresser.RockBolt(gallery.RibPoint(a, 1, 1.85f) + Vector3.left * 0.02f, Vector3.left);
                dresser.RockBolt(gallery.RibPoint(a, -1, 1.85f) + Vector3.right * 0.02f, Vector3.right);
            }
        }

        // Track on crushed-stone ballast.
        dresser.Railway(new Vector3(0f, 0f, -13.6f), Vector3.forward, 28.6f, 1.1f, 88);

        // Left rib: compressed-air main with flanges, a pressure gauge and an isolation valve.
        dresser.PipeRun("AirMain", new Vector3(-2.12f, 0.5f, -13.6f), new Vector3(-2.12f, 0.5f, 14.6f), 0.05f, lib.airPipeM, 4f, Vector3.left);
        dresser.Gauge(new Vector3(-2.12f, 0.55f, 6.2f), Vector3.right, 30f);
        dresser.Valve(new Vector3(-2.12f, 0.5f, -5.4f), Vector3.forward, 0.05f);

        // Forcing vent duct ending 3.4 m short of the face, strapped to the timber caps.
        List<float> straps = new List<float>();
        for (float z = -12f; z <= 12f; z += 4f) straps.Add(z + 13.5f);
        dresser.Duct(new Vector3(-1.65f, 2.47f, -13.5f), new Vector3(-1.65f, 2.47f, 12f), 0.18f, 4f, straps, 2.7f);

        // Right rib: armoured cable on porcelain insulators.
        List<Vector3> hangers = new List<Vector3>(), anchors = new List<Vector3>();
        for (float z = -13f; z <= 14f; z += 2.25f)
        {
            hangers.Add(new Vector3(2.12f, 2.55f, z));
            anchors.Add(gallery.RibPoint(z - gallery.origin.z, 1, 2.55f) + Vector3.left * 0.01f);
        }
        dresser.Cable(hangers, anchors, 0.06f);

        // 2700 K tungsten bulkhead lamps (Flicker() drives intensity; halos follow it).
        float[] lz = { -10f, -2f, 6f, 13f };
        for (int i = 0; i < lz.Length; i++)
        {
            float x = i % 2 == 0 ? -1.2f : 1.2f;
            GameObject lg = new GameObject("LampLight");
            lg.transform.SetParent(r, false);
            lg.transform.localPosition = new Vector3(x, 2.35f, lz[i]);
            Light l = lg.AddComponent<Light>();
            l.type = LightType.Point; l.range = 12f; l.intensity = 3f; l.color = TungstenWarm; l.shadows = LightShadows.None;
            lamps.Add(l);
            dresser.Lamp(r, new Vector3(x, 2.6f, lz[i]), 2.98f, mLamp, l, TungstenWarm, glows, 0.38f);
        }

        BuildFace(r);
        BuildGalvanometer(r);
        BuildPostsAndSiren(r);
        BuildShelter(r);

        // Static batching for the dressing (interactive props stay separate under worldRoot).
        List<GameObject> batch = new List<GameObject>();
        foreach (MeshRenderer mr in statics.GetComponentsInChildren<MeshRenderer>()) batch.Add(mr.gameObject);
        StaticBatchingUtility.Combine(batch.ToArray(), statics.gameObject);

        // dust for the blast
        GameObject dg = new GameObject("BlastDust");
        dg.transform.SetParent(r, false);
        dg.transform.position = new Vector3(0f, 1.6f, 14.5f);
        dust = dg.AddComponent<ParticleSystem>();
        dust.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule m = dust.main;
        m.playOnAwake = false; m.loop = false; m.duration = 1f;
        m.startLifetime = 7f; m.startSpeed = 2.4f; m.startSize = new ParticleSystem.MinMaxCurve(1.5f, 3.2f);
        m.startColor = new Color(0.55f, 0.5f, 0.44f, 0.5f); m.maxParticles = 300;
        ParticleSystem.EmissionModule em = dust.emission; em.enabled = false;
        ParticleSystem.ShapeModule sh = dust.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(3.5f, 2.5f, 0.5f);
        ParticleSystem.ColorOverLifetimeModule col = dust.colorOverLifetime; col.enabled = true;
        Gradient gr = new Gradient();
        gr.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                   new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.8f, 0.15f), new GradientAlphaKey(0f, 1f) });
        col.color = gr;
        ParticleSystemRenderer pr = dg.GetComponent<ParticleSystemRenderer>();
        Material pm = Track(new Material(Shader.Find("Sprites/Default")));
        pm.mainTexture = softTex;
        pr.sharedMaterial = pm;

        // Floating coal-dust motes in the cap-lamp beam.
        dustMotes = CmvrCaveKit.DustMotes(cam.transform, CmvrCaveKit.Additive(runtimeAssets, "CoalDustMote", lib.soft, new Color(1f, 0.9f, 0.74f, 0.5f)), 120);
    }

    void DressGalleryGeology(Transform statics)
    {
        Mesh fault = CmvrCaveKit.ResourceMesh("Geology/FracturedCoalRib");
        Mesh seam = CmvrCaveKit.ResourceMesh("Geology/ThinCoalSeam");
        Mesh plates = CmvrCaveKit.ResourceMesh("Geology/FallenCoalPlates");
        Mesh chip = CmvrCaveKit.Rock(runtimeAssets, 803, 3);
        for (int bay = 0; bay < 6; bay++)
        {
            float z = -10f + bay * 4f;
            int side = bay % 3 == 0 ? -1 : 1;
            float along = z - gallery.origin.z;
            Vector3 anchor = gallery.RibPoint(along, side, 1.1f);
            // Raise the beds on the service side above the air line.
            anchor.y = side < 0 ? 0.77f : 0.04f;
            CmvrCaveKit.Spawn("ExposedCoalBed", statics, side < 0 ? seam : fault, new[] { lib.coalM }, anchor,
                Quaternion.Euler(0f, side < 0 ? 180f : 0f, side * (bay - 2)),
                new Vector3(0.85f, 0.62f + 0.13f * (bay % 4), 0.76f + 0.08f * (bay % 3)));

            if (bay % 2 == 0)
                CmvrCaveKit.Spawn("SlumpedPlates", statics, plates, lib.coalM,
                    gallery.FloorPoint(along, side * 1.96f), Quaternion.identity);
            for (int j = 0; j < 5; j++)
            {
                float offset = (j - 2) * 0.31f;
                float width = 0.17f + 0.05f * ((bay + j) % 4);
                Vector3 toe = gallery.FloorPoint(along + offset, side * (1.69f + 0.11f * ((j + bay) % 3))) + Vector3.up * (width * 0.12f);
                CmvrCaveKit.Spawn("SpalledRibStone", statics, chip,
                    new[] { j % 3 == 0 ? lib.rockM : lib.coalM }, toe,
                    Quaternion.Euler(j * 7f, bay * 47f + j * 71f, j * 4f), new Vector3(width, width * 0.46f, width * 1.35f));
            }
        }
    }

    void BuildFace(Transform r)
    {
        Material cable = Mat(new Color(0.9f, 0.45f, 0.05f), null, 0.3f);
        Material leadGlow = Mat(new Color(1f, 0.55f, 0.1f), null, 0.4f, 0f, 1.6f);
        // The lead-in trunk runs along the right of the track ballast (clear of the sleepers).
        Vector3 trunk = new Vector3(1.35f, 0.06f, 14.6f);
        for (int ix = 0; ix < 3; ix++)
            for (int iy = 0; iy < 3; iy++)
            {
                Vector3 p = new Vector3((ix - 1) * 1.2f, 0.8f + iy * 0.8f, 15.42f);
                Cyl("Hole", r, p, new Vector3(90f, 0f, 0f), 0.08f, 0.1f, mDark);
                // Detonator lead tails glowing faintly at each charged hole collar.
                Obj("DetonatorTail", r, sphMesh, p + new Vector3(0.05f, -0.05f, -0.07f), Vector3.zero, Vector3.one * 0.035f, leadGlow);
                Rod("Leg", r, p + new Vector3(0f, 0f, -0.04f), Vector3.Lerp(p, trunk, 0.55f) + new Vector3(0f, 0f, -0.3f), 0.015f, cable);
            }
        Rod("Trunk", r, trunk, new Vector3(1.35f, 0.06f, -10.4f), 0.05f, cable);
        Rod("TrunkToShelter", r, new Vector3(1.35f, 0.06f, -10.4f), new Vector3(0f, 0.07f, -10.8f), 0.05f, cable);

        // misfire marker on hole #3 (right, middle row) - hidden until the blast
        Vector3 hp = new Vector3(1.2f, 1.6f, 15.3f);
        misfireFx = new GameObject("MisfireMarker");
        misfireFx.transform.SetParent(r, false);
        misfireFx.transform.localPosition = hp;
        Material mm = Mat(new Color(1f, 0.1f, 0.05f), null, 0.3f, 0f, 0f);
        Obj("Glow", misfireFx.transform, sphMesh, new Vector3(0f, 0f, -0.1f), Vector3.zero, Vector3.one * 0.22f, mm);
        Rod("Wire", misfireFx.transform, Vector3.zero, new Vector3(0.1f, -0.5f, -0.8f), 0.03f, cable);
        BoxCollider bc = misfireFx.AddComponent<BoxCollider>();
        bc.size = new Vector3(0.9f, 0.9f, 0.6f);
        hFace = AddHot(misfireFx, "TAP: INSPECT THE MISFIRED HOLE", OnFaceTapped, mm);
        hFace.glow = ColRed;
        misfireFx.SetActive(false);
    }

    void BuildGalvanometer(Transform r)
    {
        Vector3 p = new Vector3(0.9f, 0.95f, 8f);
        Cyl("GalvStand", r, new Vector3(p.x, 0.45f, p.z), Vector3.zero, 0.05f, 0.9f, mSteel);
        Material body = Mat(new Color(0.15f, 0.35f, 0.18f), null, 0.4f, 0.3f);
        GameObject b = Box("Galvanometer", r, p, new Vector3(0.62f, 0.46f, 0.3f), body);
        Material dial = Mat(new Color(0.9f, 0.92f, 0.85f), null, 0.2f, 0f, 0.7f);
        Box("Dial", r, p + new Vector3(0f, 0.03f, -0.155f), new Vector3(0.5f, 0.3f, 0.01f), dial);
        // Green tolerance arc (2 - 8 ohm) painted on the dial face.
        Material band = Mat(ColGreen, null, 0.2f, 0f, 0.6f);
        float aMin = OhmToAngle(okMinOhm), aMax = OhmToAngle(okMaxOhm);
        GameObject arcPivot = new GameObject("ToleranceBand");
        arcPivot.transform.SetParent(r, false);
        arcPivot.transform.localPosition = p + new Vector3(0f, -0.1f, -0.162f);
        for (int i = 0; i <= 6; i++)
        {
            float a = Mathf.Lerp(aMin, aMax, i / 6f) * Mathf.Deg2Rad;
            Vector3 off = new Vector3(-Mathf.Sin(a), Mathf.Cos(a), 0f) * 0.2f;
            Obj("BandTick", arcPivot.transform, cubeMesh, off, new Vector3(0f, 0f, a * Mathf.Rad2Deg), new Vector3(0.022f, 0.012f, 0.004f), band);
        }
        GameObject pivot = new GameObject("NeedlePivot");
        pivot.transform.SetParent(r, false);
        pivot.transform.localPosition = p + new Vector3(0f, -0.1f, -0.17f);
        Box("Needle", pivot.transform, new Vector3(0f, 0.12f, 0f), new Vector3(0.012f, 0.24f, 0.01f), mDark);
        needle = pivot.transform;
        needle.localRotation = Quaternion.Euler(0f, 0f, 50f);
        hGalv = AddHot(b, "TAP: TEST CIRCUIT CONTINUITY", OnGalvTapped, body);
    }

    // Needle angle for a resistance: 0 ohm = +50 deg (left stop), 12 ohm = -50 deg (right stop).
    static float OhmToAngle(float ohm)
    {
        return Mathf.Lerp(50f, -50f, Mathf.Clamp01(ohm / 12f));
    }

    void BuildPostsAndSiren(Transform r)
    {
        Vector3[] pp = { new Vector3(-1.7f, 0f, -1f), new Vector3(1.7f, 0f, 1.5f), new Vector3(-1.7f, 0f, 4f) };
        string[] nm = { "A", "B", "C" };
        for (int i = 0; i < 3; i++)
        {
            int idx = i;
            Cyl("Pole" + nm[i], r, pp[i] + new Vector3(0f, 0.6f, 0f), Vector3.zero, 0.04f, 1.2f, mSteel);
            postMats[i] = Mat(ColRed, null, 0.3f, 0f, 0.35f);
            GameObject flag = Box("Flag" + nm[i], r, pp[i] + new Vector3(0.28f, 1.05f, 0f), new Vector3(0.55f, 0.36f, 0.04f), postMats[i]);
            hPosts[i] = AddHot(flag, "TAP: CONFIRM SENTRY POST " + nm[i] + " CLEAR", () => OnPostTapped(idx), postMats[i], 0.8f);
        }
        Material horn = Mat(new Color(0.85f, 0.12f, 0.1f), null, 0.4f, 0.2f);
        Box("SirenBracket", r, new Vector3(2.05f, 2.2f, 0.5f), new Vector3(0.2f, 0.2f, 0.2f), mSteel);
        GameObject h = Obj("SirenHorn", r, cylMesh, new Vector3(1.75f, 2.2f, 0.5f), new Vector3(0f, 0f, 90f), new Vector3(0.38f, 0.25f, 0.38f), horn);
        hSiren = AddHot(h, "TAP: SOUND THE WARNING SIREN", OnSirenTapped, horn, 0.8f);
    }

    void BuildShelter(Transform r)
    {
        Box("ShelterRoof", r, new Vector3(0f, 2.3f, -11.8f), new Vector3(4.2f, 0.15f, 4.2f), mSteel);
        foreach (float x in new[] { -2f, 2f })
            foreach (float z in new[] { -9.8f, -13.4f })
                Box("ShelterPost", r, new Vector3(x, 1.15f, z), new Vector3(0.14f, 2.3f, 0.14f), mYellow);
        Box("Bench", r, new Vector3(0f, 0.4f, -11.4f), new Vector3(1.4f, 0.8f, 0.7f), mTimber);
        Material exp = Mat(new Color(0.18f, 0.2f, 0.22f), null, 0.4f, 0.5f);
        Box("Exploder", r, new Vector3(0f, 0.97f, -11.4f), new Vector3(0.75f, 0.34f, 0.46f), exp);
        // Exploder detail: rubber corner bumpers, recessed control panel, carry handle,
        // brass line terminals, brass key cylinder ring and a READY lamp.
        Material rubber = Mat(new Color(0.04f, 0.04f, 0.045f), null, 0.35f);
        foreach (float bx in new[] { -0.37f, 0.37f })
            foreach (float bz in new[] { -11.62f, -11.18f })
                Box("Bumper", r, new Vector3(bx, 0.97f, bz), new Vector3(0.05f, 0.36f, 0.05f), rubber);
        Box("ControlPanel", r, new Vector3(0f, 1.0f, -11.165f), new Vector3(0.64f, 0.24f, 0.012f), Mat(new Color(0.09f, 0.1f, 0.11f), null, 0.6f, 0.3f));
        Rod("CarryHandleL", r, new Vector3(-0.22f, 1.14f, -11.4f), new Vector3(-0.22f, 1.24f, -11.4f), 0.022f, lib.darkM);
        Rod("CarryHandleR", r, new Vector3(0.22f, 1.14f, -11.4f), new Vector3(0.22f, 1.24f, -11.4f), 0.022f, lib.darkM);
        Rod("CarryHandleBar", r, new Vector3(-0.23f, 1.24f, -11.4f), new Vector3(0.23f, 1.24f, -11.4f), 0.026f, rubber);
        foreach (float tx in new[] { -0.09f, 0.09f })
        {
            Cyl("BrassTerminal", r, new Vector3(tx, 1.06f, -11.15f), new Vector3(90f, 0f, 0f), 0.022f, 0.05f, lib.brassM);
            Cyl("TerminalNut", r, new Vector3(tx, 1.06f, -11.12f), new Vector3(90f, 0f, 0f), 0.03f, 0.012f, lib.brassM);
        }
        Cyl("KeyCylinderRing", r, new Vector3(-0.27f, 1.17f, -11.16f), new Vector3(90f, 0f, 0f), 0.065f, 0.02f, lib.brassM);
        exploderLedMat = Mat(new Color(0.25f, 0.05f, 0.04f), null, 0.6f, 0f, 1.2f);
        Obj("ReadyLamp", r, sphMesh, new Vector3(0f, 1.1f, -11.16f), Vector3.zero, Vector3.one * 0.03f, exploderLedMat);
        Box("ShelterSign", r, new Vector3(0f, 2.0f, -9.75f), new Vector3(1.3f, 0.35f, 0.04f), Mat(ColGreen, null, 0.3f, 0f, 0.5f));

        Material keyM = Mat(new Color(0.95f, 0.75f, 0.1f), null, 0.5f, 0.6f);
        GameObject sock = Cyl("KeySocket", r, new Vector3(-0.27f, 1.17f, -11.15f), new Vector3(90f, 0f, 0f), 0.05f, 0.06f, mDark);
        keyObj = Cyl("FiringKey", r, new Vector3(-0.27f, 1.17f, -10.55f), new Vector3(90f, 0f, 0f), 0.02f, 0.14f, keyM).transform;
        hKey = AddHot(sock, "TAP: INSERT THE FIRING KEY", OnKeyTapped, keyM, 0.28f);

        Material hm = Mat(new Color(0.8f, 0.1f, 0.08f), null, 0.4f, 0f, 0f);
        GameObject hp = new GameObject("HandlePivot");
        hp.transform.SetParent(r, false);
        hp.transform.localPosition = new Vector3(0.27f, 1.16f, -11.15f);
        handleObj = hp.transform;
        GameObject lev = Cyl("Handle", hp.transform, new Vector3(0f, 0f, 0.18f), new Vector3(90f, 0f, 0f), 0.035f, 0.36f, hm);
        Cyl("TGrip", hp.transform, new Vector3(0f, 0f, 0.36f), new Vector3(0f, 0f, 90f), 0.03f, 0.22f, hm);
        hHandle = AddHot(lev, "TAP: OPERATE THE FIRING HANDLE", OnHandleTapped, hm, 0.28f);

        Material wm = Mat(new Color(0.9f, 0.45f, 0.05f), null, 0.3f, 0f, 0f);
        GameObject term = Box("Terminals", r, new Vector3(0f, 1.02f, -11.15f), new Vector3(0.2f, 0.1f, 0.1f), wm);
        wiresObj = term.transform;
        hWires = AddHot(term, "TAP: DISCONNECT AND SHORT-CIRCUIT THE WIRES", OnWiresTapped, wm, 0.22f);
    }

    // =================================================================
    //  FLOW
    // =================================================================
    IEnumerator Intro()
    {
        fade.color = Color.black;
        yield return Fade(fade, 1f, 0f, 1.1f);
        fade.raycastTarget = false;
        SetPhase(Phase.CircuitCheck, "PHASE 1  |  CIRCUIT CONTINUITY", "Walk to the galvanometer and TAP it to test the blasting circuit.");
        Guide(hGalv);
        Toast("Drag to look around. Tap glowing objects to interact.", ColYellow, 4f);
    }

    void SetPhase(Phase p, string title, string objective)
    {
        phase = p;
        phaseT.text = title;
        SetObjective(objective);
        UpdateBoard();
        if (BackendSync.Instance != null)
            BackendSync.Instance.LogEvent(p.ToString(), "phase", title, objective);
    }

    void SetObjective(string text)
    {
        objT.text = text;
        objGlowBoost = 1f;   // the objective plate flares whenever the task changes
    }

    void Violation(string msg)
    {
        violations++;
        Sfx(cBad, 0.8f);
        Buzz(Haptic.Invalid);
        PulseFlash(ColRed, 0.22f, 0.45f);
        Toast("PROCEDURE ERROR: " + msg, ColRed, 3.2f);
        UpdateBoard();
        if (BackendSync.Instance != null)
            BackendSync.Instance.LogEvent(phase.ToString(), "violation", "Procedure error", msg, "warning");
    }

    void Grade(int i, bool ok)
    {
        ledger[i].tried = true;
        ledger[i].pts = ok ? 1 : 0;
        if (BackendSync.Instance != null)
            BackendSync.Instance.LogEvent(phase.ToString(), "competency", ledger[i].label,
                                          ok ? "Competency demonstrated." : "Competency not demonstrated.",
                                          ok ? "success" : "warning", ok ? 1 : 0);
    }

    int Score() { int s = 0; foreach (Entry e in ledger) s += e.pts; return s; }

    // ---------- phase 1 ----------
    void OnGalvTapped()
    {
        if (busy || cardOpen) return;
        if (ledger[L_CIRCUIT].tried) { Toast("Circuit already tested. Continue the procedure.", ColMuted, 2f); return; }
        StartCoroutine(CircuitTest());
    }

    IEnumerator CircuitTest()
    {
        busy = true;
        circuitTesting = true;
        Guide();
        Buzz(Haptic.Probe);   // test leads touch the terminals
        Toast("Testing lead-in wires... needle deflecting.", ColBlue, 2.5f);
        Sfx(cBuzz, 0.6f);

        // Sweep, then a damped micro-fluctuation of +/- resistanceJitter that settles exactly
        // on circuitResistance, like a real needle galvanometer finding its rest point.
        const float sweep = 1.8f, settle = 1.4f;
        float seed = Random.value * 100f;
        for (float t = 0f; t < sweep + settle; t += Time.deltaTime)
        {
            float jitterAmp;
            float reading;
            if (t < sweep)
            {
                float k = t / sweep;
                float e = 1f - (1f - k) * (1f - k);
                jitterAmp = resistanceJitter;
                reading = Mathf.Lerp(12f, circuitResistance, e);
            }
            else
            {
                float k = Mathf.Clamp01((t - sweep) / settle);
                jitterAmp = resistanceJitter * (1f - k) * (1f - k);
                reading = circuitResistance;
            }
            float noise = (Mathf.PerlinNoise(seed, t * 9f) - 0.5f) * 2f;   // -1 .. 1
            liveOhm = Mathf.Max(0f, reading + noise * jitterAmp);
            needle.localRotation = Quaternion.Euler(0f, 0f, OhmToAngle(liveOhm));
            UpdateBoard();
            yield return null;
        }
        liveOhm = circuitResistance;
        needle.localRotation = Quaternion.Euler(0f, 0f, OhmToAngle(circuitResistance));
        circuitTesting = false;

        circuitOk = circuitResistance >= okMinOhm && circuitResistance <= okMaxOhm;
        Grade(L_CIRCUIT, circuitOk);
        Sfx(circuitOk ? cOk : cBad, 0.8f);
        Buzz(circuitOk ? Haptic.Success : Haptic.Alarm);
        PulseFlash(circuitOk ? ColGreen : ColRed, 0.18f, 0.5f);
        Toast(circuitOk ? "CONTINUITY PASSED: " + circuitResistance.ToString("0.0") + " ohm (inside " + Band() + ")."
                        : "CIRCUIT FAULT: " + circuitResistance.ToString("0.0") + " ohm is outside " + Band() + ".",
              circuitOk ? ColGreen : ColRed, 3f);
        UpdateBoard();
        yield return new WaitForSeconds(2.2f);
        busy = false;

        Quiz q = circuitOk
            ? new Quiz
            {
                tag = "TACTICAL DECISION  |  CIRCUIT TOLERANCE",
                text = "The galvanometer settles at " + circuitResistance.ToString("0.0") + " ohm. The approved tolerance band for this round is " + Band() + ". What does the reading tell you, and what is the next step?",
                opts = new[]
                {
                    "Inside " + Band() + ": continuity is proven. Clear and guard the danger zone before connecting the exploder",
                    "Above " + okMinOhm.ToString("0") + " ohm means earth leakage. Fire at once before it gets worse",
                    "Any reading under " + okMaxOhm.ToString("0") + " ohm means the face is safe, so clearance can be skipped"
                },
                ok = 0,
                why = "A reading inside " + Band() + " proves the detonator circuit is continuous with no break or short. It says nothing about people: clear and guard the danger zone first, then connect and fire from the shelter."
            }
            : new Quiz
            {
                tag = "TACTICAL DECISION  |  CIRCUIT FAULT",
                text = "The reading of " + circuitResistance.ToString("0.0") + " ohm is outside the " + Band() + " tolerance band (open circuit or earth leakage). What do you do?",
                opts = new[] { "Do not fire. Keep the exploder disconnected and trace the fault", "Fire anyway: most holes will still go off", "Add more explosive to compensate" },
                ok = 0,
                why = "Outside " + Band() + " the circuit is faulty and can misfire. Never fire it; locate and repair the fault with the exploder disconnected, then re-test."
            };
        Ask(q, ok =>
        {
            Grade(L_FAULT, ok);
            UpdateBoard();
            StartPhase2();
        });
    }

    string Band()
    {
        return okMinOhm.ToString("0.#") + " - " + okMaxOhm.ToString("0.#") + " ohm";
    }

    // ---------- phase 2 ----------
    void StartPhase2()
    {
        camGoal = new Vector3(0f, 1.65f, -3f);
        baseYawGoal = 0f; lookYaw = 0f; lookPitch = 0f;
        SetPhase(Phase.SirenClearance, "PHASE 2  |  SIREN & CLEARANCE", "Confirm all 3 sentry posts are clear, then sound the siren.");
        Guide(hPosts);
    }

    void OnPostTapped(int i)
    {
        if (cardOpen || phase != Phase.SirenClearance) { if (phase == Phase.CircuitCheck) Violation("Finish the circuit test first."); return; }
        if (postMats[i].GetColor("_BaseColor") == ColGreen) return;
        postMats[i].SetColor("_BaseColor", ColGreen);
        postMats[i].SetColor("_EmissionColor", ColGreen * 0.5f);
        hPosts[i].glow = ColGreen;
        postsCleared++;
        Sfx(cOk, 0.6f);
        Buzz(Haptic.Clear);
        PulseFlash(ColGreen, 0.14f, 0.4f);
        Toast("Sentry post " + (char)('A' + i) + ": area clear (" + postsCleared + "/3)", ColGreen, 2f);
        if (postsCleared == 3)
        {
            Grade(L_CLEAR, true);
            SetObjective("All posts clear. TAP the siren to give the warning signal.");
            Guide(hSiren);
        }
        UpdateBoard();
    }

    void OnSirenTapped()
    {
        if (busy || cardOpen) return;
        if (phase != Phase.SirenClearance) { if (!sirenDone) Violation("Clear the circuit check first."); return; }
        if (postsCleared < 3) { Violation("Sound the siren only after all sentry posts report clear."); return; }
        StartCoroutine(SirenRoutine());
    }

    IEnumerator SirenRoutine()
    {
        busy = true;
        Guide();
        StopFlash();
        Buzz(Haptic.Alarm);
        loopSrc.clip = cSiren; loopSrc.volume = 0.7f; loopSrc.Play();
        Toast("WARNING SIREN: Clear all persons beyond the danger radius!", ColYellow, 3.5f);
        for (float t = 0f; t < 3.5f; t += Time.deltaTime)
        {
            flash.color = new Color(ColRed.r, ColRed.g, ColRed.b, 0.12f * (0.5f + 0.5f * Mathf.Sin(t * 8f)));
            yield return null;
        }
        flash.color = Color.clear;
        loopSrc.Stop();
        sirenDone = true;
        busy = false;
        UpdateBoard();
        Ask(new Quiz
        {
            tag = "TACTICAL DECISION  |  DANGER RADIUS",
            text = "The siren has sounded. In this drill the danger zone is cleared to 300 m. When may people re-enter?",
            opts = new[] { "Only after the blast, the all-clear and the post-blast inspection", "As soon as the smoke thins", "Once the siren stops" },
            ok = 0,
            why = "Nobody re-enters until the shotfirer gives the all-clear after inspecting the face and the roof."
        }, ok =>
        {
            Grade(L_RADIUS, ok);
            StartPhase3();
        });
    }

    // ---------- phase 3 ----------
    void StartPhase3()
    {
        camGoal = new Vector3(0f, 1.62f, -8.6f);
        baseYawGoal = 180f; lookYaw = 0f; lookPitch = 5f;
        SetPhase(Phase.Detonation, "PHASE 3  |  DETONATION", "Take shelter at the exploder. TAP the key socket to insert the firing key.");
        Guide(hKey);
    }

    void OnKeyTapped()
    {
        if (busy || cardOpen) return;
        if (phase != Phase.Detonation) { Violation("The firing key is only used from the shelter, after clearance."); return; }
        if (keyIn) return;
        StartCoroutine(KeyRoutine());
    }

    IEnumerator KeyRoutine()
    {
        busy = true;
        Guide();
        Vector3 a = keyObj.localPosition, b = new Vector3(a.x, a.y, -11.05f);
        for (float t = 0f; t < 0.5f; t += Time.deltaTime) { keyObj.localPosition = Vector3.Lerp(a, b, t / 0.5f); yield return null; }
        keyObj.localPosition = b;
        Sfx(cClick, 1f);
        Buzz(Haptic.KeyTurn);
        PulseFlash(ColYellow, 0.14f, 0.4f);
        keyIn = true;
        busy = false;
        UpdateBoard();
        Toast("Key inserted and turned to ON. Exploder ARMED.", ColYellow, 2.5f);
        yield return new WaitForSeconds(1.2f);
        Ask(new Quiz
        {
            tag = "TACTICAL DECISION  |  PRE-FIRING CHECK",
            text = "The exploder is armed. What must you confirm before operating the firing handle?",
            opts = new[] { "All persons are clear, sentries have reported and the warning was given", "Only that the key turns smoothly", "That the shift is nearly over" },
            ok = 0,
            why = "Firing is irreversible. Confirm people, sentries and warning first, then fire."
        }, ok =>
        {
            preFireOk = true;
            Grade(L_PREFIRE, ok);
            SetObjective("TAP the firing handle to detonate.");
            Guide(hHandle);
        });
    }

    void OnHandleTapped()
    {
        if (busy || cardOpen) return;
        if (phase != Phase.Detonation || !keyIn) { Violation("Insert the key and complete the checks before firing."); return; }
        if (!preFireOk || fired) return;
        StartCoroutine(Detonation());
    }

    IEnumerator Detonation()
    {
        busy = true; fired = true;
        Guide();
        UpdateBoard();
        for (int i = 3; i >= 1; i--)
        {
            bigT.text = i.ToString();
            Sfx(cTick, 1f);
            Buzz(Haptic.Tick);
            yield return new WaitForSeconds(0.9f);
        }
        bigT.text = "";
        for (float t = 0f; t < 0.25f; t += Time.deltaTime) { handleObj.localRotation = Quaternion.Euler(Mathf.Lerp(0f, 55f, t / 0.25f), 0f, 0f); yield return null; }

        // Detonation: white flash + boom + heavy rumble haptic + camera shake, all on one frame.
        StopFlash();
        Sfx(cBoom, 1f);
        Buzz(Haptic.Detonation);
        StartCoroutine(AfterShock());
        shake = 0.5f;
        flash.color = new Color(1f, 0.95f, 0.8f, 0.9f);
        dust.Play();
        dust.Emit(160);
        if (dustMotes != null)
        {
            // The pressure wave stirs up the settled coal dust: the floating motes thicken for good.
            ParticleSystem.EmissionModule me = dustMotes.emission;
            me.rateOverTimeMultiplier *= 2.5f;
            dustMotes.Emit(60);
        }
        StartCoroutine(Flicker());
        RenderSettings.fogDensity = 0.07f;
        for (float t = 0f; t < 1f; t += Time.deltaTime) { flash.color = new Color(1f, 0.95f, 0.8f, 0.9f * (1f - t)); yield return null; }
        flash.color = Color.clear;
        yield return new WaitForSeconds(2.5f);
        RenderSettings.fogDensity = 0.04f;

        // Misfire lockdown: crimson pulse + alarm buzz + alarm haptic.
        Sfx(cBad, 1f);
        Buzz(Haptic.Alarm);
        PulseFlash(ColRed, 0.35f, 0.9f);
        misfireFx.SetActive(true);
        Toast("BLAST COMPLETE. WARNING: Misfire detected on charge #3!", ColRed, 4f);
        yield return new WaitForSeconds(2.5f);
        busy = false;
        SetPhase(Phase.Misfire, "PHASE 4  |  MISFIRE LOCKDOWN", "Disconnect the lead-in wires and short-circuit them at the exploder.");
        Guide(hWires);
    }

    // Second pressure wave through the strata ~0.45 s after the detonation rumble.
    IEnumerator AfterShock()
    {
        yield return new WaitForSeconds(0.45f);
        shake = Mathf.Max(shake, 0.3f);
        Buzz(Haptic.Impact);
    }

    IEnumerator Flicker()
    {
        for (int i = 0; i < 10; i++)
        {
            foreach (Light l in lamps) l.intensity = Random.Range(0.3f, 3f);
            yield return new WaitForSeconds(0.07f);
        }
        foreach (Light l in lamps) l.intensity = 3f;
    }

    // ---------- phase 4 ----------
    void OnWiresTapped()
    {
        if (busy || cardOpen) return;
        if (phase != Phase.Misfire) { Violation("Wires are only handled after a misfire is declared."); return; }
        if (shorted) return;
        shorted = true;
        Grade(L_SHORT, true);
        Guide();
        wiresObj.localScale = new Vector3(0.2f, 0.05f, 0.1f);
        Sfx(cOk, 0.8f);
        Buzz(Haptic.Clamp);
        PulseFlash(ColGreen, 0.16f, 0.45f);
        Toast("Wires disconnected and short-circuited. Key removed.", ColGreen, 3f);
        cooldownLeft = cooldownSeconds;
        cooling = true;
        cooldownGroup.alpha = 1f;
        SetObjective("Statutory waiting period in progress. Stay in the shelter. Do NOT approach the face.");
        UpdateBoard();
    }

    void UpdateCooldown(float dt)
    {
        if (!cooling) return;
        cooldownLeft -= dt;
        float f = Mathf.Clamp01(1f - cooldownLeft / Mathf.Max(0.01f, cooldownSeconds));
        cdFill.fillAmount = f;
        int s = Mathf.CeilToInt(Mathf.Max(0f, cooldownLeft));
        cdText.text = "WAITING PERIOD  " + (s / 60).ToString("00") + ":" + (s % 60).ToString("00");
        if (cooldownLeft > 0f) return;
        cooling = false; cooled = true;
        cooldownGroup.alpha = 0f;
        Sfx(cOk, 0.8f);
        Buzz(Haptic.Success);
        PulseFlash(ColGreen, 0.16f, 0.45f);
        Toast("Waiting period complete. You may now inspect the face.", ColGreen, 3f);
        camGoal = new Vector3(0f, 1.65f, 8.5f);
        baseYawGoal = 0f; lookYaw = 0f; lookPitch = 0f;
        SetObjective("Approach the face. TAP the misfired hole to inspect it.");
        Guide(hFace);
        UpdateBoard();
    }

    void OnFaceTapped()
    {
        if (busy || cardOpen) return;
        if (phase != Phase.Misfire || !shorted) { Violation("Short-circuit the wires before going near the face."); return; }
        if (!cooled) { Violation("Do not approach the face during the statutory waiting period."); return; }
        Guide();
        Ask(new Quiz
        {
            tag = "TACTICAL DECISION  |  MISFIRED HOLE",
            text = "Charge #3 has not fired. A colleague suggests drilling it out to save time. What is your response?",
            opts = new[] { "Refuse. Never drill into or pull out a misfired hole; follow the approved misfire procedure under supervision", "Drill carefully beside it at a slight angle", "Pull the leg wires and dig the stemming out by hand" },
            ok = 0,
            why = "A misfired charge is live. Never drill into it or pull its wires; deal with it only by the approved procedure."
        }, ok =>
        {
            Grade(L_MISFIRE, ok);
            StartCoroutine(Finish());
        });
    }

    IEnumerator Finish()
    {
        yield return new WaitForSeconds(0.4f);
        Grade(L_DISC, violations == 0);
        SetPhase(Phase.Debrief, "DEBRIEF  |  CERTIFICATE", "Drill complete.");
        ShowCert();
    }

    // =================================================================
    //  GUIDES / HINT / BOARD
    // =================================================================
    void Guide(params Hot[] hs)
    {
        foreach (Hot h in hotList) h.guide = false;
        foreach (Hot h in hs) if (h != null) h.guide = true;
    }

    void UpdateGuides()
    {
        float p = 0.5f + 0.5f * Mathf.Sin(Time.time * 5f);
        foreach (Hot h in hotList)
        {
            if (h.mat == null) continue;
            if (h.guide) { h.mat.SetColor("_EmissionColor", h.glow * (0.4f + 1.1f * p)); h.lit = true; }
            else if (h.lit) { h.mat.SetColor("_EmissionColor", h == hPosts[0] || h == hPosts[1] || h == hPosts[2] ? h.glow * 0.4f : Color.black); h.lit = false; }
        }
    }

    void UpdateHint()
    {
        string s = "";
        if (!cardOpen && !certOpen && Physics.Raycast(cam.transform.position, cam.transform.forward, out RaycastHit hit, 40f) && hots.TryGetValue(hit.collider, out Hot h))
            s = h.hint;
        if (hintT.text != s) hintT.text = s;
    }

    void UpdateBoard()
    {
        string circ;
        if (circuitTesting) circ = "<color=#38BDF8>" + liveOhm.ToString("0.00") + " ohm ...";
        else if (!ledger[L_CIRCUIT].tried) circ = "<color=#9FB0C4>NOT TESTED";
        else circ = circuitOk ? "<color=#10B981>" + circuitResistance.ToString("0.0") + " ohm OK" : "<color=#EF4444>" + circuitResistance.ToString("0.0") + " ohm FAULT";
        string area = "<color=" + (postsCleared == 3 ? "#10B981" : "#FBBF24") + ">posts " + postsCleared + "/3";
        string siren = sirenDone ? "<color=#10B981>SOUNDED" : "<color=#9FB0C4>OFF";
        string exp = fired ? "<color=#EF4444>FIRED" : (keyIn ? "<color=#FBBF24>ARMED" : "<color=#9FB0C4>SAFE");
        string mis = !fired ? "<color=#9FB0C4>-" : (cooled ? "<color=#10B981>WAIT DONE" : (shorted ? "<color=#FBBF24>COOLING" : "<color=#EF4444>HOLE #3"));
        if (exploderLedMat != null)
        {
            Color led = fired ? new Color(0.25f, 0.05f, 0.04f) : (keyIn ? ColYellow : new Color(0.06f, 0.35f, 0.2f));
            exploderLedMat.SetColor("_BaseColor", led);
            exploderLedMat.SetColor("_EmissionColor", led * 1.4f);
        }
        string err = violations == 0 ? "<color=#10B981>0" : "<color=#EF4444>" + violations;
        boardT.text = "CIRCUIT<pos=42%>" + circ + "</color>\nAREA<pos=42%>" + area + "</color>\nSIREN<pos=42%>" + siren + "</color>\nEXPLODER<pos=42%>" + exp + "</color>\nMISFIRE<pos=42%>" + mis + "</color>\nERRORS<pos=42%>" + err + "</color>";
    }

    void UpdateHud()
    {
        int s = Mathf.FloorToInt(elapsed);
        timerT.text = (s / 60).ToString("00") + ":" + (s % 60).ToString("00");
        scoreT.text = "SCORE " + Score() + " / " + ledger.Length;
    }

    // Active-objective border glow: steady amber breathing, flaring when the task changes.
    void UpdateObjectiveGlow(float dt)
    {
        if (objGlow == null) return;
        objGlowBoost = Mathf.MoveTowards(objGlowBoost, 0f, dt * 0.8f);
        float breathe = 0.5f + 0.5f * Mathf.Sin(Time.time * 3f);
        Color c = ColYellow;
        c.a = phase == Phase.Debrief ? 0f : Mathf.Clamp01(0.18f + 0.22f * breathe + 0.6f * objGlowBoost);
        objGlow.color = c;
    }

    // =================================================================
    //  INPUT
    // =================================================================
    void HandleInput()
    {
        if (!cardOpen && !certOpen) ApplyGyro(Time.deltaTime);
        Pointer p = Pointer.current;
        if (p == null) return;
        Vector2 pos = p.position.ReadValue();
        if (p.press.wasPressedThisFrame)
        {
            down = true; dragged = false; downPos = pos;
            downBlocked = cardOpen || certOpen || OverMenu(pos);
        }
        if (down && p.press.isPressed)
        {
            if ((pos - downPos).sqrMagnitude > 400f) dragged = true;
            if (dragged && !downBlocked)
            {
                Vector2 d = p.delta.ReadValue() * lookSensitivity * (1080f / Mathf.Max(1, Screen.width));
                lookYaw = Mathf.Clamp(lookYaw - d.x, -110f, 110f);
                lookPitch = Mathf.Clamp(lookPitch + d.y, -40f, 40f);
            }
        }
        if (down && p.press.wasReleasedThisFrame)
        {
            down = false;
            if (!dragged && !downBlocked) Tap(pos);
        }
    }

    // Gyroscope look, remapped for every screen orientation and added on top of drag-to-look.
    void ApplyGyro(float dt)
    {
        if (!useGyro || gyro == null || !gyro.enabled) return;
        Vector3 rv = gyro.angularVelocity.ReadValue();
        if (rv.sqrMagnitude < 0.0009f) return;
        float k = Mathf.Rad2Deg * dt * gyroSensitivity;
        float dy, dp;
        switch (Screen.orientation)
        {
            case ScreenOrientation.LandscapeLeft: dy = -rv.x * k; dp = rv.y * k; break;
            case ScreenOrientation.LandscapeRight: dy = rv.x * k; dp = -rv.y * k; break;
            case ScreenOrientation.PortraitUpsideDown: dy = rv.y * k; dp = rv.x * k; break;
            default: dy = -rv.y * k; dp = -rv.x * k; break;
        }
        lookYaw = Mathf.Clamp(lookYaw + dy, -110f, 110f);
        lookPitch = Mathf.Clamp(lookPitch + dp, -40f, 40f);
    }

    bool OverMenu(Vector2 pos) { return menuBtnRT != null && RectTransformUtility.RectangleContainsScreenPoint(menuBtnRT, pos, null); }

    void Tap(Vector2 pos)
    {
        Ray ray = cam.ScreenPointToRay(pos);
        if (Physics.Raycast(ray, out RaycastHit hit, 40f) && hots.TryGetValue(hit.collider, out Hot h)) { Sfx(cClick, 0.5f); h.tap(); }
    }

    // Shared by the on-screen MENU button and the Android BACK key.
    void RequestExit()
    {
        if (certOpen) return;
        if (Time.unscaledTime - lastBack < 2f)
        {
            if (BackendSync.Instance != null)
                BackendSync.Instance.AbandonSession("Exited via MENU/BACK before completing the blasting drill.",
                                                    Score(), ledger.Length, elapsed);
            LoadMenu();
            return;
        }
        lastBack = Time.unscaledTime;
        Buzz(Haptic.Tick);
        Toast("Tap MENU or BACK again to return to Dispatch", ColYellow, 2f);
    }

    void OpenSessionReport()
    {
        if (BackendSync.Instance == null) return;
        string url = BackendSync.Instance.GetReportUrl();
        if (string.IsNullOrEmpty(url))
        {
            Toast("No recorded session yet.", ColYellow, 2.5f);
            return;
        }
        Application.OpenURL(url);
        Toast("Opening session report in browser...", ColYellow, 2.5f);
    }

    void LoadMenu()
    {
        if (Application.CanStreamedLevelBeLoaded(mainMenuSceneName)) SceneManager.LoadScene(mainMenuSceneName);
        else Toast("Scene '" + mainMenuSceneName + "' is not in Build Profiles.", ColRed, 3f);
    }

    // =================================================================
    //  DECISION CARD
    // =================================================================
    System.Action<bool> cardDone;
    Quiz cardQuiz;
    int[] cardMap;
    bool cardOk;

    void Ask(Quiz q, System.Action<bool> done)
    {
        cardQuiz = q; cardDone = done; cardOpen = true;
        cardMap = new[] { 0, 1, 2 };
        for (int i = 2; i > 0; i--) { int j = Random.Range(0, i + 1); int t = cardMap[i]; cardMap[i] = cardMap[j]; cardMap[j] = t; }
        float w = Mathf.Min(980f, rootRT.rect.width - 48f);
        cardPanel.sizeDelta = new Vector2(w, 820f);
        cardTag.text = q.tag;
        cardText.text = q.text;
        cardResult.text = "";
        for (int i = 0; i < 3; i++)
        {
            optBtn[i].gameObject.SetActive(true);
            optTxt[i].text = (char)('A' + i) + ".  " + q.opts[cardMap[i]];
        }
        contBtn.gameObject.SetActive(false);
        cardRoot.SetActive(true);
        Buzz(Haptic.Tick);
    }

    void PickOption(int slot)
    {
        if (!cardOpen || contBtn.gameObject.activeSelf) return;
        bool ok = cardMap[slot] == cardQuiz.ok;
        cardOk = ok;
        Sfx(ok ? cOk : cBad, 0.8f);
        Buzz(ok ? Haptic.Confirm : Haptic.Warning);
        foreach (Button b in optBtn) b.gameObject.SetActive(false);
        cardResult.text = (ok ? "<color=#10B981><b>CORRECT</b></color>\n" : "<color=#EF4444><b>INCORRECT</b></color>\n") + cardQuiz.why;
        contBtn.gameObject.SetActive(true);

        if (BackendSync.Instance != null)
            BackendSync.Instance.LogEvent(phase.ToString(), "quiz", cardQuiz.tag,
                                          cardQuiz.text + "  |  Answer: " + cardQuiz.opts[cardMap[slot]],
                                          ok ? "success" : "warning", ok ? 1 : 0);
    }

    void CloseCard()
    {
        bool ok = cardOk;
        cardRoot.SetActive(false);
        cardOpen = false;
        System.Action<bool> d = cardDone;
        cardDone = null;
        if (d != null) d(ok);
        UpdateBoard();
    }

    // =================================================================
    //  CERTIFICATE + SAVE
    // =================================================================
    void ShowCert()
    {
        int sc = Score();
        float pct = sc / (float)ledger.Length;
        int pctInt = Mathf.RoundToInt(pct * 100f);
        bool pass = pct >= passPercent;
        Color verdict = pass ? ColGreen : ColRed;

        certStampText.text = pass ? "PASS" : "FAIL";
        certStampText.color = verdict;
        certStampFrame.color = verdict;
        certStatus.text = pass ? "<color=#10B981>COMPETENT  -  CLEARED FOR SUPERVISED SHOTFIRING PRACTICE</color>"
                               : "<color=#EF4444>NOT YET COMPETENT  -  RETRAINING REQUIRED</color>";

        int s = Mathf.FloorToInt(elapsed);
        certStats.text =
            "TRAINEE ID<pos=34%><b>" + traineeId + "</b>   <color=#9FB0C4>(" + traineeName + ")</color>\n" +
            "SCENARIO<pos=34%>02  -  CONTROLLED BLASTING & MISFIRE\n" +
            "FINAL SCORE<pos=34%><b>" + sc + " / " + ledger.Length + "</b>   <color=#" + (pass ? "10B981" : "EF4444") + "><b>" + pctInt + "%</b></color>   <color=#9FB0C4>(pass mark " + Mathf.RoundToInt(passPercent * 100f) + "%)</color>\n" +
            "DRILL TIME<pos=34%>" + (s / 60).ToString("00") + ":" + (s % 60).ToString("00") + "   |   ERRORS  " + violations + "\n" +
            "ISSUED<pos=34%>" + System.DateTime.Now.ToString("dd MMM yyyy  HH:mm");

        for (int i = 0; i < ledger.Length && i < certRowBadge.Length; i++)
        {
            bool ok = ledger[i].pts > 0;
            certRowBadge[i].text = ok ? "[PASS]" : "[FAIL]";
            certRowBadge[i].color = ok ? ColGreen : ColRed;
            certRowChip[i].color = ok ? ColGreen : ColRed;
        }

        bool cloud;
        string sync = SyncResult(sc, ledger.Length, pctInt, pass, out cloud);
        certSync.text = (cloud ? "RECORDED  -  " : "OFFLINE  -  ") + sync + "   |   TAP HERE FOR PDF REPORT";
        certSync.color = cloud ? ColGreen : ColYellow;
        certSyncLed.color = cloud ? ColGreen : ColYellow;
        certSyncPill.color = cloud ? new Color(0.18f, 0.835f, 0.451f, 0.12f) : new Color(0.988f, 0.78f, 0.129f, 0.12f);

        certPanel.sizeDelta = new Vector2(Mathf.Min(990f, rootRT.rect.width - 24f), Mathf.Min(1320f, rootRT.rect.height - 40f));
        certRoot.SetActive(true);
        certOpen = true;

        // Certificate issued: flash + chime + haptic signature.
        Sfx(pass ? cOk : cBad, 1f);
        Buzz(pass ? Haptic.Success : Haptic.Failure);
        PulseFlash(verdict, 0.25f, 0.7f);
        StartCoroutine(PopPanel(certPanel));
    }

    // Saves locally, then hands the result to BackendSync with the scenario code.
    string SyncResult(int sc, int total, int pct, bool pass, out bool cloud)
    {
        cloud = false;
        PlayerPrefs.SetInt("CMVR_Blasting_Score", sc);
        PlayerPrefs.SetInt("CMVR_Blasting_Max", total);
        PlayerPrefs.SetInt("CMVR_Blasting_Pct", pct);
        PlayerPrefs.SetInt("CMVR_Blasting_Pass", pass ? 1 : 0);
        PlayerPrefs.SetFloat("CMVR_Blasting_Time", elapsed);
        PlayerPrefs.SetString("CMVR_Blasting_TraineeId", traineeId);
        PlayerPrefs.SetString(LastScenarioPrefKey, scenarioCode);
        PlayerPrefs.Save();
        try
        {
            BackendSync sync = BackendSync.EnsureInstance();
            if (sync == null) return "Saved on this device. Backend not ready.";

            BackendSync.SessionCompetency[] competencies = new BackendSync.SessionCompetency[ledger.Length];
            for (int i = 0; i < ledger.Length; i++)
            {
                competencies[i] = new BackendSync.SessionCompetency
                {
                    code = "B" + (i + 1),
                    title = ledger[i].label,
                    correct = ledger[i].pts > 0,
                    points = ledger[i].pts,
                    maxPoints = 1,
                    note = ledger[i].tried ? (ledger[i].pts > 0 ? "Demonstrated." : "Not demonstrated.") : "Not attempted."
                };
            }

            sync.EnsureActiveSession(scenarioCode, "VR", "Controlled Blasting & Misfire Protocol", string.Empty);
            sync.EndSession(sc, total, elapsed, passPercent, pass, competencies,
                            "Blasting drill complete with " + violations + " procedure error(s).", violations);
            cloud = true;
            return "Session " + sync.ActiveSessionId + " recorded (" + scenarioCode + ", " + sc + "/" + total + ", " + pct + "%).";
        }
        catch (System.Exception e)
        {
            System.Exception inner = e.InnerException;
            return "Saved on this device. Sync failed: " + (inner != null ? inner.Message : e.Message);
        }
    }

    // =================================================================
    //  HUD BUILD
    // =================================================================
    void BuildHud()
    {
        GameObject cg = new GameObject("BlastingHUD");
        Canvas canvas = cg.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        CanvasScaler sc = cg.AddComponent<CanvasScaler>();
        sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1080f, 1920f);
        sc.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        sc.matchWidthOrHeight = 0.5f;
        cg.AddComponent<GraphicRaycaster>();
        rootRT = (RectTransform)cg.transform;

        safeRT = NewRect("SafeArea", rootRT);
        ApplySafeArea();
        Transform s = safeRT;

        // top bar
        Image bar = Pnl("TopBar", s, ColPanel);
        Strip(bar.rectTransform, 24, 24, 16, 150);
        RawImage st = Stripe(bar.transform, 12);
        BottomStrip(st.rectTransform, 22, 22, 12, 12);
        phaseT = Txt(bar.transform, "PHASE 1  |  CIRCUIT CONTINUITY", 38, ColYellow, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
        Strip(phaseT.rectTransform, 30, 300, 52, 56);
        TextMeshProUGUI t1 = Txt(bar.transform, "SCENARIO 02  |  BLASTING & MISFIRE  |  TRAINEE " + traineeId, 22, ColMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
        Strip(t1.rectTransform, 30, 300, 14, 34);
        timerT = Txt(bar.transform, "00:00", 46, ColBlue, TextAlignmentOptions.MidlineRight, FontStyles.Bold, false);
        Fixed(timerT.rectTransform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-26, -12), new Vector2(260, 60));
        scoreT = Txt(bar.transform, "SCORE 0 / 8", 24, ColBlue, TextAlignmentOptions.MidlineRight, FontStyles.Bold, false);
        Fixed(scoreT.rectTransform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-26, -76), new Vector2(260, 34));

        // objective (with breathing amber border glow)
        Image ob = Pnl("Objective", s, ColPanel);
        Strip(ob.rectTransform, 24, 24, 182, 104);
        objGlow = NewImg("ObjectiveGlow", ob.transform, new Color(ColYellow.r, ColYellow.g, ColYellow.b, 0.3f));
        objGlow.sprite = sprOutline; objGlow.type = Image.Type.Sliced;
        Fill(objGlow.rectTransform, -2, -2, -2, -2);
        Image chip = Pnl("Chip", ob.transform, new Color(0.988f, 0.78f, 0.129f, 0.2f));
        Fixed(chip.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(18, 0), new Vector2(170, 44));
        TextMeshProUGUI ct = Txt(chip.transform, "OBJECTIVE", 22, ColYellow, TextAlignmentOptions.Center, FontStyles.Bold, true);
        Fill(ct.rectTransform, 4, 2, 4, 2);
        objT = Txt(ob.transform, "", 27, Color.white, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
        Fill(objT.rectTransform, 206, 6, 20, 6);

        // blast console board
        Image bd = Pnl("Board", s, ColPanel);
        Fixed(bd.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(24, -302), new Vector2(430, 224));
        TextMeshProUGUI bt = Txt(bd.transform, "BLAST CONSOLE", 22, ColBlue, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, false);
        Strip(bt.rectTransform, 20, 20, 10, 32);
        boardT = Txt(bd.transform, "", 25, ColText, TextAlignmentOptions.TopLeft, FontStyles.Normal, false);
        boardT.lineSpacing = 8f;
        Fill(boardT.rectTransform, 20, 8, 12, 48);

        // menu button (48 dp minimum)
        Button mb = Btn("MenuBtn", s, "MENU", ColRedBtn, 26, RequestExit);
        menuBtnRT = (RectTransform)mb.transform;
        Fixed(menuBtnRT, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-24, -302), new Vector2(170, TouchMin));

        // crosshair + hint
        Image dot = NewImg("Cross", s, new Color(1f, 1f, 1f, 0.7f));
        Fixed(dot.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(10, 10));
        hintT = Txt(s, "", 30, ColYellow, TextAlignmentOptions.Center, FontStyles.Bold, true);
        Fixed(hintT.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -80), new Vector2(980, 54));

        // cooldown panel
        Image cd = Pnl("Cooldown", s, ColPanel);
        Fixed(cd.rectTransform, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 250), new Vector2(940, 100));
        cooldownGroup = cd.gameObject.AddComponent<CanvasGroup>();
        cooldownGroup.alpha = 0f; cooldownGroup.blocksRaycasts = false;
        cdText = Txt(cd.transform, "", 28, ColBlue, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
        Strip(cdText.rectTransform, 24, 24, 10, 42);
        Image track = NewImg("Track", cd.transform, new Color(1f, 1f, 1f, 0.12f));
        BottomStrip(track.rectTransform, 24, 24, 16, 20);
        cdFill = NewImg("Fill", track.transform, ColYellow);
        Fill(cdFill.rectTransform, 0, 0, 0, 0);
        cdFill.sprite = sprRound;                      // Filled images need a sprite
        cdFill.type = Image.Type.Filled;
        cdFill.fillMethod = Image.FillMethod.Horizontal;
        cdFill.fillAmount = 0f;

        // toast
        Image ts = Pnl("Toast", s, new Color(0.043f, 0.067f, 0.102f, 0.95f));
        Fixed(ts.rectTransform, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 130), new Vector2(940, 96));
        toastGroup = ts.gameObject.AddComponent<CanvasGroup>();
        toastGroup.alpha = 0f; toastGroup.blocksRaycasts = false;
        toastEdge = NewImg("ToastEdge", ts.transform, ColYellow);
        toastEdge.rectTransform.anchorMin = new Vector2(0f, 0f);
        toastEdge.rectTransform.anchorMax = new Vector2(0f, 1f);
        toastEdge.rectTransform.offsetMin = new Vector2(0f, 12f);
        toastEdge.rectTransform.offsetMax = new Vector2(8f, -12f);
        toastT = Txt(ts.transform, "", 27, Color.white, TextAlignmentOptions.Center, FontStyles.Bold, true);
        Fill(toastT.rectTransform, 24, 6, 20, 6);

        // big countdown, flash, fade (root level)
        bigT = Txt(rootRT, "", 220, ColYellow, TextAlignmentOptions.Center, FontStyles.Bold, false);
        Fixed(bigT.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(600, 300));
        flash = NewImg("Flash", rootRT, Color.clear);
        Fill(flash.rectTransform, 0, 0, 0, 0);
        fade = NewImg("Fade", rootRT, Color.black);
        Fill(fade.rectTransform, 0, 0, 0, 0);
        fade.raycastTarget = true;
        UpdateBoard();
    }

    void BuildCard()
    {
        cardRoot = new GameObject("DecisionCard", typeof(RectTransform));
        cardRoot.transform.SetParent(rootRT, false);
        Fill((RectTransform)cardRoot.transform, 0, 0, 0, 0);
        Image dim = NewImg("Dim", cardRoot.transform, new Color(0f, 0f, 0f, 0.75f));
        Fill(dim.rectTransform, 0, 0, 0, 0);
        dim.raycastTarget = true;
        Image panel = Pnl("Panel", cardRoot.transform, new Color(0.043f, 0.067f, 0.102f, 0.97f));
        panel.raycastTarget = true;
        cardPanel = panel.rectTransform;
        Fixed(cardPanel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(980, 820));
        RawImage st = Stripe(panel.transform, 14);
        Strip(st.rectTransform, 22, 22, 14, 14);

        cardTag = Txt(panel.transform, "", 24, ColYellow, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
        Strip(cardTag.rectTransform, 36, 36, 40, 40);
        cardText = Txt(panel.transform, "", 30, Color.white, TextAlignmentOptions.TopLeft, FontStyles.Normal, true);
        Strip(cardText.rectTransform, 36, 36, 96, 220);
        for (int i = 0; i < 3; i++)
        {
            int slot = i;
            optBtn[i] = Btn("Opt" + i, panel.transform, "", ColPanel2, 27, () => PickOption(slot));
            Strip((RectTransform)optBtn[i].transform, 36, 36, 330 + i * 140, 128);
            optTxt[i] = optBtn[i].GetComponentInChildren<TextMeshProUGUI>();
            optTxt[i].alignment = TextAlignmentOptions.MidlineLeft;
            optTxt[i].fontStyle = FontStyles.Normal;
            optTxt[i].textWrappingMode = TextWrappingModes.Normal;
            Fill(optTxt[i].rectTransform, 22, 6, 22, 6);
        }
        cardResult = Txt(panel.transform, "", 29, ColText, TextAlignmentOptions.TopLeft, FontStyles.Normal, true);
        Strip(cardResult.rectTransform, 36, 36, 330, 300);
        contBtn = Btn("Continue", panel.transform, "CONTINUE", ColGreenBtn, 30, CloseCard);
        BottomStrip((RectTransform)contBtn.transform, 240, 240, 30, TouchMin);
        cardRoot.SetActive(false);
    }

    // DGMS Competency Assessment Certificate (matches Scenario 01's debrief layout language).
    void BuildCert()
    {
        certRoot = new GameObject("Certificate", typeof(RectTransform));
        certRoot.transform.SetParent(rootRT, false);
        Fill((RectTransform)certRoot.transform, 0, 0, 0, 0);
        Image dim = NewImg("Dim", certRoot.transform, new Color(0.01f, 0.012f, 0.015f, 0.9f));
        Fill(dim.rectTransform, 0, 0, 0, 0);
        dim.raycastTarget = true;
        Image panel = Pnl("Panel", certRoot.transform, new Color(0.043f, 0.067f, 0.102f, 0.97f));
        panel.raycastTarget = true;
        certPanel = panel.rectTransform;
        Fixed(certPanel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(990, 1320));
        Transform p = panel.transform;
        RawImage st = Stripe(p, 16);
        Strip(st.rectTransform, 22, 22, 16, 16);

        TextMeshProUGUI org = Txt(p, "DIRECTORATE GENERAL OF MINES SAFETY  -  TRAINING SIMULATION", 20, ColMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
        Strip(org.rectTransform, 40, 320, 46, 28);
        TextMeshProUGUI t = Txt(p, "DGMS COMPETENCY ASSESSMENT CERTIFICATE", 38, ColYellow, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
        Strip(t.rectTransform, 40, 320, 78, 56);
        TextMeshProUGUI t2 = Txt(p, "SCENARIO 02  |  CONTROLLED BLASTING & MISFIRE PROTOCOL", 23, ColBlue, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
        Strip(t2.rectTransform, 40, 320, 136, 34);

        // PASS / FAIL stamp, tilted like an inked seal.
        RectTransform stamp = NewRect("Stamp", p);
        Fixed(stamp, new Vector2(1, 1), new Vector2(0.5f, 0.5f), new Vector2(-170, -108), new Vector2(250, 118));
        stamp.localRotation = Quaternion.Euler(0f, 0f, 6f);
        certStampFrame = stamp.gameObject.AddComponent<Image>();
        certStampFrame.sprite = sprOutline; certStampFrame.type = Image.Type.Sliced;
        certStampFrame.color = ColGreen; certStampFrame.raycastTarget = false;
        Image stampInner = NewImg("Inner", stamp, new Color(1f, 1f, 1f, 0.22f));
        stampInner.sprite = sprOutline; stampInner.type = Image.Type.Sliced;
        Fill(stampInner.rectTransform, 8, 8, 8, 8);
        certStampText = Txt(stamp, "", 60, ColGreen, TextAlignmentOptions.Center, FontStyles.Bold, true);
        Fill(certStampText.rectTransform, 12, 6, 12, 6);

        certStatus = Txt(p, "", 26, Color.white, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
        Strip(certStatus.rectTransform, 40, 40, 184, 40);

        Image statsBox = Pnl("StatsBox", p, new Color(1f, 1f, 1f, 0.035f));
        Strip(statsBox.rectTransform, 36, 36, 234, 236);
        certStats = Txt(statsBox.transform, "", 25, ColText, TextAlignmentOptions.TopLeft, FontStyles.Normal, true);
        certStats.lineSpacing = 10f;
        Fill(certStats.rectTransform, 22, 14, 18, 16);

        TextMeshProUGUI lh = Txt(p, "COMPETENCY BREAKDOWN", 21, ColBlue, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, false);
        Strip(lh.rectTransform, 40, 40, 482, 32);
        for (int i = 0; i < ledger.Length; i++)
        {
            Image row = Pnl("Row" + i, p, new Color(1f, 1f, 1f, 0.03f));
            Strip(row.rectTransform, 36, 36, 520 + i * 66, 60);
            certRowChip[i] = NewImg("Chip", row.transform, ColMuted);
            certRowChip[i].sprite = sprRound; certRowChip[i].type = Image.Type.Sliced;
            Fixed(certRowChip[i].rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(12, 0), new Vector2(8, 40));
            TextMeshProUGUI code = Txt(row.transform, "B" + (i + 1), 20, ColMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, false);
            Fixed(code.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(30, 0), new Vector2(54, 40));
            TextMeshProUGUI label = Txt(row.transform, ledger[i].label, 23, ColText, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
            label.rectTransform.anchorMin = new Vector2(0f, 0f);
            label.rectTransform.anchorMax = new Vector2(1f, 1f);
            label.rectTransform.offsetMin = new Vector2(88f, 4f);
            label.rectTransform.offsetMax = new Vector2(-150f, -4f);
            certRowBadge[i] = Txt(row.transform, "", 24, ColMuted, TextAlignmentOptions.MidlineRight, FontStyles.Bold, false);
            Fixed(certRowBadge[i].rectTransform, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-18, 0), new Vector2(130, 44));
        }

        // Offline / cloud sync status pill.
        certSyncPill = Pnl("SyncPill", p, new Color(1f, 1f, 1f, 0.06f));
        Strip(certSyncPill.rectTransform, 36, 36, 1056, 64);
        certSyncLed = NewImg("SyncLed", certSyncPill.transform, ColYellow);
        certSyncLed.sprite = sprRound; certSyncLed.type = Image.Type.Sliced;
        Fixed(certSyncLed.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(18, 0), new Vector2(18, 18));
        certSync = Txt(certSyncPill.transform, "", 20, ColYellow, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
        Fill(certSync.rectTransform, 48, 4, 16, 4);

        // One-tap PDF report link on the certificate's telemetry pill.
        Button certReportBtn = certSyncPill.gameObject.AddComponent<Button>();
        certReportBtn.targetGraphic = certSyncPill;
        certReportBtn.transition = Selectable.Transition.None;
        certReportBtn.onClick.AddListener(OpenSessionReport);

        Button retry = Btn("Retry", p, "RETRY DRILL", ColCyanBtn, 28, () => SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex));
        RectTransform rr = (RectTransform)retry.transform;
        rr.anchorMin = new Vector2(0f, 0f); rr.anchorMax = new Vector2(0.5f, 0f);
        rr.offsetMin = new Vector2(36f, 36f); rr.offsetMax = new Vector2(-9f, 36f + TouchMin + 10f);
        Button ret = Btn("Return", p, "RETURN TO DISPATCH", ColGreenBtn, 28, LoadMenu);
        RectTransform rt = (RectTransform)ret.transform;
        rt.anchorMin = new Vector2(0.5f, 0f); rt.anchorMax = new Vector2(1f, 0f);
        rt.offsetMin = new Vector2(9f, 36f); rt.offsetMax = new Vector2(-36f, 36f + TouchMin + 10f);
        certRoot.SetActive(false);
    }

    IEnumerator PopPanel(RectTransform t)
    {
        for (float a = 0f; a < 1f; a += Time.unscaledDeltaTime / 0.22f)
        {
            float e = 1f - Mathf.Pow(1f - Mathf.Clamp01(a), 3f);
            t.localScale = Vector3.one * Mathf.Lerp(0.92f, 1f, e);
            yield return null;
        }
        t.localScale = Vector3.one;
    }

    // =================================================================
    //  FEEDBACK HELPERS (visual pulse + press spring)
    // =================================================================
    void PulseFlash(Color c, float alpha, float seconds)
    {
        if (flash == null) return;
        StopFlash();
        flashCo = StartCoroutine(PulseFlashRoutine(c, alpha, seconds));
    }

    void StopFlash()
    {
        if (flashCo != null) { StopCoroutine(flashCo); flashCo = null; }
        if (flash != null) flash.color = Color.clear;
    }

    IEnumerator PulseFlashRoutine(Color c, float alpha, float seconds)
    {
        for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
        {
            float k = 1f - t / seconds;
            flash.color = new Color(c.r, c.g, c.b, alpha * k * k);
            yield return null;
        }
        flash.color = Color.clear;
        flashCo = null;
    }

    void AttachPressFx(Selectable sel)
    {
        PressFx fx = new PressFx { rt = (RectTransform)sel.transform, sel = sel };
        pressFx.Add(fx);
        EventTrigger et = sel.gameObject.AddComponent<EventTrigger>();
        AddTrigger(et, EventTriggerType.PointerDown, _ => { if (fx.sel != null && fx.sel.IsInteractable()) { fx.down = true; Buzz(Haptic.Tick); } });
        AddTrigger(et, EventTriggerType.PointerUp, _ => fx.down = false);
        AddTrigger(et, EventTriggerType.PointerExit, _ => fx.down = false);
    }

    static void AddTrigger(EventTrigger et, EventTriggerType type, UnityEngine.Events.UnityAction<BaseEventData> cb)
    {
        EventTrigger.Entry e = new EventTrigger.Entry { eventID = type };
        e.callback.AddListener(cb);
        et.triggers.Add(e);
    }

    void UpdatePressFx(float dt)
    {
        dt = Mathf.Min(dt, 0.05f);
        for (int i = pressFx.Count - 1; i >= 0; i--)
        {
            PressFx fx = pressFx[i];
            if (fx.rt == null) { pressFx.RemoveAt(i); continue; }
            if (!fx.rt.gameObject.activeInHierarchy) { fx.down = false; fx.k = 1f; fx.v = 0f; fx.rt.localScale = Vector3.one; continue; }
            float target = fx.down ? 0.96f : 1f;
            fx.v += (target - fx.k) * 340f * dt;
            fx.v *= Mathf.Exp(-20f * dt);
            fx.k += fx.v * dt;
            if (!fx.down && Mathf.Abs(fx.k - 1f) < 0.0005f && Mathf.Abs(fx.v) < 0.001f) { fx.k = 1f; fx.v = 0f; }
            fx.rt.localScale = new Vector3(fx.k, fx.k, 1f);
        }
    }

    // =================================================================
    //  HAPTICS (Android VibrationEffect waveforms; Handheld.Vibrate fallback)
    // =================================================================
#if UNITY_ANDROID && !UNITY_EDITOR
    static AndroidJavaObject androidVibrator;
    static int androidApi = -1;
    static bool androidHapticsDead;
#endif

    static void HapticPattern(Haptic kind, out long[] timings, out int[] amps)
    {
        switch (kind)
        {
            case Haptic.Tick:       timings = new long[] { 0, 16 };                          amps = new int[] { 0, 100 }; break;
            case Haptic.Confirm:    timings = new long[] { 0, 25, 40, 35 };                  amps = new int[] { 0, 150, 0, 215 }; break;                  // correct decision
            case Haptic.Warning:    timings = new long[] { 0, 60, 50, 60, 50, 120 };         amps = new int[] { 0, 190, 0, 190, 0, 255 }; break;          // wrong decision
            case Haptic.Impact:     timings = new long[] { 0, 90, 20, 160, 30, 120 };        amps = new int[] { 0, 255, 0, 210, 0, 140 }; break;          // pressure wave
            case Haptic.Probe:      timings = new long[] { 0, 12, 40, 12, 40, 14 };          amps = new int[] { 0, 90, 0, 130, 0, 160 }; break;           // test-lead contact crackle
            case Haptic.Clear:      timings = new long[] { 0, 30, 60, 60 };                  amps = new int[] { 0, 160, 0, 220 }; break;                  // sentry "all clear"
            case Haptic.KeyTurn:    timings = new long[] { 0, 35, 30, 90 };                  amps = new int[] { 0, 255, 0, 170 }; break;                  // click + detent
            case Haptic.Detonation: timings = new long[] { 0, 140, 30, 200, 40, 240, 50, 320 }; amps = new int[] { 0, 255, 0, 235, 0, 180, 0, 110 }; break; // heavy decaying rumble
            case Haptic.Clamp:      timings = new long[] { 0, 22, 35, 26 };                  amps = new int[] { 0, 200, 0, 255 }; break;                  // crocodile clip bite
            case Haptic.Invalid:    timings = new long[] { 0, 45, 60, 45, 60, 45 };          amps = new int[] { 0, 200, 0, 200, 0, 200 }; break;
            case Haptic.Alarm:      timings = new long[] { 0, 80, 60, 80, 60, 80 };          amps = new int[] { 0, 255, 0, 255, 0, 255 }; break;
            case Haptic.Success:    timings = new long[] { 0, 30, 45, 30, 45, 70 };          amps = new int[] { 0, 170, 0, 200, 0, 255 }; break;
            default:                timings = new long[] { 0, 260 };                         amps = new int[] { 0, 255 }; break;                          // Failure
        }
    }

    void Buzz(Haptic kind)
    {
        if (!enableHaptics) return;
#if UNITY_ANDROID && !UNITY_EDITOR
        if (androidHapticsDead) { if (kind != Haptic.Tick) Handheld.Vibrate(); return; }
        try
        {
            if (androidApi < 0)
                using (AndroidJavaClass build = new AndroidJavaClass("android.os.Build$VERSION"))
                    androidApi = build.GetStatic<int>("SDK_INT");
            if (androidVibrator == null)
                using (AndroidJavaClass player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (AndroidJavaObject activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                    androidVibrator = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
            if (androidVibrator == null) { androidHapticsDead = true; Handheld.Vibrate(); return; }

            long[] timings;
            int[] amps;
            HapticPattern(kind, out timings, out amps);
            if (androidApi >= 26)
            {
                using (AndroidJavaClass fx = new AndroidJavaClass("android.os.VibrationEffect"))
                using (AndroidJavaObject effect = fx.CallStatic<AndroidJavaObject>("createWaveform", timings, amps, -1))
                    androidVibrator.Call("vibrate", effect);
            }
            else androidVibrator.Call("vibrate", timings, -1);
        }
        catch (System.Exception e)
        {
            androidHapticsDead = true;
            Debug.LogWarning("[BlastingSimulationManager] Haptics unavailable, falling back: " + e.Message);
            Handheld.Vibrate();
        }
#elif UNITY_IOS && !UNITY_EDITOR
        if (kind != Haptic.Tick) Handheld.Vibrate();
#else
        // Editor / desktop: keep the signature referenced so every build target compiles warning-free.
        long[] timings;
        int[] amps;
        HapticPattern(kind, out timings, out amps);
#endif
    }

    // =================================================================
    //  UI TOOLKIT
    // =================================================================
    RectTransform NewRect(string n, Transform p)
    {
        GameObject g = new GameObject(n, typeof(RectTransform));
        g.transform.SetParent(p, false);
        return (RectTransform)g.transform;
    }

    static void Fill(RectTransform rt, float l, float b, float r, float t)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(l, b); rt.offsetMax = new Vector2(-r, -t);
    }

    static void Strip(RectTransform rt, float l, float r, float top, float h)
    {
        rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f);
        rt.offsetMin = new Vector2(l, -top - h); rt.offsetMax = new Vector2(-r, -top);
    }

    static void BottomStrip(RectTransform rt, float l, float r, float bottom, float h)
    {
        rt.anchorMin = new Vector2(0f, 0f); rt.anchorMax = new Vector2(1f, 0f);
        rt.offsetMin = new Vector2(l, bottom); rt.offsetMax = new Vector2(-r, bottom + h);
    }

    static void Fixed(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = anchor; rt.anchorMax = anchor; rt.pivot = pivot;
        rt.anchoredPosition = pos; rt.sizeDelta = size;
    }

    Image NewImg(string n, Transform p, Color c)
    {
        Image i = NewRect(n, p).gameObject.AddComponent<Image>();
        i.color = c; i.raycastTarget = false;
        return i;
    }

    // Graphite plate + machined bevel outline.
    Image Pnl(string n, Transform p, Color c)
    {
        Image i = NewImg(n, p, c);
        i.sprite = sprRound; i.type = Image.Type.Sliced;
        Image edge = NewImg("Bevel", i.transform, ColEdge);
        edge.sprite = sprOutline; edge.type = Image.Type.Sliced;
        Fill(edge.rectTransform, 0, 0, 0, 0);
        // Subtle top-edge specular highlight of the frosted glass.
        Image spec = NewImg("Specular", i.transform, new Color(1f, 1f, 1f, 0.09f));
        Strip(spec.rectTransform, 18, 18, 1.5f, 2f);
        return i;
    }

    RawImage Stripe(Transform p, float h)
    {
        RawImage r = NewRect("Stripe", p).gameObject.AddComponent<RawImage>();
        r.texture = stripeTex; r.uvRect = new Rect(0f, 0f, 1f, 1f);
        r.color = new Color(ColYellow.r, ColYellow.g, ColYellow.b, 0.85f); r.raycastTarget = false;
        return r;
    }

    TextMeshProUGUI Txt(Transform p, string s, float size, Color c, TextAlignmentOptions a, FontStyles st, bool fit)
    {
        TextMeshProUGUI t = NewRect("Text", p).gameObject.AddComponent<TextMeshProUGUI>();
        t.text = s; t.fontSize = size; t.color = c; t.alignment = a; t.fontStyle = st;
        t.raycastTarget = false; t.richText = true;
        t.overflowMode = TextOverflowModes.Ellipsis;
        if (fit) { t.enableAutoSizing = true; t.fontSizeMax = size; t.fontSizeMin = Mathf.Max(16f, size * 0.6f); }
        return t;
    }

    Button Btn(string n, Transform p, string label, Color bg, float fs, UnityEngine.Events.UnityAction onClick)
    {
        Image img = Pnl(n, p, bg);
        img.raycastTarget = true;
        Button b = img.gameObject.AddComponent<Button>();
        b.targetGraphic = img;
        ColorBlock cb = b.colors;
        cb.normalColor = Color.white; cb.highlightedColor = Color.white; cb.selectedColor = Color.white;
        cb.pressedColor = new Color(0.74f, 0.74f, 0.74f, 1f);
        cb.disabledColor = new Color(0.45f, 0.45f, 0.45f, 0.7f);
        cb.fadeDuration = 0.08f;
        b.colors = cb;
        Navigation nav = b.navigation;
        nav.mode = Navigation.Mode.None;
        b.navigation = nav;
        b.onClick.AddListener(onClick);
        TextMeshProUGUI t = Txt(img.transform, label, fs, Color.white, TextAlignmentOptions.Center, FontStyles.Bold, true);
        Fill(t.rectTransform, 12, 4, 12, 4);
        AttachPressFx(b);
        return b;
    }

    void ApplySafeArea()
    {
        lastSafe = Screen.safeArea; lastW = Screen.width; lastH = Screen.height;
        if (safeRT == null || lastW <= 0 || lastH <= 0) return;
        Vector2 min = lastSafe.position, max = lastSafe.position + lastSafe.size;
        safeRT.anchorMin = new Vector2(min.x / lastW, min.y / lastH);
        safeRT.anchorMax = new Vector2(max.x / lastW, max.y / lastH);
        safeRT.offsetMin = Vector2.zero; safeRT.offsetMax = Vector2.zero;
    }

    void Toast(string msg, Color c, float secs)
    {
        if (toastCo != null) StopCoroutine(toastCo);
        toastCo = StartCoroutine(ToastRoutine(msg, c, secs));
    }

    IEnumerator ToastRoutine(string msg, Color c, float secs)
    {
        toastT.text = msg; toastT.color = c;
        if (toastEdge != null) toastEdge.color = c;
        yield return Fade(toastGroup, toastGroup.alpha, 1f, 0.15f);
        yield return new WaitForSeconds(secs);
        yield return Fade(toastGroup, 1f, 0f, 0.3f);
        toastCo = null;
    }

    IEnumerator Fade(CanvasGroup g, float from, float to, float dur)
    {
        for (float t = 0f; t < dur; t += Time.unscaledDeltaTime) { g.alpha = Mathf.Lerp(from, to, t / dur); yield return null; }
        g.alpha = to;
    }

    IEnumerator Fade(Image img, float from, float to, float dur)
    {
        Color c = img.color;
        for (float t = 0f; t < dur; t += Time.unscaledDeltaTime) { c.a = Mathf.Lerp(from, to, t / dur); img.color = c; yield return null; }
        c.a = to; img.color = c;
    }

    // =================================================================
    //  PROCEDURAL TEXTURES / SPRITES (callers register them with Track)
    // =================================================================
    static Texture2D SoftTex()
    {
        Texture2D t = new Texture2D(64, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "BlastSoft (runtime)" };
        Color32[] px = new Color32[64 * 64];
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                float r = Mathf.Sqrt((x - 31.5f) * (x - 31.5f) + (y - 31.5f) * (y - 31.5f)) / 32f;
                float a = Mathf.Pow(Mathf.Clamp01(1f - r), 2f);
                px[y * 64 + x] = new Color(1f, 1f, 1f, a);
            }
        t.SetPixels32(px);
        t.Apply(false, false);
        return t;
    }

    // Glowing accent hairline (replaces the old yellow/black hazard stripes): bright core
    // fading towards both ends and softly across its height.
    static Texture2D StripeTex()
    {
        const int W = 128, H = 16;
        Texture2D t = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "BlastAccent (runtime)" };
        Color32[] px = new Color32[W * H];
        for (int j = 0; j < H; j++)
            for (int i = 0; i < W; i++)
            {
                float across = 1f - Mathf.Abs((j + 0.5f) / H - 0.5f) * 2f;
                float along = Mathf.Sin(Mathf.PI * (i + 0.5f) / W);
                float a = Mathf.Pow(across, 3f) * Mathf.Pow(along, 0.6f);
                px[j * W + i] = new Color(1f, 1f, 1f, a);
            }
        t.SetPixels32(px);
        t.Apply(false, false);
        return t;
    }

    // Rounded rectangle; outline > 0 draws only a ring of that thickness (machined bevel / stamp frame).
    static Sprite RoundSprite(int size, int radius, int border, float outline)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "BlastRound (runtime)" };
        Color32[] px = new Color32[size * size];
        float half = size * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float qx = Mathf.Abs(x + 0.5f - half) - (half - radius);
                float qy = Mathf.Abs(y + 0.5f - half) - (half - radius);
                float d = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
                float a = Mathf.Clamp01(0.5f - d);
                if (outline > 0f) a = Mathf.Clamp01(Mathf.Min(0.5f - d, d + outline + 0.5f));
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(border, border, border, border));
    }

    // =================================================================
    //  PROCEDURAL AUDIO (clips registered with Track)
    // =================================================================
    const int SR = 22050;

    AudioClip Tone(string n, float sec, System.Func<float, float> f)
    {
        float[] d = new float[Mathf.CeilToInt(SR * sec)];
        for (int i = 0; i < d.Length; i++) d[i] = Mathf.Clamp(f(i / (float)SR), -1f, 1f);
        AudioClip c = AudioClip.Create(n, d.Length, 1, SR, false);
        c.SetData(d, 0);
        return Track(c);
    }

    void BuildAudio()
    {
        sfx = NewSrc("Sfx", false);
        loopSrc = NewSrc("Loop", true);
        const float tp = 6.2831853f;
        cClick = Tone("click", 0.07f, t => Mathf.Sin(tp * 1400f * t) * Mathf.Exp(-t * 50f) * 0.6f);
        cOk = Tone("ok", 0.4f, t => (Mathf.Sin(tp * 660f * t) + (t > 0.15f ? Mathf.Sin(tp * 990f * (t - 0.15f)) : 0f)) * Mathf.Exp(-t * 6f) * 0.4f);
        cBad = Tone("bad", 0.45f, t => Mathf.Sign(Mathf.Sin(tp * 150f * t)) * Mathf.Exp(-t * 5f) * 0.3f);
        cTick = Tone("tick", 0.12f, t => Mathf.Sin(tp * 900f * t) * Mathf.Exp(-t * 35f) * 0.6f);
        cBuzz = Tone("buzz", 1.8f, t => Mathf.Sin(tp * 120f * t) * 0.15f * (0.6f + 0.4f * Mathf.Sin(tp * 9f * t)));
        cSiren = Tone("siren", 2f, t => Mathf.Sin(tp * (800f * t + 350f / (tp * 0.5f) * (1f - Mathf.Cos(tp * 0.5f * t)))) * 0.45f);
        float lp = 0f;
        cBoom = Tone("boom", 3.5f, t =>
        {
            lp += (Random.value * 2f - 1f - lp) * 0.08f;
            float env = Mathf.Clamp01(t / 0.02f) * Mathf.Exp(-t * 1.1f);
            return (lp * 2.2f + Mathf.Sin(tp * (48f - 8f * t) * t) * 0.8f) * env;
        });
    }

    AudioSource NewSrc(string n, bool loop)
    {
        GameObject g = new GameObject(n);
        g.transform.SetParent(transform, false);
        AudioSource s = g.AddComponent<AudioSource>();
        s.playOnAwake = false; s.loop = loop; s.spatialBlend = 0f;
        return s;
    }

    void Sfx(AudioClip c, float v) { if (sfx != null && c != null) sfx.PlayOneShot(c, v); }
}
