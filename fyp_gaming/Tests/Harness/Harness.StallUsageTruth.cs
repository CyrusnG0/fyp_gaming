using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LuanShi.Engine;

// Offline evidence for run-20261129035609523-d50f2f13, whose last request was recorded at 1,715,424 ms
// against a 120 s request timeout. The OS was suspended for about 28 minutes (Kernel-Power sleep at
// 04:06:49Z, wake 04:35:19Z), so no code ran and the first Tick afterwards found every ceiling long
// exceeded. These tests pin what the runner does when a request never answers, when ticking stops
// and resumes, and when a response arrives late, and that usage it never saw is reported as unknown.
// No network beyond a loopback listener and no paid provider.

internal static partial class Harness
{
    private static void RunStallUsageTruth()
    {
        Section("Stalled requests: bounded by ticking, usage never reported as zero");
        StallTimesOutWhileTickingContinues();
        StallLateResponseNeverClaimsUsage();
        StallTurnCeilingCountsUnknownUsage();
        StallNoTickingMeansNothingFiresUntilTickResumes();
        StallHostCancelCountsUnknownUsage();
        StallSummaryReportsUnknownUsage();
        StallTransportLatencyAndBodyTimeout();
    }

    private static string StallCheckName(string text) => "[stall-usage] " + text;

    private static void StallCheck(bool ok, string name) => Check(ok, StallCheckName(name));

    private static LlmTurnRunner StallRunner(W3UncancellableTransport transport, LlmConfig config,
        MemoryRecorderSink sink = null)
        => new LlmTurnRunner(transport, config, sink);

    private static LlmConfig StallConfig(int requestTimeoutMs, int turnSeconds = 120)
        => new LlmConfig
        {
            RequestTimeoutMs = requestTimeoutMs, MaxTurnSeconds = turnSeconds,
            MaxRequestsPerTurn = 6, MaxActionsPerTurn = 4, MaxTotalRequests = 20,
        };

    // ---- 1: request never answers while Tick keeps running ------------------

    private static void StallTimesOutWhileTickingContinues()
    {
        var engine = MovementFixture(9601, 2, UnitTypes.Infantry);
        var host = new LlmPlanningHost(engine, "seat-a");
        var transport = new W3UncancellableTransport();
        var runner = StallRunner(transport, StallConfig(60));
        transport.EnqueueDeferred();

        var clock = Stopwatch.StartNew();
        runner.Begin(host, host.Token, "seat-a", 7);
        bool ended = W3RunUntilTerminal(runner, 3000);
        long elapsed = clock.ElapsedMilliseconds;

        StallCheck(ended && runner.State == RunnerState.Failed && runner.EndReason == EndReason.RequestTimeout
                   && elapsed < 2000 && host.EndTurnCalls == 1 && transport.CallCount == 1,
            "an unanswered request ends the turn near RequestTimeoutMs while ticking continues");
        StallCheck(runner.UnknownUsageRequests == 1,
            "the dispatched request that never answered is counted as unknown usage");
        StallCheck(runner.ReportedInputTokens == 0 && runner.ReportedOutputTokens == 0
                   && runner.TotalInputTokens == null && runner.TotalOutputTokens == null
                   && runner.CostUsd == null,
            "its tokens and cost are unknown, never zero, and nothing is estimated");
    }

    // ---- 2: the answer arrives after the runner gave up ---------------------

    private static void StallLateResponseNeverClaimsUsage()
    {
        var engine = MovementFixture(9602, 2, UnitTypes.Infantry);
        var host = new LlmPlanningHost(engine, "seat-a");
        var transport = new W3UncancellableTransport();
        var runner = StallRunner(transport, StallConfig(40));
        var late = transport.EnqueueDeferred();

        runner.Begin(host, host.Token, "seat-a", 7);
        bool ended = W3RunUntilTerminal(runner, 3000);
        int unknown = runner.UnknownUsageRequests;
        int total = runner.TotalRequests;

        bool delivered = W3Deliver(late, LlmResponse.Success(W2March("army-a-1", 2, 1), 0, 900, 300, "late"));
        for (int i = 0; i < 5; i++) runner.Tick();

        StallCheck(ended && delivered && host.SubmitCalls == 0
                   && engine.State.FindArmy("army-a-1").X == 1 && W3ArmyMovedCount(engine) == 0,
            "a response that arrives after the timeout executes nothing");
        StallCheck(runner.UnknownUsageRequests == unknown && unknown == 1 && runner.TotalRequests == total
                   && runner.ReportedInputTokens == 0 && runner.ReportedOutputTokens == 0,
            "the late response's tokens are not added: that request stays counted as unknown");
    }

    // ---- 3: the turn ceiling is hit before the request timeout --------------

    private static void StallTurnCeilingCountsUnknownUsage()
    {
        var engine = MovementFixture(9603, 2, UnitTypes.Infantry);
        var host = new LlmPlanningHost(engine, "seat-a");
        var transport = new W3UncancellableTransport();
        var runner = StallRunner(transport, StallConfig(0, 1));
        transport.EnqueueDeferred();

        runner.Begin(host, host.Token, "seat-a", 7);
        bool ended = W3RunUntilTerminal(runner, 4000);

        StallCheck(ended && runner.State == RunnerState.Finished && runner.EndReason == EndReason.TurnTimeLimit
                   && runner.FailureReason == "turn time limit reached" && host.EndTurnCalls == 1,
            "an unanswered request ends at the turn ceiling when no request timeout is set");
        StallCheck(runner.UnknownUsageRequests == 1 && runner.TotalInputTokens == null
                   && runner.CostUsd == null,
            "the request abandoned at the turn ceiling is counted as unknown usage");
    }

    // ---- 4: ticking stops (suspend, frozen main thread) and resumes ---------

    private static void StallNoTickingMeansNothingFiresUntilTickResumes()
    {
        var engine = MovementFixture(9604, 2, UnitTypes.Infantry);
        var host = new LlmPlanningHost(engine, "seat-a");
        var transport = new W3UncancellableTransport();
        var sink = new MemoryRecorderSink();
        var runner = StallRunner(transport, StallConfig(40), sink);
        transport.EnqueueDeferred();

        runner.Begin(host, host.Token, "seat-a", 7);
        Thread.Sleep(250); // far past RequestTimeoutMs, and nobody calls Tick

        StallCheck(runner.State == RunnerState.Requesting && host.EndTurnCalls == 0
                   && runner.UnknownUsageRequests == 0 && transport.CallCount == 1
                   && sink.RunLines.Count == 0,
            "without Tick nothing fires: the turn stays open and no new request is sent");

        runner.Tick();
        StallCheck(runner.State == RunnerState.Failed && runner.EndReason == EndReason.RequestTimeout
                   && host.EndTurnCalls == 1 && transport.CallCount == 1
                   && runner.UnknownUsageRequests == 1,
            "the first Tick after the gap ends the turn at once, without sending another request");

        int recorded = StallRecordedLatency(sink);
        StallCheck(recorded >= 240,
            "the recorded latency is the full gap (a suspended host shows as a long request), not the limit");
    }

    private static int StallRecordedLatency(MemoryRecorderSink sink)
    {
        foreach (string line in sink.ExchangeLines)
        {
            if (!line.Contains("\"exchange_event\":\"result\"")) continue;
            Match m = Regex.Match(line, "\"latency_ms\":(\\d+)");
            if (m.Success) return int.Parse(m.Groups[1].Value);
        }
        return -1;
    }

    // ---- 5: host cancels an in-flight request -------------------------------

    private static void StallHostCancelCountsUnknownUsage()
    {
        var engine = MovementFixture(9605, 2, UnitTypes.Infantry);
        var host = new LlmPlanningHost(engine, "seat-a");
        var transport = new W3UncancellableTransport();
        var runner = StallRunner(transport, StallConfig(0));
        transport.EnqueueDeferred();

        runner.Begin(host, host.Token, "seat-a", 7);
        runner.Cancel("host cancelled");
        StallCheck(runner.State == RunnerState.Cancelled && runner.UnknownUsageRequests == 1
                   && runner.TotalInputTokens == null,
            "a request cancelled in flight may still be billed: it is counted as unknown usage");
    }

    // ---- 6: the spectator summary says so ----------------------------------

    private static void StallSummaryReportsUnknownUsage()
    {
        var transport = new W3UncancellableTransport();
        var config = StallConfig(40);
        var runner = StallRunner(transport, config);
        SpectatorSession session = new SpectatorSession(SpectatorEngine(), runner, 1, 4242);
        session.Start();
        var clock = Stopwatch.StartNew();
        while (session.State == SpectatorState.Running && clock.ElapsedMilliseconds < 5000)
        {
            session.Tick();
            Thread.Yield();
        }

        string dir = Path.Combine(Path.GetTempPath(), "stall-usage-" + Guid.NewGuid().ToString("N"));
        try
        {
            string path = SpectatorSummary.Write(dir, session, config, transport, runner);
            string json = File.ReadAllText(path, Encoding.UTF8);
            int requests = runner.TotalRequests;
            StallCheck(requests >= 1 && runner.UnknownUsageRequests == requests,
                "every request that never answered is unknown in the runner");
            StallCheck(json.Contains("\"usage_unknown_requests\":" + requests),
                "the summary's usage_unknown_requests equals the requests that never reported usage");
            StallCheck(json.Contains("\"token_ceiling_basis\":\"reported_usage_only\"")
                       && json.Contains("\"input_tokens\":null") && json.Contains("\"cost_usd\":null"),
                "the summary is not 'actual_usage' and its totals are null when a request has no usage");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    // ---- 7: transport latency and a body that never finishes ----------------

    private static void StallTransportLatencyAndBodyTimeout()
    {
        if (!LlmHttpProbe(out string why))
        {
            Console.WriteLine("  SKIP  System.Net.HttpListener unavailable: " + why);
            return;
        }

        const string body =
            "{\"id\":\"chatcmpl-slow\",\"choices\":[{\"message\":{\"role\":\"assistant\","
            + "\"content\":\"{\\\"type\\\":\\\"end_turn\\\"}\"}}],"
            + "\"usage\":{\"prompt_tokens\":11,\"completion_tokens\":7}}";

        // Headers go out at once; the body arrives 500 ms later (a non-streaming provider that is
        // still generating). The recorded latency must cover the body, not just the headers.
        using (var stub = new StallSlowBodyStub(body, 500, false))
        {
            LlmResponse response = StallSend(stub.BaseUrl, 5000);
            StallCheck(response != null && response.Ok && response.InputTokens == 11,
                "a slow-body response still parses its content and usage");
            StallCheck(response != null && response.LatencyMs >= 450,
                "transport latency includes reading the body, not only waiting for the headers");
        }

        // Headers arrive and the body never does: the transport's own timeout must end the read.
        using (var stub = new StallSlowBodyStub(body, 0, true))
        {
            var clock = Stopwatch.StartNew();
            LlmResponse response = StallSend(stub.BaseUrl, 300);
            long elapsed = clock.ElapsedMilliseconds;
            StallCheck(response != null && !response.Ok && response.Error == LlmErrorKind.Timeout
                       && elapsed < 3000,
                "a body that never finishes ends as a Timeout near the request timeout");
            StallCheck(response != null && response.LatencyMs >= 250 && !response.InputTokens.HasValue,
                "that timeout carries the real elapsed time and no invented usage");
        }
    }

    private static LlmResponse StallSend(string baseUrl, int timeoutMs)
    {
        using (new LlmEnvScope(LlmFakeKey, "http-model", baseUrl))
        {
            var config = LlmConfig.LoadFromFile(null);
            config.MaxOutputTokens = 123;
            var transport = new OpenAiChatTransport(config);
            var request = new LlmRequest("SYSTEM-CONTENT", "USER-CONTENT", 123, timeoutMs);
            return transport.SendAsync(request, CancellationToken.None).GetAwaiter().GetResult();
        }
    }

    /// <summary>Sends the status line and headers immediately, then the body after a delay or never.</summary>
    private sealed class StallSlowBodyStub : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly string _body;
        private readonly int _bodyDelayMs;
        private readonly bool _never;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly Task _serve;

        public string BaseUrl { get; }

        public StallSlowBodyStub(string body, int bodyDelayMs, bool never)
        {
            _body = body;
            _bodyDelayMs = bodyDelayMs;
            _never = never;
            BaseUrl = "http://127.0.0.1:" + LlmFreePort();
            _listener = new HttpListener();
            _listener.Prefixes.Add(BaseUrl + "/");
            _listener.Start();
            _serve = Task.Run(HandleAsync);
        }

        private async Task HandleAsync()
        {
            try
            {
                HttpListenerContext context = await _listener.GetContextAsync();
                using (var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8))
                    await reader.ReadToEndAsync();
                byte[] bytes = Encoding.UTF8.GetBytes(_body);
                context.Response.StatusCode = 200;
                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = bytes.Length;
                Stream output = context.Response.OutputStream;
                await output.WriteAsync(bytes, 0, 1);
                await output.FlushAsync();
                if (_never) { await Task.Delay(Timeout.Infinite, _stop.Token); return; }
                await Task.Delay(_bodyDelayMs, _stop.Token);
                await output.WriteAsync(bytes, 1, bytes.Length - 1);
                context.Response.Close();
            }
            catch (Exception) { }
        }

        public void Dispose()
        {
            try { _stop.Cancel(); } catch (Exception) { }
            try { _listener.Abort(); } catch (Exception) { }
            try { _serve.Wait(1000); } catch (Exception) { }
        }
    }
}
