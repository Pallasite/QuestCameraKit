using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>How one pre-flight line reads. Fail = do not start until fixed;
/// Warn = look at it and decide; Unknown = the app could not measure it.</summary>
public enum PreflightStatus { Ok, Warn, Fail, Unknown }

/// <summary>One line of the pre-flight checklist.</summary>
public struct PreflightItem
{
    /// <summary>Stable short key, used in the logged <c>preflight</c> row.</summary>
    public string Id;
    /// <summary>Operator-facing name ("Headset battery").</summary>
    public string Label;
    public PreflightStatus Status;
    /// <summary>Operator-facing detail ("62%", "P000 - set participant.txt").</summary>
    public string Detail;
}

/// <summary>
/// The raw facts the pre-flight checklist judges. <see cref="PreflightMonitor"/>
/// fills this from the running app; tests fill it by hand. Defaults mean
/// "not measured" so an unfilled field reads Unknown, never a false Ok.
/// </summary>
public sealed class PreflightInputs
{
    // Trial list
    public bool TrialDataMissing = true;
    public int TrialCount;
    /// <summary>TrialLoader.DataWarning (duplicates / gaps / bad lines), or null.</summary>
    public string TrialWarning;
    /// <summary>True = the file on the headset is the bundled template; null = not known yet.</summary>
    public bool? TrialListIsTemplateCopy;

    // Participant
    public string ParticipantId;
    /// <summary>"file" (participant.txt) or "inspector" (the build's default).</summary>
    public string ParticipantSource;

    // Experiment data logger
    public bool LoggerPresent;
    public bool LoggerRunning;
    public bool LoggerWriterHealthy;

    // Power
    /// <summary>0..1, or negative when the platform does not report it.</summary>
    public float HeadsetBattery01 = -1f;
    public bool LeftControllerConnected;
    public bool RightControllerConnected;
    /// <summary>0..100, or negative when not reported.</summary>
    public int LeftControllerBatteryPercent = -1;
    public int RightControllerBatteryPercent = -1;

    // Storage
    /// <summary>Free bytes where sessions are written, or negative when unknown.</summary>
    public long FreeStorageBytes = -1;
    /// <summary>Session folders on the headset now, or negative when unknown.</summary>
    public int SessionsOnDevice = -1;
    /// <summary>The build's keep-newest-N limit; older folders are deleted at launch.</summary>
    public int SessionsRetained = -1;

    // Display
    public float RequestedHz = -1f;
    public float AppliedHz = -1f;

    // Cameras
    /// <summary>Both passthrough cameras delivering frames; null = not known.</summary>
    public bool? CamerasPlaying;

    // Build identity
    public string GitSha;
    public bool GitDirty;
    public bool DevelopmentBuild;
}

/// <summary>
/// Turns <see cref="PreflightInputs"/> into the checklist. Plain C# (no
/// UnityEngine) so the thresholds are unit-tested off-device.
///
/// ADVISORY in this first version: nothing here blocks Start-trials. The
/// result is shown on the Setup/Ready panel and logged once at Start-trials
/// (<c>session_event subtype=preflight</c>), so every session's data records
/// the state it started in.
/// </summary>
public static class PreflightEvaluator
{
    // Thresholds. A session is 45-90 min untethered and a Quest 3 runs about
    // two hours on a full charge, so "enough for a session" starts high.
    public const float HeadsetBatteryFailBelow = 0.30f;
    public const float HeadsetBatteryWarnBelow = 0.60f;
    public const int ControllerBatteryFailBelow = 10;
    public const int ControllerBatteryWarnBelow = 25;
    public const long StorageFailBelowBytes = 200L * 1024 * 1024;
    public const long StorageWarnBelowBytes = 1024L * 1024 * 1024;
    /// <summary>Warn when stored sessions reach this fraction of the keep limit.</summary>
    public const float SessionsWarnFraction = 0.8f;
    public const float DisplayHzTolerance = 1.5f;
    /// <summary>The build's placeholder participant ID.</summary>
    public const string DefaultParticipantId = "P000";

    public static List<PreflightItem> Evaluate(PreflightInputs i)
    {
        var items = new List<PreflightItem>(10);
        if (i == null) return items;

        items.Add(TrialList(i));
        items.Add(Participant(i));
        items.Add(Logger(i));
        items.Add(HeadsetBattery(i));
        items.Add(Controllers(i));
        items.Add(Storage(i));
        items.Add(StoredSessions(i));
        items.Add(Display(i));
        items.Add(Cameras(i));
        items.Add(Build(i));
        return items;
    }

    private static PreflightItem TrialList(PreflightInputs i)
    {
        const string id = "trial_list", label = "Trial list";
        if (i.TrialDataMissing)
            return Item(id, label, PreflightStatus.Fail, "missing or unreadable - push trial_conditions.csv");
        if (!string.IsNullOrEmpty(i.TrialWarning))
            return Item(id, label, PreflightStatus.Warn, i.TrialCount + " trials - " + i.TrialWarning);
        if (i.TrialListIsTemplateCopy == true)
            return Item(id, label, PreflightStatus.Warn,
                i.TrialCount + " trials - this is the built-in TEMPLATE, not a pushed file");
        return Item(id, label, PreflightStatus.Ok, i.TrialCount + " trials");
    }

    private static PreflightItem Participant(PreflightInputs i)
    {
        const string id = "participant", label = "Participant";
        if (string.IsNullOrEmpty(i.ParticipantId))
            return Item(id, label, PreflightStatus.Warn, "no ID set");
        if (i.ParticipantId == DefaultParticipantId)
            return Item(id, label, PreflightStatus.Warn, i.ParticipantId + " is the placeholder - set participant.txt");
        if (i.ParticipantSource != "file")
            return Item(id, label, PreflightStatus.Warn, i.ParticipantId + " comes from the build, not participant.txt");
        return Item(id, label, PreflightStatus.Ok, i.ParticipantId);
    }

    private static PreflightItem Logger(PreflightInputs i)
    {
        const string id = "logger", label = "Data recording";
        if (!i.LoggerPresent) return Item(id, label, PreflightStatus.Fail, "logger missing - NO DATA would be saved");
        if (!i.LoggerRunning) return Item(id, label, PreflightStatus.Fail, "logger stopped - NO DATA would be saved");
        if (!i.LoggerWriterHealthy) return Item(id, label, PreflightStatus.Fail, "cannot write the data file");
        return Item(id, label, PreflightStatus.Ok, "writing");
    }

    private static PreflightItem HeadsetBattery(PreflightInputs i)
    {
        const string id = "headset_battery", label = "Headset battery";
        if (i.HeadsetBattery01 < 0f) return Item(id, label, PreflightStatus.Unknown, "not reported");
        string pct = Percent(i.HeadsetBattery01 * 100f);
        if (i.HeadsetBattery01 < HeadsetBatteryFailBelow)
            return Item(id, label, PreflightStatus.Fail, pct + " - too low for a session, charge first");
        if (i.HeadsetBattery01 < HeadsetBatteryWarnBelow)
            return Item(id, label, PreflightStatus.Warn, pct + " - may not last a long session");
        return Item(id, label, PreflightStatus.Ok, pct);
    }

    private static PreflightItem Controllers(PreflightInputs i)
    {
        const string id = "controllers", label = "Controllers";
        if (!i.LeftControllerConnected || !i.RightControllerConnected)
        {
            string which = !i.LeftControllerConnected && !i.RightControllerConnected ? "both"
                : !i.LeftControllerConnected ? "left" : "right";
            return Item(id, label, PreflightStatus.Fail, which + " not connected");
        }
        int l = i.LeftControllerBatteryPercent, r = i.RightControllerBatteryPercent;
        if (l < 0 || r < 0) return Item(id, label, PreflightStatus.Unknown, "connected, battery not reported");
        string detail = "L " + l.ToString(CultureInfo.InvariantCulture) + "% / R " +
                        r.ToString(CultureInfo.InvariantCulture) + "%";
        int low = l < r ? l : r;
        if (low < ControllerBatteryFailBelow) return Item(id, label, PreflightStatus.Fail, detail + " - replace batteries");
        if (low < ControllerBatteryWarnBelow) return Item(id, label, PreflightStatus.Warn, detail + " - low");
        return Item(id, label, PreflightStatus.Ok, detail);
    }

    private static PreflightItem Storage(PreflightInputs i)
    {
        const string id = "storage", label = "Free storage";
        if (i.FreeStorageBytes < 0) return Item(id, label, PreflightStatus.Unknown, "not reported");
        string size = FormatBytes(i.FreeStorageBytes);
        if (i.FreeStorageBytes < StorageFailBelowBytes)
            return Item(id, label, PreflightStatus.Fail, size + " - nearly full, free space first");
        if (i.FreeStorageBytes < StorageWarnBelowBytes)
            return Item(id, label, PreflightStatus.Warn, size + " - getting low");
        return Item(id, label, PreflightStatus.Ok, size);
    }

    private static PreflightItem StoredSessions(PreflightInputs i)
    {
        const string id = "stored_sessions", label = "Sessions on headset";
        if (i.SessionsOnDevice < 0 || i.SessionsRetained <= 0)
            return Item(id, label, PreflightStatus.Unknown, "not counted");
        // The headset clears old IDLE launches beyond the limit on its own, but
        // never a folder that holds walk data (QuestBuild.SessionRetention) - so
        // a count at or past the limit means real sessions are piling up and
        // exist only on this headset until someone copies them off.
        string detail = i.SessionsOnDevice.ToString(CultureInfo.InvariantCulture) + " on the headset";
        if (i.SessionsOnDevice >= i.SessionsRetained)
            return Item(id, label, PreflightStatus.Warn,
                detail + " - sessions with walks are only stored here; copy them to the PC");
        if (i.SessionsOnDevice >= i.SessionsRetained * SessionsWarnFraction)
            return Item(id, label, PreflightStatus.Warn, detail + " - copy data to the PC soon");
        return Item(id, label, PreflightStatus.Ok, detail);
    }

    private static PreflightItem Display(PreflightInputs i)
    {
        const string id = "display", label = "Display rate";
        if (i.RequestedHz <= 0f || i.AppliedHz <= 0f) return Item(id, label, PreflightStatus.Unknown, "not reported");
        string applied = i.AppliedHz.ToString("0", CultureInfo.InvariantCulture) + " Hz";
        float diff = i.AppliedHz - i.RequestedHz;
        if (diff < 0f) diff = -diff;
        if (diff > DisplayHzTolerance)
            return Item(id, label, PreflightStatus.Warn,
                applied + " (wanted " + i.RequestedHz.ToString("0", CultureInfo.InvariantCulture) + " Hz)");
        return Item(id, label, PreflightStatus.Ok, applied);
    }

    private static PreflightItem Cameras(PreflightInputs i)
    {
        const string id = "cameras", label = "Cameras";
        if (!i.CamerasPlaying.HasValue) return Item(id, label, PreflightStatus.Unknown, "not checked");
        return i.CamerasPlaying.Value
            ? Item(id, label, PreflightStatus.Ok, "both running")
            : Item(id, label, PreflightStatus.Fail, "not running - check the camera permission");
    }

    private static PreflightItem Build(PreflightInputs i)
    {
        const string id = "build", label = "App build";
        string mode = i.DevelopmentBuild ? "development" : "release";
        if (string.IsNullOrEmpty(i.GitSha)) return Item(id, label, PreflightStatus.Unknown, mode + ", no build stamp");
        string sha = i.GitSha.Length > 7 ? i.GitSha.Substring(0, 7) : i.GitSha;
        if (i.GitDirty)
            return Item(id, label, PreflightStatus.Warn, sha + " " + mode + " - built from unsaved changes");
        return Item(id, label, PreflightStatus.Ok, sha + " " + mode);
    }

    // ---- summaries ----

    public static void Count(List<PreflightItem> items, out int ok, out int warn, out int fail, out int unknown)
    {
        ok = warn = fail = unknown = 0;
        if (items == null) return;
        foreach (var it in items)
        {
            switch (it.Status)
            {
                case PreflightStatus.Ok: ok++; break;
                case PreflightStatus.Warn: warn++; break;
                case PreflightStatus.Fail: fail++; break;
                default: unknown++; break;
            }
        }
    }

    /// <summary>
    /// Detail string for the logged <c>preflight</c> row:
    /// <c>fails=0;warns=1;unknown=0;trial_list=ok;participant=warn;...</c>.
    /// Statuses only - the operator-facing wording stays out of the data
    /// contract so it can be reworded without a schema note.
    /// </summary>
    public static string ToLogDetail(List<PreflightItem> items)
    {
        Count(items, out _, out int warn, out int fail, out int unknown);
        var sb = new StringBuilder(160);
        sb.Append("fails=").Append(fail.ToString(CultureInfo.InvariantCulture))
          .Append(";warns=").Append(warn.ToString(CultureInfo.InvariantCulture))
          .Append(";unknown=").Append(unknown.ToString(CultureInfo.InvariantCulture));
        if (items != null)
        {
            foreach (var it in items)
                sb.Append(';').Append(it.Id).Append('=').Append(StatusWord(it.Status));
        }
        return sb.ToString();
    }

    public static string StatusWord(PreflightStatus s)
    {
        switch (s)
        {
            case PreflightStatus.Ok: return "ok";
            case PreflightStatus.Warn: return "warn";
            case PreflightStatus.Fail: return "fail";
            default: return "unknown";
        }
    }

    private static PreflightItem Item(string id, string label, PreflightStatus status, string detail)
        => new PreflightItem { Id = id, Label = label, Status = status, Detail = detail };

    private static string Percent(float value)
        => ((int)(value + 0.5f)).ToString(CultureInfo.InvariantCulture) + "%";

    private static string FormatBytes(long bytes)
    {
        const double Gb = 1024.0 * 1024.0 * 1024.0;
        const double Mb = 1024.0 * 1024.0;
        return bytes >= Gb
            ? (bytes / Gb).ToString("0.0", CultureInfo.InvariantCulture) + " GB"
            : (bytes / Mb).ToString("0", CultureInfo.InvariantCulture) + " MB";
    }
}
