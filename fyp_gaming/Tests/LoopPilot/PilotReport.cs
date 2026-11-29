using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using LuanShi.Engine;

namespace LuanShi.LoopPilot
{
    /// <summary>
    /// Reads recorded runs (run records + exchange sidecar) and prints, per run, what was requested,
    /// saved and ended: stage usage, actions, inquiries, notes, failures, closing outcomes and note
    /// delivery. Counts and sizes only; note and explanation text is never printed. Notes of a loop
    /// run are protocol-requested, and the note-reference rate is a heuristic.
    /// </summary>
    internal static class PilotReport
    {
        private sealed class Row
        {
            public string Seat; public int Season; public string Stage; public long? In, Out;
            public bool ParseOk; public string Command; public bool? ResultOk; public string Finish;
            public string ErrorKind; public int ContentChars; public string Inquiry; public string NoteEvent;
            public string NoteText; public bool NoteDelivered; public bool DiffPresent; public string ActionType; public bool HasReason;
        }

        public static int Run(string[] dirs)
        {
            if (dirs.Length == 0) { Console.WriteLine("report needs at least one run directory"); return 2; }
            foreach (string dir in dirs) Describe(dir);
            return 0;
        }

        private static string Str(JsonElement e, string name)
            => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static long? Num(JsonElement e, string name)
            => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : (long?)null;

        private static void Describe(string dir)
        {
            string records = Directory.GetFiles(dir, "*.jsonl").OrderBy(f => f).FirstOrDefault();
            if (records == null) { Console.WriteLine("REPORT " + dir + ": no run record found"); return; }
            var rows = new List<Row>();
            foreach (string line in File.ReadLines(records))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                using JsonDocument doc = JsonDocument.Parse(line);
                JsonElement e = doc.RootElement;
                var row = new Row
                {
                    Seat = Str(e, "seat_id"), Season = (int)(Num(e, "season") ?? 0), In = Num(e, "input_tokens"), Out = Num(e, "output_tokens"),
                    ParseOk = e.TryGetProperty("parse_ok", out JsonElement po) && po.ValueKind == JsonValueKind.True,
                    Command = Str(e, "command_json"), Finish = Str(e, "finish_reason"), ErrorKind = Str(e, "error_kind"),
                    ContentChars = (int)(Num(e, "content_chars") ?? 0), Inquiry = Str(e, "inquiry_tool"), Stage = "off",
                };
                if (!string.IsNullOrEmpty(row.Command)) ReadCommand(row);
                if (e.TryGetProperty("result_ok", out JsonElement ro) && (ro.ValueKind == JsonValueKind.True || ro.ValueKind == JsonValueKind.False))
                    row.ResultOk = ro.ValueKind == JsonValueKind.True;
                if (e.TryGetProperty("loop", out JsonElement loop))
                {
                    row.Stage = Str(loop, "stage") ?? "off";
                    row.NoteDelivered = loop.TryGetProperty("note_delivered", out JsonElement nd) && nd.ValueKind == JsonValueKind.True;
                    row.DiffPresent = loop.TryGetProperty("diff_present", out JsonElement dp) && dp.ValueKind == JsonValueKind.True;
                }
                if (e.TryGetProperty("deliberation_event", out JsonElement de) && Str(de, "kind") == "note")
                {
                    row.NoteEvent = Str(de, "outcome");
                    if (row.NoteEvent == "saved") row.NoteText = NoteText(Str(e, "raw_model_text"));
                }
                rows.Add(row);
            }

            bool loopRun = rows.Any(r => r.Stage != "off");
            Console.WriteLine();
            Console.WriteLine("REPORT " + Path.GetFileName(records) + "  (" + (loopRun ? "reflection loop ON - notes are protocol-requested" : "reflection loop OFF") + ")");
            Console.WriteLine("  requests " + rows.Count + "  input_tokens " + Sum(rows.Select(r => r.In)) + "  output_tokens " + Sum(rows.Select(r => r.Out)));
            foreach (string stage in new[] { "think", "act", "close", "off" })
            {
                var s = rows.Where(r => r.Stage == stage).ToList();
                if (s.Count == 0) continue;
                Console.WriteLine("  stage " + stage.PadRight(5) + " requests " + s.Count + "  in " + Sum(s.Select(r => r.In)) + "  out " + Sum(s.Select(r => r.Out))
                    + "  inquiries " + s.Count(r => !string.IsNullOrEmpty(r.Inquiry)) + "  notes_saved " + s.Count(r => r.NoteEvent == "saved")
                    + "  orders " + s.Count(r => !string.IsNullOrEmpty(r.Command)));
            }
            var orders = rows.Where(r => !string.IsNullOrEmpty(r.Command)).ToList();
            Console.WriteLine("  orders: accepted " + orders.Count(r => r.ResultOk == true) + "  rejected_by_engine " + orders.Count(r => r.ResultOk == false));
            // A reply the engine refused is an invalid reply whatever its stage, and a rejected note is one of them:
            // only a SAVED note is excluded here, so THINK/CLOSE rejections sit beside their ACT-stage siblings.
            var invalid = rows.Where(IsInvalidReply).ToList();
            Console.WriteLine("  failures: provider " + rows.Count(r => r.ErrorKind != null && r.ErrorKind != "None")
                + "  invalid_or_empty_replies " + invalid.Count
                + " (by stage: " + string.Join(", ", rows.Select(r => r.Stage).Distinct().OrderBy(s => s, StringComparer.Ordinal)
                    .Select(s => s + " " + invalid.Count(r => r.Stage == s))) + "; of which rejected notes " + invalid.Count(r => r.NoteEvent != null) + ")"
                + "  empty_length_limited " + rows.Count(r => r.Finish == "length" && r.ContentChars == 0));
            Console.WriteLine("  notes saved " + rows.Count(r => r.NoteEvent == "saved") + " (chars: "
                + string.Join(",", rows.Where(r => r.NoteEvent == "saved").Select(r => r.NoteText?.Length ?? 0)) + ")  rejected_notes "
                + rows.Count(r => r.NoteEvent != null && r.NoteEvent != "saved"));
            if (loopRun)
            {
                Console.WriteLine("  diff headers shown in " + rows.Count(r => r.DiffPresent) + " request(s)");
                var thinks = rows.Where(r => r.Stage == "think").ToList();
                Console.WriteLine("  THINK requests that carried the previous note: " + thinks.Count(r => r.NoteDelivered) + " of " + thinks.Count);
                ReportNoteReference(rows);
            }
            ReportActionMix(rows);
            ReportTurnEnds(Path.ChangeExtension(records, null) + "-exchanges.ndjson");
        }

        // Unparsed reply with no transport error that was not an inquiry and did not save a note.
        private static bool IsInvalidReply(Row r)
            => !r.ParseOk && (r.ErrorKind == null || r.ErrorKind == "None") && string.IsNullOrEmpty(r.Inquiry)
               && (r.NoteEvent == null || r.NoteEvent != "saved");

        private static void ReadCommand(Row row)
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(row.Command);
                row.ActionType = Str(doc.RootElement, "type");
                row.HasReason = !string.IsNullOrWhiteSpace(Str(doc.RootElement, "reason"));
            }
            catch (JsonException) { }
        }

        // Orders sent per seat by type, plus how many carried a model-authored reason.
        private static void ReportActionMix(List<Row> rows)
        {
            Console.WriteLine("  action mix (orders sent, per seat):");
            foreach (var seat in rows.Where(r => !string.IsNullOrEmpty(r.ActionType)).GroupBy(r => r.Seat ?? "?").OrderBy(g => g.Key, StringComparer.Ordinal))
                Console.WriteLine("    " + seat.Key + ": " + string.Join(", ", seat.GroupBy(r => r.ActionType).OrderBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => g.Key + " x" + g.Count())) + "  (with a model-authored reason: " + seat.Count(r => r.HasReason) + " of " + seat.Count() + ")");
        }

        // Per seat per season: did the THINK note repeat a 5-word run of the seat's previous saved note.
        // Only the overlap (not the whole note) is quoted. HEURISTIC; the notes are protocol-requested.
        private static void ReportNoteReference(List<Row> rows)
        {
            var previous = new Dictionary<string, string>();
            int builds = 0, comparable = 0;
            Console.WriteLine("  note-reference table (HEURISTIC; THINK notes are protocol-requested):");
            Console.WriteLine("    seat    season  prev_chars  think_chars  builds_on_previous   overlap (longest shared word run)");
            foreach (Row r in rows)
            {
                if (r.Stage == "think" && r.NoteEvent == "saved")
                {
                    previous.TryGetValue(r.Seat ?? "", out string prev);
                    bool has = !string.IsNullOrEmpty(prev);
                    bool yes = has && LoopMetrics.BuildsOnPreviousNote(prev, r.NoteText);
                    string quote = has ? LoopMetrics.LongestSharedRun(prev, r.NoteText) : null;
                    if (quote != null && quote.Length > 160) quote = quote.Substring(0, 160) + "...";
                    if (has) { comparable++; if (yes) builds++; }
                    Console.WriteLine("    " + (r.Seat ?? "?").PadRight(7) + " " + r.Season.ToString(CultureInfo.InvariantCulture).PadRight(7)
                        + " " + (prev?.Length ?? 0).ToString(CultureInfo.InvariantCulture).PadRight(11)
                        + " " + (r.NoteText?.Length ?? 0).ToString(CultureInfo.InvariantCulture).PadRight(12)
                        + " " + (has ? (yes ? "yes" : "no") : "n/a (no earlier note)").PadRight(20) + (quote != null ? "\"" + quote + "\"" : ""));
                }
                if (r.NoteEvent == "saved") previous[r.Seat ?? ""] = r.NoteText;
            }
            Console.WriteLine("  note-reference rate: " + builds + " of " + comparable + " comparable THINK notes");
        }

        private static void ReportTurnEnds(string exchanges)
        {
            if (!File.Exists(exchanges)) return;
            var ends = new Dictionary<string, int>();
            var closes = new Dictionary<string, int>();
            int turns = 0, failedTurns = 0, closesInOutage = 0, closesCompletedInOutage = 0, closeFailsNotCounted = 0;
            bool outage = false;
            foreach (string line in File.ReadLines(exchanges))
            {
                if (!line.Contains("\"exchange_event\":\"turn_end\"")) continue;
                using JsonDocument doc = JsonDocument.Parse(line);
                JsonElement e = doc.RootElement;
                turns++;
                string endReason = Str(e, "end_reason") ?? "?";
                string reason = endReason + (Str(e, "stop_ceiling") != null ? " [" + Str(e, "stop_ceiling") + "]" : "");
                ends[reason] = ends.TryGetValue(reason, out int n) ? n + 1 : 1;
                bool turnFailed = endReason.IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0
                    || endReason.IndexOf("provider", StringComparison.OrdinalIgnoreCase) >= 0;
                if (turnFailed) { failedTurns++; outage = true; }
                if (e.TryGetProperty("loop_turn", out JsonElement lt) && lt.TryGetProperty("closing", out JsonElement c))
                {
                    string o = Str(c, "outcome") ?? "?";
                    closes[o] = closes.TryGetValue(o, out int m) ? m + 1 : 1;
                    bool attempted = c.TryGetProperty("attempted", out JsonElement at) && at.ValueKind == JsonValueKind.True;
                    if (o == "failed") closeFailsNotCounted++;
                    // Outage window: the turn that ended in a provider failure and every turn after it until one ends cleanly.
                    if (attempted && (turnFailed || outage))
                    {
                        closesInOutage++;
                        if (o == "completed" || o == "completed_no_note") closesCompletedInOutage++;
                    }
                }
                if (!turnFailed) outage = false;
            }
            Console.WriteLine("  turns " + turns + "  ended by: " + string.Join("; ", ends.Select(k => k.Key + " x" + k.Value)));
            if (closes.Count > 0)
            {
                Console.WriteLine("  closing outcomes: " + string.Join("; ", closes.Select(k => k.Key + " x" + k.Value)));
                Console.WriteLine("  CLOSE failures (never counted toward the spectator failure pause): " + closeFailsNotCounted
                    + "; turns ended by failure: " + failedTurns + "; closes attempted inside an outage window: " + closesInOutage
                    + " (of which completed: " + closesCompletedInOutage + ")");
            }
        }

        private static string NoteText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(raw);
                return Str(doc.RootElement, "note");
            }
            catch (JsonException) { return null; }
        }

        private static string Sum(IEnumerable<long?> values)
        {
            var list = values.ToList();
            return list.Any(v => !v.HasValue)
                ? list.Where(v => v.HasValue).Sum(v => v.Value).ToString(CultureInfo.InvariantCulture) + "+ (some usage unknown)"
                : list.Sum(v => v.Value).ToString(CultureInfo.InvariantCulture);
        }
    }
}
