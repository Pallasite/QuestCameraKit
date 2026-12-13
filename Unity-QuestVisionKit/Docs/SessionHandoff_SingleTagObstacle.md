# Session Handoff — SingleTagObstacle branch

Self-contained handoff for any machine / fresh Claude session. Written 2026-07-02.
This is the portable copy of the session handoff (the original lived in a
machine-local plan file on the primary dev machine).

Project: Unity 6 (`6000.3.11f1`) Quest 3 MR gait experiment (UW-Madison
kinesiology). Goal metric: the virtual obstacle holds **stable, bounded error**
over a 45-90 min session (not a hard <1 cm guarantee).

---

## UPDATE 2026-12-12 — Stable-release pass: tidy, crash recovery, pre-flight

Written from a cloud session with **no Unity Editor and no headset**. Read the
verification paragraph before trusting any of it.

**What changed**

- **Tidy (no behavior change).** `TrialLoopActivator` (obsolete, in no scene
  or prefab) is deleted; `CLAUDE.md` now names the shipping scene and this
  branch; stale notes in `SingleTagObstacleScene_Setup.md` and the
  `RemoteConsoleServer` comments are corrected (the console is ON in both
  experiment scenes, with no password, on all network interfaces - the old
  comment said otherwise).
- **Crash recovery** - `SessionResumeManager` + `SessionCheckpoint` (+
  `SessionResumeRules`, `TrialListFingerprint`). A small bookmark file,
  `persistentDataPath/session_checkpoint.txt`, is rewritten whenever the phase
  or trial changes once trials have started, and on app pause. On the next
  launch, if the participant ID and trial list match, it is under 3 h old and
  the session had not completed, the Setup/Ready panel offers to continue;
  the operator accepts with **HOLD X in Ready**. Accepting goes through
  `SessionFlowController.SeekToTrial` (the trial picker's path) and
  `RestoreCounters`. **Placement is never restored** - the operator places
  fresh every launch (anchor-persistence resume was rejected on 2026-08-04 and
  stays rejected).
- **Pre-flight list** - `PreflightMonitor` + `PreflightEvaluator`. Ten checks
  (trial list, participant, data recording, headset battery, controllers, free
  storage, sessions on headset, display rate, cameras, build), sampled once a
  second in Setup/Ready only, one summary line on the panel and the full list
  in the diagnostics view. **Advisory - it never blocks Start.** What it said
  is logged once when trials start.
- **Trial-list origin.** `TrialLoader` now records whether the list is a
  pushed file or the built-in template (including the template *copy* an
  earlier launch left on the device, which used to log as `source=runtime`).
- **Data contract** - five new `session_event` subtypes and `fingerprint=` on
  `trial_csv`; both analyst docs updated in the same commits. Schema stays v1.

**How it is wired - no scene edits.** Both new components create themselves
after scene load (`[RuntimeInitializeOnLoadMethod(AfterSceneLoad)]`) and only
when the scene has a `SessionFlowController`, so the Scratch and Lifted scenes
get them identically and the older scenes are untouched. To switch either off
without a code change there is currently no toggle - delete the bootstrap
method or revert the commit.

**Verification - what was and was not done**

- Done: the decision logic (resume rules, checkpoint read/write, fingerprint,
  pre-flight thresholds) is pure C# with no Unity types and has an off-device
  test runner: `cd Tests/OffDevice && dotnet run` (64 checks, all passing; it
  caught one real bug in date parsing).
- Done: the changed and new scripts type-check against Unity 2021.3 reference
  assemblies with hand-written stand-ins for the Meta SDK and TextMeshPro.
- **NOT done: compiled in the real Unity 6 project. NOT done: run on a
  headset.** First job on a machine with Unity: open the project, confirm a
  clean compile, then run sections **6a and 6b of `DeviceTestScript.md`**.
  Do not hand a build with these changes to the operator before that.
- The new `.meta` files were written by hand (GUID only); Unity will fill in
  the rest on first import - commit whatever it rewrites.

**Decisions from the lab (2026-12-13)**

- A red pre-flight item stays a warning for the pilot; it does not block Start.
- The web console stays as it is (on, reachable over the same network and
  over USB) - decided 2026-12-13: ease of connecting matters more here.
- The tag filter stays empty on purpose - decided 2026-12-13: any tag is
  accepted, the lab may print a new one at will.

**Added 2026-12-13 - old-session clean-up no longer deletes walk data.**
The dev-side logger used to delete all but the newest 50 session folders at
every launch, real sessions included. It now goes through
`QuestBuild.SessionRetention`: beyond the newest 50, a folder is deleted only
if its experiment CSV has no `walk_event` row; anything unreadable is kept.
The work runs off the main thread, and a small cache
(`persistentDataPath/session_keep_index.txt`) avoids re-reading kept folders.
Covered by the off-device tests; **not run on a headset** - section 6c of
`DeviceTestScript.md`. Until a build with this change is on the headset, the
old behavior is still live there: copy sessions off first.

**Added 2026-12-13 - archive.** The seven upstream demo samples
(`Samples/1` to `7`), the four Triangle scenes, the three early AprilTag test
scenes, `_Recovery`, the root-level analysis files and the root ZXing folder
moved to `Archive/` at the repository root (outside `Assets`, so Unity no
longer imports or compiles them). `Archive/README.md` lists everything and how
to restore it. The build-scene list now holds only the two experiment scenes.
A static scan found nothing left in the project that refers to the archived
files; **the project has not been opened in Unity since**, so the first open
will re-import and is the real test. If Unity reports a missing script or
asset on the Scratch or Lifted scene, move the named folder back and say so.
The `analysis_2026-05-21/` folder mentioned further down is now
`Archive/analysis/analysis_2026-05-21/`.

**Pilot baseline.** The newest headset build on the main PC is
`QVK-SoloTag_0.1.0_2026-08-18_1609_b81712a-dirty_dev.apk` (development build,
made from `b81712a` plus unsaved changes). Those changes were committed later
as `2175c80`, so `2175c80` is the closest saved version to what the pilot
runs. Unconfirmed until a session's `session.json` from the headset is read;
no git tag exists for it yet.

The wider review (what is fragile, what is dead weight, proposed order of
refactor steps) lives outside the repo in the project's architecture review
document.

---

## UPDATE 2026-08-18 — Display rate is now app-owned (default 72 Hz)

Field observation: capping the headset to 72 Hz felt markedly smoother than the
90 Hz the app was requesting, where the frame rate visibly wobbled in the 80-90
range. The operator was doing this in the **headset's own system settings** — an
out-of-band step that nothing recorded, so the effective refresh rate of past
sessions is unknown.

`XRDisplayConfigurator` on the `Display Config` root object is now the operator
panel for this. Key points:

- **Default is 72 Hz**, as an Inspector dropdown (`DisplayHz` enum) rather than
  a free float that silently no-ops on an unsupported value. The reason is
  frame *budget*, not frame count: 13.9 ms per frame instead of 11.1 ms, ~25%
  more headroom for a renderer that is main-thread-bound in AprilTag detection
  bursts. A steady 72 beats an intermittent 90 for a walking participant.
- **Do NOT set refresh rate in headset system settings any more.** That path is
  invisible to the data and now fights the app's request.
- **Re-asserted on HMD mount and on observed drift** (capped, so it never
  ping-pongs with the OS). Previously it applied once in `Start()`, so a
  mid-session doff/don could silently revert the rate for the rest of the run.
- **Web console → "Display Hz"** cycles 72→80→90→120 on device for A/B testing
  without a rebuild; `[ContextMenu]` entries do the same in the Editor.
- Two gotchas found and fixed in the same pass, both worth remembering:
  - `ovrp_SetSystemDisplayFrequency` is **fire-and-forget** — OVRPlugin discards
    the result and the change lands asynchronously via `DisplayRefreshRateChanged`.
    The old same-frame readback meant `applied=` in the CSV could record the old
    value on a *successful* request. The confirm is now deferred ~0.25 s.
  - The project runs the **OpenXR loader** (`com.unity.xr.oculus` isn't even
    installed — `Assets/XR/Settings/OculusSettings.asset` is a dead leftover, so
    its contradictory `TargetQuest3: 0` flags are harmless). On that path the
    deprecated `OVRPlugin.cpuLevel`/`gpuLevel` ints call a legacy entry point
    that **does nothing** — the CPU/GPU levels every scene serialized have been
    inert. Now on `suggestedCpuPerfLevel`/`suggestedGpuPerfLevel`, with
    `XrPerformanceSettingsFeature Android` enabled in `OpenXRPackageSettings`
    (it was off, which would have kept them inert anyway).
  - Note the modern API's sustained ceiling **is** `SustainedHigh`, which is
    also the SDK default. `Boost` exists but is a short-burst level the runtime
    may throttle, so there is no "crank it to max" setting that is safe to hold
    for a 45-90 min session.
- The two non-build scenes (`- Lifted`, `Triangle Constellation …`) still carry
  the orphaned `targetDisplayHz: 90` key. Unity ignores it and they fall to the
  72 Hz default — deliberate, the enum's 0 ordinal is 72 for exactly this reason.

---

## UPDATE 2026-07-14 — Field-test fix pass (user feedback, 10 items)

First real field test (grad-student experimenter) surfaced 10 issues; all
diagnosed and fixed this pass. Full diagnosis + decisions live in the commits;
headlines:

- **Perturbation axis (the big one):** obstacle perturbed vertically — up
  toward the eyes or DOWN through the floor, where env-depth occlusion
  swallowed it whole (that was the "obstacle disappears when stepping over").
  Cause: perturb axis = local +Z inheriting the raw tag rotation + a
  world-Z-vs-local-forward sign bug. Fixed: `SingleTagSolver` yaw-flattens
  (convention: **tag flat on floor, printed top = walking direction**; wall
  tag = face normal), `DefaultObstacleBehavior.Move` projects horizontal and
  signs toward/away on the same axis.
- **Two-color obstacle:** commit b4410c2 had repointed `No Occlusion Lit
  Green.mat` at the occluding shadergraph (different `_Base_Color`) — so the
  1 m OcclusionSwapper flip changed color AND occlusion was permanently on.
  Fixed: far mat is a same-color twin with `_EnvironmentDepthBias=1`
  (bias≥1 fully defeats the depth test per Meta's cginc — no shadergraph
  edit needed); near mat bias 0.06 so the floor stops eating the bottom
  edge. New `OcclusionPhasePolicy`: non-occluding during Setup/Ready
  (placement legibility), distance swap during walks.
- **Frame judder (54-59 fps @40 Hz scanning, worse with extra tags in
  view):** new `ScanProfilePolicy` — Setup/Ready = quality (full-res
  sampleFactor 1, 20 Hz); trials = minimal (8 Hz, sampleFactor 2, plus a
  **last-seen-tag distance gate**: scanner idles beyond tagSize×15 (~2.6 m),
  DYNAMIC with tag size). `targetTagIds` whitelist on both scanners drops
  non-experiment tags before triangulation (empty by default — set it once
  the lab tag ID is known). Marker cubes now hide after placement
  (`MarkerDisplayMode.DuringPlacementSetup`). Off-main-thread detection is
  the next lever if a locked 72 fps still isn't reached.
- **Trial navigation:** `SessionFlowController.NextTrial()/PreviousTrial()`
  (clearance-guarded like redo, `trial_skip` logged); web console Prev/Next
  buttons; new chord R-grip+R-index = next trial. Redo was never
  once-limited — the clearance guard just read as dead; it now holds a
  longer HUD message and pulses on re-arm.
- **Web console ON by default** in both scenes (port 8787; `adb forward
  tcp:8787 tcp:8787`); serves trial #/phase live + occlusion & scan-profile
  A/B toggles for the device pass.
- **Presets now A/B/C** (Deferred / SmoothedLive "glides back" / RawLive
  diagnostic) so R-grip+Start actually cycles.
- **Setup gate tooltips** (`ITagPlacementSolver.GateStatus` → HUD: "Too far —
  step within 1.0 m (now 1.6 m)", "Moving too fast", "Capturing 6/10") and
  **bigger HUD text** (diagnostics 13→20pt).
- CSV template gained a `#` comment header documenting the 5 columns (the
  tester had columns 2/3 swapped in their mental model); OperatorQuickstart
  covers tag mounting, CSV, web console, redo semantics, session files.

**Editor-verified:** compile clean; Move()/FlattenToYaw unit-driven via MCP
Roslyn (flat/tilted/yawed tag, both player sides). **Device pass still
needed**, checklist in the plan: perturb horizontal both mountings, single
green + no step-over vanish, locked-72 fps A/B via cycleScanProfile, web
next/prev under clearance guard, gate tooltips, HUD legibility, A/B/C cycle.

---

## UPDATE 2026-07-06 — UX pass complete (autonomous run)

The experimenter-experience pass shipped on top of everything below. Headlines:

- **`SessionFlowController`** (`Assets/_Scripts/Experiment/`) — phase machine
  Setup→Ready→Running→Paused→Complete; owns trial-loop arming exclusively
  (**`TrialLoopActivator` is [Obsolete] and removed from both scenes** — its
  arm-on-placement behavior was a hazard). Explicit Start-trials hold; redo is
  pause-safe and clearance-guarded; sequence-complete gated to Running/Paused
  (1-based trial CSVs can no longer brick boot).
- **`ExperimenterSessionControls` rewritten** — phase-gated **hold-to-confirm**
  (0.9 s, chord grouping, escalating haptics, HUD progress). Bindings in
  `Docs/OperatorQuickstart.md` (written for the grad-student operator).
- **`SessionHUD`** (multi-zone, in the reworked
  `PipelineStatusHUD (SingleTag).prefab`, both scenes) — status bar / per-phase
  guidance with live capture progress / transients / toggleable diagnostics;
  lazy-follow; hides during Running (participant wears the headset). Replaces
  the old HUD that showed dead constellation instructions.
- **Ghost preview** — translucent palette-cyan obstacle at the tag-proposed
  pose during the place-hold (`Assets/Materials/GhostPreview.mat`).
- **Palette** — `ExperimentPalette`: cyan=good / magenta=bad everywhere
  (HUD, wireframe gradients). Wireframe now hides during walks
  (`DuringPlacementSetup` mode) unless diagnostics are on.
- **Logging** — new session-flow events + fixes, see `SessionLoggerSchema.md`
  changelog (still schema v1, additive): `phase_change`, `config_change`
  (A/B attribution), `trial_redo`, `application_pause/resume` (with forced
  flush — the missing-session_end fix), `participant_source`,
  `stale_proposal` rejections. **Fixed a latent walk-end row race** that could
  stamp end rows with the next trial's index and ~0 duration.
- **Presets** — `ObstaclePlacementController.presets` ships `[A:
  Single/Deferred/Anchored]`; add more in the Inspector for A/B sessions.
- **participant.txt** — adb-push next to trial_conditions.csv to set the
  participant ID per session (falls back to the Inspector value).

**Editor-verified end-to-end in playmode** (synthetic tag injection + rig-root
walking): placement → Ready → StartTrials → trigger → perturb → auto-reset →
deferred correction (exact magnitude) → advance; pause/redo stay disarmed; CSV
row ordering asserted. **Still needs the device pass**: hold ergonomics +
haptic feel, real-tag placement + ghost quality, Scratch passthrough, anchor
behavior under real SLAM, HUD legibility/lazy-follow comfort. Known-benign:
`PassthroughCameraAccess` NREs in editor playmode (no camera hardware).

---

## Where things stand

**Branch `SingleTagObstacle`** (off `ControllerCorrections`) — a deliberate
scale-back from the constellation/controller-correction "secret sauce" to a
simple single/double-AprilTag placement flow. All work below is committed in
`437868f` and pushed to origin.

### What was built (all compile clean; verified over the live Unity MCP)

1. **Placement system** — `Assets/_Scripts/Placement/`:
   - `PlacementEnums.cs` — `TrackingVariant` (Anchored/WorldRoot),
     `VisualUpdatePolicy` (Deferred/SmoothedLive/RawLive),
     `TagSolverMode` (SingleTag/TwoTagLine/Constellation),
     `PlacementTrigger` (Manual/AutoOnFirstStable).
   - `ITagPlacementSolver` + `SingleTagSolver` (distance+stability gated),
     `TwoTagLineSolver` (obstacle at the midpoint of two tags, perpendicular
     yaw), `ConstellationSolver` (stub for later).
   - `ObstaclePlacementController` — builds the runtime chain
     `ObstacleAnchorRoot (OVRSpatialAnchor if Anchored) -> TagOffset ->
     FinesseOffset -> Obstacle`; Manual "place now" default; runtime
     cycle/set methods + events for every config axis (web-bridge-ready).
2. **Control layer** — `Assets/_Scripts/Experiment/`:
   - `ExperimenterSessionControls.cs` — in-headset chords that only call public
     APIs. **Current bindings (2026-07-14; the original list here was stale):**
     HOLD L index = Place, HOLD R-grip + L index = Recapture, HOLD both index =
     Start trials, HOLD R index = Redo, HOLD R-grip + R index = Next trial,
     HOLD R-grip + Start = Cycle preset, PRESS Start = Pause/Resume, PRESS
     R-stick = diagnostics, PRESS R-grip + Y = Cycle rot solver (2026-08-03;
     Y chosen because it is bound to nothing project-wide — survives a
     ConstellationDriftCorrector returning and reclaiming R-grip+A/B).
     Finesse owns sticks/grips/A/B. Previous-trial is web-console only.
     **Trial picker (2026-08-18):** PRESS R-grip + X opens/closes an exclusive
     picker in Ready/Paused; L stick X = +/-1 trial, L stick Y = +/-5 (both
     gap-correct, clamped, never wrapping); HOLD X commits via
     `SessionFlowController.SeekToTrial(int)`. Commit is X and NOT the R index
     trigger because that is Redo while Paused and the picker's likeliest exit
     (Resume) blanks the HUD — a stale-mode hold would fire a real redo
     unnoticed. While open it claims the L stick from ObstacleFinesseController
     (`InputSuppressed`) and only releases once the stick re-centres, because
     QuestControllerInput's fire/rearm latch is shared across subscribers.
     Any phase change closes the picker with the refusal buzz.
   - `TrialLoopActivator.cs` — **arms the trial loop. Nothing else in the
     project ever set IsArmed/AutoReset/TrialSequenceActive — that is why walks
     never completed in past field sessions.** Also Pause()/Resume().
   - `TrialSequencer.RedoCurrentTrial()`, `ObstacleController.ResetForRedo()`
     (reset + re-arm WITHOUT firing OnObstacleReset — no correction from a
     fouled walk, no advance), `SetManualTarget()` hooks on ObstacleController
     and ObstacleFinesseController.
3. **Two scenes** (both wired identically: `Root Obstacle.prefab`,
   placementMode=Manual, policy=Deferred, solver=SingleTag id=-1, variant=Anchored,
   rotationSolver=KabschRescaledRadial — aligned 2026-07-29, see the
   rotation-solver pass section below):
   - `Assets/_Scenes/Single Tag Obstacle - Lifted.unity` — clone of the
     constellation scene; `April Tags Logic and Managers` **enabled** (it was
     disabled — the root cause of zero tag detections in the field);
     `ConstellationDriftCorrector` + the 6 controller-correction objects
     stripped (kept `SessionLogger`); dangling refs cleared; placement +
     control layer added and wired.
   - `Assets/_Scenes/Single Tag Obstacle - Scratch.unity` — from scratch:
     canonical `OVRCameraRig.prefab`, fresh `OVRPassthroughLayer`, OVRManager
     passthrough=true / FloorLevel; detection + HUD instantiated from two new
     prefabs (`Assets/_Prefabs/AprilTagDetection (SingleTag).prefab`,
     `PipelineStatusHUD (SingleTag).prefab` — extracted from the working lifted
     scene); experiment/logging/placement stack built fresh.
4. **Docs kept in sync (repo rule #1):**
   `Assets/_Scripts/Logging/SessionLoggerSchema.md` (added `apriltag_single` /
   `apriltag_pair` sources + the observe/applied convention; still schema v1),
   `Assets/_Scripts/Logging/SingleTagObstacleHandoff.md` (CSV analysis guide),
   `Docs/SingleTagObstacleScene_Setup.md` (scene wiring guide).

### Correction model (the key design)

The obstacle stays visually world/anchor-locked during a walk. Tag detections
during the approach are **measurement only**. In the default **Deferred**
policy the held correction is applied on `ObstacleController.OnObstacleReset`
(= participant has passed). SmoothedLive/RawLive move it live (for A/B).
Logging: `state_snapshot` mode=observe (tag-proposed pose) vs mode=applied
(actual locked pose); `correction_event` per Deferred apply;
`session_event subtype=obstacle_placed` on placement.

### Rotation-solver pass (UPDATE 2026-07-29)

The stereo scanner's five pose-solver modes (`StereoAprilTagScanner.RotationSolver`:
NaiveCross / Kabsch / KabschRescaledRadial / KabschTemplateFit / StereoPnP) got a
correctness + tooling pass. Do not confuse this "rotation solver" with the
placement `TagSolverMode` (SingleTag/TwoTagLine/Constellation) — the HUD/console
label the new one **"Rot solver"** everywhere.

- **Default aligned to `KabschRescaledRadial`** across the detection prefab and
  both scenes (they had silently diverged: Lifted=NaiveCross, prefab=Kabsch,
  Scratch=KabschRescaledRadial). Rationale: the placement flow flattens tag
  rotation to yaw-only (`SingleTagSolver.FlattenToYaw`), and RescaledRadial's
  rotation is mathematically identical to Kabsch — the radial rescale is a pure
  POSITION correction that pins the stereo depth bias using the known tag size.
  StereoPnP stays reachable at runtime as the theoretical-boundary probe.
- **ONE tag-size knob.** `StereoAprilTagScanner.tagSizeMeters` on
  `AprilTagDetection (SingleTag).prefab` is the single editor-set source of
  truth. (Originally set 0.171 m believed caliper-verified — **corrected to
  0.092 m on 2026-08-03**: 171 mm was the OUTER printed extent; the AprilTag
  measurement zone is the INTERIOR border square. See fix pass 3 below.)
  The wireframe visualizer auto-syncs via its `sizeSource` GetComponent; the
  mono `AprilTagScanner` on the same GameObject is disabled. Stale serialized
  wireframe fallbacks (0.097) were cleaned to match.
- **Bug fixes** (StereoAprilTagScanner): the comparison CSV's `residual_m` was
  identically 0 and `size_m` exactly the configured size for KabschTemplateFit
  and StereoPnP (residual computed after the corners were rebuilt from the
  fitted pose); `solverUsed` claimed the Inspector mode even when size-aware
  modes had degraded to Kabsch (tag size unset; calibration path). Both fixed;
  `size_m` is now the raw pre-mutation triangulated edge length for all modes.
- **Runtime cycling**: web-console action `cycleRotationSolver` (+ "Rot solver"
  button and status row `rotSolver`/`tagSizeM`), HUD diagnostics line, and a
  `config_change` session event (`rot_solver=..;tag_size_m=..;reason=boot|
  set_rot_solver`) at boot and on each cycle as the analyst join key.
- **`AprilTagSolverComparisonLogger` wired into the detection prefab** (it
  previously existed in no scene), enabled by default — rows only while tags
  are detected. Purpose is INTERNAL validation of the solver choice, not a
  primary study measure. Schema + per-mode caveats: "AprilTag solver
  comparison" section of `Assets/_Scripts/Logging/LogAnalysisHandoff.md`.
- The Scratch scene's prefab override `rotationSolver=2` is now redundant with
  the prefab default (value also 2) — left in place to avoid touching WIP; if
  you later change the prefab default, remember Scratch pins its own value.

### Field-test fix pass 2 (UPDATE 2026-08-03)

First device test of the Scratch scene (2026-07/08) reported four issues; all
root-caused and fixed. The university network blocks adb-forward/localhost, so
the web console is unusable in the lab — the R-grip+Y chord (above) is the
console-free path to solver cycling.

- **Occlusion was inert in Scratch** — the scene had no `EnvironmentDepthManager`,
  and Meta's occlusion subgraph silently renders FULLY VISIBLE (occlusion = 1.0)
  when nothing enables the global `SOFT_/HARD_OCCLUSION` keyword. The material
  swap ran and "succeeded" invisibly. Fixed: `[BuildingBlock] Occlusion
  Dependencies` + `EnvironmentDepthManager` (SoftOcclusion, parity with Lifted)
  added to Scratch, and `OcclusionSwapper` now logs a WARNING at Start when the
  depth manager is missing/None so this can never fail silently again.
  **Fallback knob**: soft occlusion has standing GPU cost — if 90 fps doesn't
  hold, set `_occlusionShadersMode = 1` (HardOcclusion; harder edges, cheaper).
- **FOLLOW-UP (same day): obstacle fully invisible after placement** once the
  depth manager went live. Root cause: the "never occlude" twin
  (`No Occlusion Lit Green.mat`) used the OCCLUSION shadergraph with
  `_EnvironmentDepthBias = 1` — a trick that zeroes the fragment's depth.
  Under HARD occlusion that reads "always in front" (why the trick was
  believed); under SOFT occlusion the shader divides by that zero
  (`EnvironmentOcclusion.cginc` L56) → NaN alpha → the obstacle (and the
  placement ghost, which bakes the same material) renders INVISIBLE
  everywhere. **The bias=1 "fully defeats the depth test" claim from the
  2026-07-14 pass is FALSE under SoftOcclusion — do not resurrect it.**
  Fixed properly: the twin is retargeted to `Meta/Lit` (the same
  occlusion-free shader `No Occlusion Lit Purple.mat` already uses), keeping
  the same green. No depth-bias values are manipulated anywhere now; the
  occluding material keeps its stock 0.06. A material with no environment-
  depth code path is structurally immune regardless of occlusion mode.
- **90→60-70 fps near the obstacle during trials** — the scan distance gate
  opens at ~2.57 m and each 8 Hz scan ran BOTH eyes' native AprilTag detection
  + grayscale conversion synchronously on the main thread in one frame, plus
  ~2.5-3.3 MB of fresh allocations per scan. Fixed: detection now runs on a
  background thread (`Task.Run`, QR-scanner pattern), GPU readback goes into
  persistent reusable buffers (`RequestIntoNativeArray`), and the native
  detector thread pool is clamped to 3 (was: full JobWorkerCount × 2 detectors,
  oversubscribing cores against Unity's render jobs). The monocular
  `AprilTagScanner` (disabled everywhere) still has the old allocating readback
  if ever re-enabled.
- **Wireframe visible during trials** — prefab `displayMode` was
  `DuringCalibrationOnly` which falls through to always-draw when no corrector
  exists; now `DuringPlacementSetup` (hidden once placed; `ForceVisible` via
  diagnostics still overrides). Also ticked GPU instancing on the wireframe
  material (speculative).
- **Per-eye wireframe mismatch** — render stack audited and provably
  stereo-safe (stock URP/Unlit, full stereo macros, SPI, world-space mesh,
  single camera); the symptom matches tag-pose DEPTH error + latency, which
  rendering can't fix. Diagnostic for next session below. Mitigations if
  confirmed: caliper-check the print vs `tagSizeMeters`, judge from closer;
  KabschRescaledRadial already pins depth via the tag-size prior.
- Solver-comparison CSV flush cadence raised (flushEvery 30 → 120) to reduce
  main-thread I/O hitches; boot/cycle `config_change` events unchanged.

### Fix pass 3 (UPDATE 2026-08-03, same day): tag-size convention + marker mis-spawn

Third device test: occlusion confirmed working; two new symptoms, both fixed:

- **Obstacle placed >1 m BELOW the tag.** Root cause: `tagSizeMeters = 0.171`
  was the tag's OUTER printed extent, but for **tagStandard41h12 the AprilTag
  size parameter is the INTERIOR black square border** (this family puts data
  bits OUTSIDE the border) — the lab print's interior square is **92 mm**.
  The size-aware solvers convert configured/measured (171/92 ≈ 1.86×) into a
  pure RANGE error along the steep downward sightline → ~1 m under the floor.
  The same depth error was almost certainly the earlier "per-eye wireframe
  mismatch" report. Fixed: `tagSizeMeters = 0.092` everywhere (prefab stereo +
  mono + wireframe fallback, Lifted inline stack); scanner tooltip documents
  the convention; **new tag-size mismatch guard** in
  `ObstaclePlacementController` (HUD warning + one `tag_size_mismatch`
  session_event when measured vs configured deviates >15%) makes this class
  of error self-report. Note the trial scan cutoff scales with tag size:
  0.092 × 15 ≈ **1.38 m** now (correct by construction — a 92 mm tag isn't
  usable much past that anyway).
- **Extra obstacle(s) at start / at the user's feet after Meta-button
  recenter.** `MarkerPool.markerPrefab` on the detection prefab mis-referenced
  the Root Obstacle prefab; on first detection the pool activated an obstacle
  clone, `GetOrCreateMarker` rejected it (no `MarkerController`) AFTER
  activation, and the clone leaked at world origin — recenters move the
  origin to the user, so the clones followed while the anchored obstacle
  correctly held its place. Invisible until the twin-material fix made it
  visible. Fixed: **marker system removed from the experiment scenes**
  (MarkerPool component deleted from the prefab + Lifted; markerDisplayMode =
  Never — the wireframe covers placement feedback; the Marker prefab is
  legacy QR-sample furniture) and the shared code hardened (MarkerPool
  refuses to pre-warm a prefab without MarkerController; GetOrCreateMarker
  deactivates rejects; both LogError).
- **New placement diagnostics in the wide CSV** (all additive; see
  SessionLoggerSchema): `measured_tag_m=` in `obstacle_placed`,
  `tag_size_mismatch`, `anchor_settled` (~2 s post-commit anchor delta),
  `recenter` (obstacle pos + anchor status per recenter), and
  `obstacle_pos=` detail on `mode=applied` snapshots (actual obstacle world
  position incl. finesse + anchor motion — closes the blind spot where a
  finesse nudge or anchor jump was invisible in data).

## Immediate next step

**UPDATE 2026-08-04:** the Tier 0 hardening branch (`SingleTagObstacle-Tier0`)
landed on top of this state — pose sampler, per-action haptics, logcat
heartbeat (`Tools/Watch-Session.ps1`), silent-death watchdogs, data-contract
fixes (walk `abandoned` rows, git provenance, CSV readiness gate), finesse
gating + nudge logging, and pull-time validation (`Tools/Validate-Session.ps1`).
**The ordered on-device checklist for the next pass is now
`Docs/DeviceTestScript.md`** — it merges the fix-pass items below with the
Tier 0 verification. The list below is kept for context:

**Device-test BOTH scenes** (QuestBuildWindow "Build + Deploy" or
`Tools/Deploy-Latest.ps1`). Watch for:
- Scene B passthrough rendering (fresh OVRPassthroughLayer vs A's building block).
- **HUD (Scratch, 2026-08-18)**: Session HUD's `OVROverlayCanvas` is now
  `overlayType=Overlay` (composited on top of eye buffer + passthrough; always
  visible, never occluded by geometry). It was Underlay, which the passthrough
  underlay always covered — the HUD only "showed" as hole-punch silhouettes
  where 3D geometry sat behind it. Related: the imposter shaders are now
  serialized in `Assets/Resources/OVROverlayCanvasSettings.asset` (they were
  `fileID: 0`, so player builds shipped without them and logged
  `Failed to find shader "URP/UI/Prerendered"`).
- **HUD walk popup (2026-08-18)**: mid-run trial Advance/Jump pops a large
  centered "Walk n" (raw 0-based CSV trial index) on the otherwise-hidden HUD —
  delayed by `SessionHUD.walkPopupDelaySeconds` (default 3 s, so the
  participant is off the gait mat before any visual stimulus), shown for
  `walkPopupSeconds` (default 2 s), then hidden again. Suppressed on redo and
  whenever the full panel is already visible (diagnostics/clearance/paused).
  New `WalkPopup` zone in the HUD prefab.
- **Guardian (Scratch, 2026-08-18)**: `OVRManager.shouldBoundaryVisibilityBeSuppressed=1`
  scene override added (Lifted and the older scenes already had it). Suppression
  only holds while passthrough is initialized; logcat
  `Cannot suppress boundary visibility` means the system refused it.
- **Perf**: fps ≥ ~90 inside the ~2.57 m scan gate during trials (previously
  60-70); if profiling, `ProcessImage` should no longer appear on the main
  thread and per-scan GC alloc should be near zero.
- **Occlusion (Scratch)**: obstacle occludes behind real objects within 0.75 m
  (soft edges); no "[OcclusionSwapper] ... INERT" warning in logcat; watch for
  a one-frame hitch at the FIRST swap of a session (shader variant compile) —
  if present, add a Ready-phase pre-swap or ShaderVariantCollection warmup.
- **Wireframe**: visible during Setup, gone the moment placement commits and
  throughout trials; back via diagnostics ForceVisible.
- **Per-eye diagnostic** (2 min, during Setup): compare the marker CUBE against
  the WIREFRAME at the same tag. If the cube shows the same per-eye offset →
  pose depth error confirmed (not a render bug); if only the wireframe
  misbehaves → escalate, the immediate-mode draw path is implicated after all.
- **Chord map** (untested on hardware; bindings serialized — retune freely),
  now including R-grip+Y: expect double-buzz per press, "Rot solver: X" HUD
  transient outside Running, and `reason=set_rot_solver` config_change rows.
- Rotation-solver pass (2026-07-29): cycle all 5 modes (chord or console);
  pulled `apriltag_solver_comparison.csv` should show all 5 solver labels with
  nonzero `residual_m` for KabschTemplateFit/StereoPnP and `size_m` no longer
  pinned to exactly 0.171; wide CSV has `rot_solver` config_change rows at
  boot + each cycle.
- Calibration sweep (`ScanCalibrationAsync`) still converges — exercises the
  readback-buffer realloc path in both directions.
- Fix pass 3 (2026-08-03): obstacle lands ON the tag (92 mm size); wireframe
  hugs the physical tag edges — re-check the per-eye mismatch, expected to
  collapse with the correct size; NO extra obstacle at start or after a
  Meta-button recenter; no TAG SIZE MISMATCH warning with the correct print
  (optionally mis-set the size once to see it fire); placement still gates
  fine with the tighter 1.38 m trial scan cutoff; pulled CSV shows
  `measured_tag_m≈0.092` in obstacle_placed, an `anchor_settled` row with
  small delta, and `recenter` rows if the Meta button was used.
Then: fixes land in the shared code so both scenes benefit; analyze pulled CSVs
per `SingleTagObstacleHandoff.md`.

## New-machine setup (things that do NOT travel with git)

1. **Unity first import** — Library/ rebuilds; expect a long first open.
2. **Per-machine build config** — `UserSettings/QuestBuildSettings.json` is
   gitignored. Open the Quest Build window once (menu: Quest Build) to seed
   defaults, then set `outputFolder`.
3. **Unity MCP connection** — one manual step. MCP configs are no longer
   tracked (2026-08-04: `.mcp.json` and `.gemini/*` were untracked because they
   embed live bearer tokens; the token is machine-specific anyway). On the new
   machine run the `claude mcp add --transport http ai-game-developer
   http://localhost:20788 --header "Authorization: Bearer <token>"` command
   shown in Unity's AI Game Developer window (token + exact URL path come from
   that window). Unity must be open (the server runs inside the Editor), and a
   Claude Code session restart is required after MCP changes.
4. **Trial conditions** — per-participant `trial_conditions.csv` is adb-pushed
   to the device; the StreamingAssets template is the fallback.
5. **Claude memory/plans are machine-local** — this document is the handoff;
   CLAUDE.md points here.
6. **Unity-MCP package bumps break the *other* machine** — `*.dll` is
   gitignored but `Assets/Plugins/NuGet/.nuget-installed.json` is tracked. When
   one machine bumps `com.ivanmurzak.unity.mcp` and commits, the other machine
   pulls a manifest claiming the new McpPlugin/ReflectorNet versions while its
   on-disk DLLs are still the old ones. The resolver trusts the manifest
   (version match + file exists), skips the download — even via *Force
   Resolve* — and the package fails to compile (seen 2026-09-18:
   `CS0115 ... CredentialProvider: no suitable method found to override`,
   plus a downstream Burst `Failed to resolve assembly 'Assembly-CSharp-Editor'`).
   Fix: check the real DLL version (file properties of
   `Assets/Plugins/NuGet/McpPlugin.dll`), edit the three `com.IvanMurzak.*`
   `version` fields in `.nuget-installed.json` to the versions actually on
   disk, then run *Tools > AI Game Developer > Dependencies > Force Resolve
   NuGet DLLs*. The resolver re-downloads and rewrites the manifest back to
   the committed values (net-zero git diff). Unity-MCP 0.91.0+ gates its
   asmdefs on a generation define (`UNITY_MCP_DEPS_<n>`) and self-heals from
   this, so upgrading the main package is the simpler fix. During the repair
   the six `com.ivanmurzak.unity.mcp.*` extension packages spew CS0246/CS0234
   (`AIGD`, `GameObjectRef`, ...) for one pass - transient, ignore.
7. **`ZXING_ENABLED` without the DLL deadlocks ALL compilation** -
   `ProjectSettings.asset` commits `ZXING_ENABLED`, but `zxing.unity.dll` is
   gitignored. On a machine without the DLL, `QrCodeScanner.cs` fails, which
   kills Assembly-CSharp, which also stops `ZXingDefineSymbolChecker` (the
   thing that would remove the define) and the Unity-MCP server from loading.
   Fix: either copy `Assets/Plugins/zxing.unity.dll` from the primary machine,
   or remove `ZXING_ENABLED` by hand in *Project Settings > Player > Other
   Settings > Scripting Define Symbols* (Android tab is the one the Editor
   compiles with). Do not commit the resulting `ProjectSettings.asset` churn.

## Unity MCP operational gotchas (hard-won; don't rediscover)

- Use the `ai-game-developer` HTTP MCP tools (`scene-*`, `gameobject-*`,
  `assets-*`, `script-execute` (Roslyn), `console-get-logs`). The CLI-backed
  `.claude/skills` do NOT work (no node/npx on PATH on the primary machine).
- `script-execute` can fire the same script **multiple times** (observed 3x) —
  make every scene-mutating script **idempotent** (a scene build got
  triplicated and had to be deduped by root name).
- `gameobject-modify` cannot set `activeSelf` (read-only) — use
  `script-execute` with `go.SetActive()` + `EditorSceneManager.MarkSceneDirty`.
- Playmode driving (`editor-application-set-state`), `console-clear-logs`, and
  `screenshot-*` are not exposed by the server config.
- Compile check recipe: `assets-refresh` -> `console-get-logs` (Error filter)
  -> optional Roslyn type-probe via `script-execute`.
- Tag detection needs the device passthrough cameras — it can never run in
  Editor playmode. Real placement is device-only.

## Facts not to re-derive / false trails

- The 2026-05-21 session analysis (`analysis_2026-05-21/`) is LOW-CONFIDENCE —
  an incomplete setup/debug run. Do not design from it.
- `ConstellationDriftCorrector` IS on this branch (under
  `Assets/Samples/9 AprilTagSpatialAnchor/`) — a prior exploration pass falsely
  reported it missing (folder-scope error). It is intentionally not wired into
  the new scenes; its solver returns later as the constellation rung.
- Planned later steps (do not build uninvited): web/remote trial-control UI
  (all control actions are already public methods for a future bridge),
  constellation solver rung.

## Working agreements observed

- Full Unity-MCP access is granted — do not ask permission per operation.
- Honest risk flags (what is untested and why) are valued over polish.
- Specific `git add` paths only, never `-A` (repo rule #5).
- Keep `LogAnalysisHandoff.md` / `SessionLoggerSchema.md` in sync with any
  logging change, same commit (repo rule #1).
- PowerShell under `Tools/` must be ASCII-only (repo rule #2).
