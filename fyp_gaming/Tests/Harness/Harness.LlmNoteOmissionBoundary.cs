using System;
using System.IO;
using System.Linq;
using System.Threading;
using LuanShi.Engine;

// [NOTE-BOUNDARY] The legacy (non-rich) prompt path carries a saved note whole, or carries the omission
// notice the system prompt promises, or sends nothing and fails closed. It never sends a prompt that
// carries neither. The prompt ceiling (spatial ProviderCharLimit) is swept across the exact boundary
// with the real runner; replay must then report delivery truthfully from the recorded prompt.

internal static partial class Harness
{
    private sealed class BoundaryRun
    {
        public FakeLlmTransport Fake;
        public LlmTurnRunner Runner;
        public SpectatorSession Session;
        public string Root;
        public string Outcome;  // carried | notice | failed
        public int Total;       // system + user chars of the request after the note
    }

    private static BoundaryRun RunNoteBoundary(int limit, string note, bool record, string seatNote = null)
    {
        GameEngine engine = ScenarioEngine(CompactScenario.CompactContact, BalanceProfile.Standard, 43);
        var fake = new FakeLlmTransport();
        fake.EnqueueSuccess("{\"type\":\"end_turn\"}");                 // seat 0
        fake.EnqueueSuccess("{\"note\":\"" + note + "\"}");             // seat 1 saves the note
        fake.EnqueueSuccess("{\"type\":\"end_turn\"}");
        var cfg = new LlmConfig
        {
            Provider = "fake", RequireVisibleMarchRoutes = true, EnableDeliberation = true,
            SpatialContext = new SpatialContextOptions { Level = SpatialDetailLevel.Rich, ProviderCharLimit = limit },
        };
        string root = record ? LlmTempDir("note-boundary") : null;
        var rec = record ? new LlmRunRecorder(root) : null;
        var runner = new LlmTurnRunner(fake, cfg, rec, null, new MemoryLlmStrategicNoteStore());
        var session = new SpectatorSession(engine, runner, 1, 43, rec);

        session.Start();
        for (int i = 0; i < 2000 && session.State == SpectatorState.Running; i++) session.Tick();
        if (record) SpectatorSummary.Write(root, session, cfg, fake, runner);
        var run = new BoundaryRun { Fake = fake, Runner = runner, Session = session, Root = root };
        if (fake.Requests.Count >= 3)
        {
            LlmRequest r = fake.Requests[2];
            run.Total = r.System.Length + r.User.Length;
            bool block = r.User.Contains(PromptBuilder.StrategicNoteBeginMarker, StringComparison.Ordinal);
            bool notice = r.User.Contains(PromptBuilder.StrategicNoteOmittedMarker, StringComparison.Ordinal);
            run.Outcome = block && !notice ? "carried" : notice && !block ? "notice" : "both-or-neither";
        }
        else run.Outcome = "failed";
        return run;
    }

    private static string PlainBoundaryNote(int length) => new string('p', length);

    private static BoundaryRun PlainBoundary(int length, bool record, string noteJson = null)
    {
        GameEngine eng = BuildPaidShapeEngine(12345, "note-plain-boundary");
        var cfg = new LlmConfig { Provider = "fake", EnableDeliberation = true, MaxRequestsPerTurn = 6,
            MaxActionsPerTurn = 2, MaxInvalidPerTurn = 3, MaxTotalRequests = 30 };
        var fake = new FakeLlmTransport();
        fake.EnqueueSuccess("{\"note\":\"" + (noteJson ?? PlainBoundaryNote(length)) + "\"}");
        fake.EnqueueSuccess("{\"type\":\"end_turn\"}");
        fake.EnqueueSuccess("{\"type\":\"end_turn\"}");
        string root = record ? LlmTempDir("note-plain") : null;
        var rec = record ? new LlmRunRecorder(root) : null;
        var runner = new LlmTurnRunner(fake, cfg, rec, null, new MemoryLlmStrategicNoteStore());
        var session = new SpectatorSession(eng, runner, 1, 12345, rec);
        if (record) rec.WriteReplayBootstrap(eng, 12345, cfg, "note-plain", "spectator", 1);
        session.Start();
        for (int i = 0; i < 2000 && session.State == SpectatorState.Running; i++) session.Tick();
        if (record) SpectatorSummary.Write(root, session, cfg, fake, runner);
        var run = new BoundaryRun { Fake = fake, Runner = runner, Session = session, Root = root, Outcome = "failed" };
        if (fake.Requests.Count >= 2)
        {
            LlmRequest r = fake.Requests[1];
            run.Total = r.System.Length + r.User.Length;
            bool block = r.User.Contains(PromptBuilder.StrategicNoteBeginMarker, StringComparison.Ordinal);
            bool notice = r.User.Contains(PromptBuilder.StrategicNoteOmittedMarker, StringComparison.Ordinal);
            run.Outcome = block && !notice ? "carried" : notice && !block ? "notice" : "both-or-neither";
        }
        return run;
    }

    private static void RunLlmNoteOmissionBoundary()
    {
        Section("[NOTE-BOUNDARY] legacy prompt: whole note, or the promised notice, or fail closed");
        string note = "hold the western road; unsure about the river; try a march later " + new string('n', 600);
        BoundaryRun probe = RunNoteBoundary(400000, note, false);
        Check(probe.Outcome == "carried" && probe.Fake.Requests[2].System.Contains("the prompt says so"),
            "[NOTE-BOUNDARY] with room the whole note is carried, and the system prompt promises a notice otherwise");
        int full = probe.Total;
        int carried = 0, notice = 0, failed = 0, bad = 0, over = 0, wrongChars = 0;
        int firstNotice = -1, firstFail = -1;
        var seen = new System.Collections.Generic.Dictionary<int, string>();
        string Classify(int limit)
        {
            if (seen.TryGetValue(limit, out string known)) return known;
            BoundaryRun r = RunNoteBoundary(limit, note, false);
            if (r.Outcome == "carried") { carried++; if (r.Runner.LastNoteOmittedChars != 0) wrongChars++; }
            else if (r.Outcome == "notice")
            {
                notice++;
                if (firstNotice < 0 || limit > firstNotice) firstNotice = limit;
                if (r.Runner.LastNoteOmittedChars != note.Length
                    || !r.Fake.Requests[2].User.Contains("(" + note.Length + " characters)")) wrongChars++;
            }
            else if (r.Outcome == "failed")
            {
                failed++;
                if (firstFail < 0 || limit > firstFail) firstFail = limit;
                // closed: the request after the note was never sent, and the reason is the size ceiling
                if (r.Runner.EndReason != EndReason.PromptTooLarge && r.Session.State == SpectatorState.Running) bad++;
            }
            else bad++;
            if (r.Outcome != "failed" && r.Total > limit) over++;
            seen[limit] = r.Outcome;
            return r.Outcome;
        }
        // Coarse scan downward, then 1-character steps wherever the outcome changes.
        int prev = full + 2; string prevOutcome = Classify(prev);
        for (int limit = full - 250; limit >= 1000; limit -= 250)
        {
            string o = Classify(limit);
            if (o != prevOutcome)
                for (int fine = limit + 249; fine > limit; fine--) Classify(fine);
            prevOutcome = o; prev = limit;
            if (o == "failed" && limit < full - 60000) break;
        }
        Check(bad == 0, "[NOTE-BOUNDARY] across the sweep no prompt carried both or neither (" + bad + " bad)");
        Check(over == 0, "[NOTE-BOUNDARY] no sent prompt exceeded its ceiling, including the notice (" + over + " over)");
        Check(carried > 0 && notice > 0,
            "[NOTE-BOUNDARY] the sweep crosses the boundary: " + carried + " carried, " + notice
            + " noticed, " + failed + " failed closed (first notice at " + firstNotice + ", first failure at " + firstFail + ")");
        Check(wrongChars == 0, "[NOTE-BOUNDARY] the recorded omitted length and the notice both state the saved length");

        // Plain legacy path (fixed 40000 ceiling): binary-search the exact note length that stops fitting,
        // then replay both sides of it from the recorded run.
        int lo = 1000, hi = 60000;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (PlainBoundary(mid, false).Outcome == "carried") lo = mid; else hi = mid;
        }
        foreach (int length in new[] { lo, hi })
        {
            BoundaryRun r = PlainBoundary(length, true);
            try
            {
                bool expectCarried = length == lo;
                string plainNote = PlainBoundaryNote(length);
                ReplayLoader.TryResolveRunFiles(r.Runner.RunId, r.Root, out string rs, out string rj, out string re,
                    out string rb, out _);
                var replay = new ReplaySession(ReplayLoader.Load(rs, rj, re, r.Runner.RunId, rb));
                replay.RunToCompletion();
                var notes = replay.VisibleNotesForSeat("seat-0");
                Check(r.Outcome == (expectCarried ? "carried" : "notice") && r.Total <= 40000
                      && notes.Count == 1 && notes[0].Text == plainNote
                      && notes[0].LinkedToNextPrompt == expectCarried
                      && notes[0].TrimmedByPromptAssembly == !expectCarried,
                    "[NOTE-BOUNDARY] note of " + length + " chars (exact boundary " + lo + "/" + hi + "): "
                    + r.Outcome + "; replay reports it " + (expectCarried ? "delivered" : "NOT delivered"));
            }
            finally { LlmDelete(r.Root); }
        }

        // Seat isolation at the boundary: seat 0 never sees seat 1's note or its notice.
        BoundaryRun iso = RunNoteBoundary(firstNotice > 0 ? firstNotice : full, note, false);
        Check(!iso.Fake.Requests[0].User.Contains(PromptBuilder.StrategicNoteBeginMarker, StringComparison.Ordinal)
              && !iso.Fake.Requests[0].User.Contains(PromptBuilder.StrategicNoteOmittedMarker, StringComparison.Ordinal)
              && !iso.Fake.Requests[0].User.Contains("hold the western road"),
            "[NOTE-BOUNDARY] the other seat's prompt carries neither the note nor an omission notice");

        // Explicit legacy cap and the unlimited default are unaffected by the boundary logic.
        var capFake = new FakeLlmTransport();
        capFake.EnqueueSuccess("{\"note\":\"" + new string('c', 51) + "\"}");
        capFake.EnqueueSuccess("{\"type\":\"end_turn\"}");
        var capRunner = new LlmTurnRunner(capFake, new LlmConfig { Provider = "fake", EnableDeliberation = true,
            MaxNoteChars = 50, MaxRequestsPerTurn = 4, MaxInvalidPerTurn = 3 }, null, null,
            new MemoryLlmStrategicNoteStore());
        var capHost = new LlmHarnessHost(LlmEngineWithGame("cap-b", 17), "seat-a");
        capRunner.Begin(capHost, capHost.Token, "seat-a", 5);
        LlmDrain(capRunner);
        Check(capRunner.InvalidThisTurn == 1 && capRunner.LastNoteOmittedChars == 0
              && !capFake.Requests[1].User.Contains(PromptBuilder.StrategicNoteOmittedMarker, StringComparison.Ordinal),
            "[NOTE-BOUNDARY] an explicit 50-character cap still rejects a 51-character note, and no omission is claimed");
    }
}
