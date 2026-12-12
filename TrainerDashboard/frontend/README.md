# Trainer Dashboard — Frontend

This is the React single-page application that trainers use to review CoalMineVR training
sessions. It talks to the Express API in `TrainerDashboard/` and renders KPI cards, score charts,
filters, a live session table, a session detail modal, and PDF report links.

For the backend and API, see [`../README.md`](../README.md). For the full project, see the root
[`README.md`](../../README.md).

---

## Tech stack

| Layer | Technology |
| :--- | :--- |
| Framework | React 19 |
| Build tool | Vite 8 |
| Styling | Tailwind CSS 4 (`@tailwindcss/vite`) |
| Charts | Recharts |
| HTTP | Axios |
| Icons | Lucide React |
| Linting | Oxlint |

---

## Directory structure

```text
frontend/
├── README.md
├── .env.example
├── .oxlintrc.json
├── index.html               # HTML entry point
├── package.json
├── vite.config.js           # Dev server proxy for /api and /health
└── src/
    ├── main.jsx             # React root
    ├── App.jsx              # Dashboard UI, fetching, filters, charts, table
    ├── index.css            # Tailwind imports, theme tokens, utilities
    └── components/
        └── SessionDetailModal.jsx
```

---

## Running locally

The dashboard needs the backend API (default `http://localhost:3000`).

```bash
cd TrainerDashboard/frontend
npm install
npm run dev
```

Open **http://localhost:5173**.

During development, `vite.config.js` proxies `/api` and `/health` to
`http://localhost:3000`, so no CORS setup is required.

### Pointing at a different backend

Create `TrainerDashboard/frontend/.env.local`:

```env
VITE_API_URL=http://localhost:3000
```

`VITE_API_URL` is baked in at build time, so restart the dev server or rebuild after changing it.
When the value is empty (or `/`), the app uses same-origin requests, which is how the
single-project Vercel deployment serves the dashboard and API from one URL.

---

## Scripts

| Command | Purpose |
| :--- | :--- |
| `npm run dev` | Start the Vite development server with HMR |
| `npm run build` | Build the production bundle into `dist/` |
| `npm run preview` | Preview the production build locally |
| `npm run lint` | Run Oxlint |

---

## What the dashboard shows

- **Header and controls** — CoalMineVR branding, API/offline badge, `LIVE SYNC` toggle (5-second
  polling), and manual refresh.
- **KPI cards** — total sessions, average percentage, pass rate for completed sessions, and the
  AR/VR split.
- **Charts** — a score timeline coloured by each session's pass result with the 75–80% pass band,
  and an AR vs VR donut.
- **Session table** — search by session ID, trainee, device, or scenario; filters for mode,
  scenario, and status (`All`, `Passed`, `Failed`, `Live`); columns for score, percentage, pass
  mark, duration, timestamp, and report actions.
- **Session detail modal** — full metadata, result summary, competency table, event timeline, and
  a PDF download button.

---

## Data source and fallback

- `fetchSessions()` calls `GET /api/sessions?limit=250`.
- If that route is unavailable, it falls back to the legacy `GET /api/dashboard/results`.
- If the backend is unreachable or the database has no sessions, the UI loads six realistic demo
  sessions and displays an offline banner. This keeps the interface usable for design review and
  demos without hiding that the data is not live.

The API base URL is resolved in `src/App.jsx`:

```js
const RAW_API_URL = import.meta.env.VITE_API_URL;
const API_BASE_URL =
  RAW_API_URL === undefined || RAW_API_URL === null
    ? 'http://localhost:3000'
    : RAW_API_URL; // '' or '/' means same-origin
```

---

## Styling

- `src/index.css` imports Tailwind v4 and defines the industrial theme tokens, scrollbars, hazard
  stripes, and glow utilities.
- Component styling lives inline in `App.jsx` and `SessionDetailModal.jsx` using Tailwind classes.
- The UI uses a dark telemetry palette with amber, cyan, green, and red status colours.

---

## Building for production

```bash
npm run build
```

The output is written to `dist/`. In the two-project Vercel layout, deploy this folder directly
with **Root Directory** `TrainerDashboard/frontend`, framework **Vite**, and
`VITE_API_URL=https://<backend>.vercel.app`.

For the single-project layout, run `npm run build` from `TrainerDashboard/` instead; that script
builds this app and copies `dist/` into `TrainerDashboard/public/`. See
[`../DEPLOYMENT.md`](../DEPLOYMENT.md) for both options.
