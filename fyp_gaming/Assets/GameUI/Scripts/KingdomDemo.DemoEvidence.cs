// KingdomDemo (partial) — P1 expandable Evidence panels for Spectator and Replay.
//
// Moves developer telemetry (request indices, token counts, file paths, verification counters,
// prompt-assembly truncation reports, prompt/excerpt previews, and raw model replies) out of the
// default story view while preserving transparent research inspection on demand.

using System;
using System.Globalization;
using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        private bool _spectatorShowEvidence;
        private Vector2 _spectatorEvidenceScroll;
        private bool _replayEvidenceShowVerification;
        private bool _replayEvidenceInspectNext;
        private bool _evidenceShowFullUserPrompt;
        private bool _evidenceShowFullSystemPrompt;
        private Vector2 _replayEvidenceScroll;

        void DrawSpectatorEvidence(float x, float y, float width, float height, SpectatorSession session)
        {
            if (session == null)
            {
                GUI.Label(new Rect(x, y, width, 30f), "Evidence unavailable before spectator starts.", uiSmallWrap);
                return;
            }

            SpectatorActionEntry latest = session.LatestActionEntry;
            LlmTurnRunner runner = session.Runner;
            string viewedSeat = currentSeat ?? "-";
            string activeSeat = session.ActiveSeatId ?? "-";
            bool maskForeign = IsForeignSeatHiddenInView(latest?.SeatId ?? activeSeat);

            string sysPrompt = maskForeign ? null : (latest?.SystemPrompt ?? runner?.LastSystemPrompt);
            string fullUser = maskForeign ? null : (latest?.UserPrompt ?? runner?.LastUserPrompt);
            if (!maskForeign)
                DrawEvidencePromptToggles(x, ref y, width, ref height,
                    !string.IsNullOrEmpty(fullUser), !string.IsNullOrEmpty(sysPrompt));

            string provider = agentTransport != null
                ? agentTransport.Provider + "/" + agentTransport.Model
                : agentConfig != null ? agentConfig.Provider + "/" + agentConfig.Model : "unavailable";
            int cap = agentConfig != null ? agentConfig.MaxTotalRequests : 0;

            int? obsChars = latest?.ObservationJsonChars
                ?? (runner != null && runner.LastObservationChars > 0 ? (int?)runner.LastObservationChars : null);

            string full = DemoEvidenceFormatter.FormatSpectatorEvidence(new SpectatorEvidenceInput
            {
                MaskForeign = maskForeign,
                ProviderModel = provider,
                ModeTag = agentFakeMode ? "FAKE" : "LIVE",
                ElapsedText = SpectatorElapsed(session),
                HonestStatusLabel = session.HonestStatusLabel,
                SummaryPath = spectatorSummaryPath,
                ViewedSeatId = viewedSeat,
                RecordSeatId = latest?.SeatId ?? activeSeat,
                ObservationJsonChars = obsChars,
                ObservationHash = latest?.ObservationHash ?? runner?.LastObservationHash,
                PromptVersion = latest?.PromptVersion ?? runner?.LastPromptVersion,
                SystemPrompt = sysPrompt,
                UserPrompt = fullUser,
                PromptExcerpt = latest?.PromptExcerpt ?? runner?.LastPromptExcerpt,
                ShowFullSystemPrompt = _evidenceShowFullSystemPrompt,
                ShowFullUserPrompt = _evidenceShowFullUserPrompt,
                ContextReportJson = latest?.ContextReportJson ?? runner?.ContextReportJsonForSeat(activeSeat),
                SpatialTruncationJson = latest?.SpatialTruncationJson ?? runner?.SpatialTruncationForSeat(activeSeat)?.ToJson(),
                CommandJson = latest?.CommandJson ?? runner?.LastCommandJson,
                OutcomeLabel = latest?.OutcomeLabel ?? AgentResultLabel(),
                ResponseText = latest?.ResponseText ?? runner?.LastResponseText,
                TotalRequests = session.TotalRequests,
                RequestCap = cap,
                TotalInputTokens = session.TotalInputTokens,
                TotalOutputTokens = session.TotalOutputTokens,
                InputTokens = latest?.InputTokens ?? runner?.LastInputTokens,
                OutputTokens = latest?.OutputTokens ?? runner?.LastOutputTokens,
                ReasoningTokens = latest?.ReasoningTokens ?? runner?.LastReasoningTokens,
                LatencyMs = latest?.LatencyMs ?? runner?.LastLatencyMs,
                CostUsd = session.CostUsd,
            });

            float innerW = Mathf.Max(80f, width - 18f);
            float contentH = Mathf.Max(height, uiMonoWrap.CalcHeight(new GUIContent(full), innerW) + 12f);
            _spectatorEvidenceScroll = GUI.BeginScrollView(
                new Rect(x, y, width, height), _spectatorEvidenceScroll, new Rect(0f, 0f, innerW, contentH));
            GUI.TextArea(new Rect(0f, 0f, innerW, contentH), full, uiMonoWrap);
            GUI.EndScrollView();
        }

        void DrawReplayEvidence(float x, float y, float width, float height)
        {
            if (_replaySession == null) return;

            GUIStyle cAct = CompactButtonStyle(uiTabActive);
            GUIStyle cIdle = CompactButtonStyle(uiButton);
            GUIStyle cDis = CompactButtonStyle(uiButtonDisabled);

            float toggleW = (width - 4f) * 0.5f;
            if (GUI.Button(new Rect(x, y, toggleW, 20f), "Request evidence",
                !_replayEvidenceShowVerification ? cAct : cIdle))
                _replayEvidenceShowVerification = false;
            if (GUI.Button(new Rect(x + toggleW + 4f, y, toggleW, 20f), "Verification & paths",
                _replayEvidenceShowVerification ? cAct : cIdle))
                _replayEvidenceShowVerification = true;
            y += 23f;
            float bodyH = Mathf.Max(40f, height - 23f);

            if (_replayEvidenceShowVerification)
            {
                DrawReplayVerificationEvidence(x, y, width, bodyH);
                return;
            }

            ReplayRequestRecord applied = _replaySession.LastAppliedRecord;
            ReplayRequestRecord next = _replaySession.NextQueuedRecord;

            if (applied == null && next == null)
            {
                GUI.Label(new Rect(x, y, width, 30f), "No recorded requests in this bundle.", uiHint);
                return;
            }

            if (applied != null && next != null)
            {
                float halfW = (width - 4f) * 0.5f;
                int appliedNum = applied.TotalRequests > 0 ? applied.TotalRequests : _replaySession.EventFeed.Count;
                int nextNum = next.TotalRequests > 0 ? next.TotalRequests : (_replaySession.CurrentRequestIndex + 1);
                if (GUI.Button(new Rect(x, y, halfW, 19f), $"Applied (#{appliedNum})",
                    !_replayEvidenceInspectNext ? cAct : cIdle))
                    _replayEvidenceInspectNext = false;
                if (GUI.Button(new Rect(x + halfW + 4f, y, halfW, 19f), $"Up next (#{nextNum})",
                    _replayEvidenceInspectNext ? cAct : cIdle))
                    _replayEvidenceInspectNext = true;
                y += 22f;
                bodyH = Mathf.Max(40f, bodyH - 22f);
            }
            else if (applied == null)
            {
                _replayEvidenceInspectNext = true;
            }

            ReplayRequestRecord rec = (_replayEvidenceInspectNext && next != null) ? next : (applied ?? next);
            bool isApplied = rec == applied;
            string tag = isApplied ? "APPLIED REQUEST" : "UPCOMING QUEUED REQUEST (not yet executed)";
            bool maskForeign = IsForeignSeatHiddenInView(rec.SeatId);
            int dispNum = rec.TotalRequests > 0 ? rec.TotalRequests : rec.RequestIndex;

            if (!maskForeign)
            {
                DrawEvidencePromptToggles(x, ref y, width, ref bodyH,
                    !string.IsNullOrEmpty(rec.UserPrompt), !string.IsNullOrEmpty(rec.SystemPrompt));

                bool hasReasoning = !string.IsNullOrEmpty(rec.ProviderReasoningText);
                string debugLabel = hasReasoning
                    ? (_replayShowProviderReasoning ? "Hide debug: provider reasoning" : "Show debug: provider reasoning")
                    : "Debug: no provider reasoning recorded";
                if (GUI.Button(new Rect(x, y, width, 19f), debugLabel, hasReasoning ? cIdle : cDis) && hasReasoning)
                    _replayShowProviderReasoning = !_replayShowProviderReasoning;
                y += 22f;
                bodyH = Mathf.Max(40f, bodyH - 22f);
            }

            string outcomeText = ReplaySession.FormatRequestOutcomeLabel(
                rec, isApplied ? _replaySession.LastAppliedFeedEvent : null);

            string evidenceText = DemoEvidenceFormatter.FormatReplayEvidence(new ReplayEvidenceInput
            {
                MaskForeign = maskForeign,
                LockedPerspectiveSeat = _demoPerspectiveSeat,
                Tag = tag,
                Season = rec.Season,
                SeatId = rec.SeatId,
                Persona = _replaySession.PersonaFor(rec.Season, rec.SeatId),
                RequestIndex = rec.RequestIndex,
                DisplayNumber = dispNum,
                ObservationChars = !string.IsNullOrEmpty(rec.ObservationJson) ? rec.ObservationJson.Length : 0,
                ObservationHash = rec.ObservationHash,
                PromptVersion = rec.PromptVersion,
                ProviderLabel = (_replayProviderProvenance ?? _replaySession?.ProviderProvenance)?.DisplayLabel,
                SystemPrompt = rec.SystemPrompt,
                UserPrompt = rec.UserPrompt,
                PromptExcerpt = rec.PromptExcerpt,
                ShowFullSystemPrompt = _evidenceShowFullSystemPrompt,
                ShowFullUserPrompt = _evidenceShowFullUserPrompt,
                ShowDebugProviderReasoning = _replayShowProviderReasoning,
                ProviderReasoningText = rec.ProviderReasoningText,
                ContextReportJson = rec.ContextReportJson,
                SpatialTruncationJson = rec.SpatialTruncationJson,
                EventsIncluded = rec.RecordedObservationEventsIncluded,
                EventsAvailable = rec.RecordedObservationEventsAvailable,
                ResponseText = !string.IsNullOrEmpty(rec.ResponseContentText) ? rec.ResponseContentText : rec.RawModelText,
                ControllerType = rec.ControllerType,
                OutcomeLabel = outcomeText,
                CommandJson = rec.CommandJson,
                ResultError = rec.ResultError,
                InputTokens = rec.InputTokens,
                OutputTokens = rec.OutputTokens,
                ReasoningTokens = rec.ReasoningTokensReported,
                LatencyMs = rec.LatencyMs,
                InquiryQuerySummary = rec.InquiryQuerySummary,
                LinkedInquiryResultText = rec.LinkedInquiryResultText,
                LinkedInquiryDeliveredToNextPrompt = rec.LinkedInquiryDeliveredToNextPrompt,
                LinkedNextRequestNumber = rec.LinkedNextRequestNumber,
                IsStrategicNote = rec.IsStrategicNote,
                NoteSavedOk = rec.NoteSavedOk,
                RecordedNoteText = rec.RecordedNoteText,
                LinkedNoteInNextPrompt = rec.LinkedNoteInNextPrompt,
                LinkedNoteTrimmedInNextPrompt = rec.LinkedNoteTrimmedInNextPrompt,
            });

            if (maskForeign)
            {
                GUI.Label(new Rect(x, y, width, bodyH), evidenceText, uiSmallWrap);
                return;
            }

            float innerW = Mathf.Max(80f, width - 18f);
            float contentH = Mathf.Max(bodyH, uiMonoWrap.CalcHeight(new GUIContent(evidenceText), innerW) + 12f);
            _replayEvidenceScroll = GUI.BeginScrollView(
                new Rect(x, y, width, bodyH), _replayEvidenceScroll, new Rect(0f, 0f, innerW, contentH));
            GUI.TextArea(new Rect(0f, 0f, innerW, contentH), evidenceText, uiMonoWrap);
            GUI.EndScrollView();
        }

        private void DrawEvidencePromptToggles(float x, ref float y, float width, ref float bodyH,
            bool hasFullUser, bool hasFullSystem)
        {
            GUIStyle cAct = CompactButtonStyle(uiTabActive);
            GUIStyle cIdle = CompactButtonStyle(uiButton);
            GUIStyle cDis = CompactButtonStyle(uiButtonDisabled);
            float halfW = (width - 4f) * 0.5f;
            string userLbl = !hasFullUser
                ? "User: full unavailable"
                : (_evidenceShowFullUserPrompt ? "Show user excerpt" : "Show full user prompt");
            if (GUI.Button(new Rect(x, y, halfW, 19f), userLbl,
                hasFullUser ? (_evidenceShowFullUserPrompt ? cAct : cIdle) : cDis) && hasFullUser)
                _evidenceShowFullUserPrompt = !_evidenceShowFullUserPrompt;

            string sysLbl = !hasFullSystem
                ? "Sys: unavailable"
                : (_evidenceShowFullSystemPrompt ? "Show sys preview" : "Show full system prompt");
            if (GUI.Button(new Rect(x + halfW + 4f, y, halfW, 19f), sysLbl,
                hasFullSystem ? (_evidenceShowFullSystemPrompt ? cAct : cIdle) : cDis) && hasFullSystem)
                _evidenceShowFullSystemPrompt = !_evidenceShowFullSystemPrompt;

            y += 22f;
            bodyH = Mathf.Max(40f, bodyH - 22f);
        }

        void DrawReplayVerificationEvidence(float x, float y, float width, float height)
        {
            ReplaySummaryData sum = _replayBundle != null ? _replayBundle.Summary : null;
            int obsMatched = _replaySession.ObservationHashesMatched;
            int reqIdx = _replaySession.CurrentRequestIndex;
            int totalReq = _replaySession.TotalRequests;
            string seedStr = sum != null && sum.Seed != 0 ? sum.Seed.ToString(CultureInfo.InvariantCulture) : "unavailable";
            string profKey = sum != null && !string.IsNullOrEmpty(sum.BalanceProfileKey) ? sum.BalanceProfileKey : "unknown";
            string lookupStr = sum == null || !sum.ManualLookupEnabledRecorded.HasValue
                ? "unavailable"
                : (sum.ManualLookupEnabledRecorded.Value ? "on (historical)" : "off");
            string snapStatus = _replayBundle?.Bootstrap?.SnapshotIntegrityStatus
                ?? "snapshot integrity not verified (no bootstrap snapshot)";

            string origErrors = _replaySession.OriginalRecordingErrorsSummary();
            var sb = new System.Text.StringBuilder();
            ReplayProviderProvenance prov = _replayProviderProvenance ?? _replaySession?.ProviderProvenance;
            sb.AppendLine($"Run ID: {sum?.RunId ?? "unavailable"}");
            sb.AppendLine($"Provider: {prov?.DisplayLabel ?? "unknown"}");
            if (!string.IsNullOrEmpty(origErrors))
                sb.AppendLine($"Original run errors: {origErrors}");
            sb.AppendLine($"Seed: {seedStr} | Profile: {profKey} | Lookup: {lookupStr}");
            sb.AppendLine($"Snapshot integrity: {snapStatus}");
            sb.AppendLine($"Provenance: {ReplayProvenanceLabels.PanelLine(_replayProvenance)}");
            if (_replaySession.StoppedEarlyInRecording && !string.IsNullOrEmpty(_replaySession.StopReason))
                sb.AppendLine($"Stop reason: {_replaySession.StopReason}");
            sb.AppendLine($"Rules: {_replaySession.ConciseRuleDifferencesLabel()}");
            sb.AppendLine($"Progress: {obsMatched}/{reqIdx} obs hashes matched (total {totalReq})");
            sb.AppendLine($"Actions: {_replaySession.AcceptedActionsReplayed}/{_replaySession.ExpectedAcceptedActions} accepted | " +
                          $"Rej {_replaySession.EngineRejectionsReplayed} | Inv {_replaySession.InvalidResponsesReplayed} | " +
                          $"ProvErr {_replaySession.ProviderFailuresReplayed} | Mismatches {_replaySession.ActionOutcomeMismatches}");
            if (_replayBundle != null)
            {
                sb.AppendLine($"Summary file: {System.IO.Path.GetFileName(_replayBundle.SummaryPath ?? "none")}");
                sb.AppendLine($"JSONL file: {System.IO.Path.GetFileName(_replayBundle.JsonlPath ?? "none")}");
                sb.AppendLine($"Bootstrap: {System.IO.Path.GetFileName(_replayBundle.BootstrapPath ?? "legacy-none")}");
            }

            if (!string.IsNullOrEmpty(origErrors))
            {
                sb.AppendLine();
                sb.AppendLine("[ORIGINAL RECORDING ERRORS (live run only; replayed cleanly)]");
                sb.AppendLine(origErrors);
                if (_replayBundle?.Requests != null)
                {
                    int shown = 0;
                    for (int ri = 0; ri < _replayBundle.Requests.Count && shown < 10; ri++)
                    {
                        ReplayRequestRecord rr = _replayBundle.Requests[ri];
                        if (rr == null || (!rr.IsProviderFailure && rr.ParseOk)) continue;
                        int num = rr.TotalRequests > 0 ? rr.TotalRequests : (ri + 1);
                        string fac = engine?.State?.FindFaction(rr.SeatId)?.Name ?? rr.SeatId;
                        string kind = rr.IsProviderFailure ? $"provider failure ({rr.ErrorKind})" : (rr.IsEmptyResponse ? "empty reply" : "invalid reply");
                        string err = !string.IsNullOrEmpty(rr.ResultError) ? rr.ResultError : rr.ErrorDetail;
                        sb.AppendLine($"  Req #{num} (S{rr.Season} {fac}): {kind}{(string.IsNullOrEmpty(err) ? "" : " — " + err)}");
                        shown++;
                    }
                }
            }

            if (_replaySession.IsCompleted && _replaySession.FinalReport != null)
            {
                ReplayComparisonReport rpt = _replaySession.FinalReport;
                bool stoppedEarly = _replaySession.StoppedEarlyInRecording;
                sb.AppendLine();
                sb.AppendLine($"[VERIFICATION: {DemoEvidenceFormatter.FormatVerificationHeadline(rpt, stoppedEarly)}]");
                sb.AppendLine($"Snapshot integrity: {rpt.SnapshotIntegrityStatus ?? "unavailable"}");
                string inferred = DemoEvidenceFormatter.FormatCommandInferredDetail(rpt, _demoPerspectiveSeat);
                string unverified = DemoEvidenceFormatter.FormatUnverifiedEntitiesDetail(rpt, _demoPerspectiveSeat);
                sb.AppendLine($"Positions: {rpt.DirectObservationMatched}/{rpt.DirectObservationCount} obs, " +
                              $"{rpt.CommandInferredMatched}/{rpt.CommandInferredCount} cmd-inferred ({inferred}), " +
                              $"{rpt.UnverifiedSceneSetupCount} unverified ({unverified})");
                bool anyMasked = false;
                if (rpt.SeatScores != null && rpt.SeatScores.Count > 0)
                {
                    for (int si = 0; si < rpt.SeatScores.Count; si++)
                    {
                        ReplaySeatComparisonScore ss = rpt.SeatScores[si];
                        if (ss == null) continue;
                        string label = string.IsNullOrEmpty(ss.Faction) ? (ss.SeatId ?? $"seat-{si}") : ss.Faction;
                        if (IsForeignSeatHiddenInView(ss.SeatId))
                        {
                            anyMasked = true;
                            sb.AppendLine($"{label} Final: hidden in locked seat view");
                        }
                        else if (ss.ActualScore != null)
                        {
                            sb.AppendLine($"{label} Final: Gold {DemoEvidenceFormatter.FormatDiffField(ss.ActualScore.Gold, ss.ExpectedScore?.Gold ?? 0, ss.ExpectedScore, "gold")}, Food {DemoEvidenceFormatter.FormatDiffField(ss.ActualScore.Food, ss.ExpectedScore?.Food ?? 0, ss.ExpectedScore, "food")}");
                        }
                    }
                }
                if (rpt.ProposedFloatingPointNotes != null && !anyMasked)
                    foreach (string n in rpt.ProposedFloatingPointNotes) sb.AppendLine("Note: " + n);
            }

            float innerW = Mathf.Max(80f, width - 18f);
            string text = sb.ToString().TrimEnd();
            float contentH = Mathf.Max(height, uiMonoWrap.CalcHeight(new GUIContent(text), innerW) + 12f);
            _replayComparisonScroll = GUI.BeginScrollView(
                new Rect(x, y, width, height), _replayComparisonScroll, new Rect(0f, 0f, innerW, contentH));
            GUI.TextArea(new Rect(0f, 0f, innerW, contentH), text, uiMonoWrap);
            GUI.EndScrollView();
        }
    }
}
