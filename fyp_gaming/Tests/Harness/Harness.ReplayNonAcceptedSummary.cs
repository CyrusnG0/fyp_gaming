using System;
using System.IO;
using LuanShi.Engine;

// [REPLAY-NONACC] The programmatic replay summary must not fold three different outcomes into one
// "rejected" count: an order the engine refused, a reply that was not a valid order (invalid or
// empty), and a provider failure. The run is produced by the production runner and recorder, then
// replayed from its files.

internal static partial class Harness
{
    private static void RunReplayNonAcceptedSummary()
    {
        Section("[REPLAY-NONACC] replay summary separates engine rejection, invalid reply and provider failure");
        string root = LlmTempDir("nonacc");
        try
        {
            GameEngine engine = SpectatorEngine();
            var fake = new FakeLlmTransport();
            // seat-a: provider failure, then an invalid reply, then an order the engine refuses (a city it
            // does not own), then a valid order, then end_turn. seat-b plays one order and ends.
            fake.EnqueueError(LlmErrorKind.Network, "transport failure");
            fake.EnqueueSuccess("this is not json", 0, 10, 4);
            fake.EnqueueSuccess("{\"type\":\"levy_tax\",\"target_id\":\"city-b\",\"summary\":\"wrong city\"}", 0, 10, 4);
            fake.EnqueueSuccess("{\"type\":\"levy_tax\",\"target_id\":\"city-a\",\"summary\":\"S1 tax\"}", 0, 10, 4);
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"S1 done\"}", 0, 8, 2);
            SpectatorQueueTurn(fake, "seat-b", 1);

            var config = new LlmConfig
            {
                Provider = "fake", MaxRequestsPerTurn = 8, MaxActionsPerTurn = 4, MaxInvalidPerTurn = 4,
                MaxTotalRequests = 30,
            };
            var recorder = new LlmRunRecorder(root);
            var runner = new LlmTurnRunner(fake, config, recorder);
            var session = new SpectatorSession(engine, runner, 1, 4242, recorder);
            recorder.WriteReplayBootstrap(engine, 4242, config, "nonacc-rev", "spectator", 1);
            session.Start();
            SpectatorDrain(session);
            SpectatorSummary.Write(root, session, config, fake, runner);

            string runId = runner.RunId;
            bool resolved = ReplayLoader.TryResolveRunFiles(runId, root, out string rs, out string rj,
                out string re, out string rb, out _);
            Check(resolved, "[REPLAY-NONACC] the recorded run files resolve");
            if (!resolved) return;
            var replay = new ReplaySession(ReplayLoader.Load(rs, rj, re, runId, rb));
            replay.RunToCompletion();

            Check(replay.ExpectedEngineRejections == 1 && replay.ExpectedInvalidResponses == 1
                  && replay.ExpectedProviderFailures == 1 && replay.ExpectedRejectedActions == 3
                  && replay.EngineRejectionsReplayed == 1 && replay.InvalidResponsesReplayed == 1
                  && replay.ProviderFailuresReplayed == 1,
                "[REPLAY-NONACC] the recording is classified as 1 engine rejection, 1 invalid reply, 1 provider failure"
                + " (expected " + replay.ExpectedEngineRejections + "/" + replay.ExpectedInvalidResponses + "/"
                + replay.ExpectedProviderFailures + ", replayed " + replay.EngineRejectionsReplayed + "/"
                + replay.InvalidResponsesReplayed + "/" + replay.ProviderFailuresReplayed + ")");

            string snapshot = replay.GetDisplayedSummarySnapshot();
            Check(snapshot.Contains("Engine rejected: 1/1")
                  && snapshot.Contains("Invalid/empty reply: 1/1")
                  && snapshot.Contains("Provider failure: 1/1")
                  && !snapshot.Contains("Rej:"),
                "[REPLAY-NONACC] the snapshot reports the three outcomes separately and no combined 'Rej' count");
        }
        finally { LlmDelete(root); }
    }
}
