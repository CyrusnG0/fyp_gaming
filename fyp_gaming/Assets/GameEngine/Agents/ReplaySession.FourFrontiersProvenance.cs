using System;

namespace LuanShi.Engine
{
    public sealed partial class ReplaySession
    {
        private readonly struct FourFrontiersScoreRuleResolution
        {
            public readonly string SharedEngineRule;
            public readonly string EstablishedRule;
            public readonly FourFrontiersScoreRuleProvenance Provenance;
            public readonly bool RuleEstablished;
            public readonly string Note;

            public FourFrontiersScoreRuleResolution(string sharedEngineRule, string establishedRule,
                FourFrontiersScoreRuleProvenance provenance, bool ruleEstablished, string note)
            {
                SharedEngineRule = sharedEngineRule;
                EstablishedRule = establishedRule;
                Provenance = provenance;
                RuleEstablished = ruleEstablished;
                Note = note;
            }
        }

        private static FourFrontiersScoreRuleResolution ResolveFourFrontiersScoreRuleInfo(ReplayBundle bundle)
        {
            if (bundle == null)
                return new FourFrontiersScoreRuleResolution(
                    FourFrontiersScoreRules.Current, null, FourFrontiersScoreRuleProvenance.NotApplicable, true, null);

            string scenarioId = bundle.Summary?.ScenarioId ?? bundle.Bootstrap?.ScenarioId;
            if (string.IsNullOrEmpty(scenarioId)) scenarioId = null;
            string sumScenario = string.IsNullOrEmpty(bundle.Summary?.ScenarioId) ? null : bundle.Summary.ScenarioId;
            string bootScenario = string.IsNullOrEmpty(bundle.Bootstrap?.ScenarioId) ? null : bundle.Bootstrap.ScenarioId;
            if (sumScenario != null && bootScenario != null && !string.Equals(sumScenario, bootScenario, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"Recorded scenario_id diverges: summary='{sumScenario}' != bootstrap='{bootScenario}'.");

            string stateRule = bundle.BootstrapStateFourFrontiersScoreRule;
            string bootRule = bundle.BootstrapScoringRuleVersion;
            string sumRule = bundle.Summary?.ScoringRuleVersion;

            string explicitRule = null;
            void CheckSource(string next, string name)
            {
                if (string.IsNullOrEmpty(next)) return;
                if (!FourFrontiersScoreRules.IsValid(next))
                    throw new InvalidOperationException($"Unknown scoring_rule_version '{next}' at {name}.");
                if (explicitRule != null && !string.Equals(explicitRule, next, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        $"Recorded four_frontiers_score_rule diverges at {name}: expected '{explicitRule}', got '{next}'.");
                explicitRule = next;
            }
            CheckSource(stateRule, "bootstrap.initial_world");
            CheckSource(bootRule, "bootstrap");
            CheckSource(sumRule, "summary.scoring_rule_version");

            bool hasLegacyPrompt = false;
            bool hasCurrentPrompt = false;
            if (bundle.Requests != null)
            {
                for (int i = 0; i < bundle.Requests.Count; i++)
                {
                    ReplayRequestRecord req = bundle.Requests[i];
                    if (req == null) continue;
                    if (PromptBuilder.HasLegacyFourFrontiersPromptVersion(req.PromptVersion))
                        hasLegacyPrompt = true;
                    if (PromptBuilder.HasCurrentFourFrontiersPromptVersion(req.PromptVersion))
                        hasCurrentPrompt = true;
                }
            }

            if (!string.Equals(scenarioId, CompactScenario.FourFrontiersId, StringComparison.Ordinal))
            {
                if (explicitRule != null || hasLegacyPrompt || hasCurrentPrompt)
                    throw new InvalidOperationException(
                        $"Non-FourFrontiers scenario '{scenarioId ?? "default"}' unexpectedly carries FourFrontiers scoring rule evidence.");
                return new FourFrontiersScoreRuleResolution(
                    FourFrontiersScoreRules.Current, null, FourFrontiersScoreRuleProvenance.NotApplicable, true, null);
            }

            if (hasLegacyPrompt && hasCurrentPrompt)
                throw new InvalidOperationException(
                    "Recorded prompt versions mix +four-frontiers-1 and +four-frontiers-2 scoring rules.");
            if (explicitRule != null && hasLegacyPrompt && !FourFrontiersScoreRules.IsHistoricalV1(explicitRule))
                throw new InvalidOperationException(
                    $"Recorded scoring_rule_version='{explicitRule}' diverges from historical +four-frontiers-1 prompt version.");
            if (explicitRule != null && hasCurrentPrompt && FourFrontiersScoreRules.IsHistoricalV1(explicitRule))
                throw new InvalidOperationException(
                    $"Recorded scoring_rule_version='{explicitRule}' diverges from +four-frontiers-2 prompt version.");

            if (explicitRule != null)
            {
                bool v1 = FourFrontiersScoreRules.IsHistoricalV1(explicitRule);
                return new FourFrontiersScoreRuleResolution(
                    explicitRule, explicitRule,
                    v1 ? FourFrontiersScoreRuleProvenance.HistoricalOldRulePreserved : FourFrontiersScoreRuleProvenance.Established,
                    true,
                    v1
                        ? "Historical recording: old four-frontiers-v1 season-30 tiebreak (cities, population, food, gold, prestige) preserved during replay."
                        : null);
            }

            if (hasCurrentPrompt)
                return new FourFrontiersScoreRuleResolution(
                    FourFrontiersScoreRules.Current, null, FourFrontiersScoreRuleProvenance.Unestablished, false,
                    "Recorded +four-frontiers-2 prompt version without scoring_rule_version in bootstrap or summary; scoring rule provenance is unestablished.");

            if (hasLegacyPrompt)
                return new FourFrontiersScoreRuleResolution(
                    FourFrontiersScoreRules.CitiesPopulationFoodGoldPrestigeV1,
                    FourFrontiersScoreRules.CitiesPopulationFoodGoldPrestigeV1,
                    FourFrontiersScoreRuleProvenance.HistoricalOldRulePreserved,
                    true,
                    "Historical recording without scoring_rule_version: +four-frontiers-1 prompt preserves old season-30 tiebreak (cities, population, food, gold, prestige).");

            return new FourFrontiersScoreRuleResolution(
                FourFrontiersScoreRules.CitiesPopulationFoodGoldPrestigeV1, null,
                FourFrontiersScoreRuleProvenance.Unestablished, false,
                "FourFrontiers recording carries no scoring_rule_version or +four-frontiers prompt version; replaying under historical v1 rule as a best effort, provenance unestablished.");
        }
    }
}
