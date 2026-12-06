using System;
using System.Collections.Generic;

namespace LuanShi.Engine
{
    public sealed partial class ReplaySession
    {
        private int _lastAppliedRequestIndex = -1;

        /// <summary>The most recently executed request record (null before the first step).</summary>
        public ReplayRequestRecord LastAppliedRecord
            => _lastAppliedRequestIndex >= 0 && _lastAppliedRequestIndex < _bundle.Requests.Count
                ? _bundle.Requests[_lastAppliedRequestIndex]
                : null;

        /// <summary>The most recently applied feed event (null before the first step).</summary>
        public ReplayFeedEvent LastAppliedFeedEvent
            => _eventFeed.Count > 0 ? _eventFeed[_eventFeed.Count - 1] : null;

        /// <summary>The upcoming unstepped request record (null once all requests have completed).</summary>
        public ReplayRequestRecord NextQueuedRecord
            => _currentRequestIndex >= 0 && _currentRequestIndex < _bundle.Requests.Count
                ? _bundle.Requests[_currentRequestIndex]
                : null;

        /// <summary>True when replay observed hash/outcome/scoreboard mismatch or unestablished rules.</summary>
        public bool HasMismatch
            => _hasDivergence || _actionOutcomeMismatches > 0 || _observationHashMismatches > 0
            || (_finalReport != null && !_finalReport.RawExactMatch);

        /// <summary>True when the recorded run stopped early or failed to complete its planned seasons.</summary>
        public bool StoppedEarlyInRecording
        {
            get
            {
                if (_isIncompleteRun) return true;
                ReplaySummaryData sum = _bundle != null ? _bundle.Summary : null;
                if (sum == null) return false;
                string st = sum.State ?? "";
                if (string.Equals(st, "Completed", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(sum.StopReason, "game_over", StringComparison.OrdinalIgnoreCase))
                {
                    if (!_isCompleted || (_engine != null && _engine.State.WinnerSeatId != null))
                        return false;
                }
                if (string.Equals(st, "Paused", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(st, "Stopped", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(st, "Failed", StringComparison.OrdinalIgnoreCase))
                    return true;
                return sum.SeasonsPlanned > 0 && sum.SeasonsPlayed < sum.SeasonsPlanned;
            }
        }

        private string MismatchDetailSummary()
        {
            var bits = new List<string>(2);
            if (_actionOutcomeMismatches > 0)
                bits.Add(_actionOutcomeMismatches == 1
                    ? "1 action-outcome mismatch"
                    : $"{_actionOutcomeMismatches} action-outcome mismatches");
            if (_observationHashMismatches > 0)
                bits.Add(_observationHashMismatches == 1
                    ? "1 obs hash mismatch"
                    : $"{_observationHashMismatches} obs hash mismatches");
            return bits.Count > 0 ? string.Join(", ", bits) : "discrepancies found";
        }

        /// <summary>True only for actual replay/recording verification discrepancies (never live-run provider noise alone).</summary>
        public bool HasGenuineReplayDiscrepancy
            => _hasDivergence || _actionOutcomeMismatches > 0 || _observationHashMismatches > 0
            || (_isCompleted && _finalReport != null && !_finalReport.RawExactMatch);

        /// <summary>Audience-facing header status: keeps the actual winner prominent and preserves genuine replay discrepancies, while leaving original provider/parse failures for Evidence.</summary>
        public string AudienceStatusLabel(string winnerName, bool holdVictory)
        {
            if (holdVictory) return "Final assault in progress";
            if (HasGenuineReplayDiscrepancy)
                return !string.IsNullOrEmpty(winnerName) ? $"{winnerName} won | {HonestStatusLabel}" : HonestStatusLabel;
            if (!string.IsNullOrEmpty(winnerName))
                return $"{winnerName} won (Unification)";
            if (_isCompleted)
            {
                if (StoppedEarlyInRecording)
                    return "Stopped early (incomplete run)" + (!string.IsNullOrEmpty(_stopReason) ? $" ({_stopReason})" : "");
                bool integrityVerified = _bundle?.Bootstrap != null && _bundle.Bootstrap.SnapshotIntegrityVerified;
                return integrityVerified ? "Completed (verified clean)" : "Completed (snapshot integrity not verified)";
            }
            if (_state == ReplayState.Playing) return "Playing";
            return _currentRequestIndex == 0 ? "Ready" : "Paused";
        }

        /// <summary>Summarises provider/empty/invalid replies recorded during the original live run for the Evidence drawer.</summary>
        public string OriginalRecordingErrorsSummary()
        {
            int provErr = _isCompleted ? _providerFailuresReplayed : _expectedProviderFailures;
            int invErr = _isCompleted ? _invalidResponsesReplayed : _expectedInvalidResponses;
            if (provErr == 0 && invErr == 0) return null;
            var bits = new List<string>(2);
            if (provErr > 0) bits.Add(provErr == 1 ? "1 provider failure" : $"{provErr} provider failures");
            if (invErr > 0) bits.Add(invErr == 1 ? "1 empty/invalid reply" : $"{invErr} empty/invalid replies");
            return string.Join(", ", bits) + " in original live run (replayed identically)";
        }

        /// <summary>Concise status distinguishing paused, continuing/paused mismatch, stopped early, integrity, and clean completion.</summary>
        public string HonestStatusLabel
        {
            get
            {
                bool runtimeMismatch = _hasDivergence || _actionOutcomeMismatches > 0 || _observationHashMismatches > 0;
                if (runtimeMismatch)
                {
                    string detail = MismatchDetailSummary();
                    if (_isCompleted) return $"Replay mismatch ({detail})";
                    return _state == ReplayState.Playing
                        ? $"Continuing — replay mismatch ({detail})"
                        : $"Paused — replay mismatch ({detail})";
                }
                if (_isCompleted)
                {
                    if (_finalReport != null && !_finalReport.RawExactMatch)
                        return "Replay mismatch (discrepancies found)";
                    bool stoppedEarly = StoppedEarlyInRecording;
                    bool integrityVerified = _bundle?.Bootstrap != null && _bundle.Bootstrap.SnapshotIntegrityVerified;
                    if (stoppedEarly)
                    {
                        string stopSuffix = !string.IsNullOrEmpty(_stopReason) ? $" ({_stopReason})" : "";
                        if (_providerFailuresReplayed > 0 || _invalidResponsesReplayed > 0)
                            return $"Stopped early (incomplete run; with turn/provider errors){stopSuffix}";
                        return (integrityVerified
                            ? "Recorded segment matched — stopped early (incomplete run)"
                            : "Recorded segment matched — stopped early (snapshot integrity not verified)") + stopSuffix;
                    }
                    if (_providerFailuresReplayed > 0 || _invalidResponsesReplayed > 0)
                    {
                        var errBits = new List<string>();
                        if (_invalidResponsesReplayed > 0)
                            errBits.Add(_invalidResponsesReplayed == 1 ? "1 empty/invalid reply" : $"{_invalidResponsesReplayed} empty/invalid replies");
                        if (_providerFailuresReplayed > 0)
                            errBits.Add(_providerFailuresReplayed == 1 ? "1 provider failure" : $"{_providerFailuresReplayed} provider failures");
                        int sp = _bundle?.Summary?.SeasonsPlayed ?? 0;
                        int spl = _bundle?.Summary?.SeasonsPlanned ?? 0;
                        string seasonTag = spl > 0 ? $"Reached {sp}/{spl} seasons" : "Reached end";
                        return $"{seasonTag} — NOT clean ({string.Join(", ", errBits)})";
                    }
                    if (!integrityVerified)
                        return "Recorded segment matched (snapshot integrity not verified)";
                    return "Completed (verified clean match)";
                }
                if (_state == ReplayState.Playing) return "Playing";
                return _currentRequestIndex == 0 ? "Paused at start" : "Paused";
            }
        }

        /// <summary>
        /// Recorded persona for a specific season and seat, or "unknown" when not recorded.
        /// Never infers a persona from the faction name.
        /// </summary>
        public string PersonaFor(int season, string seatId)
        {
            if (_bundle?.Summary?.Turns == null || string.IsNullOrEmpty(seatId)) return "unknown";
            foreach (var t in _bundle.Summary.Turns)
            {
                if (t != null && t.Season == season && string.Equals(t.SeatId, seatId, StringComparison.Ordinal))
                    return DemoDisclosurePolicy.FormatPersona(t.PersonaId);
            }
            return "unknown";
        }

        /// <summary>Concise summary of recorded rule differences vs current live defaults (or unknown).</summary>
        public string ConciseRuleDifferencesLabel()
        {
            var parts = new List<string>();
            if (!_assaultTroopRatioRuleEstablished)
                parts.Add("City assault rule: unknown (unestablished)");
            else if (_assaultTroopRatioProvenance == AssaultTroopRatioRuleProvenance.HistoricalOldRulePreserved)
                parts.Add("Historical rule: 3:1 city assault ratio preserved (differs from current default)");

            if (!_visibleMarchRuleEstablished)
                parts.Add("March visibility rule: unknown (unestablished)");
            else if (_visibleMarchRuleProvenance == VisibleMarchRuleProvenance.LlmHostOnlyHistorical)
                parts.Add("March visibility: LLM host enforced visible routes (shared rule unestablished for human)");

            if (!_fourFrontiersScoreRuleEstablished)
                parts.Add("Season-30 score rule: unknown (unestablished)");
            else if (_fourFrontiersScoreRuleProvenance == FourFrontiersScoreRuleProvenance.HistoricalOldRulePreserved)
                parts.Add("Historical rule: v1 season-30 tiebreak (cities, pop, food, gold, prestige) preserved");

            if (parts.Count == 0)
                return "Rules: established and aligned with recorded bootstrap/summary.";
            return string.Join(" | ", parts);
        }

        private Dictionary<string, Observation> CaptureSeatObservations()
        {
            var map = new Dictionary<string, Observation>(StringComparer.Ordinal);
            if (_engine?.State?.Factions == null) return map;
            foreach (FactionState fac in _engine.State.Factions)
            {
                if (fac == null || string.IsNullOrEmpty(fac.SeatId)) continue;
                map[fac.SeatId] = _engine.Observe(fac.SeatId);
            }
            return map;
        }

        private string FormatOutcomeLabel(bool isInquiry, bool isNote, bool isEndTurn,
            ReplayRequestRecord req, bool replayedParseOk, bool replayedOk, string replayedError)
        {
            if (isInquiry)
            {
                if (!req.ParseOk)
                    return $"Invalid inquiry ({req.ResultError ?? "invalid"}; 0 CP)";
                if (!string.IsNullOrEmpty(req.ResultError))
                    return $"Read-only inquiry error ({req.ResultError}; 0 CP)";
                return req.InquiryResultChars.HasValue
                    ? $"Read-only inquiry answered ({req.InquiryResultChars.Value} chars; 0 CP)"
                    : "Read-only inquiry recorded (result size unavailable)";
            }
            if (isNote) return "Saved private strategic note (untrusted model data; 0 CP)";
            if (isEndTurn) return "Turn ended by model";
            if (req.IsCancelled)
                return string.IsNullOrEmpty(req.ResultError)
                    ? "Interrupted / cancelled (not executed)"
                    : $"Interrupted / cancelled (not executed: {req.ResultError})";
            if (req.IsProviderFailure)
                return $"Provider failure ({req.ErrorKind})";
            if (req.IsEmptyResponse)
                return "Empty model response";
            if (!replayedParseOk)
                return req.IsStrategicNote ? $"Invalid strategic note ({req.ResultError ?? "rejected"})" : "Invalid model reply";
            if (!req.ResultRecorded)
                return "Outcome unrecorded";
            return replayedOk
                ? "Accepted by engine"
                : ("Rejected by engine: " + (replayedError ?? "invalid order"));
        }

        /// <summary>
        /// Formats an honest outcome label for the Evidence drawer, distinguishing recorded
        /// inquiries, strategic notes, provider failures, empty/invalid replies, and executed orders.
        /// </summary>
        public static string FormatRequestOutcomeLabel(ReplayRequestRecord rec, ReplayFeedEvent appliedFeedEvent)
        {
            if (appliedFeedEvent != null)
                return appliedFeedEvent.OutcomeLabel;
            if (rec == null)
                return "Outcome unrecorded";
            if (!string.IsNullOrEmpty(rec.InquiryTool))
            {
                if (!rec.ParseOk)
                    return $"Recorded: invalid inquiry ({rec.ResultError ?? "invalid"}; 0 CP)";
                if (!string.IsNullOrEmpty(rec.ResultError))
                    return $"Recorded: read-only inquiry error ({rec.ResultError}; 0 CP)";
                return rec.InquiryResultChars.HasValue
                    ? $"Recorded: read-only inquiry answered ({rec.InquiryResultChars.Value} chars; 0 CP)"
                    : "Recorded: read-only inquiry (result size unavailable)";
            }
            if (rec.IsStrategicNote)
            {
                return rec.ParseOk && string.IsNullOrEmpty(rec.ResultError)
                    ? "Recorded: saved private strategic note (0 CP)"
                    : $"Recorded: invalid strategic note ({rec.ResultError ?? "rejected"})";
            }
            if (rec.IsCancelled)
                return string.IsNullOrEmpty(rec.ResultError)
                    ? "Recorded: interrupted / cancelled (not executed)"
                    : $"Recorded: interrupted / cancelled (not executed: {rec.ResultError})";
            if (rec.IsProviderFailure)
                return $"Recorded: provider failure ({rec.ErrorKind})";
            if (rec.IsEmptyResponse)
                return "Recorded: empty model response";
            if (!rec.ParseOk)
            {
                string err = !string.IsNullOrEmpty(rec.ResultError) ? rec.ResultError : "parse failure";
                return $"Recorded: invalid model reply (not executed; {err})";
            }
            if (!rec.ResultRecorded)
                return "Outcome unrecorded";
            return rec.ResultOk
                ? "Recorded: accepted"
                : "Recorded: rejected/failed";
        }

        private string FormatPlainRequestAction(bool isInquiry, bool isNote, bool isEndTurn,
            ReplayRequestRecord req, ActionCommand parsedCmd, bool replayedParseOk, string fallbackSummary)
        {
            if (isInquiry)
            {
                if (!req.ParseOk)
                    return $"Invalid inquiry request (not an order): {req.ResultError ?? "invalid"}";
                string qLbl = !string.IsNullOrEmpty(req.InquiryQuerySummary) ? req.InquiryQuerySummary : req.InquiryTool;
                return $"Read-only inquiry (not an order): Consulted {qLbl}";
            }
            if (isNote)
                return $"Saved private strategic note (not an order; {req.RecordedNoteText?.Length ?? 0} chars)";
            if (isEndTurn) return "Ended turn voluntarily";
            if (req.IsCancelled || req.IsProviderFailure || req.IsEmptyResponse || !replayedParseOk || parsedCmd == null)
                return req.IsStrategicNote ? "Invalid strategic note (not an order)" : (!string.IsNullOrEmpty(fallbackSummary) ? fallbackSummary : DescribeRequestAction(req));
            return DemoActionDescriber.DescribePlain(parsedCmd, ResolveSeatName, ResolveCityName, ResolveArmyName);
        }

        private string BuildStepSpecificConsequence(bool isInquiry, bool isNote, ReplayRequestRecord req)
        {
            if (isInquiry)
            {
                if (req.LinkedInquiryDeliveredToNextPrompt && !string.IsNullOrEmpty(req.LinkedInquiryResultText))
                {
                    string sum = DemoInspectionExtractor.SummarizeInquiryResultJson(req.LinkedInquiryResultText);
                    return $"No game-state change (read-only inquiry). Linked next request (#{req.LinkedNextRequestNumber}) prompt carried result: {sum} (delivery established; model use not proven).";
                }
                if (!string.IsNullOrEmpty(req.ResultError))
                    return $"No game-state change (read-only inquiry returned '{req.ResultError}').";
                if (req.InquiryResultChars.HasValue)
                    return $"No game-state change (read-only inquiry; {req.InquiryResultChars.Value} chars recorded; prompt delivery not established in artifact).";
                return "No game-state change (read-only inquiry; tool result unavailable).";
            }
            if (isNote)
            {
                string text = !string.IsNullOrEmpty(req.RecordedNoteText) ? $"Note: \"{req.RecordedNoteText}\"" : "Note text unavailable in record.";
                string link = req.LinkedNoteTrimmedInNextPrompt && req.LinkedNextRequestNumber.HasValue
                    ? $" (dropped by prompt assembly trim on #{req.LinkedNextRequestNumber.Value})"
                    : (req.LinkedNoteInNextPrompt && req.LinkedNextRequestNumber.HasValue
                        ? $" (carried into request #{req.LinkedNextRequestNumber.Value} prompt)"
                        : "");
                return $"No game-state change (private note). {text}{link}";
            }
            return null;
        }

        private void PopulateStepConsequences(
            ReplayFeedEvent evt,
            ReplayRequestRecord req,
            ActionCommand parsedCmd,
            bool isEndTurn,
            bool isInquiryOrNote,
            bool replayedParseOk,
            bool replayedOk,
            string replayedError,
            Dictionary<string, Observation> beforeBySeat,
            Dictionary<string, Observation> afterBySeat)
        {
            beforeBySeat.TryGetValue(req.SeatId, out Observation actorBefore);
            afterBySeat.TryGetValue(req.SeatId, out Observation actorAfter);
            List<EventView> actorNewEvents = DemoActionDescriber.NewEventsSince(actorBefore, actorAfter);

            bool isInquiry = !string.IsNullOrEmpty(req.InquiryTool);
            bool isNote = !isInquiry && (IsDeliberationNoteRecord(req) || IsLoopCloseRecord(req));
            string specific = BuildStepSpecificConsequence(isInquiry, isNote, req);

            evt.ConsequencesSummary = !string.IsNullOrEmpty(specific)
                ? specific
                : DemoActionDescriber.BuildConsequences(
                    parsedCmd, isEndTurn, isInquiryOrNote, replayedParseOk, replayedOk,
                    req.ResultRecorded, replayedError, req.SeatId,
                    actorBefore, actorAfter, actorNewEvents, actorNewEvents, true,
                    ResolveSeatName, ResolveCityName,
                    id => ResolveActorArmyName(actorAfter, actorBefore, id),
                    req.IsProviderFailure, req.IsEmptyResponse);

            evt.CardResult = ReplayResultFormatter.Build(
                parsedCmd, isEndTurn, isInquiry, isNote, req.NoteSavedOk, req.RecordedNoteText,
                req.LinkedNoteInNextPrompt, req.LinkedNoteTrimmedInNextPrompt, req.LinkedNextRequestNumber,
                req.InquiryTool, req.InquiryQuerySummary, req.InquiryResultChars,
                req.LinkedInquiryResultText, req.LinkedInquiryDeliveredToNextPrompt,
                replayedParseOk, replayedOk, req.ResultRecorded, replayedError,
                req.IsProviderFailure, req.IsEmptyResponse, req.SeatId,
                actorBefore, actorAfter, actorNewEvents, null,
                ResolveSeatName, ResolveCityName,
                id => ResolveActorArmyName(actorAfter, actorBefore, id));

            var perSeat = new Dictionary<string, string>(StringComparer.Ordinal);
            var perSeatCard = new Dictionary<string, ReplayCardResult>(StringComparer.Ordinal);
            if (_engine?.State?.Factions != null)
            {
                foreach (FactionState fac in _engine.State.Factions)
                {
                    if (fac == null || string.IsNullOrEmpty(fac.SeatId)) continue;
                    beforeBySeat.TryGetValue(fac.SeatId, out Observation seatBefore);
                    afterBySeat.TryGetValue(fac.SeatId, out Observation seatAfter);
                    List<EventView> seatNewEvents = DemoActionDescriber.NewEventsSince(seatBefore, seatAfter);

                    if (string.Equals(fac.SeatId, req.SeatId, StringComparison.Ordinal))
                    {
                        perSeat[fac.SeatId] = evt.ConsequencesSummary;
                        perSeatCard[fac.SeatId] = evt.CardResult;
                    }
                    else if (isInquiryOrNote || req.IsCancelled || req.IsProviderFailure || !replayedParseOk || !replayedOk || isEndTurn)
                    {
                        perSeat[fac.SeatId] = DemoDisclosurePolicy.HiddenOpponentConsequence;
                        perSeatCard[fac.SeatId] = ReplayResultFormatter.BuildForeignMasked(
                            req.SeatId, fac.SeatId, ResolveSeatName, seatBefore, seatAfter, null, null,
                            id => DemoActionDescriber.SeatCityName(seatAfter ?? seatBefore, id),
                            id => SeatArmyNameWithBefore(seatAfter, seatBefore, id));
                    }
                    else
                    {
                        perSeat[fac.SeatId] = BuildForeignSeatConsequence(
                            seatBefore, seatAfter, seatNewEvents, fac.SeatId);
                        perSeatCard[fac.SeatId] = ReplayResultFormatter.BuildForeignMasked(
                            req.SeatId, fac.SeatId, ResolveSeatName, seatBefore, seatAfter, seatNewEvents, null,
                            id => DemoActionDescriber.SeatCityName(seatAfter ?? seatBefore, id),
                            id => SeatArmyNameWithBefore(seatAfter, seatBefore, id));
                    }
                }
            }
            evt.ConsequencesBySeat = perSeat;
            evt.CardResultsBySeat = perSeatCard;
        }

        private void PopulateRolloverConsequences(
            ReplayFeedEvent evt,
            Dictionary<string, Observation> postActionBySeat,
            Dictionary<string, Observation> postRolloverBySeat)
        {
            if (evt == null || _engine?.State?.Factions == null) return;
            var allEvents = new List<EventView>();
            var seenSeq = new HashSet<int>();
            var perSeat = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (FactionState fac in _engine.State.Factions)
            {
                if (fac == null || string.IsNullOrEmpty(fac.SeatId)) continue;
                postActionBySeat.TryGetValue(fac.SeatId, out Observation bObs);
                postRolloverBySeat.TryGetValue(fac.SeatId, out Observation aObs);
                List<EventView> newEvts = DemoActionDescriber.NewEventsSince(bObs, aObs);
                string seatRoll = DemoActionDescriber.BuildRolloverConsequences(
                    newEvts, ResolveSeatName, id => DemoActionDescriber.SeatCityName(aObs, id));
                if (!string.IsNullOrEmpty(seatRoll))
                {
                    perSeat[fac.SeatId] = seatRoll;
                    if (evt.CardResultsBySeat != null && evt.CardResultsBySeat.TryGetValue(fac.SeatId, out ReplayCardResult seatCard)
                        && seatCard != null && seatCard != evt.CardResult && seatCard.Lines.Count < 3)
                        seatCard.Lines.Add(seatRoll);
                }
                for (int i = 0; i < newEvts.Count; i++)
                {
                    if (newEvts[i] != null && seenSeq.Add(newEvts[i].Seq))
                        allEvents.Add(newEvts[i]);
                }
            }

            evt.RolloverConsequencesSummary = DemoActionDescriber.BuildRolloverConsequences(
                allEvents, ResolveSeatName, ResolveCityName);
            if (!string.IsNullOrEmpty(evt.RolloverConsequencesSummary) && evt.CardResult != null && evt.CardResult.Lines.Count < 3)
                evt.CardResult.Lines.Add(evt.RolloverConsequencesSummary);
            evt.RolloverConsequencesBySeat = perSeat;
        }

        private string BuildForeignSeatConsequence(Observation seatBefore, Observation seatAfter,
            List<EventView> seatNewEvents, string viewerSeatId)
        {
            if (seatNewEvents == null || seatNewEvents.Count == 0)
                return DemoDisclosurePolicy.HiddenOpponentConsequence;

            var visibleEvents = new List<EventView>();
            for (int i = 0; i < seatNewEvents.Count; i++)
            {
                EventView ev = seatNewEvents[i];
                if (ev != null && !string.Equals(ev.EventType, "action", StringComparison.Ordinal))
                    visibleEvents.Add(ev);
            }
            if (visibleEvents.Count == 0)
                return DemoDisclosurePolicy.HiddenOpponentConsequence;

            return DemoActionDescriber.BuildConsequences(
                null, false, false, true, true, true, null, viewerSeatId,
                null, null, visibleEvents, null, false,
                ResolveSeatName,
                id => DemoActionDescriber.SeatCityName(seatAfter ?? seatBefore, id),
                id => SeatArmyNameWithBefore(seatAfter, seatBefore, id));
        }

        private string ResolveActorArmyName(Observation afterObs, Observation beforeObs, string armyId)
        {
            if (string.IsNullOrEmpty(armyId)) return null;
            ArmyView after = afterObs?.FindArmy(armyId);
            if (after != null && !string.IsNullOrEmpty(after.Name)) return after.Name;
            ArmyView before = beforeObs?.FindArmy(armyId);
            if (before != null && !string.IsNullOrEmpty(before.Name)) return before.Name;
            return ResolveArmyName(armyId);
        }

        private static string SeatArmyNameWithBefore(Observation afterObs, Observation beforeObs, string armyId)
        {
            if (string.IsNullOrEmpty(armyId)) return "army";
            ArmyView after = afterObs?.FindArmy(armyId);
            if (after != null && !string.IsNullOrEmpty(after.Name)) return after.Name;
            ArmyView before = beforeObs?.FindArmy(armyId);
            if (before != null && !string.IsNullOrEmpty(before.Name)) return before.Name;
            return "unidentified army";
        }

        private string ResolveSeatName(string seatId)
            => _engine?.State?.FindFaction(seatId)?.Name ?? seatId;

        private string ResolveCityName(string cityId)
            => _engine?.State?.FindCity(cityId)?.Name ?? cityId;

        private string ResolveArmyName(string armyId)
            => _engine?.State?.FindArmy(armyId)?.Name ?? armyId;
    }
}
