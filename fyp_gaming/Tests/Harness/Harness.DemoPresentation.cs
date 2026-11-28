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
        TestEvidenceLabelsAndPayloads();
        TestPerspectivePrivacyAndActingLabels();
        TestAlignmentAndUnavailableStates();
        TestSecondScenarioAndArbitrarySeats();
        TestMidRunOutcomeMismatchStatus();
        TestBootstrapHashesAndStoppedEarly();
        TestLiveSpectatorInquiryNoteAndInvalidCards();
        RunDemoPresentationReviewChecks();
        RunDemoPresentationClarityChecks();
        RunDemoPresentationClarityFixChecks();
        RunDemoWordingFixChecks();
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
        Check(formatted.Contains("Assembly trim level 3") && formatted.Contains("events 30/87 (trimmed by prompt assembly)")
              && formatted.Contains("Spatial assembly truncation: reason=provider_char_limit, move options dropped=162"),
            "[DEMO-PRES] truncation summary formats assembly trim level, kept/available counts and spatial drops");
        string missing = DemoDisclosurePolicy.FormatTruncationSummary(null, null, null, null);
        Check(missing.Contains("Model prompt-assembly truncation: unavailable") && missing.Contains("not recorded"),
            "[DEMO-PRES] missing truncation telemetry explicitly states unavailable and not recorded");
    }

    private static void TestEvidenceLabelsAndPayloads()
    {
        string userPrompt = "HEADER\nTURN CONTEXT: Season 6 Shu treasury secret=abc\nSPATIAL CONTEXT: visible Wei army at (2,6) defender adjacent to Shu force";
        string sysPrompt = "SYSTEM RULES: Three Kingdoms authoritative coordinator prompt text.";
        string excerpt = ReplayLoader.ExtractPromptExcerpt(userPrompt);
        Check(excerpt.Contains("<redacted>") && !excerpt.Contains("=abc"),
            "[DEMO-PRES] ExtractPromptExcerpt redacts secret-like tokens");

        string replayText = DemoEvidenceFormatter.FormatReplayEvidence(new ReplayEvidenceInput
        {
            Tag = "APPLIED REQUEST",
            Season = 6,
            SeatId = "seat-1",
            Persona = "Pragmatic Strategist",
            RequestIndex = 56,
            DisplayNumber = 56,
            ObservationChars = 11370,
            ObservationHash = "deadbeef1234",
            PromptVersion = "v3",
            SystemPrompt = sysPrompt,
            UserPrompt = userPrompt,
            PromptExcerpt = excerpt,
            ShowFullSystemPrompt = false,
            ShowFullUserPrompt = false,
            OutcomeLabel = "Accepted by engine",
            CommandJson = "{\"type\":\"attack_army\"}",
            InputTokens = 4000,
            OutputTokens = 150,
            LatencyMs = 800,
        });
        Check(!replayText.Contains("full model input", StringComparison.OrdinalIgnoreCase)
              && !replayText.Contains("SEPARATE FULL INPUT SENT TO MODEL", StringComparison.OrdinalIgnoreCase),
            "[DEMO-PRES] replay Evidence never labels excerpt or user prompt as full model input");
        Check(replayText.Contains("[1. SAVED SEAT OBSERVATION JSON (partial fog-of-war state")
              && replayText.Contains("[2. SYSTEM PROMPT]")
              && replayText.Contains("showing UI preview excerpt")
              && replayText.Contains("[3. RECORDED USER PROMPT (user message only — excludes system prompt)]")
              && replayText.Contains($"Full recorded user prompt: available ({userPrompt.Length} chars")
              && replayText.Contains("UI DISPLAY EXCERPT")
              && replayText.Contains("NOT prompt-assembly truncation")
              && replayText.Contains("[4. MODEL PROMPT-ASSEMBLY TRUNCATION REPORT]")
              && replayText.Contains("Assembly-time trimming before model dispatch (distinct from UI preview clipping)"),
            "[DEMO-PRES] replay Evidence clearly separates observation, system prompt, full vs excerpt user prompt, and assembly vs UI clipping");

        string replayExpanded = DemoEvidenceFormatter.FormatReplayEvidence(new ReplayEvidenceInput
        {
            Tag = "APPLIED REQUEST",
            Season = 6,
            SeatId = "seat-1",
            SystemPrompt = sysPrompt,
            UserPrompt = userPrompt,
            PromptExcerpt = excerpt,
            ShowFullSystemPrompt = true,
            ShowFullUserPrompt = true,
        });
        Check(replayExpanded.Contains("Status: full recorded system prompt")
              && replayExpanded.Contains(sysPrompt)
              && replayExpanded.Contains("-- FULL RECORDED USER PROMPT")
              && replayExpanded.Contains("SPATIAL CONTEXT: visible Wei army at (2,6)"),
            "[DEMO-PRES] expanded replay Evidence renders captured system prompt and full sanitized user prompt");

        string replayMissing = DemoEvidenceFormatter.FormatReplayEvidence(new ReplayEvidenceInput
        {
            Tag = "APPLIED REQUEST",
            Season = 1,
            SeatId = "seat-0",
            SystemPrompt = null,
            UserPrompt = null,
            PromptExcerpt = "TURN CONTEXT only excerpt",
        });
        Check(replayMissing.Contains("Status: unavailable (system prompt not captured in this record; user prompt below does NOT include system prompt)")
              && replayMissing.Contains("Full recorded user prompt: unavailable (only UI preview excerpt captured in this view)"),
            "[DEMO-PRES] missing system prompt and excerpt-only user prompt display explicit unavailable statuses");

        string spectatorText = DemoEvidenceFormatter.FormatSpectatorEvidence(new SpectatorEvidenceInput
        {
            MaskForeign = false,
            ProviderModel = "fake/fake",
            ModeTag = "FAKE",
            ElapsedText = "2s",
            HonestStatusLabel = "Running",
            RecordSeatId = "seat-0",
            ObservationJsonChars = 512,
            ObservationHash = "cafe1234",
            SystemPrompt = sysPrompt,
            UserPrompt = userPrompt,
            PromptExcerpt = excerpt,
            TotalRequests = 1,
            RequestCap = 24,
        });
        Check(!spectatorText.Contains("full model input", StringComparison.OrdinalIgnoreCase)
              && spectatorText.Contains("[2. SAVED SEAT OBSERVATION JSON (partial fog-of-war state")
              && spectatorText.Contains("[3. SYSTEM PROMPT]")
              && spectatorText.Contains("[4. RECORDED USER PROMPT (user message only — excludes system prompt)]")
              && spectatorText.Contains("[5. MODEL PROMPT-ASSEMBLY TRUNCATION REPORT]"),
            "[DEMO-PRES] spectator Evidence uses accurate separated section labels");

        // Check ReplayLoader on real recording directory if LUANSHI_RUNS_DIR is set.
        string envRuns = Environment.GetEnvironmentVariable(ReplayCatalog.RunsEnvVar);
        if (!string.IsNullOrEmpty(envRuns))
        {
            ReplayOpenResult opened = ReplayCatalog.Open(ReplayCatalog.TreatyAttackRunId, new[] { envRuns }, null);
            if (opened.Ok && opened.Bundle?.Requests != null && opened.Bundle.Requests.Count > 0)
            {
                ReplayRequestRecord first = opened.Bundle.Requests[0];
                Check(!string.IsNullOrEmpty(first.SystemPrompt) && !string.IsNullOrEmpty(first.UserPrompt),
                    "[DEMO-PRES] ReplayLoader populates both SystemPrompt and UserPrompt from real exchange records");
            }
        }
    }

    private static void TestPerspectivePrivacyAndActingLabels()
    {
        Check(DemoDisclosurePolicy.AudienceOverviewPolicy.Contains("Acting mode")
              && DemoDisclosurePolicy.AudienceOverviewPolicy.Contains("active turn's fog view")
              && DemoDisclosurePolicy.AudienceOverviewPolicy.Contains("NOT omniscient map")
              && DemoDisclosurePolicy.AudienceOverviewPolicy.IndexOf("fully public", StringComparison.OrdinalIgnoreCase) < 0,
            "[DEMO-PRES] Acting perspective label states precisely what Acting implements without claiming omniscient/public view");

        Check(DemoDisclosurePolicy.SeatOverviewPolicy("Wei").Contains("Locked to Wei")
              && DemoDisclosurePolicy.SeatOverviewPolicy("Wei").Contains("strict fog/privacy enforced"),
            "[DEMO-PRES] Locked seat policy states strict fog/privacy enforcement");

        string maskedReplayEv = DemoEvidenceFormatter.FormatReplayEvidence(new ReplayEvidenceInput
        {
            MaskForeign = true,
            LockedPerspectiveSeat = "seat-0",
            Tag = "APPLIED REQUEST",
            Season = 6,
            DisplayNumber = 56,
            SystemPrompt = "SECRET SHU SYS",
            UserPrompt = "SECRET SHU PROMPT",
            PromptExcerpt = "SECRET SHU EXCERPT",
            ResponseText = "SECRET SHU RAW",
            CommandJson = "{\"type\":\"attack_army\"}",
            ContextReportJson = "{\"trim_level\":2}",
        });
        Check(maskedReplayEv.Contains("hidden")
              && !maskedReplayEv.Contains("SECRET SHU SYS")
              && !maskedReplayEv.Contains("SECRET SHU PROMPT")
              && !maskedReplayEv.Contains("SECRET SHU EXCERPT")
              && !maskedReplayEv.Contains("SECRET SHU RAW")
              && !maskedReplayEv.Contains("attack_army"),
            "[DEMO-PRES] locked-seat replay Evidence masks opponent system/user prompt, excerpt, reply, command JSON & truncation");

        string maskedSpecEv = DemoEvidenceFormatter.FormatSpectatorEvidence(new SpectatorEvidenceInput
        {
            MaskForeign = true,
            ViewedSeatId = "seat-0",
            RecordSeatId = "seat-1",
            SystemPrompt = "SECRET OPP SYS",
            UserPrompt = "SECRET OPP PROMPT",
            PromptExcerpt = "SECRET OPP EXCERPT",
            ResponseText = "SECRET OPP RAW",
            CommandJson = "{\"type\":\"recruit\"}",
            ObservationHash = "secret-hash-999",
        });
        Check(maskedSpecEv.Contains("hidden in locked seat view")
              && !maskedSpecEv.Contains("SECRET OPP SYS")
              && !maskedSpecEv.Contains("SECRET OPP PROMPT")
              && !maskedSpecEv.Contains("SECRET OPP EXCERPT")
              && !maskedSpecEv.Contains("SECRET OPP RAW")
              && !maskedSpecEv.Contains("recruit")
              && !maskedSpecEv.Contains("secret-hash-999"),
            "[DEMO-PRES] locked-seat spectator Evidence masks opponent observation hash, prompts, raw reply & command JSON");

        var fakeChecks = new ReplayComparisonReport
        {
            CommandInferredCount = 1,
            CommandInferredMatched = 1,
            UnverifiedSceneSetupCount = 2,
            PositionChecks = new[]
            {
                new ReplayPositionCheck
                {
                    EntityId = "army-wu-1", EntityKind = "army", OwnerSeatId = "seat-south",
                    ExpectedX = 14, ExpectedZ = 9, ActualX = 14, ActualZ = 9,
                    VerificationKind = ReplayPositionVerificationKind.AcceptedCommandInference
                },
                new ReplayPositionCheck
                {
                    EntityId = "city-pass", EntityKind = "city", OwnerSeatId = null,
                    VerificationKind = ReplayPositionVerificationKind.UnverifiedSceneSetup
                },
                new ReplayPositionCheck
                {
                    EntityId = "tower-east", EntityKind = "tower", OwnerSeatId = "seat-south",
                    VerificationKind = ReplayPositionVerificationKind.UnverifiedSceneSetup
                },
            }
        };
        string northInf = DemoEvidenceFormatter.FormatCommandInferredDetail(fakeChecks, "seat-north");
        string southInf = DemoEvidenceFormatter.FormatCommandInferredDetail(fakeChecks, "seat-south");
        string actingInf = DemoEvidenceFormatter.FormatCommandInferredDetail(fakeChecks, null);
        Check(!northInf.Contains("army-wu-1") && northInf.Contains("hidden in locked seat view")
              && southInf.Contains("army-wu-1 moved to (14,9)")
              && actingInf.Contains("army-wu-1 moved to (14,9)"),
            "[DEMO-PRES] position inference masking uses arbitrary seat IDs cleanly without hardcoded entities");

        string northUnv = DemoEvidenceFormatter.FormatUnverifiedEntitiesDetail(fakeChecks, "seat-north");
        string southUnv = DemoEvidenceFormatter.FormatUnverifiedEntitiesDetail(fakeChecks, "seat-south");
        string actingUnv = DemoEvidenceFormatter.FormatUnverifiedEntitiesDetail(fakeChecks, null);
        Check(!northUnv.Contains("city-pass") && !northUnv.Contains("tower-east")
              && northUnv.Contains("1 opponent entity hidden") && northUnv.Contains("1 unseen neutral entity hidden")
              && !southUnv.Contains("city-pass") && southUnv.Contains("1 unseen neutral entity hidden")
              && actingUnv.Contains("city-pass") && actingUnv.Contains("tower-east"),
            "[DEMO-PRES] unverified entity list hides unseen neutral & opponent names in locked seat view while Acting shows all");

        var missingScore = new ReplaySeatScore { SeatId = "seat-south", MissingFields = new[] { "food" } };
        Check(DemoEvidenceFormatter.FormatDiffField(120, 0, missingScore, "food").Contains("unavailable")
              && DemoEvidenceFormatter.FormatDiffField(120, 0, null, "gold").Contains("unavailable"),
            "[DEMO-PRES] comparison diff renders unestablished expected/delta explicitly as unavailable");
    }

    private static void TestAlignmentAndUnavailableStates()
    {
        string provFailConseq = DemoActionDescriber.BuildConsequences(
            null, false, false, false, false, false, "timeout", "seat-0",
            null, null, null, null, false, null, null, null, isProviderFailure: true);
        string emptyConseq = DemoActionDescriber.BuildConsequences(
            null, false, false, false, false, false, null, "seat-0",
            null, null, null, null, false, null, null, null, isEmptyResponse: true);
        string unrecordedConseq = DemoActionDescriber.BuildConsequences(
            new ActionCommand { Type = ActionType.LevyTax, TargetId = "city-a" },
            false, false, true, false, false, null, "seat-0",
            null, null, null, null, false, null, null, null);
        Check(provFailConseq.Contains("provider/transport failure")
              && emptyConseq.Contains("empty model response")
              && unrecordedConseq.Contains("Outcome unestablished")
              && unrecordedConseq.Contains("unavailable"),
            "[DEMO-PRES] consequence builder distinguishes provider failure, empty reply, and unrecorded outcomes");

        var engine = BuildPaidShapeEngine(42, "spec-evidence");
        var cfg = new LlmConfig { Provider = "fake", Model = "fake", MaxRequestsPerTurn = 4, RequestTimeoutMs = 1000 };
        var fake = new FakeLlmTransport();
        fake.EnqueueSuccess("{\"type\":\"levy_tax\",\"target_id\":\"city-wei\",\"summary\":\"Tax Capital\",\"reason\":\"Need gold\"}");
        fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"Done\",\"reason\":\"End turn\"}");
        var runner = new LlmTurnRunner(fake, cfg, null);
        var session = new SpectatorSession(engine, runner, 1, 42);
        session.Start();
        for (int i = 0; i < 60 && session.State == SpectatorState.Running && session.ActionFeed.Count < 1; i++)
        {
            session.Tick();
            Thread.Sleep(2);
        }
        SpectatorActionEntry entry = session.ActionFeed.Count > 0 ? session.ActionFeed[0] : null;
        Check(entry != null
              && !string.IsNullOrEmpty(entry.SystemPrompt)
              && !string.IsNullOrEmpty(entry.UserPrompt)
              && !string.IsNullOrEmpty(entry.PromptExcerpt)
              && entry.ObservationJsonChars.HasValue && entry.ObservationJsonChars.Value > 0,
            "[DEMO-PRES] SpectatorSession captures SystemPrompt, UserPrompt, PromptExcerpt, and ObservationJsonChars per action");
        Check(entry != null
              && entry.ConsequencesBySeat.TryGetValue("seat-1", out string shuView)
              && shuView == DemoDisclosurePolicy.HiddenOpponentConsequence,
            "[DEMO-PRES] SpectatorSession masks domestic opponent consequence in foreign seat view");
    }

    private static void TestSecondScenarioAndArbitrarySeats()
    {
        string root = Path.Combine(Path.GetTempPath(), "luanshi-alt-scen-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var eng = new GameEngine(777);
            eng.State.GameId = "alt-scenario-game";
            eng.State.ScenarioId = "alt-front-v1";
            eng.State.Map = ReplaySession.BuildDefaultStaggeredHexMap();
            eng.State.Factions.Add(new FactionState { SeatId = "seat-north", Name = "Han", Controller = ControllerType.Llm, Prestige = 50 });
            eng.State.Factions.Add(new FactionState { SeatId = "seat-south", Name = "Wu", Controller = ControllerType.Llm, Prestige = 50 });
            eng.State.Cities.Add(new CityState { Id = "city-luoyang", Name = "Luoyang", OwnerSeatId = "seat-north", X = 2, Z = 2, Population = 6000, Food = 2000, Gold = 800, Garrison = 400, Morale = 75 });
            eng.State.Cities.Add(new CityState { Id = "city-jianye", Name = "Jianye", OwnerSeatId = "seat-south", X = 22, Z = 14, Population = 6000, Food = 2000, Gold = 800, Garrison = 400, Morale = 75 });
            eng.State.Cities.Add(new CityState { Id = "city-pass", Name = "Hulao Pass", OwnerSeatId = null, X = 12, Z = 8, Population = 3000, Food = 500, Gold = 200, Garrison = 200, Morale = 60 });
            eng.State.Armies.Add(new ArmyState { Id = "army-han-1", Name = "Han Guard", OwnerSeatId = "seat-north", X = 3, Z = 2, Troops = 1000, Morale = 80, UnitType = UnitTypes.Infantry });
            eng.State.Armies.Add(new ArmyState { Id = "army-wu-1", Name = "Wu Guard", OwnerSeatId = "seat-south", X = 21, Z = 14, Troops = 1000, Morale = 80, UnitType = UnitTypes.Infantry });
            eng.State.WatchTowers.Add(new WatchTowerState { Id = "tower-east", Name = "East Tower", X = 18, Z = 2, OwnerSeatId = null });

            string cfgPath = Path.Combine(root, "cfg.json");
            File.WriteAllText(cfgPath, "{\"provider\":\"fake\",\"enable_personas\":false,\"spatial_context\":\"rich\",\"max_requests_per_turn\":4,\"max_actions_per_turn\":1,\"max_total_requests\":12,\"max_prompt_chars\":80000}");
            LlmConfig cfg = LlmConfig.LoadFromFile(cfgPath);
            var fake = new FakeLlmTransport();
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"Han waits\",\"reason\":\"Hold\"}");
            fake.EnqueueSuccess("{\"type\":\"march\",\"target_id\":\"army-wu-1\",\"param_a\":20,\"param_b\":13,\"summary\":\"Advance\",\"reason\":\"Patrol\"}");
            var rec = new LlmRunRecorder(root);
            var runner = new LlmTurnRunner(fake, cfg, rec);
            eng.BeginSeason();
            var spec = new SpectatorSession(eng, runner, 1, 777, rec);
            rec.WriteReplayBootstrap(eng, 777, cfg, "alt-rev", "spectator", 1);
            spec.Start();
            while (spec.State == SpectatorState.Running) { spec.Tick(); Thread.Sleep(1); }
            SpectatorSummary.Write(root, spec, cfg, fake, runner);

            string runId = runner.RunId;
            ReplayLoader.TryResolveRunFiles(runId, root, out string rs, out string rj, out string re, out string rb, out _);
            ReplayBundle bundle = ReplayLoader.Load(rs, rj, re, runId, rb);
            var replay = new ReplaySession(bundle);
            replay.RunToCompletion();
            ReplayComparisonReport rpt = replay.FinalReport;
            string diag = replay.ObservationHashDiscrepancies != null && replay.ObservationHashDiscrepancies.Count > 0
                ? replay.ObservationHashDiscrepancies[0] : "";
            Check(rpt != null && rpt.SeatScores != null && rpt.SeatScores.Count == 2
                  && rpt.SeatScores[0].SeatId == "seat-north" && rpt.SeatScores[0].Faction == "Han"
                  && rpt.SeatScores[1].SeatId == "seat-south" && rpt.SeatScores[1].Faction == "Wu",
                $"[DEMO-PRES] second scenario report captures non-seat-0/seat-1 identities dynamically (completed={replay.IsCompleted}, status='{replay.HonestStatusLabel}', diag='{diag}', seats={rpt?.SeatScores?.Count ?? -1})");
            string inferredActing = DemoEvidenceFormatter.FormatCommandInferredDetail(rpt, null);
            string inferredNorth = DemoEvidenceFormatter.FormatCommandInferredDetail(rpt, "seat-north");
            string unverifiedActing = DemoEvidenceFormatter.FormatUnverifiedEntitiesDetail(rpt, null);
            string snap = replay.GetDisplayedSummarySnapshot();
            Check(inferredActing.Contains("army-wu-1 moved to (20,13)")
                  && !inferredNorth.Contains("army-wu-1")
                  && unverifiedActing.Contains("city-pass") && !unverifiedActing.Contains("city-south")
                  && snap.Contains("Han:") && snap.Contains("Wu:") && !snap.Contains("Wei (Capital)"),
                $"[DEMO-PRES] second scenario comparison & summary derive entities/factions from current run with zero hardcoded strings (inf='{inferredActing}', unv='{unverifiedActing}')");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static void TestMidRunOutcomeMismatchStatus()
    {
        var bundle = new ReplayBundle
        {
            Summary = new ReplaySummaryData
            {
                RunId = ReplayLoader.VerifiedDemoRunId,
                Seed = 12345,
                SeasonsPlanned = 2,
                SeasonsPlayed = 2,
                State = "Completed",
                TotalRequests = 2,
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
                    RawModelText = "{\"type\":\"levy_tax\",\"target_id\":\"city-does-not-exist\"}",
                    ParseOk = true,
                    ResultOk = true,
                    ResultRecorded = true,
                    ObservationHash = ""
                },
                new ReplayRequestRecord
                {
                    RunId = ReplayLoader.VerifiedDemoRunId,
                    Seed = 12345,
                    SeatId = "seat-1",
                    Season = 1,
                    TurnToken = 2,
                    RequestIndex = 2,
                    TotalRequests = 2,
                    RawModelText = "{\"type\":\"end_turn\"}",
                    ParseOk = true,
                    ResultOk = true,
                    ResultRecorded = true,
                    ObservationHash = ""
                }
            }
        };

        var pausedSession = new ReplaySession(bundle) { PauseOnDivergence = true };
        pausedSession.StepRequest();
        Check(pausedSession.ActionOutcomeMismatches == 1
              && pausedSession.HasMismatch
              && pausedSession.State == ReplayState.Paused
              && pausedSession.HonestStatusLabel.Contains("Paused")
              && pausedSession.HonestStatusLabel.Contains("1 action-outcome mismatch"),
            $"[DEMO-PRES] mid-run outcome mismatch shows immediately with count while paused (got '{pausedSession.HonestStatusLabel}')");

        var continuingSession = new ReplaySession(bundle) { PauseOnDivergence = false };
        continuingSession.Play();
        continuingSession.StepRequest();
        Check(continuingSession.ActionOutcomeMismatches == 1
              && continuingSession.State == ReplayState.Playing
              && continuingSession.HonestStatusLabel.Contains("Continuing")
              && continuingSession.HonestStatusLabel.Contains("1 action-outcome mismatch"),
            $"[DEMO-PRES] mid-run outcome mismatch preserves count and distinguishes Continuing playback (got '{continuingSession.HonestStatusLabel}')");
    }

    private static void TestBootstrapHashesAndStoppedEarly()
    {
        string root = Path.Combine(Path.GetTempPath(), "luanshi-hash-stop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var eng = BuildPaidShapeEngine(12345, "hash-stop-test");
            var cfg = new LlmConfig { Provider = "fake", Model = "fake", MaxRequestsPerTurn = 3, MaxTotalRequests = 12 };
            var fake = new FakeLlmTransport();
            fake.EnqueueSuccess("{\"type\":\"end_turn\"}");
            fake.EnqueueSuccess("{\"type\":\"end_turn\"}");
            var rec = new LlmRunRecorder(root);
            var runner = new LlmTurnRunner(fake, cfg, rec);
            string fullBoot = rec.WriteReplayBootstrap(eng, 12345, cfg, "rev", "spectator", 1);
            var spec = new SpectatorSession(eng, runner, 1, 12345, rec);
            spec.Start();
            while (spec.State == SpectatorState.Running) { spec.Tick(); Thread.Sleep(1); }
            SpectatorSummary.Write(root, spec, cfg, fake, runner);

            string runId = runner.RunId;
            ReplayLoader.TryResolveRunFiles(runId, root, out string rs, out string rj, out string re, out string rb, out _);

            // 1) Missing initial_map_sha256: still loadable, integrity NOT verified, never PASS.
            string bootNoMapHash = Path.Combine(root, runId + "-nomap.json");
            string bootRaw = File.ReadAllText(rb);
            int idx = bootRaw.IndexOf("\"initial_map_sha256\":", StringComparison.Ordinal);
            int commaAfter = bootRaw.IndexOf(',', idx + 22);
            string strippedMap = bootRaw.Remove(idx, commaAfter - idx + 1);
            File.WriteAllText(bootNoMapHash, strippedMap);
            ReplayBundle noMapBundle = ReplayLoader.Load(rs, rj, re, runId, bootNoMapHash);
            Check(!noMapBundle.Bootstrap.SnapshotIntegrityVerified
                  && noMapBundle.Bootstrap.SnapshotIntegrityStatus.Contains("snapshot integrity not verified"),
                "[DEMO-PRES] older bootstrap missing map hash loads but marks snapshot integrity not verified");

            var unverifiedReplay = new ReplaySession(noMapBundle);
            unverifiedReplay.RunToCompletion();
            Check(!unverifiedReplay.FinalReport.FullyVerifiedPass
                  && !unverifiedReplay.FinalReport.ExactVerificationPassed
                  && unverifiedReplay.HonestStatusLabel.Contains("snapshot integrity not verified")
                  && !DemoEvidenceFormatter.FormatVerificationHeadline(unverifiedReplay.FinalReport, false).Contains("PASS"),
                $"[DEMO-PRES] missing bootstrap hash never claims clean pass (status='{unverifiedReplay.HonestStatusLabel}')");

            // 2) Missing initial_world_sha256: also not verified.
            string bootNoWorldHash = Path.Combine(root, runId + "-noworld.json");
            int wIdx = bootRaw.IndexOf("\"initial_world_sha256\":", StringComparison.Ordinal);
            int wComma = bootRaw.IndexOf(',', wIdx + 24);
            File.WriteAllText(bootNoWorldHash, bootRaw.Remove(wIdx, wComma - wIdx + 1));
            ReplayBootstrapData noWorldBoot = ReplayBootstrapLoader.LoadFromFile(bootNoWorldHash, runId, 12345);
            Check(!noWorldBoot.SnapshotIntegrityVerified,
                "[DEMO-PRES] bootstrap missing world hash marks snapshot integrity not verified");

            // 3) Present but incorrect hash still fails closed.
            string badBoot = Path.Combine(root, runId + "-badhash.json");
            File.WriteAllText(badBoot, bootRaw.Replace("\"initial_map_sha256\":\"", "\"initial_map_sha256\":\"0000"));
            bool threw = false;
            try { ReplayBootstrapLoader.LoadFromFile(badBoot, runId, 12345); }
            catch (InvalidDataException ex) { threw = ex.Message.Contains("sha256 mismatch"); }
            Check(threw, "[DEMO-PRES] present but incorrect bootstrap hash fails closed");

            // 4) Stopped-early run with verified hashes and matching recorded steps NEVER claims completed clean match.
            string sumPaused = File.ReadAllText(rs).Replace("\"seasons_planned\":1", "\"seasons_planned\":4").Replace("\"state\":\"Completed\"", "\"state\":\"Paused\"");
            string rsPaused = Path.Combine(root, "paused-summary.json");
            File.WriteAllText(rsPaused, sumPaused);
            ReplayBundle stoppedBundle = ReplayLoader.Load(rsPaused, rj, re, runId, rb);
            var stoppedReplay = new ReplaySession(stoppedBundle);
            stoppedReplay.RunToCompletion();
            string headline = DemoEvidenceFormatter.FormatVerificationHeadline(stoppedReplay.FinalReport, stoppedReplay.StoppedEarlyInRecording);
            string snap = stoppedReplay.GetDisplayedSummarySnapshot();
            Check(stoppedReplay.StoppedEarlyInRecording
                  && stoppedReplay.FinalReport.RawExactMatch
                  && !stoppedReplay.FinalReport.FullyVerifiedPass
                  && stoppedReplay.HonestStatusLabel.Contains("Recorded segment matched")
                  && stoppedReplay.HonestStatusLabel.Contains("stopped early")
                  && !stoppedReplay.HonestStatusLabel.StartsWith("Completed", StringComparison.Ordinal)
                  && headline.Contains("RECORDED SEGMENT MATCHED") && headline.Contains("STOPPED EARLY") && !headline.Contains("PASS")
                  && snap.Contains("RECORDED SEGMENT MATCHED") && !snap.Contains("PASS (RAW EXACT)"),
                $"[DEMO-PRES] stopped-early exact segment distinguishes matched segment from completed match (status='{stoppedReplay.HonestStatusLabel}')");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static void TestLiveSpectatorInquiryNoteAndInvalidCards()
    {
        string root = Path.Combine(Path.GetTempPath(), "luanshi-spec-parity-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var eng = BuildPaidShapeEngine(12345, "spec-parity");
            string cfgPath = Path.Combine(root, "cfg.json");
            File.WriteAllText(cfgPath, "{\"provider\":\"fake\",\"enable_deliberation\":true,\"enable_manual_lookup\":true,\"max_inquiries_per_turn\":2,\"max_inquiries_per_session\":6,\"max_requests_per_turn\":8,\"max_actions_per_turn\":2,\"max_invalid_per_turn\":3,\"max_total_requests\":12}");
            LlmConfig cfg = LlmConfig.LoadFromFile(cfgPath);
            var fake = new FakeLlmTransport();
            fake.EnqueueSuccess("not-valid-json");
            fake.EnqueueSuccess("{\"tool\":\"manual_lookup\",\"topic\":\"recruit\"}");
            fake.EnqueueSuccess("{\"note\":\"Save treasury for autumn levy\"}");
            fake.EnqueueSuccess("{\"type\":\"levy_tax\",\"target_id\":\"city-wei\",\"summary\":\"Tax Capital\",\"reason\":\"Need gold\"}");
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"Done\",\"reason\":\"End turn\"}");

            var runner = new LlmTurnRunner(fake, cfg, null);
            var session = new SpectatorSession(eng, runner, 1, 12345);
            session.Start();
            for (int i = 0; i < 80 && session.State == SpectatorState.Running && session.ActionFeed.Count < 5; i++)
            {
                session.Tick();
                Thread.Sleep(2);
            }

            var actions = session.ActionFeed;
            bool hasInvalid = false, hasInquiry = false, hasNote = false, hasTax = false, hasEnd = false;
            bool foreignHiddenAll = true;
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (a.SeatId != "seat-0") continue;
                if (a.PlainAction.Contains("Invalid model reply")) hasInvalid = true;
                if (a.PlainAction.Contains("Consulted manual_lookup")) hasInquiry = true;
                if (a.PlainAction.Contains("Saved private strategic note")) hasNote = true;
                if (a.PlainAction.Contains("Levied tax")) hasTax = true;
                if (a.PlainAction.Contains("Ended turn")) hasEnd = true;
                if (!a.ConsequencesBySeat.TryGetValue("seat-1", out string fv) || fv != DemoDisclosurePolicy.HiddenOpponentConsequence)
                    foreignHiddenAll = false;
            }
            Check(hasInvalid && hasInquiry && hasNote && hasTax && hasEnd && foreignHiddenAll,
                $"[DEMO-PRES] live spectator surfaces mid-turn invalid, inquiry, strategic note, action and end_turn with foreign privacy (count={actions.Count})");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
