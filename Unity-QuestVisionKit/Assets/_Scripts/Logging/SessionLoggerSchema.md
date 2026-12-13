# SessionLogger CSV Schema

Single wide-and-sparse CSV per session, written by `SessionLogger.cs` to
`Application.persistentDataPath/<participantId>_<unixMs>.csv`.

Schema version: **1** (see `LogEvent.CurrentSchemaVersion`). Bump on every change.
Keep the changelog at the bottom of this file in sync.

## Column contract

Required on every row:

| Column | Type | Notes |
|---|---|---|
| `schema_version` | int | Matches `LogEvent.CurrentSchemaVersion` at write time. |
| `timestamp_session` | double, seconds | `Time.realtimeSinceStartupAsDouble` minus session start. |
| `frame_number` | int | `Time.frameCount` at construction. |
| `event_type` | string | See *Event types* below. |
| `correction_source` | string | `anchor_baseline`, `controller`, `apriltag`, `apriltag_single`, `apriltag_pair`, `optitrack`, or `system`. |
| `mode` | string | `applied`, `observe`, or `n/a`. |

Sparse columns (only populated for relevant event types):

| Column | Type | Populated by |
|---|---|---|
| `subtype` | string | `session_event`, `source_state_change` |
| `detail` | string | `session_event`, `source_state_change` |
| `anchor_pos_xyz` | `x\|y\|z` | `state_snapshot`, `snap_event`, `validation_walk` |
| `anchor_rot_xyzw` | `x\|y\|z\|w` | same |
| `headset_pos_xyz` | `x\|y\|z` | same |
| `headset_rot_xyzw` | `x\|y\|z\|w` | same |
| `controller_L_pos_xyz` | `x\|y\|z` | same — empty when controller out of working range |
| `controller_L_rot_xyzw` | `x\|y\|z\|w` | same |
| `controller_R_pos_xyz` | `x\|y\|z` | same |
| `controller_R_rot_xyzw` | `x\|y\|z\|w` | same |
| `position_valid_L` | 0/1 | `state_snapshot` |
| `position_valid_R` | 0/1 | `state_snapshot` |
| `orientation_valid_L` | 0/1 | `state_snapshot` |
| `orientation_valid_R` | 0/1 | `state_snapshot` |
| `connected_L` | 0/1 | `state_snapshot`, `sleep_event` |
| `connected_R` | 0/1 | `state_snapshot`, `sleep_event` |
| `velocity_L_mps` | float | `state_snapshot` — self-computed from pose-delta |
| `velocity_R_mps` | float | `state_snapshot` — self-computed from pose-delta |
| `battery_L_percent` | float (0-100) | `state_snapshot`, `sleep_event` |
| `battery_R_percent` | float (0-100) | same |
| `inter_controller_distance_m` | float | `state_snapshot`, `calibration_event` |
| `inter_controller_rotation_deg` | float | same |
| `deviation_from_baseline_m` | float | `state_snapshot`, `validation_walk` |
| `deviation_from_baseline_deg` | float | same |
| `validation_enforced` | 0/1 | `state_snapshot`, `correction_event` |
| `sleep_event_type` | string | `sleep_event` — `pulse`, `disconnect`, `reconnect`, `battery_sample` |
| `time_since_last_pulse_s` | float | `sleep_event` |
| `walk_index` | int | `walk_event`, `validation_walk` |
| `walk_phase` | string | `walk_event` — `start`, `moved`, `reset`, `end`, `abandoned` (2026-08-04) |
| `trial_active` | 0/1 | `walk_event` |
| `move_towards_user` | 0/1 | `walk_event` |
| `trigger_distance_m` | float | `walk_event` |
| `perturbation_distance_m` | float | `walk_event` |
| `walk_duration_s` | float | `walk_event` (phase=end or abandoned — elapsed until the skip) |
| `corrections_applied_count` | int | `walk_event` (phase=end) — Phase 1: always 0 |
| `max_correction_magnitude_m` | float | `walk_event` (phase=end) — Phase 1: empty |
| `rejection_reason_histogram` | JSON string | `walk_event` (phase=end) — Phase 1: empty |
| `calibration_step` | string | `calibration_event` |
| `calibration_sample_index` | int | `calibration_event` (per-sample rows) |
| `mean_distance_m` | float | `calibration_event` (summary row) |
| `stddev_distance_m` | float | same |
| `mean_rot_deg` | float | same |
| `stddev_rot_deg` | float | same |
| `accepted` | 0/1 | `correction_event` |
| `rejection_reason` | string | `correction_event` |
| `delta_position_m` | float | `correction_event`, `snap_event` |
| `delta_rotation_deg` | float | `correction_event`, `snap_event` |
| `ema_alpha_applied` | float | `correction_event` |
| `correction_applied_m` | float | `correction_event` |
| `controller_distance_m` | float | `correction_event` |
| `controller_velocity_mps` | float | `correction_event` |
| `context_for` | string | `correction_event` rows that belong to a ring-buffer dump — refs the snap_event id |

### Vector / quaternion encoding

To keep column count manageable, Vector3 and Quaternion fields are packed into a
single cell separated by `|`:
- `Vector3` → `"x|y|z"` (three floats, R-format)
- `Quaternion` → `"x|y|z|w"` (four floats, R-format)

This avoids the CSV column explosion and means readers can `split('|')` to parse.
Empty cell = field not populated for this row.

### Float / int / bool encoding

- Floats: invariant-culture, "R" round-trip format (full precision)
- Ints: invariant-culture
- Bools: `0` / `1`
- Missing values: empty cell

CSV-special characters (`,`, `"`, `\n`, `\r`) in string fields trigger quoted-cell
encoding with `"` doubled per RFC 4180.

## Event types

| `event_type` | Cadence | Purpose |
|---|---|---|
| `session_event` | sparse | `session_start`, `session_end`, `application_quit`, config dumps |
| `state_snapshot` | ~5 Hz | Periodic pose + state capture |
| `correction_event` | on state change or applied correction (Phase 2) | Gate decisions, applied corrections, snaps |
| `source_state_change` | on working range transition (Phase 2) | Source entering/leaving active |
| `sleep_event` | sparse | Pulse sent, disconnect, reconnect, battery sample |
| `calibration_event` | per sample during cal + 1 summary | Calibration samples + summary |
| `walk_event` | 2-4 per walk | `start`, optionally `moved` / `reset`, then `end` (completed) or `abandoned` (manually skipped away) |
| `validation_walk` | every N walks (Phase 3) | Periodic re-validation markers |
| `snap_event` | rare (Phase 2) | High-resolution context dump trigger |

### Working-range gating

Sources gate their own emission. When a source is out of range it emits a single
`source_state_change` row marking the transition and then goes silent until the
next transition. This keeps the log honest about what was observed vs. silenced.

### Single/double-tag obstacle placement (`apriltag_single`, `apriltag_pair`)

`ObstaclePlacementController` (the single/double-tag scene) sets `correction_source`
to the active solver's label — `apriltag_single` (one tag) or `apriltag_pair`
(two tags; obstacle on the line connecting them). The constellation rung reuses
`apriltag` once implemented.

Two `state_snapshot` streams are emitted per measurement tick (default 30 Hz),
distinguished by `mode`:

- `mode=observe` — `anchor_pos_xyz` / `anchor_rot_xyzw` = the **tag-proposed**
  obstacle base pose this frame (where the tag says the obstacle should be).
- `mode=applied` — `anchor_pos_xyz` / `anchor_rot_xyzw` = the obstacle base's
  **actual** (anchor/world-locked) world pose.

**Timer-driven `applied` rows (2026-08-04, additive):** detection-driven rows
stop whenever no tag is detected — and during trials the scan distance gate
idles the scanner beyond ~`tagSize×15`, i.e. exactly while the participant
approaches and crosses the obstacle. Once placed, `ObstaclePlacementController`
therefore ALSO emits `mode=applied` rows on a fixed timer (default 2 Hz,
`appliedSampleRateHz` in the Inspector), tagged `sampler=timer` in `detail`.
Analysis notes:

- Rows **with** `sampler=timer` = uniform-cadence coverage of the pose the
  participant actually sees (including through every walk, pause, and tag
  occlusion). Use these for continuous obstacle/anchor stability analysis.
- Rows **without** it = detection-driven (a tag was visible that frame); their
  cadence is a proxy for tag visibility. The `mode=observe` stream remains
  detection-only by nature.
- Timer rows carry the same `anchor_pos_xyz`/`headset_pos_xyz` semantics and
  the `obstacle_pos=` detail; `correction_source` is the active solver label.

**Rotation semantics (2026-07-14, additive — still schema v1):** for
`apriltag_single` rows, `anchor_rot_xyzw` is **yaw-flattened** — the solver
reduces the detected tag rotation to an upright, yaw-only rotation before
gating/committing (flat tag: yaw from the printed-top axis; wall tag: yaw from
the face normal). Pitch/roll are 0 by construction; earlier sessions carried
the tag's full 3-D rotation here. `apriltag_pair` was always yaw-only.

`headset_pos_xyz` / `headset_rot_xyzw` are populated on both. The headline
analysis for this scene is the divergence between the `applied` (stable, what the
participant sees) and `observe` (live tag) streams over a session — the
bounded-error question.

Correction application:

- `session_event subtype=obstacle_placed` — once per placement. `detail`:
  `solver=...;preset=<name|custom>;variant=Anchored|WorldRoot;policy=Deferred|SmoothedLive|RawLive;pos=x|y|z;measured_tag_m=<F3|n/a>;obstacle_h_m=<F3>;base_below_tag_m=<F3>`
  (`measured_tag_m` = raw triangulated tag edge at commit — per-placement
  calibration check against the configured `tagSizeMeters`; 2026-08-03,
  additive). `obstacle_h_m` / `base_below_tag_m` (2026-08-04, additive) are
  the renderer-bounds world height and how far the visual base sits below
  the tag plane at commit (positive = buried) — the prefab pivot lands ON
  the tag plane, so a centre-pivot mesh sits half-buried unless nudged;
  these fields make the effective stimulus height unambiguous per session.
- Placement/calibration diagnostics (2026-08-03, all additive):
  - `session_event subtype=tag_size_mismatch` — at most once per launch, when
    the measured tag edge deviates >15% from the configured size. `detail`:
    `configured_m=..;measured_m=..;ratio=..`. A size mismatch becomes a pure
    RANGE error under the size-aware solvers (obstacle above/below the tag),
    so its presence explains bad placement heights in the same session.
  - `session_event subtype=anchor_settled` — ~2 s after an Anchored placement.
    `detail`: `commit_pos=x|y|z;settled_pos=x|y|z;delta_mm=..;anchor=..` —
    nonzero delta means OVRSpatialAnchor localization moved the chain after
    commit.
  - `session_event subtype=recenter` — one per Meta-button recenter. `detail`:
    `placed=0|1;obstacle_pos=x|y|z|n/a;anchor=..` — shows whether the anchor
    held the obstacle through the origin change.
  - `state_snapshot` rows with `mode=applied` now carry
    `detail=obstacle_pos=x|y|z` — the obstacle's ACTUAL world position
    (TagOffset + finesse offset + anchor motion), closing the blind spot where
    `anchor_pos_xyz` only reflected the tag-offset node at commit time.
- `correction_event` (`mode=applied`, `accepted=1`) — in the Deferred policy, one
  per held correction applied **between trials** (on obstacle reset, after the
  participant passes). `delta_position_m` / `delta_rotation_deg` /
  `correction_applied_m` carry the magnitude moved. In SmoothedLive / RawLive the
  obstacle is moved live and no per-trial `correction_event` is emitted.
- `correction_event` (`accepted=0`, `rejection_reason=stale_proposal`) — a held
  Deferred correction older than ~5 s (tag occluded since measurement) is
  rejected instead of applied.

Session-flow events (UX pass, all additive — still schema v1):

| `session_event` subtype | When | `detail` |
|---|---|---|
| `phase_change` | every session-phase transition | `from=..;to=..;reason=..` (phases: Setup/Ready/Running/Paused/Complete; `reason=sequence_complete_ignored` marks a boot-time sequence-complete from a 1-based trial CSV) |
| `config_change` | every condition change (preset cycle or individual setter) | `preset=<name|custom>;solver=..;policy=..;variant=..;placed=0|1;reason=boot\|preset:<name>\|set_policy\|set_solver\|set_variant` |
| `config_change` (rotation-solver variant; 2026-07-29, additive) | AprilTag rotation-solver boot record + every solver cycle | `rot_solver=<NaiveCross\|Kabsch\|KabschRescaledRadial\|KabschTemplateFit\|StereoPnP>;tag_size_m=<F3>;reason=boot\|set_rot_solver` — emitted by `AprilTagSolverComparisonLogger` (boot), `RemoteConsoleServer` (web-console cycle), and `ExperimenterSessionControls` (R-grip+Y chord cycle; 2026-08-03, additive). This is the join key for `apriltag_solver_comparison.csv`; note `rot_solver` (scanner pose solver) is a different axis from `solver` (placement TagSolverMode) in the row above. |
| `trial_redo` | experimenter redid a fouled walk | `index=..;phase=Running\|Paused` |
| `trial_skip` | experimenter manually jumped to the next/previous trial (chord or web console; 2026-07-14, additive) | `from=..;to=..;phase=Running\|Paused` — `to` is the nearest EXISTING trial number in that direction (2026-08-04: navigation steps over CSV numbering gaps) |
| `trial_seek` (2026-08-18, additive) | experimenter jumped to an ARBITRARY trial with the in-headset trial picker (R-grip+X, HOLD X to commit) | `from=..;to=..;phase=Ready\|Paused;abandoned=0\|1` — absolute seek, not a step, and only allowed between walks. `abandoned=1` means a live walk was left behind (a matching `walk_phase=abandoned` row exists and `SkipCount` incremented); `abandoned=0` means no walk was in flight (a Ready-phase seek before the session starts, or a seek right after reopening from Complete) and there is deliberately NO `abandoned` walk row. |
| `application_pause` / `application_resume` | headset doffed/donned (OS pause) | (empty) — pause also forces a writer flush |
| `trial_csv` (2026-08-04, additive) | once per trial-CSV load | `source=runtime\|template;rows=..;min=..;max=..;duplicates=..;gaps=..;invalid_lines=..;fingerprint=..` — structural summary of the loaded file; nonzero `duplicates`/`gaps`/`invalid_lines` also shows on the Setup HUD |
| `trial_csv_error` (2026-08-04, additive) | trial CSV missing or unparseable | the error text (also shown on the Setup HUD) |
| `trial_csv_origin` (2026-12-12, additive) | once per trial-CSV load, right after `trial_csv` | `origin=template\|template_copy\|pushed;file_text_fp=..;template_text_fp=..` — says whether the list this session ran was the lab's own pushed file or the PLACEHOLDER template that ships inside the APK. `template` = no file on the device, the built-in template was loaded (and copied to the device). `template_copy` = a file was on the device but its text is identical to the built-in template (the copy an earlier launch left behind — `trial_csv` reports this as `source=runtime`, which on its own is misleading). `pushed` = the file differs from the template. The two `*_text_fp` values are fingerprints of the raw file text (line endings and blank lines normalised) |
| `resume_check` (2026-12-12, additive) | once per launch, when the trial list has loaded | `verdict=Offer\|NoCheckpoint\|Unreadable\|NotStarted\|Completed\|ParticipantChanged\|TrialListChanged\|TooOld\|TrialMissing\|ClockSkew` plus, when an earlier checkpoint was read, `;prev_session=..;prev_phase=..;prev_trial=..;prev_saved_utc=..;age_min=..` (or `;read_error=..`). Records whether the operator was offered "continue the earlier session" and, if not, why. `Offer` alone does NOT mean the session was continued — look for `session_resume` |
| `session_resume` (2026-12-12, additive) | operator accepted the offer (HOLD X in Ready) | `prev_session=..;trial=..;prev_phase=..;prev_saved_utc=..;age_min=..;redo=..;skip=..` — this launch continues the launch whose folder is `prev_session`, starting at `trial`, with that launch's redo/skip counters carried over. Preceded by a `trial_seek` row (the jump itself goes through the trial picker's code path). Join the two CSVs on this row |
| `resume_declined` (2026-12-12, additive) | an offer was showing and the operator started trials without taking it | `prev_session=..;prev_trial=..;started_at_trial=..` |
| `preflight` (2026-12-12, additive) | once per launch, at the first Ready -> Running (trials started) | `fails=..;warns=..;unknown=..` then one `<id>=ok\|warn\|fail\|unknown` per check (`trial_list`, `participant`, `logger`, `headset_battery`, `controllers`, `storage`, `stored_sessions`, `display`, `cameras`, `build`), then the measured values `headset_batt=..;ctrl_batt_l=..;ctrl_batt_r=..;free_mb=..;sessions_on_device=..;sessions_kept=..;hz=..;dev_build=0\|1;template_list=0\|1\|n/a`. The readiness list is ADVISORY — a `fail` did not stop the session; this row is the record of what the operator was shown when they started |
| `finesse_nudge` / `finesse_reset` (2026-08-04, additive) | every finesse thumbstick nudge / offset reset | `axis=X\|Z\|Y\|yaw;step_m=..\|step_deg=..` or `kind=position\|rotation\|all`, plus `fine=0\|1;local_pos=x\|y\|z;local_yaw_deg=..` (the RESULTING offset — reconstruct the offset timeline without integrating deltas). Emitted unconditionally: the finesse layer moves the primary measurement, so it is never mutable without evidence. Nudges are also phase-gated to Setup/Ready/Paused when a `SessionFlowController` exists. |
| `display_frequency` (retro-documented 2026-08-18; emitted since the component landed) | boot, and from 2026-08-18 on every runtime re-apply | `requested=..;applied=..;supported=0\|1;before=..;available=[72,80,90,..];cpu_level=..;gpu_level=..;reason=boot\|context_menu\|console\|hmd_mounted\|external_change` — the display refresh the session actually ran at, and the only record of it. **`applied=` is unverified in pre-2026-08-18 files** (the set is asynchronous but was read back on the same frame), and before that date the rate was applied only at `Start()`, so a mid-session doff/don could silently revert it. `cpu_level`/`gpu_level` changed from ints (0..4) to `ProcessorPerformanceLevel` names (`PowerSavings`/`SustainedLow`/`SustainedHigh`/`Boost`) on 2026-08-18. See `LogAnalysisHandoff.md` before pooling sessions across that date. |
| `conventions` (2026-08-04, additive) | once at boot | `rot_semantics=yaw_flattened;perturb_axis=horizontal_walk_dir;trigger_metric=xz;reset_metric=3d;pivot=prefab_origin_on_tag_plane;tag_size_m=..;rot_solver=..;sampler_hz=..;pending_max_age_s=..` — the measurement semantics of this build, so a CSV is self-describing without git archaeology. Note `trigger_metric=xz` vs `reset_metric=3d`: the trigger check projects to the floor plane while the auto-reset uses full 3-D head distance (so an eye-height ~1.6 m head must be ~2.5 m out on the floor for a 3 m reset radius) — a deliberate self-report of an asymmetry that predates this row. |

Walk-row semantics under redo/skip (2026-08-04 — `abandoned` introduced): a
redone trial produces a **repeated `walk_phase=start` row for the same
`walk_index` with no intervening `end`** — that is the redo signature. A
manual skip emits an explicit **`walk_phase=abandoned`** row (with the
abandoned walk's index, condition, and elapsed duration) before the new
trial's `start`. `end` rows mean ONLY "walk completed". **Pre-2026-08-04
files violate this:** a +1 skip was logged as `end` (index arithmetic could
not distinguish a skip from a natural advance), and the walk after such a
skip could be missing its real `end` row — treat completion counts and
per-trial durations from those files with suspicion, using `trial_skip`
events to identify the affected walks.

Walk-row semantics under seek (2026-08-18): the trial picker's absolute seek
emits `abandoned` only when a walk was actually in flight — tracked by
`SessionFlowController.WalkInFlight`, not by phase. Phase cannot answer it:
`LeaveComplete()` jumps to the last trial BEFORE transitioning to Paused, so
"Paused" does not imply an interrupted walk. **This also fixes existing
next/prev navigation:** pre-2026-08-18 files can contain a phantom
`walk_phase=abandoned` row for a walk that never ran, when the operator
reopened from Complete and then navigated. Consequence to expect in new files:
a `walk_phase=start` row emitted before the first `phase_change ... to=Running`
is a pre-session load, not a walk — a Ready-phase seek makes those routine
(one per seek). Take the LAST such row per index and discard earlier ones;
they have no terminator by design.

`session_start.detail` gains `participant_source=file|inspector` (whether
`participant.txt` on the device overrode the Inspector participant ID).

## Session header

The first `session_event` row (`subtype=session_start`) has a `detail` payload
of `key=value;key=value;...` pairs:

- `build` — `Application.version` (a frozen constant to date — use the git
  fields below for real build identity)
- `git_sha` / `git_branch` / `git_dirty` / `build_utc` / `unity` —
  (2026-08-04, additive) the QuestBuilder `BuildInfo` identity of the APK
  that wrote this file; empty in editor playmode / ad-hoc builds. Previously
  this lived only in the co-located `session.json` sidecar.
- `scene` — active scene name
- `participant` — participant ID
- `unix_ms` — wall-clock session start
- `schema_version` — schema version active for this file
- `flush_interval_s` — writer flush cadence
- `notes` — free-form (from `sessionHeaderNotes` field)

When subsystem-specific config dumps happen (e.g. rigid-body baseline values,
correction thresholds), they go in additional `session_event` rows with their
own subtypes (e.g. `subtype=rigid_body_baseline_captured`,
`subtype=correction_config`).

## ADB pull workflow (Quest)

```
adb shell pm list packages | grep -i quest    # find the package name
adb shell run-as <package> ls files/           # list files in scoped storage
adb pull /sdcard/Android/data/<package>/files/<filename>.csv ./
```

Or directly via the Application's persistent data path:
```
adb pull /sdcard/Android/data/com.YourCompany.QuestVisionKit/files/ ./session_logs/
```

On the Quest, sessions land in `Application.persistentDataPath` which maps to
`/sdcard/Android/data/<package>/files/` for the running app.

## Changelog

- **v1** (initial) — Schema established for Phase 1. Emits `session_event`,
  `state_snapshot`, `sleep_event`, `calibration_event`, `walk_event`. Phase 2
  factories defined but not yet used: `correction_event`,
  `source_state_change`, `validation_walk`, `snap_event`.
- **v1 (additive, no bump)** — Single/double-tag placement scene adds the
  `correction_source` values `apriltag_single` / `apriltag_pair`, the
  `session_event subtype=obstacle_placed`, and the `observe` / `applied`
  `state_snapshot` convention documented above. No columns changed — files stay
  `schema_version=1` and older readers remain compatible. See
  `SingleTagObstacleHandoff.md` for the scene-specific analysis guide.
- **v1 (additive, no bump — UX pass 2026-07)** — session-flow events
  (`phase_change`, `config_change`, `trial_redo`, `application_pause/resume`),
  `stale_proposal` correction rejections, `participant_source` in the session
  header, `preset=` in `obstacle_placed`/`config_change`, and the
  repeated-start redo signature for walk rows. Also fixes a latent race where
  walk `end` rows could carry the next trial's index and ~0 duration —
  end-row data before this pass should be treated with suspicion if the same
  `timestamp_session` shows `start(N+1)` before `end(N)`.
- **v1 (additive, no bump — 2026-07-29)** — rotation-solver `config_change`
  variant (`rot_solver=..;tag_size_m=..;reason=boot|set_rot_solver`) emitted
  at boot and on web-console solver cycles, as the join key for
  `apriltag_solver_comparison.csv`. That CSV's `residual_m`/`size_m` columns
  are also fixed from this date (previously degenerate — always 0 / always the
  configured size — for `KabschTemplateFit` and `StereoPnP` rows), and its
  `solver` column now records the EFFECTIVE solver on size-unset fallbacks.
  See the "AprilTag solver comparison" section of `LogAnalysisHandoff.md`.
- **v1 (additive, no bump — 2026-08-03)** — placement/calibration diagnostics:
  `tag_size_mismatch`, `anchor_settled`, `recenter` session_events;
  `measured_tag_m=` in `obstacle_placed`; `obstacle_pos=` detail on
  `mode=applied` state_snapshots (see "Correction application" above). Also
  from this date `tagSizeMeters` is 0.092 (interior black border square — the
  AprilTag tagStandard41h12 measurement zone; the previous 0.171 was the outer
  printed extent, a convention error that placed the obstacle ~1 m below the
  floor via the size-aware solvers' range rescale). Data recorded before this
  date with 0.171 configured carries that range error in all tag-derived
  positions.
- **v1 (additive, no bump — 2026-08-04)** — timer-driven `mode=applied`
  state_snapshots (`sampler=timer` in `detail`, default 2 Hz) close the
  walk-time blind spot: before this date the `applied` stream is sampled only
  while a tag was detected (a near-tag-biased subset), so per-walk obstacle
  stability cannot be computed from pre-2026-08-04 sessions.
- **v1 (additive, no bump — 2026-08-04, data-contract pass)** —
  `walk_phase=abandoned` replaces the mis-labelled `end` on manual skips
  (pre-this-date completion counts/durations need the `trial_skip`
  cross-check described under "Walk-row semantics"); `session_start.detail`
  gains git build identity (`git_sha`/`git_branch`/`git_dirty`/`build_utc`/
  `unity`); new `conventions`, `trial_csv`, and `trial_csv_error`
  session_events; `obstacle_placed` gains `obstacle_h_m`/`base_below_tag_m`;
  trial navigation and natural advance step over CSV numbering gaps (a hole
  no longer ends the session), and boot loads the file's lowest trial number
  (1-based CSVs no longer fire a spurious sequence-complete). Also
  `finesse_nudge`/`finesse_reset` rows (see the subtype table) — before this
  date finesse offset changes left NO trace in the data. Host-side:
  `Tools/Validate-Session.ps1` is the structural-integrity contract check for
  a pulled bundle (run automatically by `Pull-Sessions.ps1`; carries its own
  copy of the 58-column header and must be updated with any column change).
- **v1 (additive, no bump — 2026-08-18, display-rate pass)** — the
  `display_frequency` session_event is retro-documented (it has been emitted
  since the component landed but appeared in neither doc) and gains a `reason=`
  key, because it is now emitted on every runtime re-apply rather than only at
  boot. The app now owns the display refresh rate (default **72 Hz**, down from
  a 90 Hz request) and re-asserts it on HMD mount and on observed drift, closing
  a hole where a mid-session doff/don silently reverted the rate for the rest of
  the session. Three data-contract consequences for older files: `applied=` is
  **unverified** before this date (the underlying set is asynchronous and was
  read back on the same frame — a successful request could record the old
  value); the effective rate of any pre-2026-08-18 session should be treated as
  **unknown**, since operators set it in headset system settings, which left no
  trace; and `cpu_level`/`gpu_level` change from ints (0..4) to
  `ProcessorPerformanceLevel` names. The perf levels also moved from the
  deprecated `OVRPlugin.cpuLevel` ints to `suggestedCpuPerfLevel` — on the
  OpenXR loader this project uses, the old ints called a legacy entry point that
  did nothing, so **CPU/GPU levels in pre-2026-08-18 sessions were inert
  regardless of what the scene serialized**. No columns changed;
  `Tools/Validate-Session.ps1` is unaffected.
- **v1 (additive, no bump — 2026-12-12, stable-release pass)** — crash
  recovery and pre-flight. New session_events `resume_check`,
  `session_resume`, `resume_declined`, `preflight` and `trial_csv_origin`
  (see the subtype table); `trial_csv` gains `fingerprint=` (an order- and
  whitespace-independent fingerprint of the parsed trial rows, so two
  sessions can be checked for "same trial list" without the file). A session
  interrupted by a crash, a dead battery or an accidental quit can now be
  continued in a NEW launch: the data then spans two session folders (two
  CSVs), linked by the `session_resume` row in the second one. Walk rows keep
  their trial numbers, so concatenating the two files in `prev_session` ->
  current order gives the whole visit; the interrupted walk appears as a
  `start` with no `end` at the tail of the first file and is walked again at
  the head of the second. Also from this date: before it, a session that ran
  the built-in placeholder trial list is indistinguishable from one that ran
  a pushed list after the first launch (`trial_csv` says `source=runtime` for
  both) — `trial_csv_origin` closes that. A new file
  `session_checkpoint.txt` sits beside (not inside) the `Sessions/` folder; it
  is app working state, not data, and analysts can ignore it. No columns
  changed; `Tools/Validate-Session.ps1` is unaffected. **Not yet run on a
  headset as of this entry.**
- **Retention change (2026-12-13, no schema change)** — the on-launch clean-up
  of old session folders no longer deletes a folder that holds walk data (any
  `walk_event` row in its experiment CSV); only idle launches beyond the newest
  `maxSessionsRetainedOnDevice` are cleared. Earlier builds deleted the oldest
  folders regardless of content. A second working-state file,
  `session_keep_index.txt`, sits beside the `Sessions/` folder (a cache of
  which old folders were found to hold walk data); analysts can ignore it.
