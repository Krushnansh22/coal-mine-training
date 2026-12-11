# Coal Mine AR/VR Training App

VR/AR-Based Safety Training and Skill Assessment System for High-Risk Coal Mining Operations.

A single Android application containing two modes:
- **AR Mode** — recognizes real-world mining safety equipment and warning signs (via a printed/photographed reference image), shows information about each item, then asks a short question to test the trainee's understanding and tracks a live score.
- **VR Mode** — a phone-based VR walkthrough of a simulated mine environment where trainees practice responding to high-risk hazard scenarios (e.g. gas leaks, fire, equipment failure). Shown on the main menu as "Coming Soon."

---

## Project Status

✅ **Functional end-to-end.** The Android app now ships both AR and VR training modes, a recorded-session pipeline, and a full trainer dashboard:

- AR Mode — image-target PPE/hazard inspection with holograms, quizzes, and a completion report.
- VR Mode — Scenario 01 (roof fall, toxic gas, smoke-maze evacuation) and Scenario 02 (controlled blasting and misfire protocol).
- Recorded sessions — every drill gets a unique `CMVR-...` session ID, shown for ~3.5 s before the scene loads; events, competencies, timing, and outcomes are stored in MongoDB.
- Trainer dashboard — session table with scenario/status filters, a session detail modal with event timeline, and a server-rendered PDF report per session.
- Offline-first — Unity queues start/event/complete requests locally and replays them when the backend is reachable.

---

## Tech Stack

| Layer | Technology |
|---|---|
| App (AR + VR) | Unity 6 (6000.5.10f1), C# |
| AR | AR Foundation, ARCore XR Plugin |
| VR | XR Interaction Toolkit, OpenXR |
| Backend | Node.js, Express 5, Mongoose 9, MongoDB, PDFKit |
| Dashboard | React 19 + Vite + Tailwind CSS + Recharts |
| Version Control | Git, Git LFS (for large binary assets) |

---

## Project Structure

```
CoalMineVR/
├── Assets/
│   ├── ARImages/       # Reference images used for AR Image Target recognition
│   ├── Prefabs/        # Reusable objects (info panel Canvas, placement Cube)
│   ├── Scenes/         # Unity scenes (MainMenu, ARMode, VRMode, BlastingMode)
│   ├── Scripts/        # C# scripts (menu, session recorder, AR/VR logic)
│   └── Settings/       # URP render pipeline & project settings assets
├── Packages/           # Unity package dependencies
├── ProjectSettings/    # Unity project configuration
├── TrainerDashboard/   # Express API + MongoDB + React dashboard + PDF reports
├── .gitignore          # Unity-specific ignore rules
└── .gitattributes      # Git LFS tracking rules for large files
```

---

## Setup Guide (For Team Members)

### 1. Install required tools
- [Git](https://git-scm.com)
- [Git LFS](https://git-lfs.com)
- [VS Code](https://code.visualstudio.com) with the **C# Dev Kit** extension
- [Unity Hub](https://unity.com/download)
- Unity Editor **6000.5.10f1** (install via Unity Hub), with the **Android Build Support** module (including SDK, NDK, OpenJDK)

### 2. Set up Git LFS (one-time, per machine)
```bash
git lfs install
```

### 3. Clone the repository
```bash
git clone https://github.com/bramhagulavani/coal-mine-training.git
```

### 4. Open the project in Unity
1. Open **Unity Hub → Projects → Add**
2. Select the cloned `CoalMineVR` folder
3. Open it — first-time asset import may take several minutes

### 5. Point Unity to VS Code
`Edit → Preferences → External Tools → External Script Editor → Visual Studio Code`

### 6. Verify setup
- `File → Build Profiles` should show **Android** as the active platform, with `MainMenu` as scene 0 and `ARMode` as scene 1
- `Window → Package Manager` should list **AR Foundation**, **ARCore XR Plugin**, **XR Interaction Toolkit**, **OpenXR Plugin**
- `Assets → Settings → Mobile_Renderer` should have an **AR Background Renderer Feature** listed (required for the camera feed to display — without it the screen shows solid yellow)

### 7. Running on a phone
- Phone must be **ARCore-supported** (check Google's official list if unsure)
- Enable **USB debugging** (Settings → About phone → tap Build number 7 times → Developer options → USB debugging)
- Connect via USB, tap **Allow** on the phone's debugging prompt
- In Build Profiles, select the phone under **Run Device**, click **Build And Run**

---

## Daily Git Workflow

```bash
# Before starting work
git pull

# After finishing work
git add .
git commit -m "clear description of what changed"
git push
```

**Avoid** multiple people editing the same scene file at the same time — this causes merge conflicts that are hard to resolve in Unity scene files.

---

## Current Features Implemented

- [x] Main menu with AR Mode, Scenario 01 VR, and Scenario 02 Blasting launch buttons
- [x] Unique recorded session per drill (`CMVR-...`), with a 3.5 s session-ID splash before scene load
- [x] Offline-first session recorder: start, batched events, complete/abandon, audit trail, and queued replay
- [x] AR camera pass-through with six image targets (helmet, mask, danger sign, roof sign, escape route, gas detector)
- [x] AR quizzes, holographic detector calibration, checklist drawer, and completion report
- [x] Scenario 01 VR: strata sounding, roof fall, toxic gas blackout, self-rescuer, smoke maze, shaft evacuation
- [x] Scenario 02 VR: galvanometer checks, sentry posts, firing key, detonation, and misfire cool-down
- [x] Per-session competency breakdowns, outcome summaries, duration, device metadata, and error counts
- [x] Trainer dashboard: session list, scenario/mode/status filters, KPI cards, and charts
- [x] Session detail modal with competency table and event timeline
- [x] Server-rendered PDF report per session, linked from the dashboard and the Unity debrief/certificate
- [x] Legacy score-only ingestion retained for older APKs

---

## Training Sessions & Reports

1. On the main menu, choose a scenario. The app creates a session ID like
   `CMVR-S01-20261211-143205-A7F3` and displays it for ~3.5 seconds while the scene loads.
2. During the drill, phase changes, decisions, violations, quiz answers, and AR scans are logged as events.
3. On completion (or early exit), the final score, competencies, timing, and outcome are saved to MongoDB.
4. Open the trainer dashboard at `http://localhost:5173`, click any session row for full detail, or click the
   PDF icon to download the report. The same PDF link is available from the in-game debrief/certificate.

Backend API and schema details are documented in [`TrainerDashboard/context.md`](TrainerDashboard/context.md).

---

## Deployment

The backend and dashboard are ready for a free cloud deployment:

1. Create a **MongoDB Atlas M0** cluster and a dedicated read/write user.
2. Deploy `TrainerDashboard/` to **Vercel** (Root Directory `TrainerDashboard`, env `MONGODB_URI`).
   Vercel auto-detects the Express app exported by `server.js`; no adapter or rewrite files are needed.
3. Deploy `TrainerDashboard/frontend/` to a second **Vercel** project
   (Root Directory `TrainerDashboard/frontend`, env `VITE_API_URL=https://<backend>.vercel.app`).
4. In the Unity app, open **SERVER CONFIG** and set the backend URL.

Step-by-step instructions, Atlas setup, Render alternative, and troubleshooting are in
[`TrainerDashboard/DEPLOYMENT.md`](TrainerDashboard/DEPLOYMENT.md).

---

## Content Source

AR item content is based on a domain survey grounded in the SIH 2022 problem statement **NC737** (Coal India Limited), covering the equipment and warning signs real miners rely on underground.

---

## Team

| Name | Roll No. |
|---|---|
| Krushnansh Sanjay Meher | 1252030009 |
| Harshvardhan Shivaji Dhere | 1252030014 |
| Atharv Dilip Rahate | 1252030026 |
| Bramha Vinayak Gulavani | 12520068 |

**Guide:** Prof. Kalyani Ghuge — Department of CSE (AIML), Vishwakarma Institute of Technology