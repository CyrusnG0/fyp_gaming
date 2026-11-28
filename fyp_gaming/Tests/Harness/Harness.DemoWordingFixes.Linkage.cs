using System.Collections.Generic;
using LuanShi.Engine;

internal static partial class Harness
{
    private static void TestCityCaptureActionLinkageAndMissingEvidenceRegressions()
    {
        var eng = new GameEngine(808, "wording-linkage", BalanceProfile.FoodEasy);
        eng.State.Map = ReplaySession.BuildDefaultStaggeredHexMap(26, 17);
        eng.State.Factions.Add(new FactionState { SeatId = "seat-0", Name = "Wei", Controller = ControllerType.Llm, Prestige = 50 });
        eng.State.Factions.Add(new FactionState { SeatId = "seat-1", Name = "Shu", Controller = ControllerType.Llm, Prestige = 50 });
        eng.State.Factions.Add(new FactionState { SeatId = "seat-2", Name = "Wu", Controller = ControllerType.Llm, Prestige = 50 });
        eng.State.Cities.Add(new CityState { Id = "city-wei", Name = "Luoyang", OwnerSeatId = "seat-0", X = 3, Z = 8, Population = 9000, Food = 2000, Gold = 800, Garrison = 500, Morale = 80 });
        eng.State.Cities.Add(new CityState { Id = "city-neutral", Name = "Wancheng", OwnerSeatId = null, X = 13, Z = 8, Population = 3000, Food = 400, Gold = 200, Garrison = 300, Morale = 70 });
        eng.State.Cities.Add(new CityState { Id = "city-wu", Name = "Jianye", OwnerSeatId = "seat-2", X = 22, Z = 8, Population = 6000, Food = 2000, Gold = 800, Garrison = 150, Defense = 0, Morale = 80 });
        eng.State.Armies.Add(new ArmyState { Id = "army-shu-march", Name = "Shu Vanguard", OwnerSeatId = "seat-1", X = 14, Z = 8, Troops = 2000, Morale = 80 });
        eng.State.Armies.Add(new ArmyState { Id = "army-shu-siege", Name = "Shu Assault", OwnerSeatId = "seat-1", X = 21, Z = 8, Troops = 4000, Morale = 90 });
        eng.BeginSeason();

        Observation shuBeforeMarch = eng.Observe("seat-1");
        int tShu = eng.BeginSeatTurn("seat-1");
        var marchCmd = new ActionCommand { Type = ActionType.March, TargetId = "army-shu-march", ParamA = 13, ParamB = 8 };
        ValidationResult marchRes = eng.SubmitAs("seat-1", tShu, ControllerType.Llm, marchCmd);
        Check(marchRes.Ok, "[DEMO-WORDING] linkage setup march accepted");
        Observation shuAfterMarch = eng.Observe("seat-1");
        List<EventView> shuMarchEvents = DemoActionDescriber.NewEventsSince(shuBeforeMarch, shuAfterMarch);

        // 1. Missing command: prior neutral state alone (or even march events without cmd) must not infer "march, no siege".
        EventView capOnly = null;
        for (int i = 0; i < shuMarchEvents.Count; i++)
            if (shuMarchEvents[i].EventType == "city_captured") { capOnly = shuMarchEvents[i]; break; }
        Check(capOnly != null && !string.IsNullOrEmpty(capOnly.SourceActionId),
            "[DEMO-WORDING] real march capture event carries non-empty SourceActionId");

        string noCmdPriorNeutralOnly = DemoActionDescriber.BuildConsequences(
            null, false, false, true, true, true, null, "seat-1",
            shuBeforeMarch, shuAfterMarch, new[] { capOnly }, null, false,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => eng.State.FindCity(id)?.Name ?? id,
            id => eng.State.FindArmy(id)?.Name ?? id);
        Check(noCmdPriorNeutralOnly == "City control changed: Wancheng",
            $"[DEMO-WORDING] absent cmd with prior neutral state uses neutral wording (got '{noCmdPriorNeutralOnly}')");

        string noCmdWithMoveEvents = DemoActionDescriber.BuildConsequences(
            null, false, false, true, true, true, null, "seat-1",
            shuBeforeMarch, shuAfterMarch, shuMarchEvents, null, false,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => eng.State.FindCity(id)?.Name ?? id,
            id => eng.State.FindArmy(id)?.Name ?? id);
        Check(noCmdWithMoveEvents.Contains("City control changed: Wancheng")
              && !noCmdWithMoveEvents.Contains("march, no siege"),
            $"[DEMO-WORDING] absent cmd never infers march wording (got '{noCmdWithMoveEvents}')");

        // Missing beforeObs or mismatched ActionId on March cmd must also stay neutral.
        var mismatchedMarchCmd = new ActionCommand
        {
            ActionId = "a-different",
            Type = ActionType.March,
            TargetId = marchCmd.TargetId,
            ParamA = marchCmd.ParamA,
            ParamB = marchCmd.ParamB
        };
        string mismatchedCmdConseq = DemoActionDescriber.BuildConsequences(
            mismatchedMarchCmd, false, false, true, true, true, null, "seat-1",
            shuBeforeMarch, shuAfterMarch, new[] { capOnly }, null, false,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => eng.State.FindCity(id)?.Name ?? id,
            id => eng.State.FindArmy(id)?.Name ?? id);
        Check(mismatchedCmdConseq.Contains("City control changed: Wancheng")
              && !mismatchedCmdConseq.Contains("march, no siege"),
            $"[DEMO-WORDING] mismatched ActionId on March cmd stays neutral (got '{mismatchedCmdConseq}')");

        string noBeforeObsConseq = DemoActionDescriber.BuildConsequences(
            marchCmd, false, false, true, true, true, null, "seat-1",
            null, shuAfterMarch, new[] { capOnly }, null, false,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => eng.State.FindCity(id)?.Name ?? id,
            id => eng.State.FindArmy(id)?.Name ?? id);
        Check(noBeforeObsConseq == "City control changed: Wancheng",
            $"[DEMO-WORDING] March cmd without beforeObs cannot confirm prior neutral state (got '{noBeforeObsConseq}')");

        // 2. Real siege capture in Season 1, followed by a separate un-sieged capture of the SAME city in Season 1.
        var siegeCmd = new ActionCommand { Type = ActionType.AttackCity, TargetId = "army-shu-siege", ParamA = 22, ParamB = 8 };
        ValidationResult siegeRes = eng.SubmitAs("seat-1", tShu, ControllerType.Llm, siegeCmd);
        Check(siegeRes.Ok, "[DEMO-WORDING] linkage setup attack_city accepted");
        eng.EndSeatTurn(tShu);

        // Emit a second city_captured for Jianye in Season 1 from a separate action (no battle_siege for it).
        eng.RestoreInitialEvent(eng.State.GameId, eng.State.Season, "player_orders", "seat-0",
            ControllerType.Llm, "city_captured", "public",
            new Dictionary<string, string> { { "city_id", "city-wu" } }, "a-later-same-season");
        Observation shuCumObs = eng.Observe("seat-1");
        Observation weiCumObs = eng.Observe("seat-0");

        EventView firstSiegeCap = null, laterCap = null, firstSiegeEv = null;
        for (int i = 0; i < shuCumObs.Events.Count; i++)
        {
            EventView e = shuCumObs.Events[i];
            if (e.EventType == "battle_siege" && e.Payload.TryGetValue("city_id", out string bcid) && bcid == "city-wu")
                firstSiegeEv = e;
            if (e.EventType == "city_captured" && e.Payload.TryGetValue("city_id", out string ccid) && ccid == "city-wu")
            {
                if (e.SourceActionId == "a-later-same-season") laterCap = e;
                else firstSiegeCap = e;
            }
        }
        Check(firstSiegeEv != null && firstSiegeCap != null && laterCap != null,
            "[DEMO-WORDING] cumulative obs contains Season 1 siege capture and later separate capture of Jianye");
        Check(DemoActionDescriber.HasMatchingSiegeCapture(shuCumObs.Events, firstSiegeCap)
              && !DemoActionDescriber.HasMatchingSiegeCapture(shuCumObs.Events, laterCap),
            "[DEMO-WORDING] cumulative obs links only the matching SourceActionId siege capture, not a later capture in the same season");

        string cumCityInspect = DemoInspectionFormatter.BuildCityRecentChanges(
            shuCumObs.FindCity("city-wu"), shuCumObs, "seat-1", id => eng.State.FindFaction(id)?.Name ?? id);
        Check(cumCityInspect.Contains("S1: Control taken by Wei") && cumCityInspect.Contains("S1: Captured after siege by Shu"),
            $"[DEMO-WORDING] cumulative city inspection distinguishes same-season siege capture from separate control change (got '{cumCityInspect}')");

        // Foreign seat outside fog preserves privacy across separate actions in cumulative step check.
        string weiLaterConseq = DemoActionDescriber.BuildConsequences(
            null, false, false, true, true, true, null, "seat-0",
            null, null, weiCumObs.Events, null, false,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => DemoActionDescriber.SeatCityName(weiCumObs, id),
            id => DemoActionDescriber.SeatArmyName(weiCumObs, id));
        Check(weiLaterConseq.Contains("City captured after siege: distant city")
              && weiLaterConseq.Contains("City control changed: distant city"),
            $"[DEMO-WORDING] foreign seat cumulative events distinguish linked siege capture from separate control change without leaking fog (got '{weiLaterConseq}')");

        // 3. Missing SourceActionId on battle_siege / city_captured / March command -> neutral wording everywhere.
        eng.RestoreInitialEvent(eng.State.GameId, eng.State.Season, "player_orders", "seat-1",
            ControllerType.Llm, "battle_siege", "public",
            new Dictionary<string, string> { { "city_id", "city-wei" }, { "outcome", "captured" } }, null);
        eng.RestoreInitialEvent(eng.State.GameId, eng.State.Season, "player_orders", "seat-1",
            ControllerType.Llm, "city_captured", "public",
            new Dictionary<string, string> { { "city_id", "city-wei" } }, "");
        Observation weiAfterNoIds = eng.Observe("seat-0");
        List<EventView> noIdEvents = DemoActionDescriber.NewEventsSince(weiCumObs, weiAfterNoIds);

        string missingIdsConseq = DemoActionDescriber.BuildConsequences(
            null, false, false, true, true, true, null, "seat-0",
            null, null, noIdEvents, null, false,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => DemoActionDescriber.SeatCityName(weiAfterNoIds, id),
            id => DemoActionDescriber.SeatArmyName(weiAfterNoIds, id));
        Check(missingIdsConseq.Contains("City control changed: Luoyang")
              && !missingIdsConseq.Contains("City captured after siege"),
            $"[DEMO-WORDING] missing SourceActionId leaves city_captured neutral instead of guessing siege (got '{missingIdsConseq}')");

        string noIdCityInspect = DemoInspectionFormatter.BuildCityRecentChanges(
            weiAfterNoIds.FindCity("city-wei"), weiAfterNoIds, "seat-0", id => eng.State.FindFaction(id)?.Name ?? id);
        Check(noIdCityInspect.Contains("S1: Control taken by Shu")
              && !noIdCityInspect.Contains("Captured after siege"),
            $"[DEMO-WORDING] city inspection with missing SourceActionId does not guess siege (got '{noIdCityInspect}')");

        var noIdMarchCmd = new ActionCommand { ActionId = null, Type = ActionType.March, TargetId = "army-shu-march", ParamA = 13, ParamB = 8 };
        string noIdMarchConseq = DemoActionDescriber.BuildConsequences(
            noIdMarchCmd, false, false, true, true, true, null, "seat-1",
            shuBeforeMarch, shuAfterMarch, new[] { capOnly }, null, false,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => eng.State.FindCity(id)?.Name ?? id,
            id => eng.State.FindArmy(id)?.Name ?? id);
        Check(noIdMarchConseq == "City control changed: Wancheng"
              && !noIdMarchConseq.Contains("march, no siege"),
            $"[DEMO-WORDING] March cmd with missing ActionId stays neutral (got '{noIdMarchConseq}')");

        EventView noIdCapOnly = noIdEvents[noIdEvents.Count - 1];
        var validWeiMarchCmd = new ActionCommand { ActionId = "a-valid", Type = ActionType.March, TargetId = "army-shu-march", ParamA = 3, ParamB = 8 };
        string noIdCapConseq = DemoActionDescriber.BuildConsequences(
            validWeiMarchCmd, false, false, true, true, true, null, "seat-1",
            shuBeforeMarch, shuAfterMarch, new[] { noIdCapOnly }, null, false,
            id => eng.State.FindFaction(id)?.Name ?? id,
            id => eng.State.FindCity(id)?.Name ?? id,
            id => eng.State.FindArmy(id)?.Name ?? id);
        Check(noIdCapConseq.Contains("City control changed:") && !noIdCapConseq.Contains("march, no siege"),
            $"[DEMO-WORDING] city_captured with missing SourceActionId stays neutral (got '{noIdCapConseq}')");
    }
}
