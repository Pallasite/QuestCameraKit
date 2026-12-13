using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Meta.XR;
using QuestBuild;
using UnityEngine;

/// <summary>
/// Pre-flight checklist, first version.
///
/// Gathers the facts that decide whether a session should start - trial list,
/// participant ID, data recording, batteries, free storage, how many sessions
/// are still on the headset, display rate, cameras, build identity - into one
/// list, judged by <see cref="PreflightEvaluator"/>.
///
///   - SHOWN on the Setup and Ready panel: a one-line summary plus the lines
///     that need attention; the full list is in the diagnostics view
///     (right-stick click).
///   - LOGGED once when trials start: <c>session_event subtype=preflight</c>,
///     so every session's data records the state it started in.
///   - ADVISORY: it never blocks Start-trials. (Whether a Fail should block is
///     an open decision - see Docs/SessionHandoff, 2026-12-12 update.)
///
/// WIRING: none. Adds itself after scene load when the scene has a
/// <see cref="SessionFlowController"/>, like <see cref="SessionResumeManager"/>.
/// Sampling runs once a second and only in Setup/Ready - nothing is measured
/// while a participant is walking.
/// </summary>
[DisallowMultipleComponent]
public sealed class PreflightMonitor : MonoBehaviour
{
    public static PreflightMonitor Instance { get; private set; }

    private const float SampleIntervalSeconds = 1f;
    /// <summary>Storage and folder counts touch the file system - sample them less often.</summary>
    private const float SlowSampleIntervalSeconds = 10f;
    private const int MaxProblemLinesOnPanel = 3;

    private SessionFlowController _flow;
    private TrialLoader _loader;
    private XRDisplayConfigurator _display;
    private PassthroughCameraAccess[] _cameras;

    private readonly PreflightInputs _inputs = new PreflightInputs();
    private List<PreflightItem> _items = new List<PreflightItem>();
    private readonly StringBuilder _sb = new StringBuilder(512);
    private string _summaryText = "";
    private string _fullText = "";
    private float _nextSample;
    private float _nextSlowSample;
    private bool _buildInfoRead;

    /// <summary>Latest checklist (refreshed once a second in Setup/Ready).</summary>
    public IReadOnlyList<PreflightItem> Items => _items;

    /// <summary>Rich text for the panel's guidance zone: one summary line plus
    /// up to three lines that need attention. Empty until the first sample.</summary>
    public string SummaryRichText => _summaryText;

    /// <summary>Rich text for the diagnostics zone: every line with its status.</summary>
    public string FullRichText => _fullText;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        try
        {
            if (Instance != null) return;
            if (FindAnyObjectByType<SessionFlowController>() == null) return;
            var go = new GameObject("[PreflightMonitor]");
            go.AddComponent<PreflightMonitor>();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Preflight] Bootstrap failed (pre-flight checklist inactive): {e.Message}");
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
        _loader = FindAnyObjectByType<TrialLoader>();
        _display = FindAnyObjectByType<XRDisplayConfigurator>();
        _cameras = FindObjectsByType<PassthroughCameraAccess>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
    }

    private void OnEnable()
    {
        if (Instance != this) return;
        if (_flow != null) _flow.OnPhaseChanged += HandlePhaseChanged;
    }

    private void OnDisable()
    {
        if (_flow != null) _flow.OnPhaseChanged -= HandlePhaseChanged;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        if (_flow == null) return;
        // Setup/Ready only: nothing here should cost a frame mid-walk, and the
        // panel is hidden during Running anyway.
        if (_flow.Phase != SessionPhase.Setup && _flow.Phase != SessionPhase.Ready) return;
        if (Time.unscaledTime < _nextSample) return;
        _nextSample = Time.unscaledTime + SampleIntervalSeconds;
        Sample();
    }

    private void HandlePhaseChanged(SessionPhase prev, SessionPhase next)
    {
        // The moment trials start is the state worth recording: take a fresh
        // sample (including the slow ones) and log it once per start.
        if (prev == SessionPhase.Ready && next == SessionPhase.Running)
        {
            _nextSlowSample = 0f;
            Sample();
            if (SessionLogger.Instance != null)
            {
                SessionLogger.Instance.Enqueue(LogEvent.SessionEvent(
                    "preflight", PreflightEvaluator.ToLogDetail(_items) + MeasuredValuesDetail()));
            }
        }
    }

    // ---- gathering ----

    private void Sample()
    {
        try
        {
            GatherFast();
            if (Time.unscaledTime >= _nextSlowSample)
            {
                _nextSlowSample = Time.unscaledTime + SlowSampleIntervalSeconds;
                GatherSlow();
            }
            _items = PreflightEvaluator.Evaluate(_inputs);
            BuildTexts();
        }
        catch (Exception e)
        {
            // A broken check must never take the session panel down with it.
            Debug.LogWarning($"[Preflight] Sample failed (swallowed): {e.Message}");
        }
    }

    private void GatherFast()
    {
        // Trial list
        _inputs.TrialDataMissing = _loader == null || _loader.MissingData;
        _inputs.TrialCount = _loader != null ? _loader.TrialCount : 0;
        _inputs.TrialWarning = _loader != null ? _loader.DataWarning : null;
        _inputs.TrialListIsTemplateCopy = _loader != null ? _loader.IsTemplateCopy : null;

        // Participant + logger
        var log = SessionLogger.Instance;
        _inputs.LoggerPresent = log != null;
        _inputs.LoggerRunning = log != null && log.IsRunning;
        _inputs.LoggerWriterHealthy = log != null && log.WriterHealthy;
        _inputs.ParticipantId = log != null ? log.ParticipantId : null;
        _inputs.ParticipantSource = log != null ? log.ParticipantSource : null;

        // Power
        _inputs.HeadsetBattery01 = SystemInfo.batteryLevel;   // -1 when unavailable (editor)
        _inputs.LeftControllerConnected = OVRInput.IsControllerConnected(OVRInput.Controller.LTouch);
        _inputs.RightControllerConnected = OVRInput.IsControllerConnected(OVRInput.Controller.RTouch);
        _inputs.LeftControllerBatteryPercent = _inputs.LeftControllerConnected
            ? OVRInput.GetControllerBatteryPercentRemaining(OVRInput.Controller.LTouch) : -1;
        _inputs.RightControllerBatteryPercent = _inputs.RightControllerConnected
            ? OVRInput.GetControllerBatteryPercentRemaining(OVRInput.Controller.RTouch) : -1;

        // Display
        _inputs.RequestedHz = _display != null ? _display.RequestedHz : -1f;
        _inputs.AppliedHz = _display != null ? _display.AppliedHz : -1f;

        // Cameras: known only when the scene has passthrough cameras to ask.
        if (_cameras == null || _cameras.Length == 0)
        {
            _inputs.CamerasPlaying = null;
        }
        else
        {
            bool all = true;
            foreach (var cam in _cameras)
                if (!cam || !cam.IsPlaying) { all = false; break; }
            _inputs.CamerasPlaying = all;
        }

        // Build identity (constant for the launch - read once).
        if (!_buildInfoRead)
        {
            _buildInfoRead = true;
            var build = BuildInfo.Load();
            _inputs.GitSha = build.gitSha;
            _inputs.GitDirty = build.dirty;
            _inputs.SessionsRetained = build.maxSessionsRetainedOnDevice;
            _inputs.DevelopmentBuild = Debug.isDebugBuild;
        }
    }

    private void GatherSlow()
    {
        _inputs.FreeStorageBytes = ReadFreeStorageBytes();
        _inputs.SessionsOnDevice = CountSessionFolders();
    }

    private static int CountSessionFolders()
    {
        try
        {
            string root = SessionPaths.SessionsRoot;
            return Directory.Exists(root) ? Directory.GetDirectories(root).Length : 0;
        }
        catch { return -1; }
    }

    /// <summary>Free bytes on the volume that holds the session files, or -1
    /// when it cannot be read (always -1 in the Editor - shown as "not
    /// reported", never as a false OK).</summary>
    private static long ReadFreeStorageBytes()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var stat = new AndroidJavaObject("android.os.StatFs", Application.persistentDataPath))
            {
                return stat.Call<long>("getAvailableBytes");
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Preflight] Free-storage read failed: {e.Message}");
            return -1;
        }
#else
        return -1;
#endif
    }

    /// <summary>The measured numbers behind the statuses, appended to the
    /// logged row so analysts get values, not just ok/warn/fail.</summary>
    private string MeasuredValuesDetail()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return string.Format(inv,
            ";headset_batt={0};ctrl_batt_l={1};ctrl_batt_r={2};free_mb={3};sessions_on_device={4};sessions_kept={5};hz={6};dev_build={7};template_list={8}",
            _inputs.HeadsetBattery01 < 0f ? "n/a" : (_inputs.HeadsetBattery01 * 100f).ToString("F0", inv),
            _inputs.LeftControllerBatteryPercent < 0 ? "n/a" : _inputs.LeftControllerBatteryPercent.ToString(inv),
            _inputs.RightControllerBatteryPercent < 0 ? "n/a" : _inputs.RightControllerBatteryPercent.ToString(inv),
            _inputs.FreeStorageBytes < 0 ? "n/a" : (_inputs.FreeStorageBytes / (1024L * 1024L)).ToString(inv),
            _inputs.SessionsOnDevice < 0 ? "n/a" : _inputs.SessionsOnDevice.ToString(inv),
            _inputs.SessionsRetained <= 0 ? "n/a" : _inputs.SessionsRetained.ToString(inv),
            _inputs.AppliedHz <= 0f ? "n/a" : _inputs.AppliedHz.ToString("F0", inv),
            _inputs.DevelopmentBuild ? 1 : 0,
            !_inputs.TrialListIsTemplateCopy.HasValue ? "n/a" : (_inputs.TrialListIsTemplateCopy.Value ? "1" : "0"));
    }

    // ---- panel text ----

    private void BuildTexts()
    {
        PreflightEvaluator.Count(_items, out int ok, out int warn, out int fail, out int unknown);

        // Summary: headline + the lines that need attention (fails first).
        _sb.Clear();
        _sb.Append("<size=80%>");
        if (fail > 0)
            _sb.Append("<color=").Append(ExperimentPalette.BadHex).Append("><b>Pre-flight: ")
               .Append(fail).Append(" to fix</b></color>");
        else if (warn > 0)
            _sb.Append("<color=").Append(ExperimentPalette.MidHex).Append("><b>Pre-flight: ")
               .Append(warn).Append(" to check</b></color>");
        else
            _sb.Append("<color=").Append(ExperimentPalette.GoodHex).Append("><b>Pre-flight: all clear</b></color>");
        if (fail > 0 && warn > 0) _sb.Append(" · ").Append(warn).Append(" to check");
        if (unknown > 0) _sb.Append(" · ").Append(unknown).Append(" not measured");

        int shown = 0, hiddenProblems = 0;
        AppendProblems(PreflightStatus.Fail, ref shown, ref hiddenProblems);
        AppendProblems(PreflightStatus.Warn, ref shown, ref hiddenProblems);
        if (hiddenProblems > 0)
            _sb.Append("\n+").Append(hiddenProblems).Append(" more - press the right stick for the full list");
        _sb.Append("</size>");
        _summaryText = _sb.ToString();

        // Full list for the diagnostics zone.
        _sb.Clear();
        _sb.Append("pre-flight:");
        foreach (var it in _items)
        {
            _sb.Append("\n  ").Append(Mark(it.Status)).Append(' ').Append(it.Label).Append(": ").Append(it.Detail);
        }
        _fullText = _sb.ToString();
    }

    private void AppendProblems(PreflightStatus status, ref int shown, ref int hidden)
    {
        foreach (var it in _items)
        {
            if (it.Status != status) continue;
            if (shown >= MaxProblemLinesOnPanel) { hidden++; continue; }
            shown++;
            _sb.Append('\n').Append(Mark(it.Status)).Append(' ').Append(it.Label).Append(": ").Append(it.Detail);
        }
    }

    private static string Mark(PreflightStatus status)
    {
        switch (status)
        {
            case PreflightStatus.Ok: return "<color=" + ExperimentPalette.GoodHex + ">OK</color>";
            case PreflightStatus.Warn: return "<color=" + ExperimentPalette.MidHex + ">CHECK</color>";
            case PreflightStatus.Fail: return "<color=" + ExperimentPalette.BadHex + ">FIX</color>";
            default: return "?";
        }
    }
}
