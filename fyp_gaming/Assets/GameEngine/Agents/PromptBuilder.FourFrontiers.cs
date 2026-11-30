using System;

namespace LuanShi.Engine
{
    public static partial class PromptBuilder
    {
        public const string LegacyFourFrontiersVersionSuffix = "+four-frontiers-1";
        public const string FourFrontiersVersionSuffix = "+four-frontiers-2";

        public static bool HasLegacyFourFrontiersPromptVersion(string version)
            => ContainsFeatureSuffix(version, LegacyFourFrontiersVersionSuffix);

        public static bool HasCurrentFourFrontiersPromptVersion(string version)
            => ContainsFeatureSuffix(version, FourFrontiersVersionSuffix);

        private static bool ContainsFeatureSuffix(string version, string suffix)
        {
            if (string.IsNullOrEmpty(version) || string.IsNullOrEmpty(suffix)) return false;
            return version.EndsWith(suffix, StringComparison.Ordinal)
                || version.IndexOf(suffix + "+", StringComparison.Ordinal) >= 0;
        }

        private static string StripFourFrontiersSuffix(string version)
        {
            if (string.IsNullOrEmpty(version)) return version;
            // The reflection-loop identity is appended after the scoring suffix; every recognition
            // chain starts here, so a loop recording is read with the same rules as a loop-off one.
            if (version.EndsWith(LoopVersionSuffix, StringComparison.Ordinal))
                version = version.Substring(0, version.Length - LoopVersionSuffix.Length);
            if (version.EndsWith(FourFrontiersVersionSuffix, StringComparison.Ordinal))
                return version.Substring(0, version.Length - FourFrontiersVersionSuffix.Length);
            if (version.EndsWith(LegacyFourFrontiersVersionSuffix, StringComparison.Ordinal))
                return version.Substring(0, version.Length - LegacyFourFrontiersVersionSuffix.Length);
            return version;
        }

        private const string UnificationOnlyGoal = "the engine's only implemented victory is unification";
        private const string UnificationGoal = "one implemented victory is unification";
        private const string LegacyFourFrontiersRule = "\n\nFOUR FRONTIERS VICTORY RULE: Unification wins immediately. "
            + "If no faction has unified the map, after season 30 resolves the winner is the faction "
            + "with the most owned cities. Ties are broken by total population in owned cities, then "
            + "total food, then total gold, then faction prestige, all higher first. A complete tie is a draw.\n";
        private const string FourFrontiersRule = "\n\nFOUR FRONTIERS VICTORY RULE: Unification wins immediately. "
            + "If no faction has unified the map, after season 30 resolves the winner is the faction "
            + "with the most owned cities. Ties are broken by faction prestige, then total population "
            + "in owned cities, then total gold in owned cities, all higher first. A complete tie is a draw.\n";

        public static void ApplyFourFrontiersRules(string scenarioId, ref string system, ref string version,
            string scoreRule = null)
        {
            if (!CompactScenario.UsesFrontierScore(scenarioId)) return;
            bool historicalV1 = FourFrontiersScoreRules.IsHistoricalV1(scoreRule);
            system = (system ?? "").Replace(UnificationOnlyGoal, UnificationGoal)
                .Replace("No score or other objective exists in this build. ", "")
                .Replace("The host may stop the match after a season limit that this prompt does not state.", "")
                + (historicalV1 ? LegacyFourFrontiersRule : FourFrontiersRule);
            version = (version ?? "") + (historicalV1 ? LegacyFourFrontiersVersionSuffix : FourFrontiersVersionSuffix);
        }
    }
}
