using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using LuanShi.Engine;

internal static partial class Harness
{
    private static void RunDemoPresentationClarityFixChecks()
    {
        TestF1RoutAndSiegeFormatterRealEngineAndPrivacy();
        TestF2LiveInquirySummaryAndTruncatedLabel();
        TestF3TurnSummaryPreservedAfterInquiryAndNote();
        TestF4ConvertGarrisonShowsFormedAndMergedArmy();
        TestF5NotesLabelHonestPromptLinkAndNoOverclaim();
        TestF6ForeignCityTrainingOmitsViewerCap();
    }

    private static void TestF1RoutAndSiegeFormatterRealEngineAndPrivacy()
    {
        var eng = new GameEngine(505, "f1-real-events", BalanceProfile.FoodEasy);
        eng.State.Map = ReplaySession.BuildDefaultStaggeredHexMap(26, 17);
        eng.State.Factions.Add(new FactionState { SeatId = "seat-han", Name = "Han", Controller = ControllerType.Llm, Prestige = 50 });
        eng.State.Factions.Add(new FactionState { SeatId = "seat-wei", Name = "Wei", Controller = ControllerType.Llm, Prestige = 50 });
        eng.State.Factions.Add(new FactionState { SeatId = "seat-jin", Name = "Jin", Controller = ControllerType.Llm, Prestige = 50 });
        eng.State.Cities.Add(new CityState { Id = "city-han", Name = "Hanzhong", OwnerSeatId = "seat-han", X = 2, Z = 2, Population = 6000, Food = 2000, Gold = 800, Garrison = 500, Morale = 80 });
        eng.State.Cities.Add(new CityState { Id = "city-wei", Name = "Xuchang", OwnerSeatId = "seat-wei", X = 5, Z = 3, Population = 8000, Food = 2000, Gold = 800, Garrison = 2500, Defense = 4, Morale = 85 });
        eng.State.Cities.Add(new CityState { Id = "city-jin", Name = "Jinyang", OwnerSeatId = "seat-jin", X = 24, Z = 15, Population = 6000, Food = 2000, Gold = 800, Garrison = 400, Morale = 75 });
        // Place Han attacker adjacent to Xuchang with morale just above rout threshold so siege emits both battle_siege and army_routed.
        eng.State.Armies.Add(new ArmyState { Id = "army-han-1", Name = "Han Vanguards", OwnerSeatId = "seat-han", X = 4, Z = 3, Troops = 3000, Morale = 30, UnitType = UnitTypes.Infantry });
        eng.BeginSeason();

        int t = eng.BeginSeatTurn("seat-han");
        ValidationResult res = eng.SubmitAs("seat-han", t, ControllerType.Llm, new ActionCommand
        {
            Type = ActionType.AttackCity, TargetId = "army-han-1", ParamA = 5, ParamB = 3
        });
        eng.EndSeatTurn(t);
        Check(res.Ok, "[DEMO-CLARITY-FIX] F1 real siege setup accepted");

        Observation hanObs = eng.Observe("seat-han");
        ArmyView hanArmy = hanObs.FindArmy("army-han-1");
        string hanRecent = DemoInspectionFormatter.BuildArmyRecentChanges(
            hanArmy, hanObs, id => eng.State.FindFaction(id)?.Name ?? id, id => DemoActionDescriber.SeatCityName(hanObs, id));

        Check(hanRecent.Contains("Assaulted Xuchang") && hanRecent.Contains("troops 3000->") && hanRecent.Contains("garrison 2500->"),
            $"[DEMO-CLARITY-FIX] F1 army panel matches real engine battle_siege via army_id (got '{hanRecent}')");
        Check(hanRecent.Contains("Routed to [2,2] (lost ") && !hanRecent.Contains("lost ? extra troops"),
            $"[DEMO-CLARITY-FIX] F1 army panel reads real engine rout_loss instead of '?' (got '{hanRecent}')");

        // Fog privacy: Jin (distant bystander) must never see private rout_loss or siege casualties via filtered observation.
        Observation jinObs = eng.Observe("seat-jin");
        string jinSiegeView = DemoInspectionFormatter.BuildArmyRecentChanges(
            new ArmyView { Id = "army-han-1", Name = "Han Vanguards", OwnerSeatId = "seat-han" },
            jinObs,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => DemoActionDescriber.SeatCityName(jinObs, id));
        Check(!jinSiegeView.Contains("troops 3000->") && !jinSiegeView.Contains("garrison 2500->")
              && (!jinSiegeView.Contains("Routed") || jinSiegeView.Contains("lost ? extra troops")),
            $"[DEMO-CLARITY-FIX] F1 distant third seat keeps siege casualties and rout_loss hidden (got '{jinSiegeView}')");
    }

    private static void TestF2LiveInquirySummaryAndTruncatedLabel()
    {
        string root = Path.Combine(Path.GetTempPath(), "luanshi-f2-inq-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var eng = BuildPaidShapeEngine(321, "f2-inq");
            string cfgPath = Path.Combine(root, "cfg.json");
            File.WriteAllText(cfgPath,
                "{\"provider\":\"fake\",\"enable_deliberation\":true,\"enable_manual_lookup\":true,\"max_inquiries_per_turn\":2,\"max_inquiries_per_session\":6,\"max_requests_per_turn\":4,\"max_actions_per_turn\":2,\"max_total_requests\":10,\"max_prompt_chars\":80000}");
            LlmConfig cfg = LlmConfig.LoadFromFile(cfgPath);
            var fake = new FakeLlmTransport();
            // Long manual_lookup result (>400 chars JSON) must still summarize cleanly without raw JSON dump
            fake.EnqueueSuccess("{\"tool\":\"manual_lookup\",\"topic\":\"combat\"}");
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"Done\"}");

            var rec = new LlmRunRecorder(root);
            var runner = new LlmTurnRunner(fake, cfg, rec);
            var spec = new SpectatorSession(eng, runner, 1, 321, rec);
            spec.Start();
            while (spec.State == SpectatorState.Running) { spec.Tick(); Thread.Sleep(1); }

            SpectatorActionEntry inqEntry = null;
            foreach (var e in spec.ActionFeed)
                if (e.PlainAction != null && e.PlainAction.Contains("manual_lookup")) { inqEntry = e; break; }

            Check(inqEntry != null
                  && !inqEntry.ConsequencesSummary.Contains("{\"tool\":")
                  && inqEntry.ConsequencesSummary.Contains("topic=")
                  && inqEntry.WrittenSummary == null && inqEntry.WrittenReason == null,
                $"[DEMO-CLARITY-FIX] F2 live manual_lookup summarizes full JSON cleanly instead of clipped raw dump (conseq='{inqEntry?.ConsequencesSummary}')");

            string clippedFragment = "{\"tool\":\"manual_lookup\",\"response_version\":\"ls018-v1\",\"ok\":true,\"payload\":{\"topic_id\":\"combat\",\"title\":\"Field & siege...";
            string clippedLabel = DemoInspectionExtractor.SummarizeInquiryResultJson(clippedFragment);
            Check(clippedLabel.Contains("(preview truncated)"),
                $"[DEMO-CLARITY-FIX] F2 clipped unparsed inquiry preview is explicitly labelled truncated (got '{clippedLabel}')");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestF3TurnSummaryPreservedAfterInquiryAndNote()
    {
        string root = Path.Combine(Path.GetTempPath(), "luanshi-f3-sum-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var eng = BuildPaidShapeEngine(412, "f3-sum");
            string cfgPath = Path.Combine(root, "cfg.json");
            File.WriteAllText(cfgPath,
                "{\"provider\":\"fake\",\"enable_deliberation\":true,\"enable_manual_lookup\":true,\"max_inquiries_per_turn\":2,\"max_inquiries_per_session\":8,\"max_requests_per_turn\":2,\"max_actions_per_turn\":2,\"max_total_requests\":10,\"max_prompt_chars\":80000}");
            LlmConfig cfg = LlmConfig.LoadFromFile(cfgPath);
            var fake = new FakeLlmTransport();
            // Turn 1 Wei (max_requests_per_turn=2): accepted action then inquiry stops turn at RequestLimit
            fake.EnqueueSuccess("{\"type\":\"levy_tax\",\"target_id\":\"city-wei\",\"summary\":\"Tax capital\",\"reason\":\"Need gold\"}");
            fake.EnqueueSuccess("{\"tool\":\"manual_lookup\",\"topic\":\"recruit\"}");
            // Turn 1 Shu (max_requests_per_turn=2): accepted action then note stops turn at RequestLimit
            fake.EnqueueSuccess("{\"type\":\"recruit\",\"target_id\":\"city-shu\",\"summary\":\"Recruit Chengdu\",\"reason\":\"Troops\"}");
            fake.EnqueueSuccess("{\"note\":\"Hold frontier until spring\"}");

            var rec = new LlmRunRecorder(root);
            var runner = new LlmTurnRunner(fake, cfg, rec);
            var spec = new SpectatorSession(eng, runner, 1, 412, rec);
            spec.Start();
            while (spec.State == SpectatorState.Running) { spec.Tick(); Thread.Sleep(1); }
            string summaryPath = SpectatorSummary.Write(root, spec, cfg, fake, runner);
            string summaryJson = File.ReadAllText(summaryPath);

            Check(summaryJson.Contains("\"last_summary\":\"Tax capital\"")
                  && summaryJson.Contains("\\\"type\\\":\\\"levy_tax\\\"")
                  && summaryJson.Contains("\"last_summary\":\"Recruit Chengdu\"")
                  && summaryJson.Contains("\\\"type\\\":\\\"recruit\\\""),
                "[DEMO-CLARITY-FIX] F3 written run summary preserves last_summary and last_command_json after inquiry or note ends the turn");

            SpectatorActionEntry inqEntry = null, noteEntry = null;
            foreach (var e in spec.ActionFeed)
            {
                if (e.PlainAction != null && e.PlainAction.Contains("manual_lookup")) inqEntry = e;
                if (e.IsStrategicNote) noteEntry = e;
            }
            Check(inqEntry != null && inqEntry.WrittenSummary == null && inqEntry.WrittenReason == null
                  && noteEntry != null && noteEntry.WrittenSummary == null && noteEntry.WrittenReason == null,
                "[DEMO-CLARITY-FIX] F3 live inquiry and note cards do not inherit prior action explanation");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestF4ConvertGarrisonShowsFormedAndMergedArmy()
    {
        var eng = new GameEngine(717, "f4-convert", BalanceProfile.FoodEasy);
        eng.State.Map = ReplaySession.BuildDefaultStaggeredHexMap(26, 17);
        eng.State.Factions.Add(new FactionState { SeatId = "seat-east", Name = "Wu", Controller = ControllerType.Llm, Prestige = 50 });
        eng.State.Factions.Add(new FactionState { SeatId = "seat-west", Name = "Jin", Controller = ControllerType.Llm, Prestige = 50 });
        var city = new CityState { Id = "city-jianye", Name = "Jianye", OwnerSeatId = "seat-east", X = 4, Z = 4, Population = 12000, Food = 3000, Gold = 1000, Garrison = 5000, Morale = 80 };
        eng.State.Cities.Add(city);
        eng.State.Cities.Add(new CityState { Id = "city-luoyang", Name = "Luoyang", OwnerSeatId = "seat-west", X = 22, Z = 12, Population = 8000, Food = 2000, Gold = 800, Garrison = 500, Morale = 80 });
        eng.BeginSeason();

        int tok = eng.BeginSeatTurn("seat-east");
        Observation beforeWest = eng.Observe("seat-west");
        Observation before = eng.Observe("seat-east");
        var cmd = new ActionCommand { Type = ActionType.ConvertGarrison, TargetId = "city-jianye", ParamA = 2000 };
        ValidationResult res = eng.SubmitAs("seat-east", tok, ControllerType.Llm, cmd);

        Observation mid = eng.Observe("seat-east");
        List<EventView> formedEvts = DemoActionDescriber.NewEventsSince(before, mid);
        string conseq = DemoActionDescriber.BuildConsequences(
            cmd, false, false, true, res.Ok, true, res.Error, "seat-east",
            before, mid, formedEvts, formedEvts, false,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => DemoActionDescriber.SeatCityName(mid, id),
            id => DemoActionDescriber.SeatArmyName(mid, id));

        Check(conseq.Contains("Formed Jianye Army (army-seat-east-1) (+2000 infantry)") && conseq.Contains("Garrison 5000->3000"),
            $"[DEMO-CLARITY-FIX] F4 convert_garrison consequence includes formed army name, id, troops and garrison delta (got '{conseq}')");

        // Second convert_garrison merges into existing army ("Reinforced ... (+1000 infantry)")
        var cmdMerge = new ActionCommand { Type = ActionType.ConvertGarrison, TargetId = "city-jianye", ParamA = 1000 };
        ValidationResult resMerge = eng.SubmitAs("seat-east", tok, ControllerType.Llm, cmdMerge);
        eng.EndSeatTurn(tok);
        Observation after = eng.Observe("seat-east");
        List<EventView> mergedEvts = DemoActionDescriber.NewEventsSince(mid, after);
        string mergeConseq = DemoActionDescriber.BuildConsequences(
            cmdMerge, false, false, true, resMerge.Ok, true, resMerge.Error, "seat-east",
            mid, after, mergedEvts, mergedEvts, false,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => DemoActionDescriber.SeatCityName(after, id),
            id => DemoActionDescriber.SeatArmyName(after, id));
        Check(mergeConseq.Contains("Reinforced Jianye Army (army-seat-east-1) (+1000 infantry)") && mergeConseq.Contains("Garrison 3000->2000"),
            $"[DEMO-CLARITY-FIX] F4 second convert_garrison shows Reinforced army and garrison delta (got '{mergeConseq}')");

        // Distant seat keeps fog privacy: sees no private garrison conversion or hidden army id
        Observation afterWest = eng.Observe("seat-west");
        List<EventView> westEvts = DemoActionDescriber.NewEventsSince(beforeWest, afterWest);
        string foreignConseq = DemoActionDescriber.BuildConsequences(
            null, false, false, true, true, true, null, "seat-west",
            null, null, westEvts, null, false, id => id, id => id, id => id);
        Check(!foreignConseq.Contains("army-seat-east-1") && !foreignConseq.Contains("2000"),
            $"[DEMO-CLARITY-FIX] F4 distant opponent observation does not leak formed army id or garrison counts (got '{foreignConseq}')");
    }

    private static void TestF5NotesLabelHonestPromptLinkAndNoOverclaim()
    {
        var unlinked = new List<DemoNoteEntry>
        {
            new DemoNoteEntry { Season = 3, RequestIndex = 2, TotalRequestsIndex = 12, SeatId = "seat-han", FactionName = "Han", Text = "Watch river", IsValid = true, IsLatestForSeat = true, LinkedToNextPrompt = false }
        };
        string unlinkedOut = DemoInspectionExtractor.FormatNotesList(unlinked, "Han", true, false, "seat-han");
        Check(unlinkedOut.Contains("LATEST SAVED NOTE (retained)")
              && !unlinkedOut.Contains("ACTIVE IN SUBSEQUENT PROMPTS")
              && unlinkedOut.Contains("delivery to subsequent prompt not established"),
            $"[DEMO-CLARITY-FIX] F5 unlinked latest note does not over-claim prompt inclusion (got '{unlinkedOut}')");

        var trimmed = new List<DemoNoteEntry>
        {
            new DemoNoteEntry { Season = 3, RequestIndex = 2, TotalRequestsIndex = 12, SeatId = "seat-han", FactionName = "Han", Text = "Watch river", IsValid = true, IsLatestForSeat = true, TrimmedByPromptAssembly = true, NextPromptRequestNumber = 13 }
        };
        string trimmedOut = DemoInspectionExtractor.FormatNotesList(trimmed, "Han", true, false, "seat-han");
        Check(trimmedOut.Contains("LATEST SAVED NOTE (retained)")
              && trimmedOut.Contains("dropped by assembly trim on request #13")
              && !trimmedOut.Contains("ACTIVE IN SUBSEQUENT PROMPTS"),
            $"[DEMO-CLARITY-FIX] F5 trimmed latest note reports assembly trim without contradicting active label (got '{trimmedOut}')");
    }

    private static void TestF6ForeignCityTrainingOmitsViewerCap()
    {
        Check(DemoInspectionFormatter.FormatCityTrainingMetric(true, 2, 4) == "2/4"
              && DemoInspectionFormatter.FormatCityTrainingMetric(false, 2, 4) == "2",
            "[DEMO-CLARITY-FIX] F6 foreign city training omits viewer cap while own city shows training/cap");
    }
}
