using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace LuanShi.Engine
{
    /// <summary>
    /// Writes a local, secret-free pilot summary:
    /// <c>runs/pilot-&lt;runId&gt;-summary.json</c> under a host-supplied directory.
    /// The file contains only configuration that has already passed through
    /// <see cref="LlmConfig.Redacted"/>; the API key is additionally scrubbed from every string.
    /// </summary>
    public sealed class SpectatorSummary
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private readonly string _directory;

        public string DirectoryPath => _directory;

        public SpectatorSummary(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
                throw new ArgumentException("a summary directory is required", nameof(directory));
            _directory = Path.GetFullPath(directory);
        }

        public string Write(SpectatorSession session, LlmConfig config, ILlmTransport transport)
            => Write(session, config, transport, session == null ? null : session.Runner);

        public string Write(SpectatorSession session, LlmConfig config, ILlmTransport transport,
            LlmTurnRunner runner)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            if (runner == null) runner = session.Runner;
            if (runner == null) throw new ArgumentException("a runner is required", nameof(runner));

            string runId = runner.RunId;
            string json = BuildJson(session, config, transport, runner);
            Directory.CreateDirectory(_directory);
            string path = Path.Combine(_directory,
                "pilot-" + SafeName(runId) + "-summary.json");
            File.WriteAllText(path, json, Utf8NoBom);
            return path;
        }

        public static string Write(string directory, SpectatorSession session, LlmConfig config,
            ILlmTransport transport)
            => new SpectatorSummary(directory).Write(session, config, transport);

        public static string Write(string directory, SpectatorSession session, LlmConfig config,
            ILlmTransport transport, LlmTurnRunner runner)
            => new SpectatorSummary(directory).Write(session, config, transport, runner);

        private static string BuildJson(SpectatorSession session, LlmConfig config,
            ILlmTransport transport, LlmTurnRunner runner)
        {
            string runId = runner.RunId;
            string provider = transport != null ? transport.Provider : (config != null ? config.Provider : null);
            string model = transport != null ? transport.Model : (config != null ? config.Model : null);
            string redacted = config != null ? config.Redacted() : "unknown";
            long? input = TokenTotal(runner.TotalInputTokens);
            long? output = TokenTotal(runner.TotalOutputTokens);
            double? cost = runner.CostUsd;
            DateTime end = session.EndedUtc ?? DateTime.UtcNow;

            var sb = new StringBuilder(4096);
            sb.Append('{');
            Field(sb, "run_id", runId, config, false);
            sb.Append(",\"run_ids\":[").Append(Str(runId, config)).Append(']');
            sb.Append(",\"seed\":").Append(session.Seed.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"balance_profile\":").Append(session.Balance.ToJson());
            sb.Append(",\"scenario_id\":").Append(MiniJson.Str(session.ScenarioId));
            if (CompactScenario.UsesFrontierScore(session.ScenarioId))
                sb.Append(",\"scoring_rule_version\":")
                  .Append(MiniJson.Str(FourFrontiersScoreRules.Normalize(session.FourFrontiersScoreRule)));
            sb.Append(",\"manual_lookup_enabled\":").Append(config != null && config.EnableManualLookup ? "true" : "false");
            sb.Append(",\"deliberation_enabled\":").Append(config != null && config.EnableDeliberation ? "true" : "false");
            sb.Append(",\"attack_enabled\":").Append(config != null && config.EnableAttack ? "true" : "false");
            sb.Append(",\"research_enabled\":").Append(config != null && config.EnableResearch ? "true" : "false");
            if (config != null && config.EnableGarrisonConversion)
                sb.Append(",\"garrison_conversion_enabled\":true");
            if (config != null && config.EnableActionReference)
                sb.Append(",\"action_reference_enabled\":true");
            if (config != null && config.EnableUnitTypes)
                sb.Append(",\"unit_types_enabled\":true");
            sb.Append(",\"diplomacy_enabled\":")
              .Append(config != null && config.EnableDiplomacy ? "true" : "false");
            sb.Append(",\"visible_march_routes_enforced\":")
              .Append(config != null && config.EffectiveVisibleMarchRoutes ? "true" : "false");
            sb.Append(",\"assault_troop_ratio_enforced\":").Append(session.AssaultRatioEnforced ? "true" : "false");
            sb.Append(",\"replay_bootstrap_path\":")
              .Append(MiniJson.Str("runs/" + SafeName(runId) + "-bootstrap.json"));
            Field(sb, "spatial_context_level",
                config != null && config.SpatialContext != null ? config.SpatialContext.LevelKey() : "off",
                config, true);
            sb.Append(",\"seasons_planned\":")
              .Append(session.SeasonsPlanned.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"seasons_played\":")
              .Append(session.SeasonsPlayed.ToString(CultureInfo.InvariantCulture));
            Field(sb, "stop_reason", session.StopReason ?? session.State.ToString(), config, true);
            Field(sb, "state", session.State.ToString(), config, true);
            Field(sb, "provider", provider, config, true);
            Field(sb, "model", model, config, true);
            // Mirrors the runner: deliberation replaces the manual-only addendum and wins the identity.
            bool deliberation = config != null && config.EnableDeliberation;
            bool inquiry = config != null && config.EnableManualLookup && !deliberation;
            bool personas = config != null && config.EnablePersonas;
            // Spectator seats always expose attack planning, so the opt-in flag alone selects the
            // attack prompt identity here.
            bool attack = config != null && config.EnableAttack;
            bool rich = config != null && config.ExperimentActive;
            bool research = config != null && config.EnableResearch;
            bool spatial = config != null && config.SpatialContext != null && config.SpatialContext.IsEnabled;
            bool diplomacy = config != null && config.EnableDiplomacy;
            bool conversion = config != null && config.EnableGarrisonConversion;
            LlmPersona versionPersona = personas ? new LlmPersona("summary", "summary", "", "", false) : null;
            string version = PromptBuilder.CombinedVersionFor(true, inquiry, versionPersona, attack, deliberation, rich, research, spatial, diplomacy);
            string system = PromptBuilder.CombinedSystemPromptFor(true, inquiry, null, attack, deliberation, rich, research, spatial, diplomacy);
            // Historical-rule mode (the engine still enforces the old 3:1 assault rule) is recorded with
            // the legacy identity, exactly as the runner does per request.
            bool historicalRule = attack && session.AssaultRatioEnforced;
            if (historicalRule && !PromptBuilder.TryApplyHistoricalAssaultRule(system, version, out system, out version))
                historicalRule = false;
            bool reference = config != null && config.EnableActionReference;
            if (reference)
            {
                system += PromptBuilder.ActionReferenceAddendum(session.Balance, attack, research, diplomacy, conversion, historicalRule,
                    config.EnableUnitTypes);
                version += PromptBuilder.ActionReferenceVersionSuffix;
            }
            if (attack && !historicalRule) version += PromptBuilder.AssaultTextVersionSuffix;
            bool unitTypes = config != null && config.EnableUnitTypes;
            if (unitTypes)
            {
                system = PromptBuilder.ApplyUnitTypes(system, session.Balance, attack, conversion, historicalRule);
                version += PromptBuilder.UnitTypesVersionSuffix;
            }
            if (conversion) { version += PromptBuilder.GarrisonConversionVersionSuffix; system += PromptBuilder.GarrisonConversionAddendum; }
            PromptBuilder.ApplyFourFrontiersRules(session.ScenarioId, ref system, ref version, session.FourFrontiersScoreRule);
            // Same order as the runner: the reflection loop identity is applied last.
            bool reflectionLoop = config != null && config.ReflectionLoopActive;
            if (reflectionLoop) PromptBuilder.ApplyReflectionLoop(ref system, ref version);
            Field(sb, "prompt_version",
                version,
                config, true);
            // Persona text changes by faction, so a single hash would misrepresent the run.
            Field(sb, "schema_hash",
                personas ? "per-request"
                    : conversion || reference || unitTypes || historicalRule || reflectionLoop || CompactScenario.UsesFrontierScore(session.ScenarioId) ? PromptBuilder.GarrisonConversionHash(system)
                    : PromptBuilder.CombinedSchemaHashFor(true, inquiry, null, attack, deliberation, rich, research, spatial, diplomacy),
                config, true);
            Field(sb, "config_redacted", redacted, config, true);
            Field(sb, "start_utc", Utc(session.StartedUtc), config, true);
            Field(sb, "end_utc", Utc(end), config, true);
            sb.Append(",\"requests\":").Append(runner.TotalRequests.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"input_tokens\":").Append(NullableLong(input));
            sb.Append(",\"output_tokens\":").Append(NullableLong(output));
            sb.Append(",\"cost_usd\":").Append(Cost(cost));
            // The totals above are null once any request lacked usage. These keep the honest part:
            // what the provider reported (a lower bound) and how many requests it did not report.
            sb.Append(",\"usage_unknown_requests\":")
              .Append(runner.UnknownUsageRequests.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"input_tokens_reported\":")
              .Append(runner.ReportedInputTokens.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"output_tokens_reported\":")
              .Append(runner.ReportedOutputTokens.ToString(CultureInfo.InvariantCulture));
            // How many unreported network/timeout failures the explicit allowance let the match pass.
            // Those requests may have been billed; the token ceilings saw reported usage only.
            sb.Append(",\"unknown_transport_tolerated\":")
              .Append(runner.UnknownTransportRequests.ToString(CultureInfo.InvariantCulture));
            // "actual_usage" only when every request reported usage and no unknown-usage allowance is on:
            // then the token ceilings compared real provider totals. Otherwise they saw reported usage only,
            // which is a lower bound on what was billed, not a strict cap.
            bool strictBasis = runner.UnknownUsageRequests == 0
                && (config == null || config.MaxUnknownTransportRequests == 0);
            sb.Append(",\"token_ceiling_basis\":\"")
              .Append(strictBasis ? "actual_usage" : "reported_usage_only").Append('"');

            sb.Append(",\"totals\":{");
            sb.Append("\"requests\":").Append(runner.TotalRequests.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"actions\":").Append(session.TotalActions.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"accepted\":").Append(session.TotalAccepted.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"rejected\":").Append(session.TotalRejected.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"rejected_actions\":")
              .Append(session.TotalRejected.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"invalid_responses\":")
              .Append(session.TotalInvalidResponses.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"voluntary_end_turns\":")
              .Append(session.VoluntaryEndTurns.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"limit_endings\":")
              .Append(session.LimitEndings.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"failed_endings\":")
              .Append(session.FailedEndings.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"cancelled_endings\":")
              .Append(session.CancelledEndings.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"game_over_endings\":")
              .Append(session.GameOverEndings.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"input_tokens\":").Append(NullableLong(input));
            sb.Append(",\"output_tokens\":").Append(NullableLong(output));
            sb.Append(",\"cost_usd\":").Append(Cost(cost));
            sb.Append('}');

            AppendSeasons(sb, session, config);
            AppendTurns(sb, session, config);
            sb.Append('}');
            return sb.ToString();
        }

        private static void AppendSeasons(StringBuilder sb, SpectatorSession session, LlmConfig config)
        {
            var seasons = new List<int>();
            foreach (SpectatorTurnRecord record in session.TurnRecords)
                if (!seasons.Contains(record.Season)) seasons.Add(record.Season);
            seasons.Sort();

            sb.Append(",\"seasons\":[");
            for (int s = 0; s < seasons.Count; s++)
            {
                if (s > 0) sb.Append(',');
                int season = seasons[s];
                sb.Append("{\"season\":").Append(season.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"seats\":[");
                var seats = new List<string>();
                foreach (SpectatorTurnRecord record in session.TurnRecords)
                    if (record.Season == season && !seats.Contains(record.SeatId))
                        seats.Add(record.SeatId);

                for (int t = 0; t < seats.Count; t++)
                {
                    if (t > 0) sb.Append(',');
                    AppendSeat(sb, session, season, seats[t], config);
                }
                sb.Append(']');
                AppendScoreboard(sb, session, season, config);
                sb.Append('}');
            }
            sb.Append(']');
        }

        private static void AppendSeat(StringBuilder sb, SpectatorSession session, int season,
            string seatId, LlmConfig config)
        {
            int requests = 0, actions = 0, accepted = 0, rejected = 0;
            var commands = new List<string>();
            var results = new List<string>();
            var endedBy = new List<string>();
            string faction = null;

            foreach (SpectatorTurnRecord record in session.TurnRecords)
            {
                if (record.Season != season || !string.Equals(record.SeatId, seatId,
                        StringComparison.Ordinal)) continue;
                requests += record.Requests;
                actions += record.Actions;
                accepted += record.Accepted;
                rejected += record.Rejected;
                if (faction == null) faction = record.FactionName;
                if (!string.IsNullOrEmpty(record.LastCommandJson)) commands.Add(record.LastCommandJson);
                if (!string.IsNullOrEmpty(record.LastResult)) results.Add(record.LastResult);
                if (!string.IsNullOrEmpty(record.EndedBy)) endedBy.Add(record.EndedBy);
            }

            sb.Append('{');
            Field(sb, "seat_id", seatId, config, false);
            Field(sb, "faction", faction, config, true);
            sb.Append(",\"requests\":").Append(requests.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"actions\":").Append(actions.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"accepted\":").Append(accepted.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"rejected\":").Append(rejected.ToString(CultureInfo.InvariantCulture));
            AppendStrings(sb, "commands", commands, config);
            AppendStrings(sb, "results", results, config);
            AppendStrings(sb, "ended_by", endedBy, config);
            sb.Append('}');
        }

        private static void AppendScoreboard(StringBuilder sb, SpectatorSession session, int season,
            LlmConfig config)
        {
            sb.Append(",\"scoreboard\":[");
            SpectatorSeasonScore captured = null;
            foreach (SpectatorSeasonScore score in session.SeasonScores)
                if (score.Season == season) { captured = score; break; }
            if (captured != null && captured.Scores != null)
            {
                for (int i = 0; i < captured.Scores.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    SpectatorScore score = captured.Scores[i];
                    sb.Append('{');
                    Field(sb, "seat_id", score.SeatId, config, false);
                    Field(sb, "faction", score.FactionName, config, true);
                    sb.Append(",\"gold\":").Append(score.Gold.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"food\":").Append(score.Food.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"population\":")
                      .Append(score.Population.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"garrison\":")
                      .Append(score.Garrison.ToString(CultureInfo.InvariantCulture));
                    sb.Append(",\"cities\":").Append(score.Cities.ToString(CultureInfo.InvariantCulture));
                    sb.Append('}');
                }
            }
            sb.Append(']');
        }

        private static void AppendTurns(StringBuilder sb, SpectatorSession session, LlmConfig config)
        {
            sb.Append(",\"turns\":[");
            for (int i = 0; i < session.TurnRecords.Count; i++)
            {
                if (i > 0) sb.Append(',');
                SpectatorTurnRecord record = session.TurnRecords[i];
                sb.Append('{');
                sb.Append("\"season\":").Append(record.Season.ToString(CultureInfo.InvariantCulture));
                Field(sb, "seat_id", record.SeatId, config, true);
                Field(sb, "faction", record.FactionName, config, true);
                sb.Append(",\"requests\":").Append(record.Requests.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"actions\":").Append(record.Actions.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"accepted\":").Append(record.Accepted.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"rejected\":").Append(record.Rejected.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"invalid\":").Append(record.Invalid.ToString(CultureInfo.InvariantCulture));
                Field(sb, "last_summary", record.LastSummary, config, true);
                Field(sb, "persona_id", record.PersonaId, config, true);
                Field(sb, "last_command_json", record.LastCommandJson, config, true);
                Field(sb, "last_result", record.LastResult, config, true);
                Field(sb, "ended_by", record.EndedBy, config, true);
                Field(sb, "end_reason", record.EndReason.ToString(), config, true);
                Field(sb, "end_reason_text", record.EndReasonText, config, true);
                if (!string.IsNullOrEmpty(record.PromptSizeJson))
                    sb.Append(",\"prompt_size\":").Append(record.PromptSizeJson);
                sb.Append('}');
            }
            sb.Append(']');
        }

        private static void AppendStrings(StringBuilder sb, string key, List<string> values,
            LlmConfig config)
        {
            sb.Append(",\"").Append(key).Append("\":[");
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Str(values[i], config));
            }
            sb.Append(']');
        }

        private static void Field(StringBuilder sb, string key, string value, LlmConfig config,
            bool comma)
        {
            if (comma) sb.Append(',');
            sb.Append('"').Append(key).Append("\":").Append(Str(value, config));
        }

        private static string Str(string value, LlmConfig config)
        {
            if (value == null) return "null";
            string key = config == null ? null : config.ApiKeyValue;
            if (!string.IsNullOrEmpty(key)) value = value.Replace(key, "[redacted]");
            return MiniJson.Str(value);
        }

        private static string NullableLong(long? value)
            => value.HasValue && value.Value != 0
                ? value.Value.ToString(CultureInfo.InvariantCulture) : "null";

        private static long? TokenTotal(long? value)
            => value.HasValue && value.Value != 0 ? value : (long?)null;

        private static string Cost(double? value)
            => value.HasValue
                ? MiniJson.Str(value.Value.ToString("0.########", CultureInfo.InvariantCulture))
                : "null";

        private static string Utc(DateTime value)
            => value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        private static string SafeName(string value)
        {
            if (string.IsNullOrEmpty(value)) return "run";
            var sb = new StringBuilder(value.Length);
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (char c in value)
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            return sb.Length == 0 ? "run" : sb.ToString();
        }
    }
}
