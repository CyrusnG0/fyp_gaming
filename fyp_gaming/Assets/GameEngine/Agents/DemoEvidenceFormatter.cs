using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LuanShi.Engine
{
    public sealed class SpectatorEvidenceInput
    {
        public bool MaskForeign;
        public string ProviderModel;
        public string ModeTag;
        public string ElapsedText;
        public string HonestStatusLabel;
        public string SummaryPath;
        public string ViewedSeatId;
        public string RecordSeatId;
        public int? ObservationJsonChars;
        public string ObservationHash;
        public string PromptVersion;
        public string ProviderLabel;
        public string SystemPrompt;
        public string UserPrompt;
        public string PromptExcerpt;
        public bool ShowFullSystemPrompt;
        public bool ShowFullUserPrompt;
        public string ContextReportJson;
        public string SpatialTruncationJson;
        public string CommandJson;
        public string OutcomeLabel;
        public string ResponseText;
        public int TotalRequests;
        public int RequestCap;
        public long? TotalInputTokens;
        public long? TotalOutputTokens;
        public int? InputTokens;
        public int? OutputTokens;
        public int? ReasoningTokens;
        public int? LatencyMs;
        public double? CostUsd;
    }

    public sealed class ReplayEvidenceInput
    {
        public bool MaskForeign;
        public string LockedPerspectiveSeat;
        public string Tag;
        public int Season;
        public string SeatId;
        public string Persona;
        public int RequestIndex;
        public int DisplayNumber;
        public int ObservationChars;
        public string ObservationHash;
        public string PromptVersion;
        public string ProviderLabel;
        public string SystemPrompt;
        public string UserPrompt;
        public string PromptExcerpt;
        public bool ShowFullSystemPrompt;
        public bool ShowFullUserPrompt;
        public bool ShowDebugProviderReasoning;
        public string ProviderReasoningText;
        public string ContextReportJson;
        public string SpatialTruncationJson;
        public int? EventsIncluded;
        public int? EventsAvailable;
        public string ResponseText;
        public string ControllerType;
        public string OutcomeLabel;
        public string CommandJson;
        public string ResultError;
        public int? InputTokens;
        public int? OutputTokens;
        public int? ReasoningTokens;
        public int? LatencyMs;
        public string InquiryQuerySummary;
        public string LinkedInquiryResultText;
        public bool LinkedInquiryDeliveredToNextPrompt;
        public int? LinkedNextRequestNumber;
        public bool IsStrategicNote;
        public bool NoteSavedOk;
        public string RecordedNoteText;
        public bool LinkedNoteInNextPrompt;
        public bool LinkedNoteTrimmedInNextPrompt;
    }

    /// <summary>
    /// Pure C# Evidence formatter for Spectator and Replay drawers. Separates saved partial
    /// seat observation JSON, system prompt availability, recorded user-prompt excerpt vs full
    /// recorded user prompt, and model prompt-assembly truncation vs UI preview clipping.
    /// </summary>
    public static class DemoEvidenceFormatter
    {
        public static string FormatSpectatorEvidence(SpectatorEvidenceInput input)
        {
            if (input == null) return "Evidence unavailable.";

            string tokensText = input.TotalInputTokens.HasValue && input.TotalOutputTokens.HasValue
                ? $"{input.TotalInputTokens.Value.ToString(CultureInfo.InvariantCulture)} in / {input.TotalOutputTokens.Value.ToString(CultureInfo.InvariantCulture)} out"
                : "unavailable";
            string costText = input.CostUsd.HasValue
                ? "$" + input.CostUsd.Value.ToString("0.######", CultureInfo.InvariantCulture)
                : "unavailable (provider)";

            string obsBlock;
            string sysBlock;
            string userBlock;
            string truncText;
            string respBlock;
            string usageBlock;

            if (input.MaskForeign)
            {
                string lockName = string.IsNullOrEmpty(input.ViewedSeatId) ? "selected seat" : input.ViewedSeatId;
                obsBlock = $"Map viewing seat: {lockName} (opponent observation JSON & hash hidden in locked seat view)";
                sysBlock = "Opponent system prompt hidden in locked seat view.";
                userBlock = "Opponent recorded user prompt and excerpt hidden in locked seat view.";
                truncText = "Opponent prompt-assembly truncation report hidden in locked seat view.";
                respBlock = "Opponent live command JSON and raw reply hidden in locked seat view.";
                usageBlock = $"Session requests: {input.TotalRequests}/{input.RequestCap} | Session tokens: {tokensText} | Cost: {costText}";
            }
            else
            {
                string obsLen = input.ObservationJsonChars.HasValue && input.ObservationJsonChars.Value > 0
                    ? input.ObservationJsonChars.Value.ToString(CultureInfo.InvariantCulture)
                    : "unavailable";
                obsBlock =
                    $"Seat: {OrUnavailable(input.RecordSeatId)} | Saved chars: {obsLen} | SHA-256: {OrUnavailable(input.ObservationHash)}\n" +
                    "Scope: partial fog-of-war engine snapshot only (excludes spatial summary, legal options, rules & memory).";

                sysBlock = FormatSystemPromptSection(input.SystemPrompt, input.ShowFullSystemPrompt);
                userBlock = FormatUserPromptSection(
                    input.PromptVersion, input.UserPrompt, input.PromptExcerpt, input.ShowFullUserPrompt);

                truncText =
                    "Assembly-time trimming before model dispatch (distinct from UI preview clipping):\n" +
                    DemoDisclosurePolicy.FormatTruncationSummary(
                        input.ContextReportJson, input.SpatialTruncationJson, null, null);

                respBlock =
                    $"Command JSON: {CleanCommandText(input.CommandJson)}\n" +
                    $"Engine outcome: {OrUnavailable(input.OutcomeLabel)}\n" +
                    $"Raw reply: {OrUnavailable(input.ResponseText)}";

                usageBlock =
                    $"Session requests: {input.TotalRequests}/{input.RequestCap} | Session tokens: {tokensText} | Cost: {costText}\n" +
                    DemoDisclosurePolicy.FormatProviderUsage(
                        input.InputTokens, input.OutputTokens, input.ReasoningTokens, input.LatencyMs, input.CostUsd);
            }

            var sb = new StringBuilder();
            sb.AppendLine("[1. PROVIDER & RUN]");
            sb.AppendLine($"{OrUnavailable(input.ModeTag)} {OrUnavailable(input.ProviderModel)} | {OrUnavailable(input.ElapsedText)} | State: {OrUnavailable(input.HonestStatusLabel)}");
            sb.AppendLine($"Summary file: {input.SummaryPath ?? "not written yet"}");
            sb.AppendLine();
            sb.AppendLine("[2. SAVED SEAT OBSERVATION JSON (partial fog-of-war state — NOT full model context)]");
            sb.AppendLine(obsBlock);
            sb.AppendLine();
            sb.AppendLine("[3. SYSTEM PROMPT]");
            sb.AppendLine(sysBlock);
            sb.AppendLine();
            sb.AppendLine("[4. RECORDED USER PROMPT (user message only — excludes system prompt)]");
            sb.AppendLine(userBlock);
            sb.AppendLine();
            sb.AppendLine("[5. MODEL PROMPT-ASSEMBLY TRUNCATION REPORT]");
            sb.AppendLine(truncText);
            sb.AppendLine();
            sb.AppendLine("[6. MODEL RESPONSE & ENGINE RESULT]");
            sb.AppendLine(respBlock);
            sb.AppendLine();
            sb.AppendLine("[7. PROVIDER-REPORTED USAGE]");
            sb.AppendLine(usageBlock);
            sb.AppendLine();
            sb.Append("[8. DEBUG PROVIDER REASONING]\nOff by default in live view (inspect local exchanges NDJSON only when needed; not verified thought).");
            return sb.ToString();
        }

        public static string FormatReplayEvidence(ReplayEvidenceInput input)
        {
            if (input == null) return "Evidence unavailable.";

            if (input.MaskForeign)
            {
                return
                    $"{OrUnavailable(input.Tag)}: Request #{input.DisplayNumber} (Season {input.Season})\n" +
                    $"Locked to {OrUnavailable(input.LockedPerspectiveSeat)}'s seat observation: opponent observation JSON, system prompt, recorded user prompt/excerpt, raw reply, command JSON and prompt-assembly truncation report are hidden.\n" +
                    "Switch Perspective to 'Acting' to inspect recorded model inputs for whichever seat acted on this step.";
            }

            string obsChars = input.ObservationChars > 0
                ? input.ObservationChars.ToString(CultureInfo.InvariantCulture)
                : "unavailable";
            string persona = DemoDisclosurePolicy.FormatPersona(input.Persona);
            string truncText =
                "Assembly-time trimming before model dispatch (distinct from UI preview clipping):\n" +
                DemoDisclosurePolicy.FormatTruncationSummary(
                    input.ContextReportJson, input.SpatialTruncationJson, input.EventsIncluded, input.EventsAvailable);
            string usage = DemoDisclosurePolicy.FormatProviderUsage(
                input.InputTokens, input.OutputTokens, input.ReasoningTokens, input.LatencyMs, null);

            string sysBlock = FormatSystemPromptSection(input.SystemPrompt, input.ShowFullSystemPrompt);
            string promptOrDebug = (input.ShowDebugProviderReasoning && !string.IsNullOrEmpty(input.ProviderReasoningText))
                ? "[DEBUG — PROVIDER REASONING AS RECORDED (unverified; may hold private seat context)]\n" + input.ProviderReasoningText
                : "[3. RECORDED USER PROMPT (user message only — excludes system prompt)]\n" +
                  FormatUserPromptSection(input.PromptVersion, input.UserPrompt, input.PromptExcerpt, input.ShowFullUserPrompt);

            var sb = new StringBuilder();
            sb.AppendLine($"{OrUnavailable(input.Tag)} | S{input.Season} {OrUnavailable(input.SeatId)} (persona: {persona}) | R{input.RequestIndex}");
            if (!string.IsNullOrEmpty(input.ProviderLabel))
                sb.AppendLine($"Provider: {input.ProviderLabel}");
            sb.AppendLine("[1. SAVED SEAT OBSERVATION JSON (partial fog-of-war state — NOT full model context)]");
            sb.AppendLine($"Saved chars: {obsChars} | SHA-256: {OrUnavailable(input.ObservationHash)}");
            sb.AppendLine("Scope: fog-of-war engine snapshot only; excludes spatial summary, legal options, system prompt, rules & memory.");
            sb.AppendLine();
            sb.AppendLine("[2. SYSTEM PROMPT]");
            sb.AppendLine(sysBlock);
            sb.AppendLine();
            sb.AppendLine(promptOrDebug);
            sb.AppendLine();
            sb.AppendLine("[4. MODEL PROMPT-ASSEMBLY TRUNCATION REPORT]");
            sb.AppendLine(truncText);
            sb.AppendLine();
            sb.AppendLine("[5. MODEL RAW RESPONSE]");
            sb.AppendLine(OrUnavailable(input.ResponseText));
            sb.AppendLine();
            sb.AppendLine("[6. ENGINE RESULT & ATTRIBUTION]");
            sb.AppendLine($"Controller: {input.ControllerType ?? "unspecified (verified LLM-only)"} | Outcome: {OrUnavailable(input.OutcomeLabel)}");
            sb.AppendLine($"Command JSON: {CleanCommandText(input.CommandJson)}");
            string inqNote = DemoInspectionFormatter.FormatEvidenceInquiryAndNoteBlock(input);
            if (!string.IsNullOrEmpty(inqNote)) sb.AppendLine(inqNote);
            if (!string.IsNullOrEmpty(input.ResultError))
                sb.AppendLine($"Error: {input.ResultError}");
            sb.AppendLine();
            sb.AppendLine("[7. PROVIDER-REPORTED USAGE]");
            sb.Append(usage);
            return sb.ToString();
        }

        public static string FormatSystemPromptSection(string systemPrompt, bool showFull)
        {
            if (string.IsNullOrEmpty(systemPrompt))
                return "Status: unavailable (system prompt not captured in this record; user prompt below does NOT include system prompt).";

            int total = systemPrompt.Length;
            if (showFull)
                return $"Status: full recorded system prompt ({total.ToString(CultureInfo.InvariantCulture)} chars):\n{systemPrompt}";

            int previewLen = Math.Min(360, total);
            string preview = systemPrompt.Substring(0, previewLen).TrimEnd();
            if (previewLen < total) preview += " ...";
            return
                $"Status: captured ({total.ToString(CultureInfo.InvariantCulture)} chars) — showing UI preview excerpt ({previewLen.ToString(CultureInfo.InvariantCulture)} of {total.ToString(CultureInfo.InvariantCulture)} chars; incomplete preview)\n" +
                preview;
        }

        public static string FormatUserPromptSection(string promptVersion, string fullUserPrompt,
            string promptExcerpt, bool showFull)
        {
            string version = string.IsNullOrEmpty(promptVersion) ? "unavailable" : promptVersion;
            bool hasFull = !string.IsNullOrEmpty(fullUserPrompt);
            bool hasExcerpt = !string.IsNullOrEmpty(promptExcerpt);

            if (!hasFull && !hasExcerpt)
                return $"Prompt version: {version}\nStatus: unavailable (no recorded user prompt or excerpt in this record).";

            var sb = new StringBuilder();
            sb.AppendLine($"Prompt version: {version}");
            if (hasFull)
            {
                sb.AppendLine($"Full recorded user prompt: available ({fullUserPrompt.Length.ToString(CultureInfo.InvariantCulture)} chars; user message only — excludes system prompt)");
                bool hasSpatial = fullUserPrompt.IndexOf("SPATIAL CONTEXT", StringComparison.OrdinalIgnoreCase) >= 0;
                bool hasTreaty = fullUserPrompt.IndexOf("type=respond_treaty", StringComparison.OrdinalIgnoreCase) >= 0;
                sb.AppendLine($"Additional sections beyond observation JSON: spatial={(hasSpatial ? "yes" : "none recorded")}, respond_treaty_options={(hasTreaty ? "yes" : "none recorded")}");
            }
            else
            {
                sb.AppendLine("Full recorded user prompt: unavailable (only UI preview excerpt captured in this view)");
            }

            if (showFull && hasFull)
            {
                sb.AppendLine($"-- FULL RECORDED USER PROMPT ({fullUserPrompt.Length.ToString(CultureInfo.InvariantCulture)} chars; excludes system prompt) --");
                sb.Append(ReplayLoader.SanitizePromptText(fullUserPrompt));
                return sb.ToString();
            }

            string shownExcerpt = hasExcerpt
                ? promptExcerpt
                : ReplayLoader.ExtractPromptExcerpt(fullUserPrompt);
            string fullCharsLabel = hasFull ? fullUserPrompt.Length.ToString(CultureInfo.InvariantCulture) : "unavailable";
            sb.AppendLine($"-- UI DISPLAY EXCERPT ({shownExcerpt.Length.ToString(CultureInfo.InvariantCulture)} displayed chars of {fullCharsLabel} user-prompt chars; incomplete preview capped at {DemoDisclosurePolicy.UiPromptExcerptMaxChars} chars — NOT prompt-assembly truncation) --");
            sb.Append(shownExcerpt);

            if (hasFull)
            {
                string spatialSnippet = ExtractSectionSnippet(fullUserPrompt, "SPATIAL CONTEXT", DemoDisclosurePolicy.UiSpatialSnippetMaxChars);
                if (!string.IsNullOrEmpty(spatialSnippet))
                {
                    sb.AppendLine();
                    sb.AppendLine($"-- UI SPATIAL SNIPPET (up to {DemoDisclosurePolicy.UiSpatialSnippetMaxChars} chars preview from full user prompt) --");
                    sb.Append(spatialSnippet);
                }
            }
            return sb.ToString();
        }

        public static string ExtractSectionSnippet(string text, string marker, int maxLen)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(marker)) return null;
            int idx = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            int len = Math.Min(maxLen, text.Length - idx);
            string slice = text.Substring(idx, len).TrimEnd();
            return idx + len < text.Length ? slice + "..." : slice;
        }

        public static string FormatDiffField(int actual, int expected, ReplaySeatScore expScore, string field)
        {
            if (expScore == null) return $"{actual} (exp unavailable, delta unavailable)";
            if (expScore.MissingFields != null)
            {
                for (int i = 0; i < expScore.MissingFields.Count; i++)
                    if (string.Equals(expScore.MissingFields[i], field, StringComparison.Ordinal))
                        return $"{actual} (exp unavailable, delta unavailable)";
            }
            int delta = actual - expected;
            string dStr = delta == 0 ? "0" : (delta > 0 ? $"+{delta}" : delta.ToString(CultureInfo.InvariantCulture));
            return $"{actual} (exp {expected}, delta {dStr})";
        }

        public static string FormatCommandInferredDetail(ReplayComparisonReport rpt, string pinnedSeatId)
        {
            if (rpt == null) return "unavailable";
            if (rpt.CommandInferredCount == 0) return "none";
            if (rpt.PositionChecks == null || rpt.PositionChecks.Count == 0) return "details unavailable";

            var visible = new List<string>();
            int hiddenCount = 0;
            for (int i = 0; i < rpt.PositionChecks.Count; i++)
            {
                ReplayPositionCheck pc = rpt.PositionChecks[i];
                if (pc == null || pc.VerificationKind != ReplayPositionVerificationKind.AcceptedCommandInference) continue;
                bool masked = !string.IsNullOrEmpty(pinnedSeatId)
                    && !string.Equals(pinnedSeatId, pc.OwnerSeatId, StringComparison.Ordinal);
                if (masked)
                {
                    hiddenCount++;
                    continue;
                }
                if (pc.ExpectedX.HasValue && pc.ExpectedZ.HasValue)
                    visible.Add($"{pc.EntityId} moved to ({pc.ExpectedX.Value},{pc.ExpectedZ.Value})");
                else
                    visible.Add(pc.EntityId);
            }
            if (hiddenCount > 0)
                visible.Add(hiddenCount == 1
                    ? "1 opponent unit hidden in locked seat view"
                    : $"{hiddenCount} opponent units hidden in locked seat view");
            return visible.Count > 0 ? string.Join("; ", visible) : "details unavailable";
        }

        public static string FormatUnverifiedEntitiesDetail(ReplayComparisonReport rpt, string pinnedSeatId)
        {
            if (rpt == null) return "unavailable";
            if (rpt.UnverifiedSceneSetupCount == 0) return "none";
            if (rpt.PositionChecks == null || rpt.PositionChecks.Count == 0) return "details unavailable";

            var visible = new List<string>();
            int hiddenOpponentCount = 0;
            int hiddenNeutralCount = 0;
            for (int i = 0; i < rpt.PositionChecks.Count; i++)
            {
                ReplayPositionCheck pc = rpt.PositionChecks[i];
                if (pc == null || pc.VerificationKind != ReplayPositionVerificationKind.UnverifiedSceneSetup) continue;
                bool masked = !string.IsNullOrEmpty(pinnedSeatId)
                    && !string.Equals(pinnedSeatId, pc.OwnerSeatId, StringComparison.Ordinal);
                if (masked)
                {
                    if (string.IsNullOrEmpty(pc.OwnerSeatId)) hiddenNeutralCount++;
                    else hiddenOpponentCount++;
                    continue;
                }
                visible.Add(pc.EntityId);
            }
            string visiblePart = visible.Count > 0 ? string.Join(", ", visible) + " (outside sight)" : null;
            var hiddenParts = new List<string>(2);
            if (hiddenOpponentCount > 0)
                hiddenParts.Add(hiddenOpponentCount == 1
                    ? "1 opponent entity hidden in locked seat view"
                    : $"{hiddenOpponentCount} opponent entities hidden in locked seat view");
            if (hiddenNeutralCount > 0)
                hiddenParts.Add(hiddenNeutralCount == 1
                    ? "1 unseen neutral entity hidden in locked seat view"
                    : $"{hiddenNeutralCount} unseen neutral entities hidden in locked seat view");
            if (visiblePart != null && hiddenParts.Count > 0)
                return visiblePart + "; " + string.Join("; ", hiddenParts);
            if (visiblePart != null) return visiblePart;
            if (hiddenParts.Count > 0) return string.Join("; ", hiddenParts);
            return "details unavailable";
        }

        public static string FormatVerificationHeadline(ReplayComparisonReport rpt, bool stoppedEarly)
        {
            if (rpt == null) return "UNAVAILABLE";
            bool incomplete = stoppedEarly || rpt.IsIncompleteRun;
            if (!rpt.RawExactMatch) return "DISCREPANCIES REPORTED";
            if (incomplete)
            {
                return rpt.SnapshotIntegrityVerified
                    ? "RECORDED SEGMENT MATCHED — STOPPED EARLY (INCOMPLETE MATCH)"
                    : "RECORDED SEGMENT MATCHED — STOPPED EARLY (SNAPSHOT INTEGRITY NOT VERIFIED)";
            }
            if (!rpt.SnapshotIntegrityVerified)
                return "RECORDED SEGMENT MATCHED — SNAPSHOT INTEGRITY NOT VERIFIED";
            return "PASS (RAW EXACT & SNAPSHOT VERIFIED)";
        }

        private static string CleanCommandText(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "unavailable";
            string t = s.Trim();
            if (string.Equals(t, "null", StringComparison.OrdinalIgnoreCase)
                || t.IndexOf("JsonNull", StringComparison.Ordinal) >= 0)
                return "unavailable";
            return s;
        }

        private static string OrUnavailable(string s)
            => string.IsNullOrWhiteSpace(s) ? "unavailable" : s;
    }
}
