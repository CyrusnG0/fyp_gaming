using System;
using LuanShi.Engine;

internal static partial class Harness
{
    // Retry under the profile the live match uses: rich deliberation, shared ledger, token ceilings.
    private static RetryFixtureTransport _richTransport;

    private static LlmTurnRunner RunRichEmptyFixture(Action<LlmConfig> tweak, params LlmResponse[] responses)
    {
        var transport = new RetryFixtureTransport();
        _richTransport = transport;
        foreach (var response in responses) transport.Replies.Enqueue(response);
        LlmConfig cfg = LlmConfig.RichDeliberation();
        cfg.Provider = "fake";
        cfg.RetryEmptyLengthOncePerTurn = true;
        cfg.MaxOutputTokens = 8000;
        tweak?.Invoke(cfg);
        var runner = new LlmTurnRunner(transport, cfg, null);
        var host = new LlmHarnessHost(LlmEngineWithGame("rich-retry-game", 17), "seat-a");
        runner.Begin(host, host.Token, "seat-a", 5);
        LlmDrain(runner);
        return runner;
    }

    private static void RunEmptyLengthRetryRich()
    {
        Section("[EMPTY-RETRY-RICH] retry under rich deliberation, shared ledger and token ceilings");
        var ok = RunRichEmptyFixture(null, EmptyLength(), ValidEnd());
        Check(ok.TotalRequests == 2 && ok.EndReason == EndReason.ModelEndedTurn
              && ok.ReportedOutputTokens == 8020,
            "rich profile: one retry, both attempts counted in the shared request and token totals");
        string retryPrompt = _richTransport.Seen.Count > 1 ? _richTransport.Seen[1].User : "";
        Check(retryPrompt.Contains("invalid model response") && retryPrompt.Contains("Requests left this turn: 39"),
            "rich profile: the retry prompt tells the model its empty reply was invalid and shows one fewer request left");
        var twice = RunRichEmptyFixture(null, EmptyLength(), EmptyLength(), ValidEnd());
        Check(twice.TotalRequests == 2 && twice.EndReason == EndReason.InvalidResponseLimit
              && twice.StopCeiling == "output_tokens_per_reply",
            "rich profile: a second empty reply stops the turn and names the output cap");
        var sessionCap = RunRichEmptyFixture(c => { c.MaxRequestsPerTurn = 1; c.MaxTotalRequests = 1; },
            EmptyLength(), ValidEnd());
        Check(sessionCap.TotalRequests == 1 && sessionCap.EndReason != EndReason.ModelEndedTurn,
            "rich profile: the retry cannot exceed the shared request ceiling");
        var tokenCap = RunRichEmptyFixture(c => c.MaxSessionOutputTokens = 15999,
            EmptyLength(), ValidEnd());
        Check(tokenCap.TotalRequests == 1 && tokenCap.StopCeiling == "session_output_tokens",
            "rich profile: the retry is refused when a second full-size reply would pass the output ceiling");
        var invalidCap = RunRichEmptyFixture(c => c.MaxInvalidPerTurn = 1, EmptyLength(), ValidEnd());
        Check(invalidCap.TotalRequests == 1 && invalidCap.EndReason == EndReason.InvalidResponseLimit,
            "rich profile: the retry cannot exceed the invalid-response ceiling");
        var stopFinish = RunRichEmptyFixture(null,
            LlmResponse.Success("", 1, 100, 8000, "fake", "stop", 8000), ValidEnd());
        Check(stopFinish.TotalRequests == 1,
            "rich profile: an empty reply that did not finish by length is not retried");
    }
}
