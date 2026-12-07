using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace LuanShi.Engine
{
    public enum ReplayNoteSectionKind
    {
        Situation = 0,
        Plan = 1,
        Goal = 2,
        Research = 3,
        Unknowns = 4,
    }

    public sealed class ReplayNoteSection
    {
        public ReplayNoteSectionKind Kind;
        /// <summary>Presenter-facing label for the part. Not part of the model's words.</summary>
        public string Title;
        /// <summary>A verbatim slice of the recorded note, labels included. Nothing is reworded or removed.</summary>
        public string Text;
    }

    /// <summary>
    /// Splits a recorded Model Memory note into labelled parts for display only. The models write one free-text
    /// paragraph and mark parts with sentence-initial labels such as "Plan next turn (Season 2, +5 CP):",
    /// "Milestone:", "Research:" and "Unknowns:". The parts together hold exactly the recorded text, so the note
    /// stays the model's own words; only its presentation changes. A note with no plan label is returned as null,
    /// so the caller keeps showing the plain text.
    /// </summary>
    public static class ReplayNoteSections
    {
        // A label opens a sentence (start of text, or after . ; ! ? ) and whitespace) and ends with a colon.
        // "Plan" labels may carry a short qualifier before the colon, e.g. "PLAN THIS TURN (5 CP)".
        private static readonly Regex Marker = new Regex(
            @"(?:^|(?<=[.;!?)]\s)|(?<=\n))(?<label>plan\b[^:\n]{0,40}|next\s+milestone|milestone|unknowns?|untested|research)\s*:\s",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static IReadOnlyList<ReplayNoteSection> Split(string note)
        {
            if (string.IsNullOrWhiteSpace(note)) return null;

            MatchCollection matches = Marker.Matches(note);
            if (matches.Count == 0) return null;

            var starts = new List<int>();
            var kinds = new List<ReplayNoteSectionKind>();
            foreach (Match m in matches)
            {
                starts.Add(m.Index);
                kinds.Add(KindOf(m.Groups["label"].Value));
            }

            var parts = new List<ReplayNoteSection>();
            string lead = note.Substring(0, starts[0]).Trim();
            if (lead.Length > 0) parts.Add(Make(ReplayNoteSectionKind.Situation, lead));
            for (int i = 0; i < starts.Count; i++)
            {
                int end = i + 1 < starts.Count ? starts[i + 1] : note.Length;
                string text = note.Substring(starts[i], end - starts[i]).Trim();
                if (text.Length > 0) parts.Add(Make(kinds[i], text));
            }

            bool hasPlan = false;
            foreach (ReplayNoteSection p in parts) if (p.Kind == ReplayNoteSectionKind.Plan) hasPlan = true;
            if (!hasPlan) return null;

            // Plan first, then goal, then what it saw, research and gaps. Stable within each kind.
            var ordered = new List<ReplayNoteSection>(parts.Count);
            foreach (ReplayNoteSectionKind kind in DisplayOrder)
                foreach (ReplayNoteSection p in parts)
                    if (p.Kind == kind) ordered.Add(p);
            return ordered;
        }

        private static readonly ReplayNoteSectionKind[] DisplayOrder =
        {
            ReplayNoteSectionKind.Plan,
            ReplayNoteSectionKind.Goal,
            ReplayNoteSectionKind.Situation,
            ReplayNoteSectionKind.Research,
            ReplayNoteSectionKind.Unknowns,
        };

        private static ReplayNoteSectionKind KindOf(string label)
        {
            string l = label.Trim().ToLowerInvariant();
            if (l.StartsWith("plan", StringComparison.Ordinal)) return ReplayNoteSectionKind.Plan;
            if (l.Contains("milestone")) return ReplayNoteSectionKind.Goal;
            if (l.StartsWith("unknown", StringComparison.Ordinal) || l.StartsWith("untested", StringComparison.Ordinal))
                return ReplayNoteSectionKind.Unknowns;
            return ReplayNoteSectionKind.Research;
        }

        private static ReplayNoteSection Make(ReplayNoteSectionKind kind, string text)
            => new ReplayNoteSection { Kind = kind, Title = TitleOf(kind), Text = text };

        public static string TitleOf(ReplayNoteSectionKind kind)
        {
            switch (kind)
            {
                case ReplayNoteSectionKind.Plan: return "PLAN FOR NEXT TURN";
                case ReplayNoteSectionKind.Goal: return "GOAL";
                case ReplayNoteSectionKind.Research: return "RESEARCH";
                case ReplayNoteSectionKind.Unknowns: return "WHAT IT DID NOT KNOW";
                default: return "WHAT IT SAW";
            }
        }
    }
}
