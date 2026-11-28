using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LuanShi.Engine;

// [PROV-INT] Regression checks for:
// 1. Replay provider provenance: FAKE / SCRIPTED for fake/scripted runs, real provider without
//    fake wording, and unknown when provider evidence is absent (never guessed from config_redacted).
// 2. Interrupted Spectator run: stopping mid-turn or mid-flight saves an incomplete summary with
//    an honest stop reason and remains replayable without inventing missing outcomes.

internal static partial class Harness
{
    private sealed class HangingFakeTransport : ILlmTransport
    {
        private readonly Queue<string> _immediate = new Queue<string>();
        private TaskCompletionSource<LlmResponse> _pending;
        public string Provider => "fake";
        public string Model => "fake-model";
        public int Calls { get; private set; }

        public void EnqueueImmediate(string json) => _immediate.Enqueue(json);

        public Task<LlmResponse> SendAsync(LlmRequest request, CancellationToken ct)
        {
            Calls++;
            if (_immediate.Count > 0)
                return Task.FromResult(LlmResponse.Success(_immediate.Dequeue(), 5, 20, 10, "fake-" + Calls, "stop", null, 30, null, null, 200));

            _pending = new TaskCompletionSource<LlmResponse>();
            ct.Register(() => _pending.TrySetCanceled(ct));
            return _pending.Task;
        }
    }

    private static void RunReplayProvenanceAndInterrupt()
    {
        Section("[PROV-INT] replay provider provenance and interrupted spectator replayability");
        TestFakeProviderProvenance();
        TestRealAndUnknownProviderProvenance();
        TestInterruptedSpectatorBetweenAndMidFlight();
    }

    private static void TestFakeProviderProvenance()
    {
        string dir = LlmTempDir("prov-fake");
        try
        {
            GameEngine engine = SpectatorEngine();
            var fake = new FakeLlmTransport();
            fake.EnqueueSuccess("{\"type\":\"levy_tax\",\"target_id\":\"city-a\",\"summary\":\"S1 tax\"}", 0, 10, 4);
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"S1 done\"}", 0, 8, 2);
            SpectatorQueueTurn(fake, "seat-b", 1);

            // Deliberately store a real-looking model inside config_redacted while transport is fake:
            // provenance must classify as FAKE / SCRIPTED from recorded provider fields.
            var config = new LlmConfig
            {
                Provider = "fake",
                Model = "deepseek-flash",
                MaxRequestsPerTurn = 6,
                MaxActionsPerTurn = 3,
                MaxTotalRequests = 20,
            };
            var recorder = new LlmRunRecorder(dir);
            var runner = new LlmTurnRunner(fake, config, recorder);
            var session = new SpectatorSession(engine, runner, 1, 5151, recorder);
            recorder.WriteReplayBootstrap(engine, 5151, config, "prov-fake", "spectator", 1);
            session.Start();
            SpectatorDrain(session);
            string sumPath = SpectatorSummary.Write(dir, session, config, fake, runner);

            ReplayOpenStatus probeStatus = ReplayCatalog.Probe(runner.RunId, new[] { dir }, out _, out ReplayProviderProvenance probeProv);
            Check(probeStatus == ReplayOpenStatus.Ready
                  && probeProv != null
                  && probeProv.IsFakeOrScripted
                  && probeProv.SummaryTag == "FAKE / SCRIPTED",
                $"[PROV-INT] chooser Probe labels fake recording FAKE / SCRIPTED (tag='{probeProv?.SummaryTag}')");

            ReplayOpenResult open = ReplayCatalog.Open(runner.RunId, new[] { dir });
            Check(open.Ok
                  && open.ProviderProvenance != null
                  && open.ProviderProvenance.IsFakeOrScripted
                  && open.Message.Contains("FAKE / SCRIPTED")
                  && open.Notes.Any(n => n.Contains("FAKE / SCRIPTED")),
                $"[PROV-INT] ReplayCatalog.Open surfaces FAKE / SCRIPTED in message and notes (msg='{open.Message}')");

            if (!open.Ok) return;
            open.Session.RunToCompletion();
            string snap = open.Session.GetDisplayedSummarySnapshot();
            string evidence = DemoEvidenceFormatter.FormatReplayEvidence(new ReplayEvidenceInput
            {
                Tag = "REPLAY",
                Season = 1,
                SeatId = "seat-a",
                RequestIndex = 1,
                DisplayNumber = 1,
                ProviderLabel = open.Session.ProviderProvenance.DisplayLabel,
                OutcomeLabel = "Accepted by engine",
            });
            Check(open.Session.ProviderProvenance.IsFakeOrScripted
                  && snap.Contains("FAKE / SCRIPTED")
                  && evidence.Contains("FAKE / SCRIPTED"),
                "[PROV-INT] replay snapshot and evidence drawer display FAKE / SCRIPTED");

            // Explicit "scripted" provider or fake-model without summary.provider still counts as FakeOrScripted.
            ReplayProviderProvenance scriptedProv = ReplayProviderProvenanceCheck.Assess(
                new ReplaySummaryData { Provider = "scripted", Model = "script-v1" }, null);
            ReplayProviderProvenance requestFakeProv = ReplayProviderProvenanceCheck.Assess(
                new ReplaySummaryData { Provider = null, Model = null },
                new[] { new ReplayRequestRecord { Provider = "fake", Model = "fake-model" } });
            Check(scriptedProv.IsFakeOrScripted && requestFakeProv.IsFakeOrScripted,
                "[PROV-INT] scripted provider and missing-summary request-level fake provider classify as FAKE / SCRIPTED");
            Check(File.Exists(sumPath), "[PROV-INT] fake summary written to temp dir");
        }
        finally { LlmDelete(dir); }
    }

    private static void TestRealAndUnknownProviderProvenance()
    {
        string dir = LlmTempDir("prov-real-unk");
        try
        {
            // Real provider: must NOT be labelled fake or scripted
            string realSum = Path.Combine(dir, "real-summary.json");
            File.WriteAllText(realSum, "{\"run_id\":\"r1\",\"provider\":\"deepseek\",\"model\":\"deepseek-flash\",\"config_redacted\":\"provider=fake\"}");
            ReplayProviderProvenance realProbe = ReplayProviderProvenanceCheck.AssessSummaryFile(realSum);
            ReplayProviderProvenance realBundleProv = ReplayProviderProvenanceCheck.Assess(
                new ReplaySummaryData { Provider = "deepseek", Model = "deepseek-flash", ConfigRedacted = "provider=fake" },
                new[] { new ReplayRequestRecord { Provider = "deepseek", Model = "deepseek-flash" } });
            Check(realProbe != null && realProbe.IsReal && !realProbe.IsFakeOrScripted
                  && realProbe.SummaryTag == "deepseek / deepseek-flash"
                  && !realProbe.DisplayLabel.ToLowerInvariant().Contains("fake")
                  && !realProbe.DisplayLabel.ToLowerInvariant().Contains("scripted")
                  && realBundleProv.IsReal && !realBundleProv.IsFakeOrScripted,
                $"[PROV-INT] real provider deepseek is not labelled fake/scripted (label='{realBundleProv.DisplayLabel}')");

            // Unknown provider: missing provider must remain unknown even if model and config_redacted look real
            string unkSum = Path.Combine(dir, "unk-summary.json");
            File.WriteAllText(unkSum, "{\"run_id\":\"r2\",\"model\":\"deepseek-flash\",\"config_redacted\":\"provider=deepseek\"}");
            ReplayProviderProvenance unkProbe = ReplayProviderProvenanceCheck.AssessSummaryFile(unkSum);
            ReplayProviderProvenance unkBundleProv = ReplayProviderProvenanceCheck.Assess(
                new ReplaySummaryData { Provider = null, Model = "deepseek-flash", ConfigRedacted = "provider=deepseek" },
                new[] { new ReplayRequestRecord { Provider = "", Model = "deepseek-flash" } });
            Check(unkProbe != null && unkProbe.IsUnknown && !unkProbe.IsFakeOrScripted && !unkProbe.IsReal
                  && unkProbe.SummaryTag == "Provider unknown"
                  && unkBundleProv.IsUnknown && !unkBundleProv.DisplayLabel.Contains("deepseek"),
                $"[PROV-INT] missing provider stays unknown and is never guessed from model/config_redacted (label='{unkBundleProv.DisplayLabel}')");

            string envRuns = Environment.GetEnvironmentVariable(ReplayCatalog.RunsEnvVar);
            if (!string.IsNullOrEmpty(envRuns))
            {
                ReplayOpenStatus extStatus = ReplayCatalog.Probe(ReplayCatalog.TreatyAttackRunId, new[] { envRuns }, out _, out ReplayProviderProvenance extProv);
                if (extStatus == ReplayOpenStatus.Ready && extProv != null)
                {
                    Check(extProv.IsReal && !extProv.IsFakeOrScripted && extProv.Provider == "deepseek",
                        $"[PROV-INT] recorded treaty run probes as real deepseek without fake tag (tag='{extProv.SummaryTag}')");
                }
            }
        }
        finally { LlmDelete(dir); }
    }

    private static void TestInterruptedSpectatorBetweenAndMidFlight()
    {
        string dir = LlmTempDir("prov-interrupt");
        try
        {
            GameEngine engine = SpectatorEngine();
            var transport = new HangingFakeTransport();
            transport.EnqueueImmediate("{\"type\":\"levy_tax\",\"target_id\":\"city-a\",\"summary\":\"S1 levy\"}");

            var config = new LlmConfig
            {
                Provider = "fake",
                MaxRequestsPerTurn = 6,
                MaxActionsPerTurn = 3,
                MaxTotalRequests = 20,
            };
            var recorder = new LlmRunRecorder(dir);
            var runner = new LlmTurnRunner(transport, config, recorder);
            var session = new SpectatorSession(engine, runner, 2, 6262, recorder);
            recorder.WriteReplayBootstrap(engine, 6262, config, "prov-interrupt", "spectator", 2);

            session.Start();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (runner.TotalRequests < 2 && sw.ElapsedMilliseconds < 2000)
            {
                session.Tick();
                Thread.Sleep(5);
            }
            // Wait until request #1 is recorded and request #2 is actively in flight (Requesting).
            bool inFlight = runner.TotalRequests == 2 && runner.State == RunnerState.Requesting && session.State == SpectatorState.Running;
            Check(inFlight, $"[PROV-INT] fake spectator reached in-flight request #2 before Play exit (reqs={runner.TotalRequests}, runner={runner.State})");

            // Simulate Play-mode exit before fix: summary does not exist yet -> Incomplete!
            ReplayOpenStatus beforeFixStatus = ReplayCatalog.Probe(runner.RunId, new[] { dir }, out string beforeMsg, out _);
            Check(beforeFixStatus == ReplayOpenStatus.Incomplete && beforeMsg != null && beforeMsg.Contains("missing summary"),
                $"[PROV-INT] pre-stop interrupted spectator lacks summary ({beforeStatusText(beforeFixStatus, beforeMsg)})");

            // Now execute StopSpectatorSession equivalent: stop session with honest reason + write summary.
            session.Stop("play mode ended");
            string summaryPath = SpectatorSummary.Write(dir, session, config, transport, runner);

            Check(session.State == SpectatorState.Paused
                  && session.PauseReason == "play mode ended"
                  && session.StopReason == "play mode ended"
                  && runner.State == RunnerState.Cancelled
                  && File.Exists(summaryPath),
                $"[PROV-INT] interrupted Stop(\"play mode ended\") pauses session, cancels runner, writes summary (state={session.State}, reason='{session.StopReason}')");

            string summaryJson = File.ReadAllText(summaryPath);
            Check(summaryJson.Contains("\"state\":\"Paused\"")
                  && summaryJson.Contains("\"stop_reason\":\"play mode ended\"")
                  && summaryJson.Contains("\"provider\":\"fake\""),
                "[PROV-INT] persisted summary marks state=Paused, stop_reason='play mode ended', provider=fake");

            ReplayOpenStatus afterStatus = ReplayCatalog.Probe(runner.RunId, new[] { dir }, out _, out ReplayProviderProvenance afterProv);
            ReplayOpenResult opened = ReplayCatalog.Open(runner.RunId, new[] { dir });
            Check(afterStatus == ReplayOpenStatus.Ready
                  && afterProv != null && afterProv.IsFakeOrScripted
                  && opened.Ok && opened.Session != null,
                $"[PROV-INT] interrupted recording probes Ready (FAKE / SCRIPTED) and opens for replay (status={afterStatus}, open={opened.Status})");

            if (!opened.Ok) return;
            ReplaySession replay = opened.Session;
            replay.RunToCompletion();

            string snap = replay.GetDisplayedSummarySnapshot();
            Check(replay.IsCompleted
                  && replay.IsIncompleteRun
                  && replay.StoppedEarlyInRecording
                  && replay.StopReason == "play mode ended"
                  && !replay.FinalReport.FullyVerifiedPass
                  && replay.AcceptedActionsReplayed == 1
                  && replay.ProviderFailuresReplayed == 0
                  && replay.EventFeed.Count == 2
                  && replay.EventFeed[0].ResultOk
                  && replay.EventFeed[1].ResultText == "cancelled"
                  && replay.EventFeed[1].OutcomeLabel.Contains("Interrupted / cancelled")
                  && !replay.EventFeed[1].OutcomeLabel.Contains("Provider failure")
                  && replay.HonestStatusLabel.Contains("stopped early")
                  && replay.HonestStatusLabel.Contains("play mode ended")
                  && !replay.HonestStatusLabel.StartsWith("Completed", StringComparison.Ordinal)
                  && snap.Contains("FAKE / SCRIPTED")
                  && snap.Contains("Stop reason: play mode ended"),
                $"[PROV-INT] interrupted replay preserves req #1 accepted, req #2 cancelled (not provider failure), incomplete status, and no invented outcomes (status='{replay.HonestStatusLabel}')");
        }
        finally { LlmDelete(dir); }
    }

    private static string beforeStatusText(ReplayOpenStatus s, string m) => s + ": " + (m ?? "-");
}
