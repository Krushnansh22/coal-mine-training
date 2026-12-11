// =====================================================================================
//  SmokeMazeController.cs
//  CoalMineVR - Zero-visibility coal dust evacuation sequence (v3, cinematic)
//  CoalMineVR industrial safety training platform
//
//  Target: Unity 6 (6000.5.x) + URP 17.5, Android 10+ (API 29+), IL2CPP ARM64, 60 FPS.
//
//  ZERO-ASSET: canvases, layout, text, noise textures, sprites, board meshes, materials and
//  the audio cues are all generated in code when StartSmokeEvacuation() runs, and destroyed
//  again by Cleanup() (on success, failure, StopSmokeEvacuation(), OnDisable, OnDestroy).
//
//  v3 CHANGES (cinematic upgrade)
//   - Volumetric multi-layer coal dust: four oversized noise layers (far, domain-warped
//     swirl, mid, near), each with its own UV drift, slow rotation / swing and scale
//     breathing, so the dust churns instead of sliding. A warm cap-lamp hotspot lights the
//     dust in the centre of view (soft-masked, faster lit-dust layer), and amber + crimson
//     emergency strobes scatter softly through every layer (no full-screen white flash).
//   - Heartbeat vignette: a lub-dub envelope whose rate climbs from ~60 bpm (full air) to
//     ~140 bpm (empty) drives the vignette darkness / squeeze, a synthesised heart thump and
//     the HR readout on the HUD. A slower breathing cycle stirs the near dust.
//   - Retro-reflective escape boards: each checkpoint is a 3D board (dark backing box,
//     bevelled face, amber reflective frame, three bright green reflective chevrons, a post
//     with a reflective collar) drawn unlit with depth test off, plus a world-space
//     TextMeshPro distance readout ("3.5 m") that is rewritten only when its value changes.
//   - Obsidian-glass HUD: frosted glass panels with a thin 1.5 px light rim and top
//     specular line, no rivets or hazard stripes; still safe-area and orientation aware.
//
//  COMPLETION API (unchanged since v2)
//   StartSmokeEvacuation(Action<bool> onComplete) plus the OnEvacuationComplete event. Both
//   fire exactly once per run with true (all checkpoints marked) or false (air reserve
//   exhausted). StopSmokeEvacuation() never fires them. The parameterless overload is kept.
//
//  RENDER ORDER (the reason there are two canvases)
//   1. The mine, drawn by the camera as normal.
//   2. Smoke canvas: ScreenSpaceCamera, sorting order 50. It sits close to the lens.
//   3. Escape boards: world-space meshes, renderer sorting order 60 (readout 61), depth
//      test off, so they pop through the dust and cannot be hidden by the coal ribs.
//   4. Tactical HUD: ScreenSpaceOverlay, sorting order 99, one below the drill HUD (100), so
//      the drill's own buttons, toasts and debrief stay on top.
//
//  CAMERA: look is owned by MineSimulationManager (touch drag and gyroscope). This class only
//  reads the camera, so the two never fight over its rotation.
// =====================================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using TMPro;

[DisallowMultipleComponent]
public class SmokeMazeController : MonoBehaviour
{
    // ---------------------------------------------------------------- Inspector
    [Header("Timing")]
    [Tooltip("Seconds of air the trainee has to mark all checkpoints. The gauge starts when the first chevron appears.")]
    [SerializeField] private float airReserveSeconds = 45f;
    [SerializeField] private float smokeRushSeconds = 1.5f;
    [SerializeField] private float briefingSeconds = 2.5f;
    [SerializeField] private float smokeClearSeconds = 2.5f;

    [Header("Escape Chevrons")]
    [Tooltip("Preferred distance of a freshly spawned chevron. Clamped to the tether range below.")]
    [SerializeField] private float nodeDistance = 4f;
    [SerializeField] private float nodeScale = 0.7f;
    [Tooltip("The active chevron is never allowed closer than this (metres along its bearing).")]
    [SerializeField] private float tetherMinDistance = 3.0f;
    [Tooltip("The active chevron is never allowed further than this (metres along its bearing).")]
    [SerializeField] private float tetherMaxDistance = 4.5f;

    [Header("HUD")]
    [Tooltip("Portrait: distance from the top of the safe area, in 1080 x 1920 units. The default clears the drill HUD rows.")]
    [SerializeField] private float hudTopOffset = 462f;
    [Tooltip("Landscape: distance from the top of the safe area, in 1920 x 1080 units. The column docks right of the gas detector.")]
    [SerializeField] private float landscapeTopOffset = 246f;
    [SerializeField] private string alertHeader = "EMERGENCY ALERT: COAL DUST SURGE";

    [Header("Integration")]
    [Tooltip("Optional. When empty, Camera.main is used (or the camera passed to SetCamera).")]
    [SerializeField] private Camera cameraOverride;
    [SerializeField] private bool enableHaptics = true;

    // ---------------------------------------------------------------- Palette (shared design language)
    // Obsidian glass chassis, one meaning per accent:
    // amber = instruction, red = danger, emerald = escape / verified, cyan = telemetry.
    private static readonly Color32 Obsidian = new Color32(0x06, 0x09, 0x0E, 0xFF);
    private static readonly Color32 Glass = new Color32(0x0E, 0x15, 0x20, 0xD1);      // ~0.82
    private static readonly Color32 Amber = new Color32(0xF5, 0x9E, 0x0B, 0xFF);
    private static readonly Color32 AmberLight = new Color32(0xFB, 0xBF, 0x24, 0xFF);
    private static readonly Color32 Cyan = new Color32(0x0E, 0xA5, 0xE9, 0xFF);
    private static readonly Color32 CyanLight = new Color32(0x38, 0xBD, 0xF8, 0xFF);
    private static readonly Color32 Emerald = new Color32(0x10, 0xB9, 0x81, 0xFF);
    private static readonly Color32 HazardRed = new Color32(0xEF, 0x44, 0x44, 0xFF);
    private static readonly Color RimLight = new Color(1f, 1f, 1f, 0.14f);
    private static readonly Color TextLight = new Color(0.92f, 0.94f, 0.96f);
    private static readonly Color TextMuted = new Color(0.58f, 0.64f, 0.71f);
    private static readonly Color LampWarm = new Color(1f, 0.85f, 0.6f);

    // Board materials (vertex colours; the board is unlit so the reflective stripes pop).
    private static readonly Color32 ChevronDeep = new Color32(0x06, 0x5F, 0x46, 0xFF);
    private static readonly Color32 ChevronHot = new Color32(0xB9, 0xFF, 0xE0, 0xFF);
    private static readonly Color32 BoxLight = new Color32(0x2C, 0x36, 0x45, 0xFF);
    private static readonly Color32 BoxMid = new Color32(0x16, 0x1D, 0x28, 0xFF);
    private static readonly Color32 BoxDark = new Color32(0x0A, 0x0E, 0x15, 0xFF);
    private static readonly Color32 BevelLight = new Color32(0x3A, 0x46, 0x58, 0xFF);
    private static readonly Color32 BevelDark = new Color32(0x0B, 0x10, 0x18, 0xFF);

    // Three checkpoints, offset left and right so the trainee must turn to find each one.
    // Portrait shows only about 17 degrees either side of centre, so all of these start off-screen.
    private static readonly float[] NodeYawOffsets = { -38f, 46f, -30f };
    private const int ChevronCount = 3;
    private const int VertsPerChevron = 8;
    private const int BorderVerts = 16;
    private const float LabelCentreY = -0.89f;
    private const float HeartDubOffset = 0.17f;   // seconds between "lub" and "dub" (audio and vignette)
    private const float LayerSpan = 2800f;        // smoke quads are squares this size so rotation never shows a corner

    // Distance readouts are cached per tenth of a metre, so a value is formatted once per app run.
    private static readonly string[] DistanceCache = new string[256];

    // ---------------------------------------------------------------- Public API / state
    /// <summary>Fired once per run: true = all checkpoints marked, false = air reserve exhausted.
    /// Never fired by StopSmokeEvacuation().</summary>
    public event Action<bool> OnEvacuationComplete;

    /// <summary>True from StartSmokeEvacuation() until the sequence succeeds or fails.</summary>
    public bool IsRunning { get { return running; } }
    /// <summary>True if the air gauge reached zero before all checkpoints were marked.</summary>
    public bool Failed { get; private set; }
    /// <summary>True if every checkpoint was marked before the air ran out.</summary>
    public bool Succeeded { get; private set; }
    /// <summary>Checkpoints marked in the current / last run.</summary>
    public int CheckpointsCleared { get { return nodesCleared; } }
    /// <summary>Total checkpoints per run.</summary>
    public int CheckpointCount { get { return NodeYawOffsets.Length; } }
    /// <summary>Seconds of air reserve left in the current / last run.</summary>
    public float AirRemaining { get { return Mathf.Max(0f, airRemaining); } }
    /// <summary>Configured air reserve in seconds.</summary>
    public float AirReserveSeconds { get { return airReserveSeconds; } }

    // ---------------------------------------------------------------- Runtime state
    private bool running;
    private int session;                 // bumped by every Start/Stop; stale coroutines bail out
    private Action<bool> pendingCallback;
    private Camera cam;
    private int nodesCleared;
    private float airRemaining;
    private float density;              // 0 = clear, 1 = full smoke
    private float flowBoost;            // extra scroll speed: the dust front rushing in
    private float breathPhase;
    private float strobeClock;
    private float beatTime;             // seconds since the last "lub"
    private float heartEnvelope;        // 0..1, the current heartbeat thump
    private float currentBpm = 60f;
    private Vector2 lampOffset;

    // Escape heading / tunnel bounds supplied by the drill (optional).
    private bool hasHeading;
    private Vector3 escapeHeading = Vector3.forward;
    private bool hasBounds;
    private Bounds tunnelBounds;

    // Generated objects, all released by Cleanup().
    private readonly List<Texture2D> generatedTextures = new List<Texture2D>();
    private readonly List<AudioClip> generatedClips = new List<AudioClip>();
    private GameObject atmosphereRoot, hudRoot;
    private Material chevronMaterial, labelMaterial;
    private Sprite circleSprite;
    private Texture2D vignetteTexture;
    private AudioSource audioSource;
    private AudioClip markClip, clearClip, failClip, heartClip;

    // Atmosphere
    private struct SmokeLayer
    {
        public RawImage img;
        public RectTransform rt;
        public Vector2 offset;      // current UV offset
        public Vector2 drift;       // UV units per second
        public Vector2 tiling;      // UV size of the quad
        public float spin;          // continuous rotation, degrees per second
        public float angle;         // integrated rotation
        public float swing;         // oscillating rotation amplitude, degrees
        public float swingRate;     // oscillation frequency, Hz
        public float phase;
        public Color tint;
        public float alpha;
        public float scatter;       // how strongly strobes and breathing light this layer
    }
    private SmokeLayer[] layers;
    private Image smokeBase;
    private RawImage lampGlow, lampDust, strobeAmber, strobeRed, vignette;
    private RectTransform lampGlowRT, lampBeamRT, vignetteRT;

    // HUD
    private CanvasScaler hudScaler;
    private CanvasGroup hudGroup;
    private RectTransform safeRoot, column;
    private Rect lastSafeArea;
    private Vector2Int lastScreen;
    private Image alertBar, heartDot;
    private RawImage flashImage;
    private TextMeshProUGUI gaugeValue, guidanceText, heartText;
    private RectTransform gaugeFill;
    private Image gaugeFillImage;
    private Image[] pips;
    private CanvasGroup edgeLeft, edgeRight;
    private int lastGaugeTenths = -1;
    private int lastGuidanceState = -1;
    private int lastBpmShown = -1;
    private float guidanceHoldUntil;
    private float flashAlpha;
    private Color flashColor = Color.clear;

    // Current escape board
    private GameObject currentNode;
    private Mesh currentMesh;
    private Color32[] nodeColors;
    private int chevronFirstVertex;
    private int borderFirstVertex;
    private TextMeshPro distanceLabel;
    private int lastDistanceTenths = -1;
    private Vector3 nodeDir;            // world-space horizontal bearing of the active chevron
    private float nodeHeight;           // height offset relative to the camera

    // =====================================================================================
    //  PUBLIC API
    // =====================================================================================
    /// <summary>Backward-compatible entry point (no completion callback).</summary>
    public void StartSmokeEvacuation()
    {
        StartSmokeEvacuation(null);
    }

    /// <summary>Starts the zero-visibility sequence. Returns false if it could not start
    /// (component disabled, no camera, or already running); in that case onComplete is NOT invoked.</summary>
    public bool StartSmokeEvacuation(Action<bool> onComplete = null)
    {
        if (running) return false;
        if (!isActiveAndEnabled)
        {
            Debug.LogError("[SmokeMaze] Component is disabled; cannot start.");
            return false;
        }
        cam = cameraOverride != null ? cameraOverride : (cam != null && cam.isActiveAndEnabled ? cam : Camera.main);
        if (cam == null)
        {
            Debug.LogError("[SmokeMaze] No camera (override, SetCamera or MainCamera tag); cannot start.");
            return false;
        }

        session++;
        StopAllCoroutines();
        Cleanup();
        pendingCallback = onComplete;
        Failed = false;
        Succeeded = false;
        nodesCleared = 0;
        airRemaining = airReserveSeconds;
        density = 0f;
        flowBoost = 1f;
        breathPhase = 0f;
        strobeClock = 0f;
        beatTime = 0f;
        heartEnvelope = 0f;
        currentBpm = 60f;
        lampOffset = Vector2.zero;
        lastGaugeTenths = -1;
        lastGuidanceState = -1;
        lastBpmShown = -1;
        lastDistanceTenths = -1;
        guidanceHoldUntil = 0f;
        flashAlpha = 0f;

        BuildAtmosphere();
        BuildHud();
        BuildAudio();

        running = true;
        StartCoroutine(SmokeAndEscapeSequence(session));
        return true;
    }

    /// <summary>Ends the sequence immediately, hides every layer, stops audio and coroutines and
    /// releases everything it created. Never fires OnEvacuationComplete / the callback.</summary>
    public void StopSmokeEvacuation()
    {
        session++;
        StopAllCoroutines();
        running = false;
        pendingCallback = null;
        Cleanup();
    }

    /// <summary>Camera used for chevron placement, taps and the smoke plane.</summary>
    public void SetCamera(Camera c)
    {
        if (c != null) cam = c;
    }

    /// <summary>World-space escape direction (projected to horizontal). Checkpoint bearings are
    /// offset from this heading instead of from wherever the trainee happens to be looking.</summary>
    public void SetEscapeHeading(Vector3 worldDirection)
    {
        worldDirection.y = 0f;
        if (worldDirection.sqrMagnitude < 1e-4f) { hasHeading = false; return; }
        escapeHeading = worldDirection.normalized;
        hasHeading = true;
    }

    /// <summary>World-space walkable tunnel volume; active chevrons are clamped inside it.</summary>
    public void SetTunnelBounds(Bounds worldBounds)
    {
        tunnelBounds = worldBounds;
        hasBounds = worldBounds.size.x > 0.01f && worldBounds.size.z > 0.01f;
    }

    public void ClearTunnelBounds()
    {
        hasBounds = false;
    }

    void OnDisable()
    {
        // Unity also calls this before OnDestroy, so a scene change cannot leak anything.
        StopSmokeEvacuation();
    }

    void OnDestroy()
    {
        StopSmokeEvacuation();
        OnEvacuationComplete = null;
    }

    // =====================================================================================
    //  SEQUENCE
    // =====================================================================================
    IEnumerator SmokeAndEscapeSequence(int token)
    {
        SetGuidance("ZERO VISIBILITY. STAY CALM. LOOK FOR THE GREEN REFLECTIVE MARKERS.", AmberLight);
        UpdateGauge();
        Pulse(HazardRed, 0.35f);
        Buzz(HapticKind.Warning);

        // The dust arrives fast: the trainee loses sight of the tunnel before reading the alert.
        float t = 0f;
        while (t < smokeRushSeconds)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / Mathf.Max(0.01f, smokeRushSeconds));
            density = k * k * (3f - 2f * k);
            hudGroup.alpha = k;
            yield return null;
        }
        density = 1f;
        hudGroup.alpha = 1f;

        yield return new WaitForSeconds(briefingSeconds);
        if (token != session) yield break;

        SpawnNextNode();
        while (nodesCleared < NodeYawOffsets.Length && airRemaining > 0f)
        {
            airRemaining -= Time.deltaTime;
            UpdateGauge();
            yield return null;
        }
        if (token != session) yield break;

        if (nodesCleared >= NodeYawOffsets.Length) yield return EscapeSuccessful(token);
        else yield return EscapeFailed(token);
    }

    IEnumerator EscapeSuccessful(int token)
    {
        Succeeded = true;
        Failed = false;
        running = false;
        SetEdgeIndicators(0, 0f);
        SetGuidance("FRESH-AIR POINT REACHED. DUST CLEARING - STAY ALERT.", Emerald);
        Pulse(Emerald, 0.45f);
        PlayCue(clearClip, 0.9f);
        Buzz(HapticKind.Success);

        // Report first so the drill can unlock the next objective while the dust settles.
        FireCompletion(true);
        if (token != session) yield break;

        yield return new WaitForSeconds(1.2f);
        if (token != session) yield break;

        // Clears slowly: dust settles, it does not switch off.
        float t = 0f;
        while (t < smokeClearSeconds)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / Mathf.Max(0.01f, smokeClearSeconds));
            density = 1f - k;
            if (hudGroup != null) hudGroup.alpha = 1f - k;
            yield return null;
        }
        if (token != session) yield break;
        Cleanup();
    }

    IEnumerator EscapeFailed(int token)
    {
        DestroyCurrentNode();
        SetEdgeIndicators(0, 0f);
        airRemaining = 0f;
        UpdateGauge();
        SetGuidance("AIR EXHAUSTED. OVERCOME BY COAL DUST.", HazardRed);
        Pulse(HazardRed, 0.6f);
        PlayCue(failClip, 1f);
        Buzz(HapticKind.Failure);
        yield return new WaitForSeconds(1.5f);
        if (token != session) yield break;

        Failed = true;
        Succeeded = false;
        running = false;

        // The caller normally runs its failure sequence and calls StopSmokeEvacuation();
        // if nobody is listening, the smoke is still released on its own after a short hold.
        FireCompletion(false);
        if (token != session) yield break;

        yield return new WaitForSeconds(4f);
        if (token != session) yield break;
        Cleanup();
    }

    void FireCompletion(bool success)
    {
        Action<bool> cb = pendingCallback;
        pendingCallback = null;
        if (cb != null)
        {
            try { cb(success); }
            catch (Exception e) { Debug.LogException(e); }
        }
        Action<bool> evt = OnEvacuationComplete;
        if (evt != null)
        {
            try { evt(success); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }

    // =====================================================================================
    //  PER-FRAME
    // =====================================================================================
    void Update()
    {
        if (atmosphereRoot == null) return;
        AnimateAtmosphere();
        AnimateFlash();
        if (hudRoot != null) UpdateSafeArea();
        if (!running) return;

        AnimateAlert();
        if (currentNode == null || cam == null) return;

        UpdateNodeTether(false);
        AnimateNode();
        UpdateNodeGuidance();
        HandleTaps();
    }

    float Urgency()
    {
        return 1f - Mathf.Clamp01(airRemaining / Mathf.Max(0.01f, airReserveSeconds));
    }

    static float Bump(float t, float centre, float width)
    {
        float x = (t - centre) / width;
        return Mathf.Exp(-x * x);
    }

    // Soft emergency-beacon flash: 2 % attack, then an exponential tail. phase / start in 0..1.
    static float StrobeEnvelope(float phase, float start)
    {
        float d = Mathf.Repeat(phase - start, 1f);
        if (d < 0.02f) return d / 0.02f;
        return Mathf.Exp(-(d - 0.02f) * 14f);
    }

    // The heart rate is integrated as a beat clock, so a rate change never makes the pulse jump.
    void UpdateHeartbeat(float dt, float urgency)
    {
        currentBpm = Mathf.Lerp(60f, 140f, urgency);
        float period = 60f / currentBpm;
        beatTime += dt;
        if (beatTime >= period)
        {
            beatTime = Mathf.Repeat(beatTime - period, period);
            if (running && density > 0.6f) PlayCue(heartClip, Mathf.Lerp(0.28f, 0.75f, urgency));
        }
        float lub = Bump(beatTime, 0.03f, 0.05f);
        float dub = Bump(beatTime, 0.03f + HeartDubOffset, 0.055f);
        heartEnvelope = Mathf.Clamp01(lub + 0.7f * dub);
    }

    void AnimateAtmosphere()
    {
        if (layers == null || smokeBase == null || vignette == null) return;
        float dt = Time.deltaTime;
        float now = Time.time;
        flowBoost = Mathf.MoveTowards(flowBoost, 0f, dt * 0.45f);
        float speed = 1f + flowBoost * 14f;
        float urgency = Urgency();

        // Breathing stirs the near dust; the rate climbs from calm to panicked as air runs out.
        breathPhase += dt * Mathf.Lerp(1.6f, 4.8f, urgency);
        float breath = 0.5f + 0.5f * Mathf.Sin(breathPhase);

        UpdateHeartbeat(dt, urgency);

        // Amber and crimson beacons alternate; their light scatters into every dust layer.
        strobeClock += dt;
        float strobePeriod = Mathf.Lerp(2.4f, 1.3f, urgency);
        float strobePhase = Mathf.Repeat(strobeClock, strobePeriod) / strobePeriod;
        float strobeGain = density * (Succeeded ? 0.35f : Mathf.Lerp(0.65f, 1f, urgency));
        float amberEnv = StrobeEnvelope(strobePhase, 0f) * strobeGain;
        float redEnv = StrobeEnvelope(strobePhase, 0.5f) * strobeGain;
        Color amberC = Amber;
        Color redC = HazardRed;
        Color scatter = amberC * amberEnv + redC * redEnv;

        Color32 o = Obsidian;
        smokeBase.color = new Color32(o.r, o.g, o.b, (byte)(Mathf.Clamp01(density) * 205f));

        // Each layer drifts, swings / spins and breathes in scale at its own rate. Different
        // rates per layer read as turbulence; it costs a handful of quads and no particles.
        for (int i = 0; i < layers.Length; i++)
        {
            ref SmokeLayer L = ref layers[i];
            if (L.img == null) continue;
            L.offset.x = Mathf.Repeat(L.offset.x + L.drift.x * speed * dt, 1f);
            L.offset.y = Mathf.Repeat(L.offset.y + L.drift.y * speed * dt, 1f);
            float swell = 1f + 0.07f * Mathf.Sin(now * L.swingRate * 10.7f + L.phase);
            L.img.uvRect = new Rect(L.offset.x, L.offset.y, L.tiling.x * swell, L.tiling.y * swell);

            L.angle = Mathf.Repeat(L.angle + L.spin * dt, 360f);
            float a = L.angle + L.swing * Mathf.Sin(now * L.swingRate * 6.2832f + L.phase);
            L.rt.localRotation = Quaternion.Euler(0f, 0f, a);
            float s = 1f + 0.04f * Mathf.Sin(now * L.swingRate * 4.1f + L.phase * 1.3f);
            L.rt.localScale = new Vector3(s, s, 1f);

            Color c = L.tint + scatter * (0.32f * L.scatter);
            c.a = Mathf.Clamp01(density * L.alpha * (0.9f + 0.2f * breath * L.scatter));
            L.img.color = c;
        }

        // Cap lamp: a warm hotspot plus a faster lit-dust layer, both swaying with the breath.
        float flicker = 0.92f + 0.08f * Mathf.PerlinNoise(now * 2.7f, 0.37f);
        Vector2 bob = new Vector2(0f, -30f + Mathf.Sin(breathPhase) * 10f);
        if (lampGlow != null)
        {
            Color lc = LampWarm;
            lc.a = density * 0.17f * flicker;
            lampGlow.color = lc;
            lampGlowRT.anchoredPosition = bob;
        }
        if (lampDust != null)
        {
            lampOffset.x = Mathf.Repeat(lampOffset.x + 0.03f * speed * dt, 1f);
            lampOffset.y = Mathf.Repeat(lampOffset.y - 0.05f * speed * dt, 1f);
            lampDust.uvRect = new Rect(lampOffset.x, lampOffset.y, 0.9f, 0.9f);
            lampDust.color = new Color(1f, 0.78f, 0.46f, density * 0.22f * flicker);
            lampBeamRT.anchoredPosition = bob;
        }

        if (strobeAmber != null) strobeAmber.color = new Color(amberC.r, amberC.g, amberC.b, amberEnv * 0.24f);
        if (strobeRed != null) strobeRed.color = new Color(redC.r, redC.g, redC.b, redEnv * 0.24f);

        // Heartbeat vignette: darker and redder as air runs out, squeezing on each lub-dub.
        Color tint = Color.Lerp(new Color(0.01f, 0.015f, 0.02f), new Color(0.30f, 0.02f, 0.02f), urgency);
        tint += redC * (redEnv * 0.15f);
        tint.a = Mathf.Clamp01(density * (Mathf.Lerp(0.52f, 0.86f, urgency)
                                         + heartEnvelope * Mathf.Lerp(0.07f, 0.2f, urgency)
                                         + (breath - 0.5f) * 0.05f));
        vignette.color = tint;
        float vs = 1f - heartEnvelope * Mathf.Lerp(0.015f, 0.045f, urgency);
        vignetteRT.localScale = new Vector3(vs, vs, 1f);
    }

    void AnimateAlert()
    {
        if (alertBar == null) return;
        // Smooth sinusoidal pulse normally, fast strobe in the last third of the air reserve.
        float rate = Urgency() > 0.66f ? 14f : 4f;
        Color c = HazardRed;
        c.a = 0.55f + 0.45f * Mathf.Sin(Time.time * rate);
        alertBar.color = c;

        if (heartDot != null)
        {
            float s = 1f + 0.55f * heartEnvelope;
            heartDot.rectTransform.localScale = new Vector3(s, s, 1f);
        }
        if (heartText != null)
        {
            int bpm = Mathf.RoundToInt(currentBpm);
            if (bpm != lastBpmShown)
            {
                lastBpmShown = bpm;
                heartText.text = bpm.ToString(CultureInfo.InvariantCulture) + " BPM";
            }
        }
    }

    void Pulse(Color c, float alpha)
    {
        flashColor = c;
        flashAlpha = Mathf.Max(flashAlpha, alpha);
    }

    // The feedback pulse is a coloured rim glow (vignette shaped), never a full-screen flash.
    void AnimateFlash()
    {
        if (flashImage == null) return;
        flashAlpha = Mathf.MoveTowards(flashAlpha, 0f, Time.deltaTime * 1.6f);
        Color c = flashColor;
        c.a = flashAlpha * 0.55f;
        flashImage.color = c;
    }

    // Safe-area + orientation aware layout. The scaler mirrors MineSimulationManager's HUD
    // (portrait 1080x1920 / match 0.5, landscape 1920x1080 / match height) so both canvases
    // share one coordinate space and the offsets below line up with its HUD rows.
    void UpdateSafeArea()
    {
        Rect sa = Screen.safeArea;
        Vector2Int scr = new Vector2Int(Screen.width, Screen.height);
        if (sa == lastSafeArea && scr == lastScreen) return;
        if (scr.x <= 0 || scr.y <= 0) return;
        lastSafeArea = sa;
        lastScreen = scr;

        safeRoot.anchorMin = new Vector2(sa.xMin / scr.x, sa.yMin / scr.y);
        safeRoot.anchorMax = new Vector2(sa.xMax / scr.x, sa.yMax / scr.y);
        safeRoot.offsetMin = Vector2.zero;
        safeRoot.offsetMax = Vector2.zero;

        bool landscape = scr.x > scr.y;
        if (hudScaler != null)
        {
            hudScaler.referenceResolution = landscape ? new Vector2(1920f, 1080f) : new Vector2(1080f, 1920f);
            hudScaler.matchWidthOrHeight = landscape ? 1f : 0.5f;
        }
        if (column == null) return;

        if (!landscape)
        {
            column.anchorMin = new Vector2(0f, 1f);
            column.anchorMax = new Vector2(1f, 1f);
            column.pivot = new Vector2(0.5f, 1f);
            column.anchoredPosition = new Vector2(0f, -hudTopOffset);
            column.sizeDelta = new Vector2(-40f, 330f);
        }
        else
        {
            // Canvas units per pixel when matching height on a 1080-tall reference.
            float unitsPerPixel = 1080f / scr.y;
            float safeWidthUnits = sa.width * unitsPerPixel;
            // Leave the gas-detector column (left, ~330 units) free.
            float w = Mathf.Clamp(safeWidthUnits - 350f, 520f, 900f);
            column.anchorMin = new Vector2(1f, 1f);
            column.anchorMax = new Vector2(1f, 1f);
            column.pivot = new Vector2(1f, 1f);
            column.anchoredPosition = new Vector2(-20f, -landscapeTopOffset);
            column.sizeDelta = new Vector2(w, 330f);
        }
    }

    void UpdateGauge()
    {
        if (gaugeFill == null) return;
        float frac = Mathf.Clamp01(airRemaining / Mathf.Max(0.01f, airReserveSeconds));
        gaugeFill.anchorMax = new Vector2(Mathf.Max(0.002f, frac), 1f);

        Color col = frac > 0.5f
            ? Color.Lerp(Amber, Emerald, (frac - 0.5f) * 2f)
            : Color.Lerp(HazardRed, Amber, frac * 2f);
        gaugeFillImage.color = col;

        // Rewrite the text at most ten times a second: TMP mesh rebuilds are the costly part.
        int tenths = Mathf.CeilToInt(Mathf.Max(0f, airRemaining) * 10f);
        if (tenths != lastGaugeTenths)
        {
            lastGaugeTenths = tenths;
            gaugeValue.text = (tenths / 10f).ToString("0.0", CultureInfo.InvariantCulture) + " s";
            gaugeValue.color = frac < 0.34f ? (Color)HazardRed : (Color)CyanLight;
        }
    }

    // =====================================================================================
    //  ESCAPE BOARDS
    // =====================================================================================
    Vector3 BaseHeading()
    {
        if (hasHeading) return escapeHeading;
        Vector3 fwd = cam.transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
        return fwd.normalized;
    }

    void SpawnNextNode()
    {
        DestroyCurrentNode();
        if (cam == null || nodesCleared >= NodeYawOffsets.Length) return;

        nodeDir = Quaternion.Euler(0f, NodeYawOffsets[nodesCleared], 0f) * BaseHeading();
        nodeDir.y = 0f;
        nodeDir.Normalize();
        nodeHeight = UnityEngine.Random.Range(-0.25f, 0.35f);

        currentNode = new GameObject("EscapeBoard_" + nodesCleared);
        currentNode.transform.localScale = Vector3.one * nodeScale;
        // Seed at the preferred distance, then let the tether snap it into the legal range.
        currentNode.transform.position = cam.transform.position + nodeDir * nodeDistance + Vector3.up * nodeHeight;
        UpdateNodeTether(true);

        currentMesh = BuildBoardMesh();
        currentNode.AddComponent<MeshFilter>().sharedMesh = currentMesh;
        MeshRenderer mr = currentNode.AddComponent<MeshRenderer>();
        mr.sharedMaterial = GetChevronMaterial();
        mr.sortingOrder = 60;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;

        BuildDistanceLabel();
        lastDistanceTenths = -1;
        lastGuidanceState = -1;
        if (pips != null && nodesCleared < pips.Length) pips[nodesCleared].color = Amber;
    }

    // Keeps the active board on its world bearing, 3.0 - 4.5 m ahead of the trainee and inside
    // the tunnel. Walking towards it pushes it on; walking away pulls it along. It can never end
    // up behind the trainee, so a blind trainee can always recover it by turning.
    void UpdateNodeTether(bool snap)
    {
        if (currentNode == null || cam == null) return;
        float minD = Mathf.Max(0.5f, Mathf.Min(tetherMinDistance, tetherMaxDistance));
        float maxD = Mathf.Max(tetherMinDistance, tetherMaxDistance);

        Vector3 camPos = cam.transform.position;
        Vector3 cur = currentNode.transform.position;
        Vector3 rel = cur - camPos;
        rel.y = 0f;
        float along = snap ? Mathf.Clamp(nodeDistance, minD, maxD) : Vector3.Dot(rel, nodeDir);
        float d = Mathf.Clamp(along, minD, maxD);

        Vector3 target = camPos + nodeDir * d;
        target.y = camPos.y + nodeHeight;
        if (hasBounds)
        {
            const float margin = 0.25f;
            Vector3 mn = tunnelBounds.min, mx = tunnelBounds.max;
            target.x = Mathf.Clamp(target.x, mn.x + margin, Mathf.Max(mn.x + margin, mx.x - margin));
            target.z = Mathf.Clamp(target.z, mn.z + margin, Mathf.Max(mn.z + margin, mx.z - margin));
        }
        currentNode.transform.position = snap ? target : Vector3.Lerp(cur, target, 1f - Mathf.Exp(-Time.deltaTime * 6f));
    }

    Material GetChevronMaterial()
    {
        if (chevronMaterial != null) return chevronMaterial;
        // UI/Default multiplies vertex colour, needs no texture, is in the default build shaders
        // and renders unlit in URP. unity_GUIZTestMode = Always stops the coal ribs hiding a
        // marker, because the checkpoints are placed relative to the view, not the tunnel.
        // Sprites/Default also uses vertex colour; URP Unlit is a last resort that keeps it visible.
        Shader s = Shader.Find("UI/Default");
        if (s == null) s = Shader.Find("Sprites/Default");
        if (s == null) s = Shader.Find("Universal Render Pipeline/Unlit");
        if (s == null)
        {
            Debug.LogWarning("[SmokeMaze] No unlit shader found for the escape boards.");
            return null;
        }
        chevronMaterial = new Material(s);
        chevronMaterial.name = "EscapeBoardMat (runtime)";
        chevronMaterial.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.Always);
        return chevronMaterial;
    }

    // The board is drawn with depth test off, so triangles draw in list order: back to front.
    // It always yaws to face the trainee, so this painter's order is correct for the box.
    Mesh BuildBoardMesh()
    {
        List<Vector3> v = new List<Vector3>(192);
        List<Color32> c = new List<Color32>(192);
        List<int> tri = new List<int>(320);

        // 1. Soft green glow behind the board (vertex-coloured fan: a radial gradient, no texture).
        const int segments = 28;
        const float haloRadius = 1.4f;
        Color32 haloCentre = new Color32(Emerald.r, Emerald.g, Emerald.b, 105);
        Color32 haloEdge = new Color32(Emerald.r, Emerald.g, Emerald.b, 0);
        int hc = v.Count;
        v.Add(new Vector3(0f, 0.09f, 0.07f));
        c.Add(haloCentre);
        for (int i = 0; i < segments; i++)
        {
            float a = Mathf.PI * 2f * i / segments;
            v.Add(new Vector3(Mathf.Cos(a) * haloRadius, 0.09f + Mathf.Sin(a) * haloRadius, 0.07f));
            c.Add(haloEdge);
            tri.Add(hc);
            tri.Add(hc + 1 + i);
            tri.Add(hc + 1 + (i + 1) % segments);
        }

        // 2. Post with a reflective amber collar, behind the board and the readout.
        const float postW = 0.055f, postTop = -0.6f, postBottom = -1.6f, zp = 0.02f;
        Quad(v, c, tri, new Vector3(-postW, postBottom, zp), new Vector3(postW, postBottom, zp),
             new Vector3(postW, postTop, zp), new Vector3(-postW, postTop, zp), BoxDark, BoxLight);
        Quad(v, c, tri, new Vector3(-postW, -1.36f, zp - 0.004f), new Vector3(postW, -1.36f, zp - 0.004f),
             new Vector3(postW, -1.27f, zp - 0.004f), new Vector3(-postW, -1.27f, zp - 0.004f), Amber, AmberLight);

        // 3. Backing box: back face, then the four sides (top catches the cap lamp), then the face.
        const float px = 0.62f, pb = -0.62f, pt = 0.80f, zf = -0.04f, zb = 0.04f;
        Quad(v, c, tri, new Vector3(-px, pb, zb), new Vector3(px, pb, zb), new Vector3(px, pt, zb), new Vector3(-px, pt, zb), BoxDark, BoxDark);
        Quad(v, c, tri, new Vector3(-px, pt, zf), new Vector3(px, pt, zf), new Vector3(px, pt, zb), new Vector3(-px, pt, zb), BoxLight, BoxMid);
        Quad(v, c, tri, new Vector3(-px, pb, zf), new Vector3(px, pb, zf), new Vector3(px, pb, zb), new Vector3(-px, pb, zb), BoxDark, BoxDark);
        Quad(v, c, tri, new Vector3(-px, pb, zb), new Vector3(-px, pb, zf), new Vector3(-px, pt, zf), new Vector3(-px, pt, zb), BoxDark, BoxMid);
        Quad(v, c, tri, new Vector3(px, pb, zf), new Vector3(px, pb, zb), new Vector3(px, pt, zb), new Vector3(px, pt, zf), BoxDark, BoxMid);
        Color32 face = new Color32(Obsidian.r, Obsidian.g, Obsidian.b, 250);
        Quad(v, c, tri, new Vector3(-px, pb, zf), new Vector3(px, pb, zf), new Vector3(px, pt, zf), new Vector3(-px, pt, zf), face, face);

        // 4. Chamfered bevel ring around the face.
        const float bi = 0.045f;
        const float zr = zf - 0.012f;
        Quad(v, c, tri, new Vector3(-px + bi, pt - bi, zr), new Vector3(px - bi, pt - bi, zr), new Vector3(px, pt, zf), new Vector3(-px, pt, zf), BevelLight, BevelLight);
        Quad(v, c, tri, new Vector3(-px, pb, zf), new Vector3(px, pb, zf), new Vector3(px - bi, pb + bi, zr), new Vector3(-px + bi, pb + bi, zr), BevelDark, BevelDark);
        Quad(v, c, tri, new Vector3(-px, pb, zf), new Vector3(-px + bi, pb + bi, zr), new Vector3(-px + bi, pt - bi, zr), new Vector3(-px, pt, zf), BoxMid, BoxMid);
        Quad(v, c, tri, new Vector3(px - bi, pb + bi, zr), new Vector3(px, pb, zf), new Vector3(px, pt, zf), new Vector3(px - bi, pt - bi, zr), BoxMid, BoxMid);

        // 5. Amber retro-reflective frame (animated: 4 quads = BorderVerts vertices).
        const float fo = px - bi - 0.012f, fw = 0.05f, zfr = zr - 0.004f;
        const float ft = pt - bi - 0.012f, fbt = pb + bi + 0.012f;
        borderFirstVertex = v.Count;
        Quad(v, c, tri, new Vector3(-fo, ft - fw, zfr), new Vector3(fo, ft - fw, zfr), new Vector3(fo, ft, zfr), new Vector3(-fo, ft, zfr), Amber, Amber);
        Quad(v, c, tri, new Vector3(-fo, fbt, zfr), new Vector3(fo, fbt, zfr), new Vector3(fo, fbt + fw, zfr), new Vector3(-fo, fbt + fw, zfr), Amber, Amber);
        Quad(v, c, tri, new Vector3(-fo, fbt + fw, zfr), new Vector3(-fo + fw, fbt + fw, zfr), new Vector3(-fo + fw, ft - fw, zfr), new Vector3(-fo, ft - fw, zfr), Amber, Amber);
        Quad(v, c, tri, new Vector3(fo - fw, fbt + fw, zfr), new Vector3(fo, fbt + fw, zfr), new Vector3(fo, ft - fw, zfr), new Vector3(fo - fw, ft - fw, zfr), Amber, Amber);

        // 6. Three stacked green reflective chevrons pointing up: "proceed ahead" in mine signage.
        const float zc = zfr - 0.006f;
        chevronFirstVertex = v.Count;
        const float halfWidth = 0.40f, rise = 0.22f, thickness = 0.13f, spacing = 0.32f;
        for (int i = 0; i < ChevronCount; i++)
        {
            float y = -0.44f + i * spacing;
            Quad(v, c, tri, new Vector3(-halfWidth, y, zc), new Vector3(0f, y + rise, zc), new Vector3(0f, y + rise + thickness, zc), new Vector3(-halfWidth, y + thickness, zc), Emerald, Emerald);
            Quad(v, c, tri, new Vector3(0f, y + rise, zc), new Vector3(halfWidth, y, zc), new Vector3(halfWidth, y + thickness, zc), new Vector3(0f, y + rise + thickness, zc), Emerald, Emerald);
        }

        // 7. Distance readout plate under the board, amber rimmed; the TMP text sits in front.
        const float lw = 0.46f, lb = LabelCentreY - 0.17f, ltp = LabelCentreY + 0.17f, zl = -0.02f, rim = 0.02f;
        Color32 rimCol = new Color32(Amber.r, Amber.g, Amber.b, 210);
        Color32 plate = new Color32(Obsidian.r, Obsidian.g, Obsidian.b, 245);
        Quad(v, c, tri, new Vector3(-lw - rim, lb - rim, zl), new Vector3(lw + rim, lb - rim, zl), new Vector3(lw + rim, ltp + rim, zl), new Vector3(-lw - rim, ltp + rim, zl), rimCol, rimCol);
        Quad(v, c, tri, new Vector3(-lw, lb, zl - 0.004f), new Vector3(lw, lb, zl - 0.004f), new Vector3(lw, ltp, zl - 0.004f), new Vector3(-lw, ltp, zl - 0.004f), plate, plate);

        Mesh m = new Mesh();
        m.name = "EscapeBoardMesh (runtime)";
        m.SetVertices(v);
        m.SetColors(c);
        m.SetTriangles(tri, 0);
        m.RecalculateBounds();
        m.MarkDynamic();
        nodeColors = c.ToArray();
        return m;
    }

    // Quad a-b-d-e (counter-clockwise outline); a and b take 'low', d and e take 'high'.
    static void Quad(List<Vector3> v, List<Color32> c, List<int> tri, Vector3 a, Vector3 b, Vector3 d, Vector3 e, Color32 low, Color32 high)
    {
        int s = v.Count;
        v.Add(a); v.Add(b); v.Add(d); v.Add(e);
        c.Add(low); c.Add(low); c.Add(high); c.Add(high);
        tri.Add(s); tri.Add(s + 1); tri.Add(s + 2);
        tri.Add(s); tri.Add(s + 2); tri.Add(s + 3);
    }

    void BuildDistanceLabel()
    {
        GameObject lg = new GameObject("DistanceReadout", typeof(RectTransform));
        lg.transform.SetParent(currentNode.transform, false);
        lg.transform.localPosition = new Vector3(0f, LabelCentreY, -0.045f);
        TextMeshPro tmp = lg.AddComponent<TextMeshPro>();
        tmp.rectTransform.sizeDelta = new Vector2(0.84f, 0.28f);
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.fontStyle = FontStyles.Bold;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = 0.5f;
        tmp.fontSizeMax = 3.2f;
        tmp.color = TextLight;
        tmp.text = string.Empty;

        Material lm = GetLabelMaterial(tmp);
        if (lm != null) tmp.fontSharedMaterial = lm;
        MeshRenderer r = lg.GetComponent<MeshRenderer>();
        if (r != null)
        {
            r.sortingOrder = 61;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        distanceLabel = tmp;
    }

    // A private copy of the font material with depth test off, so the readout stays on its board.
    Material GetLabelMaterial(TextMeshPro tmp)
    {
        if (labelMaterial != null) return labelMaterial;
        Material src = tmp.fontSharedMaterial;
        if (src == null) return null;
        labelMaterial = new Material(src);
        labelMaterial.name = "EscapeReadoutMat (runtime)";
        labelMaterial.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.Always);
        return labelMaterial;
    }

    void AnimateNode()
    {
        Transform nt = currentNode.transform;
        Vector3 toNode = nt.position - cam.transform.position;
        float dist = toNode.magnitude;
        // Yaw only: the board stays upright like a real roadway sign, and its bevel / top edge
        // show when it sits above or below eye level.
        Vector3 flat = toNode;
        flat.y = 0f;
        if (flat.sqrMagnitude > 0.0004f) nt.rotation = Quaternion.LookRotation(flat, Vector3.up);
        float now = Time.time;
        nt.localScale = Vector3.one * (nodeScale * (1f + 0.035f * Mathf.Sin(now * 5f)));

        // A light sweep climbs the chevrons, like a cap lamp catching retro-reflective tape.
        for (int i = 0; i < ChevronCount; i++)
        {
            float wave = 0.5f + 0.5f * Mathf.Sin(now * 5f - i * 1.2f);
            Color32 col = Color32.Lerp(ChevronDeep, ChevronHot, wave);
            int start = chevronFirstVertex + i * VertsPerChevron;
            for (int k = 0; k < VertsPerChevron; k++) nodeColors[start + k] = col;
        }
        Color32 border = Color32.Lerp(Amber, AmberLight, 0.5f + 0.5f * Mathf.Sin(now * 2.4f));
        for (int k = 0; k < BorderVerts; k++) nodeColors[borderFirstVertex + k] = border;
        currentMesh.colors32 = nodeColors;

        UpdateDistanceLabel(dist);
    }

    // Rewritten only when the displayed tenth changes; strings come from a per-tenth cache.
    void UpdateDistanceLabel(float dist)
    {
        if (distanceLabel == null) return;
        int tenths = Mathf.Clamp(Mathf.RoundToInt(dist * 10f), 0, DistanceCache.Length - 1);
        if (tenths == lastDistanceTenths) return;
        lastDistanceTenths = tenths;
        string s = DistanceCache[tenths];
        if (s == null)
        {
            s = (tenths / 10f).ToString("0.0", CultureInfo.InvariantCulture) + " m";
            DistanceCache[tenths] = s;
        }
        distanceLabel.text = s;
    }

    void UpdateNodeGuidance()
    {
        Vector3 vp = cam.WorldToViewportPoint(currentNode.transform.position);
        bool onScreen = vp.z > 0f && vp.x > 0.04f && vp.x < 0.96f && vp.y > 0.04f && vp.y < 0.96f;

        int state;
        if (onScreen) state = 0;
        else
        {
            Vector3 f = cam.transform.forward; f.y = 0f;
            Vector3 d = currentNode.transform.position - cam.transform.position; d.y = 0f;
            state = Vector3.SignedAngle(f, d, Vector3.up) < 0f ? 1 : 2;
        }

        // Edge indicators are always live (they are the "guide back" cue), the text can be held.
        SetEdgeIndicators(state, 0.55f + 0.45f * Mathf.Sin(Time.time * 7f));

        if (Time.time < guidanceHoldUntil) return;
        if (state == lastGuidanceState) return;
        lastGuidanceState = state;

        string where = "CHECKPOINT " + (nodesCleared + 1) + " / " + NodeYawOffsets.Length;
        if (state == 0) SetGuidance("TAP THE GREEN CHEVRON BOARD  -  " + where, Emerald);
        else if (state == 1) SetGuidance("<<  TURN LEFT  -  " + where, Amber);
        else SetGuidance("TURN RIGHT  >>  -  " + where, Amber);
    }

    void SetEdgeIndicators(int state, float alpha)
    {
        if (edgeLeft != null) edgeLeft.alpha = state == 1 ? alpha : 0f;
        if (edgeRight != null) edgeRight.alpha = state == 2 ? alpha : 0f;
    }

    void HandleTaps()
    {
        Touchscreen ts = Touchscreen.current;
        if (ts != null)
        {
            // Checked per finger, so the trainee can tap while the other thumb holds the joystick.
            foreach (TouchControl t in ts.touches)
            {
                if (t.press.wasPressedThisFrame && TryMarkNode(t.position.ReadValue())) return;
            }
        }
        Pointer p = Pointer.current;
        if (p != null && !(p is Touchscreen) && p.press.wasPressedThisFrame) TryMarkNode(p.position.ReadValue());
    }

    // Tests against the projected screen position, so no collider or raycaster is needed and the
    // tap target stays a usable size for a gloved, shaking thumb at any distance.
    bool TryMarkNode(Vector2 screenPos)
    {
        if (currentNode == null) return false;
        Vector3 sp = cam.WorldToScreenPoint(currentNode.transform.position);
        if (sp.z <= 0f) return false;
        float radius = Mathf.Min(Screen.width, Screen.height) * 0.16f;
        if ((new Vector2(sp.x, sp.y) - screenPos).sqrMagnitude > radius * radius) return false;
        if (IsOverOtherUI(screenPos)) return false;

        nodesCleared++;
        if (pips != null && nodesCleared - 1 < pips.Length) pips[nodesCleared - 1].color = Emerald;
        PlayCue(markClip, 1f);
        Pulse(Emerald, 0.35f);
        Buzz(HapticKind.Confirm);

        if (nodesCleared < NodeYawOffsets.Length)
        {
            SetGuidance("CHECKPOINT " + nodesCleared + " MARKED. FIND THE NEXT CHEVRON.", Emerald);
            guidanceHoldUntil = Time.time + 1.2f;
            SpawnNextNode();
        }
        else DestroyCurrentNode();
        return true;
    }

    // This class has no raycast targets, so any hit belongs to another button such as the
    // drill's action button. That button keeps the tap.
    private readonly List<RaycastResult> uiHits = new List<RaycastResult>();
    bool IsOverOtherUI(Vector2 screenPos)
    {
        EventSystem es = EventSystem.current;
        if (es == null) return false;
        PointerEventData ped = new PointerEventData(es) { position = screenPos };
        uiHits.Clear();
        es.RaycastAll(ped, uiHits);
        return uiHits.Count > 0;
    }

    void SetGuidance(string text, Color col)
    {
        if (guidanceText == null) return;
        guidanceText.text = text;
        guidanceText.color = col;
    }

    void DestroyCurrentNode()
    {
        // The readout is a child of the board, so destroying the board releases it too.
        if (currentNode != null) Destroy(currentNode);
        if (currentMesh != null) Destroy(currentMesh);
        currentNode = null;
        currentMesh = null;
        nodeColors = null;
        distanceLabel = null;
        lastDistanceTenths = -1;
    }

    // =====================================================================================
    //  BUILD: ATMOSPHERE
    // =====================================================================================
    void BuildAtmosphere()
    {
        atmosphereRoot = new GameObject("SmokeAtmosphereCanvas");
        Canvas canvas = atmosphereRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = cam;
        canvas.planeDistance = Mathf.Max(cam.nearClipPlane + 0.1f, 0.25f);
        canvas.sortingOrder = 50;      // below the board renderers (60)
        AddScaler(atmosphereRoot);

        Texture2D farTex = MakeSmokeTexture(47);
        Texture2D nearTex = MakeSmokeTexture(11);
        Texture2D swirlTex = MakeSwirlTexture(83);
        Texture2D glowTex = MakeTexture(128, TextureWrapMode.Clamp, (x, y) =>
        {
            float r = new Vector2((x + 0.5f) / 64f - 1f, (y + 0.5f) / 64f - 1f).magnitude;
            float k = 1f - Mathf.SmoothStep(0f, 1f, r);
            return new Color(1f, 1f, 1f, Mathf.Pow(Mathf.Clamp01(k), 1.8f));
        });
        vignetteTexture = MakeTexture(128, TextureWrapMode.Clamp, (x, y) =>
        {
            float r = new Vector2((x + 0.5f) / 64f - 1f, (y + 0.5f) / 64f - 1f).magnitude;
            return new Color(1f, 1f, 1f, Mathf.Pow(Mathf.SmoothStep(0.3f, 1.2f, r), 1.3f));
        });

        // Back to front: obsidian dust base, four turbulent dust layers, cap-lamp hotspot and
        // lit dust, beacon scatter, heartbeat vignette.
        RectTransform baseRT = NewRect("DustBase", atmosphereRoot.transform);
        Stretch(baseRT, -80f);
        smokeBase = baseRT.gameObject.AddComponent<Image>();
        smokeBase.raycastTarget = false;
        smokeBase.color = Color.clear;

        layers = new SmokeLayer[4];
        layers[0] = NewSmokeLayer("DustFar", farTex, new Vector2(-0.009f, -0.012f), new Vector2(1.6f, 1.7f),
                                  0f, 4f, 0.05f, new Color(0.05f, 0.055f, 0.06f), 0.72f, 0.45f);
        layers[1] = NewSmokeLayer("DustSwirl", swirlTex, new Vector2(0.006f, -0.015f), new Vector2(2.0f, 2.0f),
                                  2.2f, 3f, 0.07f, new Color(0.07f, 0.07f, 0.075f), 0.55f, 0.8f);
        layers[2] = NewSmokeLayer("DustMid", farTex, new Vector2(-0.014f, -0.022f), new Vector2(2.2f, 2.4f),
                                  -1.1f, 6f, 0.09f, new Color(0.04f, 0.042f, 0.046f), 0.5f, 0.6f);
        layers[3] = NewSmokeLayer("DustNear", nearTex, new Vector2(0.018f, -0.03f), new Vector2(2.8f, 2.9f),
                                  0f, 5f, 0.12f, new Color(0.03f, 0.03f, 0.032f), 0.6f, 1f);

        // Cap lamp: warm hotspot, and a soft-masked faster dust layer the lamp lights up.
        lampGlowRT = NewRect("CapLampGlow", atmosphereRoot.transform);
        Centre(lampGlowRT, new Vector2(1250f, 1450f));
        lampGlow = lampGlowRT.gameObject.AddComponent<RawImage>();
        lampGlow.texture = glowTex;
        lampGlow.raycastTarget = false;
        lampGlow.color = Color.clear;

        lampBeamRT = NewRect("CapLampBeam", atmosphereRoot.transform);
        Centre(lampBeamRT, new Vector2(1150f, 1150f));
        RectMask2D beamMask = lampBeamRT.gameObject.AddComponent<RectMask2D>();
        beamMask.softness = new Vector2Int(400, 400);
        RectTransform lit = NewRect("LitDust", lampBeamRT);
        Stretch(lit, 0f);
        lampDust = lit.gameObject.AddComponent<RawImage>();
        lampDust.texture = nearTex;
        lampDust.raycastTarget = false;
        lampDust.color = Color.clear;

        // Emergency beacons off to either side, glimpsed only as light scattered in the dust.
        strobeAmber = NewGlow("BeaconAmber", glowTex, new Vector2(0.16f, 0.78f), 1500f);
        strobeRed = NewGlow("BeaconCrimson", glowTex, new Vector2(0.84f, 0.70f), 1500f);

        RectTransform vrt = NewRect("HeartbeatVignette", atmosphereRoot.transform);
        Stretch(vrt, -80f);
        vignette = vrt.gameObject.AddComponent<RawImage>();
        vignette.texture = vignetteTexture;
        vignette.raycastTarget = false;
        vignette.color = Color.clear;
        vignetteRT = vrt;
    }

    SmokeLayer NewSmokeLayer(string name, Texture2D tex, Vector2 drift, Vector2 tiling, float spin, float swing,
                             float swingRate, Color tint, float alpha, float scatter)
    {
        RectTransform rt = NewRect(name, atmosphereRoot.transform);
        Centre(rt, new Vector2(LayerSpan, LayerSpan));
        RawImage img = rt.gameObject.AddComponent<RawImage>();
        img.texture = tex;
        img.raycastTarget = false;
        img.color = Color.clear;

        SmokeLayer l = new SmokeLayer();
        l.img = img;
        l.rt = rt;
        l.offset = new Vector2(UnityEngine.Random.value, UnityEngine.Random.value);
        l.drift = drift;
        l.tiling = tiling;
        l.spin = spin;
        l.angle = UnityEngine.Random.Range(0f, 360f);
        l.swing = swing;
        l.swingRate = swingRate;
        l.phase = UnityEngine.Random.Range(0f, 6.2832f);
        l.tint = tint;
        l.alpha = alpha;
        l.scatter = scatter;
        return l;
    }

    RawImage NewGlow(string name, Texture2D tex, Vector2 anchor, float size)
    {
        RectTransform rt = NewRect(name, atmosphereRoot.transform);
        rt.anchorMin = anchor;
        rt.anchorMax = anchor;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(size, size);
        RawImage img = rt.gameObject.AddComponent<RawImage>();
        img.texture = tex;
        img.raycastTarget = false;
        img.color = Color.clear;
        return img;
    }

    Texture2D MakeSmokeTexture(int seed)
    {
        const int size = 128;
        return MakeTexture(size, TextureWrapMode.Repeat, (x, y) =>
        {
            float n = Fbm((float)x / size, (float)y / size, 4, 4, seed);
            return new Color(1f, 1f, 1f, Mathf.SmoothStep(0.32f, 0.72f, n));
        });
    }

    // Domain-warped noise: curling, smeared plumes. Every term is periodic in u and v, so the
    // texture still tiles without a seam.
    Texture2D MakeSwirlTexture(int seed)
    {
        const int size = 128;
        return MakeTexture(size, TextureWrapMode.Repeat, (x, y) =>
        {
            float u = (float)x / size, v = (float)y / size;
            float wx = Fbm(u + 0.31f, v + 0.17f, 3, 3, seed + 5);
            float wy = Fbm(u + 0.73f, v + 0.59f, 3, 3, seed + 9);
            float n = Fbm(u + 0.45f * (wx - 0.5f), v + 0.45f * (wy - 0.5f), 4, 4, seed);
            return new Color(1f, 1f, 1f, Mathf.SmoothStep(0.30f, 0.75f, n));
        });
    }

    Texture2D MakeTexture(int size, TextureWrapMode wrap, Func<int, int, Color> pixel)
    {
        Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, false);
        t.name = "SmokeMazeTex (runtime)";
        t.wrapMode = wrap;
        t.filterMode = FilterMode.Bilinear;
        Color[] px = new Color[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                px[y * size + x] = pixel(x, y);
        t.SetPixels(px);
        t.Apply(false, true);          // true frees the CPU copy once it is on the GPU
        generatedTextures.Add(t);
        return t;
    }

    // Noise wraps at the texture edge, so the scrolling smoke has no visible seam.
    static float Hash(int x, int y, int seed)
    {
        unchecked
        {
            int h = x * 374761393 + y * 668265263 + seed * 1442695041;
            h = (h ^ (h >> 13)) * 1274126177;
            h ^= h >> 16;
            return (h & 0x7fffffff) / (float)int.MaxValue;
        }
    }

    static float ValueNoise(float x, float y, int period, int seed)
    {
        int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
        float fx = x - x0, fy = y - y0;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);
        int xa = ((x0 % period) + period) % period, xb = (xa + 1) % period;
        int ya = ((y0 % period) + period) % period, yb = (ya + 1) % period;
        return Mathf.Lerp(Mathf.Lerp(Hash(xa, ya, seed), Hash(xb, ya, seed), fx),
                          Mathf.Lerp(Hash(xa, yb, seed), Hash(xb, yb, seed), fx), fy);
    }

    static float Fbm(float u, float v, int basePeriod, int octaves, int seed)
    {
        float sum = 0f, amp = 0.5f, norm = 0f;
        int per = basePeriod;
        for (int i = 0; i < octaves; i++)
        {
            sum += amp * ValueNoise(u * per, v * per, per, seed + i * 31);
            norm += amp;
            amp *= 0.5f;
            per *= 2;
        }
        return sum / norm;
    }

    // =====================================================================================
    //  BUILD: TACTICAL HUD (obsidian glass)
    // =====================================================================================
    void BuildHud()
    {
        hudRoot = new GameObject("SmokeHudCanvas");
        Canvas canvas = hudRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 99;      // the drill HUD (100) stays on top
        hudScaler = AddScaler(hudRoot);
        circleSprite = MakeCircleSprite();

        // Feedback pulse (checkpoint marked / failure): a coloured rim glow, never blocks taps.
        RectTransform fl = NewRect("FeedbackRim", hudRoot.transform);
        Stretch(fl, -40f);
        flashImage = fl.gameObject.AddComponent<RawImage>();
        flashImage.texture = vignetteTexture;
        flashImage.color = Color.clear;
        flashImage.raycastTarget = false;

        safeRoot = NewRect("SafeArea", hudRoot.transform);
        Stretch(safeRoot, 0f);

        // A column in the free band beside / below the drill HUD rows. All of it is non-interactive:
        // nothing here should catch a tap meant for a board.
        column = NewRect("TacticalColumn", safeRoot);
        hudGroup = column.gameObject.AddComponent<CanvasGroup>();
        hudGroup.alpha = 0f;
        hudGroup.interactable = false;
        hudGroup.blocksRaycasts = false;

        VerticalLayoutGroup vlg = column.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 8f;
        vlg.childAlignment = TextAnchor.UpperCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        BuildAlertPanel(column);
        BuildGaugePanel(column);
        BuildGuidancePanel(column);
        BuildEdgeIndicators();

        lastSafeArea = new Rect(-1f, -1f, 0f, 0f);
        lastScreen = new Vector2Int(-1, -1);
        UpdateSafeArea();
    }

    void BuildAlertPanel(RectTransform parent)
    {
        RectTransform panel = NewPanel("AlertPanel", parent, 112f);

        RectTransform bar = NewRect("AlertBar", panel);
        bar.anchorMin = Vector2.zero;
        bar.anchorMax = new Vector2(0f, 1f);
        bar.pivot = new Vector2(0f, 0.5f);
        bar.offsetMin = new Vector2(0f, 14f);
        bar.offsetMax = new Vector2(6f, -14f);
        alertBar = bar.gameObject.AddComponent<Image>();
        alertBar.color = HazardRed;
        alertBar.raycastTarget = false;

        TextMeshProUGUI header = AddText("AlertHeader", panel, alertHeader, 38f, AmberLight, TextAlignmentOptions.Left, FontStyles.Bold);
        RectTransform hrt = header.rectTransform;
        hrt.anchorMin = new Vector2(0f, 0.42f);
        hrt.anchorMax = Vector2.one;
        hrt.pivot = new Vector2(0.5f, 0.5f);
        hrt.offsetMin = new Vector2(28f, 0f);
        hrt.offsetMax = new Vector2(-176f, -10f);
        header.enableAutoSizing = true;
        header.fontSizeMin = 24f;
        header.fontSizeMax = 38f;

        TextMeshProUGUI sub = AddText("AlertSub", panel, "SCENARIO 01  /  DON SELF-RESCUER  /  FOLLOW THE REFLECTIVE BOARDS", 20f, TextMuted, TextAlignmentOptions.Left, FontStyles.Normal);
        RectTransform srt = sub.rectTransform;
        srt.anchorMin = Vector2.zero;
        srt.anchorMax = new Vector2(1f, 0.42f);
        srt.pivot = new Vector2(0.5f, 0.5f);
        srt.offsetMin = new Vector2(28f, 10f);
        srt.offsetMax = new Vector2(-176f, 0f);
        sub.enableAutoSizing = true;
        sub.fontSizeMin = 14f;
        sub.fontSizeMax = 20f;
        sub.characterSpacing = 2f;

        // Heart-rate chip: the same beat clock that drives the vignette and the thump.
        RectTransform chip = NewRect("HeartRate", panel);
        chip.anchorMin = new Vector2(1f, 0.5f);
        chip.anchorMax = new Vector2(1f, 0.5f);
        chip.pivot = new Vector2(1f, 0.5f);
        chip.anchoredPosition = new Vector2(-16f, 0f);
        chip.sizeDelta = new Vector2(150f, 64f);
        Image chipImg = chip.gameObject.AddComponent<Image>();
        chipImg.color = new Color(1f, 1f, 1f, 0.05f);
        chipImg.raycastTarget = false;
        Outline chipRim = chip.gameObject.AddComponent<Outline>();
        chipRim.effectColor = RimLight;
        chipRim.effectDistance = new Vector2(1.5f, -1.5f);
        chipRim.useGraphicAlpha = false;

        RectTransform dot = NewRect("HeartDot", chip);
        dot.anchorMin = new Vector2(0f, 0.5f);
        dot.anchorMax = new Vector2(0f, 0.5f);
        dot.pivot = new Vector2(0.5f, 0.5f);
        dot.anchoredPosition = new Vector2(24f, 0f);
        dot.sizeDelta = new Vector2(18f, 18f);
        heartDot = dot.gameObject.AddComponent<Image>();
        heartDot.sprite = circleSprite;
        heartDot.color = HazardRed;
        heartDot.raycastTarget = false;

        heartText = AddText("HeartValue", chip, "60 BPM", 26f, TextLight, TextAlignmentOptions.Right, FontStyles.Bold);
        Stretch(heartText.rectTransform, 0f);
        heartText.rectTransform.offsetMin = new Vector2(40f, 0f);
        heartText.rectTransform.offsetMax = new Vector2(-12f, 0f);
        heartText.textWrappingMode = TextWrappingModes.NoWrap;
    }

    void BuildGaugePanel(RectTransform parent)
    {
        RectTransform panel = NewPanel("AirGaugePanel", parent, 106f);

        RectTransform accent = NewRect("TelemetryAccent", panel);
        accent.anchorMin = Vector2.zero;
        accent.anchorMax = new Vector2(0f, 1f);
        accent.pivot = new Vector2(0f, 0.5f);
        accent.offsetMin = new Vector2(0f, 14f);
        accent.offsetMax = new Vector2(6f, -14f);
        Image accentImg = accent.gameObject.AddComponent<Image>();
        accentImg.color = Cyan;
        accentImg.raycastTarget = false;

        TextMeshProUGUI label = AddText("GaugeLabel", panel, "SELF-RESCUER AIR RESERVE", 24f, TextMuted, TextAlignmentOptions.Left, FontStyles.Bold);
        PlaceTopBand(label.rectTransform, 28f, -200f);
        label.enableAutoSizing = true;
        label.fontSizeMin = 18f;
        label.fontSizeMax = 24f;
        label.characterSpacing = 4f;

        gaugeValue = AddText("GaugeValue", panel, "", 38f, CyanLight, TextAlignmentOptions.Right, FontStyles.Bold);
        RectTransform vrt = gaugeValue.rectTransform;
        vrt.anchorMin = new Vector2(1f, 1f);
        vrt.anchorMax = new Vector2(1f, 1f);
        vrt.pivot = new Vector2(1f, 1f);
        vrt.anchoredPosition = new Vector2(-22f, -6f);
        vrt.sizeDelta = new Vector2(190f, 50f);

        RectTransform track = NewRect("GaugeTrack", panel);
        track.anchorMin = Vector2.zero;
        track.anchorMax = new Vector2(1f, 0f);
        track.pivot = new Vector2(0.5f, 0f);
        track.anchoredPosition = new Vector2(3f, 16f);
        track.sizeDelta = new Vector2(-50f, 22f);
        Image trackImg = track.gameObject.AddComponent<Image>();
        trackImg.color = new Color(1f, 1f, 1f, 0.07f);
        trackImg.raycastTarget = false;
        Outline trackRim = track.gameObject.AddComponent<Outline>();
        trackRim.effectColor = RimLight;
        trackRim.effectDistance = new Vector2(1.5f, -1.5f);
        trackRim.useGraphicAlpha = false;

        gaugeFill = NewRect("GaugeFill", track);
        Stretch(gaugeFill, 0f);
        gaugeFillImage = gaugeFill.gameObject.AddComponent<Image>();
        gaugeFillImage.raycastTarget = false;

        // Segment ticks make it read as an instrument, and easier to judge at a glance.
        for (int i = 1; i < 10; i++)
        {
            RectTransform tick = NewRect("Tick", track);
            tick.anchorMin = new Vector2(i / 10f, 0f);
            tick.anchorMax = new Vector2(i / 10f, 1f);
            tick.pivot = new Vector2(0.5f, 0.5f);
            tick.anchoredPosition = Vector2.zero;
            tick.sizeDelta = new Vector2(3f, 0f);
            Image ti = tick.gameObject.AddComponent<Image>();
            ti.color = Obsidian;
            ti.raycastTarget = false;
        }
    }

    void BuildGuidancePanel(RectTransform parent)
    {
        RectTransform panel = NewPanel("GuidancePanel", parent, 96f);

        guidanceText = AddText("Guidance", panel, "", 30f, AmberLight, TextAlignmentOptions.Left, FontStyles.Bold);
        RectTransform grt = guidanceText.rectTransform;
        Stretch(grt, 0f);
        grt.offsetMin = new Vector2(24f, 4f);
        grt.offsetMax = new Vector2(-170f, -4f);
        guidanceText.enableAutoSizing = true;
        guidanceText.fontSizeMin = 22f;
        guidanceText.fontSizeMax = 30f;

        RectTransform row = NewRect("CheckpointPips", panel);
        row.anchorMin = new Vector2(1f, 0.5f);
        row.anchorMax = new Vector2(1f, 0.5f);
        row.pivot = new Vector2(1f, 0.5f);
        row.anchoredPosition = new Vector2(-22f, 0f);
        row.sizeDelta = new Vector2(126f, 26f);
        HorizontalLayoutGroup hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.spacing = 14f;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = true;
        hlg.childForceExpandHeight = true;

        pips = new Image[NodeYawOffsets.Length];
        for (int i = 0; i < pips.Length; i++)
        {
            RectTransform pip = NewRect("Pip" + i, row);
            pips[i] = pip.gameObject.AddComponent<Image>();
            pips[i].sprite = circleSprite;
            pips[i].preserveAspect = true;
            pips[i].color = new Color(1f, 1f, 1f, 0.16f);
            pips[i].raycastTarget = false;
        }
    }

    // Glass tabs on the screen edges with an emerald rail: point the way back to the board.
    void BuildEdgeIndicators()
    {
        edgeLeft = BuildEdge("EdgeLeft", true);
        edgeRight = BuildEdge("EdgeRight", false);
    }

    CanvasGroup BuildEdge(string name, bool left)
    {
        RectTransform rt = NewRect(name, safeRoot);
        Vector2 a = left ? new Vector2(0f, 0.5f) : new Vector2(1f, 0.5f);
        rt.anchorMin = a;
        rt.anchorMax = a;
        rt.pivot = a;
        rt.anchoredPosition = new Vector2(left ? 8f : -8f, 0f);
        rt.sizeDelta = new Vector2(112f, 320f);
        CanvasGroup g = rt.gameObject.AddComponent<CanvasGroup>();
        g.alpha = 0f;
        g.interactable = false;
        g.blocksRaycasts = false;

        Image bg = rt.gameObject.AddComponent<Image>();
        bg.color = Glass;
        bg.raycastTarget = false;
        Outline rim = rt.gameObject.AddComponent<Outline>();
        rim.effectColor = RimLight;
        rim.effectDistance = new Vector2(1.5f, -1.5f);
        rim.useGraphicAlpha = false;

        RectTransform bar = NewRect("Rail", rt);
        bar.anchorMin = left ? new Vector2(0f, 0f) : new Vector2(1f, 0f);
        bar.anchorMax = left ? new Vector2(0f, 1f) : new Vector2(1f, 1f);
        bar.pivot = left ? new Vector2(0f, 0.5f) : new Vector2(1f, 0.5f);
        bar.anchoredPosition = Vector2.zero;
        bar.sizeDelta = new Vector2(6f, -24f);
        Image bi = bar.gameObject.AddComponent<Image>();
        bi.color = Emerald;
        bi.raycastTarget = false;

        TextMeshProUGUI arrow = AddText("Arrow", rt, left ? "<\n<\n<" : ">\n>\n>", 64f, Emerald, TextAlignmentOptions.Center, FontStyles.Bold);
        Stretch(arrow.rectTransform, 0f);
        arrow.rectTransform.offsetMin = new Vector2(left ? 10f : 0f, 0f);
        arrow.rectTransform.offsetMax = new Vector2(left ? 0f : -10f, 0f);
        arrow.lineSpacing = -30f;
        return g;
    }

    // ---------------------------------------------------------------- UI helpers
    static CanvasScaler AddScaler(GameObject canvasObject)
    {
        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080f, 1920f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        return scaler;
    }

    static RectTransform NewRect(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static void Stretch(RectTransform rt, float inset)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = new Vector2(inset, inset);
        rt.offsetMax = new Vector2(-inset, -inset);
    }

    static void Centre(RectTransform rt, Vector2 size)
    {
        Vector2 mid = new Vector2(0.5f, 0.5f);
        rt.anchorMin = mid;
        rt.anchorMax = mid;
        rt.pivot = mid;
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = size;
    }

    static void PlaceTopBand(RectTransform rt, float left, float right)
    {
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.offsetMin = new Vector2(left, -50f);
        rt.offsetMax = new Vector2(right, -12f);
    }

    // Frosted obsidian glass with a 1.5 px light rim and a faint top-edge specular line.
    static RectTransform NewPanel(string name, Transform parent, float height)
    {
        RectTransform rt = NewRect(name, parent);
        Image img = rt.gameObject.AddComponent<Image>();
        img.color = Glass;
        img.raycastTarget = false;
        Outline rim = rt.gameObject.AddComponent<Outline>();
        rim.effectColor = RimLight;
        rim.effectDistance = new Vector2(1.5f, -1.5f);
        rim.useGraphicAlpha = false;

        RectTransform spec = NewRect("Specular", rt);
        spec.anchorMin = new Vector2(0f, 1f);
        spec.anchorMax = new Vector2(1f, 1f);
        spec.pivot = new Vector2(0.5f, 1f);
        spec.offsetMin = new Vector2(14f, -1.5f);
        spec.offsetMax = new Vector2(-14f, 0f);
        Image si = spec.gameObject.AddComponent<Image>();
        si.color = new Color(1f, 1f, 1f, 0.22f);
        si.raycastTarget = false;

        LayoutElement le = rt.gameObject.AddComponent<LayoutElement>();
        le.minHeight = height;
        le.preferredHeight = height;
        return rt;
    }

    static TextMeshProUGUI AddText(string name, Transform parent, string text, float size, Color col, TextAlignmentOptions align, FontStyles style)
    {
        RectTransform rt = NewRect(name, parent);
        TextMeshProUGUI t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        t.text = text;
        t.fontSize = size;
        t.color = col;
        t.alignment = align;
        t.fontStyle = style;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.Normal;
        return t;
    }

    // Anti-aliased disc for the heart dot and checkpoint pips (texture tracked, sprite in Cleanup).
    Sprite MakeCircleSprite()
    {
        const int size = 64;
        Texture2D t = MakeTexture(size, TextureWrapMode.Clamp, (x, y) =>
        {
            float r = new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f).magnitude;
            return new Color(1f, 1f, 1f, Mathf.Clamp01(size * 0.5f - 1.5f - r));
        });
        Sprite s = Sprite.Create(t, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        s.name = "SmokeMazeDot (runtime)";
        return s;
    }

    // =====================================================================================
    //  AUDIO (synthesised PCM, released in Cleanup)
    // =====================================================================================
    void BuildAudio()
    {
        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 0f;

        const int rate = 44100;
        // Checkpoint marked: two-note confirm.
        markClip = Synth("SmokeMazeMark", rate, 0.28f, t =>
        {
            float hz = t < 0.09f ? 880f : 1318.5f;
            return Mathf.Sin(2f * Mathf.PI * hz * t) * 0.4f * Mathf.Exp(-t * 7f);
        });
        // All clear: rising triad.
        clearClip = Synth("SmokeMazeClear", rate, 0.7f, t =>
        {
            float hz = t < 0.18f ? 659.3f : t < 0.36f ? 830.6f : 987.8f;
            return Mathf.Sin(2f * Mathf.PI * hz * t) * 0.35f * Mathf.Exp(-(t % 0.18f) * 5f);
        });
        // Air exhausted: low falling buzz.
        failClip = Synth("SmokeMazeFail", rate, 0.9f, t =>
        {
            float hz = Mathf.Lerp(220f, 110f, t / 0.9f);
            return Mathf.Sign(Mathf.Sin(2f * Mathf.PI * hz * t)) * 0.22f * Mathf.Exp(-t * 2.5f);
        });
        // Heartbeat: soft low "lub" then a quieter "dub", HeartDubOffset apart (matches the vignette).
        heartClip = Synth("SmokeMazeHeart", rate, 0.42f, t =>
            Thump(t, 0f, 58f, 0.6f) + Thump(t, HeartDubOffset, 50f, 0.42f));
    }

    static float Thump(float t, float start, float hz, float gain)
    {
        float x = t - start;
        if (x < 0f) return 0f;
        // Slight pitch drop and a 2.5 ms attack keep it a soft thud rather than a click.
        float f = hz * (1f + 0.5f * Mathf.Exp(-x * 30f));
        return Mathf.Sin(2f * Mathf.PI * f * x) * gain * Mathf.Exp(-x * 16f) * Mathf.Min(1f, x * 400f);
    }

    AudioClip Synth(string name, int rate, float seconds, Func<float, float> f)
    {
        int n = Mathf.CeilToInt(rate * seconds);
        float[] d = new float[n];
        for (int i = 0; i < n; i++) d[i] = Mathf.Clamp(f((float)i / rate), -1f, 1f);
        AudioClip c = AudioClip.Create(name, n, 1, rate, false);
        c.SetData(d, 0);
        generatedClips.Add(c);
        return c;
    }

    void PlayCue(AudioClip clip, float volume)
    {
        if (audioSource != null && clip != null) audioSource.PlayOneShot(clip, volume);
    }

    // =====================================================================================
    //  HAPTICS (Android VibrationEffect waveforms, same signatures as the drill)
    // =====================================================================================
    private enum HapticKind { Confirm, Success, Warning, Failure }

#if UNITY_ANDROID && !UNITY_EDITOR
    private static AndroidJavaObject androidVibrator;
    private static int androidApi = -1;
    private static bool androidHapticsDead;
#endif

    void Buzz(HapticKind kind)
    {
        if (!enableHaptics) return;
#if UNITY_ANDROID && !UNITY_EDITOR
        if (androidHapticsDead) { Handheld.Vibrate(); return; }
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
            switch (kind)
            {
                case HapticKind.Confirm: timings = new long[] { 0, 26, 50, 40 }; amps = new int[] { 0, 150, 0, 190 }; break;
                case HapticKind.Success: timings = new long[] { 0, 30, 45, 30, 45, 70 }; amps = new int[] { 0, 170, 0, 200, 0, 255 }; break;
                case HapticKind.Warning: timings = new long[] { 0, 45, 70, 45 }; amps = new int[] { 0, 200, 0, 200 }; break;
                default: timings = new long[] { 0, 260 }; amps = new int[] { 0, 255 }; break;
            }
            if (androidApi >= 26)
            {
                using (AndroidJavaClass fx = new AndroidJavaClass("android.os.VibrationEffect"))
                using (AndroidJavaObject effect = fx.CallStatic<AndroidJavaObject>("createWaveform", timings, amps, -1))
                    androidVibrator.Call("vibrate", effect);
            }
            else androidVibrator.Call("vibrate", timings, -1);
        }
        catch (Exception e)
        {
            androidHapticsDead = true;
            Debug.LogWarning("[SmokeMaze] Haptics unavailable, falling back: " + e.Message);
            Handheld.Vibrate();
        }
#endif
    }

    // =====================================================================================
    //  CLEANUP
    // =====================================================================================
    // Runtime textures, sprites, meshes, materials and clips are not freed by destroying their
    // users, so each is released explicitly here. Safe to call repeatedly.
    void Cleanup()
    {
        DestroyCurrentNode();
        if (atmosphereRoot != null) Destroy(atmosphereRoot);
        if (hudRoot != null) Destroy(hudRoot);
        atmosphereRoot = null;
        hudRoot = null;
        safeRoot = null;
        column = null;
        hudScaler = null;
        hudGroup = null;
        alertBar = null;
        heartDot = null;
        heartText = null;
        flashImage = null;
        gaugeValue = null;
        guidanceText = null;
        gaugeFill = null;
        gaugeFillImage = null;
        edgeLeft = null;
        edgeRight = null;
        pips = null;
        layers = null;
        smokeBase = null;
        lampGlow = null;
        lampDust = null;
        strobeAmber = null;
        strobeRed = null;
        vignette = null;
        lampGlowRT = null;
        lampBeamRT = null;
        vignetteRT = null;
        vignetteTexture = null;

        if (circleSprite != null) Destroy(circleSprite);
        circleSprite = null;
        foreach (Texture2D t in generatedTextures) if (t != null) Destroy(t);
        generatedTextures.Clear();

        if (chevronMaterial != null) Destroy(chevronMaterial);
        chevronMaterial = null;
        if (labelMaterial != null) Destroy(labelMaterial);
        labelMaterial = null;

        if (audioSource != null)
        {
            audioSource.Stop();
            Destroy(audioSource);
        }
        audioSource = null;
        foreach (AudioClip c in generatedClips) if (c != null) Destroy(c);
        generatedClips.Clear();
        markClip = null;
        clearClip = null;
        failClip = null;
        heartClip = null;
    }
}
