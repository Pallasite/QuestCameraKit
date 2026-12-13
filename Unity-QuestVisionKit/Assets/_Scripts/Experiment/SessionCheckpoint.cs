using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>
/// The small "where were we" record that crash recovery keeps on the headset
/// (<c>persistentDataPath/session_checkpoint.txt</c>). It is rewritten at every
/// trial boundary and phase change once trials have started, so a crash, a
/// dead battery or an accidental quit loses the session's PLACE no more than
/// one trial back.
///
/// Deliberately NOT stored: the obstacle's placement or the spatial anchor.
/// Anchor-persistence resume was considered and rejected (2026-08-04) - after
/// a restart the operator re-places the obstacle from the floor tag exactly as
/// at the start of a session; only the trial position and the redo/skip
/// counters are carried over.
///
/// Plain C# on purpose (no UnityEngine): the text format and the resume rules
/// below are unit-tested off-device. Format is one <c>key=value</c> per line,
/// ending with <c>end=1</c> - a file cut short by a crash mid-write has no end
/// marker and is rejected rather than half-trusted.
/// </summary>
public sealed class SessionCheckpoint
{
    public const int FormatVersion = 1;

    /// <summary>Per-launch session folder name of the launch that wrote this.</summary>
    public string SessionId = "";
    public string ParticipantId = "";
    /// <summary><see cref="TrialListFingerprint.OfRows"/> of the trial list in use.</summary>
    public string TrialFingerprint = "";
    /// <summary>SessionPhase name at write time (Running / Paused / Complete ...).</summary>
    public string Phase = "";
    /// <summary>True once Start-trials has happened in the launch that wrote this.</summary>
    public bool TrialsStarted;
    /// <summary>Raw CSV trial number loaded at write time = the trial to continue at.</summary>
    public int TrialNumber;
    /// <summary>1-based position of that trial in the list (display only).</summary>
    public int TrialPosition;
    public int TrialCount;
    public int RedoCount;
    public int SkipCount;
    /// <summary>UTC wall-clock time of the write, ISO 8601 round-trip format.</summary>
    public string SavedUtc = "";
    public string GitSha = "";
    public string Preset = "";

    public string Serialize()
    {
        var sb = new StringBuilder(384);
        Line(sb, "checkpoint_version", FormatVersion.ToString(CultureInfo.InvariantCulture));
        Line(sb, "session_id", SessionId);
        Line(sb, "participant", ParticipantId);
        Line(sb, "trial_fingerprint", TrialFingerprint);
        Line(sb, "phase", Phase);
        Line(sb, "trials_started", TrialsStarted ? "1" : "0");
        Line(sb, "trial_number", TrialNumber.ToString(CultureInfo.InvariantCulture));
        Line(sb, "trial_position", TrialPosition.ToString(CultureInfo.InvariantCulture));
        Line(sb, "trial_count", TrialCount.ToString(CultureInfo.InvariantCulture));
        Line(sb, "redo_count", RedoCount.ToString(CultureInfo.InvariantCulture));
        Line(sb, "skip_count", SkipCount.ToString(CultureInfo.InvariantCulture));
        Line(sb, "saved_utc", SavedUtc);
        Line(sb, "git_sha", GitSha);
        Line(sb, "preset", Preset);
        Line(sb, "end", "1");
        return sb.ToString();
    }

    private static void Line(StringBuilder sb, string key, string value)
    {
        // Values are single-line by contract; flatten anything that is not so
        // one odd participant ID cannot corrupt the whole record.
        string v = (value ?? "").Replace('\r', ' ').Replace('\n', ' ');
        sb.Append(key).Append('=').Append(v).Append('\n');
    }

    /// <summary>
    /// Parse a checkpoint file. Returns false (with a short reason) for
    /// anything not fully trustworthy: empty, wrong version, missing end
    /// marker (truncated write), or missing/garbled required fields.
    /// </summary>
    public static bool TryParse(string text, out SessionCheckpoint checkpoint, out string error)
    {
        checkpoint = null;
        error = null;
        if (string.IsNullOrEmpty(text)) { error = "empty"; return false; }

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawLine in text.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');
            if (line.Length == 0) continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) { error = "malformed_line"; return false; }
            map[line.Substring(0, eq)] = line.Substring(eq + 1);
        }

        if (!map.TryGetValue("end", out string end) || end != "1") { error = "truncated"; return false; }
        if (!map.TryGetValue("checkpoint_version", out string ver) ||
            !int.TryParse(ver, NumberStyles.Integer, CultureInfo.InvariantCulture, out int version))
        { error = "no_version"; return false; }
        if (version != FormatVersion) { error = "unsupported_version"; return false; }

        var cp = new SessionCheckpoint();
        if (!TryInt(map, "trial_number", out cp.TrialNumber)) { error = "bad_trial_number"; return false; }
        if (!map.TryGetValue("saved_utc", out cp.SavedUtc) || cp.SavedUtc.Length == 0) { error = "no_saved_utc"; return false; }
        if (!map.TryGetValue("phase", out cp.Phase)) { error = "no_phase"; return false; }

        // Optional / display fields: tolerate absence.
        TryInt(map, "trial_position", out cp.TrialPosition);
        TryInt(map, "trial_count", out cp.TrialCount);
        TryInt(map, "redo_count", out cp.RedoCount);
        TryInt(map, "skip_count", out cp.SkipCount);
        cp.TrialsStarted = map.TryGetValue("trials_started", out string started) && started == "1";
        cp.SessionId = Get(map, "session_id");
        cp.ParticipantId = Get(map, "participant");
        cp.TrialFingerprint = Get(map, "trial_fingerprint");
        cp.GitSha = Get(map, "git_sha");
        cp.Preset = Get(map, "preset");

        checkpoint = cp;
        return true;
    }

    private static string Get(Dictionary<string, string> map, string key)
        => map.TryGetValue(key, out string v) ? v : "";

    private static bool TryInt(Dictionary<string, string> map, string key, out int value)
    {
        value = 0;
        return map.TryGetValue(key, out string s) &&
               int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Parse <see cref="SavedUtc"/>; false if it is not a valid timestamp.</summary>
    public bool TryGetSavedUtc(out DateTime utc)
    {
        // RoundtripKind alone: combining it with AdjustToUniversal throws
        // (caught by the off-device tests). "o"-formatted UTC parses back as
        // Kind=Utc; anything else is converted explicitly.
        if (!DateTime.TryParse(SavedUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out utc))
            return false;
        if (utc.Kind == DateTimeKind.Local) utc = utc.ToUniversalTime();
        else if (utc.Kind == DateTimeKind.Unspecified) utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return true;
    }
}

/// <summary>Outcome of checking a previous launch's checkpoint at boot.
/// Everything except <see cref="Offer"/> means "start normally"; the name is
/// logged (<c>resume_check</c>) so the data says why no offer was made.</summary>
public enum ResumeVerdict
{
    /// <summary>The earlier session can be continued - offer it to the operator.</summary>
    Offer,
    /// <summary>No checkpoint file on the device.</summary>
    NoCheckpoint,
    /// <summary>File present but truncated/garbled/unknown version.</summary>
    Unreadable,
    /// <summary>The earlier launch never started trials.</summary>
    NotStarted,
    /// <summary>The earlier session ran to Complete - nothing to continue.</summary>
    Completed,
    /// <summary>participant.txt / Inspector ID differs from the earlier session.</summary>
    ParticipantChanged,
    /// <summary>The trial list on the device is not the one the earlier session ran.</summary>
    TrialListChanged,
    /// <summary>The earlier session is older than the allowed window.</summary>
    TooOld,
    /// <summary>The checkpoint's trial number is not in the current trial list.</summary>
    TrialMissing,
    /// <summary>Checkpoint time is in the future (headset clock changed) - not trusted.</summary>
    ClockSkew,
}

/// <summary>
/// The rules for offering "continue the earlier session". Conservative by
/// design: an offer the operator did not expect is worse than no offer, since
/// accepting it starts a participant mid-protocol. Every condition must hold.
/// </summary>
public static class SessionResumeRules
{
    /// <summary>Tolerated "checkpoint is slightly in the future" (clock jitter).</summary>
    private const double FutureToleranceMinutes = 2.0;

    public static ResumeVerdict Evaluate(
        SessionCheckpoint previous,
        string currentParticipantId,
        string currentTrialFingerprint,
        DateTime nowUtc,
        double maxAgeHours,
        Func<int, bool> trialExists,
        out double ageMinutes)
    {
        ageMinutes = -1;
        if (previous == null) return ResumeVerdict.NoCheckpoint;
        if (!previous.TrialsStarted) return ResumeVerdict.NotStarted;
        if (string.Equals(previous.Phase, "Complete", StringComparison.Ordinal)) return ResumeVerdict.Completed;
        // Only a session that was actually mid-protocol is resumable.
        if (!string.Equals(previous.Phase, "Running", StringComparison.Ordinal) &&
            !string.Equals(previous.Phase, "Paused", StringComparison.Ordinal))
            return ResumeVerdict.NotStarted;

        if (!previous.TryGetSavedUtc(out DateTime savedUtc)) return ResumeVerdict.Unreadable;
        ageMinutes = (nowUtc - savedUtc).TotalMinutes;
        if (ageMinutes < -FutureToleranceMinutes) return ResumeVerdict.ClockSkew;
        if (ageMinutes > maxAgeHours * 60.0) return ResumeVerdict.TooOld;

        if (!string.Equals(previous.ParticipantId ?? "", currentParticipantId ?? "", StringComparison.Ordinal))
            return ResumeVerdict.ParticipantChanged;

        if (string.IsNullOrEmpty(previous.TrialFingerprint) ||
            !string.Equals(previous.TrialFingerprint, currentTrialFingerprint ?? "", StringComparison.Ordinal))
            return ResumeVerdict.TrialListChanged;

        if (trialExists != null && !trialExists(previous.TrialNumber)) return ResumeVerdict.TrialMissing;

        return ResumeVerdict.Offer;
    }
}
