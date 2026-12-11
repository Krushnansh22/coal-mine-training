# Scenario 02 — Controlled Blasting & Misfire Protocol

Scenario 02 (`S02_BLASTING`) trains underground coal-mine operators in safe shotfiring procedure
and post-blast misfire handling aligned with Directorate General of Mines Safety (DGMS)
requirements. It is a five-phase drill covering circuit testing, sentry clearance, warning,
detonation, and the statutory misfire cool-down.

The entire 3D world, UI, textures, sprites, audio, and haptics are generated at runtime in C#.
No external 3D models, textures, or audio files are required.

| Item | Value |
| :--- | :--- |
| Scenario code | `S02_BLASTING` |
| Unity scene | `Assets/Scenes/BlastingMode.unity` (build index 3) |
| Mode | VR |
| Competencies | 8 (`B1`–`B8`), 1 point each |
| Pass rule | 6 / 8 = 75% |
| Report | `GET /api/sessions/{sessionId}/report.pdf` |

---

## 1. Overview and purpose

The drill assesses whether the trainee can:

1. Verify blast-circuit continuity with a galvanometer.
2. Clear the danger zone and sound the warning siren.
3. Complete pre-firing checks and fire from a shelter.
4. Follow the misfire procedure: disconnect, short-circuit, wait, and inspect.
5. Avoid procedure violations throughout the sequence.

The scenario is designed for portrait mobile use, with drag-to-look and tap-to-interact controls.
Telemetry is saved locally first and synced to the trainer dashboard when the backend is
reachable.

---

## 2. Related files

| File | Role |
| :--- | :--- |
| `Assets/Scenes/BlastingMode.unity` | Scene containing `BlastingManager` (`BlastingSimulationManager`), `Main Camera`, and a `Directional Light` disabled at runtime. |
| `Assets/Scripts/BlastingSimulationManager.cs` | Scenario engine: world builder, phase state machine, quizzes, HUD, certificate, audio, haptics, and sync. |
| `Assets/Scripts/MainMenuController.cs` | Launches `BlastingMode` and manages shared `PlayerPrefs` (`CMVR_TraineeId`, `CMVR_BackendUrl`). |
| `Assets/Scripts/BackendSync.cs` | Persistent singleton that stores offline logs/queues and posts session results. |

---

## 3. Inspector configuration

### Session

| Field | Default | Meaning |
| :--- | :--- | :--- |
| `traineeName` | `OPERATOR` | Neutral role label printed on the debrief certificate. |
| `traineeId` | `EMP-1042` | Fallback ID; at `Start()` it reads `PlayerPrefs["CMVR_TraineeId"]`. |
| `mainMenuSceneName` | `MainMenu` | Scene to return to. |
| `scenarioCode` | `S02_BLASTING` | Written to `PlayerPrefs["CMVR_LastScenario"]` and passed to `BackendSync`. |

### Blasting parameters

| Field | Default | Meaning |
| :--- | :--- | :--- |
| `circuitResistance` | `4.2 Ω` | Target resistance the galvanometer settles on. |
| `okMinOhm` | `2 Ω` | Lower end of the approved continuity band. |
| `okMaxOhm` | `8 Ω` | Upper end of the approved continuity band. |
| `resistanceJitter` | `0.15 Ω` | Peak needle/readout jitter before settling. |
| `cooldownSeconds` | `20 s` | Accelerated statutory waiting period after a misfire. |
| `passPercent` | `0.75` | Minimum pass threshold (75%, i.e. 6 / 8 points). |

### Controls

| Field | Default | Meaning |
| :--- | :--- | :--- |
| `lookSensitivity` | `0.12` | Drag-to-look sensitivity, scaled by `1080 / Screen.width`. |
| `forcePortrait` | `true` | Locks `Screen.orientation = ScreenOrientation.Portrait` on start. |
| `enableHaptics` | `true` | Enables Android `VibrationEffect` waveform haptics. |

---

## 4. Procedural 3D environment (`BuildWorld`)

All geometry is built under a `BlastingWorld` root using Unity primitive meshes (`Cube`,
`Cylinder`, `Sphere`) and procedural Perlin-noise coal/floor textures (`NoiseTex`).

### 4.1 Mine tunnel shell (`z = -14` to `16`)

- `Floor`, `WallL`, `WallR`, `Roof`, `BackWall`, and `Face` (coal face at `z = 15.9`).
- 34 randomized rock lumps on the ribs.
- Timber sets (`Leg` + `Cap`) every 4 m.
- Steel rails (`RailL`, `RailR`), wooden ties.
- Four overhead lamps with point lights (`range = 12`, `intensity = 3`).
- Exponential-squared fog (`density = 0.028`, thickened to `0.07` during detonation) and flat
  ambient lighting `(0.13, 0.12, 0.11)`.

### 4.2 Coal face and misfire marker (`BuildFace`)

- A 3×3 grid of drill holes on the face at `z = 15.38`.
- Orange leg wires converge into a central trunk cable running back to the shelter at `z = -10.8`.
- A `MisfireMarker` placed on hole #3 at `(1.2, 1.6, 15.3)`, hidden until after detonation.

### 4.3 Galvanometer (`BuildGalvanometer` at `(0.9, 0.95, 8)`)

- Steel stand, green meter body, illuminated dial with a green tolerance arc (2–8 Ω).
- The dial maps resistance through `OhmToAngle` (`0 Ω = +50°` to `12 Ω = -50°`).
- Animated `NeedlePivot`.

### 4.4 Sentry posts and warning siren (`BuildPostsAndSiren`)

- Three sentry poles/flags (`A`, `B`, `C`) at `(-1.7, 0, -1)`, `(1.7, 0, 1.5)`, and
  `(-1.7, 0, 4)`. Red flags turn green when cleared.
- `SirenHorn` mounted on `SirenBracket` at `(1.75, 2.2, 0.5)`.
- All use oversized invisible `TapPad` box colliders (`pad = 0.8`) for reliable mobile tapping.

### 4.5 Firing shelter and exploder (`BuildShelter` at `z = -11.8`)

- Steel roof, yellow posts, timber bench, `Exploder` box, green `ShelterSign`.
- `KeySocket` plus animated `FiringKey`.
- `HandlePivot` plus `Handle` lever.
- Orange `Terminals` (`wiresObj`).

### 4.6 Blast dust (`BlastDust`)

- A non-looping `ParticleSystem` at `(0, 1.6, 14.5)` emitting 160 soft radial dust particles on
  detonation.

---

## 5. Five-phase drill flow (`Phase` state machine)

### Phase 1 — `CircuitCheck`: circuit continuity

- **Camera:** `(0, 1.65, 3.5)`, facing the galvanometer and coal face.
- **Action:** tap the glowing **Galvanometer** (`OnGalvTapped`).
- **Behaviour:** `CircuitTest()` plays `cBuzz` and `Haptic.Probe`, sweeps the needle from 12 Ω to
  `circuitResistance` over 1.8 s, then applies damped Perlin-noise jitter (±0.15 Ω) for 1.4 s
  before settling.
- **Grading:** awards `L_CIRCUIT` if `circuitResistance` is within `[okMinOhm, okMaxOhm]`
  (2–8 Ω).
- **Quiz (`L_FAULT`):** *Circuit Tolerance* (or *Circuit Fault* if configured outside 2–8 Ω).
  Confirms that continuity proves the circuit is intact, but the danger zone must still be
  cleared before connecting the exploder.

### Phase 2 — `SirenClearance`: sentry clearance and warning siren

- **Camera:** smoothly lerps to `(0, 1.65, -3)`.
- **Action 1:** tap all three glowing **Sentry Posts A, B, C** (`OnPostTapped`). Each turns
  green, plays `cOk` and `Haptic.Clear`, and flashes. Clearing all three awards `L_CLEAR`.
- **Action 2:** tap the **Warning Siren** (`OnSirenTapped`). Plays looping `cSiren` and
  `Haptic.Alarm` with a pulsing red screen flash for 3.5 s.
  - **Violation:** tapping the siren before all three posts are clear triggers `Violation()`.
- **Quiz (`L_RADIUS`):** *Danger Radius (300 m)* — confirms personnel may re-enter only after the
  blast, the all-clear, and a post-blast inspection.

### Phase 3 — `Detonation`: arming and firing from shelter

- **Camera:** moves to `(0, 1.62, -8.6)` and rotates `baseYawGoal = 180°` to face the shelter.
- **Action 1:** tap **KeySocket** (`OnKeyTapped`) to insert the firing key (`KeyRoutine`, plays
  `cClick` and `Haptic.KeyTurn`).
- **Quiz (`L_PREFIRE`):** *Pre-Firing Check* — confirms all persons are clear, sentries have
  reported, and the warning was given before firing.
- **Action 2:** tap the **Firing Handle** (`OnHandleTapped`).
- **Behaviour (`Detonation`):**
  1. A `3 - 2 - 1` countdown (0.9 s each) with `cTick` and `Haptic.Tick`.
  2. The handle rotates 55°.
  3. Synchronized white/amber flash, `cBoom`, `Haptic.Detonation`, camera Perlin shake (0.5),
     160 dust particles, lamp flicker (`Flicker()`), and thickened fog (0.07).
  4. **Misfire trigger:** red alarm flash (`cBad` + `Haptic.Alarm`), the `MisfireMarker` is
     activated on charge #3, and the state moves to `Phase.Misfire`.

### Phase 4 — `Misfire`: lockdown, cooling period, and inspection

- **Action 1:** tap **Terminals** (`OnWiresTapped`) to disconnect and short-circuit the lead-in
  wires (`shorted = true`, awards `L_SHORT`, plays `cOk` and `Haptic.Clamp`).
- **Waiting period:** starts `cooling = true` for `cooldownSeconds` (20 s), showing the cooldown
  progress bar (`WAITING PERIOD MM:SS`).
  - **Violation:** tapping the misfired hole before short-circuiting or before the cooldown ends
    triggers `Violation()`.
- **Action 2:** once cool-down completes (`cooled = true`), the camera moves to
  `(0, 1.65, 8.5)` facing the coal face. Tap the red glowing **MisfireMarker**
  (`OnFaceTapped`).
- **Quiz (`L_MISFIRE`):** *Misfired Hole* — rejects drilling into or pulling wires from a misfired
  charge; requires the approved misfire procedure under supervision.

### Phase 5 — `Debrief`: DGMS competency certificate

- Awards `L_DISC` if `violations == 0`.
- Moves to `Phase.Debrief` and opens the **DGMS Competency Assessment Certificate** (`ShowCert()`).

---

## 6. Scoring and competency ledger (8 points)

Each ledger item is worth 1 point (`Score()` sums `pts` out of 8). Passing requires
`pct >= 0.75` (6 / 8 = 75%).

| Index | Code | Competency | Awarded when |
| :--- | :--- | :--- | :--- |
| 0 | `B1` | Circuit continuity tested | Galvanometer settles inside 2–8 Ω |
| 1 | `B2` | Fault / tolerance decision | Phase 1 quiz answered correctly |
| 2 | `B3` | Danger zone cleared (3 sentry posts) | All three sentry posts tapped |
| 3 | `B4` | Danger radius and warning siren | Phase 2 quiz answered correctly |
| 4 | `B5` | Pre-firing safety confirmation | Phase 3 quiz answered correctly |
| 5 | `B6` | Wires short-circuited after misfire | Exploder terminals tapped in Phase 4 |
| 6 | `B7` | Misfire approach decision | Phase 4 quiz answered correctly |
| 7 | `B8` | No procedure violations | `violations == 0` at completion |

---

## 7. HUD, decision cards, and certificate UI

- **Canvas:** `BlastingHUD` (`ScreenSpaceOverlay`, `sortingOrder = 100`, 1080×1920 reference
  resolution), with safe-area inset handling via `ApplySafeArea()`.
- **Industrial palette:** graphite `#0D0F12`, bevel `#2A313D`, amber `#FCC721`, telemetry cyan
  `#38BDF8`, verified green `#2ED573`, hazard red `#EB4D4B`, procedural hazard stripes
  (`StripeTex`), and corner rivets.
- **Top bar:** phase title, `SCENARIO 02 | BLASTING & MISFIRE | TRAINEE <ID>`, elapsed `MM:SS`
  timer, and live `SCORE X / 8`.
- **Objective plate:** breathing amber outline (`UpdateObjectiveGlow`) that flares whenever
  `SetObjective()` is called.
- **Blast console:** live telemetry for `CIRCUIT`, `AREA`, `SIREN`, `EXPLODER`, `MISFIRE`, and
  `ERRORS`.
- **Menu button and back key:** double-tap within 2 s to return to `MainMenu`.
- **Crosshair and raycast hint:** shows an interaction prompt when looking at a `Hot` collider.
- **Cooldown bar and toasts:** animated fade-in/out status banners.
- **Decision card (`BuildCard`):** modal with three shuffled options (`cardMap` Fisher-Yates),
  immediate `CORRECT` / `INCORRECT` feedback plus an explanation (`why`), and a `CONTINUE`
  button.
- **Certificate (`BuildCert`):** tilted `PASS` / `FAIL` stamp, trainee/scenario/score/time/errors
  summary, `B1`–`B8` badge list, `SyncPill` status LED, `RETRY DRILL`, and `RETURN TO DISPATCH`.

---

## 8. Input, audio, haptics, and memory hygiene

- **Input (`HandleInput`):** Unity Input System (`Pointer.current`). Dragging beyond 20 px
  (`sqrMagnitude > 400`) rotates `lookYaw` (`[-80°, 80°]`) and `lookPitch` (`[-40°, 40°]`).
  Releasing without dragging raycasts `Tap(pos)` up to 40 m against `hots`.
- **Button spring (`PressFx`):** all UI buttons scale to 0.96× on pointer down and spring back in
  `UpdatePressFx`.
- **Procedural audio (`BuildAudio`, 22050 Hz):** synthesizes `click`, `ok`, `bad`, `tick`, `buzz`,
  `siren`, and `boom` (low-pass filtered noise plus a decaying 48 Hz sub-bass sine).
- **Android haptics (`Buzz`):** uses `android.os.VibrationEffect.createWaveform` on API 26+ (and
  `vibrate(long[], int)` below API 26) for ten patterns: `Tick`, `Probe`, `Clear`, `KeyTurn`,
  `Detonation`, `Clamp`, `Invalid`, `Alarm`, `Success`, and `Failure`, falling back to
  `Handheld.Vibrate()`.
- **Memory hygiene:** every runtime `Texture2D`, `Sprite`, `Material`, and `AudioClip` is
  registered via `Track()` / `TrackSprite()` into `runtimeAssets` and destroyed in `OnDestroy()`.

---

## 9. Persistence and backend sync

### 9.1 Local `PlayerPrefs` backup (`SyncResult`)

- `CMVR_Blasting_Score`
- `CMVR_Blasting_Max`
- `CMVR_Blasting_Pct`
- `CMVR_Blasting_Pass`
- `CMVR_Blasting_Time`
- `CMVR_Blasting_TraineeId`
- `CMVR_LastScenario = "S02_BLASTING"`

### 9.2 Reflection call to `BackendSync`

- Locates `BackendSync.Instance` via reflection so `BlastingSimulationManager.cs` compiles even
  if `BackendSync` is absent.
- Sets string fields/properties (`traineeId`, `scenario`, `mode`) when present.
- Prefers the 3-argument `SaveAndSyncScore(int, int, string)` overload (passing `scenarioCode`)
  and falls back to `SaveAndSyncScore(int, int)`.

### 9.3 `BackendSync.cs` handling

- Reads `CMVR_TraineeId` (default `EMP-1042`) and `CMVR_BackendUrl` (default
  `https://coal-mine-training.vercel.app`).
- Normalizes `mode` to `AR` or `VR`. In `BlastingMode`, `SaveAndSyncScore(sc, total,
  "S02_BLASTING")` resolves to `VR`.
- Appends JSON to `offline_scores.json` and `offline_queue.jsonl`, then flushes the queue with a
  `UnityWebRequest` POST to `/api/sessions`.

---

## 10. Testing the scenario

1. Open `Assets/Scenes/BlastingMode.unity` in Unity 6.
2. Press **Play** and use mouse drag to look and click to interact.
3. Tap the galvanometer and answer the circuit-tolerance quiz.
4. Clear sentry posts A, B, and C, then sound the siren and answer the danger-radius quiz.
5. Insert the firing key, answer the pre-firing quiz, and pull the firing handle.
6. After the misfire, tap the terminals to short-circuit the wires, wait 20 s, inspect the
   misfired hole, and answer the misfire quiz.
7. Confirm the certificate shows 8 competency badges, a score out of 8, and a sync status.
8. With the backend running, open the session in the trainer dashboard and download the PDF.

---

## 11. Safety and compliance notes

This is a training simulation. It follows DGMS/CMR blast-safety concepts (circuit testing,
danger-zone clearance, sentry posts, warning signals, and misfire waiting periods), but it does
not replace statutory shotfiring training, site-specific procedures, or supervised blasting.

Relevant references:

- CMR 160–175: explosives handling, danger zones, sentry clearance, and misfire waiting periods.
- DGMS circulars on safe blasting practice and misfire investigation.
