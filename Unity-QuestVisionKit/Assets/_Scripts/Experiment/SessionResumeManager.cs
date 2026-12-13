using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using QuestBuild;
using UnityEngine;

/// <summary>
/// Crash recovery, first version ("resume-lite").
///
/// WHAT IT DOES
///   - Once trials have started, keeps a tiny checkpoint on the headset
///     (<c>persistentDataPath/session_checkpoint.txt</c>): which trial is
///     loaded, the redo/skip counters, the participant and the trial list's
///     fingerprint. Rewritten at every trial load and phase change.
///   - At the next launch, if that checkpoint shows a session that was cut
///     short (still Running/Paused), for the SAME participant and the SAME
///     trial list, recently - it OFFERS to continue at that trial. The offer
///     appears on the Setup/Ready panel; the operator accepts with HOLD X once
///     the obstacle is placed, or ignores it and starts normally.
///
/// WHAT IT DOES NOT DO
///   - It does not restore the obstacle's placement or the spatial anchor
///     (anchor-persistence resume was rejected on 2026-08-04). The operator
///     places the obstacle from the floor tag as at any session start.
///   - It never jumps trials by itself. A surprise jump would start a
///     participant mid-protocol unnoticed, so continuing is always a
///     deliberate hold.
///
/// WIRING: none. The component adds itself after scene load when the scene
/// has a <see cref="SessionFlowController"/> (same self-bootstrapping pattern
/// as the dev session log), so neither experiment scene needs editing and
/// the two stay in step.
///
/// DATA: each launch writes a NEW experiment CSV as always. A continued
/// session is therefore two CSVs; this one records the link in
/// <c>session_event subtype=session_resume</c> (see SessionLoggerSchema.md).
/// </summary>
[DisallowMultipleComponent]
public sealed class SessionResumeManager : MonoBehaviour
{
    public const string CheckpointFileName = "session_checkpoint.txt";

    /// <summary>An earlier session older than this is never offered. Sessions
    /// run 45-90 min, so anything older is a different visit.</summary>
    public const double MaxResumeAgeHours = 3.0;

    public static SessionResumeManager Instance { get; private set; }

    private SessionFlowController _flow;
    private TrialSequencer _sequencer;
    private TrialLoader _loader;
    private ObstaclePlacementController _placement;

    // Previous launch's checkpoint, read once at boot before anything is written.
    private SessionCheckpoint _previous;
    private string _previousReadError;     // null = read fine or no file
    private bool _previousFileExisted;

    private bool _evaluated;
    private ResumeVerdict _verdict = ResumeVerdict.NoCheckpoint;
    private double _offerAgeMinutesAtBoot = -1;
    private float _evaluatedAtRealtime;
    private bool _offerResolved;           // accepted or declined this launch
    private float _nextEvaluateTime;

    // Checkpoint writing for THIS launch.
    private bool _trialsStartedThisLaunch;
    private bool _dirty;
    private int _writeSequence;
    private int _lastWrittenSequence;
    private readonly object _writeLock = new object();
    private string _checkpointPath;
    private string _gitSha = "";

    // ---- public surface (HUD + controls) ----

    /// <summary>True while an earlier session can still be continued: the
    /// check passed, the operator has not answered yet, and trials have not
    /// started in this launch.</summary>
    public bool HasOffer
        => _evaluated && _verdict == ResumeVerdict.Offer && !_offerResolved && !_trialsStartedThisLaunch
           && _flow != null && (_flow.Phase == SessionPhase.Setup || _flow.Phase == SessionPhase.Ready);

    /// <summary>Raw CSV trial number the earlier session stopped at.</summary>
    public int OfferTrialNumber => _previous != null ? _previous.TrialNumber : 0;

    /// <summary>Whole minutes since the earlier session's last checkpoint.</summary>
    public int OfferAgeMinutes
    {
        get
        {
            if (_offerAgeMinutesAtBoot < 0) return 0;
            double now = _offerAgeMinutesAtBoot + (Time.realtimeSinceStartup - _evaluatedAtRealtime) / 60.0;
            return Mathf.Max(0, (int)Math.Round(now));
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        try
        {
            if (Instance != null) return;
            // Only experiment scenes have a session flow; sample scenes get nothing.
            if (FindAnyObjectByType<SessionFlowController>() == null) return;
            var go = new GameObject("[SessionResumeManager]");
            go.AddComponent<SessionResumeManager>();
        }
        catch (Exception e)
        {
            // Recovery support must never break a launch.
            Debug.LogWarning($"[SessionResume] Bootstrap failed (crash recovery inactive): {e.Message}");
        }
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;

        _flow = FindAnyObjectByType<SessionFlowController>();
        _sequencer = FindAnyObjectByType<TrialSequencer>();
        _loader = FindAnyObjectByType<TrialLoader>();
        _placement = FindAnyObjectByType<ObstaclePlacementController>();

        _checkpointPath = Path.Combine(Application.persistentDataPath, CheckpointFileName);
        try { _gitSha = BuildInfo.Load().gitSha ?? ""; } catch { _gitSha = ""; }

        ReadPreviousCheckpoint();
    }

    private void OnEnable()
    {
        if (Instance != this) return;
        if (_flow != null) _flow.OnPhaseChanged += HandlePhaseChanged;
        if (_sequencer != null) _sequencer.OnTrialLoaded += HandleTrialLoaded;
    }

    private void OnDisable()
    {
        if (_flow != null) _flow.OnPhaseChanged -= HandlePhaseChanged;
        if (_sequencer != null) _sequencer.OnTrialLoaded -= HandleTrialLoaded;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---- boot: read + judge the previous launch's checkpoint ----

    private void ReadPreviousCheckpoint()
    {
        try
        {
            if (!File.Exists(_checkpointPath)) return;
            _previousFileExisted = true;
            string text = File.ReadAllText(_checkpointPath);
            if (!SessionCheckpoint.TryParse(text, out _previous, out _previousReadError))
                _previous = null;
        }
        catch (Exception e)
        {
            _previous = null;
            _previousReadError = "read_failed";
            Debug.LogWarning($"[SessionResume] Could not read the checkpoint: {e.Message}");
        }
    }

    private void Update()
    {
        if (_evaluated || Time.unscaledTime < _nextEvaluateTime) return;
        _nextEvaluateTime = Time.unscaledTime + 0.5f;

        // The verdict needs the current trial list's fingerprint, which exists
        // only once the CSV has loaded (a few frames after scene start).
        if (_loader == null || _loader.MissingData) return;
        EvaluateOffer();
    }

    private void EvaluateOffer()
    {
        _evaluated = true;
        _evaluatedAtRealtime = Time.realtimeSinceStartup;

        if (!_previousFileExisted)
        {
            _verdict = ResumeVerdict.NoCheckpoint;
        }
        else if (_previous == null)
        {
            _verdict = ResumeVerdict.Unreadable;
        }
        else
        {
            string participant = SessionLogger.Instance != null ? SessionLogger.Instance.ParticipantId : "";
            _verdict = SessionResumeRules.Evaluate(
                _previous, participant, _loader.Fingerprint, DateTime.UtcNow, MaxResumeAgeHours,
                n => _loader.TrialConditions.ContainsKey(n),
                out _offerAgeMinutesAtBoot);
        }

        // One row per launch saying whether a continue-offer was made and why
        // not - "no offer" must be explainable from the data alone.
        string detail = "verdict=" + _verdict;
        if (_previous != null)
        {
            detail += string.Format(CultureInfo.InvariantCulture,
                ";prev_session={0};prev_phase={1};prev_trial={2};prev_saved_utc={3};age_min={4:F1}",
                _previous.SessionId, _previous.Phase, _previous.TrialNumber, _previous.SavedUtc, _offerAgeMinutesAtBoot);
        }
        else if (_previousReadError != null)
        {
            detail += ";read_error=" + _previousReadError;
        }
        Log("resume_check", detail);
        Debug.Log($"[SessionResume] {detail}");
    }

    // ---- operator answer ----

    /// <summary>
    /// Continue the earlier session: seek to its trial (disarmed, through the
    /// same <see cref="SessionFlowController.SeekToTrial"/> the trial picker
    /// uses) and carry its redo/skip counters over. Ready phase only - the
    /// obstacle must be placed first. Returns whether it happened.
    /// </summary>
    public bool AcceptOffer()
    {
        if (!HasOffer || _flow == null || _previous == null) return false;
        if (_flow.Phase != SessionPhase.Ready) return false;

        int trial = _previous.TrialNumber;
        if (!_flow.SeekToTrial(trial)) return false;   // HUDs its own reason

        _flow.RestoreCounters(_previous.RedoCount, _previous.SkipCount);
        _offerResolved = true;

        Log("session_resume", string.Format(CultureInfo.InvariantCulture,
            "prev_session={0};trial={1};prev_phase={2};prev_saved_utc={3};age_min={4};redo={5};skip={6}",
            _previous.SessionId, trial, _previous.Phase, _previous.SavedUtc, OfferAgeMinutes,
            _previous.RedoCount, _previous.SkipCount));
        Debug.Log($"[SessionResume] Continuing earlier session {_previous.SessionId} at trial {trial}.");
        return true;
    }

    // ---- this launch: keep the checkpoint current ----

    private void HandlePhaseChanged(SessionPhase prev, SessionPhase next)
    {
        if (next == SessionPhase.Running && !_trialsStartedThisLaunch)
        {
            // Starting without answering the offer IS the answer: declined.
            if (_evaluated && _verdict == ResumeVerdict.Offer && !_offerResolved)
            {
                _offerResolved = true;
                Log("resume_declined", string.Format(CultureInfo.InvariantCulture,
                    "prev_session={0};prev_trial={1};started_at_trial={2}",
                    _previous != null ? _previous.SessionId : "", OfferTrialNumber,
                    _sequencer != null ? _sequencer.CurrentTrialIndex : 0));
            }
            _trialsStartedThisLaunch = true;
        }
        _dirty = true;
    }

    private void HandleTrialLoaded(TrialCondition condition) => _dirty = true;

    // End of frame, not in the event handlers: redo/skip counters are bumped
    // AFTER the trial-loaded event fires, and several events can land in one
    // frame (a jump = load + phase bookkeeping). One write, final values.
    private void LateUpdate()
    {
        if (!_dirty) return;
        _dirty = false;
        // Nothing is written until trials start in THIS launch, so an
        // unanswered offer from the previous launch survives a second crash
        // during setup.
        if (!_trialsStartedThisLaunch) return;
        WriteCheckpoint(synchronous: false);
    }

    private void OnApplicationPause(bool paused)
    {
        // Headset doffed / app backgrounded: the OS may kill us next. Make
        // sure the latest state is on disk before that can happen.
        if (paused && _trialsStartedThisLaunch) WriteCheckpoint(synchronous: true);
    }

    private void WriteCheckpoint(bool synchronous)
    {
        if (_flow == null || _sequencer == null) return;

        var cp = new SessionCheckpoint
        {
            SessionId = SafeSessionId(),
            ParticipantId = SessionLogger.Instance != null ? SessionLogger.Instance.ParticipantId : "",
            TrialFingerprint = _loader != null ? _loader.Fingerprint : "",
            Phase = _flow.Phase.ToString(),
            TrialsStarted = _trialsStartedThisLaunch,
            TrialNumber = _sequencer.CurrentTrialIndex,
            TrialPosition = _flow.TrialPositionOf(_sequencer.CurrentTrialIndex),
            TrialCount = _flow.TrialCount,
            RedoCount = _flow.RedoCount,
            SkipCount = _flow.SkipCount,
            SavedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            GitSha = _gitSha,
            Preset = _placement != null ? _placement.CurrentPresetName : "",
        };
        string text = cp.Serialize();
        int sequence = ++_writeSequence;
        string path = _checkpointPath;

        if (synchronous) WriteFile(path, text, sequence);
        else Task.Run(() => WriteFile(path, text, sequence));   // ~300 bytes; off the main thread anyway
    }

    // Any thread. Whole-file replace via a temp file so a crash mid-write
    // leaves either the old checkpoint or the new one, never half of each
    // (and a half-written temp file has no end marker, so it is rejected).
    private void WriteFile(string path, string text, int sequence)
    {
        try
        {
            lock (_writeLock)
            {
                if (sequence < _lastWrittenSequence) return;   // a newer state already landed
                string temp = path + ".tmp";
                File.WriteAllText(temp, text);
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
                _lastWrittenSequence = sequence;
            }
        }
        catch (Exception e)
        {
            // Debug.Log is thread-safe. Never let recovery bookkeeping throw.
            Debug.LogWarning($"[SessionResume] Checkpoint write failed (swallowed): {e.Message}");
        }
    }

    private static string SafeSessionId()
    {
        try { return SessionPaths.SessionId; }
        catch { return ""; }
    }

    private static void Log(string subtype, string detail)
    {
        if (SessionLogger.Instance != null)
            SessionLogger.Instance.Enqueue(LogEvent.SessionEvent(subtype, detail));
    }
}
