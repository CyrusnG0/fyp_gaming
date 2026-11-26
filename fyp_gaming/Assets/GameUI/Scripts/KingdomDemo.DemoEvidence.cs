// KingdomDemo (partial) — P1 expandable Evidence panels for Spectator and Replay.
//
// Moves developer telemetry (request indices, token counts, file paths, verification counters,
// truncation reports, prompt excerpts and raw model replies) out of the default story view
// while preserving full research inspection on demand.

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

            string provider = agentTransport != null
                ? agentTransport.Provider + "/" + agentTransport.Model
                : agentConfig != null ? agentConfig.Provider + "/" + agentConfig.Model : "unknown";
            int cap = agentConfig != null ? agentConfig.MaxTotalRequests : 0;
            bool tokensKnown = session.TotalInputTokens.HasValue && session.TotalOutputTokens.HasValue;
            string totalsTok = tokensKnown
                ? $"{session.TotalInputTokens.Value.ToString(CultureInfo.InvariantCulture)} in / {session.TotalOutputTokens.Value.ToString(CultureInfo.InvariantCulture)} out"
                : "unknown";
            string cost = session.CostUsd.HasValue
                ? "$" + session.CostUsd.Value.ToString("0.######", CultureInfo.InvariantCulture)
                : "unknown (provider)";

            string truncText = maskForeign
                ? "Truncation & prompt context hidden while locked to another seat."
                : DemoDisclosurePolicy.FormatTruncationSummary(
                    latest?.ContextReportJson ?? runner?.ContextReportJsonForSeat(activeSeat),
                    latest?.SpatialTruncationJson ?? runner?.SpatialTruncationForSeat(activeSeat)?.ToJson(),
                    null, null);

            string obsBlock = maskForeign
                ? $"Map viewing seat: {viewedSeat} (opponent live observation details masked)"
                : $"Seat: {latest?.SeatId ?? activeSeat} | Saved observation is a partial snapshot ONLY (excludes spatial prompt context, options, rules & memory)\n" +
                  $"Observation SHA-256: {latest?.ObservationHash ?? runner?.LastObservationHash ?? "unknown"}";

            string respBlock = maskForeign
                ? "Opponent live command JSON and prompt excerpt hidden in seat-filtered view."
                : $"Command JSON: {latest?.CommandJson ?? runner?.LastCommandJson ?? "-"}\n" +
                  $"Engine outcome: {latest?.OutcomeLabel ?? AgentResultLabel()}\n" +
                  $"Raw reply: {latest?.ResponseText ?? runner?.LastResponseText ?? "-"}";

            string promptBlock = maskForeign
                ? "Opponent recorded user prompt hidden in seat-filtered view."
                : $"Prompt version: {latest?.PromptVersion ?? runner?.LastPromptVersion ?? "unknown"}\n" +
                  $"Excerpt (separate full prompt input incl. spatial map/options/rules):\n{latest?.PromptExcerpt ?? runner?.LastPromptExcerpt ?? "(not yet captured)"}";

            string usageBlock = maskForeign
                ? $"Session requests: {session.TotalRequests}/{cap} | Session tokens: {totalsTok} | Cost: {cost}"
                : $"Session requests: {session.TotalRequests}/{cap} | Tokens: {totalsTok} | Cost: {cost}\n" +
                  DemoDisclosurePolicy.FormatProviderUsage(
                      latest?.InputTokens ?? runner?.LastInputTokens,
                      latest?.OutputTokens ?? runner?.LastOutputTokens,
                      latest?.ReasoningTokens ?? runner?.LastReasoningTokens,
                      latest?.LatencyMs ?? runner?.LastLatencyMs,
                      session.CostUsd);

            string full =
                $"[1. PROVIDER & RUN]\n{(agentFakeMode ? "FAKE" : "LIVE")} {provider} | {SpectatorElapsed(session)} | State: {session.HonestStatusLabel}\n" +
                $"Summary file: {spectatorSummaryPath ?? "not written yet"}\n\n" +
                $"[2. SAVED SEAT OBSERVATION (partial snapshot — NOT all context)]\n{obsBlock}\n\n" +
                $"[3. RECORDED USER PROMPT (full model input)]\n{promptBlock}\n\n" +
                $"[4. TRUNCATION REPORT]\n{truncText}\n\n" +
                $"[5. MODEL RESPONSE & ENGINE RESULT]\n{respBlock}\n\n" +
                $"[6. PROVIDER-REPORTED USAGE]\n{usageBlock}\n\n" +
                $"[7. DEBUG PROVIDER REASONING]\nOff by default in live view (inspect local exchanges NDJSON only when needed; not verified thought).";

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

            float toggleW = (width - 4f) * 0.5f;
            if (GUI.Button(new Rect(x, y, toggleW, 20f), "Request evidence",
                !_replayEvidenceShowVerification ? uiTabActive : uiButton))
                _replayEvidenceShowVerification = false;
            if (GUI.Button(new Rect(x + toggleW + 4f, y, toggleW, 20f), "Verification & paths",
                _replayEvidenceShowVerification ? uiTabActive : uiButton))
                _replayEvidenceShowVerification = true;
            y += 24f;
            float bodyH = Mathf.Max(40f, height - 24f);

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
                if (GUI.Button(new Rect(x, y, halfW, 18f), $"Applied (#{appliedNum})",
                    !_replayEvidenceInspectNext ? uiTabActive : uiButton))
                    _replayEvidenceInspectNext = false;
                if (GUI.Button(new Rect(x + halfW + 4f, y, halfW, 18f), $"Up next (#{nextNum})",
                    _replayEvidenceInspectNext ? uiTabActive : uiButton))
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

            if (maskForeign)
            {
                string maskedNote =
                    $"{tag}: Request #{(rec.TotalRequests > 0 ? rec.TotalRequests : rec.RequestIndex)} (Season {rec.Season})\n" +
                    $"Locked to {_demoPerspectiveSeat}'s seat observation: opponent prompt excerpt, raw reply, command JSON and truncation report are hidden.\n" +
                    "Switch View to 'Acting' (Audience overview) to inspect cross-seat research evidence.";
                GUI.Label(new Rect(x, y, width, bodyH), maskedNote, uiSmallWrap);
                return;
            }

            bool hasReasoning = !string.IsNullOrEmpty(rec.ProviderReasoningText);
            string debugLabel = hasReasoning
                ? (_replayShowProviderReasoning ? "Hide debug: provider reasoning" : "Show debug: provider reasoning")
                : "Debug: no provider reasoning recorded";
            if (GUI.Button(new Rect(x, y, width, 18f), debugLabel, hasReasoning ? uiButton : uiButtonDisabled) && hasReasoning)
                _replayShowProviderReasoning = !_replayShowProviderReasoning;
            y += 22f;
            bodyH = Mathf.Max(40f, bodyH - 22f);

            string persona = _replaySession.PersonaFor(rec.Season, rec.SeatId);
            string truncation = DemoDisclosurePolicy.FormatTruncationSummary(
                rec.ContextReportJson, rec.SpatialTruncationJson,
                rec.RecordedObservationEventsIncluded, rec.RecordedObservationEventsAvailable);
            string usage = DemoDisclosurePolicy.FormatProviderUsage(
                rec.InputTokens, rec.OutputTokens, rec.ReasoningTokensReported, rec.LatencyMs, null);
            string outcomeText = isApplied && _replaySession.LastAppliedFeedEvent != null
                ? _replaySession.LastAppliedFeedEvent.OutcomeLabel
                : (rec.ResultOk ? "Recorded: accepted" : (!rec.ParseOk ? "Recorded: invalid" : "Recorded: rejected/failed"));
            int obsChars = !string.IsNullOrEmpty(rec.ObservationJson) ? rec.ObservationJson.Length : 0;
            int promptChars = !string.IsNullOrEmpty(rec.UserPrompt) ? rec.UserPrompt.Length : 0;
            bool hasSpatial = !string.IsNullOrEmpty(rec.UserPrompt)
                              && rec.UserPrompt.IndexOf("SPATIAL CONTEXT", StringComparison.OrdinalIgnoreCase) >= 0;
            bool hasTreatyOptions = !string.IsNullOrEmpty(rec.UserPrompt)
                                    && rec.UserPrompt.IndexOf("type=respond_treaty", StringComparison.OrdinalIgnoreCase) >= 0;
            string spatialSnippet = ExtractSectionSnippet(rec.UserPrompt, "SPATIAL CONTEXT", 380);
            string promptDetails = !string.IsNullOrEmpty(rec.PromptExcerpt)
                ? $"Recorded chars: {promptChars} | Prompt version: {rec.PromptVersion ?? "unknown"}\n" +
                  $"Extra sections beyond observation JSON: spatial={(hasSpatial ? "yes" : "none recorded")}, respond_treaty_options={(hasTreatyOptions ? "yes" : "none recorded")}\n" +
                  $"-- Context start excerpt --\n{rec.PromptExcerpt}" +
                  (string.IsNullOrEmpty(spatialSnippet) ? "" : $"\n-- Additional visible spatial section --\n{spatialSnippet}")
                : "(no user prompt recorded)";

            string promptOrDebug = (_replayShowProviderReasoning && hasReasoning)
                ? "[DEBUG — PROVIDER REASONING AS RECORDED (unverified; may hold private seat context)]\n" + rec.ProviderReasoningText
                : "[2. RECORDED USER PROMPT (SEPARATE FULL INPUT SENT TO MODEL; 0 LIVE CALLS)]\n" + promptDetails;

            string evidenceText =
                $"{tag} | S{rec.Season} {rec.SeatId} (persona: {persona}) | R{rec.RequestIndex}\n" +
                $"[1. SAVED SEAT OBSERVATION JSON (PARTIAL CONTEXT ONLY — NOT ALL MODEL SAW)]\n" +
                $"Saved chars: {obsChars} | SHA-256: {rec.ObservationHash ?? "unknown"}\n" +
                $"Note: fog-of-war engine snapshot only; excludes spatial frontier/bearings, legal options, rules & memory.\n\n" +
                $"{promptOrDebug}\n\n" +
                $"[3. TRUNCATION REPORT]\n{truncation}\n\n" +
                $"[4. MODEL RAW RESPONSE]\n" +
                (!string.IsNullOrEmpty(rec.ResponseContentText) ? rec.ResponseContentText : (rec.RawModelText ?? "-")) + "\n\n" +
                $"[5. ENGINE RESULT & ATTRIBUTION]\n" +
                $"Controller: {rec.ControllerType ?? "unspecified (verified LLM-only)"} | Outcome: {outcomeText}\n" +
                $"Command JSON: {rec.CommandJson ?? "-"}\n" +
                (string.IsNullOrEmpty(rec.ResultError) ? "" : $"Error: {rec.ResultError}\n") +
                $"\n[6. PROVIDER-REPORTED USAGE]\n{usage}";

            float innerW = Mathf.Max(80f, width - 18f);
            float contentH = Mathf.Max(bodyH, uiMonoWrap.CalcHeight(new GUIContent(evidenceText), innerW) + 12f);
            _replayEvidenceScroll = GUI.BeginScrollView(
                new Rect(x, y, width, bodyH), _replayEvidenceScroll, new Rect(0f, 0f, innerW, contentH));
            GUI.TextArea(new Rect(0f, 0f, innerW, contentH), evidenceText, uiMonoWrap);
            GUI.EndScrollView();
        }

        void DrawReplayVerificationEvidence(float x, float y, float width, float height)
        {
            ReplaySummaryData sum = _replayBundle != null ? _replayBundle.Summary : null;
            int obsMatched = _replaySession.ObservationHashesMatched;
            int reqIdx = _replaySession.CurrentRequestIndex;
            int totalReq = _replaySession.TotalRequests;
            string seedStr = sum != null && sum.Seed != 0 ? sum.Seed.ToString(CultureInfo.InvariantCulture) : "unknown";
            string profKey = sum != null && !string.IsNullOrEmpty(sum.BalanceProfileKey) ? sum.BalanceProfileKey : "unknown";
            string lookupStr = sum != null ? (sum.ManualLookupEnabled ? "on (historical)" : "off") : "unknown";

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Run ID: {sum?.RunId ?? "unknown"}");
            sb.AppendLine($"Seed: {seedStr} | Profile: {profKey} | Lookup: {lookupStr}");
            sb.AppendLine($"Provenance: {ReplayProvenanceLabels.PanelLine(_replayProvenance)}");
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

            if (_replaySession.IsCompleted && _replaySession.FinalReport != null)
            {
                ReplayComparisonReport rpt = _replaySession.FinalReport;
                sb.AppendLine();
                sb.AppendLine(rpt.RawExactMatch
                    ? "[VERIFICATION: PASS (RAW EXACT)]"
                    : "[VERIFICATION: DISCREPANCIES REPORTED]");
                sb.AppendLine($"Positions: {rpt.DirectObservationMatched}/{rpt.DirectObservationCount} obs, " +
                              $"{rpt.CommandInferredMatched}/{rpt.CommandInferredCount} cmd-inferred, " +
                              $"{rpt.UnverifiedSceneSetupCount} unverified (fog/setup)");
                sb.AppendLine($"Wei Final: Gold {FormatDiffField(rpt.WeiFinalGold, rpt.WeiExpectedGold, rpt.WeiExpectedScore, "gold")}, Food {FormatDiffField(rpt.WeiFinalFood, rpt.WeiExpectedFood, rpt.WeiExpectedScore, "food")}");
                sb.AppendLine($"Shu Final: Gold {FormatDiffField(rpt.ShuFinalGold, rpt.ShuExpectedGold, rpt.ShuExpectedScore, "gold")}, Food {FormatDiffField(rpt.ShuFinalFood, rpt.ShuExpectedFood, rpt.ShuExpectedScore, "food")}");
                if (rpt.ProposedFloatingPointNotes != null)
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

        private static string ExtractSectionSnippet(string text, string marker, int maxLen)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(marker)) return null;
            int idx = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            int len = Math.Min(maxLen, text.Length - idx);
            string slice = text.Substring(idx, len).TrimEnd();
            return idx + len < text.Length ? slice + "..." : slice;
        }
    }
}
