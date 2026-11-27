using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using LuanShi.Engine;

internal static partial class Harness
{
    private static void RunDemoPresentationClarityChecks()
    {
        TestFakeDeliberationFixtureWithAndWithoutNotesAndPrivacy();
        TestInquiryQueryAndLinkedResultProvenance();
        TestCityArmyDiplomacyInspectionAndPrivacy();
        TestBoundaryHintRolloverAndTurnHandoff();
        TestRealTreatyRunClarityAndNoNoteFabrication();
    }

    private static void TestFakeDeliberationFixtureWithAndWithoutNotesAndPrivacy()
    {
        // Fixture A: fake-provider deliberation match WITH authored notes by both seats (seat isolation + timeline + prompt link)
        string rootA = Path.Combine(Path.GetTempPath(), "luanshi-clarity-notes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootA);
        try
        {
            var eng = BuildPaidShapeEngine(12345, "clarity-notes-a");
            string cfgPath = Path.Combine(rootA, "cfg.json");
            File.WriteAllText(cfgPath,
                "{\"provider\":\"fake\",\"enable_deliberation\":true,\"enable_manual_lookup\":true,\"max_inquiries_per_turn\":2,\"max_inquiries_per_session\":8,\"max_requests_per_turn\":6,\"max_actions_per_turn\":2,\"max_total_requests\":20,\"max_prompt_chars\":80000}");
            LlmConfig cfg = LlmConfig.LoadFromFile(cfgPath);
            var fake = new FakeLlmTransport();
            // S1 Wei: authored note 1, levy_tax, end_turn
            fake.EnqueueSuccess("{\"note\":\"Wei note 1: reinforce capital before summer\"}");
            fake.EnqueueSuccess("{\"type\":\"levy_tax\",\"target_id\":\"city-wei\",\"summary\":\"Tax capital\",\"reason\":\"Gold\"}");
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"Wei done\"}");
            // S1 Shu: authored note, manual_lookup, recruit, end_turn
            fake.EnqueueSuccess("{\"note\":\"Shu secret note: push toward center pass\"}");
            fake.EnqueueSuccess("{\"tool\":\"manual_lookup\",\"topic\":\"recruit\"}");
            fake.EnqueueSuccess("{\"type\":\"recruit\",\"target_id\":\"city-shu\",\"summary\":\"Recruit Chengdu\",\"reason\":\"Troops\"}");
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"Shu done\"}");

            var rec = new LlmRunRecorder(rootA);
            var runner = new LlmTurnRunner(fake, cfg, rec);
            var spec = new SpectatorSession(eng, runner, 1, 12345, rec);
            rec.WriteReplayBootstrap(eng, 12345, cfg, "clarity-test", "spectator", 1);
            spec.Start();
            while (spec.State == SpectatorState.Running) { spec.Tick(); Thread.Sleep(1); }
            SpectatorSummary.Write(rootA, spec, cfg, fake, runner);

            // Spectator live note isolation & inquiry/note clearing of prior summaries
            var weiSpecNotes = spec.VisibleNotesForSeat("seat-0");
            var shuSpecNotes = spec.VisibleNotesForSeat("seat-1");
            Check(weiSpecNotes.Count == 1 && weiSpecNotes[0].Text.Contains("Wei note 1")
                  && !weiSpecNotes[0].Text.Contains("Shu secret note")
                  && shuSpecNotes.Count == 1 && shuSpecNotes[0].Text.Contains("Shu secret note")
                  && !shuSpecNotes[0].Text.Contains("Wei note 1"),
                "[DEMO-CLARITY] live spectator notes are strictly isolated per seat");

            string runId = runner.RunId;
            ReplayLoader.TryResolveRunFiles(runId, rootA, out string rs, out string rj, out string re, out string rb, out _);
            ReplayBundle bundle = ReplayLoader.Load(rs, rj, re, runId, rb);
            var replay = new ReplaySession(bundle);

            // Step 0: before applying req #1, zero notes should be visible (no future note spoilers!)
            Check(replay.VisibleNotesForSeat("seat-0").Count == 0 && replay.VisibleNotesForSeat("seat-1").Count == 0,
                "[DEMO-CLARITY] no notes shown before their request executes");

            // Step 1: Wei saves note #1 (linked to req #2 prompt!)
            replay.StepRequest();
            var weiNotesStep1 = replay.VisibleNotesForSeat("seat-0");
            Check(weiNotesStep1.Count == 1 && weiNotesStep1[0].IsValid && weiNotesStep1[0].IsLatestForSeat
                  && weiNotesStep1[0].LinkedToNextPrompt && weiNotesStep1[0].NextPromptRequestNumber == 2
                  && replay.VisibleNotesForSeat("seat-1").Count == 0,
                "[DEMO-CLARITY] after Wei's note step, Wei sees note linked to #2 while Shu still sees none");

            // Step 2..7: run to completion -> Shu's manual_lookup links to req #6 & explanation didn't leak stale summary
            replay.RunToCompletion();
            var inqEvt = replay.EventFeed[4];
            Check(inqEvt != null && inqEvt.ActionPlainText.Contains("manual_lookup(topic=\"recruit\")")
                  && inqEvt.LinkedInquiryDeliveredToNextPrompt && inqEvt.LinkedNextRequestNumber == 6
                  && !string.IsNullOrEmpty(inqEvt.LinkedInquiryResultText)
                  && !inqEvt.HasRecordedExplanation,
                $"[DEMO-CLARITY] inquiry feed entry preserves query, linked next request #6 result, and does not inherit stale explanation (act='{inqEvt?.ActionPlainText}')");
        }
        finally { try { Directory.Delete(rootA, true); } catch { } }

        // Fixture B: fake-provider deliberation match WITHOUT any notes -> zero fabricated notes
        string rootB = Path.Combine(Path.GetTempPath(), "luanshi-clarity-nonotes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootB);
        try
        {
            var eng = BuildPaidShapeEngine(12345, "clarity-nonotes-b");
            string cfgPath = Path.Combine(rootB, "cfg.json");
            File.WriteAllText(cfgPath,
                "{\"provider\":\"fake\",\"enable_deliberation\":true,\"max_requests_per_turn\":4,\"max_actions_per_turn\":1,\"max_total_requests\":10,\"max_prompt_chars\":80000}");
            LlmConfig cfg = LlmConfig.LoadFromFile(cfgPath);
            var fake = new FakeLlmTransport();
            fake.EnqueueSuccess("{\"type\":\"levy_tax\",\"target_id\":\"city-wei\",\"summary\":\"Tax\",\"reason\":\"Gold\"}");
            fake.EnqueueSuccess("{\"type\":\"end_turn\"}");
            var rec = new LlmRunRecorder(rootB);
            var runner = new LlmTurnRunner(fake, cfg, rec);
            var spec = new SpectatorSession(eng, runner, 1, 12345, rec);
            rec.WriteReplayBootstrap(eng, 12345, cfg, "clarity-nonote", "spectator", 1);
            spec.Start();
            while (spec.State == SpectatorState.Running) { spec.Tick(); Thread.Sleep(1); }
            SpectatorSummary.Write(rootB, spec, cfg, fake, runner);

            ReplayLoader.TryResolveRunFiles(runner.RunId, rootB, out string rs, out string rj, out string re, out string rb, out _);
            ReplayBundle bundle = ReplayLoader.Load(rs, rj, re, runner.RunId, rb);
            var replay = new ReplaySession(bundle);
            replay.RunToCompletion();
            string noteDisplay = DemoInspectionExtractor.FormatNotesList(
                replay.VisibleNotesForSeat("seat-0"), "Wei", replay.HasDeliberationNotesSupport(), replay.HasHistoricalNotesCaptureUnavailable(), "seat-0");
            Check(replay.VisibleNotesForSeat("seat-0").Count == 0
                  && noteDisplay.Contains("No model-authored notes recorded for Wei"),
                $"[DEMO-CLARITY] fixture without notes shows honest empty notes label with zero fabrication (text='{noteDisplay}')");
        }
        finally { try { Directory.Delete(rootB, true); } catch { } }
    }

    private static void TestInquiryQueryAndLinkedResultProvenance()
    {
        // Inquiry at end of turn (no next request in same turn) must NOT claim prompt delivery!
        string temp = Path.Combine(Path.GetTempPath(), "luanshi-inq-prov-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            const string runId = "run-inq-prov";
            string sFile = Path.Combine(temp, $"pilot-{runId}-summary.json");
            string jFile = Path.Combine(temp, $"{runId}.jsonl");
            string eFile = Path.Combine(temp, $"{runId}-exchanges.ndjson");
            string bFile = Path.Combine(temp, $"{runId}-bootstrap.json");
            var eng = BuildPaidShapeEngine(12345, "inq-prov-g");
            File.WriteAllText(bFile, ReplayBootstrap.BuildJson(eng, 12345, runId, new LlmConfig { Provider = "fake", Model = "fake" }, "r", "spectator", 1));
            File.WriteAllText(sFile, $"{{\"run_id\":\"{runId}\",\"seed\":12345,\"requests\":1,\"seasons_played\":1}}");
            File.WriteAllText(jFile, $"{{\"run_id\":\"{runId}\",\"seed\":12345,\"seat_id\":\"seat-0\",\"turn_token\":1,\"season\":1,\"request_index\":1,\"total_requests\":1,\"raw_model_text\":\"{{\\\"tool\\\":\\\"search_history\\\",\\\"query\\\":\\\"neutral\\\",\\\"limit\\\":20}}\",\"parse_ok\":true,\"command_json\":null,\"result_ok\":null,\"inquiry_tool\":\"search_history\",\"inquiry_result_chars\":206,\"observation_hash\":\"\"}}\n");
            File.WriteAllText(eFile,
                $"{{\"run_id\":\"{runId}\",\"seat_id\":\"seat-0\",\"season\":1,\"request_index\":1,\"exchange_event\":\"request\",\"request\":{{\"user\":\"u\"}}}}\n" +
                $"{{\"run_id\":\"{runId}\",\"seat_id\":\"seat-0\",\"season\":1,\"request_index\":1,\"exchange_event\":\"result\",\"response\":{{\"content_text\":\"{{\\\"tool\\\":\\\"search_history\\\",\\\"query\\\":\\\"neutral\\\",\\\"limit\\\":20}}\"}}}}\n");

            ReplayBundle b = ReplayLoader.Load(sFile, jFile, eFile, runId, bFile);
            var req = b.Requests[0];
            var evOut = DemoEvidenceFormatter.FormatReplayEvidence(new ReplayEvidenceInput
            {
                Tag = "APPLIED REQUEST",
                Season = 1,
                SeatId = "seat-0",
                InquiryQuerySummary = req.InquiryQuerySummary,
                LinkedInquiryDeliveredToNextPrompt = req.LinkedInquiryDeliveredToNextPrompt,
                LinkedInquiryResultText = req.LinkedInquiryResultText,
                OutcomeLabel = "Read-only inquiry answered (206 chars; 0 CP)"
            });
            Check(req.InquiryQuerySummary == "search_history(query=\"neutral\", limit=20)"
                  && !req.LinkedInquiryDeliveredToNextPrompt
                  && evOut.Contains("unavailable in replay artifact (delivery to next prompt not established)"),
                "[DEMO-CLARITY] unlinked inquiry without next prompt labels result unavailable instead of claiming delivery");
        }
        finally { try { Directory.Delete(temp, true); } catch { } }
    }

    private static void TestCityArmyDiplomacyInspectionAndPrivacy()
    {
        var eng = new GameEngine(12345, "inspect-check", BalanceProfile.FoodEasy);
        eng.State.Map = ReplaySession.BuildDefaultStaggeredHexMap(26, 17);
        eng.State.Factions.Add(new FactionState { SeatId = "seat-0", Name = "Wei", Controller = ControllerType.Llm, Prestige = 50 });
        eng.State.Factions.Add(new FactionState { SeatId = "seat-1", Name = "Shu", Controller = ControllerType.Llm, Prestige = 50 });
        var cWei = new CityState { Id = "city-wei", Name = "Wei Capital", X = 3, Z = 8, OwnerSeatId = "seat-0" };
        var cShu = new CityState { Id = "city-shu", Name = "Chengdu", X = 22, Z = 8, OwnerSeatId = "seat-1" };
        eng.Balance.ApplyStartingResources(cWei);
        eng.Balance.ApplyStartingResources(cShu);
        eng.State.Cities.Add(cWei);
        eng.State.Cities.Add(cShu);
        eng.State.Armies.Add(new ArmyState { Id = "army-wei-1", Name = "Wei Army", OwnerSeatId = "seat-0", Troops = 2000, X = 3, Z = 7 });
        eng.State.Armies.Add(new ArmyState { Id = "army-shu-1", Name = "Shu Army", OwnerSeatId = "seat-1", Troops = 2000, X = 2, Z = 6 });
        eng.BeginSeason();

        // Wei proposes NAP with proposal text, Shu recruits into garrison & sneak attacks
        int t0 = eng.BeginSeatTurn("seat-0");
        eng.SubmitAs("seat-0", t0, ControllerType.Llm, new ActionCommand
        {
            Type = ActionType.ProposeTreaty, TargetId = "seat-1", Text = "Hold the river border",
            Args = new Dictionary<string, string> { { "treaty_type", TreatyType.Nap }, { "duration", "4" } }
        });
        eng.EndSeatTurn(t0);

        int t1 = eng.BeginSeatTurn("seat-1");
        eng.SubmitAs("seat-1", t1, ControllerType.Llm, new ActionCommand
        {
            Type = ActionType.Recruit, TargetId = "city-shu",
            Args = new Dictionary<string, string> { { "unit_type", UnitTypes.Infantry } }
        });
        eng.SubmitAs("seat-1", t1, ControllerType.Llm, new ActionCommand
        {
            Type = ActionType.AttackArmy, TargetId = "army-shu-1", ParamA = 3, ParamB = 7
        });
        eng.EndSeatTurn(t1);

        Observation shuObs = eng.Observe("seat-1");
        string cityChanges = DemoInspectionFormatter.BuildCityRecentChanges(shuObs.FindCity("city-shu"), shuObs, "seat-1", id => id);
        string armyChanges = DemoInspectionFormatter.BuildArmyRecentChanges(shuObs.FindArmy("army-shu-1"), shuObs, id => eng.State.FindFaction(id)?.Name ?? id, id => id);
        string dipSummary = DemoInspectionFormatter.FormatDiplomacySummarySections(shuObs, "seat-1", 1, id => eng.State.FindFaction(id)?.Name ?? id);

        Check(cityChanges.Contains("into city garrison") && cityChanges.Contains("no field army until convert_garrison"),
            $"[DEMO-CLARITY] city recruitment event clarifies garrison stay vs convert_garrison (got '{cityChanges}')");
        Check(armyChanges.Contains("Field battle") && armyChanges.Contains("this army 2000->"),
            $"[DEMO-CLARITY] army inspection displays exact before->after battle casualty counts (got '{armyChanges}')");
        Check(dipSummary.Contains("PROPOSED (not active): Non-aggression pact (4s")
              && dipSummary.Contains("Hold the river border")
              && dipSummary.Contains("Active treaties (0)"),
            $"[DEMO-CLARITY] diplomacy summary separates active vs proposed treaties and includes proposal text (got '{dipSummary}')");

        // Fog-filtered third seat ("seat-2") must NOT see battle casualty counts ("?" -> hidden)
        eng.State.Factions.Add(new FactionState { SeatId = "seat-2", Name = "Wu", Controller = ControllerType.Llm, Prestige = 50 });
        Observation wuObs = eng.Observe("seat-2");
        string wuDip = DemoInspectionFormatter.FormatDiplomacySummarySections(wuObs, "seat-2", 1, id => eng.State.FindFaction(id)?.Name ?? id);
        Check(!wuDip.Contains("Hold the river border"),
            "[DEMO-CLARITY] third seat Wu does not see Wei-Shu private treaty proposal text");
    }

    private static void TestBoundaryHintRolloverAndTurnHandoff()
    {
        var appliedShu = new ReplayRequestRecord { SeatId = "seat-1", Season = 9, TurnToken = 18, RequestIndex = 5, TotalRequests = 80 };
        var nextWeiS10 = new ReplayRequestRecord { SeatId = "seat-0", Season = 10, TurnToken = 19, RequestIndex = 1, TotalRequests = 81 };
        string actingHint = DemoInspectionFormatter.BuildNextBoundaryHint(appliedShu, nextWeiS10, false, "Wei", null, id => id == "seat-0" ? "Wei" : "Shu");
        string lockedWeiHint = DemoInspectionFormatter.BuildNextBoundaryHint(appliedShu, nextWeiS10, false, "Wei", "seat-0", id => id == "seat-0" ? "Wei" : "Shu");

        Check(actingHint.Contains("SEASON ROLLOVER -> S10") && actingHint.Contains("Up next: #81 Wei") && actingHint.Contains("Acting view now shows Wei's fog")
              && lockedWeiHint.Contains("View locked to Wei (privacy enforced)"),
            $"[DEMO-CLARITY] boundary hint separates applied S9 Shu #80 from rolled-over S10 Wei #81 (acting='{actingHint}')");
    }

    private static void TestRealTreatyRunClarityAndNoNoteFabrication()
    {
        string envRuns = Environment.GetEnvironmentVariable(ReplayCatalog.RunsEnvVar);
        if (string.IsNullOrEmpty(envRuns)) return;
        ReplayOpenResult opened = ReplayCatalog.Open(ReplayCatalog.TreatyAttackRunId, new[] { envRuns }, null);
        if (!opened.Ok || opened.Bundle?.Requests == null || opened.Bundle.Requests.Count < 86) return;

        // #47 (idx 46): search_history inquiry should link directly to #48 prompt's PREVIOUS INQUIRY RESULT!
        var req47 = opened.Bundle.Requests[46];
        Check(req47.InquiryTool == "search_history"
              && req47.InquiryQuerySummary.Contains("neutral city scout")
              && req47.LinkedInquiryDeliveredToNextPrompt
              && req47.LinkedNextRequestNumber == 48
              && req47.LinkedInquiryResultText.Contains("\"returned\":0"),
            $"[DEMO-CLARITY] real treaty run #47 links search_history query & tool result from #48 prompt (next={req47.LinkedNextRequestNumber})");

        // Zero authored notes across all 86 requests -> replay never fabricates notes
        var replay = opened.Session;
        replay.RunToCompletion();
        Check(replay.HasDeliberationNotesSupport()
              && replay.VisibleNotesForSeat("seat-0").Count == 0
              && replay.VisibleNotesForSeat("seat-1").Count == 0,
            "[DEMO-CLARITY] real treaty run confirms deliberation support and zero fabricated notes across all 86 requests");
    }
}
