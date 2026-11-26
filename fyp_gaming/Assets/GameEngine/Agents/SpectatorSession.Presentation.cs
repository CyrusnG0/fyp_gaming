using System;
using System.Collections.Generic;

namespace LuanShi.Engine
{
    public sealed partial class SpectatorSession
    {
        public const int MaxActionFeedEntries = 60;
        private readonly List<SpectatorActionEntry> _actionFeed = new List<SpectatorActionEntry>();
        private int _actionFeedSeq;

        public IReadOnlyList<SpectatorActionEntry> ActionFeed => _actionFeed;

        public SpectatorActionEntry LatestActionEntry
            => _actionFeed.Count > 0 ? _actionFeed[_actionFeed.Count - 1] : null;

        /// <summary>Honest status distinguishing starting, running, paused, stopped early, completed, failed.</summary>
        public string HonestStatusLabel
        {
            get
            {
                switch (State)
                {
                    case SpectatorState.Running:
                        return "Running";
                    case SpectatorState.Paused:
                        if (string.Equals(_pauseReason, "stopped by host", StringComparison.Ordinal))
                            return "Paused";
                        return string.IsNullOrEmpty(_pauseReason)
                            ? "Stopped early"
                            : "Stopped early (" + _pauseReason + ")";
                    case SpectatorState.Completed:
                        if (string.Equals(_stopReason, "game_over", StringComparison.Ordinal))
                            return "Completed (victory)";
                        if (FailedEndings > 0 || TotalInvalidResponses > 0)
                            return "Completed (with turn/provider errors)";
                        return "Completed";
                    case SpectatorState.Failed:
                        return string.IsNullOrEmpty(_pauseReason)
                            ? "Stopped / Failed"
                            : "Stopped / Failed (" + _pauseReason + ")";
                    default:
                        return "Starting";
                }
            }
        }

        /// <summary>
        /// Effective or recorded persona for <paramref name="seatId"/>. Never infers a persona from
        /// faction name; returns "unknown" when not established and "none (personas off)" when disabled.
        /// </summary>
        public string PersonaFor(string seatId, LlmConfig config)
        {
            if (!string.IsNullOrEmpty(seatId))
            {
                if (string.Equals(seatId, _activeSeatId, StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(_runner?.CurrentPersonaId))
                {
                    return _runner.CurrentPersonaId;
                }
                for (int i = _records.Count - 1; i >= 0; i--)
                {
                    SpectatorTurnRecord r = _records[i];
                    if (r != null && string.Equals(r.SeatId, seatId, StringComparison.Ordinal)
                        && !string.IsNullOrEmpty(r.PersonaId))
                        return r.PersonaId;
                }
            }
            if (config != null && !config.EnablePersonas) return "none (personas off)";
            return "unknown";
        }

        internal Dictionary<string, Observation> CaptureSeatObservations()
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

        internal void RecordActionEntry(int season, string seatId, string factionName,
            ActionCommand cmd, ValidationResult result,
            Dictionary<string, Observation> beforeBySeat,
            Dictionary<string, Observation> afterBySeat)
        {
            beforeBySeat.TryGetValue(seatId, out Observation actorBefore);
            afterBySeat.TryGetValue(seatId, out Observation actorAfter);
            List<EventView> actorNewEvents = DemoActionDescriber.NewEventsSince(actorBefore, actorAfter);

            bool ok = result.Ok;
            string err = result.Error;
            string plain = DemoActionDescriber.DescribePlain(cmd, ResolveSeatName, ResolveCityName, ResolveArmyName);
            string outcomeLabel = ok ? "Accepted by engine" : ("Rejected by engine: " + (err ?? "invalid"));
            string audienceConseq = DemoActionDescriber.BuildConsequences(
                cmd, false, false, true, ok, true, err, seatId,
                actorBefore, actorAfter, actorNewEvents, actorNewEvents, true,
                ResolveSeatName, ResolveCityName, ResolveArmyName);

            var perSeat = new Dictionary<string, string>(StringComparer.Ordinal);
            if (_engine?.State?.Factions != null)
            {
                foreach (FactionState fac in _engine.State.Factions)
                {
                    if (fac == null || string.IsNullOrEmpty(fac.SeatId)) continue;
                    if (string.Equals(fac.SeatId, seatId, StringComparison.Ordinal))
                    {
                        perSeat[fac.SeatId] = audienceConseq;
                        continue;
                    }
                    if (!ok)
                    {
                        perSeat[fac.SeatId] = DemoDisclosurePolicy.HiddenOpponentConsequence;
                        continue;
                    }
                    beforeBySeat.TryGetValue(fac.SeatId, out Observation sb);
                    afterBySeat.TryGetValue(fac.SeatId, out Observation sa);
                    List<EventView> visible = new List<EventView>();
                    foreach (EventView ev in DemoActionDescriber.NewEventsSince(sb, sa))
                        if (ev != null && !string.Equals(ev.EventType, "action", StringComparison.Ordinal))
                            visible.Add(ev);
                    perSeat[fac.SeatId] = visible.Count == 0
                        ? DemoDisclosurePolicy.HiddenOpponentConsequence
                        : DemoActionDescriber.BuildConsequences(
                            null, false, false, true, true, true, null, fac.SeatId,
                            null, null, visible, null, false,
                            ResolveSeatName,
                            id => DemoActionDescriber.SeatCityName(sa ?? sb, id),
                            id => DemoActionDescriber.SeatArmyName(sa ?? sb, id));
                }
            }

            AppendFeedEntry(new SpectatorActionEntry
            {
                Sequence = ++_actionFeedSeq,
                Season = season,
                RequestIndex = _runner != null ? _runner.RequestsThisTurn : 0,
                SeatId = seatId,
                FactionName = string.IsNullOrEmpty(factionName) ? seatId : factionName,
                PersonaId = DemoDisclosurePolicy.FormatPersona(_runner?.CurrentPersonaId),
                PlainAction = plain,
                CommandJson = cmd != null ? cmd.ToJson() : null,
                ParseOk = true,
                ResultOk = ok,
                ResultRecorded = true,
                OutcomeLabel = outcomeLabel,
                WrittenSummary = _runner?.LastWrittenSummary,
                WrittenReason = _runner?.LastWrittenReason,
                ConsequencesSummary = audienceConseq,
                ConsequencesBySeat = perSeat,
                PromptVersion = _runner?.LastPromptVersion,
                ObservationHash = _runner?.LastObservationHash,
                ObservationJsonChars = _runner != null && _runner.LastObservationChars > 0 ? (int?)_runner.LastObservationChars : null,
                SystemPrompt = _runner?.LastSystemPrompt,
                UserPrompt = _runner?.LastUserPrompt,
                PromptExcerpt = _runner?.LastPromptExcerpt,
                ResponseText = _runner?.LastResponseText,
                ContextReportJson = _runner?.ContextReportJsonForSeat(seatId),
                SpatialTruncationJson = _runner?.SpatialTruncationForSeat(seatId)?.ToJson(),
                InputTokens = _runner?.LastInputTokens,
                OutputTokens = _runner?.LastOutputTokens,
                ReasoningTokens = _runner?.LastReasoningTokens,
                LatencyMs = _runner?.LastLatencyMs,
            });
        }

        private void RecordTerminalTurnEntry(SpectatorTurnRecord record, RunnerState runnerState)
        {
            if (record == null || _runner == null) return;
            bool isEndTurn = _runner.EndReason == EndReason.ModelEndedTurn;
            bool isFailureOrInvalid = runnerState == RunnerState.Failed
                || _runner.EndReason == EndReason.InvalidResponseLimit
                || _runner.EndReason == EndReason.ProviderError
                || _runner.EndReason == EndReason.RequestTimeout
                || _runner.EndReason == EndReason.TransportError;
            if (!isEndTurn && !isFailureOrInvalid) return;

            string plain = isEndTurn
                ? "Ended turn voluntarily"
                : (_runner.EndReasonText ?? record.LastResult ?? "Turn stopped without valid action");
            string outcomeLabel = isEndTurn ? "Turn ended by model" : (_runner.EndReasonText ?? "Stopped");
            string conseq = isEndTurn
                ? "Turn ended; no action submitted."
                : $"Turn stopped without action ({outcomeLabel}).";

            var perSeat = new Dictionary<string, string>(StringComparer.Ordinal);
            if (_engine?.State?.Factions != null)
                foreach (FactionState f in _engine.State.Factions)
                    if (f != null && !string.IsNullOrEmpty(f.SeatId))
                        perSeat[f.SeatId] = string.Equals(f.SeatId, record.SeatId, StringComparison.Ordinal)
                            ? conseq : DemoDisclosurePolicy.HiddenOpponentConsequence;

            AppendFeedEntry(new SpectatorActionEntry
            {
                Sequence = ++_actionFeedSeq,
                Season = record.Season,
                RequestIndex = record.Requests,
                SeatId = record.SeatId,
                FactionName = string.IsNullOrEmpty(record.FactionName) ? record.SeatId : record.FactionName,
                PersonaId = DemoDisclosurePolicy.FormatPersona(record.PersonaId),
                PlainAction = plain,
                CommandJson = _runner.LastCommandJson,
                ParseOk = isEndTurn,
                ResultOk = isEndTurn,
                ResultRecorded = true,
                OutcomeLabel = outcomeLabel,
                WrittenSummary = _runner.LastWrittenSummary,
                WrittenReason = _runner.LastWrittenReason,
                ConsequencesSummary = conseq,
                ConsequencesBySeat = perSeat,
                PromptVersion = _runner.LastPromptVersion,
                ObservationHash = _runner.LastObservationHash,
                ObservationJsonChars = _runner.LastObservationChars > 0 ? (int?)_runner.LastObservationChars : null,
                SystemPrompt = _runner.LastSystemPrompt,
                UserPrompt = _runner.LastUserPrompt,
                PromptExcerpt = _runner.LastPromptExcerpt,
                ResponseText = _runner.LastResponseText,
                ContextReportJson = _runner.ContextReportJsonForSeat(record.SeatId),
                SpatialTruncationJson = _runner.SpatialTruncationForSeat(record.SeatId)?.ToJson(),
                InputTokens = _runner.LastInputTokens,
                OutputTokens = _runner.LastOutputTokens,
                ReasoningTokens = _runner.LastReasoningTokens,
                LatencyMs = _runner.LastLatencyMs,
            });
        }

        private void AppendFeedEntry(SpectatorActionEntry entry)
        {
            _actionFeed.Add(entry);
            while (_actionFeed.Count > MaxActionFeedEntries) _actionFeed.RemoveAt(0);
        }

        private string ResolveSeatName(string seatId)
            => _engine?.State?.FindFaction(seatId)?.Name ?? seatId;

        private string ResolveCityName(string cityId)
            => _engine?.State?.FindCity(cityId)?.Name ?? cityId;

        private string ResolveArmyName(string armyId)
            => _engine?.State?.FindArmy(armyId)?.Name ?? armyId;
    }
}
