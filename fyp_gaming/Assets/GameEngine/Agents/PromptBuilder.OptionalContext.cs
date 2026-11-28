using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LuanShi.Engine
{
    public static partial class PromptBuilder
    {
        /// <summary>
        /// Optional context in the order it is given up when a bounded prompt cannot hold everything:
        /// earlier retained inquiry results, then long-term memory (lowest ranked first), then older
        /// seat history (oldest first). The observation, candidate options, the current note decision
        /// and the legal march options are never in this list. Whatever is left out is named in a short
        /// notice so the prompt never implies the model has seen it.
        /// </summary>
        private sealed class OptionalContext
        {
            public IReadOnlyList<string> History;
            public IReadOnlyList<LlmMemory> Memories;
            public IReadOnlyList<string> Retained;
            /// <summary>Null when nothing was left out; otherwise a complete section ending in a newline.</summary>
            public string Notice;
        }

        private const int OptionalHistoryKept = 3;

        /// <summary>
        /// Level 0 is the input unchanged. Each later level leaves out strictly more than the one
        /// before it. Levels that would leave out nothing new are skipped, so an input with no optional
        /// context yields only level 0.
        /// </summary>
        private static List<OptionalContext> OptionalContextLevels(IReadOnlyList<string> history,
            IReadOnlyList<LlmMemory> memories, IReadOnlyList<string> retained)
        {
            int historyCount = history == null ? 0 : history.Count;
            int memoryCount = memories == null ? 0 : memories.Count;
            int retainedCount = retained == null ? 0 : retained.Count;
            var levels = new List<OptionalContext>
            {
                new OptionalContext { History = history, Memories = memories, Retained = retained },
            };
            int lastRetained = retainedCount, lastMemory = memoryCount, lastHistory = historyCount;

            void Add(int keepRetained, int keepMemory, int keepHistory)
            {
                if (keepRetained == lastRetained && keepMemory == lastMemory && keepHistory == lastHistory)
                    return;
                lastRetained = keepRetained; lastMemory = keepMemory; lastHistory = keepHistory;
                levels.Add(new OptionalContext
                {
                    // Memories arrive best first and history oldest first: keep the best and the newest.
                    Retained = keepRetained == retainedCount ? retained : null,
                    Memories = keepMemory == memoryCount ? memories : Prefix(memories, keepMemory),
                    History = keepHistory == historyCount ? history : Suffix(history, keepHistory),
                    Notice = OptionalContextNotice(retainedCount - keepRetained, memoryCount - keepMemory,
                        historyCount - keepHistory),
                });
            }

            Add(0, memoryCount, historyCount);
            Add(0, (memoryCount + 2) / 3, historyCount);
            Add(0, 0, historyCount);
            // The newest few entries carry the engine's feedback on the seat's own last orders, so they
            // are never left out.
            Add(0, 0, Math.Min(historyCount, OptionalHistoryKept));
            return levels;
        }

        private static IReadOnlyList<LlmMemory> Prefix(IReadOnlyList<LlmMemory> memories, int count)
        {
            var kept = new List<LlmMemory>(count);
            for (int i = 0; i < count && memories != null && i < memories.Count; i++) kept.Add(memories[i]);
            return kept;
        }

        private static IReadOnlyList<string> Suffix(IReadOnlyList<string> history, int count)
        {
            var kept = new List<string>(count);
            if (history == null) return kept;
            for (int i = Math.Max(0, history.Count - count); i < history.Count; i++) kept.Add(history[i]);
            return kept;
        }

        private static string OptionalContextNotice(int retained, int memories, int history)
        {
            if (retained <= 0 && memories <= 0 && history <= 0) return null;
            var parts = new List<string>(3);
            string Inv(int n) => n.ToString(CultureInfo.InvariantCulture);
            if (retained > 0)
                parts.Add(Inv(retained) + " earlier inquiry result" + (retained == 1 ? "" : "s"));
            if (memories > 0)
                parts.Add(Inv(memories) + " long-term memory " + (memories == 1 ? "entry" : "entries"));
            if (history > 0)
                parts.Add(Inv(history) + " older seat-history " + (history == 1 ? "entry" : "entries"));
            var sb = new StringBuilder(192);
            sb.Append("\nCONTEXT LEFT OUT OF THIS PROMPT (size limit): ");
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) sb.Append(i == parts.Count - 1 ? " and " : ", ");
                sb.Append(parts[i]);
            }
            sb.Append(" to keep the legal march options and the observation within the size limit. "
                + "That context is not available to you this turn.\n");
            return sb.ToString();
        }

        /// <summary>
        /// The same view with armies that have at least one offered destination first (stable). Army
        /// trimming keeps the first N armies, so without this a leading army that offers nothing (already
        /// marched, blocked) would use up the last remaining slot and leave the prompt with no destination.
        /// Returns the view itself when nothing needs reordering, so untrimmed output never changes.
        /// </summary>
        private static MovementView DestinationsFirst(MovementView view)
        {
            if (view == null || view.Armies == null || view.Armies.Count < 2) return view;
            bool Offers(ArmyMovePlan a) => a != null && a.Options != null && a.Options.Count > 0;
            if (Offers(view.Armies[0])) return view;
            var withDestinations = new List<ArmyMovePlan>();
            var without = new List<ArmyMovePlan>();
            foreach (ArmyMovePlan army in view.Armies) (Offers(army) ? withDestinations : without).Add(army);
            if (withDestinations.Count == 0) return view;
            withDestinations.AddRange(without);
            return new MovementView
            {
                SeatId = view.SeatId, Season = view.Season, CommandPoints = view.CommandPoints,
                MarchOrderCost = view.MarchOrderCost, Armies = withDestinations,
                SpatialContext = view.SpatialContext,
            };
        }

        /// <summary>True when the bounded prompt carries every legal march option of every army.</summary>
        private static bool MovementComplete(SpatialTruncationReport report)
            => report == null || (report.MoveOptionsDropped == 0 && report.ArmiesDropped == 0);
    }
}
