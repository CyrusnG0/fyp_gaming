using System;
using System.Collections.Generic;

namespace LuanShi.Engine
{
    /// <summary>
    /// Offline analysis helpers for the reflection-loop pilot. Nothing here runs during a match.
    /// </summary>
    public static class LoopMetrics
    {
        public const int DefaultPhraseWords = 5;

        /// <summary>
        /// Heuristic for "a THINK note builds on the previous note": the new note repeats a run of at
        /// least <paramref name="phraseWords"/> consecutive words of the previous note (case and
        /// punctuation ignored). It is a greppable proxy, not proof that the model used or understood
        /// the earlier note, and a verbatim copy of the whole note also counts. Returns false when
        /// either note is empty.
        /// </summary>
        public static bool BuildsOnPreviousNote(string previous, string current, int phraseWords = DefaultPhraseWords)
        {
            if (string.IsNullOrWhiteSpace(previous) || string.IsNullOrWhiteSpace(current)) return false;
            if (phraseWords < 1) phraseWords = 1;
            string[] prev = Words(previous), cur = Words(current);
            if (prev.Length < phraseWords) return false;
            var phrases = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i + phraseWords <= prev.Length; i++)
                phrases.Add(string.Join(" ", prev, i, phraseWords));
            for (int i = 0; i + phraseWords <= cur.Length; i++)
                if (phrases.Contains(string.Join(" ", cur, i, phraseWords))) return true;
            return false;
        }

        /// <summary>
        /// The longest run of consecutive words (lower-cased, punctuation removed) that appears in both
        /// notes, or null when it is shorter than <paramref name="minWords"/>. Used to quote the
        /// overlap behind a BuildsOnPreviousNote result.
        /// </summary>
        public static string LongestSharedRun(string previous, string current, int minWords = DefaultPhraseWords)
        {
            if (string.IsNullOrWhiteSpace(previous) || string.IsNullOrWhiteSpace(current)) return null;
            string[] a = Words(previous), b = Words(current);
            int best = 0, bestEnd = 0;
            var run = new int[b.Length + 1];
            for (int i = 1; i <= a.Length; i++)
            {
                for (int j = b.Length; j >= 1; j--)
                {
                    run[j] = a[i - 1] == b[j - 1] ? run[j - 1] + 1 : 0;
                    if (run[j] > best) { best = run[j]; bestEnd = j; }
                }
                run[0] = 0;
            }
            return best >= Math.Max(1, minWords) ? string.Join(" ", b, bestEnd - best, best) : null;
        }

        private static string[] Words(string text)
        {
            var words = new List<string>();
            var current = new System.Text.StringBuilder();
            foreach (char c in text)
            {
                if (char.IsLetterOrDigit(c)) current.Append(char.ToLowerInvariant(c));
                else if (current.Length > 0) { words.Add(current.ToString()); current.Clear(); }
            }
            if (current.Length > 0) words.Add(current.ToString());
            return words.ToArray();
        }
    }
}
