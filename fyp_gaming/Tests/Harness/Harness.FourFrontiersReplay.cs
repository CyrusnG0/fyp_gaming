using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using LuanShi.Engine;

internal static partial class Harness
{
    private static void RunFourFrontiersHistoricalAndProvenance()
    {
        HistoricalV1ReplayPreserved();
        FourFrontiersProvenanceRejectsDivergence();
    }

    private static void HistoricalV1ReplayPreserved()
    {
        // Construct a fixture matching pre-v2 (+four-frontiers-1) runs: no scoring_rule_version in
        // summary or bootstrap, and seat-0 has higher population+food while seat-1 has higher prestige.
        // Under v1 (cities, pop, food, gold, prestige) seat-0 wins; under v2 (cities, prestige, pop, gold)
        // seat-1 would win. Replay must preserve seat-0.
        string dir = LlmTempDir("four-frontiers-legacy-v1");
        try
        {
            var engine = new GameEngine(5252, "four-frontiers-legacy-v1", BalanceProfile.Standard);
            engine.State.Map = DemoMapWithAllNeighborArrays();
            CompactScenario.FourFrontiers.Apply(engine);
            engine.State.FourFrontiersScoreRule = FourFrontiersScoreRules.CitiesPopulationFoodGoldPrestigeV1;
            engine.State.FindCity("city-wei").Population = 25000;
            engine.State.FindCity("city-wei").Food = 5000;
            engine.State.FindCity("city-wei").Gold = 1000;
            engine.State.FindCity("city-shu").Population = 5000;
            engine.State.FindCity("city-shu").Food = 500;
            engine.State.FindCity("city-shu").Gold = 1000;
            engine.State.FindFaction("seat-1").Prestige = 200;
            engine.State.Armies.Clear();
            engine.BeginSeason();

            var cfg = new LlmConfig { Provider = "fake", MaxRequestsPerTurn = 4, MaxActionsPerTurn = 3, MaxTotalRequests = 70 };
            var fake = new FakeLlmTransport();
            for (int i = 0; i < 60; i++) fake.EnqueueSuccess("{\"type\":\"end_turn\"}", 0, 100, 10);

            var recorder = new LlmRunRecorder(dir);
            var runner = new LlmTurnRunner(fake, cfg, recorder);
            var spectator = new SpectatorSession(engine, runner, 30, 5252, recorder);
            string bootPath = recorder.WriteReplayBootstrap(engine, 5252, cfg, "four-frontiers-v1-fixture", "spectator", 30);
            spectator.Start();
            int iterations = 0;
            while (spectator.State == SpectatorState.Running && iterations++ < 100000) { spectator.Tick(); Thread.Sleep(1); }
            string summaryPath = SpectatorSummary.Write(dir, spectator, cfg, fake, runner);

            // Rewrite run artifacts to match pre-v2 recordings on disk (no scoring_rule_version fields,
            // +four-frontiers-1 prompt_version).
            RewriteLegacyBootstrapWithoutScoreVersion(bootPath);
            RewriteLegacyTextReplacingVersion(summaryPath, true);
            string jsonlPath = Path.Combine(dir, runner.RunId + ".jsonl");
            RewriteLegacyTextReplacingVersion(jsonlPath, false);

            var opened = ReplayCatalog.Open(runner.RunId, new[] { dir }, DemoMapWithAllNeighborArrays());
            Check(opened.Ok && opened.Session != null, "historical +four-frontiers-1 bundle opens cleanly");
            if (!opened.Ok || opened.Session == null) return;

            opened.Session.RunToCompletion();
            Check(opened.Session.IsCompleted
                  && !opened.Session.HasDivergence
                  && opened.Session.ObservationHashMismatches == 0
                  && opened.Session.ActionOutcomeMismatches == 0
                  && opened.Session.FourFrontiersScoreRuleProvenance == FourFrontiersScoreRuleProvenance.HistoricalOldRulePreserved
                  && opened.Session.FourFrontiersScoreRuleEstablished
                  && opened.Session.ReplayedFourFrontiersScoreRule == FourFrontiersScoreRules.CitiesPopulationFoodGoldPrestigeV1
                  && opened.Session.Engine.State.WinnerSeatId == "seat-0"
                  && opened.Session.ConciseRuleDifferencesLabel().Contains("v1 season-30 tiebreak")
                  && opened.Session.FinalReport.FullyVerifiedPass,
                "historical +four-frontiers-1 recording preserves v1 outcome (population > prestige) and passes verification");
        }
        finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
    }

    private static void FourFrontiersProvenanceRejectsDivergence()
    {
        var reqLegacy = new ReplayRequestRecord { PromptVersion = "v1+four-frontiers-1" };
        var reqCurrent = new ReplayRequestRecord { PromptVersion = "v1+four-frontiers-2" };

        bool mixedPromptsRejected = false;
        try
        {
            new ReplaySession(new ReplayBundle
            {
                Summary = new ReplaySummaryData { RunId = "mix-prompts", ScenarioId = CompactScenario.FourFrontiersId },
                Bootstrap = new ReplayBootstrapData
                {
                    RunId = "mix-prompts",
                    ScenarioId = CompactScenario.FourFrontiersId,
                    RawMap = MinimalBootstrapMapJson(),
                    RawWorld = MinimalBootstrapWorldJson(CompactScenario.FourFrontiersId, null)
                },
                Requests = new[] { reqLegacy, reqCurrent }
            });
        }
        catch (InvalidOperationException) { mixedPromptsRejected = true; }
        Check(mixedPromptsRejected, "replay rejects bundles mixing +four-frontiers-1 and +four-frontiers-2 prompts");

        bool mismatchedSummaryVersionRejected = false;
        try
        {
            new ReplaySession(new ReplayBundle
            {
                Summary = new ReplaySummaryData
                {
                    RunId = "mismatch-sum-rule",
                    ScenarioId = CompactScenario.FourFrontiersId,
                    ScoringRuleVersion = FourFrontiersScoreRules.CitiesPrestigePopulationGoldV2
                },
                Bootstrap = new ReplayBootstrapData
                {
                    RunId = "mismatch-sum-rule",
                    ScenarioId = CompactScenario.FourFrontiersId,
                    RawMap = MinimalBootstrapMapJson(),
                    RawWorld = MinimalBootstrapWorldJson(CompactScenario.FourFrontiersId, null)
                },
                Requests = new[] { reqLegacy }
            });
        }
        catch (InvalidOperationException) { mismatchedSummaryVersionRejected = true; }
        Check(mismatchedSummaryVersionRejected,
            "replay rejects bundles whose scoring_rule_version contradicts +four-frontiers-1 prompt");

        bool missingRuleForV2Unestablished = false;
        var sessionMissingV2 = new ReplaySession(new ReplayBundle
        {
            Summary = new ReplaySummaryData { RunId = "missing-v2-rule", ScenarioId = CompactScenario.FourFrontiersId },
            Bootstrap = new ReplayBootstrapData
            {
                RunId = "missing-v2-rule",
                ScenarioId = CompactScenario.FourFrontiersId,
                RawMap = MinimalBootstrapMapJson(),
                RawWorld = MinimalBootstrapWorldJson(CompactScenario.FourFrontiersId, null)
            },
            Requests = new[]
            {
                new ReplayRequestRecord
                {
                    SeatId = "seat-0",
                    ControllerType = ControllerType.Llm,
                    Season = 1,
                    TurnToken = 1,
                    PromptVersion = "v1+four-frontiers-2",
                    ParseOk = false,
                    ResultError = "invalid"
                }
            }
        });
        sessionMissingV2.RunToCompletion();
        missingRuleForV2Unestablished = sessionMissingV2.FourFrontiersScoreRuleProvenance == FourFrontiersScoreRuleProvenance.Unestablished
                                       && !sessionMissingV2.FourFrontiersScoreRuleEstablished
                                       && !sessionMissingV2.FinalReport.RawExactMatch;
        Check(missingRuleForV2Unestablished,
            "replay marks +four-frontiers-2 without scoring_rule_version as unestablished instead of claiming exact match");
    }

    private static void RewriteLegacyBootstrapWithoutScoreVersion(string bootPath)
    {
        string text = File.ReadAllText(bootPath, Encoding.UTF8);
        text = text.Replace(",\"scoring_rule_version\":\"four-frontiers-score-v1\"", "");
        text = text.Replace(",\"four_frontiers_score_rule\":\"four-frontiers-score-v1\"", "");
        const string marker = "\"initial_world\":";
        int idx = text.IndexOf(marker, StringComparison.Ordinal);
        string worldSlice = idx >= 0 ? text.Substring(idx + marker.Length, text.Length - idx - marker.Length - 1) : "";
        string newSha = Sha256Hex(worldSlice);
        const string shaPrefix = "\"initial_world_sha256\":\"";
        int sIdx = text.IndexOf(shaPrefix, StringComparison.Ordinal);
        if (sIdx >= 0)
        {
            int valStart = sIdx + shaPrefix.Length;
            int valEnd = text.IndexOf('"', valStart);
            text = text.Substring(0, valStart) + newSha + text.Substring(valEnd);
        }
        File.WriteAllText(bootPath, text, Encoding.UTF8);
    }

    private static void RewriteLegacyTextReplacingVersion(string path, bool stripScoreVersion)
    {
        string text = File.ReadAllText(path, Encoding.UTF8);
        if (stripScoreVersion)
            text = text.Replace(",\"scoring_rule_version\":\"four-frontiers-score-v1\"", "");
        text = text.Replace(PromptBuilder.FourFrontiersVersionSuffix, PromptBuilder.LegacyFourFrontiersVersionSuffix);
        File.WriteAllText(path, text, Encoding.UTF8);
    }

    private static string Sha256Hex(string input)
    {
        using var sha = SHA256.Create();
        byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(input ?? ""));
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (byte b in bytes) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }

    private static JsonObject MinimalBootstrapMapJson()
    {
        StrictJson.TryParse("{\"width\":1,\"height\":1,\"walkable\":[true],\"cost\":[1],\"neighbors\":[[]]}", out JsonNode node, out _);
        return (JsonObject)node;
    }

    private static JsonObject MinimalBootstrapWorldJson(string scenarioId, string scoreRule)
    {
        string sr = scoreRule == null ? "" : ",\"four_frontiers_score_rule\":\"" + scoreRule + "\"";
        string json = "{\"game_id\":\"g-test\",\"scenario_id\":\"" + scenarioId + "\"" + sr
            + ",\"season\":1,\"phase\":\"player_orders\",\"winner_seat_id\":null,\"is_draw\":false"
            + ",\"factions\":[{\"state\":{\"seat_id\":\"seat-0\",\"name\":\"Wei\",\"controller_type\":\"llm\",\"command_points\":3,\"prestige\":50,\"research_points\":0},\"revolt_chance_mult\":1,\"scouted_cities\":[]}]"
            + ",\"cities\":[],\"armies\":[],\"watch_towers\":[],\"diplomacy\":{\"treaties\":[],\"trust\":[]},\"initial_events\":[]}";
        StrictJson.TryParse(json, out JsonNode node, out _);
        return (JsonObject)node;
    }
}
