using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LuanShi.Engine;

// THINK -> ACT -> CLOSE pilot: stage cycle, every turn-ending path, honest failed/skipped closes.
internal static partial class Harness
{
    private sealed class LoopFixtureTransport : ILlmTransport
    {
        public string Provider => "fake";
        public string Model => "fake-model";
        public readonly List<LlmRequest> Seen = new List<LlmRequest>();
        public readonly List<string> Stages = new List<string>();
        public readonly List<string> Log;
        public Func<int, string, LlmRequest, LlmResponse> Script;

        public LoopFixtureTransport(List<string> log) { Log = log; }

        public static string StageOf(LlmRequest r)
        {
            string u = r.User ?? "";
            if (u.Contains("TURN STAGE: THINK")) return "think";
            if (u.Contains("TURN STAGE: CLOSE")) return "close";
            if (u.Contains("TURN STAGE: ACT")) return "act";
            return "off";
        }

        public Task<LlmResponse> SendAsync(LlmRequest request, CancellationToken ct)
        {
            string stage = StageOf(request);
            int index = Seen.Count;
            Seen.Add(request);
            Stages.Add(stage);
            Log.Add("req:" + stage);
            // A script that returns null leaves the request unanswered (for cancellation checks).
            LlmResponse reply = Script(index, stage, request);
            return reply == null ? new TaskCompletionSource<LlmResponse>().Task : Task.FromResult(reply);
        }
    }

    private sealed class LoopSeqHost : ITurnHost
    {
        private readonly LlmHarnessHost _inner;
        private readonly List<string> _log;
        public LoopSeqHost(LlmHarnessHost inner, List<string> log) { _inner = inner; _log = log; }
        public int Token => _inner.Token;
        public int SubmitCalls => _inner.SubmitCalls;
        public int EndTurnCalls => _inner.EndTurnCalls;
        public int CommandCount => _inner.Commands.Count;
        public Observation Observe() => _inner.Observe();
        public ValidationResult Submit(ActionCommand cmd) { _log.Add("host:submit"); return _inner.Submit(cmd); }
        public void EndTurn() { _log.Add("host:EndTurn"); _inner.EndTurn(); }
    }

    private sealed class LoopRun
    {
        public LlmTurnRunner Runner;
        public LoopFixtureTransport Transport;
        public LoopSeqHost Host;
        public GameEngine Engine;
        public MemoryLlmStrategicNoteStore Notes;
        public List<string> Log;
        public string Dir;
        public string Records() => Dir == null ? "" : LoopReadAll(Dir);
    }

    private const string LoopGame = "loop-game";

    // Run records (.jsonl) and the exchange sidecar (.ndjson, which holds the turn_end summaries).
    private static string LoopReadAll(string dir) => string.Join("\n", Directory.GetFiles(dir)
        .Where(f => f.EndsWith(".jsonl") || f.EndsWith(".ndjson")).Select(File.ReadAllText));

    private static LlmResponse LNote(string text, int outputTokens = 20)
        => LlmResponse.Success("{\"note\":\"" + text + "\"}", 1, 100, outputTokens, "fake", "stop", 10);
    private static LlmResponse LOrder(string type, string target)
        => LlmResponse.Success("{\"type\":\"" + type + "\",\"target_id\":\"" + target
            + "\",\"summary\":\"model says " + type + "\"}", 1, 100, 20, "fake", "stop", 10);
    private static LlmResponse LEnd() => ValidEnd();
    private static LlmResponse LInquiry()
        => LlmResponse.Success("{\"tool\":\"search_history\",\"query\":\"x\",\"limit\":3}", 1, 100, 20, "fake", "stop", 10);

    private static LlmConfig LoopConfig(Action<LlmConfig> tweak)
    {
        LlmConfig cfg = LlmConfig.RichDeliberation();
        cfg.Provider = "fake";
        cfg.EnableReflectionLoop = true;
        cfg.MaxOutputTokens = 1000;
        cfg.MaxActionsPerTurn = 2;
        cfg.MaxRequestsPerTurn = 8;
        tweak?.Invoke(cfg);
        return cfg;
    }

    private static LoopRun RunLoop(Action<LlmConfig> tweak, Func<int, string, LlmRequest, LlmResponse> script,
        string earlierNote = null, bool record = false)
    {
        var run = new LoopRun { Log = new List<string>() };
        run.Engine = LlmEngineWithGame(LoopGame, 21);
        run.Notes = new MemoryLlmStrategicNoteStore();
        if (earlierNote != null) run.Notes.Save(LoopGame, "seat-a", earlierNote, 1);
        run.Transport = new LoopFixtureTransport(run.Log) { Script = script };
        if (record) run.Dir = LlmTempDir("loop");
        LlmConfig cfg = LoopConfig(tweak);
        run.Runner = new LlmTurnRunner(run.Transport, cfg, record ? new LlmRunRecorder(run.Dir) : null,
            null, run.Notes);
        run.Host = new LoopSeqHost(new LlmHarnessHost(run.Engine, "seat-a"), run.Log);
        run.Runner.Begin(run.Host, run.Host.Token, "seat-a", 5);
        LlmDrain(run.Runner);
        return run;
    }

    // THINK note, two accepted orders (action limit), CLOSE note.
    private static LlmResponse LimitScript(int i, string stage, LlmRequest r)
    {
        switch (stage)
        {
            case "think": return LNote("think note: hold the river line, then train");
            case "close": return LNote("close note: trained twice, next push north");
            default: return i == 1 ? LOrder("reclaim", "city-a") : LOrder("train", "city-a");
        }
    }

    private static void RunReflectionLoop()
    {
        Section("[LOOP-1] fake full cycle THINK -> ACT(2) -> CLOSE");
        var a = RunLoop(null, LimitScript, "earlier plan: hold the river line", record: true);
        try
        {
            Check(string.Join(",", a.Transport.Stages) == "think,act,act,close"
                  && a.Runner.EndReason == EndReason.ActionLimit && a.Runner.State == RunnerState.Finished,
                "the turn runs THINK, two ACT orders, then CLOSE and keeps its action-limit ending");
            Check(a.Host.SubmitCalls == 2 && a.Host.CommandCount == 2,
                "only the two ACT orders reached the engine; THINK and CLOSE submitted nothing");
            LoopStageTally t = a.Runner.LoopTallyFor(LoopStage.Think), c = a.Runner.LoopTallyFor(LoopStage.Close);
            LoopStageTally act = a.Runner.LoopTallyFor(LoopStage.Act);
            Check(t.Requests == 1 && act.Requests == 2 && c.Requests == 1 && a.Runner.TotalRequests == 4
                  && t.InputTokens == 100 && act.InputTokens == 200 && c.OutputTokens == 20
                  && act.Orders == 2 && t.Notes == 1 && c.Notes == 1,
                "the stage ledger counts requests, tokens, orders and notes per stage and they add up to the shared total");
            Check(a.Runner.ReportedInputTokens == 400 && a.Runner.ReportedOutputTokens == 80,
                "THINK and CLOSE tokens are inside the shared token totals");
            int closeAt = a.Log.LastIndexOf("req:close"), endAt = a.Log.IndexOf("host:EndTurn");
            Check(closeAt >= 0 && endAt > closeAt && a.Host.EndTurnCalls == 1,
                "the host ends the turn only after the closing request has run");
            string think = a.Transport.Seen[0].User, act2 = a.Transport.Seen[2].User, close = a.Transport.Seen[3].User;
            Check(think.Contains("TURN STAGE: THINK") && think.Contains("hold the river line")
                  && !think.Contains("LAST ACTION RESULT") && think.Contains("(3) what you do not know"),
                "THINK carries the three questions and the previous note, and no action result");
            Check(act2.Contains("LAST ACTION RESULT") && act2.Contains("ACCEPTED") && act2.Contains("reclaim")
                  && close.Contains("TURN STAGE: CLOSE") && close.Contains("LAST ACTION RESULT")
                  && close.Contains("not guaranteed"),
                "ACT and CLOSE carry the engine-confirmed result; CLOSE asks for a note without promising it will be saved");
            Check(a.Runner.CloseOutcome == "completed" && a.Notes.Load(LoopGame, "seat-a").StartsWith("close note")
                  && a.Runner.CurrentStrategicNote.StartsWith("close note"),
                "a saved closing note replaces the THINK note in the store (latest note only)");
            string rec = a.Records();
            Check(rec.Contains("\"loop\":{\"stage\":\"think\"") && rec.Contains("\"loop\":{\"stage\":\"close\"")
                  && rec.Contains("\"loop_turn\":") && rec.Contains("\"outcome\":\"completed\"")
                  && rec.Contains("\"diff_present\":true") && rec.Contains("\"note_delivered\":true"),
                "records carry stage, calls, diff availability, close outcome and note delivery");
        }
        finally { if (a.Dir != null) LlmDelete(a.Dir); }

        Section("[LOOP-2] every turn-ending path");
        var end = RunLoop(null, (i, s, r) => s == "think" ? LNote("n1") : s == "close" ? LNote("n2") : LEnd());
        Check(string.Join(",", end.Transport.Stages) == "think,act,close" && end.Runner.EndReason == EndReason.ModelEndedTurn
              && end.Runner.CloseOutcome == "completed" && end.Host.SubmitCalls == 0
              && end.Log.LastIndexOf("req:close") < end.Log.IndexOf("host:EndTurn"),
            "voluntary end_turn: CLOSE still runs under the same rules, before the host ends the turn");
        var endNone = RunLoop(null, (i, s, r) => s == "think" ? LNote("n1") : LEnd());
        Check(endNone.Runner.CloseOutcome == "completed_no_note" && endNone.Runner.EndReason == EndReason.ModelEndedTurn
              && endNone.Notes.Load(LoopGame, "seat-a") == "n1" && endNone.Host.SubmitCalls == 0,
            "end_turn during CLOSE is 'completed, no note' and the store keeps the THINK note");
        var turnCap = RunLoop(c => { c.MaxRequestsPerTurn = 3; }, (i, s, r) =>
            s == "think" ? LNote("n") : s == "close" ? LNote("c") : LOrder("reclaim", "city-a"));
        Check(string.Join(",", turnCap.Transport.Stages) == "think,act,close" && turnCap.Runner.EndReason == EndReason.RequestLimit
              && turnCap.Runner.CloseOutcome == "completed" && turnCap.Runner.TotalRequests == 3,
            "turn request cap: the last slot is kept for CLOSE and the turn ends by the request limit");
        var sessionCap = RunLoop(c => { c.ExperimentProfile = null; c.MaxRequestsPerTurn = 5; c.MaxTotalRequests = 3; }, (i, s, r) =>
            s == "think" ? LNote("n") : s == "close" ? LNote("c") : LOrder("reclaim", "city-a"));
        Check(sessionCap.Runner.EndReason == EndReason.SessionRequestLimit && sessionCap.Runner.CloseOutcome == "completed"
              && sessionCap.Runner.TotalRequests == 3,
            "session request cap: the last session request is kept for CLOSE");
        var invalid = RunLoop(c => c.MaxInvalidPerTurn = 2, (i, s, r) =>
            LlmResponse.Success("not json", 1, 100, 20, "fake", "stop", 10));
        Check(invalid.Runner.EndReason == EndReason.InvalidResponseLimit && invalid.Runner.CloseOutcome == "skipped"
              && !invalid.Transport.Stages.Contains("close") && invalid.Host.EndTurnCalls == 1,
            "an invalid-response stop offers no CLOSE and records it as skipped");
        var provider = RunLoop(null, (i, s, r) => s == "think" ? LNote("n")
            : LlmResponse.Failure(LlmErrorKind.Network, "offline"));
        Check(provider.Runner.EndReason == EndReason.ProviderError && provider.Runner.CloseOutcome == "skipped"
              && !provider.Transport.Stages.Contains("close"),
            "a provider failure during ACT offers no CLOSE and records it as skipped");

        Section("[LOOP-3] failed and skipped closes are recorded honestly");
        Func<LlmResponse, LoopRun> failClose = bad => RunLoop(null, (i, s, r) =>
            s == "think" ? LNote("think note") : s == "close" ? bad : LOrder(i == 1 ? "reclaim" : "train", "city-a"),
            "earlier note");
        var f1 = failClose(LlmResponse.Failure(LlmErrorKind.Network, "offline"));
        Check(f1.Runner.CloseOutcome == "failed" && f1.Runner.EndReason == EndReason.ActionLimit
              && f1.Runner.State == RunnerState.Finished && f1.Host.EndTurnCalls == 1
              && f1.Notes.Load(LoopGame, "seat-a") == "think note",
            "provider failure in CLOSE: failed, the turn keeps its action-limit ending and no note is claimed saved");
        var f2 = failClose(LlmResponse.Success("???", 1, 100, 20, "fake", "stop", 10));
        Check(f2.Runner.CloseOutcome == "failed" && f2.Transport.Seen.Count == 4 && f2.Notes.Load(LoopGame, "seat-a") == "think note",
            "an unusable CLOSE reply is a failed close and is not retried");
        var f3 = RunLoop(c => c.RetryEmptyLengthOncePerTurn = true, (i, s, r) =>
            s == "think" ? LNote("think note") : s == "close" ? EmptyLength() : LOrder(i == 1 ? "reclaim" : "train", "city-a"));
        Check(f3.Runner.CloseOutcome == "failed" && f3.Transport.Seen.Count == 4,
            "an empty length-limited CLOSE reply is not retried even when the empty-reply retry is on");
        var f4 = failClose(LOrder("train", "city-a"));
        Check(f4.Runner.CloseOutcome == "failed" && f4.Host.SubmitCalls == 2 && f4.Runner.CloseDetail.Contains("order_not_executed"),
            "an order sent during CLOSE is never submitted to the engine");
        var f5 = failClose(LInquiry());
        Check(f5.Runner.CloseOutcome == "failed" && f5.Runner.LoopTallyFor(LoopStage.Close).Inquiries == 0
              && f5.Runner.DeliberationBudget.Session.Inquiries == 0,
            "an inquiry sent during CLOSE is not executed and spends no inquiry");
        var f6 = RunLoop(c => c.MaxNoteChars = 10, (i, s, r) => s == "think" ? LNote("short")
            : s == "close" ? LNote("this note is far longer than ten characters") : LOrder(i == 1 ? "reclaim" : "train", "city-a"));
        Check(f6.Runner.CloseOutcome == "failed" && f6.Notes.Load(LoopGame, "seat-a") == "short",
            "a rejected closing note (host cap) is a failed close and the previous note stays");
        var f7 = RunLoop(c => { c.MaxSessionOutputTokens = 3500; }, (i, s, r) =>
            s == "think" ? LNote("n", 1000) : LOrder(i == 1 ? "reclaim" : "train", "city-a").WithOutput(1000));
        Check(f7.Runner.CloseOutcome == "skipped" && f7.Runner.EndReason == EndReason.ActionLimit
              && !f7.Transport.Stages.Contains("close") && f7.Runner.CloseDetail.Contains("session_output_tokens"),
            "an exhausted output ceiling skips CLOSE (no request sent) and the action-limit ending is kept");
        var f8 = failClose(LlmResponse.Failure(LlmErrorKind.Timeout, "slow"));
        Check(f8.Runner.CloseOutcome == "failed" && f8.Runner.EndReason == EndReason.ActionLimit,
            "a timeout in CLOSE is a failed close, not a failed turn");

        var hung = RunLoop(null, (i, s, r) => s == "think" ? LNote("n") : s == "close" ? null : LEnd());
        hung.Runner.Cancel("host stop");
        Check(hung.Runner.State == RunnerState.Cancelled && hung.Runner.CloseOutcome == "failed"
              && hung.Runner.CloseDetail == null && hung.Runner.EndReason == EndReason.Cancelled,
            "a turn cancelled while CLOSE is in flight records the close as failed (sent, never completed), not skipped");

        // The reservation must read this turn's own request count: after a turn that used the whole
        // per-turn cap, the next turn must still be allowed to start.
        int thinks = 0, acts = 0;
        var two = RunLoop(c => c.MaxRequestsPerTurn = 5, (i, s, r) =>
            s == "think" ? (thinks++ == 0 ? LInquiry() : LNote("n")) : s == "close" ? LNote("c")
            : (acts++ % 2 == 0 ? LOrder("reclaim", "city-a") : LOrder("train", "city-a")));
        int firstTurnRequests = two.Runner.TotalRequests;
        var host2 = new LoopSeqHost(new LlmHarnessHost(two.Engine, "seat-a"), two.Log);
        two.Runner.Begin(host2, host2.Token, "seat-a", 5);
        LlmDrain(two.Runner);
        Check(firstTurnRequests == 5 && two.Transport.Stages.Count > 6 && two.Transport.Stages[5] == "think"
              && two.Transport.Stages[6] == "act" && two.Runner.CloseOutcome == "completed",
            "the request reservation reads the current turn's count: a full previous turn does not block the next THINK");

        Section("[LOOP-4] THINK rules");
        var o = RunLoop(null, (i, s, r) => s == "think" ? (i == 0 ? LOrder("reclaim", "city-a") : LNote("then a note"))
            : s == "close" ? LNote("c") : LEnd());
        Check(o.Host.SubmitCalls == 0 && o.Runner.InvalidThisTurn == 1 && o.Transport.Stages[1] == "think"
              && o.Runner.EndReason == EndReason.ModelEndedTurn,
            "an order sent during THINK is not executed; the model is asked for the note again");
        var e = RunLoop(null, (i, s, r) => s == "think" ? (i == 0 ? LEnd() : LNote("note")) : s == "close" ? LNote("c") : LEnd());
        Check(e.Host.EndTurnCalls == 1 && e.Transport.Stages.Take(2).SequenceEqual(new[] { "think", "think" }),
            "end_turn during THINK is not executed either (the turn does not end early)");
        var q = RunLoop(null, (i, s, r) => s == "think" ? (i == 0 ? LInquiry() : LNote("after inquiry")) : s == "close" ? LNote("c") : LEnd());
        Check(q.Runner.LoopTallyFor(LoopStage.Think).Requests == 2 && q.Runner.LoopTallyFor(LoopStage.Think).Inquiries == 1
              && q.Runner.DeliberationBudget.Session.Inquiries == 1,
            "a THINK inquiry is allowed and draws from the shared deliberation pool");

        Section("[LOOP-5] startup assertion refuses a loop that cannot fit");
        var small = RunLoop(c => c.MaxRequestsPerTurn = 2, (i, s, r) => LNote("x"));
        Check(small.Transport.Seen.Count == 0 && small.Runner.EndReason == EndReason.DeliberationLimit
              && small.Runner.StopCeiling == "reflection_loop_configuration"
              && small.Runner.FailureReason.Contains("requests_per_turn_below_3"),
            "caps that cannot fit THINK + an order + CLOSE stop the turn before any provider request");
        var noDelib = LoopConfig(c => c.EnableDeliberation = false);
        Check(noDelib.ReflectionLoopStartupErrors().Contains("reflection_loop_requires_deliberation")
              && !noDelib.ReflectionLoopActive,
            "the loop flag without deliberation is refused and does not activate");
        Check(LoopConfig(c => c.MaxSessionOutputTokens = 2000).ReflectionLoopStartupErrors().Any(x => x.Contains("output_tokens"))
              && LoopConfig(c => c.MaxTurnSeconds = 100).ReflectionLoopStartupErrors().Any(x => x.Contains("turn_seconds"))
              && LoopConfig(null).ReflectionLoopStartupErrors().Count == 0,
            "token and time caps are checked worst-case; the default rich profile fits");
        string dir = LlmTempDir("loop-config");
        try
        {
            string path = Path.Combine(dir, "s.json");
            File.WriteAllText(path, "{\"enable_reflection_loop\":true,\"enable_deliberation\":true}");
            LlmConfig loaded = LlmConfig.LoadFromFile(path);
            Check(loaded.EnableReflectionLoop && loaded.Redacted().Contains("reflection_loop=true")
                  && loaded.ExperimentSettingsJson().Contains("\"enable_reflection_loop\":true")
                  && !new LlmConfig().ExperimentSettingsJson().Contains("reflection"),
                "the flag loads from config, is reported, and is absent from a default config's settings");
        }
        finally { LlmDelete(dir); }
    }

    private static LlmResponse WithOutput(this LlmResponse r, int tokens)
        => LlmResponse.Success(r.Text, 1, 100, tokens, "fake", "stop", 10);
}
