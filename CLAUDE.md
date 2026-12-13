# Repo notes for Claude

QuestCameraKit is a Unity 6 (`6000.3.11f1`) Quest/Android project for a
kinesiology obstacle-perturbation gait experiment at UW-Madison (a fork of
xrdevrob/QuestCameraKit). The app that ships is ONE scene,
`Assets/_Scenes/Single Tag Obstacle - Scratch.unity` (the only enabled build
scene). All real work sits on one linear chain of branches; the newest is
`SingleTagObstacle-Tier0`. `main` is the nearly untouched upstream fork point.

## Files Claude is likely to touch

- **Build pipeline.** `Unity-QuestVisionKit/Assets/Editor/QuestBuild/`
  (`QuestBuilder`, `QuestBuildSettings`, `QuestBuildWindow`) plus PowerShell
  helpers under `Tools/`. Per-machine settings live in
  `Unity-QuestVisionKit/UserSettings/QuestBuildSettings.json` (gitignored).
- **Dev session log.** `Unity-QuestVisionKit/Assets/Scripts/QuestBuild/`
  (`SessionLogger`, `BuildInfo`). Output bundle on device is
  `Application.persistentDataPath/Sessions/<sessionId>/session.{log,json}`.
- **Per-launch path helper.**
  `Unity-QuestVisionKit/Assets/_Scripts/Logging/SessionPaths.cs` owns the
  single SessionId for an app launch; every writer routes through
  `SessionPaths.Combine(filename)` so all per-launch outputs land in one folder.
- **Experiment + dev loggers (data).** `Unity-QuestVisionKit/Assets/_Scripts/Logging/`
  - `SessionLogger.cs` (wide experiment CSV, schema_version=1)
  - `SessionLoggerTrialSubscriber.cs` (walk/trial rows)
  - `ReferenceAnchorLogger.cs` (dev-only: N reference OVRSpatialAnchors over time)
  - `TrackingEventsLogger.cs` (dev-only: tracking-quality transitions)
  - `HeadsetPoseLogger.cs` (dev-only: per-frame headset pose + 1Hz jitter stats)
  - `ControllerPoseLogger.cs` (dev-only: per-frame controller poses + 1Hz jitter stats)
- **Experiment flow (the live system).**
  `Unity-QuestVisionKit/Assets/_Scripts/Experiment/` (session phases, trial
  loader/sequencer, obstacle trigger loop, operator controls, crash-recovery
  checkpoint, pre-flight checks), `Assets/_Scripts/Placement/` (tag -> obstacle
  placement chain), `Assets/_Scripts/UI/` (session HUD). Tag detection lives
  under `Assets/Samples/8 AprilTagTracking/` and
  `Assets/Samples/9 AprilTagSpatialAnchor/` (historical location).
- **Pre-June correction subsystems (not in the shipping scene).**
  `Unity-QuestVisionKit/Assets/_Scripts/Correction/` (controller drift
  correctors + observer loggers) and the constellation corrector under
  `Samples/9`. Kept for the older scenes; do not wire into the experiment
  scenes uninvited.
- **Analyst handoff doc.**
  `Unity-QuestVisionKit/Assets/_Scripts/Logging/LogAnalysisHandoff.md` is the
  contract with downstream analysis.

- **Archive.** `Archive/` at the repository root holds what is no longer part
  of the working project: the seven upstream demo samples, the Triangle and
  early AprilTag test scenes, `_Recovery`, old analysis files. It is outside
  `Assets`, so Unity does not import it. `Archive/README.md` says what is
  there and how to restore it. Do not add to the build from it uninvited.

## Workflow rules

1. **Keep the analyst handoff doc in sync with the loggers.** Whenever you change
   what is logged, how it is logged, or where it is written, update
   `Unity-QuestVisionKit/Assets/_Scripts/Logging/LogAnalysisHandoff.md` in the
   same commit. The doc is the contract with downstream analysis; drift hurts.
2. **PowerShell scripts under `Tools/` must be ASCII-only.** Windows PowerShell 5.1
   reads no-BOM files as Windows-1252, so non-ASCII characters (em-dashes, smart
   quotes) break tokenisation with confusing brace-mismatch errors. C# and
   Markdown files are fine - Unity and the doc viewer read them as UTF-8.
3. **High-frequency dev loggers must self-gate on `Debug.isDebugBuild`.** The
   Phase 4 pose/jitter/reference-anchor loggers must not run (and therefore not
   write their CSVs) in non-development production builds, so analysts can tell
   by file presence whether high-freq capture was on for that session.
4. **Build outputs and per-machine settings live outside the repo.** Builds go
   to `outputFolder` from `QuestBuildSettings.json`; per-machine config lives
   in `UserSettings/` (already gitignored). Do not commit either.
5. **Specific `git add` paths, never `git add -A`.** The repo regularly has
   user WIP (`.unity` scene edits, local analysis dumps, Word lock files) that
   should not be swept into commits.

## Current work + session handoff

Active work is the **`SingleTagObstacle-Tier0` branch** (simplified single/
double-AprilTag obstacle placement plus the Tier 0 hardening pass; it sits on
top of `SingleTagObstacle`, which sits on `ControllerCorrections`). The app is
in use for pilot data collection, so treat the shipping scene as production:
additive changes, honest notes on what was and was not tested on a headset.
On any machine, read
`Unity-QuestVisionKit/Docs/SessionHandoff_SingleTagObstacle.md` **first** — it
is the portable session handoff: what's built, what's next, per-machine setup
(build config, Unity MCP registration), and hard-won Unity-MCP gotchas.

(Historical note: earlier machine-local plan files under `~/.claude/plans/` do
not travel with the repo; the handoff doc above supersedes them.)
