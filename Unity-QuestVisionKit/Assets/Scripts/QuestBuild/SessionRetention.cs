using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace QuestBuild
{
    /// <summary>
    /// Decides which old session folders the headset may clear on launch.
    ///
    /// Rule: beyond the newest <c>keep</c> folders, a folder is deleted ONLY if
    /// it holds no walk data. A folder whose experiment CSV contains at least
    /// one <c>walk_event</c> row is never deleted automatically - it stays until
    /// someone copies it off and clears it on purpose
    /// (<c>Tools/Pull-Sessions.ps1 -Cleanup</c>).
    ///
    /// Why: every app launch creates a session folder, idle launches included,
    /// and the experiment CSV lives inside it. The previous rule (keep the
    /// newest N, delete the rest, whatever they hold) silently destroyed real
    /// sessions once enough launches had piled up on top of them.
    ///
    /// Anything uncertain is kept: unreadable file, oversized file, any I/O
    /// error. Deleting is the only irreversible outcome here, so it needs a
    /// positive "this is an idle launch" finding.
    ///
    /// Pure System.IO - no UnityEngine - so it runs in the off-device tests
    /// (<c>Tests/OffDevice</c>) against a temp folder.
    /// </summary>
    public static class SessionRetention
    {
        /// <summary>Stop reading a CSV after this many bytes without a verdict
        /// and KEEP the folder. Walk rows appear early in a real session; a
        /// file this large with none is unusual enough not to delete unseen.</summary>
        public const long MaxScanBytesPerFile = 16L * 1024L * 1024L;

        /// <summary>Marker of the experiment CSV (its header names this column);
        /// the per-frame dev CSVs do not have it and are skipped unread.</summary>
        const string ExperimentHeaderToken = "event_type";

        /// <summary>A walk row, as written by LogEvent (event_type column).</summary>
        const string WalkRowToken = ",walk_event,";

        public struct Result
        {
            /// <summary>Idle-launch folders removed.</summary>
            public int Deleted;
            /// <summary>Folders beyond the newest <c>keep</c> that were left
            /// alone because they hold walk data (or could not be judged).</summary>
            public int KeptWithWalkData;
            /// <summary>Folders that should have gone but could not be deleted.</summary>
            public int DeleteErrors;
        }

        /// <summary>
        /// Apply the rule to <paramref name="sessionsRoot"/>.
        /// <paramref name="keepIndexPath"/> is a small text file (one folder
        /// name per line) remembering which old folders were already found to
        /// hold walk data, so they are not re-read on every launch. It lives
        /// OUTSIDE the session folders so their timestamps are not disturbed.
        /// </summary>
        public static Result Roll(string sessionsRoot, int keep, string keepIndexPath)
        {
            var result = new Result();
            if (keep < 1) keep = 1;

            var info = new DirectoryInfo(sessionsRoot);
            if (!info.Exists) return result;

            var all = info.GetDirectories();
            var candidates = all
                .OrderByDescending(d => d.LastWriteTimeUtc)
                .Skip(keep)
                .ToList();

            var index = ReadIndex(keepIndexPath);
            bool indexChanged = false;

            foreach (var d in candidates)
            {
                if (index.Contains(d.Name))
                {
                    result.KeptWithWalkData++;
                    continue;
                }

                if (HoldsWalkData(d.FullName))
                {
                    result.KeptWithWalkData++;
                    index.Add(d.Name);
                    indexChanged = true;
                    continue;
                }

                try
                {
                    d.Delete(recursive: true);
                    result.Deleted++;
                }
                catch
                {
                    result.DeleteErrors++;
                }
            }

            // Forget folders that are gone (cleared after a pull).
            var existing = new HashSet<string>(all.Select(d => d.Name), StringComparer.Ordinal);
            int before = index.Count;
            index.RemoveWhere(name => !existing.Contains(name));
            if (index.Count != before) indexChanged = true;

            if (indexChanged) WriteIndex(keepIndexPath, index);

            RollLegacyFlatLogs(info, keep);
            return result;
        }

        /// <summary>
        /// True when the folder has an experiment CSV with at least one walk
        /// row - and also whenever that cannot be ruled out (see class notes).
        /// </summary>
        public static bool HoldsWalkData(string folder)
        {
            try
            {
                foreach (var csv in Directory.GetFiles(folder, "*.csv"))
                {
                    // FileShare.ReadWrite: never fight another reader/writer.
                    using (var stream = new FileStream(csv, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        string header = reader.ReadLine();
                        if (header == null || header.IndexOf(ExperimentHeaderToken, StringComparison.Ordinal) < 0)
                            continue;   // a dev CSV (poses, stats, ...) - not the experiment file

                        long scanned = header.Length;
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            if (line.IndexOf(WalkRowToken, StringComparison.Ordinal) >= 0) return true;
                            scanned += line.Length + 1;
                            if (scanned > MaxScanBytesPerFile) return true;   // too big to judge - keep
                        }
                    }
                }
                return false;
            }
            catch
            {
                return true;   // could not read - keep
            }
        }

        static HashSet<string> ReadIndex(string path)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    foreach (var raw in File.ReadAllLines(path))
                    {
                        var name = raw.Trim();
                        if (name.Length > 0) set.Add(name);
                    }
                }
            }
            catch { /* a lost index only costs a re-read */ }
            return set;
        }

        static void WriteIndex(string path, HashSet<string> index)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                var names = index.OrderBy(n => n, StringComparer.Ordinal).ToArray();
                string tmp = path + ".tmp";
                File.WriteAllLines(tmp, names);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch { /* a lost index only costs a re-read */ }
        }

        /// <summary>Legacy cleanup, unchanged: flat <c>&lt;id&gt;.log</c> +
        /// <c>&lt;id&gt;.json</c> pairs at the root from pre-folder builds.
        /// These are debug logs only - never experiment data.</summary>
        static void RollLegacyFlatLogs(DirectoryInfo info, int keep)
        {
            try
            {
                var orphanLogs = info.GetFiles("*.log")
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .Skip(keep)
                    .ToList();
                foreach (var log in orphanLogs)
                {
                    var sidecar = Path.ChangeExtension(log.FullName, ".json");
                    try { log.Delete(); } catch { }
                    try { if (File.Exists(sidecar)) File.Delete(sidecar); } catch { }
                }
            }
            catch { /* swallow */ }
        }
    }
}
