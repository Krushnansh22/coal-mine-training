# CoalMineVR — Technical Context & Architecture

This document is the single technical reference for CoalMineVR, a mobile AR/VR coal-mine safety
training and assessment platform that pairs a Unity 6 Android app (one AR inspection module and two
procedural VR drills) with an offline-first telemetry pipeline, an Express 5/MongoDB backend, and a
React trainer dashboard with server-rendered PDF reports. It is written for a new developer,
reviewer, or maintainer who needs to understand not only what the project does but exactly how each
part is implemented: the Unity scenes and C# managers, the procedural generation helpers, the
session and telemetry protocol, the backend model and routes, the dashboard data flow, and the
build and deployment path. Read sections 1–4 for orientation, sections 5–8 for the Unity client,
sections 9–12 for the data pipeline and server, and sections 13–18 for configuration, running,
building, deployment, security, and testing. Every number, field name, route, file name, and
default quoted here comes from the repository source; if this document and the code ever disagree,
the code is authoritative.

For a task-oriented overview, start with the root [`README.md`](README.md). For the two drills in
isolation, see [`docs/scenario1.md`](docs/scenario1.md)
[`docs/scenario2.md`](docs/scenario2.md). For the trainer console, see
[`TrainerDashboard/README.md`](TrainerDashboard/README.md) and
[`TrainerDashboard/frontend/README.md`](TrainerDashboard/frontend/README.md).

---

## Contents

1. [Project overview](#1-project-overview)
2. [System architecture](#2-system-architecture)
3. [Technology stack](#3-technology-stack)
4. [Repository map and build configuration](#4-repository-map-and-build-configuration)
5. [Unity runtime architecture](#5-unity-runtime-architecture)
6. [AR inspection mode](#6-ar-inspection-mode)
7. [Scenario 01 — roof fall, toxic gas, and smoke maze](#7-scenario-01--roof-fall-toxic-gas-and-smoke-maze)
8. [Scenario 02 — controlled blasting and misfire](#8-scenario-02--controlled-blasting-and-misfire)
9. [Telemetry and offline data layer](#9-telemetry-and-offline-data-layer)
10. [Backend service](#10-backend-service)
11. [Data model and API contract](#11-data-model-and-api-contract)
12. [Trainer dashboard frontend](#12-trainer-dashboard-frontend)
13. [Configuration reference](#13-configuration-reference)
14. [Running locally](#14-running-locally)
15. [Building the Android app](#15-building-the-android-app)
16. [Deployment](#16-deployment)
17. [Security, operations, and limitations](#17-security-operations-and-limitations)
18. [Testing and verification](#18-testing-and-verification)
19. [Compliance and references](#19-compliance-and-references)
20. [Roadmap](#20-roadmap)
21. [Glossary](#21-glossary)

---

## 1. Project overview

Underground coal mining exposes workers to roof falls, strata collapse, toxic and explosive gases
(methane `CH4`, carbon monoxide `CO`), coal-dust explosions, and misfired blasts. Physical mock
drills are expensive, dangerous, and impossible to run at full life-or-death pressure.

CoalMineVR is a mobile XR training and assessment ecosystem built to close that gap. It combines:

1. **An AR inspection mode** — recognises real printed images of PPE and hazard signage, overlays
   information and 3D holograms, and quizzes the trainee.
2. **Two procedural VR drills** — a roof-fall/gas/smoke evacuation and a controlled-blasting
   misfire protocol.
3. **A recorded-session pipeline** — every drill has a unique session ID, an event timeline,
   competency scores, timing, device metadata, and an outcome.
4. **A trainer dashboard** — a React analytics console backed by Express and MongoDB, with
   filters, charts, a session detail modal, and server-rendered PDF reports.

The Unity client is designed for offline use underground: every HTTP request is written to a local
JSONL queue before transmission and replayed when a backend connection is available. The backend is
a stateless Express app that can run locally, on Render, or as a Vercel serverless function; MongoDB
is the only persistent store.

### Design goals

- **Mobile-first** — one Android application, portrait-friendly UI, touch and gyroscope input.
- **Zero-asset simulations** — geometry, materials, textures, audio, and UI are generated in C#
  at runtime, keeping the build small and the scenes portable.
- **Offline-first telemetry** — no training result is lost when the network is unavailable.
- **Assessment, not just gameplay** — every interaction maps to a competency and a defensible
  pass/fail outcome.
- **Trainer visibility** — supervisors can inspect a full session timeline and download a report.
- **Single source of truth** — the backend stores the authoritative session record; the client
  keeps only local backups and a replay queue.

### Scope and non-goals

The project is a training aid. It does not replace statutory mine-rescue training, site-specific
risk assessments, supervised operations, or real gas-monitoring equipment. It is not a
multiplayer system, does not perform live device telemetry streaming, and does not implement user
accounts or role-based access control.

---

## 2. System architecture

### 2.1 Component diagram

```text
┌──────────────────────────────────────────────────────────────┐
│ Android application (Unity 6)                                │
│                                                              │
│  MainMenuController                                          │
│    • trainee ID, backend URL                                 │
│    • starts a session, shows the session-ID splash           │
│                                                              │
│  ImageTargetHandler          MineSimulationManager           │
│    • AR PPE inspection         • Scenario 01                 │
│                                                              │
│  BlastingSimulationManager  SmokeMazeController              │
│    • Scenario 02               • zero-visibility maze        │
│                                                              │
│  BackendSync                                                 │
│    • session lifecycle, event batches, offline JSONL queue   │
└───────────────────────────┬──────────────────────────────────┘
                            │ HTTPS / JSON (UnityWebRequest)
                            ▼
┌──────────────────────────────────────────────────────────────┐
│ Express 5 API (TrainerDashboard/server.js)                   │
│  /health                                                     │
│  /api/sessions/start                                         │
│  /api/sessions/:id/events                                    │
│  /api/sessions/:id/complete                                  │
│  /api/sessions/:id/abandon                                   │
│  /api/sessions                                               │
│  /api/sessions/:id                                           │
│  /api/sessions/:id/report.pdf                                │
│  legacy: POST /api/sessions, GET /api/dashboard/results      │
└───────────────────────────┬──────────────────────────────────┘
                            │ Mongoose 9
                            ▼
┌──────────────────────────────────────────────────────────────┐
│ MongoDB — sessions collection                                │
│  unique sessionId, telemetry, competencies, events, outcome  │
└───────────────────────────┬──────────────────────────────────┘
                            │ REST
                            ▼
┌──────────────────────────────────────────────────────────────┐
│ React 19 + Vite dashboard                                    │
│  KPI cards, charts, filters, session table                   │
│  SessionDetailModal, PDF download                            │
└──────────────────────────────────────────────────────────────┘
```

### 2.2 End-to-end request flow

1. The trainee enters an ID on the main menu. It is sanitised and stored in
   `PlayerPrefs["CMVR_TraineeId"]`.
2. The trainee starts a module. `MainMenuController` calls
   `BackendSync.BeginSession(scenario, mode, title, controlMode, forceNew: true)`, which generates
   the session ID and enqueues `POST /api/sessions/start`.
3. The next scene loads asynchronously while a 3.5-second session card shows the ID.
4. During the drill, the scenario manager calls `BackendSync.LogEvent(...)` for phase changes,
   decisions, violations, and quiz answers. Events are buffered and flushed in batches.
5. On completion the scenario manager calls `BackendSync.EndSession(...)` with the score,
   competencies, duration, pass mark, outcome, and error count. Early exits call
   `AbandonSession(...)`.
6. `BackendSync` appends every request to `offline_queue.jsonl` and immediately tries to POST it.
   Successful requests are removed; network failures stop the flush and leave the queue for later;
   4xx responses are dropped because replaying them cannot succeed.
7. The Express API validates and normalises the payload, upserts the MongoDB document, and returns
   JSON. `sessionId` is unique, so retries are idempotent.
8. The React dashboard calls `GET /api/sessions?limit=250`, derives KPIs and charts, and opens
   `GET /api/sessions/:id` for the detail modal. The PDF button opens
   `GET /api/sessions/:id/report.pdf`.

### 2.3 Runtime trust boundaries

| Boundary | What crosses it | Protection |
| :--- | :--- | :--- |
| Unity → API | Session ID, trainee ID, scores, events, device metadata | HTTPS in production; no credentials |
| Browser → API | Read-only queries and PDF downloads | CORS enabled; no auth |
| API → MongoDB | Mongoose queries and writes | `MONGODB_URI` stays server-side |
| Browser build → API | `VITE_API_URL` baked into the bundle | Public by design |
| Device storage | Offline queue, audit log, local backups | App-private `persistentDataPath` |

There is no authentication or authorisation layer. Section 17 explains the operational
implications.

### 2.4 Deployment topologies

| Topology | API URL | Dashboard URL | Notes |
| :--- | :--- | :--- | :--- |
| Local development | `http://localhost:3000` | `http://localhost:5173` | Vite proxies `/api` and `/health` |
| Two Vercel projects | `https://api.vercel.app` | `https://dashboard.vercel.app` | `VITE_API_URL` points at the API |
| Single Vercel project | `https://app.vercel.app` | `https://app.vercel.app` | Build copies the SPA into `public/`; `VITE_API_URL=/` |
| Render | `https://service.onrender.com` | separate static host | `server.js` listens normally |

---

## 3. Technology stack

### 3.1 Unity client

| Area | Version / package | Purpose |
| :--- | :--- | :--- |
| Editor | Unity `6000.5.10f1` | Project and builds |
| Render pipeline | URP `17.5.0` | Lit/Unlit materials, mobile renderer |
| AR | AR Foundation `6.5.0`, ARCore XR Plugin `6.5.0` | Image tracking and camera pass-through |
| XR interaction | XR Interaction Toolkit `3.5.1`, OpenXR `1.17.1` | XR rigs, marker anchoring |
| Input | Input System `1.20.0` | Touch, pointer, keyboard, gyroscope |
| UI | uGUI `2.5.0`, TextMesh Pro | Runtime HUD and menus |
| Other | Timeline `1.8.13`, AI Navigation `2.0.14`, Visual Scripting `1.9.12` | Project template packages |
| Target | Android 10+ (`minSdk 29`), IL2CPP, ARM64 | Mobile deployment |
| Renderer | Universal Render Pipeline | Procedural materials and lighting |

The package list is declared in `Packages/manifest.json`. The editor version is in
`ProjectSettings/ProjectVersion.txt`.

### 3.2 Backend

| Package | Version | Purpose |
| :--- | :--- | :--- |
| Node.js | `22.x` (declared in `engines`) | Runtime |
| Express | `^5.3.0` | HTTP API |
| Mongoose | `^9.11.4` | MongoDB modelling |
| `cors` | `^2.8.6` | Cross-origin access for the dashboard |
| `dotenv` | `^18.0.9` | `.env` loading |
| `pdfkit` | `0.17.2` | Server-rendered PDF reports |

The backend is CommonJS (`"type": "commonjs"`), starts with `node server.js`, and exports the
Express app for serverless hosts.

### 3.3 Dashboard

| Package | Version | Purpose |
| :--- | :--- | :--- |
| React / React DOM | `^19.3.1` | UI |
| Vite | `^8.3.4` | Build tool and dev server |
| `@vitejs/plugin-react` | `^6.1.2` | React plugin |
| Tailwind CSS / `@tailwindcss/vite` | `^4.3.3` | Styling |
| Recharts | `^3.10.1` | Timeline and donut charts |
| Axios | `^1.20.0` | HTTP client |
| Lucide React | `^1.61.0` | Icons |
| Oxlint | `^1.88.0` | Linting |

---

## 4. Repository map and build configuration

### 4.1 Directory tree

```text
Coal_Mine_ARVR/
├── README.md                     # Central project guide (start here)
├── context.md                    # This file — full technical reference
├── docs/
│   ├── README.md                 # Documentation index
│   ├── scenario1/README.md       # Scenario 01 deep dive
│   └── scenario2/README.md       # Scenario 02 deep dive
│
├── Assets/                       # Unity project assets and source
│   ├── ARImages/                 # AR reference targets and app icon
│   ├── Prefabs/                  # Reusable UI/placement prefabs
│   ├── Scenes/                   # MainMenu, ARMode, VRMode, BlastingMode
│   ├── Scripts/                  # C# runtime logic
│   │   ├── BackendSync.cs        # Session lifecycle and offline queue
│   │   ├── BlastingSimulationManager.cs  # Scenario 02 engine
│   │   ├── ImageTargetHandler.cs # AR inspection engine
│   │   ├── MainMenuController.cs # Dispatch console and session start
│   │   ├── MineSimulationManager.cs      # Scenario 01 engine
│   │   ├── PlaceObjectOnPlane.cs # AR plane placement helper
│   │   └── SmokeMazeController.cs        # Zero-visibility smoke maze
│   ├── Settings/                 # URP assets and image-target libraries
│   ├── TextMesh Pro/             # TMP fonts, shaders, style sheets
│   ├── TutorialInfo/             # Unity template readme assets
│   ├── XR/                       # ARCore/OpenXR/Simulation loaders
│   └── XRI/                      # XR Interaction Toolkit settings
│
├── Packages/                     # Unity package manifest and lock
├── ProjectSettings/              # Unity project configuration and build order
│
├── TrainerDashboard/             # Telemetry backend + trainer dashboard
│   ├── README.md                 # Backend and dashboard guide
│   ├── DEPLOYMENT.md             # Atlas + Vercel + Render walkthrough
│   ├── .env.example              # Backend environment template
│   ├── server.js                 # Express API and Mongoose model
│   ├── lib/pdfReport.js          # PDFKit report builder
│   ├── scripts/build-frontend.js # Bundles the SPA into public/
│   ├── package.json
│   └── frontend/                 # React + Vite single-page app
│       ├── README.md
│       ├── .env.example
│       ├── index.html
│       ├── vite.config.js
│       ├── package.json
│       └── src/
│           ├── main.jsx
│           ├── App.jsx
│           ├── index.css
│           └── components/SessionDetailModal.jsx
│
├── .gitignore
├── .gitattributes                # Git LFS rules for binary assets
├── .vercelignore
└── .vscode/                      # Editor settings
```

### 4.2 Scenes and build order

The build order is stored in `ProjectSettings/EditorBuildSettings.asset`:

| Index | Scene | Purpose |
| :--- | :--- | :--- |
| 0 | `Assets/Scenes/MainMenu.unity` | Dispatch console; trainee ID, backend config, scenario selection |
| 1 | `Assets/Scenes/ARMode.unity` | AR PPE/hazard inspection and quiz |
| 2 | `Assets/Scenes/VRMode.unity` | Scenario 01 — roof fall, gas, smoke-maze evacuation |
| 3 | `Assets/Scenes/BlastingMode.unity` | Scenario 02 — controlled blasting and misfire |

Do not reorder these scenes: `MainMenuController` resolves scene names directly, and
`BackendSync.DetectCurrentScenario()` infers the scenario from the scene name (`AR`, `VR`,
`Blast`).

### 4.3 Android project settings

| Setting | Value |
| :--- | :--- |
| Product name | `CoalMineVR` |
| Bundle version | `1.0.0` |
| Minimum SDK | `29` (Android 10) |
| Target SDK | Android default for the installed SDK |
| Scripting backend | IL2CPP |
| Target architecture | ARM64 |
| Active input handling | Input System package |

### 4.4 Generated and ignored content

The repository intentionally excludes Unity caches and build output. `.gitignore` ignores
`Library/`, `Temp/`, `Obj/`, `Build/`, `Logs/`, `UserSettings/`, `MemoryCaptures/`, `Recordings/`,
`.utmp/`, `*.csproj`, `*.sln`, `*.slnx`, `.vs/`, IDE files, signing material, and the backend
`.env`. `TrainerDashboard/.gitignore` ignores `node_modules/`, `public/`, and `.env*`;
`TrainerDashboard/frontend/public/` is generated by the single-project build.

Large binary assets are tracked with Git LFS. `.gitattributes` routes `*.psd`, `*.png`, `*.jpg`,
`*.fbx`, `*.mp4`, `*.wav`, `*.mp3`, `*.exr`, and `*.tga` through LFS. Run `git lfs install` once
per machine before cloning.

`.vercelignore` limits an upload to `TrainerDashboard/` and excludes `node_modules`,
`frontend/dist`, `public`, and real env files.

---

## 5. Unity runtime architecture

### 5.1 Application boot and scene lifecycle

The application starts in `MainMenu`. `MainMenuController` builds the dispatch UI at runtime and
creates or attaches `BackendSync` through `BackendSync.EnsureInstance()` before any scene load.
`BackendSync` is a persistent singleton (`DontDestroyOnLoad`) that survives scene changes.

Scene transitions are asynchronous:

1. The menu resolves the target scene and scenario.
2. `BackendSync.BeginSession(...)` generates the ID and queues the start request.
3. The menu shows the session card for `3.5` seconds while `SceneManager.LoadSceneAsync` runs.
4. The drill scene calls `EnsureActiveSession(...)`. Because the menu already started the session,
   this returns the same ID unless the session is older than six hours or belongs to another
   scenario.
5. On completion or early exit, the drill ends the session and returns to `MainMenu`.

If a drill scene is launched directly in the Editor, `EnsureActiveSession` creates a fresh session
so testing still produces valid telemetry.

### 5.2 Main menu (`MainMenuController.cs`)

The main menu is the "CoalMineVR Dispatch Console". It is the entry point for every module and the
owner of shared profile settings.

**Layout and visual system**

- Reference canvas is portrait `1080 × 1920`; the layout calls `Screen.safeArea` and insets the
  header, content, and dock around notches and gesture bars.
- Background: obsidian gradient, drifting radar contours, parallax dust motes, frosted-glass cards,
  specular rims, and procedural shadows.
- Accent colours distinguish AR (amber), VR (cyan), and live status (emerald).
- Layout constants include `TouchMin = 110` (48 dp touch target), `CtaHeight = 116`,
  `Margin = 36`, `ContentTop = 336`, `DockHeight = 100`, and font sizes from `15` to `66`.
- The footer dock summarises `6 AR MODULES | 2 VR SCENARIOS` and the current build label
  `v1.0.0`.

**Trainee ID**

- Editable pill backed by `PlayerPrefs["CMVR_TraineeId"]`, default `EMP-1042`.
- `SanitizeId` accepts `A–Z`, `0–9`, `-`, `_`, `.`, uppercases letters, and caps the length at
  16 characters.
- The value is committed before any scene load and read again by every drill.

**Server configuration**

- The `SERVER` modal edits `PlayerPrefs["CMVR_BackendUrl"]`.
- It supports save, reset to the production default, and close.
- On save it pushes the value into `BackendSync` by reflection and calls
  `TriggerManualSync()`, so queued uploads retry immediately.
- `BackendSync.GetConfiguredBackendUrl` treats an empty value or a loopback URL on port 3000 as
  the production default (`https://coal-mine-training.vercel.app`) and migrates older saved
  development URLs.

**Scenario selection**

| Action | Destination | Session metadata |
| :--- | :--- | :--- |
| AR Equipment Inspection | `ARMode` | `AR_PPE_INSPECTION`, mode `AR` |
| Scenario 01 | deployment dialog → `VRMode` | `S01_ROOF_GAS_SMOKE`, mode `VR` |
| Scenario 02 | `BlastingMode` | `S02_BLASTING`, mode `VR` |

The Scenario 01 deployment dialog offers:

- **Standard** — joystick/gyro movement (`CMVR_UseMarker = 0`).
- **AR floor marker** — room-scale walking anchored to `MineAnchorMarker.png`
  (`CMVR_UseMarker = 1`).

`LoadScene` maps the target scene to a scenario code, asks `BackendSync.DefaultScenarioTitle`, and
derives the control mode (`AR_MARKER` or `STANDARD`). It calls `BeginSession(..., forceNew: true)`
so each button press creates a fresh session.

**Session splash**

The splash card shows the scenario title, trainee ID, a `LIVE` status, the generated
`CMVR-...` session ID, and a countdown. It is visible for `3.5` seconds while the next scene loads.

**Hardening**

- Double-tap Android back key exits; a single press shows a toast.
- Queued toasts do not overwrite each other.
- Buttons use a `0.96×` press spring.
- An `EventSystem` is created automatically if the scene lacks one.
- Runtime-generated textures, sprites, materials, and audio are destroyed on teardown.

### 5.3 Shared input model

| Platform | Move | Look | Interact | Exit |
| :--- | :--- | :--- | :--- | :--- |
| Phone | Floating joystick on the left half | Drag on the right half; gyroscope adds look | Tap the object or the context action button | Android back twice |
| Editor | `WASD` / arrows | `Q` / `E` or mouse drag | Click or `F` | `ESC` twice |

Scenario 02 uses a portrait lock and drag-to-look/tap-to-interact. Scenario 01 supports standard
movement or AR-marker walking. AR mode uses the device camera and tracked images.

### 5.4 Procedural content engine

All three simulation scenes generate their world at runtime. The shared helpers live inside
`MineSimulationManager.cs` (the `CmvrCaveKit` types) and are reused conceptually by the other
managers.

| Type | Responsibility |
| :--- | :--- |
| `Surface` | Holds albedo, normal, and mask textures plus a material name |
| `Library` | Material and texture catalogue for shell, coal, rock, timber, steel, rails, duct, pipes, cable, lamps, and signage |
| `MeshBuilder` | Accumulates vertices, UVs, colours, triangles, and tangents; supports facing checks and quads |
| `Tunnel` | Builds a vertex-displaced tunnel shell along an axis with ribs, roof, floor, drainage, ballast, caps, and openings |
| `Dresser` | Places props: boxes, rods, rock bolts, railway, pipes, valves, ducts, cables, timber sets, signs |
| `Glow` / `GlowSet` | Additive halo and cone meshes for lamps, with optional strobe |
| `Tex` | Generates `Texture2D` maps from procedural pixel functions |
| `Hash`, `Smooth`, `Wrap` | Deterministic noise and interpolation helpers |
| `RoundRectSdf` | Signed-distance rounded-rectangle sprite generation for UI |

**Tunnel geometry**

`Tunnel` defaults: `length = 10`, `halfWidth = 2.38`, `shoulderY = 2.6`, `crownY = 3.52`,
`wallRelief = 0.42`, `roofRelief = 0.2`, `strataBand = 0.42`, `step = 0.25`, `ballastHalfWidth =
0.95`, `puddles = 0.35`. Rib and roof relief is displaced outward only, so the walkable volume is
never intruded. Normals and tangents are recalculated, and ambient occlusion is baked into vertex
colours. A `MeshBuilder` produces one continuous shell instead of box walls.

**Materials and textures**

Every rock, coal, timber, steel, gravel, ballast, duct, and pipe material uses procedurally
generated normal maps (`_BumpMap`, `_NORMALMAP`) and metallic/smoothness maps
(`_MetallicGlossMap`). Textures are built at runtime from noise, banding, and grime functions; no
image textures are shipped for the mine environment.

**Lighting and atmosphere**

- 2700 K tungsten bulkhead lamps with additive light cones and halos.
- A 5500 K helmet-mounted LED cap lamp that lags and sways with `Quaternion.Slerp`.
- Exponential-squared fog, tri-light ambient, floating coal-dust motes, and reflective distance
  boards at 10/20/30/40 m.

### 5.5 Runtime UI and memory

- HUDs are built as screen-space canvases at runtime with a `1080 × 1920` reference resolution and
  safe-area insets.
- Text uses TextMesh Pro and plain ASCII strings so the default font renders consistently.
- Buttons use oversized invisible tap pads where the visible mesh is small.
- Every runtime `Texture2D`, `Sprite`, `Material`, and `AudioClip` is tracked in a list and
  destroyed in `OnDestroy()`. The manager itself is destroyed when the scene unloads, preventing
  leaks between drills.

### 5.6 Audio and haptics

- Scenario 01 and AR synthesise clips at `44.1 kHz`; Scenario 02 uses `22.05 kHz`. Clips are
  generated from mathematical waveforms and filtered noise: ambience, alarms, heartbeats,
  respirator breathing, roof failure, clicks, sirens, and explosions.
- Android haptics use `android.os.VibrationEffect.createWaveform` on API 26+ and a
  `Handheld.Vibrate()` fallback. Patterns include tick, confirm, success, warning, failure,
  probe, key turn, detonation, clamp, and alarm.

---

## 6. AR inspection mode

`ImageTargetHandler.cs` implements the AR PPE and hazard-sign inspection drill in `ARMode`
(build index 1).

### 6.1 Tracked images and questions

The runtime image library is assigned in the scene (for development, `Assets/MyImageLibrary.asset`
also contains a `Testing` target). Keys must match the reference-image names exactly.

| Key | Subject | Question | Correct answer |
| :--- | :--- | :--- | :--- |
| `HelmetImage` | Safety helmet | When must you wear this underground? | At all times |
| `MaskImage` | Gas mask / respirator | What must you inspect before shift entry? | Airtight seal and filter |
| `DangerSignImage` | Danger sign | A red DANGER sign blocks a split. Action? | Stop and notify supervisor |
| `RoofSignImage` | Roof-collapse warning | You observe loose roof strata. Action? | Report immediately & retreat |
| `EscapeRouteImage` | Emergency escape route | When should the escape path be memorized? | Before every shift |
| `GasDetectorImage` | Multi-gas detector | Methane alarm exceeds 1.25%. What is mandatory? | Evacuate and cut power |

Each item also carries an information string, two options, a correct-option flag, and an
explanation. Answers are shuffled per item unless configured otherwise.

### 6.2 Tracking and presentation flow

1. The camera pass-through is drawn by the URP AR Background Renderer Feature.
2. `ARTrackedImageManager` raises added/updated/removed events. Removed targets are resolved
   through their `TrackableId`.
3. On acquisition, the handler spawns the item panel and a 3D hologram at the image pose.
4. A reticle locks on after a short acquisition delay and turns green while a target is tracked.
5. The gas detector has an oscillating LCD readout for `CH4`, `CO`, and `O2` plus a blinking alert
   LED; tapping it calibrates the device.
6. The question appears either immediately or after a short delay. Answering triggers
   correct/incorrect feedback, procedural audio, and haptics. Each item scores once.
7. A slide-out checklist tracks `Not Seen`, `Inspected`, `Passed`, or `Failed`.
8. A progress bar and score chip update continuously (`SCORE n/6`).

### 6.3 Completion and backend path

- When the trainee taps the completion action, the panel computes `score / itemDatabase.Count`
  and shows a percentage and rating. `80%+` is labelled "Excellent".
- Completion calls `BackendSync.Instance.SaveAndSyncScore(score, itemDatabase.Count)`.
- This is the legacy score-only path: `BackendSync` ensures an active session, then ends it with
  the score, total, elapsed duration, a `0.7` pass mark, `passed = percentage >= 0.7`, and an empty
  competency list.
- The server stores the result as a normal session with `mode = AR` and
  `scenario = AR_PPE_INSPECTION`; the dashboard can display it and generate a PDF.

### 6.4 AR prerequisites

- ARCore-supported Android device with camera permission.
- The URP mobile renderer must include the **AR Background Renderer Feature**; without it the
  camera feed is a solid colour.
- The scene must have an `ARTrackedImageManager`, an `ARSession`, and the correct reference-image
  library.

---

## 7. Scenario 01 — roof fall, toxic gas, and smoke maze

Full reference: [`docs/scenario1.md`](docs/scenario1.md).

### 7.1 Identity and pass rule

| Item | Value |
| :--- | :--- |
| Scene | `VRMode` (build index 2) |
| Scenario code | `S01_ROOF_GAS_SMOKE` |
| Scripts | `MineSimulationManager.cs`, `SmokeMazeController.cs` |
| Competencies | `C1`–`C4`, 25 points each, 100 total |
| Pass | Survived **and** safety score ≥ `passPercent` (default `0.75`) |
| Report | `GET /api/sessions/{sessionId}/report.pdf` |

### 7.2 State machine and world coordinates

`Phase { ShiftWalkIn, StrataFailure, ToxicGas, Wayfinding, Evacuation, Debrief }`. Key constants:

| Constant | Value | Meaning |
| :--- | :--- | :--- |
| `DriftStartZ` | `-10` | Start of the intake drift |
| `DriftEndZ` | `34.5` | Drift meets the cross-cut |
| `DriftHalfWidth` | `2.5` | Drift half-width |
| `RoofHeight` | `3.4` | Roof height |
| `SoundingGateZ` | `4.3` | Inspection barrier |
| `SlabZ` | `6.4` | Fractured roof slab |
| `CaveTriggerZ` | `15.5` | Cave-in trigger |
| `CollapseZ` | `12.2` | Collapse zone |
| `XcutZ` | `37` | Cross-cut centre line |
| `XcutMinX` / `XcutMaxX` | `-18` / `17.5` | Cross-cut extent |
| `StationZ` | `27` | Refuge station |
| `ShaftX` | `15.2` | Shaft landing |
| `EyeHeight` | `1.68` | Camera eye height |
| `TotalDecisions` | `4` | Competency count |
| `PointsPerCheck` | `25` | Points per competency |

The tunnel is a continuous vertex-displaced cave shell with a T-junction cross-cut, coal-seam
ledges, rubble, drainage, rails, vent duct, pipes, cable, timber sets, and a shaft landing.

### 7.3 Phase detail

**Phase 1 — shift walk-in and strata sounding (`C1`)**

- The trainee walks to a taped inspection barrier under a fractured roof slab.
- Sounding the roof reveals a drummy (loose) roof.
- Choosing **set temporary support and report** awards 25 points. Advancing under the drummy roof
  scores 0 and is a near-miss.

**Phase 2 — strata failure and cave-in (`C2`)**

- Tremors shake the camera, dust falls, and a slab collapses.
- The trainee has `caveInDecisionSeconds` (default `15`) seconds to retreat under standing arch
  support.
- Retreating under support awards 25 points. Moving into the fall zone fails the check and can end
  the drill.

**Phase 3 — toxic gas, blackout, and hypoxia (`C3`)**

- A ruptured strata releases `CH4` and `CO`; the breaker trips and the lights go out.
- A hypoxia countdown runs for `OxyTotal = max(oxygenSeconds, 60)` seconds, so the window is never
  shorter than 60 seconds.
- The trainee must reach the refuge cache and don the self-rescuer before the countdown expires.
- Donning is a four-step sequence: open case, bite mouthpiece, nose clip, goggles.
- `C3` awards full 25 points when at least `respiratorFullCreditFraction` (default `0.5`) of the
  air remains, partial points down to 30% air, and 0 below 30%.
- After the mask is on, the cap lamp switches to a 15 m emergency beam and the smoke maze begins.
- Running out of air before donning is fatal.

**Phase 4 — zero-visibility smoke maze and T-junction (`C4`)**

- `SmokeMazeController` builds four oversized procedural coal-dust layers with independent UV
  drift, rotation, breathing, and tint.
- A warm cap-lamp hotspot and amber/crimson strobes cut through the dust.
- A heartbeat envelope drives the vignette, synthesised heart thumps, and the HUD `HR` readout.
  The rate rises from `60 bpm` at full air to `140 bpm` at empty.
- Retro-reflective 3D escape boards carry three green chevrons, a reflective frame, and a
  world-space distance readout (for example `3.5 m`).
- The trainee follows the amber lifeline to a T-junction and chooses:
  - **Intake airway** (fresh air, green chevrons) → correct, `C4` awarded.
  - **Return airway / abandoned workings** (smoke, red glow) → fatal.
- The smoke-maze air reserve is `airReserveSeconds` (default `45` seconds). Running out is fatal.
- If the trainee reaches the shaft without an explicit `C4` record, the manager awards it.

**Phase 5 — shaft evacuation and DGMS debrief**

- The trainee reaches the hoisting-cage landing and rings the shaft bell.
- The cage ascends (about 8 seconds) to the surface.
- The debrief certificate shows the PASS/FAIL stamp, trainee ID, scenario title, session ID,
  date/time, escape time, correct decisions, safety score, remaining air, `C1`–`C4` rows with
  assessor notes, and a sync pill that opens the PDF report.
- `SyncResults()` writes local backups and calls `BackendSync.EndSession(...)`.

### 7.4 Scoring and failure conditions

| Code | Competency | Awarded when | Points |
| :--- | :--- | :--- | :--- |
| `C1` | Acoustic Strata Sounding | Identifies the drummy roof and supports/reports it | 25 |
| `C2` | Cave-In Retreat Reaction | Retreats under standing support during the fall | 25 |
| `C3` | Self-Rescuer Deployment | Dons the respirator with enough air remaining | 25 (partial possible) |
| `C4` | Escapeway Wayfinding | Chooses the intake airway and reaches the shaft | 25 |

- Safety score = `SafetyPoints() / (25 × 4)`.
- Pass = `survived && safetyScore >= passPercent`.
- Fatal outcomes: wrong airway, running out of air before the mask, or running out of smoke-maze
  air.
- Correct decisions = competencies that are both completed and correct.

### 7.5 HUD and presentation

- Objective plate with the current task and safety instruction.
- Oxygen group: `BREATHABLE AIR — HYPOXIA COUNTDOWN`, numeric seconds, and a colour-coded bar.
- Live gas panel for `CH4`, `CO`, and `O2`.
- Decision card with shuffled options and immediate feedback.
- Smoke-maze HUD with air reserve, heart rate, distance boards, and chevron guidance.
- A **WEAR MASK** button whose pulse speeds up as air runs out.
- Queued toasts and a DGMS debrief certificate.

### 7.6 AR-marker walking

When `PlayerPrefs["CMVR_UseMarker"] = 1`, the manager creates an `ARSession` and
`ARTrackedImageManager` at runtime, parents the mine environment to `MineAnchorMarker.png` at true
room scale, and drives movement from the device pose. If AR is unavailable (Editor, no ARCore,
missing library, or camera denied), the scene falls back to the standard joystick/gyro mode and
shows a diagnostic overlay.

### 7.7 Persistence and telemetry

Local backups: `CMVR_LastDecisions`, `CMVR_LastSafetyPct`, `CMVR_LastTime`, `CMVR_LastSurvived`,
and `CMVR_LastScenario = "S01_ROOF_GAS_SMOKE"`. The manager then calls
`BackendSync.EndSession(...)` with `score`, `totalAnswered`, `durationSeconds`, `passMark = 0.75`,
`passed`, four competency rows, an outcome summary, and the error count. Early exits call
`AbandonSession(...)`.

### 7.8 Inspector configuration

| Field | Default | Meaning |
| :--- | :--- | :--- |
| `traineeId` | `EMP-1042` | Fallback ID; `PlayerPrefs["CMVR_TraineeId"]` overrides it |
| `mainMenuSceneName` | `MainMenu` | Scene to return to |
| `passPercent` | `0.75` | Minimum safety score to pass |
| `walkSpeed` | `2.6` | Normal movement speed |
| `hypoxiaWalkSpeed` | `1.8` | Reduced speed while gas is active and the mask is off |
| `touchLookSensitivity` | `0.12` | Touch look sensitivity |
| `mouseLookSensitivity` | `0.18` | Editor mouse look sensitivity |
| `joystickRadius` | `120` | Virtual joystick radius |
| `useGyro` | `true` | Adds gyroscope look on phones |
| `gyroSensitivity` | `1.0` | Gyroscope multiplier |
| `oxygenSeconds` | `60` | Gas-leak window; floored at 60 s in code |
| `decisionSeconds` | `30` | Standard decision timeout |
| `caveInDecisionSeconds` | `15` | Cave-in reaction window |
| `respiratorFullCreditFraction` | `0.5` | Air fraction for full `C3` credit |
| `shuffleOptions` | `true` | Shuffle quiz options |
| `showDebugPanel` | `false` | Developer phase/debug panel |
| `arMarkerLibrary` | — | Reference-image library for marker mode |
| `arMarkerTexture` | — | Optional runtime marker texture |
| `arMarkerImageName` | `MineAnchorMarker` | Marker name in the library |
| `arMarkerWidthMeters` | `0.25` | Physical marker width |
| `arMineScale` | `1` | Scale of the anchored mine |
| `arWalkMultiplier` | `3` | Movement multiplier for marker walking |

---

## 8. Scenario 02 — controlled blasting and misfire

Full reference: [`docs/scenario2.md`](docs/scenario2.md).

### 8.1 Identity and pass rule

| Item | Value |
| :--- | :--- |
| Scene | `BlastingMode` (build index 3) |
| Scenario code | `S02_BLASTING` |
| Script | `BlastingSimulationManager.cs` |
| Competencies | `B1`–`B8`, 1 point each |
| Pass | 6 / 8 = 75% |
| Report | `GET /api/sessions/{sessionId}/report.pdf` |

### 8.2 State machine and world coordinates

`Phase { CircuitCheck, SirenClearance, Detonation, Misfire, Debrief }`. Layout is a tunnel shell
from `z = -14` to `z = 16` with the coal face at `z = 15.9`, the galvanometer at
`(0.9, 0.95, 8)`, sentry posts at `(-1.7, 0, -1)`, `(1.7, 0, 1.5)`, and `(-1.7, 0, 4)`, the siren
at `(1.75, 2.2, 0.5)`, and the firing shelter at `z = -11.8`. The face has a 3×3 drill-hole grid at
`z = 15.38`; the misfire marker sits on hole #3 at `(1.2, 1.6, 15.3)`.

| Field | Default | Meaning |
| :--- | :--- | :--- |
| `circuitResistance` | `4.2 Ω` | Galvanometer settling point |
| `okMinOhm` / `okMaxOhm` | `2 Ω` / `8 Ω` | Approved continuity band |
| `resistanceJitter` | `0.15 Ω` | Peak needle jitter before settling |
| `cooldownSeconds` | `20 s` | Accelerated statutory waiting period |
| `passPercent` | `0.75` | 6/8 pass threshold |
| `lookSensitivity` | `0.12` | Drag sensitivity, scaled by `1080 / Screen.width` |
| `forcePortrait` | `true` | Locks portrait orientation |
| `enableHaptics` | `true` | Android waveform haptics |

### 8.3 Phase detail

**Phase 1 — `CircuitCheck`**

- Camera at `(0, 1.65, 3.5)` facing the galvanometer and coal face.
- Tapping the glowing galvanometer calls `CircuitTest()`: a `1.8 s` needle sweep from `12 Ω` to
  `circuitResistance`, then `1.4 s` of damped Perlin jitter (±`0.15 Ω`) before settling.
- `B1` is awarded when the reading is inside `[2, 8] Ω`.
- The tolerance quiz (correct answer: continuity proves the circuit is intact, but the danger zone
  still has to be cleared) awards `B2`.

**Phase 2 — `SirenClearance`**

- Camera lerps to `(0, 1.65, -3)`.
- Tapping sentry posts A, B, and C turns each flag from red to green and awards `B3` when all three
  are clear.
- Tapping the siren plays a looping alarm and a `3.5 s` red flash. Tapping it before all posts are
  clear is a violation.
- The danger-radius quiz (300 m; re-entry only after the blast, all-clear, and inspection) awards
  `B4`.

**Phase 3 — `Detonation`**

- Camera moves to `(0, 1.62, -8.6)` and faces the shelter.
- Inserting the firing key plays a click and haptic and awards nothing by itself.
- The pre-firing quiz (all persons clear, sentries reported, warning given) awards `B5`.
- Pulling the handle runs a `3-2-1` countdown at `0.9 s` per step, rotates the handle `55°`, and
  triggers a white/amber flash, explosion audio, camera shake, `160` dust particles, lamp flicker,
  and thickened fog (`0.07`).
- The scripted misfire then activates the marker on charge #3 and moves to `Phase.Misfire`.

**Phase 4 — `Misfire`**

- Tapping the terminals disconnects and short-circuits the lead-in wires (`B6`).
- A `20 s` cooldown starts with a progress bar (`WAITING PERIOD MM:SS`). Tapping the misfired hole
  before short-circuiting or before the cooldown ends is a violation.
- After cooldown the camera moves to `(0, 1.65, 8.5)`; tapping the red misfire marker opens the
  misfire quiz.
- The quiz rejects drilling into or pulling wires from a misfired charge and awards `B7` for the
  approved procedure.

**Phase 5 — `Debrief`**

- `B8` is awarded if `violations == 0`.
- The DGMS competency certificate opens with the PASS/FAIL stamp, trainee/scenario/score/time/error
  summary, `B1`–`B8` badges, sync status, and retry/return actions.

### 8.4 Competency ledger

| Index | Code | Competency | Awarded when |
| :--- | :--- | :--- | :--- |
| 0 | `B1` | Circuit continuity tested | Reading inside 2–8 Ω |
| 1 | `B2` | Fault / tolerance decision | Phase 1 quiz correct |
| 2 | `B3` | Danger zone cleared | All three sentry posts tapped |
| 3 | `B4` | Danger radius and warning siren | Phase 2 quiz correct |
| 4 | `B5` | Pre-firing safety confirmation | Phase 3 quiz correct |
| 5 | `B6` | Wires short-circuited after misfire | Terminals tapped in Phase 4 |
| 6 | `B7` | Misfire approach decision | Phase 4 quiz correct |
| 7 | `B8` | No procedure violations | `violations == 0` at completion |

### 8.5 HUD, input, and feedback

- Canvas `BlastingHUD`: `ScreenSpaceOverlay`, `sortingOrder = 100`, `1080 × 1920` reference,
  safe-area inset handling.
- Palette: graphite `#0D0F12`, bevel `#2A313D`, amber `#FCC721`, cyan `#38BDF8`, green `#2ED573`,
  red `#EB4D4B`, procedural hazard stripes, and corner rivets.
- Top bar: phase title, `SCENARIO 02 | BLASTING & MISFIRE | TRAINEE <ID>`, elapsed `MM:SS`, and
  `SCORE X / 8`.
- Objective plate with a breathing amber outline; blast console telemetry for `CIRCUIT`, `AREA`,
  `SIREN`, `EXPLODER`, `MISFIRE`, and `ERRORS`.
- Drag beyond 20 px rotates yaw `[-80°, 80°]` and pitch `[-40°, 40°]`; a release without dragging
  raycasts a tap up to 40 m.
- Decision cards use three shuffled options (Fisher–Yates), immediate feedback, an explanation,
  and a continue button.
- Audio is synthesised at `22.05 kHz` (`click`, `ok`, `bad`, `tick`, `buzz`, `siren`, `boom`).
- Haptics use ten waveform patterns with a `Handheld.Vibrate()` fallback.

### 8.6 Persistence and sync

Local backups: `CMVR_Blasting_Score`, `CMVR_Blasting_Max`, `CMVR_Blasting_Pct`,
`CMVR_Blasting_Pass`, `CMVR_Blasting_Time`, `CMVR_Blasting_TraineeId`, and
`CMVR_LastScenario = "S02_BLASTING"`.

The manager calls `BackendSync` through reflection so the script compiles even if `BackendSync` is
absent. It sets `traineeId`, `scenario`, and `mode` when those members exist, prefers
`SaveAndSyncScore(int, int, string)` with `"S02_BLASTING"`, and falls back to
`SaveAndSyncScore(int, int)`. `BackendSync` normalises the mode to `VR` and stores the scenario
code.

---

## 9. Telemetry and offline data layer

`Assets/Scripts/BackendSync.cs` is the single telemetry client. It is a persistent singleton
(`Instance`, `DontDestroyOnLoad`) created by the main menu or by `EnsureInstance()`.

### 9.1 Public surface

| Member | Purpose |
| :--- | :--- |
| `ProductionBackendUrl` | `https://coal-mine-training.vercel.app` |
| `BeginSession(scenario, mode, title, controlMode, forceNew)` | Create a session and queue the start request |
| `EnsureActiveSession(...)` | Reuse the current session or create one |
| `LogEvent(phase, type, title, detail, severity, points)` | Buffer a telemetry event |
| `EndSession(score, total, duration, passMark, passed, competencies, outcome, errors)` | Complete the session |
| `AbandonSession(reason, score, total, duration)` | Mark an early exit |
| `SaveAndSyncScore(score, total)` / `SaveAndSyncScore(score, total, modeOrScenario)` | Legacy score-only completion |
| `TriggerManualSync()` | Retry queued uploads from the server-config modal |
| `GetReportUrl([sessionId])` | Build the PDF URL |
| `EnsureInstance()` | Guarantee a live singleton in any scene |

### 9.2 Session ID format

```text
CMVR-<PREFIX>-<yyyyMMdd-HHmmss>-<4 hex uppercase>
```

- `PREFIX` is `S01`, `S02`, `AR`, or `GEN` when the scenario is unknown.
- The timestamp uses local time (`DateTime.Now`).
- The suffix is a random value in `0x1000..0xFFFF`, formatted `X4`.

Example: `CMVR-S01-20261211-143205-A7F3`.

### 9.3 Session reuse rule

`BeginSession` returns the current session when all of the following are true:

- `forceNew` is `false`,
- a session is active and not ended,
- the scenario matches,
- less than six hours have elapsed since it started.

If a different session is still open, it is abandoned with the reason "A new training session
replaced an unfinished session." before the new one starts.

### 9.4 Start payload

The client builds `SessionStartPayload` with:

| Field | Source |
| :--- | :--- |
| `sessionId` | Generated client-side |
| `traineeId` | `PlayerPrefs["CMVR_TraineeId"]`, fallback `EMP-1042` |
| `mode` | `AR` or `VR` |
| `scenario` | Scenario code |
| `scenarioTitle` | Human-readable title |
| `deviceModel` | `SystemInfo.deviceModel`, fallback `Unknown Device` |
| `deviceOs` | `SystemInfo.operatingSystem` |
| `appVersion` | `Application.version` |
| `controlMode` | `STANDARD` or `AR_MARKER` |
| `startedAt` | ISO-8601 UTC (`"o"` format) |

### 9.5 Event batching

- Each event gets `eventId = evt-<yyMMddHHmmss>-<counter:D4>`.
- `elapsedSeconds` is the wall-clock time since `sessionStartedUtc`, not scaled time.
- Events flush when `pendingEvents.Count >= eventBatchSize` (default `8`).
- The batch body is `{ "events": [...] }`.
- The queue is also flushed by the 25-second housekeeping tick, on pause, on quit, after a
  session ends, and manually.

### 9.6 Completion and abandon

`EndSession` flushes pending events, builds a `SessionCompletePayload` with `status =
"completed"`, clamps the percentage to `0–100`, and queues
`POST /api/sessions/:id/complete`. `AbandonSession` follows the same shape with `status =
"abandoned"`, `passed = false`, `passMark = 0.7`, and a default outcome summary.
`AppendHistory` also writes the completion payload to `offline_scores.json`.

### 9.7 Local files

All files live in `Application.persistentDataPath`:

| File | Format | Purpose |
| :--- | :--- | :--- |
| `offline_queue.jsonl` | One JSON object per line: `{ method, path, body }` | Ordered replay queue |
| `session_audit.jsonl` | One JSON object per line: `{ type, at, body }` | Human-readable start/event/complete/abandon audit |
| `offline_scores.json` | One JSON object per line | Completed score payload history |

### 9.8 Queue flush algorithm

1. If a flush is already running, return.
2. Snapshot the current queue length.
3. For each entry, resolve the absolute URL and send a `UnityWebRequest` with a JSON body and the
   configured timeout.
4. On a 2xx response, mark the entry for removal.
5. On a 4xx response, drop the entry (replay cannot fix a validation or route error).
6. On a network error or 5xx, stop the flush and keep the remaining queue.
7. Remove sent entries from the tail so indices stay valid.
8. Persist the queue and immediately start another flush if work was appended while running and the
   network did not fail.

Legacy bare score lines are migrated to `POST /api/sessions`. The server enforces idempotency:
`sessionId` is unique, start is an upsert, events deduplicate by `eventId`, and complete/abandon
upsert the document.

### 9.9 Active-session persistence

The active session is serialised to `PlayerPrefs["CMVR_ActiveSessionState"]` as JSON with
`sessionId`, `scenario`, `scenarioTitle`, `mode`, `controlMode`, `startedAt`, and `ended`. On
`Awake()` the client restores it, so a process kill does not lose the session identity. A completed
session is restored with `LastCompletedSessionId` set for the report link.

### 9.10 URL resolution

`ResolveBaseUrl()`:

1. Reads `PlayerPrefs["CMVR_BackendUrl"]` or the inspector default.
2. Treats empty or loopback-on-port-3000 values as `ProductionBackendUrl` and migrates the saved
   value.
3. Adds `http://` if no scheme is present.
4. Trims a trailing slash.
5. Strips a trailing `/api/sessions`, so both a base URL and a full endpoint are accepted.

`ResolveEndpoint(path)` joins the base and the path, adding a leading slash when needed.

### 9.11 PlayerPrefs reference

| Key | Meaning |
| :--- | :--- |
| `CMVR_TraineeId` | Active trainee identifier |
| `CMVR_BackendUrl` | Backend base URL |
| `CMVR_ActiveSessionState` | Serialised active-session JSON |
| `CMVR_UseMarker` | `1` enables AR-marker walk for Scenario 01 |
| `CMVR_LastScenario` | Last scenario code |
| `CMVR_LastSessionId` | Last completed/active session |
| `CMVR_LastDecisions`, `CMVR_LastSafetyPct`, `CMVR_LastTime`, `CMVR_LastSurvived` | Scenario 01 backups |
| `CMVR_Blasting_*` | Scenario 02 backups |

---

## 10. Backend service

`TrainerDashboard/server.js` is an Express 5 service using Mongoose 9 and PDFKit. It is the only
writer to MongoDB and the only component that knows the database connection string.

### 10.1 Startup modes

- **Local / Render / Railway:** `require.main === module` calls `startServer()`, which connects to
  MongoDB and listens on `PORT`.
- **Vercel / serverless:** `module.exports = app` exposes the Express app. `startServer()` is not
  called. `connectDb()` is invoked by middleware on the first data request.
- **Graceful shutdown:** `SIGINT` closes the Mongoose connection and exits.

`connectDb()` caches the connection promise in a module-level variable. On failure it clears the
promise so the next request retries. This avoids reconnecting on every warm invocation.

### 10.2 Middleware order

1. `cors()` — allows the dashboard to call the API from another origin.
2. `express.json({ limit: '2mb' })` — parses JSON bodies.
3. Request logger — prints method, URL, and session ID.
4. `GET /` — serves `public/index.html` when present, otherwise returns a JSON service description.
5. `express.static(public, { index: false })` — serves single-project assets locally.
6. Database guard — skips `/health` and `OPTIONS`, otherwise awaits `connectDb()` and returns `503`
   when MongoDB is unavailable.
7. Routes.
8. 404 handler — `{ success: false, error: "Route not found" }`.

`/health` is deliberately registered before the database guard and attempts a 5-second connection
warm-up. It always returns `200` with `status: "ok"`, a database state, uptime, and a timestamp,
even when MongoDB is down.

### 10.3 MongoDB model

The `sessions` collection is defined by `sessionSchema` with `{ versionKey: false, timestamps:
true }`.

| Field | Type | Rules / default |
| :--- | :--- | :--- |
| `sessionId` | String | Required, unique (sparse index) |
| `traineeId` | String | Required, indexed with timestamp |
| `mode` | String | Required, enum `AR` / `VR`, uppercased |
| `scenario` | String | Default `UNKNOWN` |
| `scenarioTitle` | String | Default empty |
| `status` | String | Enum `in_progress`, `completed`, `abandoned` |
| `score` | Number | Required, min 0, default 0 |
| `totalAnswered` | Number | Required, min 0, default 0 |
| `percentage` | Number | 0–100, default 0 |
| `passMark` | Number | 0–1, default 0.7 |
| `passed` | Boolean | Default false |
| `startedAt` | Date | Default now |
| `completedAt` | Date | Set on completion/abandon |
| `durationSeconds` | Number | Min 0, default 0 |
| `deviceModel` | String | Default `Unknown Device` |
| `deviceOs` | String | Default empty |
| `appVersion` | String | Default empty |
| `controlMode` | String | Default empty |
| `competencies[]` | Subdocument | `code`, `title`, `correct`, `points`, `maxPoints`, `note` |
| `events[]` | Subdocument | `eventId`, `at`, `elapsedSeconds`, `phase`, `type`, `severity`, `title`, `detail`, `points` |
| `outcomeSummary` | String | Default empty |
| `errorCount` | Number | Min 0, default 0 |
| `legacy` | Boolean | True for score-only old-client submissions |
| `timestamp` | Date | Compatibility field, default now |

Indexes:

- `sessionId` unique and sparse.
- `timestamp: -1`.
- `{ traineeId: 1, timestamp: -1 }`.
- `{ scenario: 1, timestamp: -1 }`.
- `{ status: 1, timestamp: -1 }`.

Subdocuments use `{ _id: false }`, so competency and event arrays stay compact.

### 10.4 Normalisation helpers

| Helper | Behaviour |
| :--- | :--- |
| `asString(value, max)` | Converts to string, trims, truncates |
| `asNumber(value, fallback)` | Returns a finite number or the fallback |
| `asDate(value, fallback)` | Parses a valid date or returns the fallback |
| `normalizeMode(value)` | Anything other than `AR` becomes `VR` |
| `normalizeStatus(value, fallback)` | Accepts the three status values only |
| `computePercentage(score, total)` | Rounds to two decimals, clamps 0–100 |
| `generateSessionId(prefix)` | `PREFIX-<UTC timestamp>-<4 hex>` for server-side stubs |
| `generateEventId()` | `evt-<base36 time>-<6 base36 chars>` |
| `normalizeCompetencies(input)` | Caps at 100 rows and coerces fields |
| `normalizeEvents(input)` | Caps at 200 per request and coerces fields |
| `mergeEvents(existing, incoming)` | Deduplicates by `eventId`, caps at 1000 |
| `parsePagination(query)` | `page >= 1`, `limit` 1–200 (default 50) |
| `escapeRegex(value)` | Escapes user input used in regex filters |
| `findSessionByIdentifier(id)` | Lookup by `sessionId`, then by Mongo `_id` |
| `buildCompletionFields(body)` | Computes percentage, pass mark, passed, duration, timestamp |

### 10.5 Endpoint reference

| Method | Path | Behaviour | Success |
| :--- | :--- | :--- | :--- |
| `GET` | `/` | Dashboard HTML when `public/index.html` exists, otherwise service JSON | `200` |
| `GET` | `/health` | Status, DB state, uptime | `200` |
| `POST` | `/api/sessions/start` | Upsert an `in_progress` session; requires `traineeId` | `201` |
| `POST` | `/api/sessions/:sessionId/events` | Append a deduplicated batch | `200` |
| `POST` | `/api/sessions/:sessionId/complete` | Upsert the final result | `200` |
| `POST` | `/api/sessions/:sessionId/abandon` | Mark abandoned, keep partial data | `200` |
| `GET` | `/api/sessions` | Paginated/filterable list without heavy arrays | `200` |
| `GET` | `/api/sessions/:sessionId` | Full document by session ID or `_id` | `200` |
| `GET` | `/api/sessions/:sessionId/report.pdf` | PDF download | `200` |
| `POST` | `/api/sessions` | Legacy score-only ingestion | `201` |
| `GET` | `/api/dashboard/results` | Legacy flat newest-first list (max 1000) | `200` |

**Start**

- Requires `traineeId`; returns `400` with `details: ["traineeId is required"]` when missing.
- Uses `findOneAndUpdate` with `$setOnInsert` and `upsert: true`, so repeated starts do not
  overwrite progress.
- A duplicate-key race falls back to reading the existing document.
- New sessions start at score `0`, total `0`, percentage `0`, `passMark` from the body (default
  `0.7`), `passed: false`, and `legacy: false`.

**Events**

- Accepts either a bare array or `{ events: [...] }`.
- Normalises and deduplicates by `eventId`.
- If the session does not exist yet (the start request is still queued), creates a stub with
  `traineeId: "UNKNOWN"`, `mode: "VR"`, `scenario: "UNKNOWN"`, `status: "in_progress"`.
- Caps at 200 events per request and 1000 per session, keeping the newest events when the cap is
  exceeded.
- Returns `{ success, added, total, data }`.

**Complete**

- Upserts a document if necessary.
- Recomputes percentage from the body or `score / totalAnswered`.
- Pass mark clamps to `0–1`; `passed` uses the explicit boolean when supplied, otherwise
  `percentage >= passMark * 100`.
- Duration uses the supplied value or `completedAt - startedAt`.
- Merges competency rows and any final events.
- Returns the saved document.

**Abandon**

- Same shape as complete but forces `status: "abandoned"` and `passed: false`.
- Keeps partial telemetry and defaults the outcome summary to
  `"Session abandoned before completion."`.

**List**

- Query parameters: `page`, `limit` (max 200), `traineeId`, `mode`, `scenario`, `status`, `from`,
  `to`, `search`.
- `traineeId` is an escaped case-insensitive regex; `search` matches `sessionId`, `traineeId`,
  `deviceModel`, and `scenario`.
- `from`/`to` filter on `timestamp`.
- Excludes `events` and `competencies` for payload size.
- Sorts by `timestamp: -1`.
- Returns `{ success, count, total, page, limit, pages, data }`.

**Detail**

- Accepts a session ID or a Mongo `_id`.
- Returns `404` when not found.

**PDF**

- Buffers the PDF in memory before sending to avoid truncated streams on serverless.
- Sets `Content-Type: application/pdf`, `Content-Disposition: attachment;
  filename="CoalMineVR-<safe id>.pdf"`, `Content-Length`, and `Cache-Control: no-store`.
- Sanitises the file name to `A–Z`, `a–z`, `0–9`, `.`, `_`, and `-`.
- Logs `[Report Generated] <id>`.

**Legacy POST**

- Requires `traineeId`.
- Generates a `LEGACY-...` ID when none is supplied.
- Defaults `scenario` to `LEGACY_CLIENT`, `scenarioTitle` to `Legacy client submission`, `passMark`
  to `0.7`, and `legacy` to `true`.
- Writes `startedAt` and `completedAt` from the supplied timestamp.

**Legacy dashboard list**

- Returns up to 1000 newest sessions without `events` or `competencies`.

### 10.6 Serverless behaviour

- `module.exports = app` lets Vercel auto-detect the Express entrypoint.
- `connectDb()` caches the Mongoose connection between warm invocations and clears a failed
  attempt so the next request retries.
- `startServer()` only listens when `server.js` is run directly, so local/Render/Railway behaviour
  is unchanged.
- `/health` remains reachable when MongoDB is down.
- PDF responses are buffered before sending.
- If the initial connection fails on Vercel, the process stays alive so `/health` can report
  `disconnected` and data routes return a clear `503` instead of an opaque function crash.

### 10.7 PDF report

`lib/pdfReport.js` exports `buildSessionReport(session, stream)` and uses PDFKit with A4 pages,
40 pt margins, and a 515 pt content width.

The report contains:

1. A dark header band with the CoalMineVR wordmark, `DGMS TRAINING ASSESSMENT REPORT`, and a
   subtitle.
2. A session-identifier card with the ID in `Courier-Bold` and a PASS/FAIL badge.
3. Trainee and deployment metadata: trainee ID, mode, scenario, device, app version, control mode.
4. Timing: started, completed, duration.
5. Result summary: score, percentage, pass mark, status, and the outcome summary.
6. A competency table: code, title, result, points, assessor note. Rows alternate tint and wrap
   long notes.
7. An event timeline sorted by `elapsedSeconds`, colour-coded by severity (`critical`, `warning`,
   `success`, `info`), showing up to 300 events with `+MM:SS` timestamps.
8. Page-number footers and a DGMS disclaimer.

Text is kept ASCII-safe so PDFKit's standard Helvetica/Courier fonts render consistently.

---

## 11. Data model and API contract

### 11.1 Session start request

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
  "startedAt": "2026-12-11T14:32:05.0000000Z"
}
```

### 11.2 Event batch request

```json
{
  "events": [
    {
      "eventId": "evt-261211143310-0001",
      "at": "2026-12-11T14:33:10.0000000Z",
      "elapsedSeconds": 65.2,
      "phase": "StrataFailure",
      "type": "decision",
      "severity": "warning",
      "title": "Retreated under support",
      "detail": "Trainee moved out of the fall zone.",
      "points": 25
    }
  ]
}
```

### 11.3 Completion request

```json
{
  "score": 3,
  "totalAnswered": 4,
  "passMark": 0.75,
  "passed": true,
  "durationSeconds": 412,
  "competencies": [
    {
      "code": "C1",
      "title": "Acoustic Strata Sounding",
      "correct": true,
      "points": 25,
      "maxPoints": 25,
      "note": "Identified drummy roof."
    }
  ],
  "outcomeSummary": "Evacuated successfully.",
  "errorCount": 0
}
```

The client also includes `sessionId`, `traineeId`, `mode`, `scenario`, `scenarioTitle`,
`startedAt`, and `completedAt`; the server merges them into the document.

### 11.4 List response

```json
{
  "success": true,
  "count": 10,
  "total": 42,
  "page": 1,
  "limit": 50,
  "pages": 1,
  "data": [
    {
      "sessionId": "CMVR-S01-20261211-143205-A7F3",
      "traineeId": "EMP-1042",
      "mode": "VR",
      "scenario": "S01_ROOF_GAS_SMOKE",
      "status": "completed",
      "score": 3,
      "totalAnswered": 4,
      "percentage": 75,
      "passMark": 0.75,
      "passed": true,
      "durationSeconds": 412,
      "timestamp": "2026-12-11T14:38:57.000Z"
    }
  ]
}
```

### 11.5 Error format

Validation and server errors use:

```json
{
  "success": false,
  "error": "Validation Error",
  "details": ["traineeId is required"]
}
```

Other shapes:

- `400` — missing `sessionId` or `traineeId`, invalid enum, negative values.
- `404` — `{ "success": false, "error": "Session not found" }`.
- `503` — `{ "success": false, "error": "Database unavailable", "message": "..." }`.
- `500` — `{ "success": false, "error": "Internal Server Error", "message": "..." }`.

### 11.6 Limits

| Limit | Value |
| :--- | :--- |
| JSON body | 2 MB |
| Events per request | 200 |
| Events per session | 1000 |
| Competencies per session | 100 |
| List page size | 200 max |
| Legacy dashboard list | 1000 |

---

## 12. Trainer dashboard frontend

`TrainerDashboard/frontend/` is a React 19 + Vite single-page application.

### 12.1 Structure

```text
frontend/
├── index.html               # HTML entry, fonts, title
├── package.json
├── vite.config.js           # React + Tailwind plugins, dev proxy
└── src/
    ├── main.jsx             # React root, imports index.css
    ├── App.jsx              # Dashboard UI, fetching, filters, charts, table
    ├── index.css            # Tailwind v4 imports, theme tokens, utilities
    └── components/
        └── SessionDetailModal.jsx
```

### 12.2 API base resolution

```js
const RAW_API_URL = import.meta.env.VITE_API_URL;
const API_BASE_URL = (
  RAW_API_URL === undefined || RAW_API_URL === null
    ? 'http://localhost:3000'
    : RAW_API_URL
).replace(/\/+$/, '');
```

- Unset `VITE_API_URL` → `http://localhost:3000`.
- Empty string or `/` → same-origin requests, used by the single-project Vercel build.
- A trailing slash is stripped so requests never produce `//api`.
- `VITE_API_URL` is baked in at build time; changing it requires a rebuild or dev-server restart.

### 12.3 Fetch flow

1. On mount, `fetchSessions()` calls `GET /api/sessions?limit=250` with a 5-second timeout.
2. If that fails, it tries the legacy `GET /api/dashboard/results`.
3. If the API answers with zero rows, the dashboard shows an empty state. It does **not** invent
   rows, so a trainer can trust every displayed record.
4. If the API is unreachable, it loads six realistic `DEMO_SESSIONS` and an offline banner. A
   non-blocking error banner names the API URL.
5. `LIVE SYNC` polls every 5 seconds when enabled; manual refresh is always available.

### 12.4 Derived data

For each session the dashboard computes:

- `percentage` from the server value or `score / totalAnswered`.
- `passMark` default `0.7`.
- `isPass` from `passed` or `percentage >= passMark * 100`.
- `scenarioLabel` from `SCENARIO_LABELS` or the recorded title.
- `durationLabel` as `Xm YYs`.
- `shortTime` for the chart axis.

KPI values:

- Total sessions.
- Average percentage across all sessions.
- Pass rate across completed sessions (`status !== "in_progress"`).
- VR and AR counts.

### 12.5 UI sections

1. **Header** — CoalMineVR branding, API/offline badge, `LIVE SYNC` toggle, refresh button, and a
   warning banner with the failing URL.
2. **KPI cards** — total sessions, average score, pass rate, and hardware split.
3. **Charts** —
   - a score timeline (oldest to newest) coloured by pass/fail with a marked 75–80% pass band;
   - an AR vs VR donut.
4. **Session table** —
   - search by session ID, trainee, device, or scenario;
   - filters for mode, scenario, and status (`All`, `Passed`, `Failed`, `Live`);
   - columns for session ID/device, trainee, scenario, mode, score with a percentage bar, status
     with the pass mark, duration, timestamp, and report actions.
5. **Session detail modal** —
   - loads `GET /api/sessions/:id`;
   - shows metadata, result summary, competency table, event timeline, and a PDF button;
   - falls back to summary data if the detail call fails;
   - closes with the escape key or backdrop click.

### 12.6 Styling

- `src/index.css` imports Tailwind v4, defines the dark industrial palette, scrollbars, hazard
  stripes, glow utilities, and base tokens.
- Components use Tailwind utility classes inline; there is no separate component stylesheet.
- Palette: near-black `#090b10`, panel `#121622`, borders `#232b3d`, amber `#FFD966`, cyan
  `#38BDF8`, green `#4ADE80`, red `#F87171`.
- Fonts: Chakra Petch (display), Inter (body), JetBrains Mono (telemetry).

### 12.7 Scripts

| Command | Purpose |
| :--- | :--- |
| `npm run dev` | Vite dev server with HMR |
| `npm run build` | Production bundle into `dist/` |
| `npm run preview` | Preview the production build |
| `npm run lint` | Oxlint |

The Vite dev server proxies `/api` and `/health` to `http://localhost:3000`, so local development
does not need CORS changes.

---

## 13. Configuration reference

### 13.1 Unity / PlayerPrefs

| Key | Default | Notes |
| :--- | :--- | :--- |
| `CMVR_TraineeId` | `EMP-1042` | Editable on the main menu |
| `CMVR_BackendUrl` | `https://coal-mine-training.vercel.app` | Backend base URL |
| `CMVR_ActiveSessionState` | — | Serialised active-session JSON |
| `CMVR_UseMarker` | — | `1` enables AR-marker walking |
| `CMVR_LastScenario` | — | Last scenario code |
| `CMVR_LastSessionId` | — | Last completed/active session |

### 13.2 Backend environment

| Variable | Default | Meaning |
| :--- | :--- | :--- |
| `PORT` | `3000` | HTTP port (Vercel sets it automatically) |
| `MONGODB_URI` | `mongodb://127.0.0.1:27017/coalminevr` | MongoDB connection string |

The UI never receives `MONGODB_URI`. Unity stores only the API base URL.

### 13.3 Frontend environment

| Variable | Default | Meaning |
| :--- | :--- | :--- |
| `VITE_API_URL` | `http://localhost:3000` | API base URL; empty or `/` means same-origin |

### 13.4 Scenario defaults

| Setting | Scenario 01 | Scenario 02 |
| :--- | :--- | :--- |
| Pass mark | `0.75` | `0.75` (6/8) |
| Dashboard label | Roof Fall, Toxic Gas & Smoke Maze | Controlled Blasting & Misfire Protocol |
| Mode | `VR` | `VR` |
| Session prefix | `CMVR-S01` | `CMVR-S02` |

The AR module uses a `0.7` pass mark on the legacy score path and the `CMVR-AR` prefix.

---

## 14. Running locally

### 14.1 Prerequisites

- Node.js 22 and npm.
- MongoDB running locally, or a MongoDB Atlas connection string.
- Unity Hub and Unity 6 (`6000.5.10f1`) for the app, with Android Build Support for device builds.
- Git LFS for the binary assets.

### 14.2 Backend

```bash
cd TrainerDashboard
cp .env.example .env          # Windows PowerShell: Copy-Item .env.example .env
npm install
npm run dev                   # API at http://localhost:3000
```

Edit `.env`:

```env
PORT=3000
MONGODB_URI=mongodb://127.0.0.1:27017/coalminevr
```

Verify:

```bash
curl http://localhost:3000/health
```

Expected: `status: "ok"`, `database: "connected"` (or `disconnected` when MongoDB is down; data
routes then return `503`).

### 14.3 Dashboard

```bash
cd TrainerDashboard/frontend
npm install
npm run dev                   # http://localhost:5173
```

Open `http://localhost:5173`. The dev server proxies `/api` and `/health` to port 3000.

### 14.4 Unity

1. Unity Hub → **Add project from disk** → select this repository.
2. Open `Assets/Scenes/MainMenu.unity`.
3. Press **Play** for editor testing:
   - `WASD` / arrows to move,
   - `Q` / `E` or mouse drag to look,
   - click or `F` to interact,
   - `ESC` twice to return to the menu.
4. To test the drills without the menu, open `VRMode` or `BlastingMode` directly; the scene creates
   its own session.
5. Open **SERVER CONFIG** to point the app at a local or deployed backend.

### 14.5 Single-server production-style run

```bash
cd TrainerDashboard
npm run build                 # builds frontend/dist and copies it to TrainerDashboard/public
npm start                     # dashboard + API at http://localhost:3000
```

### 14.6 Smoke test with curl

```bash
curl -X POST http://localhost:3000/api/sessions/start \
  -H "Content-Type: application/json" \
  -d '{"sessionId":"CMVR-S01-20261211-143205-A7F3","traineeId":"EMP-1042","mode":"VR","scenario":"S01_ROOF_GAS_SMOKE","passMark":0.75}'

curl -X POST http://localhost:3000/api/sessions/CMVR-S01-20261211-143205-A7F3/events \
  -H "Content-Type: application/json" \
  -d '{"events":[{"eventId":"evt-test-0001","phase":"StrataFailure","type":"decision","severity":"warning","title":"Retreated under support","detail":"Moved clear of the fall zone.","points":25}]}'

curl -X POST http://localhost:3000/api/sessions/CMVR-S01-20261211-143205-A7F3/complete \
  -H "Content-Type: application/json" \
  -d '{"score":3,"totalAnswered":4,"passMark":0.75,"passed":true,"durationSeconds":412,"outcomeSummary":"Evacuated successfully."}'

curl -o report.pdf \
  http://localhost:3000/api/sessions/CMVR-S01-20261211-143205-A7F3/report.pdf
```

### 14.7 Common local issues

| Symptom | Cause | Fix |
| :--- | :--- | :--- |
| Dashboard shows demo data | Backend not running or wrong API URL | Start `TrainerDashboard`, check `/health` |
| Data routes return 503 | MongoDB not running or wrong URI | Start MongoDB or fix `MONGODB_URI` |
| AR camera is a solid colour | AR Background Renderer Feature missing | Add it to the URP mobile renderer |
| Unity cannot reach a LAN backend | Android blocks cleartext HTTP | Use HTTPS or an Android network-security config |
| Large assets are pointers | Git LFS not installed | Run `git lfs install` and `git lfs pull` |

---

## 15. Building the Android app

1. Connect an ARCore-supported Android device with USB debugging enabled.
2. In Unity, open **File → Build Profiles**.
3. Select **Android**, choose the device under **Run Device**, and click **Build And Run**.
4. Keep the scene order: `MainMenu`, `ARMode`, `VRMode`, `BlastingMode`.
5. Use IL2CPP and ARM64. The project already targets Android 10+ (`minSdk 29`).
6. For AR, verify the URP mobile renderer includes the **AR Background Renderer Feature** and that
   the scene has an `ARSession`, `ARTrackedImageManager`, and the correct reference-image library.
7. For release builds, create a keystore and configure it under **Player Settings → Publishing
   Settings**. Never commit keystores or passwords.

If AR is unavailable at runtime, Scenario 01's marker mode falls back to joystick/gyro movement,
and AR mode shows a diagnostic state instead of crashing.

---

## 16. Deployment

The recommended free setup is MongoDB Atlas M0 plus Vercel.

### 16.1 MongoDB Atlas

1. Create a free M0 cluster in the region closest to users.
2. Create a dedicated database user with read/write access to `coalminevr`.
3. Allow network access from `0.0.0.0/0` for Vercel's changing serverless egress IPs.
4. Copy the Node.js connection string and URL-encode special characters in the password.
5. Keep `maxPoolSize=5` so warm serverless instances do not exhaust M0 connections.

### 16.2 Two-project Vercel layout

1. **Backend project**
   - Root Directory: `TrainerDashboard`
   - Framework: Express (auto-detected)
   - Environment: `MONGODB_URI`
   - Do not set `PORT`.
2. **Dashboard project**
   - Root Directory: `TrainerDashboard/frontend`
   - Framework: Vite
   - Build: `npm run build`
   - Output: `dist`
   - Environment: `VITE_API_URL=https://<backend>.vercel.app` (no trailing slash)
3. **Unity** — set the backend URL in **SERVER CONFIG**.

### 16.3 Single-project Vercel layout

1. Root Directory: `TrainerDashboard`.
2. Build Command: `npm run build` (bundles the SPA into `public/`).
3. Environment: `MONGODB_URI` and `VITE_API_URL=/`.
4. One URL serves the dashboard at `/` and the API at `/api/*`.

### 16.4 Render alternative

- Root Directory: `TrainerDashboard`
- Build Command: `npm install`
- Start Command: `npm start`
- Environment: `MONGODB_URI`

`server.js` listens normally when run directly, so no adapter is required. Free instances sleep
when idle, so the first request after inactivity is slow.

### 16.5 Deployment checklist

- [ ] Atlas M0 cluster and dedicated user created.
- [ ] Network access configured for Vercel.
- [ ] Backend deployed with `MONGODB_URI`.
- [ ] `https://<backend>/health` reports `database: "connected"`.
- [ ] Dashboard deployed with the correct `VITE_API_URL`.
- [ ] A real drill appears in the dashboard.
- [ ] The PDF downloads with a non-zero size.
- [ ] Unity **SERVER CONFIG** points at the deployed API.

Full steps and troubleshooting are in [`TrainerDashboard/DEPLOYMENT.md`](TrainerDashboard/DEPLOYMENT.md).

---

## 17. Security, operations, and limitations

### 17.1 Security

- **No authentication or authorisation.** Anyone who can reach the API can read sessions and
  download reports. Add an API key, reverse-proxy auth, or an identity provider before exposing the
  backend outside a trusted training network.
- **CORS is open** (`cors()` with defaults). Restrict the allowed origin in production.
- **Secrets stay server-side.** `MONGODB_URI` is never sent to Unity or the browser. Never commit
  `.env`.
- **Use a least-privilege database user** scoped to the `coalminevr` database.
- **HTTPS everywhere.** Android 9+ blocks cleartext HTTP by default; use HTTPS for deployed
  backends and a network-security config only for controlled LAN testing.
- **Rotate credentials** if a `.env` or keystore is ever exposed.

### 17.2 Operations

- Event volume is capped at 1000 per session and 200 per request. Prefer summary events over
  per-frame logging.
- There is no delete/reset or CSV export endpoint yet. Archive or rotate the `sessions` collection
  periodically.
- PDF generation is buffered in memory; it is safe for normal report sizes but should be monitored
  if reports grow.
- The API logs every request and session lifecycle event; use platform logs for monitoring.
- The offline queue persists until it is delivered or rejected. A 4xx payload is dropped
  deliberately; 5xx and network failures remain queued.

### 17.3 Known limitations

- No user accounts, roles, or audit of who viewed a report.
- No real-time streaming; the dashboard polls.
- No stereoscopic VR camera mode.
- No binary asset pipeline for the mine environment; everything is procedural.
- The client trusts its own clock for `startedAt`, `completedAt`, and `elapsedSeconds`.
- Session IDs include a random suffix, but there is no cryptographic nonce.
- The legacy score path always uses a `0.7` pass mark, while the VR drills use `0.75`.

---

## 18. Testing and verification

### 18.1 Static checks

```bash
# Backend syntax
cd TrainerDashboard
node --check server.js
node --check lib/pdfReport.js
node --check scripts/build-frontend.js

# Dashboard build and lint
cd frontend
npm run build
npm run lint
```

The build currently emits a chunk-size warning because Recharts is bundled into the single entry
chunk. Oxlint reports two non-blocking React warnings in `App.jsx`: an impure `Date` call during
render and a synchronous `setState` inside an effect. Neither prevents the build.

### 18.2 API acceptance test

1. Start MongoDB and the backend.
2. Call `GET /health` and confirm `database: "connected"`.
3. Run the curl sequence in section 14.6.
4. Call `GET /api/sessions` and confirm the session appears.
5. Call `GET /api/sessions/<id>` and confirm competencies/events.
6. Download the PDF and confirm it opens.
7. Stop MongoDB and confirm data routes return `503` while `/health` still responds.

### 18.3 Unity play-mode checklist

**Main menu**

- Trainee ID accepts valid characters and rejects others.
- **SERVER CONFIG** saves, resets, and triggers a sync.
- Each scenario opens the correct scene.
- The session card shows a `CMVR-...` ID for about 3.5 seconds.

**AR mode**

- All six images acquire and display the correct panel and question.
- The gas detector animates and calibrates.
- Answers score once and the checklist updates.
- Completion shows a percentage and rating and creates a session.

**Scenario 01**

- The sounding decision awards `C1` only for support/report.
- The cave-in retreat awards `C2` only under support.
- The hypoxia countdown never drops below 60 seconds.
- Donning the self-rescuer awards full credit at ≥50% air and partial credit down to 30%.
- The smoke maze uses the 45-second reserve, the heartbeat rises from 60 to 140 bpm, and the
  intake airway is the only successful exit.
- The debrief shows four competency rows and a sync pill.

**Scenario 02**

- The galvanometer sweeps to 4.2 Ω and `B1` reflects the 2–8 Ω band.
- The siren before all sentries is a violation.
- The key, pre-fire quiz, and handle produce the detonation and scripted misfire.
- The terminals must be shorted and the 20-second cooldown must finish before the hole is tapped.
- The certificate shows eight badges and the correct pass/fail result.

### 18.4 End-to-end acceptance

1. Run a drill on the device with the backend reachable.
2. Confirm the session appears in the dashboard within 5 seconds with `LIVE SYNC` on.
3. Open the detail modal and confirm the event timeline and competencies match the drill.
4. Download the PDF and confirm the trainee, score, competencies, and timeline are present.
5. Repeat with the backend offline, then restore it and confirm the queued session uploads.

---

## 19. Compliance and references

- **SIH 2022 Problem Statement NC737** — Augmented and Virtual Reality Based Safety Training in
  Underground Coal Mines (Coal India Limited).
- **DGMS (Directorate General of Mines Safety)** circulars and the **Coal Mines Regulations,
  2017**:
  - CMR 104 — support of workings and systematic strata testing.
  - CMR 123–124 — precautions against noxious and inflammable gases (`CH4`, `CO`).
  - CMR 160–175 — explosives handling, danger zones, sentry clearance, and misfire waiting
    periods.

The simulations are training aids. They do not replace statutory mine-rescue training,
site-specific risk assessments, or supervised operations.

---

## 20. Roadmap

| Priority | Item | Notes |
| :--- | :--- | :--- |
| Medium | Stereoscopic mobile VR | Add a split-screen camera option for phone-holder headsets |
| Medium | Additional scenarios | Scenario 03 (water inrush) and Scenario 04 (conveyor friction fire) |
| Low | Docker packaging | Bundle MongoDB, API, and frontend with Compose |
| Low | Dashboard administration | Delete/reset and CSV export endpoints, plus authentication |
| Low | Real-time updates | Replace 5-second polling with server-sent events or WebSockets |

---

## 21. Glossary

| Term | Meaning |
| :--- | :--- |
| AR | Augmented reality; camera pass-through with tracked overlays |
| VR | Virtual reality; a fully simulated first-person mine |
| DGMS | Directorate General of Mines Safety |
| CMR | Coal Mines Regulations, 2017 |
| Competency | A scored assessment row (`C1`–`C4` or `B1`–`B8`) |
| Session | One recorded training run with a unique `CMVR-...` ID |
| Event | A timestamped telemetry record inside a session |
| Pass mark | Fraction of the maximum score required to pass (`0.75` for VR drills) |
| Smoke maze | The zero-visibility coal-dust evacuation sequence |
| Misfire | A charge that failed to detonate; requires a waiting and inspection procedure |
| Self-rescuer | A respirator used to escape toxic atmospheres |
| AR marker | A printed image used to anchor the mine at room scale |
| JSONL | JSON Lines; one JSON object per line |
| Upsert | Insert if absent, otherwise update |

---

## Related documentation

- [Root README](README.md) — setup, run commands, and project overview.
- [Documentation index](docs/Guide.md) — reading order and audience.
- [Scenario 01](docs/scenario1.md) — roof fall, toxic gas, and smoke-maze drill.
- [Scenario 02](docs/scenario2.md) — controlled blasting and misfire drill.
- [Trainer dashboard](TrainerDashboard/README.md) — backend and dashboard guide.
- [Dashboard frontend](TrainerDashboard/frontend/README.md) — React application guide.
- [Deployment](TrainerDashboard/DEPLOYMENT.md) — Atlas, Vercel, and Render.
