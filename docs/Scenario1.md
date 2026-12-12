# Scenario 01 — Roof Fall, Toxic Gas & Smoke-Maze Evacuation

Scenario 01 (`S01_ROOF_GAS_SMOKE`) is the first VR disaster drill in CoalMineVR. It places the
trainee at the start of a shift in an underground intake drift and walks them through a
DGMS-aligned emergency: a drummy roof is missed, the roof caves in, toxic gas and a blackout
follow, and the trainee must don a self-rescuer and escape through a zero-visibility smoke maze
to the shaft.

The entire scene — tunnel geometry, props, lighting, particles, audio, and UI — is generated
procedurally in C# at runtime. No external 3D models, textures, or audio clips are required.

| Item | Value |
| :--- | :--- |
| Scenario code | `S01_ROOF_GAS_SMOKE` |
| Unity scene | `Assets/Scenes/VRMode.unity` (build index 2) |
| Mode | VR |
| Competencies | 4 (`C1`–`C4`), 25 points each |
| Pass rule | Survived the drill **and** safety score ≥ 75% |
| Report | `GET /api/sessions/{sessionId}/report.pdf` |

---

## 1. Purpose

The drill trains and assesses four emergency skills:

1. **Acoustic strata sounding** — recognise a drummy/loose roof and support it before advancing.
2. **Cave-in reaction** — retreat under standing support instead of running into the fall zone.
3. **Self-rescuer deployment** — don the respirator before breathable air runs out.
4. **Escapeway wayfinding** — choose the intake airway (fresh air) over the return airway
   (toxic smoke) in zero visibility.

The design follows the escape and gas precautions in the Coal Mines Regulations (CMR 2017),
including CMR 104 (support of workings and strata testing) and CMR 123–124 (noxious and
inflammable gases). It is a training simulation, not a substitute for statutory mine rescue
training.

---

## 2. Related files

| File | Role |
| :--- | :--- |
| `Assets/Scenes/VRMode.unity` | Scene containing `MineSimulationManager`, the main camera, lighting, and the smoke-maze controller. |
| `Assets/Scripts/MineSimulationManager.cs` | Main Scenario 01 engine: procedural cave, props, state machine, HUD, decisions, scoring, certificate, audio, haptics, sync. |
| `Assets/Scripts/SmokeMazeController.cs` | Zero-visibility coal-dust maze, volumetric smoke layers, heartbeat vignette/audio, reflective escape boards, 45 s air reserve. |
| `Assets/Scripts/MainMenuController.cs` | Launches `VRMode` and chooses standard movement or AR-marker walking. |
| `Assets/Scripts/BackendSync.cs` | Creates the session, queues telemetry, and completes/abandons the session. |
| `Assets/ARImages/MineAnchorMarker.png` | Printed floor marker used by the optional AR-marker walk mode. |
| `Assets/Settings/MineAnchorMarkerLibrary.asset` | XR reference-image library for the marker. |

---

## 3. Runtime setup

- **Scene:** `VRMode` (build index 2).
- **Engine:** Unity 6 with URP; mobile target Android 10+ (API 29+), IL2CPP, ARM64.
- **Input:** Unity Input System only (touch, pointer, keyboard, gyroscope).
- **Orientation:** phone in landscape/portrait as configured by the device; the HUD responds to
  `Screen.safeArea`.
- **Zero-asset:** every mesh, material, texture, light, particle system, audio clip, and UI
  element is created in code and registered for cleanup in `OnDestroy()`.

---

## 4. Procedural environment

### 4.1 Cave shell (`CmvrCaveKit.Tunnel`)

The intake drift and the T-junction cross-cut are continuous vertex-displaced cave shells
rather than box walls:

- Multi-octave 3D noise displaces the shell surface.
- Coal-seam strata ledges, rubble-filled rib/floor corners, a wet drainage channel
  (smoothness ≈ 0.78), an arched fractured shale roof, and a coal end face.
- Normals and tangents are recalculated; ambient occlusion is baked into vertex colours.

### 4.2 Mine props and atmosphere

- Chamfered steel I-beam arches with fish-plate splices and crown wedges.
- Weld-mesh roof lagging, rock bolts with plates.
- Notched timber sets with wedges in the cross-cut.
- Swept rails on crushed-stone ballast with sleepers and fishplates.
- Corrugated vent duct with collars and straps.
- Flanged air/water mains with pressure gauges and isolation valves.
- Sagging armoured cable on porcelain insulators.
- Reflective distance boards at 10 m / 20 m / 30 m / 40 m.
- 2700 K tungsten bulkhead lamps with additive light cones and halos.
- A 5500 K helmet-mounted LED cap lamp that lags and sways (`Quaternion.Slerp`).
- Exponential-squared fog, tri-light ambient, floating coal-dust motes.

### 4.3 Materials

Every rock, coal, timber, steel, gravel, ballast, duct, and pipe material uses procedural
normal maps (`_BumpMap`, `_NORMALMAP`) and metallic/smoothness maps (`_MetallicGlossMap`).
All are generated in C#; no texture assets are shipped.

---

## 5. Controls

### Phone

| Action | Control |
| :--- | :--- |
| Move | Floating virtual joystick on the left half of the screen |
| Look | Drag on the right half of the screen; the gyroscope adds look on top |
| Interact | Tap the object, or press **INTERACT** when an object is in focus |
| Exit | Android **BACK** twice returns to `MainMenu` |

### Unity Editor

| Action | Control |
| :--- | :--- |
| Move | `WASD` / arrow keys |
| Look | `Q` / `E` or mouse drag |
| Interact | Click or `F` |
| Exit | `ESC` twice |
| Debug | Developer phase panel in the top-left (when enabled) |

### Optional AR-marker walk mode

The main menu can launch the scene with `PlayerPrefs["CMVR_UseMarker"] = 1`. In that mode an
`ARTrackedImageManager` is created at runtime and the whole mine environment is parented to the
printed `MineAnchorMarker.png` at true room scale. Physical walking moves the trainee through the
tunnel. If AR is unavailable (Editor, no ARCore, missing reference library, or camera permission
denied), the scene falls back cleanly to the standard joystick/gyro mode.

---

## 6. Five-phase drill flow

The state machine is `Phase { ShiftWalkIn, StrataFailure, ToxicGas, Wayfinding, Evacuation,
Debrief }`. `TotalDecisions = 4` and `PointsPerCheck = 25`.

### Phase 1 — Shift walk-in and strata sounding (`C1`)

- The trainee walks down the intake drift to a taped inspection barrier.
- A fractured roof slab is exposed above the roadway.
- The trainee sounds the roof with a rod and decides whether to **set temporary support and
  report** or **advance**.
- Advancing under the drummy roof is a near-miss and scores 0 for `C1`.
- Correct action: `Record(0, true, 25, "Identified drummy roof; set temporary support and reported.")`

### Phase 2 — Strata failure and cave-in (`C2`)

- Subterranean tremors shake the camera, grit and dust fall, and a large slab collapses.
- The trainee has a short reaction window (`caveInDecisionSeconds`, default 15 s) to retreat
  under standing arch support.
- Moving into the active fall zone is a failure and can end the drill.
- Correct action: `Record(1, true, 25, "Retreated under standing arch support during the fall.")`

### Phase 3 — Toxic gas, blackout and hypoxia sprint (`C3`)

- A ruptured strata releases methane (`CH4`) and carbon monoxide (`CO`).
- The main breaker trips, the lights go out, and an emergency klaxon sounds.
- A hypoxia countdown starts. `OxyTotal = max(oxygenSeconds, 60)` seconds, so the breathable-air
  window is never shorter than 60 seconds even if an old scene value is lower.
- The trainee must reach the refuge bay and **DON SELF-RESCUER** (or tap the green cache) before
  the countdown expires.
- Donning is a four-step sequence (open case, bite mouthpiece, nose clip, goggles).
- `C3` awards full 25 points when at least `respiratorFullCreditFraction` (default 0.5) of the air
  remains, and partial points down to 30% air. Donning below 30% is recorded as incorrect.
- After the mask is on, the cap lamp switches to a 15 m emergency beam and the blackout smoke
  maze begins.
- Running out of air before donning is fatal.

### Phase 4 — Zero-visibility smoke maze and T-junction (`C4`)

- `SmokeMazeController` builds four oversized procedural coal-dust layers with independent UV
  drift, rotation, and breathing.
- A warm cap-lamp hotspot and amber/crimson emergency strobes cut through the dust.
- A heartbeat envelope drives a vignette squeeze, synthesized heart thumps, and the HUD `HR`
  readout. It rises from about 60 bpm (full air) to about 140 bpm (empty).
- Retro-reflective 3D escape boards carry three green chevrons, a reflective frame, and a
  world-space distance readout (for example `3.5 m`).
- The trainee follows the amber lifeline to a T-junction and chooses:
  - **Intake airway** (fresh air, green chevrons and lifeline) → correct, `C4` awarded.
  - **Return airway / abandoned workings** (smoke, red glow) → fatal.
- The smoke-maze air reserve is `airReserveSeconds` (default 45 s). Running out is fatal.
- If the trainee reaches the shaft without an explicit `C4` record, the manager awards it.

### Phase 5 — Shaft evacuation and DGMS debrief

- The trainee reaches the hoisting-cage landing and rings the emergency shaft bell.
- The cage ascends (about 8 s) to the surface.
- The debrief certificate shows:
  - PASS / FAIL stamp (FAIL is marked `RETRAINING REQUIRED` or `FATALITY`).
  - Trainee ID, scenario title, session ID, date/time.
  - Escape time, decisions correct (out of 4), safety score, and remaining air.
  - `C1`–`C4` rows with `[PASS]` / `[FAIL]` badges and assessor notes.
  - A sync pill that opens the PDF report when tapped.
- `SyncResults()` writes local backups and calls `BackendSync` to complete the session.

---

## 7. Scoring and competencies

| Code | Competency | Awarded when | Points |
| :--- | :--- | :--- | :--- |
| `C1` | Acoustic Strata Sounding | Trainee identifies the drummy roof and sets temporary support / reports it | 25 |
| `C2` | Cave-In Retreat Reaction | Trainee retreats under standing support during the fall | 25 |
| `C3` | Self-Rescuer Deployment | Trainee dons the respirator with enough air remaining | 25 (partial possible) |
| `C4` | Escapeway Wayfinding | Trainee chooses the intake airway and reaches the shaft | 25 |

- **Safety score:** `SafetyPoints() / (25 × 4)`.
- **Pass:** `survived && safetyScore >= passPercent` (default `0.75`).
- **Fatal outcomes:** wrong airway, running out of air before the mask, or running out of smoke-maze
  air.
- **Correct decisions:** the number of competencies that are both completed and correct.

The 75% threshold means at least three full competencies, with `C3` able to contribute partial
credit.

---

## 8. HUD and presentation

- **Objective plate:** current task and safety instruction.
- **Oxygen group:** `BREATHABLE AIR — HYPOXIA COUNTDOWN`, numeric seconds, and a colour-coded bar.
- **Gas detector panel:** live `CH4`, `CO`, and `O2` readings.
- **Decision card:** scenario question with shuffled options and immediate feedback.
- **Smoke-maze HUD:** air reserve, heart rate, distance boards, and chevron guidance.
- **Critical-action pulse:** the **WEAR MASK** button breathes faster as air runs out.
- **Toasts:** queued status messages that do not overwrite each other.
- **Debrief certificate:** DGMS competency assessment layout with per-competency notes.

---

## 9. Audio and haptics

- Synthesized clips are generated at runtime (44.1 kHz) for ambience, alarms, heartbeats,
  respirator breathing, roof failure, equipment latch, correct/incorrect feedback, and the PASS
  chime.
- Android haptics use `android.os.VibrationEffect` waveforms with a `Handheld.Vibrate()`
  fallback. Patterns include tick, confirm, success, warning, failure, and impact.

---

## 10. Persistence and telemetry

When the drill ends, `MineSimulationManager` writes local backups:

- `CMVR_LastDecisions`
- `CMVR_LastSafetyPct`
- `CMVR_LastTime`
- `CMVR_LastSurvived`
- `CMVR_LastScenario = "S01_ROOF_GAS_SMOKE"`

It then calls `BackendSync.EndSession(...)` with:

- `score` and `totalAnswered`
- duration and `passMark` (`0.75`)
- `passed`
- the four competency rows (`C1`–`C4`) with points, correctness, and notes
- an outcome summary

Events logged during the drill include phase transitions, decisions, violations, quiz answers,
and the final result. If the trainee exits early, `BackendSync.AbandonSession(...)` marks the
session abandoned while keeping partial telemetry.

---

## 11. Inspector configuration

| Field | Default | Meaning |
| :--- | :--- | :--- |
| `traineeId` | `EMP-1042` | Fallback trainee ID; `PlayerPrefs["CMVR_TraineeId"]` overrides it. |
| `mainMenuSceneName` | `MainMenu` | Scene to return to. |
| `passPercent` | `0.75` | Minimum safety score to pass. |
| `walkSpeed` | `2.6` | Normal movement speed. |
| `hypoxiaWalkSpeed` | `1.8` | Reduced speed while gas is active and the mask is off. |
| `touchLookSensitivity` | `0.12` | Touch look sensitivity. |
| `mouseLookSensitivity` | `0.18` | Editor mouse look sensitivity. |
| `joystickRadius` | `120` | Virtual joystick radius in reference pixels. |
| `useGyro` | `true` | Adds gyroscope look on phones. |
| `gyroSensitivity` | `1.0` | Gyroscope multiplier. |
| `oxygenSeconds` | `60` | Gas-leak reaction window; floored at 60 s in code. |
| `decisionSeconds` | `30` | Standard decision timeout. |
| `caveInDecisionSeconds` | `15` | Cave-in reaction window. |
| `respiratorFullCreditFraction` | `0.5` | Air fraction required for full `C3` credit. |
| `shuffleOptions` | `true` | Shuffle quiz options. |
| `showDebugPanel` | `false` | Developer phase/debug panel. |
| `arMarkerLibrary` | — | Reference-image library for AR-marker mode. |
| `arMarkerTexture` | — | Optional runtime marker texture. |
| `arMarkerImageName` | `MineAnchorMarker` | Marker name inside the library. |
| `arMarkerWidthMeters` | `0.25` | Physical marker width. |
| `arMineScale` | `1` | Scale of the anchored mine. |
| `arWalkMultiplier` | `3` | Movement multiplier for marker walking. |

---

## 12. Testing the scenario

1. Open `Assets/Scenes/VRMode.unity` in Unity 6.
2. Press **Play** and use `WASD` + mouse. The developer panel can jump phases when enabled.
3. Walk to the sounding barrier, sound the roof, and choose the support action.
4. Retreat when the cave-in starts.
5. When the gas alarm fires, tap **WEAR MASK** before the countdown ends.
6. In the smoke maze, follow the green chevrons to the intake airway and reach the shaft.
7. Confirm the debrief shows four competency rows, a score, and a session ID.
8. With the backend running, open the session in the trainer dashboard and download the PDF.

---

## 13. Design notes

- The drill is **zero-asset** so it can be dropped onto an empty GameObject in an empty scene.
- Runtime-generated `Texture2D`, `Sprite`, `Material`, and `AudioClip` objects are tracked and
  destroyed in `OnDestroy()` to avoid leaks between scene loads.
- All on-screen text is plain ASCII so the default TextMesh Pro font renders consistently.
- The scene relies on URP Lit/Unlit and Sprites/Default shaders; adding the URP particle shaders
  enables the full glow and baked-AO look.
