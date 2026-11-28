using System;
using System.Collections.Generic;
using System.Linq;
using LuanShi.Engine;

// [PR7-STALE] A deliberation action whose dispatch is refused must not be recorded with the previous
// request's result. The real runner, a fake provider and a scripted deliberation clock reproduce it:
// a private note is saved on request 1, then the clock jumps past the turn wall-time limit between the
// admission of the action on request 2 and its dispatch, so MarkDispatched refuses it.

internal static partial class Harness
{
    /// <summary>Monotonic clock that jumps past any limit on one chosen read (0 = never).</summary>
    private sealed class JumpAtReadClock : IDeliberationClock
    {
        private readonly int _jumpAt;
        private long _now;
        public int Reads;

        public JumpAtReadClock(int jumpAt) { _jumpAt = jumpAt; }

        public long NowMillis
        {
            get
            {
                Reads++;
                if (Reads == _jumpAt) _now += 10000000;
                else _now += 1;
                return _now;
            }
        }
    }

    private static void RunLlmStaleResult()
    {
        Section("[PR7-STALE] refused deliberation dispatch is not recorded with the previous result");
        StaleDispatchSweep("action", "{\"type\":\"levy_tax\",\"target_id\":\"city-a\"}",
            "deliberation action dispatch denied", "action dispatch denied");
        StaleDispatchSweep("inquiry", "{\"tool\":\"search_history\",\"query\":\"city\",\"limit\":3}",
            "deliberation inquiry dispatch denied", "inquiry dispatch denied");
    }

    private static void StaleDispatchSweep(string kind, string reply, string failurePrefix, string resultPrefix)
    {
        int reproduced = 0, wrongNote = 0, staleResult = 0, wrongResult = 0, noError = 0;
        string sample = "";
        // The clock read that makes MarkDispatched refuse depends on how often the ledger reads the
        // clock, so sweep the reads of one scripted turn instead of hard-coding a count.
        for (int jump = 1; jump <= 400; jump++)
        {
            var clock = new JumpAtReadClock(jump);
            var fake = new FakeLlmTransport();
            fake.EnqueueSuccess("{\"note\":\"hold the pass\"}", 0, 100, 10);
            fake.EnqueueSuccess(reply, 0, 100, 10);
            fake.EnqueueSuccess("{\"type\":\"end_turn\"}", 0, 100, 10);
            var runner = new LlmTurnRunner(fake, LlmConfig.RichDeliberation(), null, null,
                new MemoryLlmStrategicNoteStore(), null, clock);
            var steps = new List<LlmRunnerStepEvent>();
            runner.StepRecorded += steps.Add;
            var host = new LlmHarnessHost(LlmEngine(), "seat-a");
            runner.Begin(host, host.Token, "seat-a", 5);
            LlmDrain(runner);
            if (runner.EndReason != EndReason.DispatchDenied
                || runner.FailureReason == null || !runner.FailureReason.StartsWith(failurePrefix, StringComparison.Ordinal)
                || steps.Count < 2 || !steps[0].IsStrategicNote) continue;
            reproduced++;
            LlmRunnerStepEvent denied = steps[steps.Count - 1];
            if (denied.IsStrategicNote) wrongNote++;
            if (runner.LastResult == "note saved") staleResult++;
            if (runner.LastResult == null || !runner.LastResult.StartsWith(resultPrefix, StringComparison.Ordinal)) wrongResult++;
            if (string.IsNullOrEmpty(denied.ResultError)) noError++;
            if (sample.Length == 0)
                sample = "clock jump at read " + jump + ": last_result=" + runner.LastResult
                    + ", step marked as note=" + denied.IsStrategicNote;
        }
        string tag = "[" + kind + "] ";
        Check(reproduced > 0,
            tag + "a refused dispatch after a saved note is reached with the real runner (" + reproduced
            + " clock positions; " + sample + ")");
        Check(reproduced > 0 && wrongNote == 0,
            tag + "the refused step is never recorded as a note step (" + wrongNote + " of " + reproduced + " mislabelled)");
        Check(reproduced > 0 && staleResult == 0 && wrongResult == 0,
            tag + "the runner's last result describes the refusal, never the earlier 'note saved' (" + staleResult
            + " stale, " + wrongResult + " not the refusal, of " + reproduced + ")");
        Check(reproduced > 0 && noError == 0,
            tag + "the refused step carries the denial code as its error (" + noError + " of " + reproduced + " without)");
    }
}
