# TrainerDashboard — Telemetry Backend & Trainer Console

`TrainerDashboard/` is the server-side half of CoalMineVR. It receives session telemetry from the
Android app, stores it in MongoDB, exposes a REST API, generates PDF reports, and serves the React
dashboard used by trainers and supervisors.

For the full project overview, see the root [`README.md`](../README.md). For deep technical
detail, see [`../context.md`](../context.md).

---

## What it does

- Creates and tracks a uniquely identified session for every drill.
- Accepts batched telemetry events during a drill.
- Persists final scores, competency rows, timing, device metadata, and outcome summaries.
- Generates a detailed per-session PDF report with PDFKit.
- Serves a filterable session list and full session detail to the dashboard.
- Keeps backwards compatibility with older APKs that submit only a final score.
- Supports an offline-first Unity client that queues requests and replays them later.

---

## Directory structure

```text
TrainerDashboard/
├── README.md                 # This file
├── DEPLOYMENT.md             # MongoDB Atlas + Vercel + Render guide
├── .env.example              # Environment template
├── .gitignore
├── package.json              # Backend scripts and dependencies
├── server.js                 # Express API, Mongoose model, session routes
├── lib/
│   └── pdfReport.js          # PDFKit report builder
├── scripts/
│   └── build-frontend.js     # Builds frontend/dist and copies it to public/
└── frontend/                 # React + Vite dashboard
    ├── README.md
    ├── .env.example
    ├── index.html
    ├── package.json
    ├── vite.config.js
    └── src/
        ├── main.jsx
        ├── App.jsx
        ├── index.css
        └── components/
            └── SessionDetailModal.jsx
```

---

## Tech stack

| Layer | Technology |
| :--- | :--- |
| Runtime | Node.js 22 (CommonJS) |
| API | Express 5 |
| Database | MongoDB via Mongoose 9 |
| PDF | PDFKit |
| Middleware | `cors`, `express.json({ limit: '2mb' })`, request logger |
| Config | `dotenv` |
| Frontend | React 19, Vite 8, Tailwind CSS 4, Recharts, Axios, Lucide |

---

## Running the dashboard

### Prerequisites

- Node.js 22 and npm.
- MongoDB running locally on `127.0.0.1:27017`, or a MongoDB Atlas connection string.

### 1. Configure the backend

```bash
cd TrainerDashboard
cp .env.example .env          # Windows PowerShell: Copy-Item .env.example .env
```

Edit `.env`:

```env
PORT=3000
MONGODB_URI=mongodb://127.0.0.1:27017/coalminevr
```

For Atlas:

```env
MONGODB_URI=mongodb+srv://<user>:<password>@cluster0.xxxxx.mongodb.net/coalminevr?retryWrites=true&w=majority&maxPoolSize=5
```

### 2. Install and start the backend

```bash
npm install
npm run dev        # http://localhost:3000 (auto-reload)
# or
npm start          # http://localhost:3000
```

Verify:

```bash
curl http://localhost:3000/health
```

### 3. Install and start the dashboard frontend

Open a second terminal:

```bash
cd TrainerDashboard/frontend
npm install
npm run dev        # http://localhost:5173
```

The Vite dev server proxies `/api` and `/health` to `http://localhost:3000`.

### 4. Single-server option

```bash
cd TrainerDashboard
npm run build      # builds the frontend and copies it into public/
npm start          # dashboard + API on http://localhost:3000
```

### MongoDB without a local install

```bash
docker run -d --rm --name cmvr-mongo -p 27017:27017 mongo:7
```

---

## Environment variables

| Variable | Default | Notes |
| :--- | :--- | :--- |
| `PORT` | `3000` | Vercel sets this automatically |
| `MONGODB_URI` | `mongodb://127.0.0.1:27017/coalminevr` | Never expose this to the client |
| `VITE_API_URL` | `http://localhost:3000` | Frontend build-time variable |

The Unity app stores only the API base URL in `PlayerPrefs["CMVR_BackendUrl"]`. The MongoDB URI
stays on the server.

---

## API overview

| Method | Path | Purpose |
| :--- | :--- | :--- |
| `GET` | `/health` | Service status, database state, uptime |
| `POST` | `/api/sessions/start` | Create or reuse an `in_progress` session |
| `POST` | `/api/sessions/:sessionId/events` | Append a deduplicated event batch |
| `POST` | `/api/sessions/:sessionId/complete` | Upsert the final result and competencies |
| `POST` | `/api/sessions/:sessionId/abandon` | Mark an early exit |
| `GET` | `/api/sessions` | Paginated, filterable session list |
| `GET` | `/api/sessions/:sessionId` | Full session detail |
| `GET` | `/api/sessions/:sessionId/report.pdf` | Download the PDF report |
| `POST` | `/api/sessions` | Legacy score-only ingestion |
| `GET` | `/api/dashboard/results` | Legacy flat results array |

`GET /api/sessions` accepts `page`, `limit` (max 200), `traineeId`, `mode`, `scenario`, `status`,
`from`, `to`, and `search`.

### Quick smoke test

```bash
curl -X POST http://localhost:3000/api/sessions/start \
  -H "Content-Type: application/json" \
  -d '{"sessionId":"CMVR-S01-20261211-143205-A7F3","traineeId":"EMP-1042","mode":"VR","scenario":"S01_ROOF_GAS_SMOKE","passMark":0.75}'

curl -X POST http://localhost:3000/api/sessions/CMVR-S01-20261211-143205-A7F3/complete \
  -H "Content-Type: application/json" \
  -d '{"score":3,"totalAnswered":4,"passMark":0.75,"outcomeSummary":"Evacuated successfully."}'

curl -o report.pdf \
  http://localhost:3000/api/sessions/CMVR-S01-20261211-143205-A7F3/report.pdf
```

---

## Database model

The `sessions` collection stores:

- **Identity:** `sessionId` (unique), `traineeId`, `mode`, `scenario`, `scenarioTitle`.
- **Status:** `status` (`in_progress`, `completed`, `abandoned`), `passed`, `legacy`.
- **Result:** `score`, `totalAnswered`, `percentage`, `passMark`, `errorCount`,
  `outcomeSummary`.
- **Timing:** `startedAt`, `completedAt`, `durationSeconds`, `timestamp`.
- **Deployment:** `deviceModel`, `deviceOs`, `appVersion`, `controlMode`.
- **Assessment:** `competencies[]` and `events[]`.

Indexes cover `sessionId` (unique), `timestamp`, `{ traineeId, timestamp }`,
`{ scenario, timestamp }`, and `{ status, timestamp }`.

---

## Dashboard behaviour

- `API_BASE_URL` comes from `VITE_API_URL` and defaults to `http://localhost:3000`.
- The frontend calls `GET /api/sessions?limit=250` and falls back to the legacy
  `GET /api/dashboard/results`.
- If the backend is unreachable or the database is empty, the UI shows six demo sessions with an
  offline banner.
- **Live sync** polls every 5 seconds; manual refresh is always available.
- The session detail modal loads the full record and links to the PDF report.
- Pass marks are per session, so Scenario 01/02 (75%) and the legacy AR score path (70%) are
  displayed correctly.

---

## Scripts

| Command | Purpose |
| :--- | :--- |
| `npm start` | Start the API |
| `npm run dev` | Start the API with `node --watch` |
| `npm run build` | Build the frontend and copy it into `public/` |

Frontend scripts are documented in [`frontend/README.md`](frontend/README.md).

---

## Deployment

The backend is ready for Vercel's zero-configuration Express support:

- `server.js` exports the app with `module.exports = app`.
- `startServer()` listens only when the file is run directly, so Render/Railway still work.
- `connectDb()` caches the Mongoose connection between warm serverless invocations.
- `/health` stays reachable when the database is down.
- PDF responses are buffered before sending.

Step-by-step instructions for MongoDB Atlas, Vercel (single- and two-project layouts), the Render
alternative, and troubleshooting are in [`DEPLOYMENT.md`](DEPLOYMENT.md).

---

## Operational notes

- No authentication is implemented. Restrict CORS and add an API key before exposing the backend
  outside a trusted training deployment.
- Keep `maxPoolSize` small (for example 5) on Atlas M0.
- Events are capped at 1000 per session and 200 per request.
- There is no delete/reset or CSV export endpoint yet; archive or rotate sessions periodically.
