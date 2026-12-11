# CoalMineVR — Complete Project Context & Technical Architecture

> **Comprehensive Technical Context, Architecture, Implementation Details, and Roadmap**  
> *Project Name:* Coal Mine AR/VR Safety Training & Skill Assessment System  
> *Repository:* `CoalMineVR`  
> *Academic Affiliation:* Department of Computer Science & Engineering (Artificial Intelligence and Machine Learning), Vishwakarma Institute of Technology (VIT), Pune  
> *Project Guide:* Prof. Kalyani Ghuge  
> *Domain Problem Statement:* SIH 2022 Problem Statement **NC737** (Ministry of Coal / Coal India Limited) & Directorate General of Mines Safety (DGMS) Standards  
> *Project Team:*
> - Bramha Vinayak Gulavani (Roll No. 12520068)
> - Krushnansh Sanjay Meher (Roll No. 1252030009)
> - Harshvardhan Shivaji Dhere (Roll No. 1252030014)
> - Atharv Dilip Rahate (Roll No. 1252030026)

---

## 1. Executive Summary & Purpose

Underground coal mining is among the most hazardous industrial environments globally, fraught with risks including roof falls, strata collapses, toxic/explosive gas outbursts (methane $CH_4$, carbon monoxide $CO$), coal dust explosions, and misfired blasting rounds. Standard physical mock drills are expensive, dangerous, logistically complex, and unable to safely reproduce true life-or-death decision pressure.

**CoalMineVR** is a comprehensive, multi-platform XR training and assessment ecosystem designed to bridge this critical safety gap. Delivered as a native Android application paired with an industrial web analytics platform, it provides:
1. **Interactive AR Safety Gear & Hazard Signage Inspection**: Uses augmented reality target recognition to inspect essential personal protective equipment (PPE) and mine hazard signs, complete with animated 3D holograms, interactive quizzes, and competency scoring.
2. **Immersive VR Mine Disaster Drills**: Features a zero-asset procedural simulation engine generating high-stakes hazard scenarios:
   - **Scenario 1: Roof Fall, Toxic Gas Outburst & Blackout Evacuation** (incorporating strata sounding, cave-in retreat, self-rescuer respirator donning, and zero-visibility smoke maze escape).
   - **Scenario 2: Controlled Underground Blasting & Misfire Lockdown Protocol** (circuit galvanometer testing, sentry post clearance, detonation execution, and DGMS misfire cool-down protocols).
3. **Trainer Dashboard & Cloud Analytics**: A full-stack telemetry platform (Node.js/Express, MongoDB, React, Tailwind CSS, Recharts) that collects training session metrics, evaluates trainee performance against DGMS benchmarks, and provides actionable safety insights.

---

## 2. Complete Technology Stack

| Layer | Component | Technologies & Versions | Purpose & Capabilities |
|---|---|---|---|
| **XR Engine** | Game Engine & Pipeline | Unity 6 (`6000.5.10f1` / `6000.x`), Universal Render Pipeline (URP 17.5.0) | Cross-platform rendering, custom procedural shaders, high-performance mobile graphics. |
| **Mobile Runtime** | Target Platform | Android 10+ (API Level 29+), IL2CPP, ARM64 | Optimized for modern Android smartphones (tested on Samsung Galaxy S24 FE). |
| **AR Subsystem** | Computer Vision | Unity AR Foundation 6.5.0, ARCore XR Plugin 6.5.0 | 2D image target tracking, camera pass-through rendering, surface plane detection. |
| **VR Subsystem** | Interaction & VR | XR Interaction Toolkit 3.5.1, OpenXR Plugin 1.17.1, Unity Input System 1.20.0 | Touchscreen virtual joystick, touch-drag look, device gyroscope/IMU sensor tracking. |
| **UI & Audio** | In-Engine Presentation | TextMesh Pro, Procedural Synthesis | Zero-texture UI drawing, procedural brushed metal shaders, synthesized tones & alarms. |
| **Client Data Layer**| Sync & Persistence | C# `UnityWebRequest`, Local JSON Serialization | Offline-first local disk logging (`Application.persistentDataPath`), asynchronous HTTP POST sync. |
| **Backend API** | REST Microservice | Node.js, Express 5.3.0, Mongoose 9.11.4, CORS, Dotenv | Ingestion of trainee session records, health checks, aggregation for the dashboard. |
| **Database** | Session Persistence | MongoDB (Local `127.0.0.1:27017` / MongoDB Atlas Cloud) | Document schema storing scores, pass/fail status, trainee IDs, modes, and timestamps. |
| **Trainer Dashboard**| Web Front-end | React 19.3.1, Vite 8.3.4, Tailwind CSS 4.3.3, Lucide React 1.61.0, Recharts 3.10.1 | Industrial supervisory console with live telemetry, pass-rate trends, and filterable tables. |

---

## 3. Repository Directory Tree

```
CoalMineVR/
├── .git/                                   # Git version control metadata
├── .gitattributes                          # Git LFS configuration for binaries
├── .gitignore                              # Comprehensive Unity & Node ignore patterns
├── .vscode/                                # VS Code project settings & launch configs
├── Assembly-CSharp.csproj                  # Generated C# runtime project file
├── Assembly-CSharp-Editor.csproj           # Generated C# editor project file
├── CoalMineVR.slnx                         # Visual Studio solution file
├── README.md                               # Initial project README documentation
├── scenario2.md                            # Complete technical reference for Scenario 2 (BlastingMode)
├── Updated_context.md                      # Complete technical context and architecture (This file)
│
├── Assets/                                 # Unity project assets and source code
│   ├── ARImages/                           # Reference targets for AR Image Tracking
│   │   ├── CoalMineVRAppIcon.jpg           # Official app branding icon
│   │   ├── DangerSignImage.png             # Target: Underground Danger Sign
│   │   ├── EscapeRouteImage.jpg            # Target: Emergency Escape Route signage
│   │   ├── GasDetectorImage.jpg            # Target: Multi-Gas Atmospheric Detector
│   │   ├── Helmetimage.jpg                 # Target: Miner Safety Helmet
│   │   ├── MaskImage.jpg                   # Target: Gas Mask / Self-Rescuer
│   │   ├── MineAnchorMarker.png            # Physical tracking target for AR-anchored VR walk
│   │   ├── RoofSignImage.jpg               # Target: Fragile / Loose Strata Warning sign
│   │   └── Testing.jpeg                    # Development test target
│   │
│   ├── Prefabs/                            # Reusable Unity prefabs
│   │   ├── Canvas.prefab                   # World-space UI billboard canvas template
│   │   └── Cube.prefab                     # Early AR plane placement test prefab
│   │
│   ├── Resources/                          # Runtime-loaded resource files
│   │   ├── PerformanceTestRunInfo.json     # Performance test metadata
│   │   └── PerformanceTestRunSettings.json # Performance test runner configuration
│   │
│   ├── Scenes/                             # Unity scenes listed in Build Profiles
│   │   ├── MainMenu.unity                  # Scene 0: Industrial Mine Dispatch Console
│   │   ├── ARMode.unity                    # Scene 1: AR Safety Gear & Signage Inspection
│   │   ├── VRMode.unity                    # Scene 2: Scenario 1 - Roof Fall & Toxic Gas Drill
│   │   └── BlastingMode.unity              # Scene 3: Scenario 2 - Controlled Blasting Drill
│   │
│   ├── Scripts/                            # C# source scripts (Core Game Logic)
│   │   ├── BackendSync.cs                  # Offline-first session saver & HTTP sync manager
│   │   ├── BlastingSimulationManager.cs    # Scenario 2 engine: Circuit, Sentries, Detonation, Misfire
│   │   ├── ImageTargetHandler.cs           # AR engine: Image tracking, 3D hologram, UI, quizzes
│   │   ├── MainMenuController.cs           # Main menu controller, procedural styling, mode dialogs
│   │   ├── MineSimulationManager.cs        # Scenario 1 engine: Procedural mine, cave-in, gas, debrief
│   │   ├── PlaceObjectOnPlane.cs           # Plane detection prototype (historical)
│   │   └── SmokeMazeController.cs          # Zero-visibility coal dust maze & escapeway chevrons
│   │
│   ├── Settings/                           # URP render pipeline assets & image tracking libraries
│   │   ├── MineAnchorMarkerLibrary.asset   # XR Reference Image Library for physical walking anchor
│   │   ├── Mobile_Renderer.asset           # URP renderer with AR Background Renderer Feature
│   │   └── UniversalRP-HighQuality.asset   # URP graphics configuration
│   │
│   ├── TextMesh Pro/                       # TextMesh Pro font assets, shaders, style sheets
│   ├── TutorialInfo/                       # Unity template tutorial scripts & assets
│   ├── XR/                                 # OpenXR & ARCore loaders and runtime settings
│   └── XRI/                                # XR Interaction Toolkit settings
│
├── Builds/                                 # Compiled installation packages
│   └── CoalMineVR-Test.apk                 # Compiled Android APK (47.8 MB, ARM64)
│
├── Packages/                               # Unity Package Manager manifest & lock
│   ├── manifest.json                       # Package dependencies (ARCore, OpenXR, URP, Input System)
│   └── packages-lock.json                  # Exact resolved package versions
│
├── ProjectSettings/                        # Unity project global configurations
│   ├── EditorBuildSettings.asset           # Scene build order index (0:MainMenu, 1:AR, 2:VR, 3:Blasting)
│   ├── GraphicsSettings.asset              # Always-included shaders (URP Lit, Unlit, Sprites)
│   ├── ProjectSettings.asset               # Application ID, orientation, bundle version
│   └── TagManager.asset                    # Physics layers and tags
│
└── TrainerDashboard/                       # Full-Stack Supervisor Telemetry Platform
    ├── .env                                # Backend environment configuration (git-ignored)
    ├── .env.example                        # Example environment template
    ├── .gitignore                          # Node & frontend build ignore rules
    ├── DEPLOYMENT.md                       # Atlas + Vercel deployment walkthrough
    ├── context.md                          # Self-contained TrainerDashboard technical context
    ├── package.json                        # Backend npm dependencies (Express, Mongoose, CORS)
    ├── package-lock.json                   # Backend lockfile
    ├── server.js                           # Express REST API server, session model & routes
    ├── lib/
    │   └── pdfReport.js                    # PDFKit session report builder
    │
    └── frontend/                           # React + Vite Single Page Application
        ├── .env.example                    # VITE_API_URL template for production builds
        ├── index.html                      # HTML entry point with industrial styling
        ├── package.json                    # Frontend dependencies (React 19, Tailwind, Recharts)
        ├── package-lock.json               # Frontend lockfile
        ├── vite.config.js                  # Vite configuration & proxy definitions
        ├── public/                         # Public assets & icons
        └── src/                            # React application source code
            ├── App.jsx                     # Core industrial monitoring dashboard UI
            ├── App.css                     # Component style overrides
            ├── index.css                   # Tailwind CSS imports & base styles
            ├── main.jsx                    # Application DOM mounting script
            └── assets/                     # Dashboard branding graphics
```

---

## 4. In-Depth Component Architecture

### 4.1. Main Menu: CoalMineVR Dispatch Console (`MainMenuController.cs`, v6)
- **Visual Design ("Obsidian Glass & Precision Telemetry")**: Replaced the earlier riveted brushed-metal and hazard-stripe look with an obsidian gradient backdrop (`#06090E` $\rightarrow$ `#0B111A`), drifting radar contour lines, two parallax floating dust-mote layers on a dedicated sub-canvas, and frosted-glass cards (`#0E1520` @ ~80%) with 1.5 px white rim, top-edge specular gradient, and procedural SDF drop-shadow backplates. Accent palette uses amber (`#F59E0B` $\rightarrow$ `#FBBF24`) for AR, cyan (`#0EA5E9` $\rightarrow$ `#38BDF8`) for VR, and emerald (`#10B981`) for live status.
- **Orientation & Layout**: Forced portrait mode adapted dynamically to `Screen.safeArea` to gracefully handle hardware notches, camera cutouts, and OS navigation gestures.
- **Telemetry Pill Bar & Configuration**:
  - **Editable Trainee ID Pill**: Reads/writes `PlayerPrefs "CMVR_TraineeId"` (default `EMP-1042`, sanitized to `A-Z 0-9 - _ .`, max 16 chars) and commits before any scene load.
  - **Live Status Pill**: Displays `<status> - ATLAS SYNC` with a pulsing emerald LED and live `HH:mm` clock.
  - **Server Config Modal (`SERVER`)**: Edits `PlayerPrefs "CMVR_BackendUrl"` (default `http://127.0.0.1:3000`), supports `SAVE / RESET DEFAULT / CLOSE`, and pushes updates to `BackendSync` via reflection.
- **Module Navigation & Dialogs**:
  - **AR Equipment Inspection**: Launches `ARMode` for PPE identification and safety quizzes.
  - **VR Disaster Drills Modal**: Per-dialog `ModalState` coroutines allow selecting between:
    - *Scenario 01: Roof Fall & Toxic Gas*: Prompts a deployment dialog allowing choice between **Standard Virtual Movement** (on-screen virtual joystick + drag/gyro look) or **AR Marker Tracking** (`MineAnchorMarker.png` anchored walk via `CMVR_UseMarker`).
    - *Scenario 02: Controlled Blasting*: Launches `BlastingMode` for pyrotechnic safety protocols.
- **System Hardening**: Double-tap Android back key prevention against accidental app termination; animated toast notifications; `0.96x` press spring on CTAs; automated `EventSystem` injection; runtime asset cleanup in `OnDestroy()`.

---

### 4.2. AR Mode: Equipment & Hazard Inspection (`ImageTargetHandler.cs`)
- **AR Tracking Pipeline**: Implements `ARTrackedImageManager` from AR Foundation 6. Tracks six distinct domain-specific targets:
  1. `Helmetimage.jpg` (**Safety Helmet**): Head protection against rockfall impacts.
  2. `MaskImage.jpg` (**Gas Mask / Self-Rescuer**): Respiratory seal and filter maintenance.
  3. `DangerSignImage.png` (**Danger Sign**): Hazard demarcation and supervisor escalation.
  4. `RoofSignImage.jpg` (**Roof Collapse Warning**): Strata instability recognition and retreat.
  5. `EscapeRouteImage.jpg` (**Emergency Escape Route**): Intake airway evacuation path memorization.
  6. `GasDetectorImage.jpg` (**Multi-Gas Atmospheric Detector**): Detection of $CH_4$, $CO$, and $O_2$.
- **Interactive 3D Hologram**: Scanning the gas detector spawns an interactive 3D model featuring an oscillating LCD readout for methane, carbon monoxide, and oxygen, accompanied by a blinking alert LED. Trainees tap the hologram to calibrate the device.
- **Augmented UI Reticle**: Four dynamic corner brackets and an animated vertical scan line replace static viewfinders.
- **Quiz Engine**:
  - Automatically activates after a short acquisition delay ($2.5\text{ s}$).
  - Presents DGMS-aligned safety questions with randomized answer positioning.
  - Generates procedural audio tones (lock-on chirp, selection tap, correct chime, error buzz) and device haptics.
- **Gear Checklist & Completion Modal**: A slide-out drawer tracks inspection status across all items (`Not Seen`, `Inspected`, `Passed`, `Failed`). Upon inspecting all equipment, a debrief summary calculates percentage score and rating, invoking `BackendSync.cs`.

---

### 4.3. VR Scenario 01: Roof Fall & Toxic Gas (`MineSimulationManager.cs` v6 & `SmokeMazeController.cs` v3)
- **Hyper-Real Procedural Cave Architecture (`CmvrCaveKit.Tunnel`, v6)**: Replaced box walls and floating rock lumps with continuous vertex-displaced cave shells featuring multi-octave 3D noise, coal-seam strata ledges, rubble-filled rib/floor corners, a wet drainage channel (`smoothness 0.78`), an arched fractured shale roof, and baked vertex ambient occlusion. Every rock, coal, timber, steel, gravel, ballast, duct, and pipe material uses procedural normal maps (`_BumpMap`) and metallic/smoothness maps (`_MetallicGlossMap`).
- **Detailed Mine Props & Atmosphere**: Chamfered steel I-beam arches with fish-plate splices and crown wedges, weld-mesh roof lagging, rock bolts, notched timber sets, swept rails on crushed-stone ballast, corrugated vent duct, flanged air/water mains with gauges/valves, sagging armoured cable on porcelain insulators, reflective `10 m / 20 m / 30 m / 40 m` distance boards, 2700 K tungsten bulkhead lamps with additive cones/halos, and a 5500 K helmet-mounted LED cap lamp that lags/sways (`Quaternion.Slerp`).
- **Multi-Method Movement Engine**:
  - Virtual floating joystick (left half of screen) for forward, backward, and strafe motion.
  - Drag-to-look (right half of screen) coupled with real-time phone gyroscope / IMU tracking.
  - Desktop developer controls: WASD/arrows movement, mouse look, and developer debug teleport GUI.
  - Physical room-scale walking via AR marker tracking (`PlayerPrefs: CMVR_UseMarker`, `MineAnchorMarker.png` / `MineAnchorMarkerLibrary.asset`).
- **5-Phase Emergency Evacuation Sequence**:
  1. **Phase 1: Shift Walk-In & Strata Sounding**:
     - Trainee walks down haulage drift to an inspection barrier.
     - **Check 1**: Use sounding rod on exposed roof strata. Trainee evaluates sound feedback (solid vs. drummy/loose) and chooses to advance or call for immediate roof support.
  2. **Phase 2: Strata Failure & Cave-In**:
     - Violent subterranean tremors shake the camera; particulate dust explodes from the ceiling.
     - Massive boulder collapse seals the haulage drift.
     - **Check 2**: Trainee has a critical $7\text{ s}$ window to retreat under timbered safety supports.
  3. **Phase 3: Toxic Gas Leak & Hypoxia Sprint**:
     - Ruptured strata releases lethal concentrations of methane ($CH_4$) and carbon monoxide ($CO$).
     - Main electrical circuit breaker trips, causing a lighting blackout; emergency klaxon sounds.
     - **Check 3**: Trainee must sprint to the refuge bay and don the self-contained self-rescuer (`WEAR MASK` with breathing critical-action pulse) before the $25\text{ s}$ hypoxia oxygen countdown elapses. Only after `WEAR MASK` is donned does the blackout smoke maze begin.
  4. **Phase 4: Cinematic Zero-Visibility Smoke Maze (`SmokeMazeController.cs`, v3)**:
     - **Volumetric Multi-Layer Coal Dust**: Four oversized procedural noise layers (far, domain-warped swirl, mid, near) with independent UV drift, rotation, and breathing, illuminated by a warm cap-lamp hotspot and soft amber/crimson emergency strobes.
     - **Heartbeat Vignette & Audio**: A lub-dub envelope scaling from $\sim 60\text{ bpm}$ (full air) to $\sim 140\text{ bpm}$ (empty) drives vignette squeeze, synthesized heart thumps, and the HUD `HR` readout.
     - **Retro-Reflective Escape Boards**: 3D bevelled escape boards with amber reflective frames, three green chevrons (rendered unlit with depth-test off so they pierce the dust), and world-space distance readouts (`3.5 m`) paired with a $45\text{ s}$ air reserve gauge and Obsidian-glass HUD.
     - **Check 4**: At the T-junction cross-cut, trainee must determine the correct airway (fresh intake airway leading to shaft vs. toxic return airway).
  5. **Phase 5: Shaft Evacuation & DGMS Debrief**:
     - Trainee reaches the hoisting cage landing, rings the emergency shaft bell, and ascends to surface.
     - Evaluates 4 competency points ($25\text{ pts}$ each $\rightarrow 100\text{ pts}$ total), renders a DGMS Competency Assessment Certificate (with `PASS/FAIL` stamp, `[PASS]/[FAIL]` badges, and sync status pill), and syncs results to the dashboard backend (`CMVR_TraineeId` tagged).

---

### 4.4. VR Scenario 02: Controlled Blasting (`BlastingSimulationManager.cs`, v2)
- **Procedural Blasting Face Environment**: Dynamically generates blast face, $3\times 3$ shot holes, firing cables, galvanometer test bench, 3 perimeter sentry posts, warning siren, firing shelter, and electronic exploder unit. (See [`scenario2.md`](file:///C:/Users/Bramha/CoalMineVR/scenario2.md) for the full technical reference.)
- **Structured 5-Stage Protocol**:
  1. **Circuit Continuity Test**: Trainee inspects the circuit resistance using an animated galvanometer needle that sweeps and jitters ($\pm 0.15\,\Omega$) before settling on $4.2\,\Omega$. Trainee must identify acceptable DGMS tolerance ($2\text{--}8\,\Omega$) and answer fault contingency questions.
  2. **Danger Sentry & Siren Clearance**: Trainee must clear 3 perimeter sentry posts stationed at roadway entries and sound the $300\text{ m}$ audible warning siren.
  3. **Pre-Firing Safety & Key Detonation**: Trainee inserts the exploder security key, confirms all pre-firing clearance checks, and turns the handle to initiate a `3-2-1` countdown and detonation.
  4. **Misfire Protocol Lockdown**:
     - Simulates an incomplete detonation (misfire on charge `#3`).
     - Trainee must immediately disconnect and short-circuit the lead-in wires.
     - Enforces an accelerated mandatory cooling waiting period ($20\text{ s}$).
     - Trainee approaches the face for inspection and answers DGMS misfire investigation protocols.
  5. **Competency Debriefing**: Calculates final score across an 8-item procedural ledger (`B1`–`B8`), issues `PASS/FAIL` status ($75\%$ threshold), plays Android `VibrationEffect` waveform haptics, writes `PlayerPrefs` (`CMVR_LastScenario = "S02_BLASTING"`), and syncs via reflection to `BackendSync`.

---

### 4.5. Telemetry & Data Layer (`BackendSync.cs`)
- **Offline-First Session Recorder**: Designed specifically for low-connectivity underground or industrial field environments.
- **Session Lifecycle**: `BeginSession()` in the main menu generates a unique `CMVR-<scenario>-<yyyyMMdd-HHmmss>-<4hex>` ID and queues `POST /api/sessions/start`; scenario managers call `EnsureActiveSession()` and `LogEvent()`; debriefs call `EndSession()` with competency rows, or `AbandonSession()` when the trainee exits early.
- **Local Persistence & Auto-Flush**:
  - Reads `CMVR_TraineeId` (fallback `"EMP-1042"`) and `CMVR_BackendUrl` (fallback `"http://localhost:3000/api/sessions"`) from `PlayerPrefs`.
  - Every request (start, event batch, complete, abandon) is written to a JSONL queue (`offline_queue.jsonl`) before transmission, so it replays in order once the backend is reachable.
  - Also appends human-readable audit trails to `session_audit.jsonl` and completed payloads to `offline_scores.json`.
  - Automatically flushes on `Awake()`, on a 25 s phone-home tick, after every session, and on demand via `TriggerManualSync()` from the Main Menu Server Config modal.
  - Legacy queue lines (bare score-only payloads) are migrated to `POST /api/sessions`.
- **Compatibility**: `SaveAndSyncScore(int,int[,string])` is preserved for older call sites; it now routes through the session lifecycle.
- **Session Start Model**:
  ```json
  {
    "sessionId": "CMVR-S01-20261211-143205-A7F3",
    "traineeId": "EMP-1042",
    "mode": "VR",
    "scenario": "S01_ROOF_GAS_SMOKE",
    "scenarioTitle": "Roof Fall, Toxic Gas & Smoke Maze",
    "deviceModel": "Samsung SM-S711B",
    "deviceOs": "Android 14",
    "appVersion": "1.0.0",
    "controlMode": "STANDARD",
    "startedAt": "2026-12-11T14:32:05Z"
  }
  ```

---

### 4.6. Backend Service (`TrainerDashboard/server.js`)
- **Architecture**: Node.js service running Express 5, Mongoose 9, and PDFKit for server-rendered reports.
- **Database Schema** (single `sessions` collection, unique `sessionId` index):
  - `sessionId` (String, required, unique): client-generated `CMVR-...` identifier.
  - `traineeId` (String, required, indexed)
  - `mode` (String, enum: `['AR', 'VR']`, required)
  - `scenario`, `scenarioTitle` (String)
  - `status` (String, enum: `['in_progress', 'completed', 'abandoned']`)
  - `score`, `totalAnswered`, `percentage`, `passMark` (0-1), `passed`, `errorCount`
  - `startedAt`, `completedAt`, `durationSeconds`, `timestamp` (indexed descending)
  - `deviceModel`, `deviceOs`, `appVersion`, `controlMode`
  - `competencies[]` (`code`, `title`, `correct`, `points`, `maxPoints`, `note`)
  - `events[]` (`eventId`, `at`, `elapsedSeconds`, `phase`, `type`, `severity`, `title`, `detail`, `points`)
  - `outcomeSummary`, `legacy`
- **API Endpoints**:
  - `GET /health`: Service health, uptime, and database connection state.
  - `POST /api/sessions/start`: Creates or reuses an `in_progress` session (idempotent by `sessionId`).
  - `POST /api/sessions/:sessionId/events`: Appends a deduplicated telemetry batch (event cap 1000).
  - `POST /api/sessions/:sessionId/complete`: Upserts the final result, competencies, and remaining events.
  - `POST /api/sessions/:sessionId/abandon`: Marks an early exit while preserving partial telemetry.
  - `GET /api/sessions`: Paginated/filterable list (`traineeId`, `mode`, `scenario`, `status`, `from`, `to`, `search`, `page`, `limit`).
  - `GET /api/sessions/:sessionId`: Full session detail (accepts session ID or Mongo `_id`).
  - `GET /api/sessions/:sessionId/report.pdf`: Server-rendered detailed PDF report (PDFKit).
  - `POST /api/sessions`: Legacy score-only ingestion retained for older APKs.
  - `GET /api/dashboard/results`: Legacy newest-first array retained for older dashboards.

---

### 4.7. Trainer Dashboard Frontend (`TrainerDashboard/frontend/`)
- **Architecture**: Single Page Application built with React 19, Vite, and Tailwind CSS.
- **Analytics Visualizations (Recharts)**:
  - *Composed Timeline Chart*: Score bars coloured by each session's recorded pass result, with the 75–80% scenario pass band marked.
  - *Mode Distribution Pie Chart*: Compares AR inspection sessions against VR emergency drills.
  - *Metric KPI Cards*: Total sessions, average score, pass rate (completed sessions only), and hardware breakdown.
- **Operational Features**:
  - Live auto-polling toggle and manual refresh.
  - Multi-criteria filtering: session ID / trainee / device / scenario search, Mode, Scenario, and Status (Passed / Failed / Live).
  - Session table columns: Session ID (+device), Trainee, Scenario, Mode, Score, Status (with per-session pass mark), Duration, Timestamp, and report actions.
  - Row click opens `SessionDetailModal.jsx`: full metadata, result summary, competency table, event timeline, and a one-click PDF report download.
  - Graceful fallback: If backend or database is unreachable, seamlessly switches to `DEMO_SESSIONS` telemetry with a persistent warning banner.

---

## 5. What Has Been Completed vs. What Is Remaining

### Completed Features & Milestone Achievements

| Subsystem | Completed Feature | Verification Status |
|---|---|---|
| **Main Menu** | Obsidian Glass & Precision Telemetry v6 UI, editable Trainee ID pill (`CMVR_TraineeId`), and Server Config modal (`CMVR_BackendUrl`) | Verified in Unity Editor & Android Build |
| **Main Menu** | Dynamic modal dialogs for VR scenario selection & AR marker walk option | Fully functional |
| **AR Mode** | 6 Image Target tracking (`Helmet`, `Mask`, `Danger`, `Roof`, `Escape`, `GasDetector`) | Verified on physical device (Galaxy S24 FE) |
| **AR Mode** | Animated 3D holographic Multi-Gas Detector with oscillating LCD & LED | Fully functional |
| **AR Mode** | Shuffled DGMS quiz engine, scoring logic, procedural audio feedback & haptics | Fully functional |
| **AR Mode** | Slide-out gear inspection checklist and final completion certificate modal | Fully functional |
| **VR Mode** | Hyper-real procedural cave architecture (`CmvrCaveKit.Tunnel` v6, normal/metallic maps, 5500 K swaying cap lamp) | Fully functional |
| **VR Mode** | Scenario 1: Roof sounding test, cave-in tremor, toxic gas blackout, self-rescuer sprint | Fully functional |
| **VR Mode** | Smoke Maze v3: 4-layer volumetric coal dust, heartbeat vignette/audio (60–140 bpm), 3D retro-reflective escape boards, Obsidian-glass HUD | Fully functional |
| **VR Mode** | Cap-lamp navigation, T-junction airway choice, shaft cage evacuation & DGMS debrief | Fully functional |
| **VR Mode** | Dual control mode: Virtual on-screen joystick/gyro look OR physical AR marker walk | Fully functional |
| **VR Mode** | Scenario 2 v2: Live-jitter galvanometer, sentry roadblocks, firing key, misfire cooldown, Android waveform haptics, `S02_BLASTING` sync | Fully functional |
| **Data Layer**| Offline-first request queue (`offline_queue.jsonl` + `session_audit.jsonl` + `offline_scores.json`) with startup/phone-home auto-flush, idempotent replay & manual retry | Fully functional |
| **Backend** | Express 5 + Mongoose REST API (`/health`, session lifecycle, filters, detail, PDF report, legacy endpoints) | Tested & operational |
| **Dashboard** | React 19 + Vite + Tailwind + Recharts supervisory telemetry portal with session detail modal and PDF download | Fully functional with live API & demo fallback |
| **Docs** | Added `TrainerDashboard/context.md` and `scenario2.md` technical documentation | Up to date |
| **Build** | Compiled Android APK (`Builds/CoalMineVR-Test.apk`, 47.8 MB) | Build generated successfully |

---

### Recent Changelog (Dec 2026)
- **2026-12-06 (`9b041f7c`)**: Verified end-to-end running, tuned AR marker speed, upgraded `BackendSync.cs` with `offline_queue.jsonl` auto-flush and `CMVR_TraineeId`/`CMVR_BackendUrl` support, updated `BlastingSimulationManager.cs` (v2), `MainMenuController.cs`, `MineSimulationManager.cs`, and `SmokeMazeController.cs`, and added `TrainerDashboard/context.md` and `scenario2.md`.
- **2026-12-09 (`8e6251a4`, `f6add9ce`)**: Upgraded UI/UX and theme across the app — `MainMenuController.cs` v6 ("Obsidian Glass & Precision Telemetry"), `MineSimulationManager.cs` v6 (hyper-real vertex-displaced cave architecture, normal/metallic maps, detailed props), `SmokeMazeController.cs` v3 (4-layer volumetric coal dust, heartbeat vignette/audio, 3D retro-reflective escape boards), and `BlastingSimulationManager.cs` / `VRMode.unity` / image library refinements.
- **2026-12-10 (Working Tree)**: Uncommitted updates to `Assets/ARImages/MineAnchorMarker.png` (and `.meta`) and `Assets/Settings/MineAnchorMarkerLibrary.asset`.

---

### Remaining Work & Future Roadmap

| Priority | Feature / Task | Current Status | Description & Recommended Next Steps |
|---|---|---|---|
| **Completed** | **Session Records, Detail & PDF Reports** | `sessionId`, `scenario`, `status`, competencies, events, server-side PDF, dashboard detail modal | Delivered across `BackendSync.cs`, `MainMenuController.cs`, all three scenario scripts, `server.js`, `lib/pdfReport.js`, and `SessionDetailModal.jsx`. |
| **Medium** | **Stereoscopic VR Mode (Google Cardboard / Mobile VR Headset)** | Monoscopic phone look | Add a dual-viewport split-screen stereoscopic camera option for phone-holder VR headsets. |
| **Medium** | **Additional Hazard Scenarios** | 2 Scenarios Completed | Implement Scenario 3: *Underground Inundation / Water Inrush* and Scenario 4: *Conveyor Belt Friction Fire*. |
| **Low** | **Production Deployment & Dockerization** | Local development | Add `Dockerfile` and `docker-compose.yml` to bundle MongoDB, Express API, and the React frontend for automated one-click cloud deployment. |

---

## 6. How to Run, Test, and Deploy

### 6.1. Running the Unity Project
1. Open **Unity Hub** $\rightarrow$ **Add project from disk** $\rightarrow$ select `c:\Users\Bramha\CoalMineVR`.
2. Ensure **Unity 6000.5.10f1** (or compatible Unity 6) is selected with **Android Build Support** (NDK & OpenJDK).
3. Open `Assets/Scenes/MainMenu.unity`.
4. In **Project Settings** $\rightarrow$ **Editor Build Settings**, ensure scenes are registered in order:
   - Index 0: `Assets/Scenes/MainMenu.unity`
   - Index 1: `Assets/Scenes/ARMode.unity`
   - Index 2: `Assets/Scenes/VRMode.unity`
   - Index 3: `Assets/Scenes/BlastingMode.unity`
5. Press **Play** in the Unity Editor to test using keyboard/mouse (WASD to walk, mouse to look, F or Click to interact).

### 6.2. Building & Deploying to Android Phone
1. Connect an ARCore-supported Android device with **USB Debugging** enabled.
2. In Unity, go to **File $\rightarrow$ Build Profiles**.
3. Select **Android** platform $\rightarrow$ select target device under **Run Device**.
4. Click **Build And Run** (output APK will be stored in `Builds/`).

### 6.3. Running the Backend Service
```bash
cd TrainerDashboard
# Optional: copy the env template and paste an Atlas URI
cp .env.example .env

# Install dependencies (first time only)
npm install

# Start in development mode (auto-reload)
npm run dev

# Or start in production mode
npm start
```
*Health Check*: Open `http://localhost:3000/health` in your browser.

### 6.4. Running the Trainer Dashboard Frontend
```bash
cd TrainerDashboard/frontend
# Install dependencies (first time only)
npm install

# Start Vite development server
npm run dev
```
*Dashboard URL*: Open `http://localhost:5173` in your browser.

### 6.5. Deploying to Free Cloud Services (Vercel + MongoDB Atlas)
1. **MongoDB Atlas:** create a free **M0** cluster, add a dedicated read/write user, allow `0.0.0.0/0` (Vercel egress IPs are dynamic), and copy the `mongodb+srv://...` URI. Append `?retryWrites=true&w=majority&maxPoolSize=5`.
2. **Backend on Vercel:** import the repo, set **Root Directory** to `TrainerDashboard`, keep the auto-detected framework preset, and add the `MONGODB_URI` environment variable. Vercel auto-detects the Express app exported by `server.js`, and cached connections in `server.js` make repeated serverless invocations reuse one MongoDB pool.
3. **Dashboard on Vercel:** create a second project from the same repo with **Root Directory** `TrainerDashboard/frontend`, framework **Vite**, build `npm run build`, output `dist`, and `VITE_API_URL=https://<backend>.vercel.app`.
4. **Unity:** open **SERVER CONFIG** in the app and enter the backend URL (stored as `CMVR_BackendUrl`), or change `defaultBackendUrl` in `MainMenuController.cs` before building.

A **Render** free web service is a drop-in alternative for the backend (`npm install` / `npm start`, root `TrainerDashboard`) if serverless cold starts are undesirable. Full instructions and troubleshooting live in [`TrainerDashboard/DEPLOYMENT.md`](TrainerDashboard/DEPLOYMENT.md).

---

## 7. Compliance & Regulatory References
- **SIH 2022 Problem Statement NC737**: Augmented and Virtual Reality Based Safety Training in Underground Coal Mines (Coal India Limited).
- **DGMS (Directorate General of Mines Safety) Circulars & Coal Mines Regulations (CMR 2017)**:
  - *CMR 123 & 124*: Precautions against noxious and inflammable gases ($CH_4$, $CO$).
  - *CMR 104*: Support of workings and systematic strata testing.
  - *CMR 160--175*: Handling of explosives, danger zones, sentry clearance, and misfire safety waiting periods.

