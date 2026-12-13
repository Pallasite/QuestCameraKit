using System;
using UnityEngine;

/// <summary>Where the session currently is. Controls and HUD guidance gate on this.</summary>
public enum SessionPhase
{
    /// <summary>Calibrating: obstacle not yet placed (or placement cleared).</summary>
    Setup,
    /// <summary>Placed + trial data loaded; finesse-tune, then Start trials.</summary>
    Ready,
    /// <summary>Participant walks; trial loop armed and advancing.</summary>
    Running,
    /// <summary>Loop held (participant break); obstacle disarmed.</summary>
    Paused,
    /// <summary>All trials done.</summary>
    Complete,
}

/// <summary>
/// The session phase machine: Setup -> Ready -> Running -> Paused -> Complete.
/// Owns trial-loop arming EXCLUSIVELY (replaces the retired TrialLoopActivator,
/// removed 2026-12, whose arm-on-placement behavior let proximity trials fire while the
/// experimenter was still finesse-tuning next to the obstacle).
///
/// Key rules:
///   - Ready requires placement AND trial data; Running requires an explicit
///     <see cref="StartTrials"/> (a deliberate hold on the controls surface).
///   - <see cref="RedoTrial"/> never leaves the obstacle armed while Paused, and
///     while Running it waits for the walker to clear the trigger radius before
///     re-arming (a redo with someone standing inside the radius would re-fire
///     the perturbation on the next frame).
///   - <c>OnSequenceComplete</c> is honored only in Running/Paused — a 1-based
///     participant CSV makes trial index 0 miss at boot, which fires
///     sequence-complete spuriously and must not brick the session.
///
/// Every transition is logged (`session_event subtype=phase_change`) so the CSV
/// carries the full session timeline. All actions are public methods — the
/// in-headset chords call them today; a web console can call them later.
/// </summary>
[DisallowMultipleComponent]
public sealed class SessionFlowController : MonoBehaviour
{
    [Header("Wiring (auto-resolved if empty)")]
    [SerializeField] private ObstaclePlacementController placement;
    [SerializeField] private TrialSequencer trialSequencer;
    [SerializeField] private ObstacleController obstacleController;
    [SerializeField] private TrialLoader trialLoader;

    [Header("Behavior")]
    [Tooltip("After a redo while Running, re-arm only once the walker is this far beyond the trigger radius (m).")]
    [SerializeField] private float redoClearanceMarginMeters = 0.5f;

    // ---- public surface (chords + future web console) ----

    public SessionPhase Phase { get; private set; } = SessionPhase.Setup;

    /// <summary>(previousPhase, newPhase) on every transition.</summary>
    public event Action<SessionPhase, SessionPhase> OnPhaseChanged;

    public bool CanPlace => Phase == SessionPhase.Setup;
    public bool CanRecapture => Phase == SessionPhase.Ready;
    public bool CanStartTrials => Phase == SessionPhase.Ready;
    public bool CanRedo => Phase == SessionPhase.Running || Phase == SessionPhase.Paused;
    public bool CanPauseResume => Phase == SessionPhase.Running || Phase == SessionPhase.Paused;
    public bool CanChangeConfig => Phase == SessionPhase.Setup || Phase == SessionPhase.Ready || Phase == SessionPhase.Paused;
    public bool IsPaused => Phase == SessionPhase.Paused;
    public bool CanLeaveComplete => Phase == SessionPhase.Complete;
    /// <summary>Absolute trial seek is a between-walks action: set the starting
    /// trial before StartTrials, or move to any trial while paused. Never mid-walk.</summary>
    public bool CanSeekTrial => Phase == SessionPhase.Ready || Phase == SessionPhase.Paused;

    /// <summary>Manual redos this session (HUD status counter).</summary>
    public int RedoCount { get; private set; }
    /// <summary>Manual trial jumps (next/previous) this session (HUD status counter).</summary>
    public int SkipCount { get; private set; }

    /// <summary>
    /// True when the loaded trial corresponds to a walk that has actually been
    /// armed. False for the boot-time Initial load before StartTrials, for a
    /// Ready-phase seek, and after LeaveComplete reopens on the last trial - in
    /// all three, a walk_event start row exists for a walk that never ran.
    ///
    /// Phase alone cannot answer this: LeaveComplete jumps BEFORE transitioning
    /// to Paused, so "Paused" does not imply a walk was interrupted. Consumers
    /// (the walk logger, the skip counter) key off this instead, or they
    /// fabricate an abandoned walk on the reopen-then-navigate path.
    ///
    /// Deliberately NOT cleared by Pause() - a paused walk is still in flight,
    /// which is what makes a mid-session paused seek correctly count as abandoned.
    /// </summary>
    public bool WalkInFlight { get; private set; }

    /// <summary>True while a Running-phase redo is waiting for the walker to clear the trigger radius.</summary>
    public bool WaitingForRedoClearance => _waitingForRedoClearance;

    private IHudTransientSink _hud;
    private bool _hudSearched;
    private bool _waitingForRedoClearance;
    private Transform _cameraRef;

    private void Awake()
    {
        if (!placement) placement = FindAnyObjectByType<ObstaclePlacementController>();
        if (!trialSequencer) trialSequencer = FindAnyObjectByType<TrialSequencer>();
        if (!obstacleController) obstacleController = FindAnyObjectByType<ObstacleController>();
        if (!trialLoader) trialLoader = FindAnyObjectByType<TrialLoader>();
    }

    private void OnEnable()
    {
        if (trialSequencer != null)
        {
            trialSequencer.OnTrialLoaded += HandleTrialLoaded;
            trialSequencer.OnSequenceComplete += HandleSequenceComplete;
        }
        // First subscriber this event has ever had: a missing/unparseable CSV
        // used to surface only in logcat, presenting in-headset as "placement
        // isn't working" (Ready simply never came).
        if (trialLoader != null) trialLoader.OnDataError += HandleTrialDataError;
    }

    private void OnDisable()
    {
        if (trialSequencer != null)
        {
            trialSequencer.OnTrialLoaded -= HandleTrialLoaded;
            trialSequencer.OnSequenceComplete -= HandleSequenceComplete;
        }
        if (trialLoader != null) trialLoader.OnDataError -= HandleTrialDataError;
    }

    private void HandleTrialDataError(string error)
    {
        Debug.LogError($"[SessionFlow] Trial CSV error: {error}");
        Hud($"<color=#FF2FB9><b>TRIAL CSV ERROR</b></color>\n{error}", 12f);
        Log("trial_csv_error", error);
    }

    private void Start()
    {
        Log("phase_change", $"from=boot;to={Phase};reason=scene_start");
    }

    private void Update()
    {
        switch (Phase)
        {
            case SessionPhase.Setup:
                if (ReadyConditionsMet()) TransitionTo(SessionPhase.Ready, "placed_and_data_loaded");
                break;

            case SessionPhase.Ready:
                // Recapture / config change cleared the placement -> back to Setup.
                if (placement != null && !placement.IsPlaced) TransitionTo(SessionPhase.Setup, "placement_cleared");
                break;

            case SessionPhase.Running:
                if (_waitingForRedoClearance && PlayerClearOfTrigger())
                {
                    _waitingForRedoClearance = false;
                    obstacleController?.ArmObstacle();
                    // Field test: the clearance guard read as "redo did nothing".
                    // Longer transient + a pulse so re-arm registers without
                    // looking at the panel.
                    Hud("Walker clear — trial re-armed", 4.5f);
                    PulseControllers();
                }
                break;
        }
    }

    // ---- public actions ----

    /// <summary>Ready -> Running. The explicit gate that arms the trial loop.
    /// Returns false (with a HUD hint) when refused — callers use the return
    /// to pick success vs refusal feedback, so it must reflect what happened.</summary>
    public bool StartTrials()
    {
        if (Phase != SessionPhase.Ready)
        {
            Hud(Phase == SessionPhase.Setup ? "Place the obstacle first" : "Trials already started");
            return false;
        }
        if (obstacleController == null) return false;

        obstacleController.AutoReset = true;
        obstacleController.TrialSequenceActive = true;
        obstacleController.ArmObstacle();
        WalkInFlight = true;   // from here, a loaded trial means a real walk
        TransitionTo(SessionPhase.Running, "start_trials");
        return true;
    }

    /// <summary>Running -> Paused: disarm so nothing triggers/resets/advances.</summary>
    public bool Pause()
    {
        if (Phase != SessionPhase.Running) return false;
        _waitingForRedoClearance = false;
        obstacleController?.DisarmObstacle();
        TransitionTo(SessionPhase.Paused, "pause");
        return true;
    }

    /// <summary>Paused -> Running: re-arm.</summary>
    public bool Resume()
    {
        if (Phase != SessionPhase.Paused) return false;
        obstacleController?.ArmObstacle();
        TransitionTo(SessionPhase.Running, "resume");
        return true;
    }

    public bool TogglePauseResume()
    {
        if (Phase == SessionPhase.Running) return Pause();
        if (Phase == SessionPhase.Paused) return Resume();
        return false;
    }

    /// <summary>
    /// Complete -> Paused. Field test: Complete was a terminal state — a CSV
    /// numbering hole that fired sequence-complete early, or a legitimately
    /// finished session that needed one more walk, both required killing the
    /// app (losing placement). Reopens DISARMED with the last trial in the CSV
    /// loaded, so the operator can navigate trials and Resume deliberately.
    /// </summary>
    public bool LeaveComplete()
    {
        if (Phase != SessionPhase.Complete) return false;
        if (trialSequencer == null || obstacleController == null || trialLoader == null) return false;
        if (!trialSequencer.JumpToTrial(trialLoader.MaxTrialNumber)) return false;

        // JumpToTrial's ResetForRedo re-arms; Paused must stay disarmed.
        obstacleController.DisarmObstacle();
        obstacleController.TrialSequenceActive = true;
        _waitingForRedoClearance = false;
        // Reopened on the last trial, but no walk is in flight - the seek and
        // skip paths must not log this as an abandoned walk.
        WalkInFlight = false;
        TransitionTo(SessionPhase.Paused, "leave_complete");
        Hud($"Reopened at trial {trialLoader.MaxTrialNumber} — paused. Navigate trials, then Start to resume.", 5f);
        return true;
    }

    /// <summary>
    /// Re-run the current trial after a fouled walk. Safe under both phases:
    /// stays disarmed while Paused; while Running, waits for trigger-radius
    /// clearance before re-arming (see class docs).
    /// </summary>
    public bool RedoTrial()
    {
        if (!CanRedo)
        {
            Hud("Redo is available once trials are running");
            return false;
        }
        if (trialSequencer == null || obstacleController == null) return false;

        int index = trialSequencer.CurrentTrialIndex;
        trialSequencer.RedoCurrentTrial();  // resets pivot + re-arms + reloads the same condition

        if (Phase == SessionPhase.Paused)
        {
            // ResetForRedo unconditionally re-armed; pause must stay disarmed.
            obstacleController.DisarmObstacle();
            Hud($"Trial {index} reset — still paused");
        }
        else if (!PlayerClearOfTrigger())
        {
            obstacleController.DisarmObstacle();
            _waitingForRedoClearance = true;
            Hud("Redo — waiting for walker to clear the obstacle", 4.5f);
        }
        else
        {
            Hud($"Trial {index} re-armed");
        }

        RedoCount++;
        Log("trial_redo", $"index={index};phase={Phase}");
        return true;
    }

    /// <summary>Skip forward to the next trial without completing the current walk.</summary>
    public bool NextTrial() => JumpBy(+1);

    /// <summary>Step back to the previous trial (e.g. to re-run an earlier condition).</summary>
    public bool PreviousTrial() => JumpBy(-1);

    // Manual trial navigation. Field test: the only way to advance was a
    // completed walk, and there was no way back at all. Same availability and
    // post-load gating as RedoTrial: never armed while Paused; while Running,
    // wait for the walker to clear the trigger radius before re-arming.
    // Steps to the nearest EXISTING trial number in the chosen direction, so a
    // numbering gap in the CSV can't wall off the rest of the sequence.
    private bool JumpBy(int delta)
    {
        if (!CanRedo)
        {
            Hud("Trial navigation is available once trials are running");
            return false;
        }
        if (trialSequencer == null || obstacleController == null) return false;

        int from = trialSequencer.CurrentTrialIndex;
        if (!trialSequencer.TryGetAdjacentTrial(from, delta, out int to))
        {
            Hud(delta > 0 ? $"No trial after {from} in the CSV" : $"No trial before {from} in the CSV");
            return false;
        }
        if (!trialSequencer.JumpToTrial(to))
        {
            Hud($"No trial {to} in the CSV");
            return false;
        }

        if (Phase == SessionPhase.Paused)
        {
            obstacleController.DisarmObstacle();
            Hud($"Trial {to} loaded — still paused");
        }
        else if (!PlayerClearOfTrigger())
        {
            obstacleController.DisarmObstacle();
            _waitingForRedoClearance = true;
            Hud($"Trial {to} — waiting for walker to clear the obstacle");
        }
        else
        {
            Hud($"Trial {to} armed");
        }

        SkipCount++;
        Log("trial_skip", $"from={from};to={to};phase={Phase}");
        return true;
    }

    /// <summary>Raw CSV trial number currently loaded (0 when no sequencer).</summary>
    public int CurrentTrialNumber => trialSequencer != null ? trialSequencer.CurrentTrialIndex : 0;

    /// <summary>
    /// Crash recovery only (<see cref="SessionResumeManager.AcceptOffer"/>):
    /// carry the redo/skip counters of the session being continued into this
    /// launch, so the Complete screen's totals cover the whole visit. Allowed
    /// only before trials start - the counters are otherwise owned by the
    /// actions above. Display state only; arms nothing, moves nothing.
    /// </summary>
    public bool RestoreCounters(int redoCount, int skipCount)
    {
        if (Phase != SessionPhase.Setup && Phase != SessionPhase.Ready) return false;
        RedoCount = Mathf.Max(0, redoCount);
        SkipCount = Mathf.Max(0, skipCount);
        return true;
    }

    /// <summary>Nearest EXISTING trial number in a direction; gap-correct. Pass-through
    /// so control surfaces drive trials through this class alone.</summary>
    public bool TryGetAdjacentTrial(int from, int direction, out int to)
    {
        to = from;
        return trialSequencer != null && trialSequencer.TryGetAdjacentTrial(from, direction, out to);
    }

    /// <summary>1-based display position of a raw trial number, and the total row
    /// count. Pass-throughs so control surfaces render "n of M" without their own
    /// TrialLoader reference.</summary>
    public int TrialPositionOf(int trialNumber)
        => trialLoader != null ? trialLoader.PositionOf(trialNumber) : 0;
    public int TrialCount => trialLoader != null ? trialLoader.TrialCount : 0;

    /// <summary>
    /// Absolute seek to any trial in the CSV, allowed while Ready or Paused
    /// (see <see cref="CanSeekTrial"/>). Unlike <see cref="NextTrial"/> this is
    /// not a step, and it only counts as a skip when it abandons a live walk.
    ///
    /// Always leaves the obstacle DISARMED. JumpToTrial calls ResetForRedo,
    /// whose last act is IsArmed = true, and ObstacleController's proximity
    /// branch is not gated on TrialSequenceActive - so in Ready, where the
    /// operator is standing inside the trigger radius finesse-tuning, an armed
    /// obstacle would perturb in their face, latch HasMoved, and silently void
    /// the first real walk of the session. LeaveComplete disarms for the same
    /// reason; do not "simplify" this to match JumpBy's Paused-only disarm.
    /// </summary>
    public bool SeekToTrial(int trialNumber)
    {
        if (!CanSeekTrial)
        {
            Hud("Trial picker works when Ready or Paused");
            return false;
        }
        if (trialSequencer == null || obstacleController == null) return false;

        int from = trialSequencer.CurrentTrialIndex;
        bool wasLive = WalkInFlight;

        if (!trialSequencer.JumpToTrial(trialNumber))
        {
            Hud($"No trial {trialNumber} in the CSV");
            return false;
        }

        obstacleController.DisarmObstacle();
        _waitingForRedoClearance = false;

        // Only a seek that walked away from a live walk is a protocol skip; the
        // operator copies this count into the lab notebook.
        if (wasLive) SkipCount++;

        Hud(Phase == SessionPhase.Ready
            ? $"Trial {trialNumber} loaded — HOLD BOTH triggers to start"
            : $"Trial {trialNumber} loaded — still paused");
        Log("trial_seek", $"from={from};to={trialNumber};phase={Phase};abandoned={(wasLive ? 1 : 0)}");
        return true;
    }

    // ---- event handlers ----

    private void HandleTrialLoaded(TrialCondition condition)
    {
        // Per-trial re-arm, but only while actually Running and not holding for
        // redo clearance. (Setup/Ready/Paused loads must never arm.)
        if (Phase == SessionPhase.Running && !_waitingForRedoClearance)
        {
            obstacleController?.ArmObstacle();
        }

        // A Running load is a real walk in flight; Ready/Paused loads (boot,
        // seek, reopen) are not. See WalkInFlight.
        if (Phase == SessionPhase.Running) WalkInFlight = true;
    }

    private void HandleSequenceComplete()
    {
        if (Phase == SessionPhase.Running || Phase == SessionPhase.Paused)
        {
            if (obstacleController != null)
            {
                obstacleController.DisarmObstacle();
                obstacleController.TrialSequenceActive = false;
            }
            _waitingForRedoClearance = false;
            WalkInFlight = false;
            TransitionTo(SessionPhase.Complete, "sequence_complete");
            Hud("<b>All trials complete</b> — session done");
        }
        else
        {
            // Boot-time fire = the loaded CSV has no trial at index 0 (likely
            // 1-based numbering). Warn loudly instead of silently completing.
            Debug.LogWarning("[SessionFlow] OnSequenceComplete outside Running/Paused — " +
                             "trial_conditions.csv probably has no trial number 0 (1-based file?). Ignored.");
            Hud("<color=#FF2FB9>Trial CSV has no trial 0 — check numbering</color>");
            Log("phase_change", $"from={Phase};to={Phase};reason=sequence_complete_ignored");
        }
    }

    // ---- internals ----

    private bool ReadyConditionsMet()
        => placement != null && placement.IsPlaced
           && trialLoader != null && !trialLoader.MissingData;

    private bool PlayerClearOfTrigger()
    {
        var pivot = obstacleController != null ? obstacleController.PerturbationPivot : null;
        var cam = CameraRef();
        if (pivot == null || cam == null) return true;   // nothing to guard against

        float trigger = trialSequencer != null && trialSequencer.CurrentTrial != null
            ? trialSequencer.CurrentTrial.TriggerDistance
            : 1f;

        // Same XZ-plane projection the ObstacleController's trigger check uses.
        Vector3 playerXZ = new Vector3(cam.position.x, pivot.position.y, cam.position.z);
        return Vector3.Distance(playerXZ, pivot.position) > trigger + redoClearanceMarginMeters;
    }

    private Transform CameraRef()
    {
        if (!_cameraRef && Camera.main) _cameraRef = Camera.main.transform;
        return _cameraRef;
    }

    private void TransitionTo(SessionPhase next, string reason)
    {
        if (next == Phase) return;
        var prev = Phase;
        Phase = next;
        Log("phase_change", $"from={prev};to={next};reason={reason}");
        Debug.Log($"[SessionFlow] {prev} -> {next} ({reason})");
        OnPhaseChanged?.Invoke(prev, next);
    }

    private static void Log(string subtype, string detail)
    {
        if (SessionLogger.Instance != null)
            SessionLogger.Instance.Enqueue(LogEvent.SessionEvent(subtype, detail));
    }

    private void Hud(string msg, float seconds = 3f)
    {
        if (!_hudSearched) { _hud = HudSink.Find(); _hudSearched = true; }
        _hud?.ShowTransient(msg, seconds);
    }

    // Re-arm signature: three strong pulses on BOTH hands. Deliberately unlike
    // any of the controls surface's per-action patterns (those are 1-3 pulses
    // on the acting hand only) — this is the one unsolicited buzz in the
    // system, and mid-walk it is the operator's only channel.
    private void PulseControllers()
    {
        StartCoroutine(RearmPulseCo());
    }

    private System.Collections.IEnumerator RearmPulseCo()
    {
        for (int i = 0; i < 3; i++)
        {
            OVRInput.SetControllerVibration(1f, 0.7f, OVRInput.Controller.LTouch);
            OVRInput.SetControllerVibration(1f, 0.7f, OVRInput.Controller.RTouch);
            yield return new WaitForSecondsRealtime(0.08f);
            StopControllerVibration();
            if (i < 2) yield return new WaitForSecondsRealtime(0.1f);
        }
    }

    private void StopControllerVibration()
    {
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
    }
}
