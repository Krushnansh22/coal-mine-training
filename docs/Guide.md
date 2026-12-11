# Documentation Index

This folder holds the detailed references for the two simulated VR drills. For setup and a project
overview, start at the root [`README.md`](../README.md). For architecture, data flow, API, and
configuration, read [`context.md`](../context.md).

| Document | Audience | Contents |
| :--- | :--- | :--- |
| [Root README](../README.md) | Everyone | What the project is, how to run the app and dashboard, feature list, deployment links |
| [Technical context](../context.md) | Developers | Full architecture, Unity scenes and scripts, telemetry layer, backend, database schema, API, configuration, roadmap |
| [Scenario 01](scenario1.md) | Developers, trainers | Roof fall, toxic gas, self-rescuer, smoke-maze evacuation; phases, scoring, controls, configuration |
| [Scenario 02](scenario2.md) | Developers, trainers | Controlled blasting and misfire protocol; phases, scoring ledger, HUD, audio/haptics, sync |
| [Dashboard guide](../TrainerDashboard/README.md) | Developers, operators | Backend API, MongoDB model, run commands, dashboard behaviour, deployment |
| [Frontend guide](../TrainerDashboard/frontend/README.md) | Frontend developers | React structure, scripts, environment variables, proxy, styling, fallback behaviour |
| [Deployment guide](../TrainerDashboard/DEPLOYMENT.md) | Operators | MongoDB Atlas, Vercel single/two-project layouts, Render, troubleshooting |

## Suggested reading order

1. **New to the project** — root `README.md`, then `context.md` sections 1–4.
2. **Working on a scenario** — `context.md` sections 5–8, then the matching scenario README.
3. **Working on telemetry or the dashboard** — `context.md` sections 9–12, then the dashboard and
   frontend guides.
4. **Deploying** — `TrainerDashboard/DEPLOYMENT.md`.
