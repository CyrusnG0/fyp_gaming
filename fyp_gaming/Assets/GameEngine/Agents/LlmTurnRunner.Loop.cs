using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LuanShi.Engine
{
    /// <summary>The stage of the opt-in reflection loop a provider request belongs to.</summary>
    public enum LoopStage { Off = 0, Think = 1, Act = 2, Close = 3 }

    /// <summary>Requests, usage and tool calls one stage spent in one turn. Unknown usage is counted, never zeroed.</summary>
    public sealed class LoopStageTally
    {
        public int Requests;
        public long InputTokens;
        public long OutputTokens;
        public int UnknownUsage;
        public int Inquiries;
        public int Notes;
        public int Orders;

        public string ToJson()
            => "{\"requests\":" + Requests.ToString(CultureInfo.InvariantCulture)
               + ",\"input_tokens\":" + InputTokens.ToString(CultureInfo.InvariantCulture)
               + ",\"output_tokens\":" + OutputTokens.ToString(CultureInfo.InvariantCulture)
               + ",\"unknown_usage\":" + UnknownUsage.ToString(CultureInfo.InvariantCulture)
               + ",\"inquiries\":" + Inquiries.ToString(CultureInfo.InvariantCulture)
               + ",\"notes\":" + Notes.ToString(CultureInfo.InvariantCulture)
               + ",\"orders\":" + Orders.ToString(CultureInfo.InvariantCulture) + "}";
    }

    /// <summary>
    /// Opt-in THINK -> ACT -> CLOSE protocol. THINK is a dedicated first request (a note, or one
    /// read-only inquiry first) that executes nothing. ACT is the existing order loop plus an
    /// engine-confirmed account of the last order. CLOSE is one extra request after the last order or
    /// a voluntary end_turn; it executes nothing, is never retried and cannot change how the turn
    /// ended. Every stage request is an ordinary counted provider request on the shared ledger.
    /// With <see cref="LlmConfig.ReflectionLoopActive"/> false none of this runs.
    /// </summary>
    public sealed partial class LlmTurnRunner
    {
        private sealed class LoopPendingClose
        {
            public EndReason End;
            public string Failure;
            public RunnerState State;
            public string Status;
            public string StopDetail;
            public string Why;
            public string LastResult;
            public string LastCommand;
        }

        private sealed class LoopAccount
        {
            public Observation Before;
            public string Order;
            public bool Accepted;
            public string Error;
        }

        private LoopStage _loopStage;
        private readonly LoopStageTally[] _loopTally =
            { new LoopStageTally(), new LoopStageTally(), new LoopStageTally(), new LoopStageTally() };
        private LoopAccount _loopAccount;
        private LoopPendingClose _closePending;
        private bool _closeFinalizing;
        private string _closeOutcome = "none";
        private string _closeDetail;
        private int _closeNoteChars;
        private int _thinkNoteChars;
        private bool _thinkNoteSaved;
        private int _loopDiffHeaders;
        private bool? _thinkNoteDelivered;
        private int _thinkPreviousNoteChars;

        /// <summary>True only for the opt-in reflection loop (flag on and deliberation on).</summary>
        public bool LoopActive => _config != null && _config.ReflectionLoopActive;

        /// <summary>The stage of the request now in flight (or the next one); Off when the loop is off.</summary>
        public LoopStage CurrentLoopStage => _loopStage;

        /// <summary>none | completed | completed_no_note | failed | skipped. Never "completed" unless the note was saved.</summary>
        public string CloseOutcome => LoopActive ? ResolvedCloseOutcome() : "none";
        public string CloseDetail => _closeDetail;

        public LoopStageTally LoopTallyFor(LoopStage stage) => _loopTally[(int)stage];

        private void ResetLoopTurnState()
        {
            _loopStage = LoopActive ? LoopStage.Think : LoopStage.Off;
            foreach (LoopStageTally tally in _loopTally)
            {
                tally.Requests = 0; tally.InputTokens = 0; tally.OutputTokens = 0;
                tally.UnknownUsage = 0; tally.Inquiries = 0; tally.Notes = 0; tally.Orders = 0;
            }
            _loopAccount = null;
            _closePending = null;
            _closeFinalizing = false;
            _closeOutcome = "none";
            _closeDetail = null;
            _closeNoteChars = 0;
            _thinkNoteChars = 0;
            _thinkNoteSaved = false;
            _loopDiffHeaders = 0;
            _thinkNoteDelivered = null;
            _thinkPreviousNoteChars = 0;
        }

        private string ResolvedCloseOutcome()
        {
            if (_closeOutcome != "none") return _closeOutcome;
            if (EndReason == EndReason.None) return "none";
            // A request that was sent but never produced an outcome (the host cancelled the turn) did
            // not complete. A turn that ended on a path that never offered a close (invalid limit,
            // failure, time, game over) did not attempt one; the turn record says why.
            return _loopTally[(int)LoopStage.Close].Requests > 0 ? "failed" : "skipped";
        }

        // ---- startup assertion and capacity reservation ---------------------------------

        /// <summary>Refuses to run when the caps cannot fit THINK + one action + CLOSE (fail loudly).</summary>
        private bool LoopConfigInvalid()
        {
            if (_config == null || !_config.EnableReflectionLoop) return false;
            IReadOnlyList<string> errors = _config.ReflectionLoopStartupErrors();
            if (errors.Count == 0) return false;
            _stopDetail = "reflection_loop_configuration";
            FinishFailed("reflection loop configuration invalid: " + string.Join(",", errors),
                EndReason.DeliberationLimit);
            return true;
        }

        /// <summary>
        /// Keeps the last request slot of the turn and of the session for CLOSE: a non-close request
        /// is dispatched only while at least two remain (three before THINK, so an order can still
        /// follow). When ACT finds only the reserved slot left it ends by the request limit and CLOSE
        /// takes it. Returns false when the turn was ended (or CLOSE started) here.
        /// </summary>
        private bool LoopReserveOk()
        {
            if (!LoopActive || _loopStage == LoopStage.Close) return true;
            DeliberationBudgetSnapshot snap = _deliberationLedger?.Snapshot();
            if (snap == null) return true;
            // The ledger's turn bucket is rebound to this seat only after this check, so at the first
            // request of a turn it still holds the previous turn's total: use the runner's own count.
            long turnLeft = _config.MaxRequestsPerTurn - RequestsThisTurn;
            long sessionLeft = _config.MaxTotalRequests - Math.Max(TotalRequests, snap.Session?.Requests ?? 0);
            long need = _loopStage == LoopStage.Think ? 3 : 2;
            if (turnLeft >= need && sessionLeft >= need) return true;
            bool turnBound = turnLeft < need;
            EndReason end = turnBound ? EndReason.RequestLimit : EndReason.SessionRequestLimit;
            string reason = turnBound ? "request limit reached (kept for the closing request)"
                : "session request limit reached (kept for the closing request)";
            if (_loopStage == LoopStage.Think)
            {
                FinishLimit(reason, end);
                return false;
            }
            LoopBeginClose(end, reason, "limit: " + reason, "the request budget is nearly used");
            return false;
        }

        // ---- close -----------------------------------------------------------------------

        /// <summary>
        /// Starts the single CLOSE request. The turn's own end reason is parked and restored when the
        /// close finishes, whatever its outcome, so a close can never turn a normal end into a failure.
        /// </summary>
        private void LoopBeginClose(EndReason end, string failure, string status, string why)
        {
            _closePending = new LoopPendingClose
            {
                End = end, Failure = failure, State = RunnerState.Finished, Status = status,
                StopDetail = _stopDetail, Why = why, LastResult = LastResult, LastCommand = LastCommandJson,
            };
            _loopStage = LoopStage.Close;
            Status = "closing request";
            AddActivity("close", "Closing request offered (" + why + ").");
            StartRequest();
        }

        /// <summary>
        /// Any terminal path reached while the CLOSE request is pending or in flight belongs to the
        /// close, not to the turn: record it as failed (a request was sent) or skipped (none was) and
        /// finish with the parked original reason instead.
        /// </summary>
        private void LoopInterceptTerminal(ref RunnerState state, ref string status)
        {
            if (!LoopActive || _loopStage != LoopStage.Close || _closeFinalizing || _closePending == null) return;
            if (EndReason == EndReason.GameOver || EndReason == EndReason.Cancelled) return;
            string cause = EndReason + (string.IsNullOrEmpty(FailureReason) ? "" : ": " + FailureReason)
                + (string.IsNullOrEmpty(_stopDetail) ? "" : " [" + _stopDetail + "]");
            _closeOutcome = _loopTally[(int)LoopStage.Close].Requests > 0 ? "failed" : "skipped";
            _closeDetail = Limit(Redact(cause), 240);
            LoopRestorePending(out state, out status);
        }

        private void LoopRestorePending(out RunnerState state, out string status)
        {
            LoopPendingClose p = _closePending;
            EndReason = p.End;
            FailureReason = p.Failure;
            _stopDetail = p.StopDetail;
            LastResult = p.LastResult;
            LastCommandJson = p.LastCommand;
            _closeFinalizing = true;
            state = p.State;
            status = p.Status;
        }

        private void LoopFinishPending()
        {
            LoopRestorePending(out RunnerState state, out string status);
            FinishTerminal(state, status);
        }

        private void LoopCloseNotCompleted(InFlight flight, LlmResponse response, string detail)
        {
            _closeOutcome = "failed";
            _closeDetail = Limit(Redact(detail), 240);
            LastResult = "close failed: " + detail;
            AddActivity("validation", "Closing request did not complete: " + detail);
            WriteRecord(flight, response, false, null, null, detail);
            LoopFinishPending();
        }

        private void HandleLoopCloseReply(InFlight flight, LlmResponse response, LlmAction action)
        {
            if (action.EndTurn)
            {
                _closeOutcome = "completed_no_note";
                LastResult = "close: end_turn";
                LastWrittenSummary = Limit(Redact(action.Summary), 200);
                LastWrittenReason = Limit(Redact(action.Reason), 240);
                AddActivity("close", "Closing request answered end_turn; no note.");
                WriteRecord(flight, response, true, null, null, null);
                LoopFinishPending();
                return;
            }
            LoopCloseNotCompleted(flight, response, "order_not_executed_in_close");
        }

        // ---- think -----------------------------------------------------------------------

        private void HandleLoopThinkOrder(InFlight flight, LlmResponse response)
        {
            InvalidThisTurn++;
            LastSummary = null;
            LastWrittenSummary = null;
            LastWrittenReason = null;
            LastCommandJson = null;
            LastResult = "think stage: order not executed";
            AddActivity("validation", "THINK executes no order; the reply was not executed.");
            AddHistory("order not executed: THINK accepts only a note (or one inquiry)");
            Status = "think stage: order not executed; requesting note";
            SetDeliberationEvent("no_decision", null, "think_order_refused", 0, null, flight);
            WriteRecord(flight, response, false, null, null, "think_stage_order_refused");
            if (InvalidThisTurn >= _config.MaxInvalidPerTurn)
                FinishLimit("invalid-response limit reached", EndReason.InvalidResponseLimit);
            else
                StartRequest();
        }

        // ---- act account and stage prompt block ------------------------------------------

        private void LoopCaptureAccount(InFlight flight, LlmAction action, bool accepted, string error)
        {
            _loopAccount = new LoopAccount
            {
                Before = flight.Observation,
                Order = ActivityCommandText(action),
                Accepted = accepted,
                Error = accepted ? null : error,
            };
            _loopTally[(int)LoopStage.Act].Orders++;
        }

        /// <summary>
        /// The stage block for the request about to be built, plus (after an order) the account of
        /// that order from the same seat's before and after views. Null when the loop is off.
        /// </summary>
        private string LoopBuildSection(Observation observation, int requestsLeft, out LoopDiffResult diff)
        {
            diff = null;
            if (!LoopActive) return null;
            string stage;
            switch (_loopStage)
            {
                case LoopStage.Think: stage = PromptBuilder.ThinkStageSection(requestsLeft); break;
                case LoopStage.Close:
                    stage = PromptBuilder.CloseStageSection(_closePending?.Why); break;
                default: stage = PromptBuilder.ActStageSection(); break;
            }
            if (_loopAccount != null && _loopStage != LoopStage.Think)
            {
                diff = LoopObservationDiff.Render(_loopAccount.Before, observation, _loopAccount.Order,
                    _loopAccount.Accepted, _loopAccount.Error);
                stage = stage.TrimEnd('\n') + "\n" + diff.Text + "\n";
            }
            return stage;
        }

        /// <summary>Swaps an account that cannot fit the prompt budget for an explicit "unknown" line.</summary>
        private string LoopSectionWithoutDiff(int requestsLeft, out LoopDiffResult diff)
        {
            diff = null;
            string stage = _loopStage == LoopStage.Close
                ? PromptBuilder.CloseStageSection(_closePending?.Why) : PromptBuilder.ActStageSection();
            if (_loopAccount == null) return stage;
            return stage.TrimEnd('\n') + "\n"
                + LoopObservationDiff.Unavailable(_loopAccount.Order, _loopAccount.Accepted) + "\n";
        }

        /// <summary>The per-request <c>loop</c> evidence object attached to the run record.</summary>
        private string LoopRequestJson(LoopDiffResult diff, bool diffOmitted, bool notePresent)
        {
            bool delivered = notePresent && LastNoteOmittedChars == 0;
            if (_loopStage == LoopStage.Think)
            {
                _thinkNoteDelivered = notePresent ? delivered : (bool?)null;
                _thinkPreviousNoteChars = notePresent ? _strategicNote.Length : 0;
            }
            if (diff != null && diff.DiffAvailable) _loopDiffHeaders++;
            var sb = new StringBuilder(200);
            sb.Append("{\"stage\":").Append(MiniJson.Str(_loopStage.ToString().ToLowerInvariant()));
            sb.Append(",\"diff_present\":").Append(diff != null && diff.DiffAvailable ? "true" : "false");
            sb.Append(",\"diff_omitted_for_size\":").Append(diffOmitted ? "true" : "false");
            sb.Append(",\"diff_changes\":").Append((diff?.Changes ?? 0).ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"new_events_shown\":").Append((diff?.NewEventsShown ?? 0).ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"diff_truncated\":").Append(diff != null && diff.Truncated ? "true" : "false");
            sb.Append(",\"note_present\":").Append(notePresent ? "true" : "false");
            sb.Append(",\"note_delivered\":").Append(delivered ? "true" : "false");
            sb.Append(",\"note_omitted_chars\":").Append(LastNoteOmittedChars.ToString(CultureInfo.InvariantCulture));
            sb.Append('}');
            return sb.ToString();
        }

        // ---- accounting ------------------------------------------------------------------

        private void LoopTally(LlmResponse response)
        {
            if (!LoopActive || response == null) return;
            LoopStageTally tally = _loopTally[(int)_loopStage];
            if (!response.InputTokens.HasValue || !response.OutputTokens.HasValue) { tally.UnknownUsage++; return; }
            tally.InputTokens += response.InputTokens.Value;
            tally.OutputTokens += response.OutputTokens.Value;
        }

        private void LoopCount(string kind)
        {
            if (!LoopActive) return;
            LoopStageTally tally = _loopTally[(int)_loopStage];
            if (kind == "inquiry") tally.Inquiries++;
            else if (kind == "note") tally.Notes++;
        }

        /// <summary>The per-turn <c>loop_turn</c> summary written into the turn_end exchange record.</summary>
        private string LoopTurnJson()
        {
            var sb = new StringBuilder(480);
            sb.Append("{\"stages\":{\"think\":").Append(_loopTally[(int)LoopStage.Think].ToJson());
            sb.Append(",\"act\":").Append(_loopTally[(int)LoopStage.Act].ToJson());
            sb.Append(",\"close\":").Append(_loopTally[(int)LoopStage.Close].ToJson()).Append('}');
            sb.Append(",\"think_note_saved\":").Append(_thinkNoteSaved ? "true" : "false");
            sb.Append(",\"think_note_chars\":").Append(_thinkNoteChars.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"previous_note_chars_at_think\":").Append(_thinkPreviousNoteChars.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"previous_note_delivered_at_think\":").Append(
                _thinkNoteDelivered.HasValue ? (_thinkNoteDelivered.Value ? "true" : "false") : "null");
            sb.Append(",\"diff_headers_shown\":").Append(_loopDiffHeaders.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"closing\":{\"attempted\":").Append(
                _loopTally[(int)LoopStage.Close].Requests > 0 ? "true" : "false");
            sb.Append(",\"outcome\":").Append(MiniJson.Str(ResolvedCloseOutcome()));
            string outcome = ResolvedCloseOutcome();
            sb.Append(",\"detail\":").Append(MiniJson.Str(_closeDetail
                ?? (outcome == "skipped" ? "not offered: " + EndReason
                    : outcome == "failed" ? "abandoned: " + EndReason : null)));
            sb.Append(",\"note_chars\":").Append(_closeNoteChars.ToString(CultureInfo.InvariantCulture));
            // Stated explicitly: the spectator's consecutive-failure pause is driven by the turn's own end
            // reason, so a failed or skipped closing request never counts toward it.
            sb.Append(",\"counts_toward_failure_pause\":false");
            sb.Append("}}");
            return sb.ToString();
        }
    }
}
