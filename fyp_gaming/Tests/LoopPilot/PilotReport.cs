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
            public string NoteText; public bool NoteDelivered; public bool DiffPresent;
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
            Console.WriteLine("  failures: provider " + rows.Count(r => r.ErrorKind != null && r.ErrorKind != "None")
                + "  invalid_or_empty_replies " + rows.Count(r => !r.ParseOk && (r.ErrorKind == null || r.ErrorKind == "None") && string.IsNullOrEmpty(r.Inquiry) && r.NoteEvent == null)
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
            ReportTurnEnds(Path.ChangeExtension(records, null) + "-exchanges.ndjson");
        }

        private static void ReportNoteReference(List<Row> rows)
        {
            var previous = new Dictionary<string, string>();
            int builds = 0, comparable = 0;
            foreach (Row r in rows)
            {
                if (r.Stage == "think" && r.NoteEvent == "saved" && previous.TryGetValue(r.Seat, out string prev) && !string.IsNullOrEmpty(prev))
                {
                    comparable++;
                    if (LoopMetrics.BuildsOnPreviousNote(prev, r.NoteText)) builds++;
                }
                if (r.NoteEvent == "saved") previous[r.Seat] = r.NoteText;
            }
            Console.WriteLine("  note-reference rate (HEURISTIC: THINK note repeats a 5-word run of the seat's previous note): "
                + builds + " of " + comparable + " comparable THINK notes");
        }

        private static void ReportTurnEnds(string exchanges)
        {
            if (!File.Exists(exchanges)) return;
            var ends = new Dictionary<string, int>();
            var closes = new Dictionary<string, int>();
            int turns = 0;
            foreach (string line in File.ReadLines(exchanges))
            {
                if (!line.Contains("\"exchange_event\":\"turn_end\"")) continue;
                using JsonDocument doc = JsonDocument.Parse(line);
                JsonElement e = doc.RootElement;
                turns++;
                string reason = (Str(e, "end_reason") ?? "?") + (Str(e, "stop_ceiling") != null ? " [" + Str(e, "stop_ceiling") + "]" : "");
                ends[reason] = ends.TryGetValue(reason, out int n) ? n + 1 : 1;
                if (e.TryGetProperty("loop_turn", out JsonElement lt) && lt.TryGetProperty("closing", out JsonElement c))
                {
                    string o = Str(c, "outcome") ?? "?";
                    closes[o] = closes.TryGetValue(o, out int m) ? m + 1 : 1;
                }
            }
            Console.WriteLine("  turns " + turns + "  ended by: " + string.Join("; ", ends.Select(k => k.Key + " x" + k.Value)));
            if (closes.Count > 0)
                Console.WriteLine("  closing outcomes: " + string.Join("; ", closes.Select(k => k.Key + " x" + k.Value)));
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
