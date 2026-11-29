using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using LuanShi.Engine;

// [SCN-2] city-approach-v1 scenario: setup, fog, legal options, normal production prompt,
// seat freedom, spectator recording files and offline replay loader/visual-plan plumbing.
//
// Scripted fake replies below test infrastructure plumbing only and never represent model behavior.
// Registered as RunCityApproachScenario() in Program.cs.

internal static partial class Harness
{
    private static void RunCityApproachScenario()
    {
        Section("[SCN-2] city-approach-v1 scenario");
        CityApproachSetupAndFog();
        CityApproachSwappedAndValidation();
        CityApproachLegalPathAndPrompts();
        CityApproachSpectatorRecordAndReplay();
    }

    private static void ApproachCheck(bool ok, string name) => Check(ok, "[SCN-2] " + name);

    private static LlmConfig CityApproachProductionConfig()
    {
        string dir = LlmTempDir("city-approach-cfg");
        try
        {
            string path = Path.Combine(dir, "cfg.json");
            File.WriteAllText(path,
                "{\"provider\":\"fake\",\"enable_attack\":true,\"enable_garrison_conversion\":true,"
                + "\"enable_research\":true,\"enable_diplomacy\":true,\"enable_manual_lookup\":true,"
                + "\"enable_deliberation\":true,\"enable_action_reference\":true,\"enable_unit_types\":true,"
                + "\"enable_personas\":true,\"spatial_context\":\"rich\",\"require_visible_march_routes\":true,"
                + "\"max_actions_per_turn\":6,\"max_requests_per_turn\":10,\"max_total_requests\":40,"
                + "\"max_inquiries_per_turn\":4,\"max_inquiries_per_session\":16,\"max_prompt_chars\":80000}");
            return LlmConfig.LoadFromFile(path);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static void CityApproachSetupAndFog()
    {
        ApproachCheck(CompactScenario.TryGet(CompactScenario.CityApproachId, out var scenario)
                      && scenario == CompactScenario.CityApproach
                      && CompactScenario.Keys.Contains(CompactScenario.CityApproachId)
                      && CompactScenario.Keys.Contains(CompactScenario.CityApproachSwappedId),
            "city-approach-v1 and its swapped variant resolve and appear in CompactScenario.Keys");

        MapData map = DemoMap();
        IReadOnlyList<string> problems = scenario.Validate(map);
        ApproachCheck(problems.Count == 0,
            "city-approach-v1 validates cleanly on the shipped demo map: " + string.Join("; ", problems));

        var engine = ScenarioEngine(scenario, BalanceProfile.Standard, 5151);
        ApproachCheck(engine.State.ScenarioId == CompactScenario.CityApproachId
                      && engine.State.Factions.Count == 2
                      && engine.State.Cities.Count == 3
                      && engine.State.Armies.Count == 2
                      && engine.State.WatchTowers.Count == 0,
            "2 factions, 3 cities, 2 armies and 0 watchtowers placed with ScenarioId=city-approach-v1");

        FactionState wei = engine.State.FindFaction("seat-0");
        FactionState shu = engine.State.FindFaction("seat-1");
        ApproachCheck(wei.Controller == ControllerType.Llm && shu.Controller == ControllerType.Llm
                      && wei.ResearchPoints == 45 && shu.ResearchPoints == 45,
            "both seats default to free LLM control with 45 Season-1 research points (30 base + 15 seasonal)");

        CityState home = engine.State.FindCity("city-wei");
        CityState front = engine.State.FindCity("city-shu-front");
        CityState reserve = engine.State.FindCity("city-shu");
        ApproachCheck(home.X == 6 && home.Z == 8 && home.Garrison == 1500 && home.Food == 5000
                      && home.Gold == 5000 && home.Population == 10000
                      && engine.State.ArmiesOf("seat-0").Count == 0,
            "seat-0 opens at Luoyang (6,8) with 0 field armies, 1500 garrison, 5000 food, 5000 gold, 10000 pop");
        ApproachCheck(front.X == 9 && front.Z == 8 && front.OwnerSeatId == "seat-1"
                      && front.Garrison == 500 && front.Food == 5000
                      && reserve.X == 20 && reserve.Z == 8 && reserve.OwnerSeatId == "seat-1"
                      && reserve.Garrison == 500 && reserve.Food == 5000 && reserve.Gold == 500,
            "seat-1 holds Wancheng (9,8) and reserve capital Chengdu (20,8)");

        // Fog symmetry & hidden reserve check.
        Observation obs0 = engine.Observe("seat-0");
        Observation obs1 = engine.Observe("seat-1");
        ApproachCheck(obs0.ScenarioId == CompactScenario.CityApproachId
                      && GameEngine.InSight(engine.State, "seat-0", 9, 8)
                      && obs0.FindCity("city-shu-front")?.OwnerSeatId == "seat-1"
                      && obs0.FindCity("city-shu-front")?.Garrison == 500
                      && !GameEngine.InSight(engine.State, "seat-0", 20, 8)
                      && !GameEngine.InSight(engine.State, "seat-0", 19, 8)
                      && !GameEngine.InSight(engine.State, "seat-0", 22, 9)
                      && obs0.FindCity("city-shu") == null
                      && obs0.Armies.Count == 0,
            "seat-0 sees Wancheng (9,8) directly while reserve Chengdu (20,8) and Shu armies remain hidden under fog");
        ApproachCheck(GameEngine.InSight(engine.State, "seat-1", 6, 8)
                      && obs1.FindCity("city-wei") != null
                      && obs1.FindCity("city-shu-front") != null
                      && obs1.FindCity("city-shu") != null
                      && obs1.ArmiesOf("seat-1").Count == 2,
            "seat-1 sees Luoyang from (9,8), plus both Shu cities and armies");
    }

    private static void CityApproachSwappedAndValidation()
    {
        ApproachCheck(CompactScenario.TryGet(CompactScenario.CityApproachSwappedId, out var swapped)
                      && swapped.IsSwapped
                      && !CompactScenario.CityApproach.IsSwapped,
            "city-approach-v1-swapped resolves and reports IsSwapped=true");

        var eng = ScenarioEngine(swapped, BalanceProfile.Standard, 5151);
        ApproachCheck(eng.State.FindFaction("seat-0").Name == "Shu"
                      && eng.State.FindFaction("seat-0").ResearchPoints == 45
                      && eng.State.FindFaction("seat-1").Name == "Wei"
                      && eng.State.FindFaction("seat-1").ResearchPoints == 45
                      && eng.State.FindCity("city-wei").OwnerSeatId == "seat-1"
                      && eng.State.FindCity("city-shu-front").OwnerSeatId == "seat-0"
                      && eng.State.ArmiesOf("seat-0").Count == 2
                      && eng.State.ArmiesOf("seat-1").Count == 0,
            "WithSeatsSwapped preserves research points and transfers cities/armies cleanly between seats");

        // Negative faction ResearchPoints must fail closed before mutating an existing engine.
        var sentinel = ScenarioEngine(CompactScenario.CompactContact, BalanceProfile.Standard, 99);
        var bad = new CompactScenario(
            "bad-rp", "Bad RP",
            new List<ScenarioFaction> { new ScenarioFaction { SeatId = "seat-0", Name = "Wei", ResearchPoints = -5 } },
            new List<ScenarioCity> { new ScenarioCity { Id = "c1", Name = "C1", X = 6, Z = 8, OwnerSeatId = "seat-0" } },
            new List<ScenarioArmy>(), new List<ScenarioTower>());
        bool threw = false;
        try { bad.Apply(sentinel); }
        catch (InvalidOperationException) { threw = true; }
        ApproachCheck(threw && sentinel.State.ScenarioId == CompactScenario.CompactContactId
                      && sentinel.State.Cities.Count == 5,
            "negative faction ResearchPoints fails validation atomically without mutating state");
    }

    private static void CityApproachLegalPathAndPrompts()
    {
        // Legal path check (direct engine calls for setup verification only, not model behavior).
        var engine = ScenarioEngine(CompactScenario.CityApproach, BalanceProfile.Standard, 5151);
        int token0 = engine.BeginSeatTurn("seat-0");

        var recruit = engine.SubmitAs("seat-0", token0, ControllerType.Llm, new ActionCommand
        {
            Type = ActionType.Recruit, TargetId = "city-wei",
            Args = new Dictionary<string, string>(StringComparer.Ordinal) { { "unit_type", UnitTypes.Infantry } },
        });
        var convert = engine.SubmitAs("seat-0", token0, ControllerType.Llm, new ActionCommand
        {
            Type = ActionType.ConvertGarrison, TargetId = "city-wei", ParamA = 2000,
        });
        MovementView moveView = MovementPlanner.BuildDiversified(engine, "seat-0",
            MovementPlanner.DefaultMaxOptionsPerArmy, null, new SpatialContextOptions { Level = SpatialDetailLevel.Rich });
        bool canReachStageHex = moveView.Armies.Any(a => a.ArmyId == "army-seat-0-1"
            && a.Options != null && a.Options.Any(o => o.X == 8 && o.Z == 8));
        var march = engine.SubmitAs("seat-0", token0, ControllerType.Llm, new ActionCommand
        {
            Type = ActionType.March, TargetId = "army-seat-0-1", ParamA = 8, ParamB = 8,
        });
        AttackView attacks = AttackPlanner.Build(engine, "seat-0");
        bool offeredAssault = attacks.Armies.Any(a => a.ArmyId == "army-seat-0-1"
            && a.Options != null && a.Options.Any(o => o.Kind == ActionType.AttackCity && o.TargetCityId == "city-shu-front"
                && o.X == 9 && o.Z == 8));
        var assault = engine.SubmitAs("seat-0", token0, ControllerType.Llm, new ActionCommand
        {
            Type = ActionType.AttackCity, TargetId = "army-seat-0-1", ParamA = 9, ParamB = 8,
        });
        engine.EndSeatTurn(token0);

        ApproachCheck(recruit.Ok && convert.Ok && canReachStageHex && march.Ok && offeredAssault && assault.Ok,
            $"recruit -> convert_garrison -> march(8,8) -> attack_city(9,8) legal path works (recruit={recruit.Error}, convert={convert.Error}, stage={canReachStageHex}, march={march.Error}, offered={offeredAssault}, assault={assault.Error})");
        ApproachCheck(engine.State.FindCity("city-shu-front").OwnerSeatId == "seat-0"
                      && engine.State.FindCity("city-shu").OwnerSeatId == "seat-1"
                      && engine.State.WinnerSeatId == null,
            "capturing Wancheng (9,8) leaves Chengdu (20,8) under Shu control with WinnerSeatId=null so the match continues");
    }

    private static MapData DemoMapWithAllNeighborArrays()
    {
        MapData map = DemoMap();
        for (int i = 0; i < map.Neighbors.Length; i++)
        {
            if (map.Neighbors[i] == null) map.Neighbors[i] = Array.Empty<int>();
            if (map.Cost[i] < 1) map.Cost[i] = 1;
        }
        return map;
    }

    private static void CityApproachSpectatorRecordAndReplay()
    {
        string dir = LlmTempDir("city-approach-replay");
        try
        {
            var engine = new GameEngine(5151, "city-approach-replay", BalanceProfile.Standard);
            engine.State.Map = DemoMapWithAllNeighborArrays();
            CompactScenario.CityApproach.Apply(engine);
            engine.BeginSeason();
            engine.State.RequireVisibleMarchRoutes = true;
            LlmConfig cfg = CityApproachProductionConfig();

            // Infrastructure fixture only: drives SpectatorSession through LlmTurnRunner + LlmRunRecorder.
            var fake = new FakeLlmTransport();
            // Season 1 seat-0: recruit -> convert_garrison -> march(8,8) -> attack_city(9,8) -> end_turn
            fake.EnqueueSuccess("{\"type\":\"recruit\",\"target_id\":\"city-wei\",\"args\":{\"unit_type\":\"infantry\"},\"summary\":\"FAKE fixture: recruit infantry\"}", 0, 120, 25);
            fake.EnqueueSuccess("{\"type\":\"convert_garrison\",\"target_id\":\"city-wei\",\"param_a\":2000,\"summary\":\"FAKE fixture: form army\"}", 0, 120, 25);
            fake.EnqueueSuccess("{\"type\":\"march\",\"target_id\":\"army-seat-0-1\",\"param_a\":8,\"param_b\":8,\"summary\":\"FAKE fixture: advance\"}", 0, 120, 25);
            fake.EnqueueSuccess("{\"type\":\"attack_city\",\"target_id\":\"army-seat-0-1\",\"param_a\":9,\"param_b\":8,\"summary\":\"FAKE fixture: assault\"}", 0, 120, 25);
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"FAKE fixture: Wei ends season 1\"}", 0, 120, 20);
            // Season 1 seat-1: end_turn (free to choose any action; fixture just closes turn)
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"FAKE fixture: Shu ends season 1\"}", 0, 120, 20);
            // Season 2 seat-0 & seat-1: verify match continues after frontier city falls
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"FAKE fixture: Wei holds season 2\"}", 0, 120, 20);
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"FAKE fixture: Shu holds season 2\"}", 0, 120, 20);

            var recorder = new LlmRunRecorder(dir);
            var memory = new LocalLlmMemoryStore(Path.Combine(dir, "memory"));
            var runner = new LlmTurnRunner(fake, cfg, recorder, memory);
            var spectator = new SpectatorSession(engine, runner, 2, 5151, recorder);
            string bootPath = recorder.WriteReplayBootstrap(engine, 5151, cfg, "city-approach-check", "spectator", 2);

            spectator.Start();
            string seat0FirstUserPrompt = null;
            string seat0FirstSystemPrompt = null;
            string seat1FirstUserPrompt = null;
            while (spectator.State == SpectatorState.Running)
            {
                spectator.Tick();
                if (seat0FirstUserPrompt == null && spectator.ActiveSeatId == "seat-0" && !string.IsNullOrEmpty(runner.LastUserPrompt))
                {
                    seat0FirstUserPrompt = runner.LastUserPrompt;
                    seat0FirstSystemPrompt = runner.LastSystemPrompt;
                }
                if (seat1FirstUserPrompt == null && spectator.ActiveSeatId == "seat-1" && !string.IsNullOrEmpty(runner.LastUserPrompt))
                    seat1FirstUserPrompt = runner.LastUserPrompt;
                Thread.Sleep(1);
            }
            string summaryPath = SpectatorSummary.Write(dir, spectator, cfg, fake, runner);

            ApproachCheck(spectator.State == SpectatorState.Completed
                          && spectator.SeasonsPlayed == 2
                          && engine.State.FindCity("city-shu-front").OwnerSeatId == "seat-0"
                          && engine.State.FindCity("city-shu").OwnerSeatId == "seat-1"
                          && engine.State.WinnerSeatId == null,
                $"spectator session completes 2 seasons (frontier captured, Chengdu retained, state={spectator.State})");

            // Normal production prompt checks (no goal/advice/script injection, fog preserved).
            ApproachCheck(!string.IsNullOrEmpty(seat0FirstUserPrompt) && !string.IsNullOrEmpty(seat0FirstSystemPrompt)
                          && seat0FirstUserPrompt.Contains("city-wei")
                          && seat0FirstUserPrompt.Contains("city-shu-front")
                          && seat0FirstUserPrompt.Contains("recruit")
                          && seat0FirstUserPrompt.Contains("convert_garrison")
                          && !seat0FirstUserPrompt.Contains("city-shu\"")
                          && !seat0FirstUserPrompt.Contains("army-shu-1")
                          && !seat0FirstUserPrompt.Contains("army-shu-2")
                          && !seat0FirstUserPrompt.Contains("SCENARIO GOAL")
                          && !seat0FirstUserPrompt.Contains("cs-city-approach")
                          && !seat0FirstSystemPrompt.Contains("SCENARIO GOAL"),
                "seat-0 production prompt offers recruit/convert_garrison, keeps Chengdu/Shu armies hidden, and injects no goal or advice");

            ApproachCheck(!string.IsNullOrEmpty(seat1FirstUserPrompt)
                          && seat1FirstUserPrompt.Contains("city-shu-front")
                          && seat1FirstUserPrompt.Contains("city-shu")
                          && seat1FirstUserPrompt.Contains("army-shu-1")
                          && !seat1FirstUserPrompt.Contains("SCENARIO GOAL"),
                "seat-1 production prompt sees both Shu cities and Shu Main Host with no goal or advice");

            // Check all 4 replay artifacts written by normal recorder.
            string runId = runner.RunId;
            string jsonlPath = Path.Combine(dir, runId + ".jsonl");
            string exchangesPath = Path.Combine(dir, runId + "-exchanges.ndjson");
            ApproachCheck(File.Exists(bootPath) && File.Exists(jsonlPath)
                          && File.Exists(exchangesPath) && File.Exists(summaryPath),
                "recorder wrote bootstrap, jsonl, exchanges and summary files");

            ReplayOpenResult opened = ReplayCatalog.Open(runId, new[] { dir }, DemoMapWithAllNeighborArrays());
            ApproachCheck(opened.Ok
                          && opened.Status == ReplayOpenStatus.Ready
                          && opened.ProviderProvenance != null
                          && opened.ProviderProvenance.Kind == ReplayProviderKind.FakeOrScripted
                          && opened.Bundle?.Bootstrap?.ScenarioId == CompactScenario.CityApproachId,
                $"ReplayCatalog.Open succeeds with FakeOrScripted provenance and ScenarioId=city-approach-v1 (status={opened.Status}, msg='{opened.Message}')");

            if (!opened.Ok) return;

            // Verify ReplayVisualPlanner compatibility against LuanShi_Demo's built-in scene roster.
            var demoSurface = new ReplayVisualSurface { Map = DemoMapWithAllNeighborArrays() };
            demoSurface.Cities["city-wei"] = new[] { 2, 2 };
            demoSurface.Cities["city-shu"] = new[] { 9, 6 };
            demoSurface.Cities["city-south"] = new[] { 6, 4 };
            demoSurface.Towers["watch-tower-1"] = new[] { 6, 2 };
            ReplayVisualPlan visualPlan = ReplayVisualPlanner.Plan(demoSurface, opened.Session.Engine.State);
            ApproachCheck(visualPlan.Compatible
                          && visualPlan.CitiesToCreate.Contains("city-shu-front")
                          && visualPlan.CitiesToMove.Contains("city-wei")
                          && visualPlan.CitiesToMove.Contains("city-shu")
                          && visualPlan.CitiesToHide.Contains("city-south")
                          && visualPlan.TowersToHide.Contains("watch-tower-1"),
                $"ReplayVisualPlanner reconciles scene roster with city-approach-v1 cleanly (compatible={visualPlan.Compatible}, reason='{visualPlan.Reason}')");

            opened.Session.RunToCompletion();
            string report = opened.Session.FinalReport != null ? opened.Session.FinalReport.FormatReport() : "";
            ApproachCheck(opened.Session.IsCompleted
                          && report.Contains("OVERALL RAW VERIFICATION: PASS")
                          && opened.Session.Engine.State.FindCity("city-shu-front").OwnerSeatId == "seat-0"
                          && opened.Session.Engine.State.FindCity("city-shu").OwnerSeatId == "seat-1"
                          && opened.Session.Engine.State.WinnerSeatId == null,
                "ReplaySession reproduces the entire recorded match cleanly with exact raw & snapshot verification");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }
}
