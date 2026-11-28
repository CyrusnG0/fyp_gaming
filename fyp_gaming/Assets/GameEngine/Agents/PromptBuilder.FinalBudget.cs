using System.Collections.Generic;

namespace LuanShi.Engine
{
    public static partial class PromptBuilder
    {
        /// <summary>
        /// Builds the conversion-enabled prompt against the final system and version identity.
        /// User sections inserted by the caller are reserved before any optional content is trimmed.
        /// Returns the smallest candidate if mandatory content still cannot fit; the runner rejects
        /// that candidate before dispatch. Legacy builders remain unchanged when the feature is off.
        /// </summary>
        public static string UserPromptWithFinalBudget(Observation observation,
            IReadOnlyList<ActionOption> options, IReadOnlyList<string> history,
            int requestsLeft, int actionsLeft, MovementView movement, SpatialContextView spatial,
            SpatialContextOptions spatialOptions, int limit, string version, int systemChars,
            int reservedUserChars, IReadOnlyList<LlmMemory> memories, string inquiryResult,
            LlmPersona persona, bool attackEnabled, AttackView attacks, string note,
            IReadOnlyList<string> retained, out SpatialTruncationReport spatialReport)
        {
            string attackNotice = attackEnabled ? ActionCatalogue.AttackNotice(attacks) : null;
            if (spatialOptions != null && spatialOptions.IsEnabled)
            {
                // The spatial assembler accounts for the not-yet-inserted section as reserved
                // overhead. The runner records actual system/user counts after insertion.
                return AssembleBoundedSpatialPrompt(observation, options, history, requestsLeft,
                    actionsLeft, movement, spatial, spatialOptions, limit, version,
                    systemChars + reservedUserChars, memories, inquiryResult, persona, attackNotice,
                    retained, note, out spatialReport);
            }

            spatialReport = null;
            List<OptionalContext> levels = OptionalContextLevels(history, memories, retained);
            string Render(OptionalContext level, string moves, string strategicNote)
            {
                string text = BuildUserPrompt(observation, options, level.History, requestsLeft, actionsLeft,
                    version, moves, level.Memories, inquiryResult, persona, attackNotice, level.Retained,
                    strategicNote);
                return level.Notice == null ? text : InsertBeforeCandidates(text, level.Notice);
            }
            bool Fits(string text) => systemChars + reservedUserChars + text.Length <= limit;
            string movementText = movement == null ? null : MovementOptionsText(movement);

            // Order of what is given up: earlier retained results, long-term memory and older history
            // (each named in the prompt), then the saved note (the caller then adds its own notice),
            // and only then legal movement, which must still list every army with a legal option.
            string candidate = null;
            for (int variant = 0; variant < 2; variant++)
            {
                string variantNote = variant == 0 ? note : null;
                if (variant == 0 && string.IsNullOrEmpty(note)) continue;
                // With the note gone the historical order also drops retained results first.
                int start = variant == 1 && !string.IsNullOrEmpty(note)
                    && retained != null && retained.Count > 0 && levels.Count > 1 ? 1 : 0;
                for (int i = start; i < levels.Count; i++)
                {
                    candidate = Render(levels[i], movementText, variantNote);
                    if (Fits(candidate)) return candidate;
                }
            }
            if (candidate == null || movement == null) return candidate ?? Render(levels[0], movementText, null);

            OptionalContext leanest = levels[levels.Count - 1];
            int maxOptions = 0;
            if (movement.Armies != null)
                foreach (ArmyMovePlan army in movement.Armies)
                    if (army?.Options != null && army.Options.Count > maxOptions)
                        maxOptions = army.Options.Count;
            // Largest per-army option count that fits (binary search); one option per army is the floor.
            string best = null;
            int lo = 1, hi = maxOptions - 1;
            while (lo <= hi)
            {
                int mid = lo + (hi - lo) / 2;
                string attempt = Render(leanest, MovementOptionsText(movement, mid), null);
                if (Fits(attempt)) { best = attempt; lo = mid + 1; }
                else hi = mid - 1;
            }
            if (best != null) return best;
            if (maxOptions == 0) return Render(leanest, MovementOptionsText(movement, 0), null);
            // Armies may be left out (the section counts them), never all of them.
            int armies = movement.Armies == null ? 0 : movement.Armies.Count;
            string smallest = null;
            MovementView destinationsFirst = DestinationsFirst(movement);
            for (int count = armies - 1; count >= 1; count--)
            {
                smallest = Render(leanest, MovementOptionsText(destinationsFirst, 1, count), null);
                if (Fits(smallest)) return smallest;
            }
            // Not even one army fits: return the floor over the limit so the runner fails closed.
            return smallest ?? Render(leanest, MovementOptionsText(movement, 1), null);
        }
    }
}
