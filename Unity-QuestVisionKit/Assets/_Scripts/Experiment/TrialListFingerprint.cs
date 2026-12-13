using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>
/// Short, stable fingerprints for a trial list, so the data can say WHICH
/// trial list a session ran and crash recovery can tell "same list as before"
/// from "a different file was pushed".
///
/// Two flavours:
///   - <see cref="OfRows"/>: over the PARSED rows (order-independent, ignores
///     comments/whitespace/formatting). This is the one logged in
///     <c>trial_csv</c> and stored in the crash-recovery checkpoint.
///   - <see cref="OfText"/>: over the raw file text with line endings and
///     trailing whitespace normalised. Used only to answer "is the file on the
///     device a byte-for-byte copy of the bundled template?".
///
/// Plain C# on purpose (no UnityEngine) so it can be unit-tested off-device.
/// 64-bit FNV-1a, printed as 16 lowercase hex characters. Not cryptographic -
/// it only needs to make an accidental match between two different trial
/// lists vanishingly unlikely.
/// </summary>
public static class TrialListFingerprint
{
    private const ulong FnvOffset = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    /// <summary>Fingerprint of the parsed rows. "none" for a null/empty list.</summary>
    public static string OfRows(IEnumerable<TrialCondition> rows)
    {
        if (rows == null) return "none";

        var sorted = new List<TrialCondition>();
        foreach (var r in rows)
            if (r != null) sorted.Add(r);
        if (sorted.Count == 0) return "none";
        sorted.Sort((a, b) => a.TrialNumber.CompareTo(b.TrialNumber));

        var sb = new StringBuilder(sorted.Count * 24);
        foreach (var r in sorted)
        {
            // F4 (0.1 mm) rather than round-trip formatting: identical text on
            // every runtime (Mono, IL2CPP, .NET), which "R" does not promise.
            sb.Append(r.TrialNumber.ToString(CultureInfo.InvariantCulture)).Append('|')
              .Append(r.IsActive ? '1' : '0').Append('|')
              .Append(r.MoveTowardsUser ? '1' : '0').Append('|')
              .Append(r.TriggerDistance.ToString("F4", CultureInfo.InvariantCulture)).Append('|')
              .Append(r.PerturbationDistance.ToString("F4", CultureInfo.InvariantCulture)).Append('\n');
        }
        return Hash(sb.ToString());
    }

    /// <summary>Fingerprint of raw file text. Line endings, trailing whitespace
    /// and blank lines are ignored; everything else (including comments) counts.
    /// "none" for null/blank text.</summary>
    public static string OfText(string text)
    {
        if (string.IsNullOrEmpty(text)) return "none";

        var sb = new StringBuilder(text.Length);
        foreach (var rawLine in text.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r', ' ', '\t');
            if (line.Length == 0) continue;
            sb.Append(line).Append('\n');
        }
        return sb.Length == 0 ? "none" : Hash(sb.ToString());
    }

    private static string Hash(string s)
    {
        ulong h = FnvOffset;
        // UTF-8 bytes so the value does not depend on the platform's char width.
        foreach (byte b in Encoding.UTF8.GetBytes(s))
        {
            h ^= b;
            unchecked { h *= FnvPrime; }
        }
        return h.ToString("x16", CultureInfo.InvariantCulture);
    }
}
