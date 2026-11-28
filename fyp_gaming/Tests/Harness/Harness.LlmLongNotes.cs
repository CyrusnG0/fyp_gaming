using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using LuanShi.Engine;

// [LONG-NOTE] A strategic note has no game-imposed length limit. The real runner, a fake provider, the
// production stores, recorder, replay and spectator are used. A note far longer than the old 4096 /
// 8192 / 16384-character bounds is saved whole, reloaded whole, shown whole, kept private to its seat,
// and, only when the prompt's finite budget cannot hold it, left out WHOLE with an accurate statement.

internal static partial class Harness
{
    private static string LongNoteText(string tag, int chars)
    {
        var sb = new StringBuilder(chars + 64);
        sb.Append(tag).Append(" observed: the pass is thin; unsure whether the river fords freeze; plan: hold. ");
        int i = 0;
        while (sb.Length < chars) sb.Append("detail ").Append(i++).Append("; ");
        sb.Length = chars;
        return sb.ToString();
    }

    private static string NoteReply(string note) => "{\"note\":\"" + note + "\"}";

    private static void RunLlmLongNotes()
    {
        Section("[LONG-NOTE] notes have no game-imposed length limit: save, reload, privacy, replay, budget");
        LongNoteConfigCompatibility();
        LongNoteSessionRoundTrip();
        LongNoteFiniteCapsStillWork();
        LongNotePromptBudgetLegacy();
        LongNotePromptBudgetRich();
    }

    private static void LongNoteConfigCompatibility()
    {
        string dir = LlmTempDir("longnote-cfg");
        try
        {
            LlmConfig Load(string json)
            {
                string path = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".json");
                File.WriteAllText(path, json);
                return LlmConfig.LoadFromFile(path);
            }
            var fresh = new LlmConfig { Provider = "fake" };
            Check(fresh.NoteCharsUnlimited && fresh.MaxNoteChars == LlmStrategicNoteRules.Unlimited,
                "[LONG-NOTE] a default configuration has no per-note limit");
            Check(Load("{\"provider\":\"fake\",\"enable_deliberation\":true}").NoteCharsUnlimited,
                "[LONG-NOTE] a configuration file that omits max_note_chars is unlimited");
            Check(Load("{\"provider\":\"fake\",\"max_note_chars\":400}").MaxNoteChars == 400,
                "[LONG-NOTE] an existing explicit max_note_chars:400 keeps its cap");
            Check(Load("{\"provider\":\"fake\",\"max_note_chars\":0}").MaxNoteChars == 0,
                "[LONG-NOTE] max_note_chars:0 stays 0 (reject every note), it is not read as unlimited");
            Check(Load("{\"provider\":\"fake\",\"max_note_chars\":\"unlimited\"}").NoteCharsUnlimited,
                "[LONG-NOTE] max_note_chars can be stated as \"unlimited\"");
            var deliberating = new LlmConfig { Provider = "fake", EnableDeliberation = true };
            Check(deliberating.Redacted().Contains("note_chars=unlimited")
                  && new LlmConfig { Provider = "fake", EnableDeliberation = true, MaxNoteChars = 400 }.Redacted()
                      .Contains("note_chars=400"),
                "[LONG-NOTE] the redacted configuration text states the note limit truthfully");
            LlmConfig rich = LlmConfig.RichDeliberation();
            Check(rich.NoteCharsUnlimited && rich.ValidateExperiment().Count == 0
                  && rich.ExperimentSettingsJson().Contains("\"max_note_chars\":\"unlimited\""),
                "[LONG-NOTE] the rich-deliberation profile is unlimited, valid, and records that in its settings");
            Check(PromptBuilder.DeliberationPromptVersion == "demo-slice-7-deliberation-3"
                  && PromptBuilder.LegacyDeliberationPromptVersion == "demo-slice-7-deliberation-1"
                  && PromptBuilder.RichDeliberationPromptVersion == "demo-slice-7-rich-deliberation-3"
                  && PromptBuilder.LegacyRichDeliberationPromptVersion == "demo-slice-7-rich-deliberation-1"
                  && PromptBuilder.IsRichPromptVersion(PromptBuilder.RichDeliberationPromptVersion)
                  && PromptBuilder.IsRichPromptVersion(PromptBuilder.LegacyRichDeliberationPromptVersion),
                "[LONG-NOTE] the changed deliberation prompts carry new version identities; the old ones are still named");
            string system = PromptBuilder.SystemPromptFor(true, false, null, false, true);
            string richSystem = PromptBuilder.RichSystemPromptFor(true, false, null, false, true, true);
            Check(system.Contains("carry forward earlier details that still matter")
                  && richSystem.Contains("carry forward earlier details that still matter")
                  && system.Contains("Keep it concise but specific enough")
                  && system.Contains("distinguish observations from uncertainties"),
                "[LONG-NOTE] both deliberation prompts explain how to preserve useful context when replacing a note");
            Check(system.Contains("no length limit") && system.Contains("does not guarantee any outcome")
                  && system.Contains("what you have observed") && system.Contains("what you are unsure about")
                  && system.Contains("what you plan to try next") && !system.Contains("bounded private strategic note"),
                "[LONG-NOTE] the system prompt offers observations/uncertainty/plans as optional and promises no result");
        }
        finally { LlmDelete(dir); }
    }

    private static void LongNoteSessionRoundTrip()
    {
        string root = LlmTempDir("longnote-run");
        try
        {
            const int Chars = 20000; // above 4096, 8192 and the 16384 strict-parse bound
            string noteA = LongNoteText("WEI-NOTE", Chars);
            string noteB = "SHU-PRIVATE short note about the east road";
            GameEngine eng = BuildPaidShapeEngine(12345, "long-note-a");
            var cfg = new LlmConfig
            {
                Provider = "fake", EnableDeliberation = true, MaxRequestsPerTurn = 6, MaxActionsPerTurn = 2,
                MaxInvalidPerTurn = 3, MaxTotalRequests = 30, MaxInquiriesPerTurn = 2, MaxInquiriesPerSession = 8,
            };
            var fake = new FakeLlmTransport();
            fake.EnqueueSuccess(NoteReply(noteA)); // S1 seat-0: note
            fake.EnqueueSuccess("{\"type\":\"end_turn\"}");
            fake.EnqueueSuccess(NoteReply(noteB)); // S1 seat-1: note
            fake.EnqueueSuccess("{\"type\":\"end_turn\"}");
            fake.EnqueueSuccess("{\"type\":\"end_turn\"}"); // S2 seat-0: its first prompt carries the note
            fake.EnqueueSuccess("{\"type\":\"end_turn\"}"); // S2 seat-1

            string notePath = Path.Combine(root, "notes.jsonl");
            var store = new LocalLlmStrategicNoteStore(notePath);
            var rec = new LlmRunRecorder(root);
            var runner = new LlmTurnRunner(fake, cfg, rec, null, store);
            var spec = new SpectatorSession(eng, runner, 2, 12345, rec);
            rec.WriteReplayBootstrap(eng, 12345, cfg, "long-note", "spectator", 2);
            spec.Start();
            while (spec.State == SpectatorState.Running) { spec.Tick(); Thread.Sleep(1); }
            SpectatorSummary.Write(root, spec, cfg, fake, runner);

            Check(fake.CallCount == 6 && runner.NotesSavedThisTurn >= 0,
                "[LONG-NOTE] the scripted match ran through the real runner (" + fake.CallCount + " requests)");
            Check(store.Load("long-note-a", "seat-0") == noteA && store.Load("long-note-a", "seat-1") == noteB,
                "[LONG-NOTE] a 20000-character note is saved whole (not truncated or rejected) and seats are separate");
            var reloaded = new LocalLlmStrategicNoteStore(notePath);
            Check(reloaded.Load("long-note-a", "seat-0") == noteA && reloaded.Load("long-note-a", "seat-1") == noteB
                  && reloaded.Load("long-note-a", "seat-9") == null && reloaded.Load("other-match", "seat-0") == null,
                "[LONG-NOTE] a new store instance reloads the long note byte-for-byte from disk; other seats/matches see none");
            Check(new MemoryLlmStrategicNoteStore().Save("m", "s", noteA, 1),
                "[LONG-NOTE] the in-memory store accepts the same long note");

            string first = fake.Requests[4].User;
            string carried = DemoInspectionExtractor.ExtractBetweenMarkers(first,
                PromptBuilder.StrategicNoteBeginMarker, PromptBuilder.StrategicNoteEndMarker);
            Check(carried == noteA && !first.Contains(PromptBuilder.StrategicNoteOmittedMarker),
                "[LONG-NOTE] the next prompt carries the whole 20000-character note and does not claim an omission");
            string others = fake.Requests[5].User;
            Check(DemoInspectionExtractor.ExtractBetweenMarkers(others, PromptBuilder.StrategicNoteBeginMarker,
                      PromptBuilder.StrategicNoteEndMarker) == noteB
                  && !others.Contains("WEI-NOTE") && !fake.Requests[2].User.Contains("WEI-NOTE")
                  && !fake.Requests[2].User.Contains(PromptBuilder.StrategicNoteBeginMarker),
                "[LONG-NOTE] seat-1 never receives seat-0's note, and sees only its own latest note");

            var weiLive = spec.VisibleNotesForSeat("seat-0");
            var shuLive = spec.VisibleNotesForSeat("seat-1");
            Check(weiLive.Count == 1 && weiLive[0].Text == noteA && weiLive[0].IsValid
                  && shuLive.Count == 1 && shuLive[0].Text == noteB,
                "[LONG-NOTE] the live spectator lists each seat's note in full, only its own");

            string runJsonl = File.ReadAllText(Directory.GetFiles(root, "*.jsonl").First(f => !f.EndsWith("-exchanges.ndjson")));
            Check(runJsonl.Contains(noteA),
                "[LONG-NOTE] the run record keeps the model's whole note reply (no 4000-character cut)");

            string runId = runner.RunId;
            bool resolved = ReplayLoader.TryResolveRunFiles(runId, root, out string rs, out string rj, out string re,
                out string rb, out _);
            Check(resolved, "[LONG-NOTE] the recorded run files resolve");
            if (!resolved) return;
            var replay = new ReplaySession(ReplayLoader.Load(rs, rj, re, runId, rb));
            replay.RunToCompletion();
            var weiReplay = replay.VisibleNotesForSeat("seat-0");
            var shuReplay = replay.VisibleNotesForSeat("seat-1");
            Check(weiReplay.Count == 1 && weiReplay[0].Text == noteA && weiReplay[0].IsValid
                  && weiReplay[0].LinkedToNextPrompt && !weiReplay[0].TrimmedByPromptAssembly
                  && shuReplay.Count == 1 && shuReplay[0].Text == noteB && !shuReplay[0].Text.Contains("WEI-NOTE"),
                "[LONG-NOTE] replay shows the whole note, per seat, linked as carried into the next prompt");
            ReplayFeedEvent noteEvent = replay.EventFeed.First(e => e.IsStrategicNote && e.SeatId == "seat-0");
            Check(noteEvent.RecordedNoteText == noteA && noteEvent.ActionPlainText.Contains(Chars + " chars"),
                "[LONG-NOTE] the replay feed states the full length and carries the full text");
        }
        finally { LlmDelete(root); }
    }

    private static void LongNoteFiniteCapsStillWork()
    {
        // A host that configures a finite cap still gets a rejection (never a silent truncation); zero
        // still means reject, not unlimited.
        foreach (int cap in new[] { 100, 0 })
        {
            var fake = new FakeLlmTransport();
            string tooLong = new string('x', cap == 0 ? 1 : cap + 1);
            fake.EnqueueSuccess(NoteReply(tooLong));
            fake.EnqueueSuccess("{\"type\":\"end_turn\"}");
            var store = new MemoryLlmStrategicNoteStore();
            var cfg = new LlmConfig { Provider = "fake", EnableDeliberation = true, MaxNoteChars = cap,
                MaxRequestsPerTurn = 4, MaxInvalidPerTurn = 3 };
            var runner = new LlmTurnRunner(fake, cfg, null, null, store);
            var host = new LlmHarnessHost(LlmEngineWithGame("cap-game", 17), "seat-a");
            runner.Begin(host, host.Token, "seat-a", 5);
            LlmDrain(runner);
            Check(store.Load("cap-game", "seat-a") == null && runner.NotesSavedThisTurn == 0 && runner.InvalidThisTurn == 1,
                "[LONG-NOTE] max_note_chars=" + cap + " rejects an over-cap note as invalid; nothing is saved or truncated");
        }
        var okFake = new FakeLlmTransport();
        okFake.EnqueueSuccess(NoteReply(new string('y', 100)));
        okFake.EnqueueSuccess("{\"type\":\"end_turn\"}");
        var okStore = new MemoryLlmStrategicNoteStore();
        var okRunner = new LlmTurnRunner(okFake, new LlmConfig { Provider = "fake", EnableDeliberation = true,
            MaxNoteChars = 100, MaxRequestsPerTurn = 4 }, null, null, okStore);
        var okHost = new LlmHarnessHost(LlmEngineWithGame("cap-game", 17), "seat-a");
        okRunner.Begin(okHost, okHost.Token, "seat-a", 5);
        LlmDrain(okRunner);
        Check(okStore.Load("cap-game", "seat-a") == new string('y', 100),
            "[LONG-NOTE] a note exactly at an explicit cap is saved whole");

        // Only a note-shaped reply is exempt from the 16384-character parse bound; any other reply is
        // still bounded.
        var bigFake = new FakeLlmTransport();
        bigFake.EnqueueSuccess("{\"type\":\"end_turn\",\"summary\":\"" + new string('z', 20000) + "\"}");
        bigFake.EnqueueSuccess("{\"type\":\"end_turn\"}");
        var bigRunner = new LlmTurnRunner(bigFake, new LlmConfig { Provider = "fake", EnableDeliberation = true,
            MaxRequestsPerTurn = 4, MaxInvalidPerTurn = 3 }, null, null, new MemoryLlmStrategicNoteStore());
        var bigHost = new LlmHarnessHost(LlmEngineWithGame("cap-game", 17), "seat-a");
        bigRunner.Begin(bigHost, bigHost.Token, "seat-a", 5);
        LlmDrain(bigRunner);
        Check(bigRunner.InvalidThisTurn == 1,
            "[LONG-NOTE] an oversized reply that is not a note is still an invalid reply");
    }

    private static void LongNotePromptBudgetLegacy()
    {
        // The prompt limit (40000) is finite: a saved 60000-character note cannot be sent. It is left out
        // whole, the prompt says exactly that, the turn does not fail, and the note stays saved.
        string note = LongNoteText("BIG", 60000);
        var fake = new FakeLlmTransport();
        fake.EnqueueSuccess(NoteReply(note));
        fake.EnqueueSuccess("{\"type\":\"end_turn\"}");
        var store = new MemoryLlmStrategicNoteStore();
        var cfg = new LlmConfig { Provider = "fake", EnableDeliberation = true, MaxRequestsPerTurn = 4,
            MaxInvalidPerTurn = 3 };
        var runner = new LlmTurnRunner(fake, cfg, null, null, store);
        var host = new LlmHarnessHost(LlmEngineWithGame("budget-game", 17), "seat-a");
        runner.Begin(host, host.Token, "seat-a", 5);
        LlmDrain(runner);
        string second = fake.Requests.Count > 1 ? fake.Requests[1].User : "";
        Check(runner.EndReason != EndReason.PromptTooLarge && fake.Requests.Count == 2
              && store.Load("budget-game", "seat-a") == note,
            "[LONG-NOTE] a note too big for the prompt does not fail the turn, and it stays saved whole");
        Check(runner.LastNoteOmittedChars == 60000 && !second.Contains(PromptBuilder.StrategicNoteBeginMarker)
              && !second.Contains("BIG observed")
              && second.Contains(PromptBuilder.StrategicNoteOmittedMarker) && second.Contains("(60000 characters)")
              && second.Contains("none of it is included"),
            "[LONG-NOTE] the prompt says the 60000-character note was not included, and carries no part of it");

        // A note that fits is carried whole and reported as nothing omitted.
        string fits = LongNoteText("FITS", 6000);
        var fake2 = new FakeLlmTransport();
        fake2.EnqueueSuccess(NoteReply(fits));
        fake2.EnqueueSuccess("{\"type\":\"end_turn\"}");
        var runner2 = new LlmTurnRunner(fake2, cfg, null, null, new MemoryLlmStrategicNoteStore());
        var host2 = new LlmHarnessHost(LlmEngineWithGame("budget-game", 17), "seat-a");
        runner2.Begin(host2, host2.Token, "seat-a", 5);
        LlmDrain(runner2);
        Check(runner2.LastNoteOmittedChars == 0 && DemoInspectionExtractor.ExtractBetweenMarkers(
                  fake2.Requests[1].User, PromptBuilder.StrategicNoteBeginMarker,
                  PromptBuilder.StrategicNoteEndMarker) == fits,
            "[LONG-NOTE] a 6000-character note that fits is carried whole with nothing reported omitted");

        // Replay: the omission is recorded and read back as "not carried", never "carried".
        string root = LlmTempDir("longnote-omit");
        try
        {
            GameEngine eng = BuildPaidShapeEngine(12345, "long-note-omit");
            var rfake = new FakeLlmTransport();
            rfake.EnqueueSuccess(NoteReply(note));
            rfake.EnqueueSuccess("{\"type\":\"end_turn\"}");
            rfake.EnqueueSuccess("{\"type\":\"end_turn\"}");
            var rec = new LlmRunRecorder(root);
            var rrunner = new LlmTurnRunner(rfake, cfg, rec, null, new MemoryLlmStrategicNoteStore());
            var spec = new SpectatorSession(eng, rrunner, 1, 12345, rec);
            rec.WriteReplayBootstrap(eng, 12345, cfg, "long-note-omit", "spectator", 1);
            spec.Start();
            while (spec.State == SpectatorState.Running) { spec.Tick(); Thread.Sleep(1); }
            SpectatorSummary.Write(root, spec, cfg, rfake, rrunner);
            ReplayLoader.TryResolveRunFiles(rrunner.RunId, root, out string rs, out string rj, out string re,
                out string rb, out _);
            var replay = new ReplaySession(ReplayLoader.Load(rs, rj, re, rrunner.RunId, rb));
            replay.RunToCompletion();
            var seat0 = replay.VisibleNotesForSeat("seat-0");
            Check(seat0.Count == 1 && seat0[0].Text == note && seat0[0].TrimmedByPromptAssembly
                  && !seat0[0].LinkedToNextPrompt,
                "[LONG-NOTE] replay shows the whole saved note and says the next prompt did NOT carry it");
        }
        finally { LlmDelete(root); }
    }

    private static void LongNotePromptBudgetRich()
    {
        // Rich-deliberation prompts have a 200000-character ceiling and a CONTEXT COMPLETENESS list.
        string fits = LongNoteText("RICHFIT", 30000);
        string huge = LongNoteText("RICHHUGE", 250000);
        foreach (string note in new[] { fits, huge })
        {
            var fake = new FakeLlmTransport();
            fake.EnqueueSuccess(NoteReply(note), 0, 100, 10);
            fake.EnqueueSuccess("{\"type\":\"end_turn\"}", 0, 100, 10);
            var store = new MemoryLlmStrategicNoteStore();
            var runner = new LlmTurnRunner(fake, LlmConfig.RichDeliberation(), null, null, store);
            var host = new LlmHarnessHost(LlmEngineWithGame("rich-game", 17), "seat-a");
            runner.Begin(host, host.Token, "seat-a", 5);
            LlmDrain(runner);
            bool isHuge = note == huge;
            string first = fake.Requests[0].User;
            string second = fake.Requests.Count > 1 ? fake.Requests[1].User : "";
            Check(first.Contains("The game sets no length limit on a note") && !first.Contains("at most 2000"),
                "[LONG-NOTE] the rich prompt states that the game sets no note limit");
            Check(store.Load("rich-game", "seat-a") == note && runner.EndReason != EndReason.PromptTooLarge,
                "[LONG-NOTE] rich: the " + note.Length + "-character note is saved whole and the turn does not fail");
            if (!isHuge)
                Check(runner.LastNoteOmittedChars == 0
                      && DemoInspectionExtractor.ExtractBetweenMarkers(second, PromptBuilder.StrategicNoteBeginMarker,
                          PromptBuilder.StrategicNoteEndMarker) == note
                      && second.Contains("strategic note: 1 of 1"),
                    "[LONG-NOTE] rich: a note that fits is carried whole and the completeness list says 1 of 1");
            else
                Check(runner.LastNoteOmittedChars == note.Length
                      && !second.Contains(PromptBuilder.StrategicNoteBeginMarker) && !second.Contains("RICHHUGE observed")
                      && second.Contains("strategic note: 0 of 1 (INCOMPLETE)") && second.Contains("none of it is included")
                      && runner.LastContextReportJson.Contains("\"name\":\"strategic note\",\"included\":0,\"available\":1,\"truncated\":true"),
                    "[LONG-NOTE] rich: a note that cannot fit is left out whole and the completeness list and report say 0 of 1");
        }
    }
}
