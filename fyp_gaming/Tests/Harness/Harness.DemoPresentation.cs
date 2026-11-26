using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using LuanShi.Engine;

internal static partial class Harness
{
    private static void RunDemoPresentation()
    {
        Section("[DEMO-PRES] spectator & replay alignment, consequences, privacy, persona and status");

        TestPersonaNonInferenceAndMissingExplanation();
        TestRunnerClearsStaleExplanationOnFailure();
        TestSyntheticTreatyAndAttackReplayAlignmentAndPrivacy();
        TestSpectatorAlignmentPrivacyAndStatus();
        TestIncompleteAndMismatchStatusLabels();
        TestTruncationFormatting();
    }

    private static void TestPersonaNonInferenceAndMissingExplanation()
    {
        // Empty or missing persona in Summary.Turns must return "unknown", never inferred from "Wei"/"Shu".
        var bundle = new ReplayBundle
        {
            Summary = new ReplaySummaryData
            {
                RunId = ReplayLoader.VerifiedDemoRunId,
                Seed = 12345,
                SeasonsPlanned = 1,
                SeasonsPlayed = 1,
                TotalRequests = 1,
                Turns = new[]
                {
                    new ReplayTurnSummary { Season = 1, SeatId = "seat-0", Faction = "Wei", PersonaId = "" },
                    new ReplayTurnSummary { Season = 1, SeatId = "seat-1", Faction = "Shu", PersonaId = null }
                }
            },
            Requests = new[]
            {
                new ReplayRequestRecord
                {
                    RunId = ReplayLoader.VerifiedDemoRunId,
                    Seed = 12345,
                    SeatId = "seat-0",
                    Season = 1,
                    TurnToken = 1,
                    RequestIndex = 1,
                    TotalRequests = 1,
                    RawModelText = "{\"type\":\"end_turn\"}",
                    ParseOk = true,
                    ResultOk = true,
                    ResultRecorded = true
                }
            }
        };
        var replay = new ReplaySession(bundle);
        Check(replay.PersonaFor(1, "seat-0") == "unknown" && replay.PersonaFor(1, "seat-1") == "unknown",
            "[DEMO-PRES] empty/null recorded persona reads 'unknown', never inferred from faction name");
        Check(DemoDisclosurePolicy.FormatModelExplanation(null, null, "unknown") == DemoDisclosurePolicy.NoExplanationRecorded,
            "[DEMO-PRES] absent explanation reports 'No explanation recorded.' without fabrication");
        Check(DemoDisclosurePolicy.FormatModelExplanation("Short summary", "Longer reason", null) == "Short summary (Reason: Longer reason)",
            "[DEMO-PRES] summary and distinct reason are both preserved verbatim");
    }

    private static void TestRunnerClearsStaleExplanationOnFailure()
    {
        var eng = BuildPaidShapeEngine(12345, "stale-expl-clear");
        var transport = new PaidShapeTransport(new[]
        {
            "{\"type\":\"levy_tax\",\"target_id\":\"city-wei\",\"summary\":\"tax for gold\",\"reason\":\"need gold\"}",
            "not valid json"
        });
        var runner = new LlmTurnRunner(transport, new LlmConfig { MaxRequestsPerTurn = 3, MaxInvalidPerTurn = 1 }, null);
        var host = new LlmHarnessHost(eng, "seat-0");
        runner.Begin(host, host.Token, "seat-0", 12345);
        LlmDrain(runner);
        eng.EndSeatTurn(host.Token);

        Check(runner.State == RunnerState.Finished || runner.EndReason == EndReason.InvalidResponseLimit,
            "[DEMO-PRES] runner reached invalid response limit on second reply");
        Check(runner.LastSummary == null && runner.LastWrittenSummary == null
              && runner.LastWrittenReason == null && runner.LastCommandJson == null,
            "[DEMO-PRES] stale command and explanation from request 1 are cleared when request 2 is invalid");
    }

    private static void TestSyntheticTreatyAndAttackReplayAlignmentAndPrivacy()
    {
        string root = Path.Combine(Path.GetTempPath(), "luanshi-demo-pres-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string cfgPath = Path.Combine(root, "cfg.json");
            File.WriteAllText(cfgPath,
                "{\"provider\":\"fake\",\"enable_attack\":true,\"enable_research\":true,\"enable_diplomacy\":true,"
                + "\"enable_personas\":true,\"visible_march_routes\":true,\"spatial_context\":\"rich\","
                + "\"max_requests_per_turn\":6,\"max_actions_per_turn\":4,\"max_total_requests\":30,"
                + "\"max_output_tokens\":400,\"max_prompt_chars\":80000}");
            LlmConfig cfg = LlmConfig.LoadFromFile(cfgPath);
            var rec = new LlmRunRecorder(root);
            var eng = new GameEngine(12345, "pres-treaty-attack", BalanceProfile.FoodEasy);
            eng.State.Map = ReplaySession.BuildDefaultStaggeredHexMap(26, 17);
            eng.State.Factions.Add(new FactionState { SeatId = "seat-0", Name = "Wei", Controller = ControllerType.Llm, Prestige = 50, ResearchPoints = 25 });
            eng.State.Factions.Add(new FactionState { SeatId = "seat-1", Name = "Shu", Controller = ControllerType.Llm, Prestige = 50, ResearchPoints = 25 });
            var cWei = new CityState { Id = "city-wei", Name = "Wei Capital", X = 3, Z = 8, OwnerSeatId = "seat-0" };
            var cShu = new CityState { Id = "city-shu", Name = "Chengdu", X = 22, Z = 8, OwnerSeatId = "seat-1" };
            eng.Balance.ApplyStartingResources(cWei);
            eng.Balance.ApplyStartingResources(cShu);
            eng.State.Cities.Add(cWei);
            eng.State.Cities.Add(cShu);
            eng.State.Armies.Add(new ArmyState { Id = "army-wei-1", Name = "Wei Army", OwnerSeatId = "seat-0", Troops = 2000, X = 2, Z = 6 });
            eng.State.Armies.Add(new ArmyState { Id = "army-shu-1", Name = "Shu Army", OwnerSeatId = "seat-1", Troops = 2000, X = 3, Z = 7 });
            eng.BeginSeason();

            var replies = new[]
            {
                // S1 seat-0 (Wei): propose NAP, then end turn
                "{\"type\":\"propose_treaty\",\"target_id\":\"seat-1\",\"args\":{\"treaty_type\":\"nap\",\"duration\":4},\"summary\":\"Offer Wei-Shu NAP\",\"reason\":\"Border safety\"}",
                "{\"type\":\"end_turn\",\"summary\":\"Wei done\"}",
                // S1 seat-1 (Shu): private research, then sneak attack Wei at (2,6), then end turn
                "{\"type\":\"research\",\"args\":{\"line\":\"military\"},\"summary\":\"Upgrade Military\",\"reason\":\"Prepare arms\"}",
                "{\"type\":\"attack_army\",\"target_id\":\"army-shu-1\",\"param_a\":2,\"param_b\":6,\"summary\":\"Strike Wei field army\",\"reason\":\"Exposed target\"}",
                "{\"type\":\"end_turn\"}",
                // S2 seat-0 (Wei): end turn after rollover lapses unanswered NAP
                "{\"type\":\"end_turn\"}"
            };
            var transport = new PaidShapeTransport(replies);
            var runner = new LlmTurnRunner(transport, cfg, rec);
            var session = new SpectatorSession(eng, runner, 2, 12345, rec);
            string bootPath = rec.WriteReplayBootstrap(eng, 12345, cfg, "test", "spectator", 2);
            string runId = runner.RunId;
            session.Start();
            while (session.State == SpectatorState.Running)
            {
                session.Tick();
                Thread.Sleep(1);
            }
            SpectatorSummary.Write(root, session, cfg, transport, runner);

            ReplayLoader.TryResolveRunFiles(runId, root, out string rs, out string rj, out string re, out string rb, out _);
            ReplayBundle bundle = ReplayLoader.Load(rs, rj, re, runId, rb);
            var replay = new ReplaySession(bundle) { PauseOnDivergence = false };

            // Opening state: LastApplied is null, NextQueued is #1 (propose_treaty)
            Check(replay.LastAppliedRecord == null && replay.LastAppliedFeedEvent == null
                  && replay.NextQueuedRecord != null && replay.NextQueuedRecord.TotalRequests == 1,
                "[DEMO-PRES] at start LastApplied is null while NextQueued is request #1");

            // Step 1: Wei proposes NAP -> LastApplied is #1, NextQueued is #2 (end_turn)
            replay.StepRequest();
            Check(replay.LastAppliedRecord?.TotalRequests == 1 && replay.NextQueuedRecord?.TotalRequests == 2,
                "[DEMO-PRES] after step 1 LastApplied is #1 and NextQueued is #2");
            var propEvt = replay.LastAppliedFeedEvent;
            Check(propEvt != null
                  && propEvt.PlainActionOrSummary().Contains("Non-aggression pact")
                  && propEvt.ConsequenceForPerspective(null).Contains("unanswered, not active")
                  && !propEvt.ConsequenceForPerspective(null).Contains("ratified"),
                $"[DEMO-PRES] unanswered proposal states pending/not active without implying acceptance (got '{propEvt?.ConsequenceForPerspective(null)}')");

            // Step 2: Wei end_turn
            replay.StepRequest();

            // Step 3: Shu private research -> hidden in Wei's seat view!
            replay.StepRequest();
            var resEvt = replay.LastAppliedFeedEvent;
            Check(resEvt != null && resEvt.SeatId == "seat-1"
                  && resEvt.ConsequenceForPerspective(null).Contains("Military level 0->1")
                  && resEvt.ConsequenceForPerspective("seat-0") == DemoDisclosurePolicy.HiddenOpponentConsequence,
                "[DEMO-PRES] opponent private research exposes delta in audience overview but is hidden in Wei's seat view");

            // Step 4: Shu sneak attacks Wei -> war, trust -40, prestige deltas verified
            replay.StepRequest();
            var atkEvt = replay.LastAppliedFeedEvent;
            string atkAudience = atkEvt.ConsequenceForPerspective(null);
            Check(atkEvt.ExplanationOrNone().Contains("Strike Wei field army")
                  && atkAudience.Contains("At war")
                  && atkAudience.Contains("trust 0->-40")
                  && atkAudience.Contains("Shu prestige 50->38"),
                $"[DEMO-PRES] sneak attack consequence records war, trust 0->-40 and Shu prestige 50->38 (got '{atkAudience}')");

            // Step 5: Shu end_turn -> rolls over into Season 2, lapsing the unanswered NAP
            replay.StepRequest();
            var s1EndEvt = replay.LastAppliedFeedEvent;
            Check(!string.IsNullOrEmpty(s1EndEvt.RolloverConsequencesSummary)
                  && s1EndEvt.RolloverConsequencesSummary.Contains("lapsed"),
                $"[DEMO-PRES] season rollover records lapsed unanswered NAP offer (got '{s1EndEvt.RolloverConsequencesSummary}')");

            replay.RunToCompletion();
            Check(replay.PersonaFor(1, "seat-0") == LlmPersona.WeiMild.Id
                  && replay.PersonaFor(1, "seat-1") == LlmPersona.ShuAggressive.Id,
                "[DEMO-PRES] recorded turn personas resolve accurately for both seats");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static void TestSpectatorAlignmentPrivacyAndStatus()
    {
        var eng = BuildPaidShapeEngine(12345, "spectator-pres");
        var cfg = new LlmConfig
        {
            EnablePersonas = false,
            EnableResearch = true,
            MaxRequestsPerTurn = 3,
            MaxActionsPerTurn = 1,
            MaxTotalRequests = 10
        };
        var fake = new FakeLlmTransport();
        fake.EnqueueSuccess("{\"type\":\"recruit\",\"target_id\":\"city-wei\",\"summary\":\"Recruit at capital\",\"reason\":\"Need troops\"}");
        fake.EnqueueSuccess("{\"type\":\"research\",\"args\":{\"line\":\"agri\"},\"summary\":\"Shu research\",\"reason\":\"Secret research\"}");
        var runner = new LlmTurnRunner(fake, cfg, null);
        var session = new SpectatorSession(eng, runner, 1, 12345);
        session.Start();
        while (session.State == SpectatorState.Running)
        {
            session.Tick();
            Thread.Sleep(1);
        }

        Check(session.PersonaFor("seat-0", cfg) == "none (personas off)"
              && session.PersonaFor("seat-0", null) == "unknown",
            "[DEMO-PRES] spectator persona shows 'none (personas off)' when disabled and 'unknown' without config");
        Check(session.ActionFeed.Count == 2, $"[DEMO-PRES] spectator action feed recorded 2 entries (got {session.ActionFeed.Count})");
        Check(session.ActionFeed[0].ConsequenceForPerspective(null).Contains("Garrison 500->1500")
              && session.ActionFeed[1].ConsequenceForPerspective("seat-0") == DemoDisclosurePolicy.HiddenOpponentConsequence,
            "[DEMO-PRES] spectator feed shows garrison before->after and hides opponent private research from Wei's seat view");

        // Host stop vs paused
        var pausedEng = BuildPaidShapeEngine(12345, "spectator-pause");
        var pausedFake = new FakeLlmTransport();
        pausedFake.EnqueueDeferred();
        var pausedRunner = new LlmTurnRunner(pausedFake, cfg, null);
        var pausedSession = new SpectatorSession(pausedEng, pausedRunner, 2, 12345);
        pausedSession.Start();
        pausedSession.Stop();
        Check(pausedSession.HonestStatusLabel == "Paused",
            $"[DEMO-PRES] host-stopped spectator reports 'Paused' (got '{pausedSession.HonestStatusLabel}')");
    }

    private static void TestIncompleteAndMismatchStatusLabels()
    {
        var incompleteBundle = new ReplayBundle
        {
            Summary = new ReplaySummaryData
            {
                RunId = ReplayLoader.VerifiedDemoRunId,
                Seed = 12345,
                SeasonsPlanned = 3,
                SeasonsPlayed = 1,
                State = "Paused",
                StopReason = "provider auth failed",
                TotalRequests = 1,
            },
            Requests = new[]
            {
                new ReplayRequestRecord
                {
                    RunId = ReplayLoader.VerifiedDemoRunId,
                    Seed = 12345,
                    SeatId = "seat-0",
                    Season = 1,
                    TurnToken = 1,
                    RequestIndex = 1,
                    TotalRequests = 1,
                    RawModelText = "{\"type\":\"end_turn\"}",
                    ParseOk = true,
                    ResultOk = true,
                    ResultRecorded = true,
                    ObservationHash = "deliberate-mismatch-hash"
                }
            }
        };
        var mismatchReplay = new ReplaySession(incompleteBundle) { PauseOnDivergence = true };
        mismatchReplay.StepRequest();
        Check(mismatchReplay.HasDivergence && mismatchReplay.HonestStatusLabel.Contains("mismatch"),
            $"[DEMO-PRES] diverged replay reports mismatch (got '{mismatchReplay.HonestStatusLabel}')");

        var diagIncomplete = new ReplaySession(incompleteBundle) { PauseOnDivergence = false };
        diagIncomplete.RunToCompletion();
        Check(diagIncomplete.HasMismatch && !diagIncomplete.HonestStatusLabel.StartsWith("Completed", StringComparison.Ordinal),
            $"[DEMO-PRES] incomplete mismatched replay never presents as clean Completed (got '{diagIncomplete.HonestStatusLabel}')");

        // Recorded run reaching all planned seasons with 3 empty replies + 1 provider network failure must NOT claim clean completion.
        string noisyRoot = Path.Combine(Path.GetTempPath(), "luanshi-demo-noisy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(noisyRoot);
        try
        {
            string nCfgPath = Path.Combine(noisyRoot, "cfg.json");
            File.WriteAllText(nCfgPath, "{\"provider\":\"fake\",\"max_requests_per_turn\":3,\"max_actions_per_turn\":1,\"max_invalid_per_turn\":2,\"max_total_requests\":20,\"max_output_tokens\":400}");
            LlmConfig nCfg = LlmConfig.LoadFromFile(nCfgPath);
            var nRec = new LlmRunRecorder(noisyRoot);
            var nEng = BuildPaidShapeEngine(12345, "err-status-pres");
            var nFake = new FakeLlmTransport();
            nFake.EnqueueSuccess("");
            nFake.EnqueueSuccess("{\"type\":\"end_turn\"}");
            nFake.EnqueueSuccess("");
            nFake.EnqueueSuccess("{\"type\":\"end_turn\"}");
            nFake.EnqueueSuccess("");
            nFake.EnqueueSuccess("{\"type\":\"end_turn\"}");
            nFake.EnqueueError(LlmErrorKind.Network, "transport failure");
            var nRunner = new LlmTurnRunner(nFake, nCfg, nRec);
            var nSpec = new SpectatorSession(nEng, nRunner, 2, 12345, nRec);
            nRec.WriteReplayBootstrap(nEng, 12345, nCfg, "test", "spectator", 2);
            string nRunId = nRunner.RunId;
            nSpec.Start();
            while (nSpec.State == SpectatorState.Running)
            {
                nSpec.Tick();
                Thread.Sleep(1);
            }
            SpectatorSummary.Write(noisyRoot, nSpec, nCfg, nFake, nRunner);
            ReplayLoader.TryResolveRunFiles(nRunId, noisyRoot, out string ns, out string nj, out string ne, out string nb, out _);
            ReplayBundle noisyBundle = ReplayLoader.Load(ns, nj, ne, nRunId, nb);
            var noisyReplay = new ReplaySession(noisyBundle) { PauseOnDivergence = false };
            noisyReplay.RunToCompletion();
            Check(noisyReplay.HonestStatusLabel.Contains("NOT clean")
                  && noisyReplay.HonestStatusLabel.Contains("3 empty/invalid replies")
                  && noisyReplay.HonestStatusLabel.Contains("1 provider failure"),
                $"[DEMO-PRES] 2/2 seasons with 3 empty + 1 provider errors distinguishes from clean run (got '{noisyReplay.HonestStatusLabel}')");
        }
        finally
        {
            try { Directory.Delete(noisyRoot, true); } catch { }
        }
    }

    private static void TestTruncationFormatting()
    {
        string cr = "{\"trim_level\":3,\"prompt_chars\":39940,\"max_prompt_chars\":40000,\"sections\":[{\"name\":\"observation events (newest kept)\",\"included\":30,\"available\":87,\"truncated\":true},{\"name\":\"other factions' private information\",\"included\":0,\"available\":null,\"truncated\":false}]}";
        string st = "{\"truncated\":true,\"reason\":\"provider_char_limit\",\"move_options_dropped\":162,\"visible_rows_dropped\":11}";
        string formatted = DemoDisclosurePolicy.FormatTruncationSummary(cr, st, 30, 87);
        Check(formatted.Contains("Trim level 3") && formatted.Contains("events 30/87 (truncated)")
              && formatted.Contains("move options dropped=162"),
            "[DEMO-PRES] truncation summary formats trim level, kept/available counts and spatial drops");
        Check(DemoDisclosurePolicy.FormatTruncationSummary(null, null, null, null).Contains("not recorded"),
            "[DEMO-PRES] missing truncation telemetry explicitly states not recorded");
    }
}
