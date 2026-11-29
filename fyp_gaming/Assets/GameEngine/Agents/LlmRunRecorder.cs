using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace LuanShi.Engine
{
    /// <summary>
    /// Receives one already-serialized JSON line per model request attempt. Implementations must be
    /// local-only sinks; the runner is responsible for never putting the API key in the line.
    /// </summary>
    public interface ILlmRunRecorder
    {
        /// <summary>
        /// Record one line under an explicit run id. Passing the id per call (rather than through
        /// mutable binding state) keeps two runners that share one recorder on separate files.
        /// </summary>
        void Record(string runId, string jsonLine);
    }

    /// <summary>
    /// Local JSONL recorder: one file per run id in the host-supplied directory. Writing is
    /// best-effort so a disk problem cannot break a turn; <see cref="LastWriteError"/> is a safe
    /// diagnostic that never includes file contents or the API key.
    /// </summary>
    public sealed partial class LlmRunRecorder : ILlmRunRecorder, ILlmExchangeRecorder
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly object _gate = new object();
        private string _runId;

        public string DirectoryPath { get; }
        public string RunId { get { lock (_gate) return _runId; } }
        public string ReplayBootstrapPath
        {
            get
            {
                lock (_gate)
                    return _runId == null ? null : Path.Combine(DirectoryPath, SafeName(_runId) + "-bootstrap.json");
            }
        }
        public string LastWriteError { get; private set; }

        public LlmRunRecorder(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
                throw new ArgumentException("a run directory is required", nameof(directory));
            DirectoryPath = Path.GetFullPath(directory);
        }

        /// <summary>
        /// Bind the recorder's display <see cref="FilePath"/> to a runner's id. Recording itself is
        /// always explicit per <see cref="Record(string,string)"/> call, so sharing a recorder does
        /// not route lines into the wrong run file.
        /// </summary>
        internal void UseRunId(string runId)
        {
            if (string.IsNullOrWhiteSpace(runId)) return;
            lock (_gate)
            {
                if (_runId == null) _runId = runId;
            }
        }

        public string FilePath
        {
            get
            {
                lock (_gate)
                {
                    if (_runId == null)
                        _runId = "run-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff") + "-"
                               + Guid.NewGuid().ToString("N").Substring(0, 8);
                    return Path.Combine(DirectoryPath, SafeName(_runId) + ".jsonl");
                }
            }
        }

        public void Record(string runId, string jsonLine)
        {
            if (jsonLine == null) return;
            if (string.IsNullOrWhiteSpace(runId))
            {
                LastWriteError = "run record could not be written";
                return;
            }
            try
            {
                string path = Path.Combine(DirectoryPath, SafeName(runId) + ".jsonl");
                lock (_gate)
                {
                    Directory.CreateDirectory(DirectoryPath);
                    File.AppendAllText(path, jsonLine + "\n", Utf8NoBom);
                    if (_runId == null) _runId = runId;
                    LastWriteError = null;
                }
            }
            catch (Exception)
            {
                // Best effort: recording must never abort a turn or echo document contents.
                LastWriteError = "run record could not be written";
            }
        }

        /// <summary>
        /// Write the canonical match-start snapshot before any request is dispatched. Unlike request
        /// telemetry, this is required evidence: callers must stop the match if it cannot be saved.
        /// It contains hidden canonical state and must remain in the local ignored runs directory.
        /// </summary>
        public string WriteReplayBootstrap(GameEngine engine, int seed, LlmConfig config,
            string buildRevision, string hostMode, int plannedSeasons)
        {
            string runId;
            lock (_gate) runId = _runId;
            if (string.IsNullOrWhiteSpace(runId))
                throw new InvalidOperationException("replay bootstrap unavailable: run id not bound");
            string json = ReplayBootstrap.BuildJson(engine, seed, runId, config,
                buildRevision, hostMode, plannedSeasons);
            string path = Path.Combine(DirectoryPath, SafeName(runId) + "-bootstrap.json");
            try
            {
                lock (_gate)
                {
                    Directory.CreateDirectory(DirectoryPath);
                    File.WriteAllText(path, json, Utf8NoBom);
                    LastWriteError = null;
                }
                return path;
            }
            catch (Exception)
            {
                LastWriteError = "replay bootstrap could not be written";
                throw new IOException(LastWriteError);
            }
        }

        private static string SafeName(string value)
        {
            var sb = new StringBuilder(value.Length);
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (char c in value)
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            return sb.Length == 0 ? "run" : sb.ToString();
        }
    }

    // Recording helpers kept beside the recorder so each source file stays small. They are part of
    // LlmTurnRunner's main-thread turn implementation and use only already-captured values.
    public sealed partial class LlmTurnRunner
    {
        private int _unknownUsageRequests;
        private long _reportedInput;
        private long _reportedOutput;

        /// <summary>Requests whose provider usage was missing; their cost is not in any total.</summary>
        public int UnknownUsageRequests => _unknownUsageRequests;

        /// <summary>Sum of usage the provider did report. A lower bound when requests are unknown.</summary>
        public long ReportedInputTokens => _reportedInput;

        /// <summary>Sum of usage the provider did report. A lower bound when requests are unknown.</summary>
        public long ReportedOutputTokens => _reportedOutput;

        /// <summary>Unreported transport failures tolerated in the current match under the allowance.</summary>
        public int UnknownTransportRequests => _matchUnknownTransport;

        /// <summary>
        /// A transport failure or timeout with no HTTP status produced no reply to read usage from. It
        /// may still have been billed by the provider. No token figure is invented for it: it is only
        /// counted, and tolerated while the explicit allowance lasts.
        /// </summary>
        private bool TolerateUnknownTransport(LlmResponse response)
        {
            if (response.Ok || response.HttpStatus.HasValue) return false;
            if (response.Error != LlmErrorKind.Network && response.Error != LlmErrorKind.Timeout)
                return false;
            if (_matchUnknownTransport >= _config.MaxUnknownTransportRequests) return false;
            _matchUnknownTransport++;
            return true;
        }

        private void TrackUsage(LlmResponse response)
        {
            if (response == null) return;
            LoopTally(response);
            if (!response.InputTokens.HasValue || !response.OutputTokens.HasValue)
            {
                _inputUnknown = true;
                _outputUnknown = true;
                _costKnown = false;
                _unknownUsageRequests++;
                // Totals and cost stay unknown either way. Any missing usage fails closed under a
                // ceiling unless it is a no-reply transport failure within the explicit allowance.
                if (!TolerateUnknownTransport(response)) _matchUsageUnknown = true;
                return;
            }
            _reportedInput += response.InputTokens.Value;
            _reportedOutput += response.OutputTokens.Value;

            _totalInput = (_totalInput ?? 0) + response.InputTokens.Value;
            _totalOutput = (_totalOutput ?? 0) + response.OutputTokens.Value;
            _matchInput += response.InputTokens.Value;
            _matchOutput += response.OutputTokens.Value;
            if (_config.UsdPerMTokIn.HasValue && _config.UsdPerMTokOut.HasValue)
            {
                _cost += response.InputTokens.Value / 1000000.0 * _config.UsdPerMTokIn.Value
                       + response.OutputTokens.Value / 1000000.0 * _config.UsdPerMTokOut.Value;
            }
            else
            {
                _costKnown = false;
            }
        }

        private bool TurnTimeExpired()
        {
            int seconds = Math.Max(0, _config.MaxTurnSeconds);
            return _clock != null && _clock.Elapsed.TotalSeconds >= seconds;
        }

        /// <summary>
        /// Opt-in deliberation wall-time cap, polled only while a provider request is in flight so a
        /// slow reply cannot outlive it. Zero/negative adds no extra limit. Admission-time wall checks
        /// stay with the ledger and its clock.
        /// </summary>
        private bool DeliberationWallExpired()
            => DeliberationActive && _config.MaxDeliberationTurnMillis > 0 && _clock != null
               && _clock.ElapsedMilliseconds >= _config.MaxDeliberationTurnMillis;

        private bool RequestTimedOut(InFlight flight)
            => _config.RequestTimeoutMs > 0 && ElapsedMs(flight) >= _config.RequestTimeoutMs;

        private int ElapsedMs(InFlight flight)
        {
            if (_clock == null) return 0;
            long elapsed = _clock.ElapsedMilliseconds - flight.StartedMs;
            return elapsed < 0 ? 0 : (int)Math.Min(int.MaxValue, elapsed);
        }

        private int RemainingRequests()
            => Math.Max(0, _config.MaxRequestsPerTurn - RequestsThisTurn);

        private int RemainingActions()
            => Math.Max(0, _config.MaxActionsPerTurn - ActionsThisTurn);

        private void AddHistory(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            _history.Add(Limit(Redact(line), 240));
            while (_history.Count > HistoryLimit) { _history.RemoveAt(0); CountHistoryDrop(); }
        }

        private static string HistoryLine(LlmAction action, string result)
        {
            string target = string.IsNullOrEmpty(action.TargetId) ? "" : " " + action.TargetId;
            return action.Type + target + " -> " + result;
        }

        private static string ErrorText(LlmResponse response)
            => string.IsNullOrEmpty(response.ErrorDetail)
                ? response.Error.ToString()
                : response.Error + ": " + response.ErrorDetail;

        private string Redact(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;
            // The configured key is always removed; common bearer/sk- token shapes are also
            // redacted defensively so model/game text cannot leak a credential into run evidence.
            return LlmResponseDiagnostics.RedactForCapture(value, _config.ApiKeyValue);
        }

        private bool IsNoteStepRecord(string inquiryTool, string commandJson)
            => string.IsNullOrEmpty(inquiryTool) && commandJson == null
               && (string.Equals(LastResult, "note saved", StringComparison.Ordinal)
                   || (LastResult != null && (LastResult.StartsWith("invalid note", StringComparison.Ordinal)
                       || LastResult.StartsWith("strategic note storage", StringComparison.Ordinal))));

        private static string Limit(string value, int max)
        {
            if (string.IsNullOrEmpty(value)) return value;
            return value.Length <= max ? value : value.Substring(0, max);
        }

        private static string Hash(string text)
        {
            byte[] hash;
            using (SHA256 sha = SHA256.Create())
                hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""));
            var sb = new StringBuilder(64);
            foreach (byte b in hash) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        private void WriteRecord(InFlight flight, LlmResponse response, bool parseOk,
            string commandJson, bool? resultOk, string resultError,
            string inquiryTool = null, int? inquiryResultChars = null)
        {
            // Opt-in experiment only: what the model chose, host-measured timing and command points.
            string deliberationEvent = TakeDeliberationEvent(flight, parseOk, commandJson, resultOk,
                inquiryTool);

            bool isProviderFailure = response == null || response.Error != LlmErrorKind.None;
            bool isCancelled = response != null && response.Error == LlmErrorKind.Cancelled;
            bool isEmpty = !parseOk && !isProviderFailure && string.IsNullOrWhiteSpace(response?.Text);
            bool isNote = IsNoteStepRecord(inquiryTool, commandJson);
            bool isEndTurn = string.IsNullOrEmpty(inquiryTool) && string.Equals(LastResult, "end_turn", StringComparison.Ordinal);

            string stepInquiryQuery = _pendingStepInquiryQuery;
            string stepInquiryPreview = _pendingStepInquiryPreview;
            string stepNoteText = _pendingStepNoteText;
            _pendingStepInquiryQuery = null;
            _pendingStepInquiryPreview = null;
            _pendingStepNoteText = null;

            bool isActionOrEndTurnStep = string.IsNullOrEmpty(inquiryTool) && !isNote && parseOk && !isProviderFailure;

            StepRecorded?.Invoke(new LlmRunnerStepEvent
            {
                Season = flight.Season,
                RequestIndex = flight.RequestIndex,
                SeatId = _seatId,
                FactionName = _factionName,
                PersonaId = CurrentPersonaId,
                PromptVersion = flight.PromptVersion ?? PromptBuilder.ActivePromptVersion,
                ObservationHash = flight.ObservationHash,
                ObservationJsonChars = flight.ObservationJson != null ? (int?)flight.ObservationJson.Length : null,
                SystemPrompt = LastSystemPrompt,
                UserPrompt = LastUserPrompt,
                PromptExcerpt = LastPromptExcerpt,
                ResponseText = Limit(Redact(response?.Text), isNote ? int.MaxValue : 2000),
                ContextReportJson = ContextReportJsonForSeat(_seatId),
                SpatialTruncationJson = flight.SpatialTruncation?.ToJson(),
                ParseOk = parseOk,
                CommandJson = commandJson,
                ResultOk = resultOk,
                ResultError = Redact(resultError),
                InquiryTool = inquiryTool,
                InquiryResultChars = inquiryResultChars,
                InquiryQuerySummary = stepInquiryQuery,
                InquiryResultPreview = stepInquiryPreview,
                IsStrategicNote = isNote,
                StrategicNoteText = stepNoteText,
                ContextObsJson = Redact(flight.ObservationJson),
                IsEndTurn = isEndTurn,
                IsProviderFailure = isProviderFailure,
                IsCancelled = isCancelled,
                IsEmptyResponse = isEmpty,
                ErrorKind = response != null ? response.Error.ToString() : LlmErrorKind.Network.ToString(),
                WrittenSummary = isActionOrEndTurnStep ? LastWrittenSummary : null,
                WrittenReason = isActionOrEndTurnStep ? LastWrittenReason : null,
                InputTokens = response?.InputTokens,
                OutputTokens = response?.OutputTokens,
                ReasoningTokens = response?.ReasoningTokens,
                LatencyMs = response != null ? (int?)response.LatencyMs : null,
            });

            if (_recorder == null) return;
            // The exact prompt and the full provider body are written to ignored run evidence.
            // Capture is best-effort and must never abort or alter the turn.
            CaptureExchangeResult(flight, response, parseOk, commandJson, resultOk, resultError,
                inquiryTool, inquiryResultChars, deliberationEvent);
            try
            {
                var parts = new List<string>(40);
                parts.Add(Str("run_id", _runId));
                parts.Add(Num("game_seed", _seed));
                parts.Add(Num("seed", _seed));
                parts.Add(Str("provider", _transport.Provider));
                parts.Add(Str("model", _transport.Model));
                // Only when set, so an unset run keeps byte-identical records.
                string effectiveEffort = _config.EffectiveReasoningEffort;
                if (effectiveEffort.Length > 0) parts.Add(Str("reasoning_effort", effectiveEffort));
                if (_config.DiversifiedMarchOptions) parts.Add(Str("march_options", "diversified"));
                // The version/hash actually sent for this request (a non-planning host stays on
                // demo-slice-3 even while the default planning prompt is demo-slice-4).
                parts.Add(Str("prompt_version", flight.PromptVersion ?? PromptBuilder.ActivePromptVersion));
                parts.Add(Str("schema_hash", flight.SchemaHash ?? PromptBuilder.SchemaHash()));
                parts.Add(Str("seat_id", _seatId));
                parts.Add(Num("turn_token", _turnToken));
                parts.Add(Num("season", flight.Season));
                parts.Add(Str("observation_hash", flight.ObservationHash));
                // The observation can legitimately contain player-entered or imported text; redact
                // credentials before it reaches local evidence (the hash above still covers the
                // exact dispatched bytes).
                parts.Add(Str("observation_json", Redact(flight.ObservationJson)));
                parts.Add("\"balance_profile\":" + (flight.Observation?.Balance ?? BalanceProfile.Standard).ToJson());
                parts.Add(Str("scenario_id", flight.Observation?.ScenarioId));
                if (_recorder is LlmRunRecorder fileRecorder && fileRecorder.ReplayBootstrapPath != null)
                    parts.Add(Str("replay_bootstrap_path", "runs/" + Path.GetFileName(fileRecorder.ReplayBootstrapPath)));
                parts.Add(Num("request_index", flight.RequestIndex));
                // The same id the exchange sidecar carries, so a run row joins its prompt directly.
                parts.Add(Str("exchange_id", ExchangeIdFor(flight.RequestIndex)));
                parts.Add(Num("latency_ms", response == null ? 0 : response.LatencyMs));
                parts.Add(nullableInt("input_tokens", response?.InputTokens));
                parts.Add(nullableInt("output_tokens", response?.OutputTokens));
                // A strategic note is saved whole, so its reply is recorded whole.
                parts.Add(Str("raw_model_text", Limit(Redact(response?.Text),
                    IsNoteStepRecord(inquiryTool, commandJson) ? int.MaxValue : 4000)));
                parts.Add(Bool("parse_ok", parseOk));
                parts.Add(Str("command_json", commandJson));
                parts.Add(nullableBool("result_ok", resultOk));
                parts.Add(Str("result_error", Redact(resultError)));
                parts.Add(Str("state_after", State.ToString()));
                parts.Add(Str("error_kind", response == null
                    ? LlmErrorKind.Network.ToString() : response.Error.ToString()));
                parts.Add(Str("error_detail", Redact(response?.ErrorDetail)));
                parts.Add(Str("provider_request_id", Redact(response?.ProviderRequestId)));
                // Provider accounting. Every one of these is explicitly null when the provider did
                // not supply it; null never means zero. content_chars/trimmed state distinguish an
                // empty answer from a whitespace-only one under JSON mode.
                parts.Add(Str("finish_reason", Redact(response?.FinishReason)));
                parts.Add(nullableInt("reasoning_tokens", response?.ReasoningTokens));
                parts.Add(nullableInt("total_tokens", response?.TotalTokens));
                parts.Add(nullableInt("http_status", response?.HttpStatus));
                parts.Add(nullableInt("reasoning_content_chars", response?.ReasoningContentChars));
                parts.Add(Num("content_chars", response?.Text?.Length ?? 0));
                parts.Add(Bool("content_trimmed_empty",
                    response?.Text != null && response.Text.Trim().Length == 0));
                parts.Add(Num("max_output_tokens", flight.MaxOutputTokens));
                parts.Add(Str("response_diagnostic",
                    Redact(LlmResponseDiagnostics.Describe(response, flight.MaxOutputTokens))));
                parts.Add(nullableDouble("cost_usd", CostUsd));
                parts.Add(Num("requests_this_turn", RequestsThisTurn));
                parts.Add(Num("actions_this_turn", ActionsThisTurn));
                parts.Add(Num("invalid_this_turn", InvalidThisTurn));
                parts.Add(Num("total_requests", TotalRequests));
                // Optional fields keep old JSONL readers working. Only the tool name and a bounded
                // size are recorded; the private result text never enters the run record.
                if (!string.IsNullOrEmpty(inquiryTool))
                {
                    parts.Add(Str("inquiry_tool", inquiryTool));
                    parts.Add(nullableInt("inquiry_result_chars", inquiryResultChars));
                }
                if (deliberationEvent != null)
                {
                    parts.Add("\"deliberation_event\":" + deliberationEvent);
                    if (LastContextReportJson != null)
                        parts.Add("\"context_report\":" + LastContextReportJson);
                }
                if (flight.SpatialTruncation != null)
                    parts.Add("\"spatial_truncation\":" + flight.SpatialTruncation.ToJson());
                // Only a reflection-loop run carries this field, so other records stay byte-identical.
                if (flight.LoopJson != null) parts.Add("\"loop\":" + flight.LoopJson);
                _recorder.Record(_runId, "{" + string.Join(",", parts) + "}");
            }
            catch (Exception)
            {
                // A recorder fault must never mutate or abort a turn.
            }
        }

        private static string Str(string key, string value)
            => "\"" + key + "\":" + MiniJson.Str(value);
        private static string Num(string key, int value)
            => "\"" + key + "\":" + MiniJson.Num(value);
        private static string Bool(string key, bool value)
            => "\"" + key + "\":" + (value ? "true" : "false");
        private static string nullableInt(string key, int? value)
            => "\"" + key + "\":" + (value.HasValue ? MiniJson.Num(value.Value) : "null");
        private static string nullableBool(string key, bool? value)
            => "\"" + key + "\":" + (value.HasValue ? (value.Value ? "true" : "false") : "null");
        // StrictJson accepts integers only; costs are therefore written as an invariant decimal string
        // (or null when unknown) so the whole record line remains strictly parseable.
        private static string nullableDouble(string key, double? value)
            => "\"" + key + "\":" + (value.HasValue
                ? MiniJson.Str(value.Value.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture))
                : "null");
    }
}
