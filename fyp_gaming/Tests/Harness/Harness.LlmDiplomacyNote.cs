using System.Linq;
using System;
using LuanShi.Engine;

// [PR7-S2] The treaty-offer note wording in the diplomacy prompt is checked against the real parser, the
// real engine and the real runner (fake provider): the note is a top-level "text" field, args.text is
// refused, feature-off prompts are untouched and the new wording has its own identity.

internal static partial class Harness
{
    private static void RunLlmDiplomacyNote()
    {
        Section("[PR7-S2] treaty offer note placement: prompt vs parser vs engine");
        string on = PromptBuilder.CombinedSystemPromptFor(true, false, null, false, false, false,
            false, false, true);
        string off = PromptBuilder.CombinedSystemPromptFor(true, false, null, false, false, false,
            false, false, false);

        Check(on.Contains("top-level \"text\" field beside target_id, never inside args")
              && on.Contains("a single line of at most " + LlmActionParser.MaxTextLength + " characters")
              && !on.Contains("plus an optional \"text\" note"),
            "the prompt places the offer note top-level, with the parser's length limit, and drops the ambiguous phrase");
        Check(!off.Contains("DIPLOMACY ORDERS") && !off.Contains("offer note"),
            "the feature-off system prompt is untouched");
        Check(on == off + PromptBuilder.DiplomacyAddendum(),
            "the wording lives only in the opt-in addendum");

        // The example the prompt shows must itself be accepted by the real parser and keep its note.
        string example = "{\"type\":\"propose_treaty\",\"target_id\":\"seat-b\",\"args\":"
            + "{\"treaty_type\":\"nap\",\"duration\":\"" + BalanceConfig.TreatyDurationSeasons
            + "\"},\"text\":\"a note\"}";
        ParseResult parsed = LlmActionParser.Parse(example, false, false, true);
        Check(parsed.Ok && parsed.Action.Text == "a note" && parsed.Action.Args["treaty_type"] == "nap",
            "the documented shape parses, and the note reaches the command");

        // The shape the old wording invited is refused by the parser.
        ParseResult misplaced = LlmActionParser.Parse(
            "{\"type\":\"propose_treaty\",\"target_id\":\"seat-b\",\"args\":"
            + "{\"treaty_type\":\"nap\",\"text\":\"a note\"}}", false, false, true);
        Check(!misplaced.Ok && misplaced.Error == "unsupported argument",
            "args.text is refused as an unsupported argument");

        // Real runner + real engine: the misplaced note is refused before the engine, the right one is stored.
        var engine = DiplomacyScenario();
        var fake = new FakeLlmTransport();
        DipTurnResult bad = DipTurn(engine, "seat-b", fake, DipRunnerConfig(), null, 71,
            "{\"type\":\"propose_treaty\",\"target_id\":\"seat-a\",\"args\":"
            + "{\"treaty_type\":\"nap\",\"duration\":\"4\",\"text\":\"misplaced note\"}}", DipEndTurn());
        Check(bad.Host.SubmitCalls == 0 && engine.State.Diplomacy.FindProposal("seat-b", "seat-a") == null
              && bad.Runner.RecentHistory.Contains("invalid model response -> unsupported argument"),
            "a misplaced note reaches no engine state and the model is told it was an unsupported argument");

        DipTurnResult good = DipTurn(engine, "seat-b", fake, DipRunnerConfig(), null, 72,
            DipPropose("seat-a", TreatyType.Nap, "4", "placed note"), DipEndTurn());
        TreatyProposal pending = engine.State.Diplomacy.FindProposal("seat-b", "seat-a");
        Check(good.Host.SubmitCalls == 1 && pending != null && pending.Text == "placed note"
              && pending.DurationSeasons == 4,
            "the top-level note is accepted by the engine and stored with the offer");
        Check(good.FirstSystem.Contains("top-level \"text\" field"),
            "the system prompt actually sent by the runner carries the clarification");

        // Identity: new label for new text; the old label still replays as a diplomacy run.
        Check(PromptBuilder.DiplomacyPromptVersion == "demo-slice-9-diplomacy-2"
              && PromptBuilder.IsDiplomacyPromptVersion("demo-slice-9-diplomacy-1")
              && PromptBuilder.IsDiplomacyPromptVersion(PromptBuilder.DiplomacyPromptVersion)
              && PromptBuilder.CombinedVersionFor(true, false, null, false, false, false, false, false, true)
                    == PromptBuilder.DiplomacyPromptVersion,
            "the clarified prompt has its own version and recorded revision 1 stays recognised");
        Check(PromptBuilder.CombinedSchemaHashFor(true, false, null, false, false, false, false, false, true)
              != PromptBuilder.CombinedSchemaHashFor(true, false, null, false, false, false, false, false, false),
            "the diplomacy schema hash differs from the feature-off hash");
        Check(PromptBuilder.CombinedSchemaHashFor(true, false, null, false, false, false, false, false, false)
              == PromptBuilder.SchemaHashFor(true),
            "the feature-off schema hash is the unchanged baseline");
    }
}
