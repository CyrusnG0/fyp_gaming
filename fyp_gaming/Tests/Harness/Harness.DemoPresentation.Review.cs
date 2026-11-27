using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using LuanShi.Engine;

internal static partial class Harness
{
    private static void RunDemoPresentationReviewChecks()
    {
        TestDynamicSeasonSummariesNotesAndLookups();
        TestFormatReportDynamicSeatsSegmentAndIntegrity();
        TestJsonNullCommandTextSanitization();
        TestPausedObservationMismatchDoesNotRecount();
    }

    private static void TestDynamicSeasonSummariesNotesAndLookups()
    {
        string root = Path.Combine(Path.GetTempPath(), "luanshi-rev-sum-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var eng = new GameEngine(808);
            eng.State.GameId = "rev-alt-game";
            eng.State.ScenarioId = "eastern-corridor-v2";
            eng.State.Map = ReplaySession.BuildDefaultStaggeredHexMap();
            eng.State.Factions.Add(new FactionState { SeatId = "seat-north", Name = "Han", Controller = ControllerType.Llm, Prestige = 50 });
            eng.State.Factions.Add(new FactionState { SeatId = "seat-south", Name = "Wu", Controller = ControllerType.Llm, Prestige = 50 });
            eng.State.Cities.Add(new CityState { Id = "city-luoyang", Name = "Luoyang", OwnerSeatId = "seat-north", X = 2, Z = 2, Population = 6000, Food = 2000, Gold = 800, Garrison = 400, Morale = 75 });
            eng.State.Cities.Add(new CityState { Id = "city-jianye", Name = "Jianye", OwnerSeatId = "seat-south", X = 22, Z = 14, Population = 6000, Food = 2000, Gold = 800, Garrison = 400, Morale = 75 });
            eng.State.Cities.Add(new CityState { Id = "city-unseen", Name = "Silent Fort", OwnerSeatId = null, X = 12, Z = 8, Population = 3000, Food = 500, Gold = 200, Garrison = 200, Morale = 60 });
            eng.State.Armies.Add(new ArmyState { Id = "army-han-1", Name = "Han Guard", OwnerSeatId = "seat-north", X = 3, Z = 2, Troops = 1000, Morale = 80, UnitType = UnitTypes.Infantry });
            eng.State.Armies.Add(new ArmyState { Id = "army-wu-1", Name = "Wu Guard", OwnerSeatId = "seat-south", X = 21, Z = 14, Troops = 1000, Morale = 80, UnitType = UnitTypes.Infantry });
            eng.BeginSeason();

            string cfgPath = Path.Combine(root, "cfg.json");
            File.WriteAllText(cfgPath, "{\"provider\":\"fake\",\"enable_deliberation\":true,\"enable_manual_lookup\":true,\"enable_personas\":false,\"spatial_context\":\"rich\",\"max_inquiries_per_turn\":3,\"max_inquiries_per_session\":8,\"max_requests_per_turn\":6,\"max_actions_per_turn\":2,\"max_total_requests\":20,\"max_prompt_chars\":80000}");
            LlmConfig cfg = LlmConfig.LoadFromFile(cfgPath);

            var fake = new FakeLlmTransport();
            // Han: manual_lookup, strategic note, levy_tax, end_turn
            fake.EnqueueSuccess("{\"tool\":\"manual_lookup\",\"topic\":\"morale\"}");
            fake.EnqueueSuccess("{\"note\":\"Hold northern pass until harvest\"}");
            fake.EnqueueSuccess("{\"type\":\"levy_tax\",\"target_id\":\"city-luoyang\",\"summary\":\"Tax Luoyang\",\"reason\":\"Build gold\"}");
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"Han done\",\"reason\":\"Done\"}");
            // Wu: search_history, strategic note, end_turn
            fake.EnqueueSuccess("{\"tool\":\"search_history\",\"query\":\"Luoyang\",\"limit\":3}");
            fake.EnqueueSuccess("{\"note\":\"Scout eastern river bank\"}");
            fake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"Wu waits\",\"reason\":\"Wait\"}");

            var rec = new LlmRunRecorder(root);
            var runner = new LlmTurnRunner(fake, cfg, rec);
            var spec = new SpectatorSession(eng, runner, 1, 808, rec);
            rec.WriteReplayBootstrap(eng, 808, cfg, "rev-check", "spectator", 1);
            spec.Start();
            while (spec.State == SpectatorState.Running) { spec.Tick(); Thread.Sleep(1); }
            SpectatorSummary.Write(root, spec, cfg, fake, runner);

            string runId = runner.RunId;
            ReplayLoader.TryResolveRunFiles(runId, root, out string rs, out string rj, out string re, out string rb, out _);
            ReplayBundle bundle = ReplayLoader.Load(rs, rj, re, runId, rb);

            var sums = ReplaySeasonSummaryBuilder.Build(bundle);
            Check(sums.Count == 1 && sums[0].Sides != null && sums[0].Sides.Count == 2,
                $"[DEMO-PRES] dynamic season summary builds 2 scenario sides without Wei/Shu (got {sums.Count} seasons / {sums[0].Sides?.Count ?? -1} sides)");

            var han = sums[0].Sides[0];
            var wu = sums[0].Sides[1];
            Check(han.SeatId == "seat-north" && han.Faction == "Han"
                  && han.Notes == 1 && han.InvalidRequests == 0 && han.Lookups == 1
                  && han.AcceptedActions == 1 && han.ActionCountsSummary.Contains("notes 1"),
                $"[DEMO-PRES] strategic note not counted as invalid and manual_lookup count remains 1 (inv={han.InvalidRequests}, notes={han.Notes}, lookups={han.LookupsDisplay}, summary='{han.ActionCountsSummary}')");
            Check(wu.SeatId == "seat-south" && wu.Faction == "Wu"
                  && wu.Notes == 1 && wu.InvalidRequests == 0 && wu.Lookups == 0 && wu.LookupsDisplay == "0",
                $"[DEMO-PRES] search_history + strategic note leave lookups=0 and invalid=0 (inv={wu.InvalidRequests}, notes={wu.Notes}, lookups={wu.LookupsDisplay})");

            // Check that replay finishes, FormatReport prints Han/Wu (not Wei/Shu), and masks city-unseen in locked seat view.
            var replay = new ReplaySession(bundle);
            replay.RunToCompletion();
            ReplayComparisonReport rpt = replay.FinalReport;
            string reportTxt = rpt.FormatReport();
            Check(reportTxt.Contains("Han:") && reportTxt.Contains("Wu:")
                  && !reportTxt.Contains("Wei:") && !reportTxt.Contains("Shu:")
                  && reportTxt.Contains("Snapshot Integrity: verified")
                  && reportTxt.Contains("OVERALL RAW VERIFICATION: PASS (RAW EXACT & SNAPSHOT VERIFIED)"),
                "[DEMO-PRES] FormatReport uses dynamic Han/Wu labels, includes Snapshot Integrity, and prints full verified pass");

            string unseenInHan = DemoEvidenceFormatter.FormatUnverifiedEntitiesDetail(rpt, "seat-north");
            string unseenInActing = DemoEvidenceFormatter.FormatUnverifiedEntitiesDetail(rpt, null);
            Check(!unseenInHan.Contains("city-unseen") && unseenInHan.Contains("1 unseen neutral entity hidden")
                  && unseenInActing.Contains("city-unseen"),
                $"[DEMO-PRES] unseen neutral entity 'city-unseen' hidden in locked seat view (han='{unseenInHan}', acting='{unseenInActing}')");

            string maskWin = DemoDisclosurePolicy.ResolveCardOutcome(true, true, "Accepted by engine", out bool okWin);
            string maskFail = DemoDisclosurePolicy.ResolveCardOutcome(true, false, "Rejected by engine: invalid", out bool okFail);
            Check(maskWin == maskFail && okWin && okFail && maskWin == DemoDisclosurePolicy.MaskedOpponentOutcome,
                "[DEMO-PRES] masked opponent card outcome wording and status tone are identical regardless of success or failure");

            // Records whose JSONL command_json was null must NOT yield "LuanShi.Engine.JsonNull".
            bool anyJsonNull = false;
            foreach (var r in bundle.Requests)
                if (!string.IsNullOrEmpty(r.CommandJson) && r.CommandJson.IndexOf("JsonNull", StringComparison.Ordinal) >= 0)
                    anyJsonNull = true;
            Check(!anyJsonNull, "[DEMO-PRES] ReplayLoader converts JSON null command_json to empty/unavailable, never JsonNull");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static void TestFormatReportDynamicSeatsSegmentAndIntegrity()
    {
        var incompleteRpt = new ReplayComparisonReport
        {
            RunId = "alt-run",
            Seed = 99,
            BalanceProfileKey = "standard",
            SeasonsVerified = 1,
            TotalRequests = 3,
            RawExactMatch = true,
            IsIncompleteRun = true,
            SnapshotIntegrityVerified = true,
            SnapshotIntegrityStatus = "verified (initial_map_sha256 & initial_world_sha256 matched)",
            FinalRecordedSeason = 1,
            FinalRecordedSeatId = "seat-east",
            StopReason = "host_stopped",
            SeatScores = new[]
            {
                new ReplaySeatComparisonScore
                {
                    SeatId = "seat-east",
                    Faction = "Yan",
                    ActualScore = new ReplaySeatScore { SeatId = "seat-east", Faction = "Yan", Food = 400, Gold = 250, Population = 3000, Garrison = 500 },
                    ExpectedScore = null
                }
            }
        };
        string incText = incompleteRpt.FormatReport();
        Check(incText.Contains("Yan:  Food 400 (exp unknown, delta unknown)")
              && !incText.Contains("Wei:") && !incText.Contains("Shu:")
              && incText.Contains("RECORDED SEGMENT MATCHED — STOPPED EARLY (INCOMPLETE MATCH)")
              && !incText.Contains("OVERALL RAW VERIFICATION: PASS"),
            "[DEMO-PRES] FormatReport distinguishes incomplete matched segment from PASS and marks unestablished expected scores unknown");

        var unverifiedHashRpt = new ReplayComparisonReport
        {
            RunId = "alt-run-nohash",
            Seed = 99,
            BalanceProfileKey = "standard",
            SeasonsVerified = 1,
            TotalRequests = 2,
            RawExactMatch = true,
            IsIncompleteRun = false,
            SnapshotIntegrityVerified = false,
            SnapshotIntegrityStatus = "snapshot integrity not verified (missing initial_map_sha256)",
            SeatScores = Array.Empty<ReplaySeatComparisonScore>()
        };
        string unvText = unverifiedHashRpt.FormatReport();
        Check(unvText.Contains("Snapshot Integrity: snapshot integrity not verified")
              && unvText.Contains("Seat comparison: unavailable")
              && unvText.Contains("RECORDED SEGMENT MATCHED — SNAPSHOT INTEGRITY NOT VERIFIED")
              && !unvText.Contains("OVERALL RAW VERIFICATION: PASS"),
            "[DEMO-PRES] FormatReport distinguishes unverified snapshot integrity from PASS and marks empty scoreboards unavailable");
    }

    private static void TestJsonNullCommandTextSanitization()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "luanshi-jsonnull-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            const string runId = "run-jsonnull-test";
            string sFile = Path.Combine(tempDir, $"pilot-{runId}-summary.json");
            string jFile = Path.Combine(tempDir, $"{runId}.jsonl");
            string eFile = Path.Combine(tempDir, $"{runId}-exchanges.ndjson");
            string bFile = Path.Combine(tempDir, $"{runId}-bootstrap.json");
            var bEng = new GameEngine(42);
            bEng.State.GameId = "jsonnull-game";
            bEng.State.ScenarioId = "jsonnull-scen";
            bEng.State.Map = ReplaySession.BuildDefaultStaggeredHexMap();
            bEng.State.Factions.Add(new FactionState { SeatId = "seat-north", Name = "Han", Controller = ControllerType.Llm, Prestige = 50 });
            bEng.State.Cities.Add(new CityState { Id = "city-luoyang", Name = "Luoyang", OwnerSeatId = "seat-north", X = 2, Z = 2, Population = 6000, Food = 2000, Gold = 800, Garrison = 400, Morale = 75 });
            bEng.BeginSeason();
            File.WriteAllText(bFile, ReplayBootstrap.BuildJson(bEng, 42, runId, new LlmConfig { Provider = "fake", Model = "fake" }, "rev", "spectator", 1));
            File.WriteAllText(sFile, $"{{\"run_id\":\"{runId}\",\"seed\":42,\"requests\":1,\"seasons_played\":1}}");
            File.WriteAllText(jFile, $"{{\"run_id\":\"{runId}\",\"seed\":42,\"seat_id\":\"seat-north\",\"turn_token\":1,\"season\":1,\"request_index\":1,\"total_requests\":1,\"raw_model_text\":\"{{\\\"note\\\":\\\"Wait\\\"}}\",\"parse_ok\":true,\"command_json\":null,\"result_ok\":null,\"observation_hash\":\"h\"}}\n");
            File.WriteAllText(eFile, $"{{\"run_id\":\"{runId}\",\"seat_id\":\"seat-north\",\"season\":1,\"request_index\":1,\"exchange_event\":\"request\",\"request\":{{\"user\":\"u\"}}}}\n"
                + $"{{\"run_id\":\"{runId}\",\"seat_id\":\"seat-north\",\"season\":1,\"request_index\":1,\"exchange_event\":\"result\",\"response\":{{\"content_text\":\"{{\\\"note\\\":\\\"Wait\\\"}}\"}}}}\n");

            ReplayBundle loaded = ReplayLoader.Load(sFile, jFile, eFile, runId, bFile);
            string cmd = loaded.Requests[0].CommandJson;
            string ev = DemoEvidenceFormatter.FormatReplayEvidence(new ReplayEvidenceInput
            {
                Tag = "APPLIED REQUEST",
                Season = 1,
                SeatId = "seat-north",
                CommandJson = cmd,
                OutcomeLabel = "Saved private strategic note"
            });
            string specEv = DemoEvidenceFormatter.FormatSpectatorEvidence(new SpectatorEvidenceInput
            {
                MaskForeign = false,
                RecordSeatId = "seat-north",
                CommandJson = "LuanShi.Engine.JsonNull",
                OutcomeLabel = "Saved private strategic note"
            });
            Check(string.IsNullOrEmpty(cmd)
                  && ev.Contains("Command JSON: unavailable") && !ev.Contains("JsonNull")
                  && specEv.Contains("Command JSON: unavailable") && !specEv.Contains("JsonNull"),
                "[DEMO-PRES] JsonNull never renders as command text in replay or spectator evidence");
            Check(JsonNull.Instance.ToString() == "null",
                "[DEMO-PRES] JsonNull.ToString() returns 'null' instead of C# type name");
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    private static void TestPausedObservationMismatchDoesNotRecount()
    {
        var bundle = new ReplayBundle
        {
            Summary = new ReplaySummaryData
            {
                RunId = ReplayLoader.VerifiedDemoRunId,
                Seed = 12345,
                SeasonsPlanned = 2,
                SeasonsPlayed = 1,
                State = "Paused",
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

        var session = new ReplaySession(bundle) { PauseOnDivergence = true };
        bool first = session.StepRequest();
        bool second = session.StepRequest();
        session.Play();
        session.Tick(1.0f);

        Check(!first && !second
              && session.State == ReplayState.Paused
              && session.CurrentRequestIndex == 0
              && session.ObservationHashMismatches == 1
              && session.ObservationHashDiscrepancies.Count == 1,
            $"[DEMO-PRES] paused strict observation mismatch refuses silent bypass without recounting same request (mismatches={session.ObservationHashMismatches}, discs={session.ObservationHashDiscrepancies.Count}, idx={session.CurrentRequestIndex})");
    }
}
