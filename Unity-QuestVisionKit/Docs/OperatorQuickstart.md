# Operator Quickstart — Obstacle Walking Session

One page for running a session. No Unity knowledge needed. The headset guides
you: a floating panel always says what to do next.

## The 5 phases (the panel shows which one you're in)

**SETUP → READY → RUNNING → PAUSED → COMPLETE**

## Before the participant arrives

0. **Mount the tag flat on the floor with its printed TOP pointing along the
   walking direction.** The obstacle appears over the tag and will move
   forward/backward along that direction during trials. (A wall-mounted tag
   also works — then the tag's face direction is the walking direction.)
   Remove any OTHER AprilTags from the room: extra tags cost tracking
   performance.
   **New or different tag print?** Caliper the tag's **INTERIOR black square
   border** (NOT the outer printed edge — this tag family puts data bits
   outside the border) and set `tagSizeMeters` on the detection prefab's
   StereoAprilTagScanner to that value (current lab print: **92 mm**). A wrong
   size shifts the obstacle above/below the tag by the size ratio; the panel
   shows a **TAG SIZE MISMATCH** warning during placement if the measured tag
   disagrees with the configured value.
1. Put on the headset, pick up both controllers.
2. Stand within **1 meter** of the AprilTag (the printed marker) and look at it.
   The panel says "Tag visible" when the cameras see it.
3. **HOLD the LEFT trigger** (about 1 second — you'll feel buzzing build up).
   A see-through blue "ghost" shows where the obstacle will appear. When the
   capture is stable, the real obstacle appears and the panel switches to READY.
   The panel tells you live why a capture isn't landing: **"Too far"** = step
   closer to the tag; **"Moving/turning too fast"** = hold your head still;
   **"Capturing 6/10"** = keep holding, it's collecting samples.
4. Fine-tune the obstacle position with the **thumbsticks** (left stick =
   slide, right stick = height + rotate). Hold the **left grip** for
   millimeter-precision. Overshot? **Press A twice** (within ~1 s) to zero the
   position offset, **B twice** for rotation — the double-press guards against
   a stray tap wiping your tuning. Fine-tuning only works before trials start
   or while paused; during walks the sticks are locked (the panel says so if
   you try). Every nudge is recorded in the data automatically.
5. Made a mess? **HOLD R-grip + LEFT trigger** to clear and place again.
6. **Starting somewhere other than the first trial?** (Participant arrives
   mid-protocol, or you are repeating a block.) **PRESS R-grip + X** to open
   the trial picker. Push the **left thumbstick left/right** to step one trial
   at a time, **up/down** to jump five at a time — the panel shows
   "Go to trial 12 (13/24)". **HOLD X** for ~1 second to confirm; you feel one
   long then two short buzzes in the left hand. R-grip + X again closes the
   picker without changing anything. While the picker is open the thumbsticks
   move the *trial number*, not the obstacle — close it before fine-tuning
   again.

### Check the pre-flight line before you hand over the headset

While you are in SETUP or READY the panel carries one extra line:

- **"Pre-flight: all clear"** (green) - nothing needs you.
- **"Pre-flight: N to check"** (amber) - something is worth a look, and the
  line underneath says what (for example *"Participant: P000 is the
  placeholder"*, *"Headset battery: 48% - may not last a long session"*,
  *"Sessions on headset: 44 on the headset - copy data to the PC soon"*).
- **"Pre-flight: N to fix"** (red) - something that would spoil the session:
  no trial list, data not being recorded, a controller missing, headset
  battery under 30%, storage nearly full, cameras not running.

Press the **right stick** (diagnostics view) to see all ten checks with their
values. The list is **advice, not a lock**: the app still lets you start, and
what the list said at the moment you started is written into the data.

## Starting the walks

7. Hand the headset to the participant (keep both controllers).
8. **HOLD BOTH triggers** for ~1 second → RUNNING. From here everything is
   automatic: the obstacle reacts as the participant walks, resets after each
   pass, and moves to the next trial. The panel hides during walks so the
   participant isn't distracted.

## During the walks (you hold the controllers)

- **Participant stumbled / walk fouled?** → **HOLD the RIGHT trigger** to redo
  that trial. It re-arms only after the participant walks clear of the
  obstacle — the panel says "waiting for walker to clear", and the controllers
  buzz + the panel says "re-armed" the moment they've backed off far enough
  (about half a meter beyond the trigger distance). **Redo works as many
  times as you need** — it only looks one-shot if the participant is still
  standing next to the obstacle.
- **Skip a trial?** → **HOLD R-grip + RIGHT trigger** to jump to the next
  trial without completing the current walk. (Going *backward* is web-console
  only — see below.)
- **Need to jump to a different trial mid-session?** → Pause first (Start),
  then **R-grip + X** opens the same trial picker described in step 6; **HOLD
  X** to confirm. Whatever walk was in progress is recorded as abandoned, and
  the skip counter goes up. The picker closes by itself if you resume while
  it's open (you'll feel the long dull "cancelled" buzz) — reopen it rather
  than assuming it's still there.
- **Break needed?** → **PRESS the menu button (Start)** to pause. Press again
  to resume. While paused you can also redo, or change the experimental
  condition (**HOLD R-grip + Start**).
- **Compare pose solvers?** (diagnostic, not part of the protocol) → **PRESS
  R-grip + Y** cycles the AprilTag rotation solver. The LEFT controller
  double-buzzes; the panel shows "Rot solver: …" whenever it's visible (during
  walks the panel is hidden unless diagnostics are on — the buzz is your
  confirmation). Works without the laptop/web console.

### Reading the buzzes (the panel is hidden during walks — this is your feedback)

The hand that buzzes is the hand whose finger did the action; the number of
pulses says which action. A **success buzz only ever means the action actually
happened** — if the system refused (wrong phase, no trial to skip to, etc.)
you feel one **long dull buzz** instead, never the success pattern.

| You feel | It means |
|---|---|
| Buzzing **building up** in one hand | You're mid-hold on that hand's action — keep holding |
| 1 short **left** | Place request accepted (capturing…) |
| 2 **long left** | **Obstacle actually placed** |
| 3 short **left** | Placement cleared (re-place mode) |
| 2 strong **both** | Trials started (or session reopened from Complete) |
| 2 short **right** | Redo armed |
| 3 short **right** | Skipped to next trial |
| 2 soft **left** | Trial picker opened |
| 1 **long** + 2 short **left** | Jumped to the trial you picked, or continued an earlier session (HOLD X) |
| 1 tiny tick while picking | You are at the first/last trial in the file |
| 3 soft **both** | Condition preset changed |
| 1 **long strong both** | **PAUSED** |
| 2 short **both** (softer) | Resumed |
| 3 strong **both**, unprompted | Walker cleared — trial re-armed (after a redo/skip) |
| 1 long **dull** buzz | **Refused / failed** — check the panel when you can |
| 1 tiny tick | Hold released early — nothing happened |

## Watching from the laptop (web console)

You don't need to wear the headset to see where the session is. With the
headset on USB:

```
adb forward tcp:8787 tcp:8787
```

then open **http://localhost:8787/** in a browser. The page shows the live
phase, **trial number**, condition, tag/occlusion/scan status, and has buttons
for Start/Pause/Redo/**Prev-Next trial** and the diagnostic toggles
(occlusion on/off, scan profile, **Rot solver** — cycles the AprilTag pose
solver for internal validation; the "Rot solver" status row shows the active
mode and configured tag size) used for on-device testing. It also works
over Wi-Fi via the headset's IP, port 8787.

## If the app closed in the middle of a session

A crash, a flat battery or an accidental quit no longer means starting the
trial list from the top. The app keeps a small bookmark of where the session
is.

1. Start the app again (charge or swap the headset first if that was the
   cause).
2. The SETUP panel shows **"Earlier session stopped at trial 37 (4 min
   ago)."** if it has a bookmark it trusts.
3. **Place the obstacle as usual** (steps 2-4 above). Placement is never
   restored from the bookmark - you always place and check it fresh.
4. In READY, **HOLD X** (left controller) for about a second. You feel one
   long then two short buzzes in the left hand and the panel shows trial 37.
   The redo and skip counts carry over.
5. Hand over the headset and **HOLD BOTH triggers** to start, as always. The
   walk that was interrupted is walked again.

Not what you want? Just start normally (HOLD BOTH triggers) and the offer is
dropped. The app only offers when it is safe to: **same participant ID, same
trial list, less than 3 hours ago, and the earlier session had not finished.**
If any of those is not true there is no offer - use the trial picker
(R-grip + X) to go to the trial you need instead.

The data for that visit is then in **two session folders** (before and after
the restart). Copy both; the second one records which folder it continues.

## Ending

- When all trials finish, the panel says **"All trials complete — please
  remove the headset."** Take the headset back; the data saved automatically
  (data is saved continuously — even a dead battery only loses the last second).
- The COMPLETE screen also shows how many trials / redos / skips the session
  had — jot those in the lab notebook.
- **Ended early by mistake, or need one more walk?** **HOLD BOTH triggers** on
  the COMPLETE screen to reopen the session. It comes back **paused** on the
  last trial with the obstacle still placed — skip to the trial you need
  (R-grip + RIGHT trigger, or the web console's Prev/Next), then press Start
  to resume.

## Per-participant setup (optional, from the computer)

With the headset plugged into the computer, put the participant's ID and trial
list on the device (ask the lab tech for the two files):

```
adb push participant.txt /sdcard/Android/data/<package>/files/participant.txt
adb push trial_conditions.csv /sdcard/Android/data/<package>/files/trial_conditions.csv
```

`participant.txt` = one line with the ID (e.g. `P014`). If you skip this, data
still saves under `P000` with a unique timestamp — write the real ID in the lab
notebook. **The SETUP panel shows the active participant ID and where it came
from — check it before starting trials.** Trial numbers may start at 0 or 1
(the session begins at the file's lowest number); duplicate or missing trial
numbers are flagged on the SETUP panel, and a numbering gap no longer ends the
session early — navigation simply steps over it.

### The trial CSV columns (no header row; `#` lines are comments)

| Col | Meaning |
|---|---|
| 1 | Trial number (0-based) |
| 2 | **Does the obstacle perturb at all** this trial? `true`/`false` |
| 3 | Direction: `true` = toward the participant, `false` = away |
| 4 | Trigger distance (m) — how close the participant gets before it moves |
| 5 | Perturbation distance (m) — how far it moves |

There is **no up/down or axis column**: the perturbation is always horizontal,
along the walking direction set by the tag (see step 0).

### The files the headset saves

Every app launch creates a folder under
`Android/data/<package>/files/Sessions/` with three files: `session.log` and
`session.json` (debug info) and **`<participant>_<timestamp>.csv` — the
experiment data; this is the file the analyst needs.** Folders from idle
launches are harmless to delete.

**Copy sessions to the PC regularly.** Until they are copied, the headset is
the only place the data exists. The headset tidies up after itself, but only
idle launches: beyond the newest 50 folders it removes those with no walks in
them, and **never a folder that holds walk data**. The pre-flight line reminds
you when sessions are piling up.

*Builds made before 2026-12-13 are not that careful: they delete the oldest
folders whatever is in them. If the headset still runs one of those, copy the
sessions off before anything else.*

## If something looks wrong

| Problem | Fix |
|---|---|
| "Look at the tag" won't go away | Move closer (<1 m), clean the headset cameras, add light, flatten the tag |
| Placement keeps failing | Hold your head steadier during the 1-second capture; step slightly back |
| Obstacle is in the wrong spot | R-grip + LEFT trigger (hold) to re-place, or nudge with thumbsticks |
| Nothing responds | Check controller batteries; the panel's diagnostics view (press right-stick) shows system status |
| Started trials too early | Press Start to pause, fix things, press Start to resume |
| App closed / headset died mid-session | Relaunch, place the obstacle, HOLD X in READY - see "If the app closed in the middle of a session" |

## Changing experimental conditions (A/B testing)

**HOLD R-grip + Start** cycles between the configured conditions (works in
SETUP, READY, or PAUSED — never mid-walk). The active condition shows on the
panel's top line and is recorded in the data automatically.

The build ships three conditions:

| Preset | Behavior |
|---|---|
| **A** | Obstacle stays locked during walks; any tracking correction is applied as a snap *between* trials (default). |
| **B** | Obstacle **gradually glides** toward the corrected position, including during walks ("rolls back into place"). |
| **C** | Obstacle snaps to every raw tag detection — jittery, **diagnostic only**, not for participants. |

Ask the lab tech to add more: Unity Inspector → "Obstacle Placement System" →
Obstacle Placement Controller → Presets list.
