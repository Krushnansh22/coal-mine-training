# CoalMineVR — Trainer Dashboard & Telemetry Backend Context

This document is a self-contained technical overview of the `TrainerDashboard` subsystem and its Unity client integration in the **CoalMineVR** project. It covers purpose, architecture, database schema, API contract, PDF reporting, dashboard UI, Unity session lifecycle, offline sync, and how to run everything.

---

## 1. Purpose

**TrainerDashboard** is the telemetry backend, MongoDB persistence layer, and web analytics dashboard for the **CoalMineVR** Unity VR/AR coal mine safety training simulator.

It enables safety trainers and supervisors to:
- Start and track a uniquely identified training session for every drill (`POST /api/sessions/start`).
- Receive batched telemetry events during the drill (phases, decisions, violations, quiz answers, AR scans).
- Persist final results, competency breakdowns, timing, and outcome summaries in MongoDB.
- Download a detailed per-session **PDF report** generated server-side with PDFKit.
- Browse and filter all historical sessions and inspect a full session detail modal in the dashboard.
- Keep working offline: the Unity client queues requests locally and replays them when the backend is reachable.
- Retain backwards compatibility with older APKs that only send a final score (`POST /api/sessions`).

---

## 2. Directory Structure

```text
TrainerDashboard/
├── .env                          # Local environment config (ignored by git)
├── .env.example                  # Example environment variables (PORT, MONGODB_URI)
├── .gitignore                    # Ignores node_modules/, .env, .vercel, logs
├── DEPLOYMENT.md                 # Atlas + Vercel deployment walkthrough
├── package.json                  # Backend dependencies & scripts (CommonJS)
├── package-lock.json
├── server.js                     # Express API server + Mongoose session model + routes
├── lib/
│   └── pdfReport.js              # PDFKit report builder (buildSessionReport)
└── frontend/
    ├── .env.example              # VITE_API_URL template for production builds
    ├── .oxlintrc.json            # Oxlint configuration
    ├── index.html                # HTML entry (dark mode, Google Fonts)
    ├── package.json              # Frontend dependencies & Vite scripts (ESM)
    ├── vite.config.js            # Vite config (port 5173, /api & /health proxy to localhost:3000)
    ├── public/                   # Static icons
    └── src/
        ├── main.jsx              # React 19 root mount
        ├── index.css             # Tailwind v4 @theme tokens, scrollbars, hazard stripes, glow utilities
        ├── App.jsx               # Dashboard UI, fetching, filters, charts, session table
        └── components/
            └── SessionDetailModal.jsx  # Full session detail modal + PDF download
```

---

## 3. Tech Stack

### Backend (`TrainerDashboard/`)
- **Runtime:** Node.js (CommonJS, `"type": "commonjs"`)
- **Framework:** Express `^5.3.0`
- **ODM / Database:** Mongoose `^9.11.4` + MongoDB
- **PDF:** PDFKit (`pdfkit`) — streamed directly to the HTTP response
- **Middleware:** `cors`, `express.json({ limit: '2mb' })`, custom request logger
- **Env Management:** `dotenv`

### Frontend (`TrainerDashboard/frontend/`)
- **Framework:** React `^19.3.1` + Vite `^8.3.4`
- **Styling:** Tailwind CSS `^4.3.3`
- **Charts:** Recharts (`ComposedChart`, `Bar`, `Line`, `PieChart`, `Pie`, `ReferenceLine`)
- **HTTP Client:** Axios `^1.20.0`
- **Icons:** Lucide React

---

## 4. End-to-End Architecture & Data Flow

```text
┌────────────────────────────────────────────┐
│ MainMenuController.cs                      │
│  - Trainee selects a scenario              │
│  - BackendSync.BeginSession(...)           │
│  - Session-ID splash shown for 3.5 s       │
└──────────────────┬─────────────────────────┘
                   │ async scene load
                   ▼
┌────────────────────────────────────────────┐
│ MineSimulationManager / BlastingSimulation │
│ Manager / ImageTargetHandler               │
│  - EnsureActiveSession(...)                │
│  - LogEvent(...) on phases/decisions       │
│  - EndSession(...) or AbandonSession(...)  │
└──────────────────┬─────────────────────────┘
                   │ BackendSync queue (JSONL)
                   ▼
┌────────────────────────────────────────────┐
│ Express API (server.js)                    │
│  POST /api/sessions/start                  │
│  POST /api/sessions/:id/events             │
│  POST /api/sessions/:id/complete|abandon   │
└──────────────────┬─────────────────────────┘
                   │ Mongoose
                   ▼
┌────────────────────────────────────────────┐
│ MongoDB sessions collection                │
│  - unique sessionId index                  │
│  - timestamp / trainee / scenario indexes  │
└──────────────────┬─────────────────────────┘
                   │ GET /api/sessions[...]
                   ▼
┌────────────────────────────────────────────┐
│ React Dashboard                            │
│  - table + filters + charts                │
│  - SessionDetailModal (events/competency)  │
│  - PDF link -> /report.pdf                 │
└────────────────────────────────────────────┘
```

---

## 5. Backend & Database (`server.js`)

### Environment Variables (`.env` / `.env.example`)
- `PORT`: Server port. Defaults to `3000`. Vercel sets this automatically.
- `MONGODB_URI`: MongoDB connection string. Defaults to `mongodb://127.0.0.1:27017/coalminevr`.
  On Atlas add `?retryWrites=true&w=majority&maxPoolSize=5` so serverless instances keep the pool small.
- `VITE_API_URL` (frontend): Optional direct backend URL. Defaults to `http://localhost:3000`.
  It is baked in at build time, so redeploy the dashboard after changing it.

The backend never exposes the MongoDB URI to Unity or the browser. Unity stores only the API base URL in
`PlayerPrefs` (`CMVR_BackendUrl`), and the dashboard receives `VITE_API_URL` from its build environment.

### Serverless Hosting (Vercel)
- Vercel auto-detects `server.js` as the Express entrypoint because it exports the app
  (`module.exports = app`), so every request is routed to Express without extra config files.
- `server.js` caches the Mongoose connection in `connectDb()` and awaits it in middleware, so warm
  invocations reuse one connection and failed attempts retry on the next request.
- `startServer()` only runs when `server.js` is executed directly, so local, Render, and Railway keep
  using `app.listen()` unchanged.
- `/health` stays reachable without the database middleware and warms the connection with a 5 s cap.
- PDF responses are buffered before sending to avoid truncated streams on serverless.
- Full deployment steps: [`DEPLOYMENT.md`](DEPLOYMENT.md).

### Database Schema (`Session` model)
Defined in `server.js` with `{ versionKey: false, timestamps: true }`.

| Field | Type | Notes |
| :--- | :--- | :--- |
| `sessionId` | `String` | Required, **unique index**; client-generated `CMVR-...` |
| `traineeId` | `String` | Required |
| `mode` | `String` | `enum: ['AR','VR']`, uppercase |
| `scenario` | `String` | e.g. `S01_ROOF_GAS_SMOKE`, `S02_BLASTING`, `AR_PPE_INSPECTION` |
| `scenarioTitle` | `String` | Human-readable title |
| `status` | `String` | `in_progress` / `completed` / `abandoned` |
| `score` | `Number` | Raw correct count |
| `totalAnswered` | `Number` | Total assessed items |
| `percentage` | `Number` | 0–100, stored by the server |
| `passMark` | `Number` | 0–1 (0.75 for S01/S02, 0.8 for AR) |
| `passed` | `Boolean` | Final pass/fail, stored per session |
| `startedAt` / `completedAt` | `Date` | Session timing |
| `durationSeconds` | `Number` | Active drill duration |
| `deviceModel` / `deviceOs` / `appVersion` / `controlMode` | `String` | Deployment metadata |
| `competencies[]` | Subdocument | `code`, `title`, `correct`, `points`, `maxPoints`, `note` |
| `events[]` | Subdocument | `eventId`, `at`, `elapsedSeconds`, `phase`, `type`, `severity`, `title`, `detail`, `points` |
| `outcomeSummary` | `String` | Assessor/debrief summary |
| `errorCount` | `Number` | Procedure violations / incorrect actions |
| `legacy` | `Boolean` | True for score-only old-client submissions |
| `timestamp` | `Date` | Kept for compatibility + sorted indexes |

Indexes: `sessionId` (unique), `timestamp: -1`, `{ traineeId, timestamp }`, `{ scenario, timestamp }`, `{ status, timestamp }`.

### API Endpoints

1. **`GET /health`** — service status, Mongoose connection state, uptime, timestamp.
2. **`POST /api/sessions/start`** — creates or reuses an `in_progress` session (idempotent by `sessionId`). Requires `traineeId`; accepts `sessionId`, `mode`, `scenario`, `scenarioTitle`, `passMark`, device metadata, `startedAt`.
3. **`POST /api/sessions/:sessionId/events`** — accepts `{ events: [...] }` (or a bare array), appends deduplicated events by `eventId`, creates a stub if start has not arrived yet. Hard cap: 1000 stored events per session, 200 per request.
4. **`POST /api/sessions/:sessionId/complete`** — upserts the final result: score, totals, percentage, `passMark`, `passed`, duration, competencies, remaining events, outcome summary, `errorCount`. Idempotent and safe to replay.
5. **`POST /api/sessions/:sessionId/abandon`** — marks the session `abandoned`, keeps partial telemetry, forces `passed = false`.
6. **`GET /api/sessions`** — paginated list. Query: `page`, `limit` (max 200), `traineeId`, `mode`, `scenario`, `status`, `from`, `to`, `search`. Response: `{ success, count, total, page, limit, pages, data }`.
7. **`GET /api/sessions/:sessionId`** — full session detail; also accepts a Mongo `_id`.
8. **`GET /api/sessions/:sessionId/report.pdf`** — streams the PDFKit report with `Content-Disposition: attachment`.
9. **`POST /api/sessions`** — **legacy** score-only ingestion for older APKs. Assigns a `LEGACY-...` session ID when none is supplied and sets `legacy: true`.
10. **`GET /api/dashboard/results`** — **legacy** newest-first flat array (up to 1000) used by older dashboard builds.

### Lifecycle
- `startServer()` connects to MongoDB, then listens on `PORT`; exits with code `1` if the connection fails.
- `SIGINT` closes the Mongoose connection cleanly.

### PDF Report (`lib/pdfReport.js`)
`buildSessionReport(session, stream)` renders:
- Header and DGMS disclaimer.
- Session-ID badge with PASS / FAIL / ABANDONED outcome.
- Trainee/deployment metadata grid.
- Timing and result summary (score, percentage, pass mark, status).
- Competency breakdown table.
- Event timeline with elapsed timestamps and severity.
- Footer with page numbers on every buffered page.

Text is kept ASCII-safe (no `Ω`) so PDFKit's standard fonts render consistently.

---

## 6. Frontend Dashboard (`frontend/src/`)

### API Connection & Offline Fallback
- `API_BASE_URL` is `import.meta.env.VITE_API_URL || 'http://localhost:3000'`.
- `vite.config.js` proxies `/api` and `/health` to `http://localhost:3000` for local dev.
- `fetchSessions()` calls `GET /api/sessions?limit=250`; if that route is unavailable it falls back to the legacy `GET /api/dashboard/results`.
- If the backend is unreachable or the database is empty, the UI loads `DEMO_SESSIONS` (six realistic, fully populated AR/VR records) and displays an offline banner.

### Dashboard Features
1. **Header & Controls** — branding, API/offline badge, `LIVE SYNC` 5 s polling toggle, manual refresh.
2. **KPI Cards** — total sessions, average percentage, pass rate across completed sessions, VR/AR hardware split.
3. **Charts** — score timeline coloured by each session's actual pass result with the 75–80% scenario pass band marked; AR vs VR donut.
4. **Session Table** — search by session ID / trainee / device / scenario; filters for Mode, Scenario, and Status (`All` / `Passed` / `Failed` / `Live`).
   - Columns: Session ID (+ device), Trainee, Scenario, Mode, Score + percentage bar, Status + per-session pass mark, Duration, Timestamp, Report actions.
   - Rows are clickable and open the detail modal.
5. **`SessionDetailModal.jsx`** — fetches `GET /api/sessions/:id`, then shows:
   - Full metadata (trainee, mode, start time, duration, device, status).
   - Result summary (score, percentage, pass mark, outcome).
   - Competency table with PASS/FAIL and assessor notes.
   - Scrollable event timeline with severity chips.
   - A prominent **PDF REPORT** download button.

---

## 7. Unity Client Integration (`Assets/Scripts/`)

### `BackendSync.cs` — offline-first session recorder
- Singleton (`Instance`, `DontDestroyOnLoad`); `EnsureInstance()` creates one in any scene (ARMode/BlastingMode can launch directly).
- **Session lifecycle:**
  - `BeginSession(scenario, mode, title, controlMode)` generates `CMVR-<S01|S02|AR>-<yyyyMMdd-HHmmss>-<4hex>`.
  - `EnsureActiveSession(...)` reuses the menu-started session or starts a fresh one.
  - `LogEvent(phase, type, title, detail, severity, points)` batches events.
  - `EndSession(score, total, duration, passMark, passed, competencies, outcome, errors)`.
  - `AbandonSession(reason, score, total, duration)`.
- **Persistence:** every request is appended to `offline_queue.jsonl` before sending; `session_audit.jsonl` records start/event/complete/abandon; `offline_scores.json` keeps completed payloads. Queue entries store `{ method, path, body }`; legacy raw score lines are migrated to `POST /api/sessions`.
- **Replay:** flushes on `Awake`, on a 25 s tick, on app pause/quit, after each session, and via `TriggerManualSync()`. Event batches are capped by `eventBatchSize` (default 8).
- **Backwards compatibility:** `SaveAndSyncScore(int,int)` and `SaveAndSyncScore(int,int,string)` still exist and route through the new lifecycle.
- **Reports:** `GetReportUrl([sessionId])` returns the backend PDF URL for the active/last completed session.

### `MainMenuController.cs`
- Calls `BackendSync.EnsureInstance()` at startup and pushes the trainee ID.
- `LoadScene()` maps the target scene to a scenario code, calls `BeginSession(..., forceNew: true)`, and starts `LoadRoutine`.
- `LoadRoutine` displays a **session splash card** with the scenario title, trainee, and session ID for **3.5 seconds** while the scene streams in (`allowSceneActivation = false`), then continues loading.

### Scenario instrumentations
- **`MineSimulationManager.cs` (S01)** — logs phase transitions, decisions, and competency results; `EndSession` sends the four competency rows and outcome; the debrief shows the session ID and the telemetry pill opens the PDF report; BACK exits record an abandoned session.
- **`BlastingSimulationManager.cs` (S02)** — logs phase transitions, procedure violations, competencies, and quiz answers; the certificate sync pill shows the recorded session and opens the PDF report; MENU/BACK exits abandon the session.
- **`ImageTargetHandler.cs` (AR)** — logs target acquisition, hologram calibration, and quiz answers; the completion panel shows a PDF report button; save/back completion builds six AR competency rows and ends the session.

---

## 8. Running Locally

1. **Start MongoDB** on `127.0.0.1:27017` (or set `MONGODB_URI` to Atlas). Docker example:
   ```bash
   docker run -d --rm --name cmvr-mongo -p 27017:27017 mongo:7
   ```
2. **Backend:**
   ```bash
   cd TrainerDashboard
   cp .env.example .env   # optional; paste an Atlas URI here
   npm install
   npm start        # or: npm run dev
   ```
3. **Dashboard:**
   ```bash
   cd TrainerDashboard/frontend
   npm install
   npm run dev
   ```
4. Open `http://localhost:5173`. API docs: `http://localhost:3000/health`.

### Deploying to Vercel (free tier)

1. Create an Atlas M0 cluster, a read/write user, and allow `0.0.0.0/0`.
2. Vercel → New Project → Root Directory `TrainerDashboard` → env `MONGODB_URI`.
3. Vercel → New Project → Root Directory `TrainerDashboard/frontend` → env
   `VITE_API_URL=https://<backend>.vercel.app`.
4. Point Unity's **SERVER CONFIG** at the backend URL.

No build command is required for the API; Vercel auto-detects the Express app exported by `server.js`. See
[`DEPLOYMENT.md`](DEPLOYMENT.md) for the full walkthrough, Render alternative, and troubleshooting.

### Quick API smoke test
```bash
curl -X POST http://localhost:3000/api/sessions/start \
  -H 'Content-Type: application/json' \
  -d '{"sessionId":"CMVR-S01-20261211-143205-A7F3","traineeId":"EMP-1042","mode":"VR","scenario":"S01_ROOF_GAS_SMOKE","passMark":0.75}'

curl -X POST http://localhost:3000/api/sessions/CMVR-S01-20261211-143205-A7F3/complete \
  -H 'Content-Type: application/json' \
  -d '{"score":3,"totalAnswered":4,"passMark":0.75,"outcomeSummary":"Evacuated successfully."}'

curl -o report.pdf http://localhost:3000/api/sessions/CMVR-S01-20261211-143205-A7F3/report.pdf
```

---

## 9. Operational Notes & Future Work

- **Pass marks are per session.** Scenario 01/02 use 75%, AR uses 80%; the backend stores the submitted `passMark` and `passed`, and the dashboard reads them instead of assuming a global 70%.
- **Idempotent replay.** `sessionId` is unique; start is `findOneAndUpdate`-upsert, events dedupe by `eventId`, and complete/abandon upsert, so queued payloads can be resent safely after a network outage.
- **Event volume.** `events[]` is capped at 1000 per session and 200 per request. For longer drills, prefer summary events over per-frame logging.
- **Security.** No authentication is implemented; restrict CORS and add an API key before exposing the backend outside a trusted training deployment. On Atlas, use a dedicated least-privilege user and never commit `.env`.
- **Production serving.** The backend does not serve `frontend/dist`; the SPA is deployed separately. Vercel auto-detects `server.js` as the Express app; Render/Railway can run `npm start` directly. See `DEPLOYMENT.md`.
- **Data management.** No delete/reset or CSV export endpoints yet; archive or rotate the `sessions` collection periodically.
