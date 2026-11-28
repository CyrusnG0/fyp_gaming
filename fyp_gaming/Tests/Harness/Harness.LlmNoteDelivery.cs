using System;
using System.IO;
using System.Linq;
using LuanShi.Engine;

// [NOTE-DELIVERY] Replay may say a saved note was delivered only when the recorded evidence shows the
// same seat's next prompt carries that exact note. A missing text, a different text, another seat's
// prompt or an incomplete recording leaves the status unknown (neither delivered nor dropped).
// Each case records a real run, edits the recorded files the way an older or damaged recording would
// differ, and goes through the real loader.

internal static partial class Harness
{
    private const string DeliveryNote = "hold the river crossing before spring";

    private static string[] ReadLinesOf(string path) => File.ReadAllLines(path);

    // state: delivered | dropped | unknown | load-fails
    private static string NoteDeliveryState(string tag, string noteJson, Action<string[], string[]> edit)
    {
        BoundaryRun r = PlainBoundary(0, true, noteJson);
        try
        {
            ReplayLoader.TryResolveRunFiles(r.Runner.RunId, r.Root, out string rs, out string rj, out string re,
                out string rb, out _);
            if (edit != null)
            {
                string[] j = ReadLinesOf(rj), e = ReadLinesOf(re);
                edit(j, e);
                File.WriteAllLines(rj, j.Where(x => x != null));
                File.WriteAllLines(re, e.Where(x => x != null));
            }
            ReplayBundle bundle;
            try { bundle = ReplayLoader.Load(rs, rj, re, r.Runner.RunId, rb); }
            catch (Exception) { return "load-fails"; }
            ReplayRequestRecord note = bundle.Requests.FirstOrDefault(x => x.IsStrategicNote);
            if (note == null) return "no-note";
            if (note.LinkedNoteInNextPrompt && note.LinkedNoteTrimmedInNextPrompt) return "both";
            if (note.LinkedNoteInNextPrompt) return "delivered";
            if (note.LinkedNoteTrimmedInNextPrompt) return "dropped";
            return "unknown";
        }
        finally { LlmDelete(r.Root); }
    }

    private static void RunLlmNoteDelivery()
    {
        Section("[NOTE-DELIVERY] replay reports a note delivered only on matching same-seat evidence");
        string nl = "\n";   // newline as it is escaped inside a recorded JSON string
        string begin = PromptBuilder.StrategicNoteBeginMarker, end = PromptBuilder.StrategicNoteEndMarker;
        // Line layout of the recorded run: jsonl 0 = seat-0 note, 1 = seat-0 end_turn, 2 = seat-1;
        // exchanges 0/1 = note request/result, 2/3 = the next seat-0 request/result, 4/5 = seat-1.

        Check(NoteDeliveryState("base", DeliveryNote, null) == "delivered",
            "[NOTE-DELIVERY] the unedited recording says the note was delivered");

        Check(NoteDeliveryState("diff", DeliveryNote, (j, e) =>
                e[2] = e[2].Replace(DeliveryNote, "attack the capital at once")) == "unknown",
            "[NOTE-DELIVERY] a different note block in the next prompt is unknown, not delivered");

        string rejected = NoteDeliveryState("tab", "alpha\tbeta", null);
        Check(rejected != "delivered" && rejected != "dropped" && rejected != "both",
            "[NOTE-DELIVERY] a note the store rejects (control character) is never reported as delivered or dropped");

        Check(NoteDeliveryState("empty", DeliveryNote, (j, e) =>
            {
                j[0] = j[0].Replace(DeliveryNote, "");
                e[1] = e[1].Replace(DeliveryNote, "");
            }) == "unknown",
            "[NOTE-DELIVERY] a note whose text was not recorded is unknown even though a block follows");

        Check(NoteDeliveryState("blank", DeliveryNote, (j, e) =>
            {
                j[0] = j[0].Replace(DeliveryNote, "   ");
                e[1] = e[1].Replace(DeliveryNote, "   ");
            }) == "unknown",
            "[NOTE-DELIVERY] a blank recorded note is unknown even though a block follows");

        Check(NoteDeliveryState("dropped", DeliveryNote, (j, e) =>
                e[2] = e[2].Replace(begin, "<<<X>>>").Replace(end, "<<<Y>>>")) == "dropped",
            "[NOTE-DELIVERY] an older recording whose prompt silently has no note block is dropped, not delivered");

        Check(NoteDeliveryState("notice", DeliveryNote, (j, e) =>
                e[2] = e[2].Replace(begin, PromptBuilder.StrategicNoteOmittedMarker).Replace(end, "")) == "dropped"
              || NoteDeliveryState("notice2", DeliveryNote, (j, e) =>
                e[2] = e[2].Replace(begin + nl + DeliveryNote + nl + end,
                    PromptBuilder.StrategicNoteOmittedMarker + " (37 characters) did not fit")) == "dropped",
            "[NOTE-DELIVERY] a prompt carrying the omission notice is dropped");

        // Other seat: the identical block in another seat's prompt must not count.
        Check(NoteDeliveryState("otherseat", DeliveryNote, (j, e) =>
            {
                j[1] = j[1].Replace("\"seat_id\":\"seat-0\"", "\"seat_id\":\"seat-1\"");
                e[2] = e[2].Replace("\"seat_id\":\"seat-0\"", "\"seat_id\":\"seat-1\"");
                e[3] = e[3].Replace("\"seat_id\":\"seat-0\"", "\"seat_id\":\"seat-1\"");
            }) == "unknown",
            "[NOTE-DELIVERY] the same note block in another seat's prompt leaves the saving seat unknown");

        // Incomplete recordings: a missing exchange cannot load; a record with no prompt stays unknown.
        Check(NoteDeliveryState("noexch", DeliveryNote, (j, e) => { e[2] = null; e[3] = null; }) == "load-fails",
            "[NOTE-DELIVERY] an LLM request with no recorded exchange fails to load, so nothing is reported");
        Check(NoteDeliveryState("noseat", DeliveryNote, (j, e) =>
                j[0] = j[0].Replace("\"seat_id\":\"seat-0\",", "")) == "load-fails",
            "[NOTE-DELIVERY] a note record with no seat fails to load, so nothing is reported");
        Check(NoteDeliveryState("noprompt", DeliveryNote, (j, e) =>
            {
                j[1] = j[1].Insert(1, "\"controller_type\":\"" + ControllerType.ScriptedAi + "\",");
                e[2] = null; e[3] = null;
            }) == "unknown",
            "[NOTE-DELIVERY] a next record with no recorded prompt (non-LLM, no exchange) is unknown");

        // Seat 1 saved nothing: it must show no note entries at all.
        BoundaryRun iso = PlainBoundary(0, true, DeliveryNote);
        try
        {
            ReplayLoader.TryResolveRunFiles(iso.Runner.RunId, iso.Root, out string rs, out string rj, out string re,
                out string rb, out _);
            var replay = new ReplaySession(ReplayLoader.Load(rs, rj, re, iso.Runner.RunId, rb));
            replay.RunToCompletion();
            Check(replay.VisibleNotesForSeat("seat-1").Count == 0
                  && replay.VisibleNotesForSeat("seat-0").Count == 1
                  && replay.VisibleNotesForSeat("seat-0")[0].LinkedToNextPrompt,
                "[NOTE-DELIVERY] only the saving seat sees the note, and replay reports it delivered");
        }
        finally { LlmDelete(iso.Root); }
    }
}
