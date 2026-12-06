using System;
using System.Collections.Generic;
using System.Text;

namespace LuanShi.Engine
{
    public sealed partial class ReplaySession
    {
        public ReplayProviderProvenance ProviderProvenance
            => ReplayProviderProvenanceCheck.Assess(_bundle);

        public string GetDisplayedSummarySnapshot()
        {
            var sb = new StringBuilder(512);
            ReplayProviderProvenance prov = ProviderProvenance;
            string seat = _currentSeatId ?? (_engine?.State?.Factions?.Count > 0 ? _engine.State.Factions[0].SeatId : "-");
            string modePrefix = prov.IsFakeOrScripted ? "OFFLINE REPLAY [FAKE / SCRIPTED]"
                : (prov.IsUnknown ? "OFFLINE REPLAY [Provider unknown]" : "OFFLINE REPLAY");
            sb.AppendLine($"{modePrefix}  |  Season {_currentSeason}/{_totalSeasons}  |  {HonestStatusLabel} (viewing {seat})");
            sb.AppendLine($"Provider: {prov.DisplayLabel}");
            if (StoppedEarlyInRecording && !string.IsNullOrEmpty(_stopReason))
                sb.AppendLine($"Stop reason: {_stopReason}");
            sb.AppendLine($"Zero API calls  |  Req {_currentRequestIndex}/{_totalRequests}  |  Obs matched {_observationHashesMatched}/{_currentRequestIndex}  |  Action mismatches {_actionOutcomeMismatches}");

            var scores = CurrentScores();
            for (int i = 0; i < scores.Count; i++)
            {
                ReplaySeatScore sc = scores[i];
                if (sc == null) continue;
                string g = FormatScoreField(sc, "gold", sc.Gold);
                string f = FormatScoreField(sc, "food", sc.Food);
                string p = FormatScoreField(sc, "population", sc.Population);
                string gar = FormatScoreField(sc, "garrison", sc.Garrison);
                sb.AppendLine($"{sc.Faction ?? sc.SeatId}: Gold {g} Food {f} Pop {p} Gar {gar}");
            }

            if (_isCompleted && _finalReport != null)
            {
                if (_finalReport.SeatScores != null)
                {
                    foreach (var ss in _finalReport.SeatScores)
                    {
                        if (ss?.ActualScore == null || ss.ExpectedScore == null) continue;
                        int dG = ss.ActualScore.Gold - ss.ExpectedScore.Gold;
                        int dF = ss.ActualScore.Food - ss.ExpectedScore.Food;
                        sb.AppendLine($"{ss.Faction ?? ss.SeatId} Summary G:{ss.ExpectedScore.Gold} ({(dG >= 0 ? "+" : "")}{dG}) F:{ss.ExpectedScore.Food} ({(dF >= 0 ? "+" : "")}{dF})");
                    }
                }
            }

            var rec = CurrentRequestRecord;
            string seatId = rec != null ? rec.SeatId : seat;
            sb.AppendLine($"Current Turn: {seatId} ({CurrentPersonaId})");
            sb.AppendLine(FormatSnapshotRequestLine(rec));

            if (_isCompleted)
            {
                string verLabel = _finalReport != null
                    ? DemoEvidenceFormatter.FormatVerificationHeadline(_finalReport, StoppedEarlyInRecording || _finalReport.IsIncompleteRun)
                    : "UNAVAILABLE";
                sb.AppendLine("VERIFICATION: " + verLabel);
                sb.AppendLine("Snapshot integrity: " + (_finalReport?.SnapshotIntegrityStatus ?? "unavailable"));
                int dirObs = _finalReport != null ? _finalReport.DirectObservationMatched : 0;
                int dirCount = _finalReport != null ? _finalReport.DirectObservationCount : 0;
                int cmdInf = _finalReport != null ? _finalReport.CommandInferredMatched : 0;
                int cmdCount = _finalReport != null ? _finalReport.CommandInferredCount : 0;
                int unverified = _finalReport != null ? _finalReport.UnverifiedSceneSetupCount : 0;
                sb.AppendLine($"Obs: {_observationHashesMatched}/{_totalRequests}  |  Accepted: {_acceptedActionsReplayed}/{_expectedAcceptedActions} (Engine rejected: {_engineRejectionsReplayed}/{_expectedEngineRejections}, Invalid/empty reply: {_invalidResponsesReplayed}/{_expectedInvalidResponses}, Provider failure: {_providerFailuresReplayed}/{_expectedProviderFailures}, Mismatch: {_actionOutcomeMismatches})  |  Positions: {dirObs}/{dirCount} obs, {cmdInf}/{cmdCount} cmd-inferred, {unverified} unverified (fog/setup)");
            }
            return sb.ToString().TrimEnd();
        }

        private static string FormatSnapshotRequestLine(ReplayRequestRecord rec)
        {
            string desc = DescribeRequestAction(rec);
            if (rec == null) return "Action: " + desc;
            if (!string.IsNullOrEmpty(rec.InquiryTool)) return "Inquiry: " + desc;
            if (rec.IsStrategicNote) return "Note: " + desc;
            if (rec.IsProviderFailure || rec.IsEmptyResponse || !rec.ParseOk)
                return "Reply (not executed): " + desc;
            return "Action: " + desc;
        }

        private void GenerateComparisonReport()
        {
            var rawMismatches = new List<string>();
            bool allSeasonsExact = true, finalSeasonExact = true;
            int weiFinalFood = 0, weiFinalGold = 0, weiFinalPop = 0, weiFinalGar = 0;
            int weiExpFood = 0, weiExpGold = 0, weiExpPop = 0, weiExpGar = 0;
            int shuFinalFood = 0, shuFinalGold = 0, shuFinalPop = 0, shuFinalGar = 0;
            int shuExpFood = 0, shuExpGold = 0, shuExpPop = 0, shuExpGar = 0;
            ReplaySeatScore weiExpScoreObj = null, shuExpScoreObj = null;
            ReplaySeatScore weiActScoreObj = null, shuActScoreObj = null;
            var seatScores = new List<ReplaySeatComparisonScore>();

            var seasonsSet = new SortedSet<int>();
            if (_bundle.Bootstrap == null)
            {
                int played = _bundle.Summary != null ? _bundle.Summary.SeasonsPlayed : 0;
                int planned = _bundle.Summary != null ? _bundle.Summary.SeasonsPlanned : 0;
                for (int s = 1; s <= Math.Max(played, planned); s++) seasonsSet.Add(s);
                if (_bundle.Summary?.Turns != null) foreach (var t in _bundle.Summary.Turns) if (t.Season > 0) seasonsSet.Add(t.Season);
                if (_bundle.Requests != null) foreach (var r in _bundle.Requests) if (r.Season > 0) seasonsSet.Add(r.Season);
            }
            if (_bundle.Summary?.Scoreboards != null)
                foreach (var sb in _bundle.Summary.Scoreboards)
                    if (sb.Season > 0 && sb.Scores != null && sb.Scores.Count > 0) seasonsSet.Add(sb.Season);
            foreach (var sb in _replayedScores) if (sb.Season > 0) seasonsSet.Add(sb.Season);
            var expectedSeasons = new List<int>(seasonsSet);

            var seatsList = new List<string>();
            void AddSeat(string s) { if (!string.IsNullOrEmpty(s) && !seatsList.Contains(s)) seatsList.Add(s); }
            if (_engine?.State?.Factions != null) foreach (var f in _engine.State.Factions) AddSeat(f.SeatId);
            if (_bundle.Requests != null) foreach (var r in _bundle.Requests) AddSeat(r.SeatId);
            if (_bundle.Summary?.Turns != null) foreach (var t in _bundle.Summary.Turns) AddSeat(t.SeatId);
            if (_bundle.Summary?.Scoreboards != null)
                foreach (var sb in _bundle.Summary.Scoreboards)
                    if (sb.Scores != null) foreach (var sc in sb.Scores) AddSeat(sc.SeatId);

            int finalSeasonNum = expectedSeasons.Count > 0
                ? expectedSeasons[expectedSeasons.Count - 1]
                : (_replayedScores.Count > 0 ? _replayedScores[_replayedScores.Count - 1].Season : 0);

            bool noCompletedSeasonsIncomplete = _isIncompleteRun
                && _bundle.Bootstrap != null
                && _bundle.Summary != null
                && _bundle.Summary.Scoreboards != null
                && _bundle.Summary.SeasonsPlayed == 0
                && expectedSeasons.Count == 0
                && _replayedScores.Count == 0;

            if (!noCompletedSeasonsIncomplete && (_bundle.Summary == null || _bundle.Summary.Scoreboards == null || expectedSeasons.Count == 0))
            { allSeasonsExact = false; finalSeasonExact = false; rawMismatches.Add("Missing summary scoreboards"); }
            if (seatsList.Count == 0) { allSeasonsExact = false; finalSeasonExact = false; }

            bool finalSeasonVerified = noCompletedSeasonsIncomplete;
            int finalSeasonSeatsVerified = noCompletedSeasonsIncomplete ? seatsList.Count : 0;

            for (int sIdx = 0; sIdx < expectedSeasons.Count; sIdx++)
            {
                int seasonNum = expectedSeasons[sIdx];
                ReplaySeasonScoreboard actualSb = null;
                foreach (var sb in _replayedScores) if (sb.Season == seasonNum) { actualSb = sb; break; }
                ReplaySeasonScoreboard expSb = null;
                if (_bundle.Summary?.Scoreboards != null)
                    foreach (var sb in _bundle.Summary.Scoreboards) if (sb.Season == seasonNum) { expSb = sb; break; }

                if (actualSb == null || expSb == null || expSb.Scores == null)
                {
                    allSeasonsExact = false; if (seasonNum == finalSeasonNum) finalSeasonExact = false;
                    rawMismatches.Add($"Season {seasonNum}: missing {(expSb == null ? "expected summary" : "replayed")} season scoreboard");
                    continue;
                }

                for (int stIdx = 0; stIdx < seatsList.Count; stIdx++)
                {
                    string seatId = seatsList[stIdx];
                    ReplaySeatScore actScore = null;
                    if (actualSb.Scores != null)
                        foreach (var sc in actualSb.Scores) if (string.Equals(sc.SeatId, seatId, StringComparison.Ordinal)) { actScore = sc; break; }
                    ReplaySeatScore expScore = null;
                    foreach (var sc in expSb.Scores) if (string.Equals(sc.SeatId, seatId, StringComparison.Ordinal)) { expScore = sc; break; }

                    if (actScore == null || expScore == null)
                    {
                        allSeasonsExact = false; if (seasonNum == finalSeasonNum) finalSeasonExact = false;
                        rawMismatches.Add($"Season {seasonNum} {seatId}: missing faction scoreboard entry in {(expScore == null ? "summary" : "replayed state")}");
                        continue;
                    }

                    if ((expScore.MissingFields != null && expScore.MissingFields.Count > 0) || string.IsNullOrEmpty(expScore.SeatId) || string.IsNullOrEmpty(expScore.Faction))
                    {
                        allSeasonsExact = false; if (seasonNum == finalSeasonNum) finalSeasonExact = false;
                        string missingList = expScore.MissingFields != null && expScore.MissingFields.Count > 0 ? string.Join(",", expScore.MissingFields) : "seat_id/faction";
                        rawMismatches.Add($"Season {seasonNum} {seatId}: incomplete scoreboard entry in summary (missing: {missingList})");
                    }

                    int dGold = actScore.Gold - expScore.Gold, dFood = actScore.Food - expScore.Food;
                    int dPop = actScore.Population - expScore.Population, dGar = actScore.Garrison - expScore.Garrison;
                    int dCities = actScore.Cities - expScore.Cities;
                    bool factionMatch = string.Equals(actScore.Faction, expScore.Faction, StringComparison.Ordinal);

                    if (dGold != 0 || dFood != 0 || dPop != 0 || dGar != 0 || dCities != 0 || !factionMatch)
                    {
                        allSeasonsExact = false; if (seasonNum == finalSeasonNum) finalSeasonExact = false;
                        rawMismatches.Add($"Season {seasonNum} {actScore.SeatId} ({actScore.Faction}): Gold delta={dGold} (act={actScore.Gold}, exp={expScore.Gold}), Food delta={dFood} (act={actScore.Food}, exp={expScore.Food}), Pop delta={dPop}, Gar delta={dGar}, Cities delta={dCities}{(factionMatch ? "" : $", Faction mismatch: act='{actScore.Faction}', exp='{expScore.Faction}'")}");
                    }

                    if (seasonNum == finalSeasonNum)
                    {
                        finalSeasonSeatsVerified++;
                        seatScores.Add(new ReplaySeatComparisonScore
                        {
                            SeatId = actScore.SeatId,
                            Faction = !string.IsNullOrEmpty(actScore.Faction) ? actScore.Faction : (expScore.Faction ?? actScore.SeatId),
                            ActualScore = actScore,
                            ExpectedScore = expScore
                        });
                        if (string.Equals(actScore.SeatId, "seat-0", StringComparison.Ordinal))
                        {
                            weiFinalFood = actScore.Food; weiFinalGold = actScore.Gold; weiFinalPop = actScore.Population; weiFinalGar = actScore.Garrison;
                            weiExpFood = expScore.Food; weiExpGold = expScore.Gold; weiExpPop = expScore.Population; weiExpGar = expScore.Garrison;
                            weiExpScoreObj = expScore; weiActScoreObj = actScore;
                        }
                        else if (string.Equals(actScore.SeatId, "seat-1", StringComparison.Ordinal))
                        {
                            shuFinalFood = actScore.Food; shuFinalGold = actScore.Gold; shuFinalPop = actScore.Population; shuFinalGar = actScore.Garrison;
                            shuExpFood = expScore.Food; shuExpGold = expScore.Gold; shuExpPop = expScore.Population; shuExpGar = expScore.Garrison;
                            shuExpScoreObj = expScore; shuActScoreObj = actScore;
                        }
                    }
                }
                if (seasonNum == finalSeasonNum) finalSeasonVerified = true;
            }

            if (!finalSeasonVerified || finalSeasonSeatsVerified < seatsList.Count)
            { finalSeasonExact = false; allSeasonsExact = false; }

            ParseLoggedPositions(out var observedEntities, out var inferredMoves);
            var checks = new List<ReplayPositionCheck>();
            int directCount = 0, directMatched = 0, cmdCount = 0, cmdMatched = 0, unverifiedCount = 0;

            var allEntities = new List<(string id, string kind, string owner, int actX, int actZ)>();
            foreach (var c in _engine.State.Cities) allEntities.Add((c.Id, "city", c.OwnerSeatId, c.X, c.Z));
            foreach (var t in _engine.State.WatchTowers) allEntities.Add((t.Id, "tower", t.OwnerSeatId, t.X, t.Z));
            foreach (var a in _engine.State.Armies) allEntities.Add((a.Id, "army", a.OwnerSeatId, a.X, a.Z));

            foreach (var ent in allEntities)
            {
                ReplayPositionCheck pc;
                if (!observedEntities.TryGetValue(ent.id, out var obs))
                {
                    unverifiedCount++;
                    pc = new ReplayPositionCheck {
                        EntityId = ent.id, EntityKind = ent.kind, OwnerSeatId = ent.owner,
                        ExpectedX = null, ExpectedZ = null, ActualX = ent.actX, ActualZ = ent.actZ,
                        Matched = false, VerifiedByLogs = false, VerificationKind = ReplayPositionVerificationKind.UnverifiedSceneSetup,
                        VerificationBasis = "unverified scene setup (never in logged observations)", Note = "Entity outside logged seat observations"
                    };
                }
                else if (ent.kind == "army" && TryRecordedCaptureHex(ent.id, ent.owner, obs.reqOrder,
                             out int capX, out int capZ, out string capAction, out string capBasis))
                {
                    // The last observation precedes the assault; the recording shows the assault captured, so the
                    // army is expected on the city tile. Any other hex is still a mismatch.
                    cmdCount++;
                    bool matched = ent.actX == capX && ent.actZ == capZ;
                    if (matched) cmdMatched++;
                    pc = new ReplayPositionCheck {
                        EntityId = ent.id, EntityKind = ent.kind, OwnerSeatId = ent.owner,
                        ExpectedX = capX, ExpectedZ = capZ, ActualX = ent.actX, ActualZ = ent.actZ,
                        Matched = matched, VerifiedByLogs = true, VerificationKind = ReplayPositionVerificationKind.AcceptedCommandInference,
                        VerificationBasis = "recorded capture: " + capBasis,
                        Note = $"Observed at ({obs.x},{obs.z}) in turn {obs.turn} req {obs.req}, then took the city at ({capX},{capZ}) by accepted command {capAction}; no post-action observation in JSONL"
                    };
                }
                else if (inferredMoves.TryGetValue(ent.id, out var move) && move.reqOrder >= obs.reqOrder)
                {
                    cmdCount++;
                    bool matched = ent.actX == move.x && ent.actZ == move.z;
                    if (matched) cmdMatched++;
                    pc = new ReplayPositionCheck {
                        EntityId = ent.id, EntityKind = ent.kind, OwnerSeatId = ent.owner,
                        ExpectedX = move.x, ExpectedZ = move.z, ActualX = ent.actX, ActualZ = ent.actZ,
                        Matched = matched, VerifiedByLogs = true, VerificationKind = ReplayPositionVerificationKind.AcceptedCommandInference,
                        VerificationBasis = $"accepted command {move.actionId}",
                        Note = $"Observed at ({obs.x},{obs.z}) in turn {obs.turn} req {obs.req}, then moved to ({move.x},{move.z}) by accepted command {move.actionId}; no post-action observation in JSONL"
                    };
                }
                else
                {
                    directCount++;
                    bool matched = ent.actX == obs.x && ent.actZ == obs.z;
                    if (matched) directMatched++;
                    pc = new ReplayPositionCheck {
                        EntityId = ent.id, EntityKind = ent.kind, OwnerSeatId = ent.owner,
                        ExpectedX = obs.x, ExpectedZ = obs.z, ActualX = ent.actX, ActualZ = ent.actZ,
                        Matched = matched, VerifiedByLogs = true, VerificationKind = ReplayPositionVerificationKind.DirectObservation,
                        VerificationBasis = $"observation (turn {obs.turn}, req {obs.req})", Note = ""
                    };
                }
                checks.Add(pc);
            }

            bool rawExact = _observationHashMismatches == 0 && finalSeasonExact && allSeasonsExact
                            && _actionOutcomeMismatches == 0 && directMatched == directCount && cmdMatched == cmdCount
                            && _visibleMarchRuleEstablished && _assaultTroopRatioRuleEstablished
                            && _fourFrontiersScoreRuleEstablished;

            bool isLegacyFiveSeasonDemo = _bundle.Bootstrap == null
                && (_bundle.Summary == null || string.IsNullOrEmpty(_bundle.Summary.RunId)
                    || string.Equals(_bundle.Summary.RunId, ReplayLoader.VerifiedDemoRunId, StringComparison.Ordinal));
            string[] fpNotes = isLegacyFiveSeasonDemo
                ? new[]
                {
                    "In Season 1 EndSeason, city tax is calculated as (int)(Population * 0.01f).",
                    "With Season 1 starting population 9000, 9000 * 0.01f evaluates to 89 in Unity Mono (F64 CIL evaluation stack) vs 90 in .NET CoreCLR (F32 native single precision), producing +1 gold across S1-S5 for both Wei and Shu (Wei final gold 1742 vs 1741, Shu final gold 1249 vs 1248).",
                    "In Season 1 EndSeason, city food consumption/harvest is (int)(9000 * 0.02f + 50f) = 230 in CoreCLR F32 vs 229 in Mono F64 (-1 food for Wei in S1-S4: 1111 vs 1112, 866 vs 867, 1089 vs 1090, 574 vs 575).",
                    "In Season 5, (int)(300f * 1.6f * 0.7f) evaluates to 336 in CoreCLR vs 335 in Mono, exactly offsetting the -1 food delta so Season 5 final Wei food matches 100% exactly (243 vs 243).",
                    "All population, garrison, and city values match 100% exactly across all 5 seasons.",
                    "Raw observation hashes differ in Seasons 2-5 (10/44 matched, 34 mismatches) due to the Season 1 +1 gold / -1 food float truncation carryover in serialized city state and city_resolved event payloads.",
                    "A separate standalone Unity Mono CLI executable (MonoBleedingEdge/bin/mono.exe against unityjit-win32) matched this run (44/44 hashes, 0 resource deltas), confirming the (int)(9000 * 0.01f) F64-vs-F32 truncation cause, but that separate Mono executable is not an interactive Unity Editor Play Mode result."
                }
                : Array.Empty<string>();

            bool snapshotVerified = _bundle.Bootstrap != null && _bundle.Bootstrap.SnapshotIntegrityVerified;
            string snapshotStatus = _bundle.Bootstrap != null
                ? _bundle.Bootstrap.SnapshotIntegrityStatus
                : "snapshot integrity not verified (no bootstrap snapshot)";

            var deps = new List<string>();
            if (_bundle.Bootstrap != null)
            {
                deps.Add($"Replay bootstrap ({ReplayBootstrap.Schema}): seed={_bundle.Bootstrap.Seed}, scenario={_bundle.Bootstrap.ScenarioId ?? "default"}, profile={_bundle.Bootstrap.BalanceProfile?.Key ?? "unknown"}.");
                deps.Add($"Snapshot integrity: {snapshotStatus}.");
                deps.Add($"Command schemas enabled: attack={_allowAttack}, research={_allowResearch}, diplomacy={_allowDiplomacy}, garrison_conversion={_allowGarrisonConversion}, llm_visible_march_routes={_llmVisibleMarchRoutes}, engine_require_visible_march_routes={ReplayedVisibleMarchRoutes}, engine_require_assault_troop_ratio={ReplayedAssaultTroopRatio}.");
                if (_fourFrontiersScoreRuleProvenance != FourFrontiersScoreRuleProvenance.NotApplicable)
                    deps.Add($"FourFrontiers scoring rule: {ReplayedFourFrontiersScoreRule} (provenance={_fourFrontiersScoreRuleProvenance}).");
                if (_isIncompleteRun)
                    deps.Add($"Incomplete/paused run: stopped at Season {_currentSeason} ({_currentSeatId ?? "unknown"}), reason='{_stopReason ?? "unknown"}'. Final incomplete season was not rolled over.");
            }
            else if (isLegacyFiveSeasonDemo)
            {
                deps.Add($"Snapshot integrity: {snapshotStatus}.");
                deps.Add("RNG Seed 12345: EndSeason population growth sequence (rng.NextDouble() called per owned non-starving city).");
                deps.Add("easy-research balance profile: starting food 1500, gold 900, base harvest 300, 0.5x upkeep & domestic gold cost.");
                deps.Add("JIT Float Evaluation (Unity Mono F64 CIL stack vs .NET CoreCLR F32): at S1 pop=9000, (int)(9000*0.01f) is 89 in Mono F64 vs 90 in CoreCLR F32 (+1 gold).");
                deps.Add("MapData / Scene Setup: 26x17 staggered hex grid matching TBTK layout.");
                deps.Add("Neutral city-south (12,2) and watch-tower-1 (6,2): never in fog-of-war sight in JSONL; positions come from scene setup.");
                deps.Add("Rejection category and validator reason comparison (parse_failure vs engine_validation_failure + ResultError) is implemented; run-20261109082434809-51b7ebd5 itself contains 0 rejected actions (42 accepted + 2 voluntary end_turns).");
            }
            else
            {
                deps.Add($"Snapshot integrity: {snapshotStatus}.");
                deps.Add("Legacy/unbootstrapped bundle: initial world snapshot and exact setup provenance unavailable.");
            }

            _finalReport = new ReplayComparisonReport
            {
                RunId = _bundle.Summary?.RunId ?? "unknown",
                ScenarioId = _bundle.Summary?.ScenarioId ?? _bundle.Bootstrap?.ScenarioId,
                Seed = _bundle.Summary != null ? _bundle.Summary.Seed : 0,
                BalanceProfileKey = _bundle.Summary?.BalanceProfileKey ?? (_bundle.Bootstrap?.BalanceProfile?.Key ?? "unknown"),
                SetupSource = _bundle.SetupSource ?? (_bundle.Bootstrap != null ? "bootstrap" : "legacy_demo"),
                MapSource = _bundle.MapSource ?? (_bundle.Bootstrap != null ? "bootstrap" : "legacy_default_map"),
                SeasonsVerified = _replayedScores.Count,
                TotalRequests = _bundle.Requests.Count,
                ObservationHashesMatched = _observationHashesMatched,
                ObservationHashMismatches = _observationHashMismatches,
                ObservationHashDiscrepancies = _observationHashDiscrepancies,
                ExpectedAcceptedActions = _expectedAcceptedActions,
                AcceptedActionsReplayed = _acceptedActionsReplayed,
                ExpectedRejectedActions = _expectedRejectedActions,
                RejectedActionsReplayed = _rejectedActionsReplayed,
                ExpectedEngineRejections = _expectedEngineRejections,
                EngineRejectionsReplayed = _engineRejectionsReplayed,
                ExpectedInvalidResponses = _expectedInvalidResponses,
                InvalidResponsesReplayed = _invalidResponsesReplayed,
                ExpectedProviderFailures = _expectedProviderFailures,
                ProviderFailuresReplayed = _providerFailuresReplayed,
                UnexpectedRejections = _unexpectedRejections,
                UnexpectedAcceptances = _unexpectedAcceptances,
                RejectionReasonMismatches = _rejectionReasonMismatches,
                ActionOutcomeMismatches = _actionOutcomeMismatches,
                ActionDiscrepancies = _actionDiscrepancies,
                ExpectedVoluntaryEndTurns = _expectedVoluntaryEndTurns,
                VoluntaryEndTurnsReplayed = _voluntaryEndTurnsReplayed,
                WeiFinalFood = weiFinalFood, WeiFinalGold = weiFinalGold,
                WeiExpectedFood = weiExpFood, WeiExpectedGold = weiExpGold,
                WeiFinalPop = weiFinalPop, WeiExpectedPop = weiExpPop,
                WeiFinalGarrison = weiFinalGar, WeiExpectedGarrison = weiExpGar,
                WeiExpectedScore = weiExpScoreObj, WeiFinalScore = weiActScoreObj,
                ShuFinalFood = shuFinalFood, ShuFinalGold = shuFinalGold,
                ShuExpectedFood = shuExpFood, ShuExpectedGold = shuExpGold,
                ShuFinalPop = shuFinalPop, ShuExpectedPop = shuExpPop,
                ShuFinalGarrison = shuFinalGar, ShuExpectedGarrison = shuExpGar,
                ShuExpectedScore = shuExpScoreObj, ShuFinalScore = shuActScoreObj,
                FinalScoreboardExactMatch = finalSeasonExact,
                AllSeasonsScoreboardExactMatch = allSeasonsExact,
                RawScoreboardMismatches = rawMismatches,
                DirectObservationCount = directCount,
                DirectObservationMatched = directMatched,
                CommandInferredCount = cmdCount,
                CommandInferredMatched = cmdMatched,
                UnverifiedSceneSetupCount = unverifiedCount,
                PositionChecks = checks,
                ProposedFloatingPointNotes = fpNotes,
                DisclosedDependencies = deps.ToArray(),
                IsIncompleteRun = _isIncompleteRun,
                StopReason = _stopReason,
                FinalRecordedSeason = _currentSeason,
                FinalRecordedSeatId = _currentSeatId,
                VisibleMarchRuleProvenance = _visibleMarchRuleProvenance,
                VisibleMarchRuleEstablished = _visibleMarchRuleEstablished,
                VisibleMarchRuleNote = _visibleMarchRuleNote,
                AssaultTroopRatioProvenance = _assaultTroopRatioProvenance,
                AssaultTroopRatioRuleEstablished = _assaultTroopRatioRuleEstablished,
                EstablishedAssaultTroopRatio = _establishedAssaultTroopRatio,
                AssaultTroopRatioRuleNote = _assaultTroopRatioRuleNote,
                FourFrontiersScoreRuleProvenance = _fourFrontiersScoreRuleProvenance,
                FourFrontiersScoreRuleEstablished = _fourFrontiersScoreRuleEstablished,
                EstablishedFourFrontiersScoreRule = _establishedFourFrontiersScoreRule,
                FourFrontiersScoreRuleNote = _fourFrontiersScoreRuleNote,
                RawExactMatch = rawExact,
                SnapshotIntegrityVerified = snapshotVerified,
                SnapshotIntegrityStatus = snapshotStatus,
                SeatScores = seatScores
            };
        }

        private void ParseLoggedPositions(
            out Dictionary<string, (int x, int z, int turn, int req, int reqOrder)> observedEntities,
            out Dictionary<string, (int x, int z, string actionId, int reqOrder)> inferredMoves)
        {
            observedEntities = new Dictionary<string, (int x, int z, int turn, int req, int reqOrder)>(StringComparer.Ordinal);
            inferredMoves = new Dictionary<string, (int x, int z, string actionId, int reqOrder)>(StringComparer.Ordinal);

            for (int i = 0; i < _bundle.Requests.Count; i++)
            {
                var req = _bundle.Requests[i];
                if (!string.IsNullOrEmpty(req.ObservationJson) &&
                    StrictJson.TryParseLenientNumbers(req.ObservationJson, out JsonNode obsNode, out _) &&
                    obsNode is JsonObject obsObj)
                {
                    ExtractEntitiesFromObsArray(obsObj, "cities", req, i, observedEntities);
                    ExtractEntitiesFromObsArray(obsObj, "scouted_cities", req, i, observedEntities);
                    ExtractEntitiesFromObsArray(obsObj, "watch_towers", req, i, observedEntities);
                    ExtractEntitiesFromObsArray(obsObj, "armies", req, i, observedEntities);
                }

                if (req.ResultOk && !string.IsNullOrEmpty(req.CommandJson) &&
                    StrictJson.TryParseLenientNumbers(req.CommandJson, out JsonNode cmdNode, out _) &&
                    cmdNode is JsonObject cmdObj)
                {
                    string type = cmdObj.TryGet("type", out JsonNode tNode) && tNode is JsonString ts ? ts.Value : "";
                    if (type == "march" || type == "army_march")
                    {
                        string target = cmdObj.TryGet("target_id", out JsonNode tgNode) && tgNode is JsonString tgs ? tgs.Value : "";
                        int px = cmdObj.TryGet("param_a", out JsonNode paNode) && paNode is JsonInt pai ? (int)pai.Value : -1;
                        int pz = cmdObj.TryGet("param_b", out JsonNode pbNode) && pbNode is JsonInt pbi ? (int)pbi.Value : -1;
                        string actId = cmdObj.TryGet("action_id", out JsonNode aidNode) && aidNode is JsonString aids ? aids.Value : "";
                        if (!string.IsNullOrEmpty(target) && px >= 0 && pz >= 0) inferredMoves[target] = (px, pz, actId, i);
                    }
                }
            }
        }

        private static void ExtractEntitiesFromObsArray(JsonObject obsObj, string key, ReplayRequestRecord req, int reqIndex,
            Dictionary<string, (int x, int z, int turn, int req, int reqOrder)> target)
        {
            if (obsObj.TryGet(key, out JsonNode arrNode) && arrNode is JsonArray arr)
            {
                foreach (var item in arr.Items)
                {
                    if (item is JsonObject obj)
                    {
                        string id = obj.TryGet("id", out JsonNode idNode) && idNode is JsonString ids ? ids.Value : "";
                        int x = obj.TryGet("x", out JsonNode xNode) && xNode is JsonInt xi ? (int)xi.Value : -1;
                        int z = obj.TryGet("z", out JsonNode zNode) && zNode is JsonInt zi ? (int)zi.Value : -1;
                        if (!string.IsNullOrEmpty(id) && x >= 0 && z >= 0) target[id] = (x, z, req.TurnToken, req.RequestIndex, reqIndex);
                    }
                }
            }
        }

        public static MapData BuildDefaultStaggeredHexMap(int width = 26, int height = 17)
        {
            var map = new MapData { Width = width, Height = height, Walkable = new bool[width * height], Cost = new int[width * height], Neighbors = new int[width * height][] };
            for (int x = 0; x < width; x++)
                for (int z = 0; z < height; z++)
                {
                    int i = map.Index(x, z);
                    map.Walkable[i] = !((x % 2 == 0) && (z == height - 1));
                    map.Cost[i] = 1;
                }
            int[][] evenOffsets = { new[] { 0, -1 }, new[] { -1, 0 }, new[] { 1, 0 }, new[] { -1, 1 }, new[] { 0, 1 }, new[] { 1, 1 } };
            int[][] oddOffsets  = { new[] { -1, -1 }, new[] { 0, -1 }, new[] { 1, -1 }, new[] { -1, 0 }, new[] { 1, 0 }, new[] { 0, 1 } };

            for (int x = 0; x < width; x++)
                for (int z = 0; z < height; z++)
                {
                    int i = map.Index(x, z);
                    if (!map.Walkable[i]) { map.Neighbors[i] = new int[0]; continue; }
                    var offsets = (x % 2 == 0) ? evenOffsets : oddOffsets;
                    var list = new List<int>(6);
                    for (int o = 0; o < offsets.Length; o++)
                    {
                        int nx = x + offsets[o][0], nz = z + offsets[o][1];
                        if (nx >= 0 && nx < width && nz >= 0 && nz < height && map.Walkable[map.Index(nx, nz)])
                            list.Add(map.Index(nx, nz));
                    }
                    map.Neighbors[i] = list.ToArray();
                }
            return map;
        }

        private static string FormatScoreField(ReplaySeatScore sc, string field, int val)
        {
            if (sc == null) return "unknown";
            if (sc.MissingFields != null)
            {
                for (int i = 0; i < sc.MissingFields.Count; i++)
                {
                    if (string.Equals(sc.MissingFields[i], field, StringComparison.Ordinal))
                        return "unknown";
                }
            }
            return val.ToString();
        }
    }
}
