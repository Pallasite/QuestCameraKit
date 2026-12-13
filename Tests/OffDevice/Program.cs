using System;
using System.Collections.Generic;

// Off-device checks for the plain-C# logic behind crash recovery and the
// pre-flight checklist. No test framework on purpose (nothing to download):
// each Check() prints PASS/FAIL and the process exits non-zero on any FAIL.
internal static class Program
{
    private static int _failed;
    private static int _passed;

    private static void Check(string name, bool condition)
    {
        if (condition) { _passed++; Console.WriteLine("PASS  " + name); }
        else { _failed++; Console.WriteLine("FAIL  " + name); }
    }

    private static TrialCondition Row(int n, bool active, bool toward, float trigger, float perturb)
        => new TrialCondition { TrialNumber = n, IsActive = active, MoveTowardsUser = toward, TriggerDistance = trigger, PerturbationDistance = perturb };

    private static int Main()
    {
        Fingerprints();
        CheckpointRoundTrip();
        CheckpointRejectsDamage();
        ResumeRules();
        Preflight();
        Retention();

        Console.WriteLine();
        Console.WriteLine(_passed + " passed, " + _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }

    private static void Fingerprints()
    {
        var a = new List<TrialCondition> { Row(0, true, false, 1.5f, 0.1f), Row(1, false, false, 1.5f, 0f), Row(2, true, true, 1.2f, 0.05f) };
        var shuffled = new List<TrialCondition> { a[2], a[0], a[1] };
        var changed = new List<TrialCondition> { Row(0, true, false, 1.5f, 0.1f), Row(1, false, false, 1.5f, 0f), Row(2, true, false, 1.2f, 0.05f) };

        string fa = TrialListFingerprint.OfRows(a);
        Check("rows: 16 hex characters", fa.Length == 16);
        Check("rows: same list gives same fingerprint", fa == TrialListFingerprint.OfRows(a));
        Check("rows: row order does not matter", fa == TrialListFingerprint.OfRows(shuffled));
        Check("rows: one flipped direction changes it", fa != TrialListFingerprint.OfRows(changed));
        Check("rows: empty list is 'none'", TrialListFingerprint.OfRows(new List<TrialCondition>()) == "none");
        Check("rows: null is 'none'", TrialListFingerprint.OfRows(null) == "none");

        string unix = "# header\n0,true,false,1.5,0.1\n1,false,false,1.5,0\n";
        string windows = "# header\r\n0,true,false,1.5,0.1\r\n1,false,false,1.5,0\r\n\r\n";
        string edited = "# header\n0,true,false,1.5,0.2\n1,false,false,1.5,0\n";
        Check("text: line endings and blank lines ignored", TrialListFingerprint.OfText(unix) == TrialListFingerprint.OfText(windows));
        Check("text: a changed value changes it", TrialListFingerprint.OfText(unix) != TrialListFingerprint.OfText(edited));
        Check("text: blank is 'none'", TrialListFingerprint.OfText("\r\n\n") == "none");
    }

    private static SessionCheckpoint Sample()
        => new SessionCheckpoint
        {
            SessionId = "2026-12-12_150000_ab12cd34",
            ParticipantId = "P014",
            TrialFingerprint = "0123456789abcdef",
            Phase = "Running",
            TrialsStarted = true,
            TrialNumber = 17,
            TrialPosition = 18,
            TrialCount = 60,
            RedoCount = 2,
            SkipCount = 1,
            SavedUtc = new DateTime(2026, 12, 12, 21, 0, 0, DateTimeKind.Utc).ToString("o"),
            GitSha = "c422914",
            Preset = "A",
        };

    private static void CheckpointRoundTrip()
    {
        var cp = Sample();
        bool ok = SessionCheckpoint.TryParse(cp.Serialize(), out var back, out string error);
        Check("checkpoint: round trip parses", ok && error == null);
        if (!ok) return;
        Check("checkpoint: trial number survives", back.TrialNumber == 17);
        Check("checkpoint: counters survive", back.RedoCount == 2 && back.SkipCount == 1);
        Check("checkpoint: identity survives", back.ParticipantId == "P014" && back.TrialFingerprint == "0123456789abcdef" && back.SessionId == cp.SessionId);
        Check("checkpoint: phase and started flag survive", back.Phase == "Running" && back.TrialsStarted);
        Check("checkpoint: time survives as UTC", back.TryGetSavedUtc(out var utc) && utc == new DateTime(2026, 12, 12, 21, 0, 0, DateTimeKind.Utc));

        var odd = Sample();
        odd.ParticipantId = "P0=14\nphase=Complete";
        Check("checkpoint: a newline inside a value cannot inject a field",
            SessionCheckpoint.TryParse(odd.Serialize(), out var oddBack, out _) && oddBack.Phase == "Running" && oddBack.ParticipantId == "P0=14 phase=Complete");

        string crlf = cp.Serialize().Replace("\n", "\r\n");
        Check("checkpoint: Windows line endings parse", SessionCheckpoint.TryParse(crlf, out var crlfBack, out _) && crlfBack.TrialNumber == 17);
    }

    private static void CheckpointRejectsDamage()
    {
        string full = Sample().Serialize();
        string truncated = full.Substring(0, full.Length / 2);
        Check("checkpoint: half-written file is rejected", !SessionCheckpoint.TryParse(truncated, out _, out string e1) && e1 != null);
        Check("checkpoint: empty file is rejected", !SessionCheckpoint.TryParse("", out _, out _));
        Check("checkpoint: unknown version is rejected", !SessionCheckpoint.TryParse(full.Replace("checkpoint_version=1", "checkpoint_version=99"), out _, out string e2) && e2 == "unsupported_version");
        Check("checkpoint: garbage is rejected", !SessionCheckpoint.TryParse("hello world\nend=1\n", out _, out _));
        Check("checkpoint: missing trial number is rejected", !SessionCheckpoint.TryParse(full.Replace("trial_number=17\n", ""), out _, out _));
    }

    private static void ResumeRules()
    {
        DateTime saved = new DateTime(2026, 12, 12, 21, 0, 0, DateTimeKind.Utc);
        DateTime tenMinLater = saved.AddMinutes(10);
        Func<int, bool> exists = n => n >= 0 && n < 60;
        const string fp = "0123456789abcdef";

        Check("resume: crash 10 minutes ago, same participant and list -> offer",
            SessionResumeRules.Evaluate(Sample(), "P014", fp, tenMinLater, 3, exists, out double age) == ResumeVerdict.Offer && Math.Abs(age - 10) < 0.01);

        var paused = Sample(); paused.Phase = "Paused";
        Check("resume: stopped while paused -> offer",
            SessionResumeRules.Evaluate(paused, "P014", fp, tenMinLater, 3, exists, out _) == ResumeVerdict.Offer);

        Check("resume: no checkpoint -> no offer",
            SessionResumeRules.Evaluate(null, "P014", fp, tenMinLater, 3, exists, out _) == ResumeVerdict.NoCheckpoint);

        var complete = Sample(); complete.Phase = "Complete";
        Check("resume: finished session -> no offer",
            SessionResumeRules.Evaluate(complete, "P014", fp, tenMinLater, 3, exists, out _) == ResumeVerdict.Completed);

        var notStarted = Sample(); notStarted.TrialsStarted = false;
        Check("resume: trials never started -> no offer",
            SessionResumeRules.Evaluate(notStarted, "P014", fp, tenMinLater, 3, exists, out _) == ResumeVerdict.NotStarted);

        var ready = Sample(); ready.Phase = "Ready";
        Check("resume: odd phase -> no offer",
            SessionResumeRules.Evaluate(ready, "P014", fp, tenMinLater, 3, exists, out _) == ResumeVerdict.NotStarted);

        Check("resume: different participant -> no offer",
            SessionResumeRules.Evaluate(Sample(), "P015", fp, tenMinLater, 3, exists, out _) == ResumeVerdict.ParticipantChanged);

        Check("resume: different trial list -> no offer",
            SessionResumeRules.Evaluate(Sample(), "P014", "ffffffffffffffff", tenMinLater, 3, exists, out _) == ResumeVerdict.TrialListChanged);

        var noFp = Sample(); noFp.TrialFingerprint = "";
        Check("resume: checkpoint without a list fingerprint -> no offer",
            SessionResumeRules.Evaluate(noFp, "P014", "", tenMinLater, 3, exists, out _) == ResumeVerdict.TrialListChanged);

        Check("resume: four hours later -> too old",
            SessionResumeRules.Evaluate(Sample(), "P014", fp, saved.AddHours(4), 3, exists, out _) == ResumeVerdict.TooOld);

        Check("resume: exactly at the limit -> still offered",
            SessionResumeRules.Evaluate(Sample(), "P014", fp, saved.AddHours(3), 3, exists, out _) == ResumeVerdict.Offer);

        Check("resume: checkpoint from the future -> not trusted",
            SessionResumeRules.Evaluate(Sample(), "P014", fp, saved.AddMinutes(-30), 3, exists, out _) == ResumeVerdict.ClockSkew);

        var beyond = Sample(); beyond.TrialNumber = 99;
        Check("resume: trial number not in the list -> no offer",
            SessionResumeRules.Evaluate(beyond, "P014", fp, tenMinLater, 3, exists, out _) == ResumeVerdict.TrialMissing);

        var badTime = Sample(); badTime.SavedUtc = "yesterday-ish";
        Check("resume: unreadable time -> no offer",
            SessionResumeRules.Evaluate(badTime, "P014", fp, tenMinLater, 3, exists, out _) == ResumeVerdict.Unreadable);
    }

    private static PreflightInputs GoodInputs()
        => new PreflightInputs
        {
            TrialDataMissing = false, TrialCount = 60, TrialWarning = null, TrialListIsTemplateCopy = false,
            ParticipantId = "P014", ParticipantSource = "file",
            LoggerPresent = true, LoggerRunning = true, LoggerWriterHealthy = true,
            HeadsetBattery01 = 0.92f,
            LeftControllerConnected = true, RightControllerConnected = true,
            LeftControllerBatteryPercent = 80, RightControllerBatteryPercent = 70,
            FreeStorageBytes = 40L * 1024 * 1024 * 1024,
            SessionsOnDevice = 12, SessionsRetained = 50,
            RequestedHz = 72f, AppliedHz = 72f,
            CamerasPlaying = true,
            GitSha = "c422914abcdef", GitDirty = false, DevelopmentBuild = true,
        };

    private static PreflightStatus StatusOf(PreflightInputs i, string id)
    {
        foreach (var it in PreflightEvaluator.Evaluate(i))
            if (it.Id == id) return it.Status;
        throw new Exception("no item " + id);
    }

    private static void Preflight()
    {
        var good = PreflightEvaluator.Evaluate(GoodInputs());
        PreflightEvaluator.Count(good, out int ok, out int warn, out int fail, out int unknown);
        Check("preflight: ten lines", good.Count == 10);
        Check("preflight: all good -> all ok", ok == 10 && warn == 0 && fail == 0 && unknown == 0);
        Check("preflight: log detail leads with the counts", PreflightEvaluator.ToLogDetail(good).StartsWith("fails=0;warns=0;unknown=0;trial_list=ok;participant=ok"));

        var blank = PreflightEvaluator.Evaluate(new PreflightInputs());
        PreflightEvaluator.Count(blank, out int bOk, out _, out _, out _);
        Check("preflight: nothing measured never reads as ok", bOk == 0);

        var i = GoodInputs(); i.TrialDataMissing = true;
        Check("preflight: missing trial list fails", StatusOf(i, "trial_list") == PreflightStatus.Fail);
        i = GoodInputs(); i.TrialListIsTemplateCopy = true;
        Check("preflight: template trial list warns", StatusOf(i, "trial_list") == PreflightStatus.Warn);
        i = GoodInputs(); i.TrialListIsTemplateCopy = null;
        Check("preflight: template check still pending does not warn", StatusOf(i, "trial_list") == PreflightStatus.Ok);
        i = GoodInputs(); i.TrialWarning = "trial CSV: 1 duplicate(s), 0 gap(s), 0 bad line(s)";
        Check("preflight: trial list warning warns", StatusOf(i, "trial_list") == PreflightStatus.Warn);

        i = GoodInputs(); i.ParticipantId = "P000";
        Check("preflight: placeholder participant warns", StatusOf(i, "participant") == PreflightStatus.Warn);
        i = GoodInputs(); i.ParticipantSource = "inspector";
        Check("preflight: participant from the build warns", StatusOf(i, "participant") == PreflightStatus.Warn);

        i = GoodInputs(); i.LoggerWriterHealthy = false;
        Check("preflight: logger that cannot write fails", StatusOf(i, "logger") == PreflightStatus.Fail);
        i = GoodInputs(); i.LoggerPresent = false;
        Check("preflight: missing logger fails", StatusOf(i, "logger") == PreflightStatus.Fail);

        i = GoodInputs(); i.HeadsetBattery01 = 0.25f;
        Check("preflight: 25% headset battery fails", StatusOf(i, "headset_battery") == PreflightStatus.Fail);
        i = GoodInputs(); i.HeadsetBattery01 = 0.45f;
        Check("preflight: 45% headset battery warns", StatusOf(i, "headset_battery") == PreflightStatus.Warn);
        i = GoodInputs(); i.HeadsetBattery01 = -1f;
        Check("preflight: unreported headset battery is unknown", StatusOf(i, "headset_battery") == PreflightStatus.Unknown);

        i = GoodInputs(); i.RightControllerConnected = false;
        Check("preflight: disconnected controller fails", StatusOf(i, "controllers") == PreflightStatus.Fail);
        i = GoodInputs(); i.LeftControllerBatteryPercent = 5;
        Check("preflight: 5% controller fails", StatusOf(i, "controllers") == PreflightStatus.Fail);
        i = GoodInputs(); i.RightControllerBatteryPercent = 20;
        Check("preflight: 20% controller warns", StatusOf(i, "controllers") == PreflightStatus.Warn);

        i = GoodInputs(); i.FreeStorageBytes = 100L * 1024 * 1024;
        Check("preflight: 100 MB free fails", StatusOf(i, "storage") == PreflightStatus.Fail);
        i = GoodInputs(); i.FreeStorageBytes = 500L * 1024 * 1024;
        Check("preflight: 500 MB free warns", StatusOf(i, "storage") == PreflightStatus.Warn);

        i = GoodInputs(); i.SessionsOnDevice = 41;
        Check("preflight: 41 of 50 sessions warns", StatusOf(i, "stored_sessions") == PreflightStatus.Warn);
        i = GoodInputs(); i.SessionsOnDevice = 50;
        Check("preflight: 50 of 50 sessions warns", StatusOf(i, "stored_sessions") == PreflightStatus.Warn);
        i = GoodInputs(); i.SessionsOnDevice = 39;
        Check("preflight: 39 of 50 sessions is ok", StatusOf(i, "stored_sessions") == PreflightStatus.Ok);

        i = GoodInputs(); i.AppliedHz = 90f;
        Check("preflight: 90 Hz when 72 was asked warns", StatusOf(i, "display") == PreflightStatus.Warn);
        i = GoodInputs(); i.AppliedHz = 0f;
        Check("preflight: unconfirmed display rate is unknown", StatusOf(i, "display") == PreflightStatus.Unknown);

        i = GoodInputs(); i.CamerasPlaying = false;
        Check("preflight: cameras not running fails", StatusOf(i, "cameras") == PreflightStatus.Fail);
        i = GoodInputs(); i.GitDirty = true;
        Check("preflight: build from unsaved changes warns", StatusOf(i, "build") == PreflightStatus.Warn);
        i = GoodInputs(); i.GitSha = "";
        Check("preflight: unstamped build is unknown", StatusOf(i, "build") == PreflightStatus.Unknown);
    }

    // ---- session retention (which old folders the headset may clear) ----

    private const string CsvHeaderLine =
        "schema_version,timestamp_session,frame_number,event_type,correction_source,mode,subtype,detail";

    private static string MakeSession(string root, string name, DateTime mtimeUtc, bool withWalk,
                                      bool experimentCsv = true, bool devCsvMentionsWalk = false)
    {
        string dir = System.IO.Path.Combine(root, name);
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "session.log"), "log\n");
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "session.json"), "{}\n");
        if (experimentCsv)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(CsvHeaderLine);
            sb.AppendLine("1,0.1,1,session_event,system,n/a,session_start,\"build=x\"");
            sb.AppendLine("1,0.2,2,state_snapshot,apriltag_single,observe,,");
            if (withWalk) sb.AppendLine("1,9.0,900,walk_event,system,n/a,,");
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "P014_1700000000000.csv"), sb.ToString());
        }
        if (devCsvMentionsWalk)
        {
            // A dev CSV (no event_type header) must never count as walk data,
            // whatever its rows happen to contain.
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "headset_poses.csv"),
                "t,x,y,z\n1,0,0,0,walk_event,\n");
        }
        System.IO.Directory.SetLastWriteTimeUtc(dir, mtimeUtc);
        return dir;
    }

    private static void Retention()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "qck_retention_" + Guid.NewGuid().ToString("N"));
        string sessions = System.IO.Path.Combine(root, "Sessions");
        string index = System.IO.Path.Combine(root, "session_keep_index.txt");
        System.IO.Directory.CreateDirectory(sessions);
        try
        {
            var t0 = new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc);
            // Oldest first: a real session, an idle launch, a dev-only folder,
            // then five recent idle launches.
            string realOld   = MakeSession(sessions, "s01_real",  t0.AddDays(1), withWalk: true);
            string idleOld   = MakeSession(sessions, "s02_idle",  t0.AddDays(2), withWalk: false);
            string noCsvOld  = MakeSession(sessions, "s03_nocsv", t0.AddDays(3), withWalk: false, experimentCsv: false, devCsvMentionsWalk: true);
            string realOld2  = MakeSession(sessions, "s04_real",  t0.AddDays(4), withWalk: true);
            for (int n = 5; n <= 9; n++)
                MakeSession(sessions, "s0" + n + "_idle", t0.AddDays(n), withWalk: false);

            Check("retention: folder with a walk row holds walk data", QuestBuild.SessionRetention.HoldsWalkData(realOld));
            Check("retention: idle launch holds no walk data", !QuestBuild.SessionRetention.HoldsWalkData(idleOld));
            Check("retention: dev CSV alone is not walk data", !QuestBuild.SessionRetention.HoldsWalkData(noCsvOld));
            Check("retention: missing folder is kept (cannot be judged)", QuestBuild.SessionRetention.HoldsWalkData(System.IO.Path.Combine(sessions, "nope")));

            var r = QuestBuild.SessionRetention.Roll(sessions, 5, index);
            Check("retention: two idle old folders deleted", r.Deleted == 2 && r.DeleteErrors == 0);
            Check("retention: two old real sessions kept", r.KeptWithWalkData == 2);
            Check("retention: real session 1 still on disk", System.IO.Directory.Exists(realOld));
            Check("retention: real session 2 still on disk", System.IO.Directory.Exists(realOld2));
            Check("retention: its CSV is intact", System.IO.File.Exists(System.IO.Path.Combine(realOld, "P014_1700000000000.csv")));
            Check("retention: old idle launch removed", !System.IO.Directory.Exists(idleOld));
            Check("retention: old dev-only folder removed", !System.IO.Directory.Exists(noCsvOld));
            Check("retention: newest five untouched", System.IO.Directory.GetDirectories(sessions).Length == 7);
            Check("retention: index remembers the kept folders",
                System.IO.File.Exists(index) && System.IO.File.ReadAllText(index).Contains("s01_real")
                && System.IO.File.ReadAllText(index).Contains("s04_real"));
            Check("retention: kept folder's timestamp not disturbed",
                System.IO.Directory.GetLastWriteTimeUtc(realOld) == t0.AddDays(1));

            // Second launch: nothing new to delete, kept ones answered from the index.
            var r2 = QuestBuild.SessionRetention.Roll(sessions, 5, index);
            Check("retention: second pass deletes nothing", r2.Deleted == 0 && r2.KeptWithWalkData == 2);

            // Many launches later the real sessions are still there.
            for (int n = 10; n <= 40; n++)
                MakeSession(sessions, "s" + n + "_idle", t0.AddDays(n), withWalk: false);
            var r3 = QuestBuild.SessionRetention.Roll(sessions, 5, index);
            Check("retention: 31 more idle launches clear only idle folders",
                r3.KeptWithWalkData == 2 && System.IO.Directory.Exists(realOld) && System.IO.Directory.Exists(realOld2)
                && System.IO.Directory.GetDirectories(sessions).Length == 7);

            // A lost index costs only a re-read, never data.
            System.IO.File.Delete(index);
            var r4 = QuestBuild.SessionRetention.Roll(sessions, 5, index);
            Check("retention: lost index still keeps real sessions", r4.Deleted == 0 && r4.KeptWithWalkData == 2);

            // Cleared on purpose (after a pull): the index forgets it.
            System.IO.Directory.Delete(realOld, true);
            QuestBuild.SessionRetention.Roll(sessions, 5, index);
            Check("retention: index forgets a folder that was cleared",
                !System.IO.File.ReadAllText(index).Contains("s01_real") && System.IO.File.ReadAllText(index).Contains("s04_real"));

            Check("retention: missing root is a no-op",
                QuestBuild.SessionRetention.Roll(System.IO.Path.Combine(root, "absent"), 5, index).Deleted == 0);
        }
        finally
        {
            try { System.IO.Directory.Delete(root, true); } catch { }
        }
    }
}
