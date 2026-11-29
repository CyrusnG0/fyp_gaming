using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LuanShi.Engine;

internal static partial class Harness
{
    private sealed class RetryFixtureTransport : ILlmTransport
    {
        public string Provider => "fake";
        public string Model => "fake-model";
        public int Calls;
        public readonly List<LlmRequest> Seen = new List<LlmRequest>();
        public readonly Queue<LlmResponse> Replies = new Queue<LlmResponse>();
        public Task<LlmResponse> SendAsync(LlmRequest request, CancellationToken ct)
        {
            Calls++;
            Seen.Add(request);
            return Task.FromResult(Replies.Dequeue());
        }
    }

    private static LlmResponse EmptyLength()
        => LlmResponse.Success("", 1, 100, 8000, "fake", "length", 8000);
    private static LlmResponse ValidEnd()
        => LlmResponse.Success("{\"type\":\"end_turn\"}", 1, 100, 20, "fake", "stop", 10);

    private static LlmTurnRunner RunEmptyFixture(bool enabled, int maxRequests, int maxInvalid,
        params LlmResponse[] responses)
    {
        var engine = MovementFixture(9601, 2, UnitTypes.Infantry);
        var host = new LlmPlanningHost(engine, "seat-a");
        var transport = new RetryFixtureTransport();
        foreach (var response in responses) transport.Replies.Enqueue(response);
        var cfg = new LlmConfig { Provider = "fake", RetryEmptyLengthOncePerTurn = enabled,
            MaxOutputTokens = 8000, MaxRequestsPerTurn = 4, MaxActionsPerTurn = 2,
            MaxTotalRequests = maxRequests, MaxInvalidPerTurn = maxInvalid };
        var runner = new LlmTurnRunner(transport, cfg, null);
        runner.Begin(host, host.Token, "seat-a", 7);
        W3RunUntilTerminal(runner, 3000);
        return runner;
    }

    private static void RunEmptyLengthRetry()
    {
        Section("[EMPTY-RETRY] optional bounded retry for length-limited empty replies");
        var off = RunEmptyFixture(false, 10, 2, EmptyLength(), ValidEnd());
        Check(off.TotalRequests == 1 && off.EndReason == EndReason.InvalidResponseLimit,
            "default-off behavior stops on the first empty budget-exhausted reply");
        var retry = RunEmptyFixture(true, 10, 2, EmptyLength(), ValidEnd());
        Check(retry.TotalRequests == 2 && retry.InvalidThisTurn == 1 && retry.EndReason == EndReason.ModelEndedTurn,
            "enabled retry uses one additional counted request and accepts the model's next reply");
        Check(retry.ReportedInputTokens == 200 && retry.ReportedOutputTokens == 8020,
            "usage from both failed and successful attempts is retained");
        var twice = RunEmptyFixture(true, 10, 3, EmptyLength(), EmptyLength(), ValidEnd());
        Check(twice.TotalRequests == 2 && twice.EndReason == EndReason.InvalidResponseLimit,
            "two empty budget-exhausted replies stop without a third request even with a higher invalid limit");
        var cap = RunEmptyFixture(true, 1, 2, EmptyLength(), ValidEnd());
        Check(cap.TotalRequests == 1, "a retry cannot exceed the shared request cap");
        var invalidCap = RunEmptyFixture(true, 10, 1, EmptyLength(), ValidEnd());
        Check(invalidCap.TotalRequests == 1, "a retry cannot exceed the invalid-response cap");
        var error = RunEmptyFixture(true, 10, 2, LlmResponse.Failure(LlmErrorKind.Network, "offline"), ValidEnd());
        Check(error.TotalRequests == 1 && error.EndReason == EndReason.ProviderError,
            "network failure is never retried by the empty-response policy");

        string dir = LlmTempDir("empty-retry-config");
        try
        {
            string path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{\"retry_empty_length_once_per_turn\":true}");
            var config = LlmConfig.LoadFromFile(path);
            Check(config.RetryEmptyLengthOncePerTurn && config.Redacted().Contains("retry_empty_length_once_per_turn=true")
                  && config.ExperimentSettingsJson().Contains("\"retry_empty_length_once_per_turn\":true"),
                "config file loads and reports the enabled retry policy");
        }
        finally { LlmDelete(dir); }
        EmptyRetrySpectatorReplay();
    }

    private static void EmptyRetrySpectatorReplay()
    {
        string dir = LlmTempDir("empty-retry-replay");
        try
        {
            var engine = new GameEngine(5151, "empty-retry-replay", BalanceProfile.Standard);
            engine.State.Map = DemoMapWithAllNeighborArrays();
            CompactScenario.FourFrontiers.Apply(engine);
            engine.BeginSeason();
            var cfg = new LlmConfig { Provider = "fake", RetryEmptyLengthOncePerTurn = true,
                MaxOutputTokens = 8000, MaxRequestsPerTurn = 4, MaxActionsPerTurn = 3,
                MaxTotalRequests = 10, MaxInvalidPerTurn = 2 };
            var transport = new RetryFixtureTransport();
            transport.Replies.Enqueue(EmptyLength()); transport.Replies.Enqueue(ValidEnd());
            transport.Replies.Enqueue(EmptyLength()); transport.Replies.Enqueue(ValidEnd());
            var recorder = new LlmRunRecorder(dir);
            var runner = new LlmTurnRunner(transport, cfg, recorder);
            var spectator = new SpectatorSession(engine, runner, 1, 5151, recorder);
            recorder.WriteReplayBootstrap(engine, 5151, cfg, "empty-retry-check", "spectator", 1);
            spectator.Start();
            int iterations = 0;
            while (spectator.State == SpectatorState.Running && iterations++ < 10000)
            { spectator.Tick(); Thread.Sleep(1); }
            SpectatorSummary.Write(dir, spectator, cfg, transport, runner);
            var opened = ReplayCatalog.Open(runner.RunId, new[] { dir }, DemoMapWithAllNeighborArrays());
            if (opened.Ok) opened.Session.RunToCompletion();
            Check(spectator.State == SpectatorState.Completed && transport.Calls == 4,
                "both seats can each retry one empty reply in separate turns");
            Check(opened.Ok && opened.Session.IsCompleted && !opened.Session.HasDivergence
                  && opened.Session.ObservationHashesMatched == 4 && opened.Session.ActionOutcomeMismatches == 0,
                "both original replies and retries survive recorded spectator playback");
        }
        finally { LlmDelete(dir); }
    }
}
