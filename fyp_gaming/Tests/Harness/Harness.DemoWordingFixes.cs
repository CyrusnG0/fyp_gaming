using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using LuanShi.Engine;

internal static partial class Harness
{
    private static void RunDemoWordingFixChecks()
    {
        TestInquiryAndInvalidReplyDistinctionAndModelLabel();
        TestNeutralOccupationVsSiegeAndFallbackNeutralWording();
        TestCityCaptureActionLinkageAndMissingEvidenceRegressions();
        TestHistoricalRunWordingAndOutcomePreservation();
    }

    private static void TestInquiryAndInvalidReplyDistinctionAndModelLabel()
    {
        string root = Path.Combine(Path.GetTempPath(), "luanshi-wording-inq-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var eng = BuildPaidShapeEngine(12345, "wording-inq");
            string cfgPath = Path.Combine(root, "cfg.json");
            File.WriteAllText(cfgPath,
                "{\"provider\":\"fake\",\"enable_deliberation\":true,\"enable_manual_lookup\":true,\"max_inquiries_per_turn\":2,\"max_inquiries_per_session\":6,\"max_requests_per_turn\":8,\"max_actions_per_turn\":2,\"max_invalid_per_turn\":4,\"max_total_requests\":12,\"max_prompt_chars\":80000}");
            LlmConfig cfg = LlmConfig.LoadFromFile(cfgPath);
            var fake = new FakeLlmTransport();
            // Wei S1: inquiry -> invalid raw text -> empty response -> valid tax -> end_turn
            fake.EnqueueSuccess("{\"tool\":\"manual_lookup\",\"topic\":\"recruit\"}");
            fake.EnqueueSuccess("I will seize the neutral town immediately!");
            fake.EnqueueSuccess("   ", 0, 10, 5);
            fake.EnqueueSuccess("{\"type\":\"levy_tax\",\"target_id\":\"city-wei\",\"summary\":\"Collect tax\",\"reason\":\"Fund troops\"}");
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"Wei done\"}");
            // Shu S1: provider failure -> end_turn
            fake.EnqueueError(LlmErrorKind.Network, "timeout");
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"Shu done\"}");

            var rec = new LlmRunRecorder(root);
            var runner = new LlmTurnRunner(fake, cfg, rec);
            var spec = new SpectatorSession(eng, runner, 1, 12345, rec);
            rec.WriteReplayBootstrap(eng, 12345, cfg, "wording-test", "spectator", 1);
            spec.Start();
            while (spec.State == SpectatorState.Running) { spec.Tick(); Thread.Sleep(1); }
            SpectatorSummary.Write(root, spec, cfg, fake, runner);

            ReplayLoader.TryResolveRunFiles(runner.RunId, root, out string rs, out string rj, out string re, out string rb, out _);
            ReplayBundle bundle = ReplayLoader.Load(rs, rj, re, runner.RunId, rb);
            var replay = new ReplaySession(bundle);

            // Step 0 queued: read-only inquiry must NOT appear as "Action: ..." or Outcome unrecorded
            string snapInq = replay.GetDisplayedSummarySnapshot();
            string upNextInq = ReplaySession.FormatRequestOutcomeLabel(replay.NextQueuedRecord, null);
            Check(snapInq.Contains("Inquiry: Read-only inquiry (not an order):") && !snapInq.Contains("Action: {")
                  && upNextInq.Contains("Recorded: read-only inquiry answered"),
                $"[DEMO-WORDING] queued inquiry uses Inquiry prefix and honest Evidence outcome (snap='{snapInq}', out='{upNextInq}')");
            replay.StepRequest();

            // Step 1 queued: invalid reply must NOT pass raw model text off as an action
            string snapInv = replay.GetDisplayedSummarySnapshot();
            string upNextInv = ReplaySession.FormatRequestOutcomeLabel(replay.NextQueuedRecord, null);
            Check(snapInv.Contains("Reply (not executed): Invalid model reply (not an order;")
                  && !snapInv.Contains("Action: I will seize")
                  && upNextInv.Contains("invalid model reply"),
                $"[DEMO-WORDING] queued invalid reply is labelled not executed instead of Action (snap='{snapInv}', out='{upNextInv}')");
            replay.StepRequest();
            var invEvt = replay.LastAppliedFeedEvent;
            Check(invEvt != null && !invEvt.ResultOk
                  && invEvt.PlainActionOrSummary().Contains("Invalid model reply (not an order"),
                $"[DEMO-WORDING] replayed invalid feed entry distinguishes invalid reply from order (plain='{invEvt?.PlainActionOrSummary()}')");

            // Step 2 queued: empty response
            string snapEmpty = replay.GetDisplayedSummarySnapshot();
            string upNextEmpty = ReplaySession.FormatRequestOutcomeLabel(replay.NextQueuedRecord, null);
            Check(snapEmpty.Contains("Reply (not executed):") && !snapEmpty.Contains("Action: ")
                  && upNextEmpty == "Recorded: empty model response",
                $"[DEMO-WORDING] queued empty reply is distinguished from Action (snap='{snapEmpty}', out='{upNextEmpty}')");
            replay.StepRequest();

            // Step 3 queued: real levy_tax order keeps "Action:" prefix and model-authored explanation labels
            string snapTax = replay.GetDisplayedSummarySnapshot();
            Check(snapTax.Contains("Action: {\"type\":\"levy_tax\""),
                $"[DEMO-WORDING] real order still uses Action prefix (snap='{snapTax}')");
            replay.StepRequest();
            var taxEvt = replay.LastAppliedFeedEvent;
            Check(taxEvt != null && taxEvt.ResultOk && taxEvt.HasRecordedExplanation
                  && taxEvt.StatementText().Contains("model statement:")
                  && DemoDisclosurePolicy.ExplanationLabel == "Model's explanation"
                  && DemoDisclosurePolicy.ExplanationDisclaimer.Contains("Model-authored statement")
                  && taxEvt.ConsequenceForPerspective("seat-1") == DemoDisclosurePolicy.HiddenOpponentConsequence,
                "[DEMO-WORDING] accepted order preserves model-authored statement label and seat privacy");

            // Finish and inspect Shu provider failure + replay parity counters
            replay.StepRequest(); // Wei end_turn
            string snapProv = replay.GetDisplayedSummarySnapshot();
            string upNextProv = ReplaySession.FormatRequestOutcomeLabel(replay.NextQueuedRecord, null);
            Check(snapProv.Contains("Reply (not executed): Provider failure (Network)")
                  && upNextProv == "Recorded: provider failure (Network)",
                $"[DEMO-WORDING] provider failure is labelled Reply (not executed) (snap='{snapProv}', out='{upNextProv}')");

            replay.RunToCompletion();
            Check(replay.ActionOutcomeMismatches == 0
                  && replay.AcceptedActionsReplayed == 1
                  && replay.InvalidResponsesReplayed == 2
                  && replay.ProviderFailuresReplayed == 1
                  && replay.EngineRejectionsReplayed == 0
                  && replay.VoluntaryEndTurnsReplayed == 1,
                $"[DEMO-WORDING] synthetic inquiry/invalid/empty/provider/action counts replay with zero mismatches (acc={replay.AcceptedActionsReplayed}, inv={replay.InvalidResponsesReplayed}, prov={replay.ProviderFailuresReplayed}, rej={replay.EngineRejectionsReplayed}, end={replay.VoluntaryEndTurnsReplayed})");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestNeutralOccupationVsSiegeAndFallbackNeutralWording()
    {
        var eng = new GameEngine(707, "wording-capture", BalanceProfile.FoodEasy);
        eng.State.Map = ReplaySession.BuildDefaultStaggeredHexMap(26, 17);
        eng.State.Factions.Add(new FactionState { SeatId = "seat-0", Name = "Wei", Controller = ControllerType.Llm, Prestige = 50 });
        eng.State.Factions.Add(new FactionState { SeatId = "seat-1", Name = "Shu", Controller = ControllerType.Llm, Prestige = 50 });
        eng.State.Factions.Add(new FactionState { SeatId = "seat-2", Name = "Wu", Controller = ControllerType.Llm, Prestige = 50 });

        var weiCity = new CityState { Id = "city-wei", Name = "Luoyang", OwnerSeatId = "seat-0", X = 3, Z = 8, Population = 9000, Food = 2000, Gold = 800, Garrison = 500, Morale = 80 };
        var neutralCity = new CityState { Id = "city-neutral", Name = "Wancheng", OwnerSeatId = null, X = 13, Z = 8, Population = 3000, Food = 400, Gold = 200, Garrison = 300, Morale = 70 };
        var wuCity = new CityState { Id = "city-wu", Name = "Jianye", OwnerSeatId = "seat-2", X = 22, Z = 8, Population = 6000, Food = 2000, Gold = 800, Garrison = 150, Defense = 0, Morale = 80 };
        eng.State.Cities.Add(weiCity);
        eng.State.Cities.Add(neutralCity);
        eng.State.Cities.Add(wuCity);

        eng.State.Armies.Add(new ArmyState { Id = "army-shu-march", Name = "Shu Vanguard", OwnerSeatId = "seat-1", X = 14, Z = 8, Troops = 2000, Morale = 80 });
        eng.State.Armies.Add(new ArmyState { Id = "army-shu-siege", Name = "Shu Assault", OwnerSeatId = "seat-1", X = 21, Z = 8, Troops = 4000, Morale = 90 });
        eng.BeginSeason();

        // 1. Neutral-city occupation via march (zero battle_siege event)
        Observation shuBeforeMarch = eng.Observe("seat-1");
        Observation weiBeforeMarch = eng.Observe("seat-0");
        int tShu = eng.BeginSeatTurn("seat-1");
        var marchCmd = new ActionCommand { Type = ActionType.March, TargetId = "army-shu-march", ParamA = 13, ParamB = 8 };
        ValidationResult marchRes = eng.SubmitAs("seat-1", tShu, ControllerType.Llm, marchCmd);
        Check(marchRes.Ok, "[DEMO-WORDING] march onto neutral Wancheng accepted");

        Observation shuAfterMarch = eng.Observe("seat-1");
        Observation weiAfterMarch = eng.Observe("seat-0");
        List<EventView> shuMarchEvents = DemoActionDescriber.NewEventsSince(shuBeforeMarch, shuAfterMarch);
        List<EventView> weiMarchEvents = DemoActionDescriber.NewEventsSince(weiBeforeMarch, weiAfterMarch);

        string shuMarchConseq = DemoActionDescriber.BuildConsequences(
            marchCmd, false, false, true, true, true, null, "seat-1",
            shuBeforeMarch, shuAfterMarch, shuMarchEvents, shuMarchEvents, true,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => eng.State.FindCity(id)?.Name ?? id,
            id => eng.State.FindArmy(id)?.Name ?? id);
        Check(shuMarchConseq.Contains("Neutral city occupied (march, no siege): Wancheng")
              && !shuMarchConseq.Contains("Siege"),
            $"[DEMO-WORDING] march onto neutral city distinguishes occupation from siege (got '{shuMarchConseq}')");

        // Foreign seat outside fog gets only city_captured {city_id}: must keep privacy and neutral wording
        string weiMarchConseq = DemoActionDescriber.BuildConsequences(
            null, false, false, true, true, true, null, "seat-0",
            null, null, weiMarchEvents, null, false,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => DemoActionDescriber.SeatCityName(weiAfterMarch, id),
            id => DemoActionDescriber.SeatArmyName(weiAfterMarch, id));
        Check(weiMarchConseq == "City control changed: distant city",
            $"[DEMO-WORDING] foreign seat without siege or neutral evidence uses neutral fog-safe wording (got '{weiMarchConseq}')");

        // City inspection panel from observation alone (no command history): must not invent siege or neutral status
        string wanchengInspect = DemoInspectionFormatter.BuildCityRecentChanges(
            shuAfterMarch.FindCity("city-neutral"), shuAfterMarch, "seat-1", id => eng.State.FindFaction(id)?.Name ?? id);
        Check(wanchengInspect.Contains("Control taken by Shu") && !wanchengInspect.Contains("Siege"),
            $"[DEMO-WORDING] city inspection without battle_siege uses neutral wording (got '{wanchengInspect}')");

        // 2. Hostile siege capture via attack_city (emits both battle_siege and city_captured)
        Observation shuBeforeSiege = shuAfterMarch;
        Observation weiBeforeSiege = weiAfterMarch;
        var siegeCmd = new ActionCommand { Type = ActionType.AttackCity, TargetId = "army-shu-siege", ParamA = 22, ParamB = 8 };
        ValidationResult siegeRes = eng.SubmitAs("seat-1", tShu, ControllerType.Llm, siegeCmd);
        eng.EndSeatTurn(tShu);
        Check(siegeRes.Ok, "[DEMO-WORDING] attack_city siege capture accepted");

        Observation shuAfterSiege = eng.Observe("seat-1");
        Observation weiAfterSiege = eng.Observe("seat-0");
        List<EventView> shuSiegeEvents = DemoActionDescriber.NewEventsSince(shuBeforeSiege, shuAfterSiege);
        List<EventView> weiSiegeEvents = DemoActionDescriber.NewEventsSince(weiBeforeSiege, weiAfterSiege);

        string shuSiegeConseq = DemoActionDescriber.BuildConsequences(
            siegeCmd, false, false, true, true, true, null, "seat-1",
            shuBeforeSiege, shuAfterSiege, shuSiegeEvents, shuSiegeEvents, true,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => eng.State.FindCity(id)?.Name ?? id,
            id => eng.State.FindArmy(id)?.Name ?? id);
        Check(shuSiegeConseq.Contains("Siege at Jianye") && shuSiegeConseq.Contains("City captured after siege: Jianye"),
            $"[DEMO-WORDING] real attack_city capture distinguishes siege outcome (got '{shuSiegeConseq}')");

        string weiSiegeConseq = DemoActionDescriber.BuildConsequences(
            null, false, false, true, true, true, null, "seat-0",
            null, null, weiSiegeEvents, null, false,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => DemoActionDescriber.SeatCityName(weiAfterSiege, id),
            id => DemoActionDescriber.SeatArmyName(weiAfterSiege, id));
        Check(weiSiegeConseq.Contains("troop counts hidden by fog")
              && weiSiegeConseq.Contains("City captured after siege: distant city"),
            $"[DEMO-WORDING] foreign seat preserves fog privacy while recognizing public battle_siege (got '{weiSiegeConseq}')");

        string jianyeInspect = DemoInspectionFormatter.BuildCityRecentChanges(
            shuAfterSiege.FindCity("city-wu"), shuAfterSiege, "seat-1", id => eng.State.FindFaction(id)?.Name ?? id);
        Check(jianyeInspect.Contains("Siege City captured") && jianyeInspect.Contains("Captured after siege by Shu"),
            $"[DEMO-WORDING] besieged city inspection records both battle_siege and post-siege capture (got '{jianyeInspect}')");
    }

    private static void TestHistoricalRunWordingAndOutcomePreservation()
    {
        string envRuns = Environment.GetEnvironmentVariable(ReplayCatalog.RunsEnvVar);
        if (string.IsNullOrEmpty(envRuns)) return;

        // Real treaty run: #47 inquiry, #48 empty reply, zero mismatches preserved
        ReplayOpenResult treatyOpen = ReplayCatalog.Open(ReplayCatalog.TreatyAttackRunId, new[] { envRuns }, null);
        if (treatyOpen.Ok && treatyOpen.Bundle?.Requests != null && treatyOpen.Bundle.Requests.Count >= 48)
        {
            var r47 = treatyOpen.Bundle.Requests[46];
            var r48 = treatyOpen.Bundle.Requests[47];
            Check(ReplaySession.DescribeRequestAction(r47).StartsWith("Read-only inquiry (not an order):", StringComparison.Ordinal)
                  && ReplaySession.FormatRequestOutcomeLabel(r47, null).StartsWith("Recorded: read-only inquiry answered", StringComparison.Ordinal)
                  && ReplaySession.FormatRequestOutcomeLabel(r48, null) == "Recorded: empty model response",
                "[DEMO-WORDING] real treaty run #47/#48 evidence labels distinguish inquiry and empty response");
            treatyOpen.Session.RunToCompletion();
            Check(treatyOpen.Session.ActionOutcomeMismatches == 0 && treatyOpen.Session.AcceptedActionsReplayed > 0,
                "[DEMO-WORDING] real treaty run replay outcomes preserved (0 action mismatches)");
        }

        // Real capture run: #16 march onto neutral city-neutral (Wancheng)
        ReplayOpenResult capOpen = ReplayCatalog.Open("run-20261117050620701-0270f853", new[] { envRuns }, null);
        if (capOpen.Ok && capOpen.Bundle?.Requests != null && capOpen.Bundle.Requests.Count >= 16)
        {
            var capReplay = capOpen.Session;
            capReplay.PauseOnDivergence = false;
            for (int i = 0; i < 16; i++) capReplay.StepRequest();
            var evt16 = capReplay.LastAppliedFeedEvent;
            Check(evt16 != null
                  && evt16.TotalRequestsIndex == 16
                  && evt16.ConsequenceForPerspective("seat-1").Contains("Neutral city occupied (march, no siege): Wancheng")
                  && evt16.ConsequenceForPerspective("seat-0") == "City control changed: distant city",
                $"[DEMO-WORDING] real capture run #16 distinguishes Shu neutral occupation while Wei keeps fog-safe neutral wording (shu='{evt16?.ConsequenceForPerspective("seat-1")}', wei='{evt16?.ConsequenceForPerspective("seat-0")}', weiObsLast='{(capReplay.Engine.Observe("seat-0").Events.Count > 0 ? capReplay.Engine.Observe("seat-0").Events[capReplay.Engine.Observe("seat-0").Events.Count - 1].EventType : "none")}')");
            capReplay.RunToCompletion();
            Check(capReplay.ActionOutcomeMismatches == 0,
                "[DEMO-WORDING] real capture run replay outcomes preserved (0 action mismatches)");
        }
    }
}
