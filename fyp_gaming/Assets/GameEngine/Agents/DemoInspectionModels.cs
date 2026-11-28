using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LuanShi.Engine
{
    /// <summary>
    /// One model-authored strategic note saved by a seat during deliberation, with explicit
    /// source, match/season/request timing, retention status, and prompt-delivery provenance.
    /// Never synthesized from engine action logs or provider reasoning streams.
    /// </summary>
    public sealed class DemoNoteEntry
    {
        public int Sequence;
        public int Season;
        public int RequestIndex;
        public int TotalRequestsIndex;
        public int TurnToken;
        public string SeatId;
        public string FactionName;
        public string Text;
        public bool IsValid;
        public string ErrorCode;
        public bool IsLatestForSeat;
        public bool LinkedToNextPrompt;
        public bool TrimmedByPromptAssembly;
        public int? NextPromptRequestNumber;

        public string TimingLabel => TotalRequestsIndex > 0
            ? $"S{Season} R{RequestIndex} (#{TotalRequestsIndex})"
            : $"S{Season} R{RequestIndex}";
    }

    /// <summary>
    /// Pure helper for parsing bounded read-only inquiry parameters and results, strategic note
    /// JSON payloads, and recorded observation/truncation context without touching canonical state.
    /// </summary>
    public static class DemoInspectionExtractor
    {
        public static string ExtractInquiryQuerySummary(string jsonText, string fallbackTool)
        {
            string tool = string.IsNullOrEmpty(fallbackTool) ? "inquiry" : fallbackTool;
            if (string.IsNullOrWhiteSpace(jsonText)) return tool;
            if (!StrictJson.TryParseLenientNumbers(jsonText, out JsonNode root, out _) || !(root is JsonObject obj))
                return tool;

            string t = Str(obj, "tool") ?? tool;
            var args = new List<string>(4);
            string topic = Str(obj, "topic");
            if (!string.IsNullOrEmpty(topic)) args.Add($"topic=\"{Clip(topic, 60)}\"");
            string kind = Str(obj, "kind");
            string id = Str(obj, "id");
            if (!string.IsNullOrEmpty(kind)) args.Add($"kind=\"{Clip(kind, 24)}\"");
            if (!string.IsNullOrEmpty(id)) args.Add($"id=\"{Clip(id, 40)}\"");
            string query = Str(obj, "query");
            if (!string.IsNullOrEmpty(query)) args.Add($"query=\"{Clip(query, 80)}\"");
            if (obj.TryGet("limit", out JsonNode lim) && lim is JsonInt li)
                args.Add($"limit={li.Value.ToString(CultureInfo.InvariantCulture)}");
            if (obj.TryGet("offset", out JsonNode off) && off is JsonInt oi)
                args.Add($"offset={oi.Value.ToString(CultureInfo.InvariantCulture)}");

            return args.Count > 0 ? $"{t}({string.Join(", ", args)})" : t;
        }

        public static bool TryExtractStrategicNote(string rawModelText, out string noteText, out bool isNoteShape)
        {
            noteText = null;
            isNoteShape = false;
            if (string.IsNullOrWhiteSpace(rawModelText)) return false;
            if (!StrictJson.TryParseUnbounded(rawModelText, out JsonNode root, out _) || !(root is JsonObject obj))
                return false;
            if (!obj.TryGet("note", out JsonNode n)) return false;
            isNoteShape = true;
            if (n is JsonString s && !string.IsNullOrWhiteSpace(s.Value))
            {
                noteText = CleanSingleLine(s.Value);
                return true;
            }
            return false;
        }

        public static string ExtractBetweenMarkers(string text, string beginMarker, string endMarker)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(beginMarker) || string.IsNullOrEmpty(endMarker))
                return null;
            int start = text.IndexOf(beginMarker, StringComparison.Ordinal);
            if (start < 0) return null;
            start += beginMarker.Length;
            int end = text.IndexOf(endMarker, start, StringComparison.Ordinal);
            if (end < 0) return null;
            return text.Substring(start, end - start).Trim();
        }

        public static string SummarizeInquiryResultJson(string resultJson)
        {
            if (string.IsNullOrWhiteSpace(resultJson)) return "unavailable";
            if (!StrictJson.TryParseLenientNumbers(resultJson, out JsonNode root, out _) || !(root is JsonObject obj))
                return FormatUnparsedPreview(resultJson);

            string tool = Str(obj, "tool") ?? "inquiry";
            bool hasOk = obj.TryGet("ok", out JsonNode okNode) && okNode is JsonBool;
            bool ok = hasOk && ((JsonBool)okNode).Value;
            string errCode = Str(obj, "error_code");
            string err = Str(obj, "error");
            if (hasOk && !ok)
                return $"{tool}: failed ({(!string.IsNullOrEmpty(errCode) ? errCode : err ?? "error")})";

            var bits = new List<string>();
            if (obj.TryGet("returned", out JsonNode retNode) && retNode is JsonInt retInt)
                bits.Add($"returned {retInt.Value}");
            if (obj.TryGet("truncated", out JsonNode trNode) && trNode is JsonBool trBool && trBool.Value)
                bits.Add("truncated");

            if (obj.TryGet("payload", out JsonNode payNode) && payNode is JsonObject pay)
            {
                string q = Str(pay, "query");
                if (!string.IsNullOrEmpty(q)) bits.Add($"query=\"{Clip(q, 48)}\"");
                if (pay.TryGet("hits", out JsonNode hitsNode) && hitsNode is JsonArray hitsArr)
                    bits.Add($"hits={hitsArr.Items.Count}");
                else if (pay.TryGet("memories", out JsonNode memNode) && memNode is JsonArray memArr)
                    bits.Add($"memories={memArr.Items.Count}");
                string title = Str(pay, "title") ?? Str(pay, "topic") ?? Str(pay, "topic_id");
                if (!string.IsNullOrEmpty(title)) bits.Add($"topic=\"{Clip(title, 48)}\"");
                if (pay.TryGet("facts", out JsonNode factsNode) && factsNode is JsonArray factsArr && factsArr.Items.Count > 0)
                    bits.Add($"facts={factsArr.Items.Count}");
                if (pay.TryGet("topics", out JsonNode topicsNode) && topicsNode is JsonArray topicsArr && topicsArr.Items.Count > 0)
                    bits.Add($"topics={topicsArr.Items.Count}");
                string kind = Str(pay, "kind");
                if (!string.IsNullOrEmpty(kind))
                {
                    bool found = pay.TryGet("found", out JsonNode fn) && fn is JsonBool fb && fb.Value;
                    string entName = pay.TryGet("entity", out JsonNode en) && en is JsonObject eo ? (Str(eo, "name") ?? Str(eo, "id")) : null;
                    bits.Add(!string.IsNullOrEmpty(entName) ? $"{kind} \"{Clip(entName, 36)}\"" : $"{kind} found={(found ? "true" : "false")}");
                }
                string summary = Str(pay, "summary") ?? Str(pay, "body") ?? Str(pay, "name");
                if (!string.IsNullOrEmpty(summary)) bits.Add(Clip(CleanSingleLine(summary), 140));
            }
            return bits.Count > 0 ? string.Join(", ", bits) : FormatUnparsedPreview(resultJson);
        }

        private static string FormatUnparsedPreview(string raw)
        {
            string cleaned = CleanSingleLine(raw);
            if (string.IsNullOrEmpty(cleaned)) return "unavailable";
            bool looksClippedJson = (cleaned.StartsWith("{", StringComparison.Ordinal) || cleaned.StartsWith("[", StringComparison.Ordinal))
                && !StrictJson.TryParseLenientNumbers(cleaned, out _, out _);
            bool alreadyClipped = cleaned.EndsWith("...", StringComparison.Ordinal) || cleaned.Length > 200;
            if (cleaned.EndsWith("...", StringComparison.Ordinal))
                cleaned = cleaned.Substring(0, cleaned.Length - 3).TrimEnd();
            string trimmed = cleaned.Length > 180 ? cleaned.Substring(0, 180) + "..." : cleaned;
            return (looksClippedJson || alreadyClipped)
                ? $"{trimmed} (preview truncated)"
                : trimmed;
        }

        public static string BuildRecordedContextSummary(string seatId, string obsJson,
            string contextReportJson, string spatialTruncationJson, int? eventsInc, int? eventsAvail)
        {
            var parts = new List<string>(4);
            if (!string.IsNullOrWhiteSpace(obsJson)
                && StrictJson.TryParseLenientNumbers(obsJson, out JsonNode root, out _)
                && root is JsonObject obs)
            {
                int ownCities = 0, visCities = 0, ownArmies = 0, foreignArmies = 0;
                var factionNames = new Dictionary<string, string>(StringComparer.Ordinal);
                if (obs.TryGet("factions", out JsonNode fN) && fN is JsonArray fA)
                {
                    foreach (JsonNode fi in fA.Items)
                    {
                        if (!(fi is JsonObject fo)) continue;
                        string sid = Str(fo, "seat_id"), fn = Str(fo, "name");
                        if (!string.IsNullOrEmpty(sid) && !string.IsNullOrEmpty(fn)) factionNames[sid] = fn;
                    }
                }
                if (obs.TryGet("cities", out JsonNode cN) && cN is JsonArray cA)
                {
                    visCities = cA.Items.Count;
                    foreach (JsonNode ci in cA.Items)
                        if (ci is JsonObject co && string.Equals(Str(co, "owner_seat_id"), seatId, StringComparison.Ordinal))
                            ownCities++;
                }
                if (obs.TryGet("armies", out JsonNode aN) && aN is JsonArray aA)
                {
                    foreach (JsonNode ai in aA.Items)
                    {
                        if (!(ai is JsonObject ao)) continue;
                        if (string.Equals(Str(ao, "owner_seat_id"), seatId, StringComparison.Ordinal)) ownArmies++;
                        else foreignArmies++;
                    }
                }
                string cpStr = obs.TryGet("command_points", out JsonNode cpN) && cpN is JsonInt cpI
                    ? $", {cpI.Value} CP" : "";
                string foreignStr = foreignArmies > 0 ? $" (+{foreignArmies} enemy seen)" : "";
                parts.Add($"Obs snapshot: {ownCities}/{visCities} cities, {ownArmies} own armies{foreignStr}{cpStr}");

                if (obs.TryGet("proposals", out JsonNode pN) && pN is JsonArray pA && pA.Items.Count > 0)
                {
                    var propBits = new List<string>();
                    foreach (JsonNode pi in pA.Items)
                    {
                        if (!(pi is JsonObject po)) continue;
                        string from = Str(po, "from_seat_id"), to = Str(po, "to_seat_id");
                        if (!string.Equals(to, seatId, StringComparison.Ordinal)) continue;
                        string fromLbl = from != null && factionNames.TryGetValue(from, out string fn) ? fn : from;
                        string tt = Str(po, "treaty_type") ?? "treaty";
                        string dur = po.TryGet("duration_seasons", out JsonNode dN) && dN is JsonInt dI ? $" {dI.Value}s" : "";
                        bool acc = po.TryGet("accepted", out JsonNode acN) && acN is JsonBool acB && acB.Value;
                        propBits.Add($"{tt}{dur} from {fromLbl} ({(acc ? "accepted" : "pending")})");
                    }
                    if (propBits.Count > 0) parts.Add("Offer visible: " + string.Join("; ", propBits));
                }
            }
            else
            {
                parts.Add("Obs snapshot: unavailable");
            }

            string trimBit = SummarizePromptTrim(contextReportJson, spatialTruncationJson, eventsInc, eventsAvail);
            if (!string.IsNullOrEmpty(trimBit)) parts.Add(trimBit);

            return string.Join(" | ", parts);
        }

        private static string SummarizePromptTrim(string contextReportJson, string spatialTruncationJson,
            int? eventsInc, int? eventsAvail)
        {
            var trims = new List<string>();
            int trimLvl = -1;
            if (!string.IsNullOrEmpty(contextReportJson)
                && StrictJson.TryParseLenientNumbers(contextReportJson, out JsonNode root, out _)
                && root is JsonObject obj)
            {
                if (obj.TryGet("trim_level", out JsonNode tN) && tN is JsonInt tI) trimLvl = (int)tI.Value;
                if (obj.TryGet("sections", out JsonNode sN) && sN is JsonArray sA)
                {
                    foreach (JsonNode si in sA.Items)
                    {
                        if (!(si is JsonObject so)) continue;
                        bool trunc = so.TryGet("truncated", out JsonNode trN) && trN is JsonBool trB && trB.Value;
                        if (!trunc) continue;
                        string name = Str(so, "name") ?? "";
                        int inc = so.TryGet("included", out JsonNode iN) && iN is JsonInt iI ? (int)iI.Value : -1;
                        int av = so.TryGet("available", out JsonNode aN) && aN is JsonInt aI ? (int)aI.Value : -1;
                        string shortName = name.StartsWith("observation events", StringComparison.OrdinalIgnoreCase) ? "events"
                            : name.StartsWith("long-term", StringComparison.OrdinalIgnoreCase) ? "memories"
                            : name.StartsWith("own action", StringComparison.OrdinalIgnoreCase) ? "feedback"
                            : name.StartsWith("march", StringComparison.OrdinalIgnoreCase) ? "moves"
                            : name.StartsWith("prior inquiry", StringComparison.OrdinalIgnoreCase) ? "inquiries"
                            : name;
                        trims.Add(inc >= 0 && av >= 0 ? $"{shortName} {inc}/{av}" : shortName);
                    }
                }
            }
            else if (eventsInc.HasValue && eventsAvail.HasValue && eventsInc.Value < eventsAvail.Value)
            {
                trims.Add($"events {eventsInc.Value}/{eventsAvail.Value}");
            }

            if (trims.Count > 0)
            {
                string lvl = trimLvl >= 0 ? $"trim lvl {trimLvl}: " : "trimmed: ";
                return $"Prompt ({lvl}{string.Join(", ", trims)})";
            }
            if (trimLvl == 0) return "Prompt untruncated";
            return null;
        }

        public static string FormatNotesList(IReadOnlyList<DemoNoteEntry> notes, string factionName,
            bool deliberationEnabled, bool historicalUnavailable, string viewerSeatId)
        {
            string who = string.IsNullOrEmpty(factionName) ? (viewerSeatId ?? "selected faction") : factionName;
            var sb = new StringBuilder(512);
            sb.AppendLine($"Viewing: {who}'s private strategic notes (scoped to current match & {who} only)");
            sb.AppendLine("Distinction: Strategic notes are explicitly written by the model via {\"note\":...}. Automatic memories and provider reasoning are NOT strategic notes.");

            if (historicalUnavailable)
            {
                sb.AppendLine();
                sb.AppendLine("Status: Unavailable (this historical recording has no note capture or raw note replies).");
                sb.Append("Forward capture path: deliberation runs record {\"note\":...} in JSONL (deliberation_event + raw_model_text) and exchanges NDJSON, with latest per match+seat in LocalLlmStrategicNoteStore.");
                return sb.ToString();
            }

            if (notes == null || notes.Count == 0)
            {
                sb.AppendLine();
                sb.Append(deliberationEnabled
                    ? $"No model-authored notes recorded for {who} up to this step."
                    : $"No model-authored notes recorded (deliberation notes were off for {who}).");
                return sb.ToString();
            }

            sb.AppendLine();
            for (int i = notes.Count - 1; i >= 0; i--)
            {
                DemoNoteEntry n = notes[i];
                if (n == null) continue;
                if (!n.IsValid)
                {
                    sb.AppendLine($"[{n.TimingLabel} · INVALID/REJECTED ({n.ErrorCode ?? "invalid"})]");
                    if (!string.IsNullOrEmpty(n.Text)) sb.AppendLine($"Attempted text: {n.Text}");
                }
                else
                {
                    string activeTag = n.IsLatestForSeat
                        ? "LATEST SAVED NOTE (retained)"
                        : "SUPERSEDED BY LATER NOTE";
                    sb.AppendLine($"[{n.TimingLabel} · {activeTag}]");
                    sb.AppendLine($"Source: Model-authored strategic note ({who}, match-scoped)");
                    sb.AppendLine($"Text: \"{n.Text}\"");
                    if (n.TrimmedByPromptAssembly && n.NextPromptRequestNumber.HasValue)
                        sb.AppendLine($"Prompt link: dropped by assembly trim on request #{n.NextPromptRequestNumber.Value}");
                    else if (n.LinkedToNextPrompt && n.NextPromptRequestNumber.HasValue)
                        sb.AppendLine($"Prompt link: carried into request #{n.NextPromptRequestNumber.Value} prompt");
                    else if (n.IsLatestForSeat)
                        sb.AppendLine("Prompt link: delivery to subsequent prompt not established in this view");
                }
                if (i > 0) sb.AppendLine();
            }
            return sb.ToString().TrimEnd();
        }

        private static string Str(JsonObject o, string key)
            => o != null && o.TryGet(key, out JsonNode n) && n is JsonString s ? s.Value : null;

        private static string Clip(string value, int max)
            => string.IsNullOrEmpty(value) || value.Length <= max ? (value ?? "") : value.Substring(0, max) + "...";

        private static string CleanSingleLine(string value)
            => string.IsNullOrEmpty(value) ? "" : value.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }
}
