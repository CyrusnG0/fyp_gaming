using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using LuanShi.Engine;

internal static partial class Harness
{
    private static void RunReplaySiegeFixes()
    {
        Section("[RSF] siege rule wording, prompt versions, zero-garrison sieges, treaty ratification, offer text, privacy");

        TestDispatchedSiegeWordingAndPromptVersions();
        TestSiegeZeroGarrisonWithAndWithoutDefendingArmy();
        TestTreatyRatificationNamesAndOfferTextReplay();
    }

    private static void TestDispatchedSiegeWordingAndPromptVersions()
    {
        Check(PromptBuilder.ActionReferenceVersionSuffix == "+actions-2"
              && PromptBuilder.LegacyActionReferenceVersionSuffix == "+actions-1",
            "[RSF] action reference identity bumped to +actions-2 while keeping +actions-1 legacy constant");

        LlmConfig cfg = LlmConfig.RichDeliberation();
        cfg.MaxPromptChars = 80000;
        cfg.EnableAttack = true;
        cfg.EnableResearch = true;
        cfg.EnableDiplomacy = true;
        cfg.EnableGarrisonConversion = true;
        cfg.EnableUnitTypes = true;
        cfg.EnableActionReference = true;
        cfg.RequireVisibleMarchRoutes = true;
        cfg.SpatialContext = new SpatialContextOptions { Level = SpatialDetailLevel.Rich, ProviderCharLimit = 40000 };

        GameEngine eng = ScenarioEngine(CompactScenario.CompactContact, BalanceProfile.Standard);
        var fake = new FakeLlmTransport();
        fake.EnqueueSuccess("{\"type\":\"end_turn\"}", inputTokens: 100, outputTokens: 10);
        fake.EnqueueSuccess("{\"type\":\"end_turn\"}", inputTokens: 100, outputTokens: 10);
        var runner = new LlmTurnRunner(fake, cfg, null, null, new MemoryLlmStrategicNoteStore());
        var session = new SpectatorSession(eng, runner, 1, 12345);
        session.Start();
        SpectatorDrain(session);

        LlmRequest req = fake.Requests.Count > 0 ? fake.Requests[0] : null;
        Check(req != null && req.System.Contains("if a defending field army stands on the city tile, it joins the city garrison before the siege resolves")
              && req.System.Contains("If the garrison is 0 after that merge and combat, the city is captured")
              && !req.System.Contains("Garrison 0 captures the city"),
            "[RSF] dispatched action reference states defending-army pre-siege merge and qualified zero-garrison capture");
        Check(req != null && !req.System.Contains("you should attack") && !req.System.Contains("best to attack"),
            "[RSF] siege rule wording remains purely factual without strategic advice");
        Check(req != null && req.User.Contains("Prompt version: ")
              && (runner.LastPromptVersion ?? "").Contains("+actions-2")
              && req.User.Contains("Prompt version: " + runner.LastPromptVersion),
            "[RSF] dispatched prompt carries +actions-2 and matches runner.LastPromptVersion");

        // Verify both +actions-2 and historical +actions-1 across stacked prompt version detectors
        string stackedV2 = PromptBuilder.RichResearchPromptVersion
            + "+spatial+diplomacy-2+actions-2+assault-text-1+unit-types-2+garrison-conversion-2+four-frontiers-2";
        string stackedV1 = PromptBuilder.RichResearchPromptVersion
            + "+spatial+diplomacy-2+actions-1+assault-text-1+unit-types-2+garrison-conversion-2+four-frontiers-2";
        string historicalAttack = PromptBuilder.LegacyAttackPromptVersion
            + "+spatial+diplomacy+actions-1+garrison-conversion-1";
        foreach (string v in new[] { stackedV2, stackedV1 })
        {
            Check(PromptBuilder.IsActionReferencePromptVersion(v)
                  && PromptBuilder.IsResearchPromptVersion(v)
                  && PromptBuilder.IsDiplomacyPromptVersion(v)
                  && PromptBuilder.IsSpatialPromptVersion(v)
                  && PromptBuilder.IsUnitTypesPromptVersion(v)
                  && PromptBuilder.IsGarrisonConversionPromptVersion(v)
                  && PromptBuilder.HasNoAssaultRatioPromptVersion(v)
                  && PromptBuilder.HasCurrentFourFrontiersPromptVersion(v),
                "[RSF] all stacked feature detectors work for " + (v.Contains("+actions-2") ? "+actions-2" : "+actions-1"));
        }
        Check(PromptBuilder.IsActionReferencePromptVersion(historicalAttack)
              && PromptBuilder.IsAttackPromptVersion(historicalAttack)
              && PromptBuilder.HasLegacyAssaultRatioPromptVersion(historicalAttack)
              && !PromptBuilder.HasNoAssaultRatioPromptVersion(historicalAttack),
            "[RSF] legacy +actions-1 historical 3:1 attack identity remains intact");

        // Direct legacy ratification check vs engine-emitted keys
        var legacyEvt = new EventRecord
        {
            EventType = "treaty_ratified",
            Visibility = "public",
            Payload = new Dictionary<string, string>
            {
                { "faction_a", "seat-0" }, { "faction_b", "seat-1" },
                { "treaty_type", "truce" }, { "expiry_season", "9" }
            }
        }.ForSeat("seat-0");
        var engineEvt = new EventRecord
        {
            EventType = "treaty_ratified",
            Visibility = "public",
            Payload = new Dictionary<string, string>
            {
                { "from_seat_id", "seat-0" }, { "to_seat_id", "seat-1" },
                { "treaty_type", "truce" }, { "expiry_season", "9" }
            }
        }.ForSeat("seat-0");
        var missingEvt = new EventRecord
        {
            EventType = "treaty_ratified",
            Visibility = "public",
            Payload = new Dictionary<string, string>
            {
                { "treaty_type", "truce" }, { "expiry_season", "9" }
            }
        }.ForSeat("seat-0");
        Func<string, string> seatLbl = s => s == "seat-0" ? "Wei" : (s == "seat-1" ? "Shu" : s);
        string legStr = DemoActionDescriber.BuildRolloverConsequences(new[] { legacyEvt }, seatLbl, id => id);
        string engStr = DemoActionDescriber.BuildRolloverConsequences(new[] { engineEvt }, seatLbl, id => id);
        string misStr = DemoActionDescriber.BuildRolloverConsequences(new[] { missingEvt }, seatLbl, id => id);
        Check(legStr.Contains("Wei<->Shu") && engStr.Contains("Wei<->Shu") && misStr.Contains("unknown faction<->unknown faction"),
            "[RSF] treaty_ratified resolves both faction_a/faction_b and from_seat_id/to_seat_id and keeps unknown fallback");
    }

    private static void TestSiegeZeroGarrisonWithAndWithoutDefendingArmy()
    {
        // Case A: zero garrison WITHOUT defending field army -> immediate capture
        var noDefEng = BuildThreeSeatSiegeEngine(12345, defendingArmyTroops: 0);
        var tokA1 = noDefEng.BeginSeatTurn("seat-0");
        var resA = noDefEng.Submit(new ActionCommand
        {
            ActionId = "siege-empty", Type = ActionType.AttackCity, ActorSeatId = "seat-0",
            ControllerType = ControllerType.Human, TargetId = "army-wei-1", ParamA = 10, ParamB = 8
        });
        noDefEng.EndSeatTurn(tokA1);
        Check(resA.Ok && noDefEng.State.FindCity("city-target").OwnerSeatId == "seat-0"
              && noDefEng.Log.Records.Any(r => r.EventType == "battle_siege" && r.Payload["outcome"] == "captured" && r.Payload["rounds"] == "0")
              && !noDefEng.Log.Records.Any(r => r.EventType == "army_garrisoned"),
            "[RSF] zero garrison with no defending army captures cleanly in 0 rounds with no merge event");

        // Case B: zero garrison WITH defending field army on the city tile (recorded + replayed across 3 seats)
        string root = Path.Combine(Path.GetTempPath(), "luanshi-rsf-siege-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string cfgPath = Path.Combine(root, "cfg.json");
            File.WriteAllText(cfgPath,
                "{\"provider\":\"fake\",\"enable_attack\":true,\"enable_action_reference\":true,"
                + "\"visible_march_routes\":true,\"max_requests_per_turn\":4,\"max_actions_per_turn\":3,"
                + "\"max_total_requests\":12,\"max_output_tokens\":400,\"max_prompt_chars\":80000}");
            LlmConfig cfg = LlmConfig.LoadFromFile(cfgPath);
            var rec = new LlmRunRecorder(root);
            var eng = BuildThreeSeatSiegeEngine(12345, defendingArmyTroops: 1600);
            var replies = new[]
            {
                "{\"type\":\"attack_city\",\"target_id\":\"army-wei-1\",\"param_a\":10,\"param_b\":8,\"reason\":\"Assault zero-garrison city\"}",
                "{\"type\":\"end_turn\"}",
                "{\"type\":\"end_turn\"}",
                "{\"type\":\"end_turn\"}"
            };
            var transport = new PaidShapeTransport(replies);
            var runner = new LlmTurnRunner(transport, cfg, rec);
            var spec = new SpectatorSession(eng, runner, 1, 12345, rec);
            rec.WriteReplayBootstrap(eng, 12345, cfg, "test", "spectator", 1);
            string runId = runner.RunId;
            spec.Start();
            while (spec.State == SpectatorState.Running) { spec.Tick(); Thread.Sleep(1); }
            SpectatorSummary.Write(root, spec, cfg, transport, runner);

            Check(eng.State.FindCity("city-target").OwnerSeatId == "seat-1"
                  && eng.State.FindCity("city-target").Garrison > 0
                  && eng.State.FindArmy("army-shu-def") == null,
                "[RSF] zero garrison with 1600 defending army absorbs the army, holds the city, and leaves owner Shu");

            ReplayLoader.TryResolveRunFiles(runId, root, out string rs, out string rj, out string re, out string rb, out _);
            ReplayBundle bundle = ReplayLoader.Load(rs, rj, re, runId, rb);
            var replay = new ReplaySession(bundle) { PauseOnDivergence = false };
            replay.StepRequest(); // Step 1: Wei attack_city
            var evt = replay.LastAppliedFeedEvent;
            string actConseq = evt.ConsequenceForPerspective(null);
            string weiConseq = evt.ConsequenceForPerspective("seat-0"); // attacker (adjacent witness)
            string shuConseq = evt.ConsequenceForPerspective("seat-1"); // defender (owner)
            string wuConseq = evt.ConsequenceForPerspective("seat-2");  // distant non-witness 3rd seat

            Check(actConseq.Contains("Defending army Shu Guard") && actConseq.Contains("(+1600 infantry) joined Frontier garrison before siege")
                  && actConseq.Contains("Siege at Frontier: City held"),
                $"[RSF] Acting view shows defending army name + troops joining garrison before siege (got '{actConseq}')");
            Check(weiConseq.Contains("Defending army Shu Guard") && weiConseq.Contains("1600")
                  && shuConseq.Contains("Defending army Shu Guard") && shuConseq.Contains("1600"),
                $"[RSF] entitled witness (Wei) and owner (Shu) see defending army merge details");
            Check(wuConseq.Contains("Defending army joined garrison before siege (details hidden by fog)")
                  && wuConseq.Contains("troop counts hidden by fog")
                  && !wuConseq.Contains("1600") && !wuConseq.Contains("Shu Guard") && !wuConseq.Contains("army-shu-def"),
                $"[RSF] out-of-sight 3rd seat hides defending army id, name, and troop counts (got '{wuConseq}')");

            replay.RunToCompletion();
            Check(replay.ObservationHashMismatches == 0 && replay.ActionOutcomeMismatches == 0,
                "[RSF] zero-garrison defended siege replay finishes with 0 hash/action mismatches");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestTreatyRatificationNamesAndOfferTextReplay()
    {
        string root = Path.Combine(Path.GetTempPath(), "luanshi-rsf-dip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string cfgPath = Path.Combine(root, "cfg.json");
            File.WriteAllText(cfgPath,
                "{\"provider\":\"fake\",\"enable_attack\":true,\"enable_diplomacy\":true,"
                + "\"enable_action_reference\":true,\"visible_march_routes\":true,"
                + "\"max_requests_per_turn\":4,\"max_actions_per_turn\":2,"
                + "\"max_total_requests\":12,\"max_output_tokens\":400,\"max_prompt_chars\":80000}");
            LlmConfig cfg = LlmConfig.LoadFromFile(cfgPath);
            var rec = new LlmRunRecorder(root);
            var eng = BuildPaidShapeEngine(12345, "rsf-truce-offer");

            string offerOnly = "Both hosts are spent; let us hold a six-season truce.";
            string offerWithReason = "Hold the border for four seasons.";
            string reasonWithOffer = "Prevent a two-front push while reclaiming farmland.";
            string envoyMsg = "Greetings from Chengdu.";
            var replies = new[]
            {
                // S1 seat-0: propose truce with text ONLY (no reason field, as in real model output)
                "{\"type\":\"propose_treaty\",\"target_id\":\"seat-1\",\"args\":{\"treaty_type\":\"truce\",\"duration\":\"6\"},\"text\":\"" + offerOnly + "\"}",
                "{\"type\":\"end_turn\"}",
                // S1 seat-1: accept truce + send_message (no reason -> must NOT look like a treaty offer)
                "{\"type\":\"respond_treaty\",\"target_id\":\"seat-0\",\"args\":{\"response\":\"accept\"},\"reason\":\"Rebuild food stores\"}",
                "{\"type\":\"send_message\",\"target_id\":\"seat-0\",\"text\":\"" + envoyMsg + "\"}",
                // S2 seat-0: propose NAP with BOTH text and reason (reason must remain the primary explanation)
                "{\"type\":\"propose_treaty\",\"target_id\":\"seat-1\",\"args\":{\"treaty_type\":\"nap\",\"duration\":\"4\"},\"text\":\"" + offerWithReason + "\",\"reason\":\"" + reasonWithOffer + "\"}",
                "{\"type\":\"end_turn\"}",
                "{\"type\":\"end_turn\"}"
            };
            var transport = new PaidShapeTransport(replies);
            var runner = new LlmTurnRunner(transport, cfg, rec);
            var spec = new SpectatorSession(eng, runner, 2, 12345, rec);
            rec.WriteReplayBootstrap(eng, 12345, cfg, "test", "spectator", 2);
            string runId = runner.RunId;
            spec.Start();
            while (spec.State == SpectatorState.Running) { spec.Tick(); Thread.Sleep(1); }
            SpectatorSummary.Write(root, spec, cfg, transport, runner);

            ReplayLoader.TryResolveRunFiles(runId, root, out string rs, out string rj, out string re, out string rb, out _);
            ReplayBundle bundle = ReplayLoader.Load(rs, rj, re, runId, rb);
            var replay = new ReplaySession(bundle) { PauseOnDivergence = false };

            // Step 1: Wei proposes truce with text only and reason=null
            replay.StepRequest();
            var offerEvt = replay.LastAppliedFeedEvent;
            offerEvt.ResolveStatementDisplay(false, out string hdrOpen, out string bodyOpen, out bool isOfferOpen);
            offerEvt.ResolveStatementDisplay(true, out string hdrMask, out string bodyMask, out bool isOfferMask);
            Check(!offerEvt.HasRecordedExplanation && offerEvt.HasRecordedProposalText
                  && isOfferOpen && hdrOpen.Contains(DemoDisclosurePolicy.ProposalOfferLabel)
                  && hdrOpen.Contains("no separate reason recorded") && bodyOpen.Contains(offerOnly)
                  && offerEvt.FormatInlineFeedStatement().Contains(DemoDisclosurePolicy.ProposalOfferLabel),
                "[RSF] absent-reason propose_treaty shows actual proposal text clearly labelled as an offer");
            Check(!isOfferMask && bodyMask == DemoDisclosurePolicy.HiddenOpponentExplanation
                  && !bodyMask.Contains(offerOnly) && !hdrMask.Contains(offerOnly),
                "[RSF] foreign-seat perspective masks proposal offer text with HiddenOpponentExplanation");

            replay.StepRequest(); // S1 Wei end_turn
            replay.StepRequest(); // S1 Shu respond_treaty accept
            replay.StepRequest(); // S1 Shu send_message (no reason) -> rolls over S1->S2 ratifying Truce!
            var msgAndRollover = replay.LastAppliedFeedEvent;
            msgAndRollover.ResolveStatementDisplay(false, out _, out string msgBody, out bool msgIsOffer);
            Check(!msgEvtHasProposal(msgAndRollover) && !msgIsOffer && msgBody == DemoDisclosurePolicy.NoExplanationRecorded,
                "[RSF] send_message without reason stays 'No explanation recorded.' and is not treated as treaty offer");
            Check(msgAndRollover.RolloverConsequencesSummary != null
                  && msgAndRollover.RolloverConsequencesSummary.Contains("Truce ratified (Wei<->Shu, to S7)")
                  && !msgAndRollover.RolloverConsequencesSummary.Contains("unknown faction"),
                $"[RSF] S1->S2 rollover displays real faction names Wei<->Shu (got '{msgAndRollover.RolloverConsequencesSummary}')");

            // Step 5: S2 Wei proposes NAP with BOTH reason and offer text -> keeps explanation as Model's explanation
            replay.StepRequest();
            var bothEvt = replay.LastAppliedFeedEvent;
            bothEvt.ResolveStatementDisplay(false, out string hdrBoth, out string bodyBoth, out bool isOfferBoth);
            Check(bothEvt.HasRecordedExplanation && !isOfferBoth
                  && hdrBoth.Contains(DemoDisclosurePolicy.ExplanationLabel) && bodyBoth == reasonWithOffer,
                "[RSF] propose_treaty with recorded reason shows the reason under Model's explanation rather than overriding with offer text");

            replay.RunToCompletion();
            Check(replay.ObservationHashMismatches == 0 && replay.ActionOutcomeMismatches == 0,
                "[RSF] treaty proposal & ratification replay finishes with 0 hash/action mismatches");

            // Old replay compatibility: bundle carrying legacy +actions-1 replays cleanly with 0 mismatches
            string rawJsonl = File.ReadAllText(rj).Replace("+actions-2", "+actions-1");
            string legacyJsonlPath = Path.Combine(root, "legacy-actions1.jsonl");
            File.WriteAllText(legacyJsonlPath, rawJsonl);
            ReplayBundle legacyBundle = ReplayLoader.Load(rs, legacyJsonlPath, re, runId, rb);
            var legacyReplay = new ReplaySession(legacyBundle) { PauseOnDivergence = false };
            legacyReplay.RunToCompletion();
            Check(legacyReplay.ObservationHashMismatches == 0 && legacyReplay.ActionOutcomeMismatches == 0
                  && legacyReplay.EventFeed.Any(e => e.RolloverConsequencesSummary != null && e.RolloverConsequencesSummary.Contains("Wei<->Shu")),
                "[RSF] legacy +actions-1 replay compatibility preserved with 0 mismatches");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static bool msgEvtHasProposal(ReplayFeedEvent evt) => evt != null && evt.HasRecordedProposalText;

    private static GameEngine BuildThreeSeatSiegeEngine(int seed, int defendingArmyTroops)
    {
        var eng = new GameEngine(seed, "rsf-siege-" + defendingArmyTroops, BalanceProfile.Standard);
        eng.State.Map = ReplaySession.BuildDefaultStaggeredHexMap(26, 17);
        eng.State.Factions.Add(new FactionState { SeatId = "seat-0", Name = "Wei", Controller = ControllerType.Llm, Prestige = 50 });
        eng.State.Factions.Add(new FactionState { SeatId = "seat-1", Name = "Shu", Controller = ControllerType.Llm, Prestige = 50 });
        eng.State.Factions.Add(new FactionState { SeatId = "seat-2", Name = "Wu", Controller = ControllerType.Llm, Prestige = 50 });

        var cWei = new CityState { Id = "city-wei", Name = "Luoyang", X = 4, Z = 8, OwnerSeatId = "seat-0", Garrison = 500, Morale = 60, Food = 1000, Gold = 500, Population = 10000 };
        var cTarget = new CityState { Id = "city-target", Name = "Frontier", X = 10, Z = 8, OwnerSeatId = "seat-1", Garrison = 0, Morale = 60, Food = 1000, Gold = 500, Population = 6000 };
        var cShu = new CityState { Id = "city-shu", Name = "Chengdu", X = 18, Z = 8, OwnerSeatId = "seat-1", Garrison = 500, Morale = 60, Food = 1000, Gold = 500, Population = 10000 };
        var cWu = new CityState { Id = "city-wu", Name = "Jianye", X = 23, Z = 2, OwnerSeatId = "seat-2", Garrison = 500, Morale = 60, Food = 1000, Gold = 500, Population = 10000 };
        eng.State.Cities.Add(cWei);
        eng.State.Cities.Add(cTarget);
        eng.State.Cities.Add(cShu);
        eng.State.Cities.Add(cWu);

        eng.State.Armies.Add(new ArmyState { Id = "army-wei-1", Name = "Wei Vanguard", OwnerSeatId = "seat-0", Troops = 1800, UnitType = UnitTypes.Infantry, X = 9, Z = 8, Morale = 60 });
        if (defendingArmyTroops > 0)
            eng.State.Armies.Add(new ArmyState { Id = "army-shu-def", Name = "Shu Guard", OwnerSeatId = "seat-1", Troops = defendingArmyTroops, UnitType = UnitTypes.Infantry, X = 10, Z = 8, Morale = 60 });
        eng.State.Armies.Add(new ArmyState { Id = "army-wu-1", Name = "Wu Reserve", OwnerSeatId = "seat-2", Troops = 1000, UnitType = UnitTypes.Infantry, X = 23, Z = 2, Morale = 60 });
        eng.BeginSeason();
        return eng;
    }
}
