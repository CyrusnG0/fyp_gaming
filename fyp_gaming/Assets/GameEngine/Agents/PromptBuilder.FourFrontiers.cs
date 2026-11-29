using System;

namespace LuanShi.Engine
{
    public static partial class PromptBuilder
    {
        public const string FourFrontiersVersionSuffix = "+four-frontiers-1";
        private static string StripFourFrontiersSuffix(string version)
            => version != null && version.EndsWith(FourFrontiersVersionSuffix, StringComparison.Ordinal)
                ? version.Substring(0, version.Length - FourFrontiersVersionSuffix.Length) : version;
        private const string UnificationOnlyGoal = "the engine's only implemented victory is unification";
        private const string UnificationGoal = "one implemented victory is unification";
        private const string FourFrontiersRule = "\n\nFOUR FRONTIERS VICTORY RULE: Unification wins immediately. "
            + "If no faction has unified the map, after season 30 resolves the winner is the faction "
            + "with the most owned cities. Ties are broken by total population in owned cities, then "
            + "total food, then total gold, then faction prestige, all higher first. A complete tie is a draw.\n";

        public static void ApplyFourFrontiersRules(string scenarioId, ref string system, ref string version)
        {
            if (!string.Equals(scenarioId, CompactScenario.FourFrontiersId, StringComparison.Ordinal)) return;
            system = (system ?? "").Replace(UnificationOnlyGoal, UnificationGoal)
                .Replace("No score or other objective exists in this build. ", "")
                .Replace("The host may stop the match after a season limit that this prompt does not state.", "")
                + FourFrontiersRule;
            version = (version ?? "") + FourFrontiersVersionSuffix;
        }
    }
}
