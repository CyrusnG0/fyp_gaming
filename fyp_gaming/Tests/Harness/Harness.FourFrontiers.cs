using System;
using System.IO;
using System.Linq;
using System.Threading;
using LuanShi.Engine;

internal static partial class Harness
{
    private static void RunFourFrontiers()
    {
        Section("[FOUR-FRONTIERS] scenario, score rule, prompt and replay");
        var scenario = CompactScenario.FourFrontiers;
        Check(CompactScenario.TryGet(CompactScenario.FourFrontiersId, out var registered)
              && registered == scenario && scenario.Validate(DemoMap()).Count == 0,
            "new scenario is registered and fits the demo map");
        Check(scenario.Cities.Count == 6 && scenario.Cities.Count(c => string.IsNullOrEmpty(c.OwnerSeatId)) == 4
              && scenario.Cities.Any(c => c.X == 5 && c.Z == 8)
              && scenario.Cities.Any(c => c.X == 21 && c.Z == 8)
              && scenario.Cities.Any(c => c.X == 12 && c.Z == 8)
              && scenario.Cities.Any(c => c.X == 13 && c.Z == 8),
            "two capitals and four neutral cities occupy the intended locations");
        Check(DemoMap().HexDistance(6, 8, 5, 8, 1) == 1 && DemoMap().HexDistance(20, 8, 21, 8, 1) == 1,
            "the two outer neutral cities are one hex from their respective capitals");

        string plainSystem = PromptBuilder.RichSystemPromptFor(true, false, null, true, true, true);
        string version = PromptBuilder.RichDeliberationPromptVersion;
        PromptBuilder.ApplyFourFrontiersRules(scenario.ScenarioId, ref plainSystem, ref version);
        Check(plainSystem.Contains("after season 30 resolves") && plainSystem.Contains("total population")
              && !plainSystem.Contains("No score or other objective exists")
              && !plainSystem.Contains("only implemented victory is unification")
              && version.EndsWith(PromptBuilder.FourFrontiersVersionSuffix),
            "model's rich system prompt contains the score rule without contradictory old wording");
        Check(PromptBuilder.IsResearchPromptVersion(PromptBuilder.RichResearchPromptVersion + PromptBuilder.FourFrontiersVersionSuffix),
            "scenario suffix preserves recorded research identity detection");
        string allFeatures = PromptBuilder.RichResearchPromptVersion + "+spatial+diplomacy-2+actions-1+assault-text-1+unit-types-2+garrison-conversion-2" + PromptBuilder.FourFrontiersVersionSuffix;
        Check(PromptBuilder.IsResearchPromptVersion(allFeatures) && PromptBuilder.IsSpatialPromptVersion(allFeatures)
              && PromptBuilder.IsDiplomacyPromptVersion(allFeatures) && PromptBuilder.IsActionReferencePromptVersion(allFeatures)
              && PromptBuilder.IsUnitTypesPromptVersion(allFeatures) && PromptBuilder.IsGarrisonConversionPromptVersion(allFeatures),
            "scenario identity preserves detection of every recorded optional feature");

        var before = ScenarioEngine(scenario, BalanceProfile.Standard, 42);
        before.State.Season = 29;
        before.State.FindCity("city-neutral-wei").OwnerSeatId = "seat-0";
        before.EndSeason();
        Check(before.State.WinnerSeatId == null, "score rule does not end the game before season 30");
        before.State.Season = 30;
        before.EndSeason();
        Check(before.State.WinnerSeatId == "seat-0"
              && before.Log.Records.Any(e => e.EventType == "game_over" && e.Payload["reason"] == "season_30_score"),
            "the faction with more cities wins after season 30 resolves");

        var draw = ScenarioEngine(scenario, BalanceProfile.Standard, 42);
        draw.State.Season = 30;
        foreach (var city in draw.State.Cities.Where(c => !c.IsNeutral)) { city.Population = 0; city.Food = 0; city.Gold = 0; city.Garrison = 0; }
        draw.State.Armies.Clear();
        draw.EndSeason();
        Check(draw.State.WinnerSeatId == null && draw.Log.Records.Any(e => e.EventType == "game_draw"),
            "an exact score tie is a draw, never an arbitrary seat-order win");
        bool drawBlocksNextSeason = false;
        try { draw.BeginSeason(); } catch (InvalidOperationException) { drawBlocksNextSeason = true; }
        Check(draw.HasEndedInDraw && drawBlocksNextSeason,
            "a drawn game cannot silently continue to season 31");
        bool drawBlocksTurn = false, drawBlocksResolution = false;
        try { draw.BeginSeatTurn("seat-0"); } catch (InvalidOperationException) { drawBlocksTurn = true; }
        try { draw.EndSeason(); } catch (InvalidOperationException) { drawBlocksResolution = true; }
        Check(drawBlocksTurn && drawBlocksResolution,
            "a drawn game cannot open a new turn or resolve the season twice");

        var food = ScenarioEngine(scenario, BalanceProfile.Standard, 42);
        food.State.Season = 30;
        foreach (var city in food.State.Cities.Where(c => !c.IsNeutral)) { city.Population = 0; city.Food = 500; city.Gold = 500; city.Garrison = 0; }
        food.State.Armies.Clear();
        food.State.FindCity("city-shu").Food = 5000;
        food.EndSeason();
        Check(food.State.WinnerSeatId == "seat-1", "food breaks a city and population tie");

        var population = ScenarioEngine(scenario, BalanceProfile.Standard, 42);
        population.State.Season = 30;
        population.State.Armies.Clear();
        population.State.FindCity("city-wei").Population = 10000;
        population.State.FindCity("city-shu").Population = 20000;
        population.State.FindCity("city-wei").Food = 100000;
        population.State.FindCity("city-shu").Food = 100000;
        population.EndSeason();
        Check(population.State.WinnerSeatId == "seat-1", "population breaks a city-count tie");

        var gold = ScenarioEngine(scenario, BalanceProfile.Standard, 42);
        gold.State.Season = 30;
        foreach (var city in gold.State.Cities.Where(c => !c.IsNeutral)) { city.Population = 0; city.Food = 500; city.Gold = 500; city.Garrison = 0; }
        gold.State.Armies.Clear();
        gold.State.FindCity("city-shu").Gold = 5000;
        gold.EndSeason();
        Check(gold.State.WinnerSeatId == "seat-1", "gold breaks a city, population and food tie");

        var prestige = ScenarioEngine(scenario, BalanceProfile.Standard, 42);
        prestige.State.Season = 30;
        foreach (var city in prestige.State.Cities.Where(c => !c.IsNeutral)) { city.Population = 0; city.Food = 500; city.Gold = 500; city.Garrison = 0; }
        prestige.State.Armies.Clear();
        prestige.State.FindFaction("seat-1").Prestige++;
        prestige.EndSeason();
        Check(prestige.State.WinnerSeatId == "seat-1", "prestige breaks a tie on the preceding criteria");

        var old = ScenarioEngine(CompactScenario.CompactContact, BalanceProfile.Standard, 42);
        old.State.Season = 30;
        old.State.FindCity("city-neutral").OwnerSeatId = "seat-0";
        old.EndSeason();
        Check(old.State.WinnerSeatId == null, "historical scenario does not acquire the new score rule");
        FourFrontiersReplay(false);
        FourFrontiersReplay(true);
        FourFrontiersEarlyUnification();
    }

    private static void FourFrontiersEarlyUnification()
    {
        string dir = LlmTempDir("four-frontiers-early-win");
        try
        {
            var engine = new GameEngine(5151, "four-frontiers-early-win", BalanceProfile.Standard);
            engine.State.Map = DemoMapWithAllNeighborArrays();
            CompactScenario.FourFrontiers.Apply(engine);
            foreach (var city in engine.State.Cities)
                if (city.Id != "city-neutral-wei") city.OwnerSeatId = "seat-0";
            engine.BeginSeason();
            var cfg = new LlmConfig { Provider = "fake", MaxRequestsPerTurn = 3, MaxActionsPerTurn = 3, MaxTotalRequests = 10 };
            var fake = new FakeLlmTransport();
            fake.EnqueueSuccess("{\"type\":\"march\",\"target_id\":\"army-wei-2\",\"param_a\":5,\"param_b\":8}", 0, 100, 10);
            var recorder = new LlmRunRecorder(dir);
            var runner = new LlmTurnRunner(fake, cfg, recorder);
            var spectator = new SpectatorSession(engine, runner, 30, 5151, recorder);
            recorder.WriteReplayBootstrap(engine, 5151, cfg, "four-frontiers-early-check", "spectator", 30);
            spectator.Start();
            int iterations = 0;
            while (spectator.State == SpectatorState.Running && iterations++ < 10000) { spectator.Tick(); Thread.Sleep(1); }
            SpectatorSummary.Write(dir, spectator, cfg, fake, runner);
            var opened = ReplayCatalog.Open(runner.RunId, new[] { dir }, DemoMapWithAllNeighborArrays());
            if (opened.Ok) opened.Session.RunToCompletion();
            Check(spectator.State == SpectatorState.Completed && engine.State.WinnerSeatId == "seat-0"
                  && spectator.SeasonsPlayed == 0 && opened.Ok && opened.Session.IsCompleted
                  && opened.Session.Engine.State.WinnerSeatId == "seat-0"
                  && !opened.Session.StoppedEarlyInRecording && opened.Session.ActionOutcomeMismatches == 0,
                "early unification is a complete victory without an invented season rollover");
        }
        finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
    }

    private static void FourFrontiersReplay(bool tie)
    {
        string dir = LlmTempDir("four-frontiers-replay");
        try
        {
            var engine = new GameEngine(5151, "four-frontiers-replay", BalanceProfile.Standard);
            engine.State.Map = DemoMapWithAllNeighborArrays();
            CompactScenario.FourFrontiers.Apply(engine);
            if (tie)
            {
                foreach (var city in engine.State.Cities.Where(c => !c.IsNeutral))
                { city.Population = 0; city.Food = 5000; city.Gold = 5000; city.Garrison = 0; }
                engine.State.Armies.Clear();
            }
            else engine.State.FindCity("city-neutral-wei").OwnerSeatId = "seat-0";
            engine.BeginSeason();
            var cfg = new LlmConfig { Provider = "fake", MaxRequestsPerTurn = 4, MaxActionsPerTurn = 3, MaxTotalRequests = 70,
                EnableGarrisonConversion = true, EnableUnitTypes = true, EnableDiplomacy = true };
            var fake = new FakeLlmTransport();
            if (!tie)
            {
                fake.EnqueueSuccess("{\"type\":\"recruit\",\"target_id\":\"city-wei\",\"args\":{\"unit_type\":\"infantry\"}}", 0, 100, 10);
                fake.EnqueueSuccess("{\"type\":\"convert_garrison\",\"target_id\":\"city-wei\",\"param_a\":1000}", 0, 100, 10);
            }
            for (int i = 0; i < 60; i++) fake.EnqueueSuccess("{\"type\":\"end_turn\"}", 0, 100, 10);
            var recorder = new LlmRunRecorder(dir);
            var runner = new LlmTurnRunner(fake, cfg, recorder);
            var spectator = new SpectatorSession(engine, runner, 30, 5151, recorder);
            recorder.WriteReplayBootstrap(engine, 5151, cfg, "four-frontiers-check", "spectator", 30);
            spectator.Start();
            int iterations = 0;
            while (spectator.State == SpectatorState.Running && iterations++ < 100000) { spectator.Tick(); Thread.Sleep(1); }
            string summary = SpectatorSummary.Write(dir, spectator, cfg, fake, runner);
            Check(fake.Requests.Count == (tie ? 60 : 62) && fake.Requests.All(r => r.System.Contains("FOUR FRONTIERS VICTORY RULE")),
                "every scripted request to both seats carries the same disclosed scoring rule");
            string summaryText = File.ReadAllText(summary);
            Check(summaryText.Contains(runner.LastPromptVersion)
                  && summaryText.Contains(PromptBuilder.GarrisonConversionHash(fake.Requests[0].System)),
                "spectator summary identifies the same scoring prompt and system hash as the runner");
            var opened = ReplayCatalog.Open(runner.RunId, new[] { dir }, DemoMapWithAllNeighborArrays());
            if (opened.Ok) opened.Session.RunToCompletion();
            Check(spectator.State == SpectatorState.Completed && spectator.SeasonsPlayed == 30
                  && (tie ? engine.State.IsDraw : engine.State.WinnerSeatId == "seat-0") && opened.Ok && opened.Session.IsCompleted
                  && opened.Session.ObservationHashMismatches == 0 && opened.Session.ActionOutcomeMismatches == 0
                  && (tie ? opened.Session.Engine.State.IsDraw : opened.Session.Engine.State.WinnerSeatId == "seat-0")
                  && (tie || engine.Log.Records.Any(e => e.EventType == "garrison_converted")),
                tie ? "scripted spectator and replay reproduce a season-30 draw"
                    : "scripted spectator and replay reproduce conversion, the season-30 score winner and observations");
        }
        finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
    }
}
