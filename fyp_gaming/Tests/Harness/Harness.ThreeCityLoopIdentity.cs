using System;
using System.Linq;
using LuanShi.Engine;

// Prompt identity of the combined build: every optional-feature suffix (+actions-1 or +actions-2),
// then the scenario scoring suffix, then the reflection-loop suffix last. Each recognition
// predicate must give the same answer with and without the trailing +loop-1, so a loop recording
// replays with the same rules as the identical recording made with the loop off.
internal static partial class Harness
{
    private static void RunThreeCityLoopIdentity()
    {
        Section("[THREE-LOOP-ID] +actions-1/+actions-2, scoring suffix and +loop-1 are all recognised");
        const string loop = "+loop-1";
        string features = PromptBuilder.RichResearchPromptVersion + "+spatial" + PromptBuilder.DiplomacyVersionSuffix;
        string[] actionSuffixes = { PromptBuilder.ActionReferenceVersionSuffix, PromptBuilder.LegacyActionReferenceVersionSuffix };
        string[] scoring = { PromptBuilder.FourFrontiersVersionSuffix, PromptBuilder.LegacyFourFrontiersVersionSuffix, "" };

        Check(PromptBuilder.ActionReferenceVersionSuffix == "+actions-2"
              && PromptBuilder.LegacyActionReferenceVersionSuffix == "+actions-1" && PromptBuilder.LoopVersionSuffix == loop,
            "the identities are +actions-2 (current), +actions-1 (older recordings) and +loop-1");

        int combos = 0, bad = 0;
        string firstBad = null;
        foreach (string act in actionSuffixes)
        foreach (string score in scoring)
        {
            string version = features + act + PromptBuilder.AssaultTextVersionSuffix + PromptBuilder.UnitTypesVersionSuffix
                + PromptBuilder.GarrisonConversionVersionSuffix + score;
            foreach (string tail in new[] { "", loop })
            {
                string v = version + tail;
                combos++;
                bool ok = PromptBuilder.IsResearchPromptVersion(v) && PromptBuilder.IsSpatialPromptVersion(v)
                    && PromptBuilder.IsDiplomacyPromptVersion(v) && PromptBuilder.IsActionReferencePromptVersion(v)
                    && PromptBuilder.IsUnitTypesPromptVersion(v) && PromptBuilder.IsGarrisonConversionPromptVersion(v)
                    && PromptBuilder.IsRichPromptVersion(v)
                    && PromptBuilder.HasCurrentFourFrontiersPromptVersion(v) == (score == PromptBuilder.FourFrontiersVersionSuffix)
                    && PromptBuilder.HasLegacyFourFrontiersPromptVersion(v) == (score == PromptBuilder.LegacyFourFrontiersVersionSuffix);
                if (!ok) { bad++; if (firstBad == null) firstBad = v; }
            }
        }
        Check(bad == 0, "all " + combos + " identity combinations are recognised with and without +loop-1"
            + (firstBad == null ? "" : " (first miss: " + firstBad + ")"));

        string attackV = PromptBuilder.AttackPromptVersion + PromptBuilder.ActionReferenceVersionSuffix
            + PromptBuilder.AssaultTextVersionSuffix + PromptBuilder.FourFrontiersVersionSuffix;
        string legacyAttack = PromptBuilder.LegacyAttackPromptVersion + PromptBuilder.LegacyActionReferenceVersionSuffix
            + PromptBuilder.FourFrontiersVersionSuffix;
        Check(PromptBuilder.IsAttackPromptVersion(attackV + loop) && PromptBuilder.IsAttackPromptVersion(attackV)
              && PromptBuilder.HasNoAssaultRatioPromptVersion(attackV + loop) == PromptBuilder.HasNoAssaultRatioPromptVersion(attackV)
              && PromptBuilder.HasLegacyAssaultRatioPromptVersion(legacyAttack + loop) == PromptBuilder.HasLegacyAssaultRatioPromptVersion(legacyAttack)
              && PromptBuilder.IsActionReferencePromptVersion(legacyAttack + loop),
            "attack identity and the assault-wording rule agree with and without +loop-1 (+actions-1 included)");
    }
}
