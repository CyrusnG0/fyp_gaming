using System;
using System.Collections.Generic;
using System.Globalization;

namespace LuanShi.Engine
{
    /// <summary>
    /// Shared disclosure policy, perspective wording, and provider/truncation formatting for the
    /// spectator and offline replay UIs. Never touches canonical state or invents unrecorded data.
    /// </summary>
    public static class DemoDisclosurePolicy
    {
        public const string ExplanationLabel = "Model's explanation";
        public const string ExplanationDisclaimer =
            "Model-authored statement; not verified private reasoning.";
        public const string ProposalOfferLabel = "Treaty offer message";
        public const string ProposalOfferDisclaimer =
            "Offer text sent to recipient; no separate reason recorded.";
        public const string NoExplanationRecorded = "No explanation recorded.";
        public const string HiddenOpponentExplanation =
            "Hidden in this seat view (opponent private statement).";
        public const string HiddenOpponentConsequence =
            "Not visible from this seat's observation (fog or private action).";
        public const string MaskedOpponentOutcome =
            "Opponent turn update (details hidden in seat view)";

        public static string ResolveCardOutcome(bool maskForeign, bool rawOk, string rawOutcome, out bool displayOk)
        {
            if (maskForeign)
            {
                displayOk = true;
                return MaskedOpponentOutcome;
            }
            displayOk = rawOk;
            return rawOutcome;
        }
        public const string AudienceOverviewPolicy =
            "Acting mode: map & tabs track active turn's fog view; cards & feed summarize both factions (NOT omniscient map)";
        public const string SeatOverviewPolicyPrefix =
            "Seat-filtered view: strict fog/privacy enforced across map, tabs, feed, card & Evidence";
        public const int UiPromptExcerptMaxChars = 600;
        public const int UiSpatialSnippetMaxChars = 380;

        public static string SeatOverviewPolicy(string factionName)
        {
            string who = string.IsNullOrEmpty(factionName) ? "selected faction" : factionName;
            return $"Locked to {who}: strict fog/privacy enforced across map, tabs, feed, card & Evidence";
        }

        public static string SeatObservationLabel(string factionName)
        {
            string who = string.IsNullOrEmpty(factionName) ? "Active faction" : factionName;
            return $"Map & tabs: {who}'s seat observation (partial fog-of-war snapshot — NOT all prompt context)";
        }

        public static string FormatModelExplanation(string summary, string reason, string fallbackExplanation)
        {
            string s = CleanText(summary);
            string r = CleanText(reason);
            if (!string.IsNullOrEmpty(s) && !string.IsNullOrEmpty(r))
            {
                if (string.Equals(s, r, StringComparison.Ordinal)) return s;
                return $"{s} (Reason: {r})";
            }
            if (!string.IsNullOrEmpty(s)) return s;
            if (!string.IsNullOrEmpty(r)) return r;
            string fb = CleanText(fallbackExplanation);
            return !string.IsNullOrEmpty(fb) ? fb : NoExplanationRecorded;
        }

        public static string FormatProposalOfferText(string proposalText)
        {
            string clean = CleanText(proposalText);
            return !string.IsNullOrEmpty(clean) ? $"\"{clean}\"" : NoExplanationRecorded;
        }

        public static string CleanText(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string trimmed = value.Trim();
            return string.Equals(trimmed, "unknown", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "unavailable", StringComparison.OrdinalIgnoreCase)
                ? null : trimmed;
        }

        public static string FormatPersona(string recordedOrEffectivePersona)
        {
            if (string.IsNullOrWhiteSpace(recordedOrEffectivePersona)) return "unknown";
            return recordedOrEffectivePersona.Trim();
        }

        public static string FormatProviderUsage(int? inputTokens, int? outputTokens,
            int? reasoningTokens, int? latencyMs, double? costUsd)
        {
            string sIn = inputTokens.HasValue && inputTokens.Value > 0
                ? inputTokens.Value.ToString(CultureInfo.InvariantCulture) : "unavailable";
            string sOut = outputTokens.HasValue && outputTokens.Value > 0
                ? outputTokens.Value.ToString(CultureInfo.InvariantCulture) : "unavailable";
            string sReason = reasoningTokens.HasValue
                ? reasoningTokens.Value.ToString(CultureInfo.InvariantCulture) : "not reported";
            string sLat = latencyMs.HasValue && latencyMs.Value > 0
                ? latencyMs.Value.ToString(CultureInfo.InvariantCulture) + "ms" : "unavailable";
            string sCost = costUsd.HasValue
                ? "$" + costUsd.Value.ToString("0.######", CultureInfo.InvariantCulture) : "unavailable";
            return $"Provider-reported usage: in {sIn} | out {sOut} | reasoning tokens {sReason} (provider figure) | {sLat} | cost {sCost}";
        }

        /// <summary>
        /// Formats model prompt-assembly truncation recorded by the runner/JSONL before dispatch.
        /// Distinct from UI display excerpt clipping in the Evidence drawer.
        /// </summary>
        public static string FormatTruncationSummary(string contextReportJson, string spatialTruncationJson,
            int? eventsIncluded, int? eventsAvailable)
        {
            var lines = new List<string>();
            if (!string.IsNullOrEmpty(contextReportJson)
                && StrictJson.TryParseLenientNumbers(contextReportJson, out JsonNode root, out _)
                && root is JsonObject obj)
            {
                int trim = GetInt(obj, "trim_level", -1);
                int chars = GetInt(obj, "prompt_chars", -1);
                int maxChars = GetInt(obj, "max_prompt_chars", -1);
                string header = trim >= 0 ? $"Assembly trim level {trim}" : "Assembly context report";
                if (chars >= 0 && maxChars > 0)
                    header += $" ({chars.ToString(CultureInfo.InvariantCulture)}/{maxChars.ToString(CultureInfo.InvariantCulture)} prompt chars)";
                lines.Add(header);

                if (obj.TryGet("sections", out JsonNode secNode) && secNode is JsonArray secArr)
                {
                    var secParts = new List<string>();
                    foreach (JsonNode item in secArr.Items)
                    {
                        if (!(item is JsonObject sec)) continue;
                        string name = GetStr(sec, "name");
                        if (string.IsNullOrEmpty(name)) continue;
                        int inc = GetInt(sec, "included", -1);
                        int? avail = sec.TryGet("available", out JsonNode avN) && avN is JsonInt avI
                            ? (int?)avI.Value : null;
                        bool trunc = sec.TryGet("truncated", out JsonNode trN) && trN is JsonBool trB && trB.Value;
                        if (trunc || name.StartsWith("other factions", StringComparison.OrdinalIgnoreCase))
                        {
                            string shortName = ShortSectionName(name);
                            string count = avail.HasValue
                                ? $"{inc}/{avail.Value}"
                                : (inc >= 0 ? inc.ToString(CultureInfo.InvariantCulture) : "?");
                            secParts.Add(trunc ? $"{shortName} {count} (trimmed by prompt assembly)" : $"{shortName}: {count}");
                        }
                    }
                    if (secParts.Count > 0) lines.Add(string.Join(" | ", secParts));
                }
            }
            else if (eventsIncluded.HasValue)
            {
                string avail = eventsAvailable.HasValue
                    ? eventsAvailable.Value.ToString(CultureInfo.InvariantCulture) : "unavailable";
                string truncNote = eventsAvailable.HasValue && eventsIncluded.Value < eventsAvailable.Value
                    ? " (trimmed by prompt assembly)" : "";
                lines.Add($"Observation events assembled in prompt: {eventsIncluded.Value}/{avail}{truncNote}");
            }

            if (!string.IsNullOrEmpty(spatialTruncationJson)
                && StrictJson.TryParseLenientNumbers(spatialTruncationJson, out JsonNode stNode, out _)
                && stNode is JsonObject stObj)
            {
                bool truncated = stObj.TryGet("truncated", out JsonNode tn) && tn is JsonBool tb && tb.Value;
                if (truncated)
                {
                    string reason = GetStr(stObj, "reason");
                    int movesDrop = GetInt(stObj, "move_options_dropped", 0);
                    int rowsDrop = GetInt(stObj, "visible_rows_dropped", 0);
                    var bits = new List<string>();
                    if (!string.IsNullOrEmpty(reason)) bits.Add("reason=" + reason);
                    if (movesDrop > 0) bits.Add($"move options dropped={movesDrop}");
                    if (rowsDrop > 0) bits.Add($"visible rows dropped={rowsDrop}");
                    if (bits.Count > 0) lines.Add("Spatial assembly truncation: " + string.Join(", ", bits));
                }
                else if (lines.Count == 0)
                {
                    lines.Add("Spatial context: assembled without spatial truncation");
                }
            }

            return lines.Count > 0
                ? string.Join("\n", lines)
                : "Model prompt-assembly truncation: unavailable (not recorded in this file).";
        }

        private static string ShortSectionName(string name)
        {
            if (name.StartsWith("observation events", StringComparison.OrdinalIgnoreCase)) return "events";
            if (name.StartsWith("own action feedback", StringComparison.OrdinalIgnoreCase)) return "prior feedback";
            if (name.StartsWith("long-term memories", StringComparison.OrdinalIgnoreCase)) return "memories";
            if (name.StartsWith("prior inquiry", StringComparison.OrdinalIgnoreCase)) return "inquiries";
            if (name.StartsWith("march destinations", StringComparison.OrdinalIgnoreCase)) return "march options";
            if (name.StartsWith("other factions", StringComparison.OrdinalIgnoreCase)) return "other factions' private info";
            return name;
        }

        private static int GetInt(JsonObject o, string k, int fallback)
            => o != null && o.TryGet(k, out JsonNode n) && n is JsonInt i ? (int)i.Value : fallback;

        private static string GetStr(JsonObject o, string k)
            => o != null && o.TryGet(k, out JsonNode n) && n is JsonString s ? s.Value : null;
    }
}
