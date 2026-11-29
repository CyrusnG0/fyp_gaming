using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using LuanShi.Engine;

// Both LLM seats through the real spectator: stage cycle, note delivery/isolation/omission,
// recording, replay, and the flag-off sequence.
internal static partial class Harness
{
    private static string LoopSeatOf(LlmRequest r)
    {
        // The acting seat is the one named at the head of the observation (every observation also
        // lists both factions further down).
        Match m = Regex.Match(r.User, "\"game_id\":\"[^\"]*\",\"seat_id\":\"(seat-\\d)\"");
        return m.Success ? m.Groups[1].Value : "?";
    }

    private static string LoopSeasonOf(LlmRequest r)
    {
        Match m = Regex.Match(r.User, "\"season\":(\\d+)");
        return m.Success ? m.Groups[1].Value : "?";
    }

    // Report aid (fake provider only): the per-request stage ledger and each turn's loop_turn summary.
    // Written only when LUANSHI_LOOP_SAMPLE_OUT names a directory.
    private static void WriteLoopSampleLedger(LoopFixtureTransport transport, string records, string runDir)
    {
        string outDir = Environment.GetEnvironmentVariable("LUANSHI_LOOP_SAMPLE_OUT");
        if (string.IsNullOrEmpty(outDir)) return;
        Directory.CreateDirectory(outDir);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("FAKE PROVIDER LEDGER (scripted infrastructure rehearsal, not model behavior)");
        for (int i = 0; i < transport.Seen.Count; i++)
            sb.AppendLine("request " + (i + 1) + "  " + LoopSeatOf(transport.Seen[i]) + "  season " + LoopSeasonOf(transport.Seen[i])
                + "  stage " + transport.Stages[i].ToUpperInvariant() + "  (fake usage: 100 in / 20 out)");
        foreach (string line in records.Split('\n'))
        {
            int at = line.IndexOf("\"loop_turn\":", StringComparison.Ordinal);
            int seat = line.IndexOf("\"seat_id\":\"", StringComparison.Ordinal);
            if (at < 0 || seat < 0) continue;
            sb.AppendLine("turn_end " + line.Substring(seat, 24).Split(',')[0] + "  end_reason="
                + Regex.Match(line, "\"end_reason\":\"(\\w+)\"").Groups[1].Value + "  " + line.Substring(at));
        }
        File.WriteAllText(Path.Combine(outDir, "loop-sample-ledger.txt"), sb.ToString());
        string copy = Path.Combine(outDir, "run");
        Directory.CreateDirectory(copy);
        foreach (string f in Directory.GetFiles(runDir)) File.Copy(f, Path.Combine(copy, Path.GetFileName(f)), true);
    }

    private static string LoopStageBlock(string prompt, string stage)
    {
        Match m = Regex.Match(prompt, "TURN STAGE: " + stage + "\\..*?\\n(?=\\S)", RegexOptions.Singleline);
        return m.Success ? m.Value : null;
    }

    private static LlmResponse LoopSeatScript(int i, string stage, LlmRequest req)
    {
        string seat = LoopSeatOf(req), season = LoopSeasonOf(req);
        switch (stage)
        {
            case "think": return LNote("TN-" + seat + "-" + season);
            case "close": return seat == "seat-0" ? LNote("CN-" + seat + "-" + season) : LEnd();
            default: return seat == "seat-0" ? LOrder("train", "city-wei") : LEnd();
        }
    }

    private static void RunReflectionLoopSpectator()
    {
        Section("[LOOP-SPEC] both seats, two seasons, recording and replay");
        string dir = LlmTempDir("loop-spec");
        try
        {
            var engine = new GameEngine(5151, "loop-spec", BalanceProfile.Standard);
            engine.State.Map = DemoMapWithAllNeighborArrays();
            CompactScenario.FourFrontiers.Apply(engine);
            engine.BeginSeason();
            var log = new List<string>();
            var transport = new LoopFixtureTransport(log) { Script = LoopSeatScript };
            LlmConfig cfg = LoopConfig(c => c.MaxActionsPerTurn = 1);
            var recorder = new LlmRunRecorder(dir);
            var runner = new LlmTurnRunner(transport, cfg, recorder);
            var spectator = new SpectatorSession(engine, runner, 2, 5151, recorder);
            recorder.WriteReplayBootstrap(engine, 5151, cfg, "loop-check", "spectator", 2);
            spectator.Start();
            for (int n = 0; spectator.State == SpectatorState.Running && n < 20000; n++)
            { spectator.Tick(); Thread.Sleep(1); }
            SpectatorSummary.Write(dir, spectator, cfg, transport, runner);

            var bySeat = new Dictionary<string, List<string>> { { "seat-0", new List<string>() }, { "seat-1", new List<string>() } };
            for (int i = 0; i < transport.Seen.Count; i++)
                bySeat[LoopSeatOf(transport.Seen[i])].Add(transport.Stages[i]);
            string expectSeq = "think,act,close,think,act,close";
            Check(spectator.State == SpectatorState.Completed && transport.Seen.Count == 12
                  && string.Join(",", bySeat["seat-0"]) == expectSeq && string.Join(",", bySeat["seat-1"]) == expectSeq,
                "both LLM seats run identical THINK -> ACT -> CLOSE cycles over two seasons (12 counted requests)");

            string think0 = null, think1 = null;
            for (int i = 0; i < transport.Seen.Count; i++)
            {
                if (transport.Stages[i] != "think") continue;
                string block = LoopStageBlock(transport.Seen[i].User, "THINK");
                if (LoopSeatOf(transport.Seen[i]) == "seat-0" && think0 == null) think0 = block;
                if (LoopSeatOf(transport.Seen[i]) == "seat-1" && think1 == null) think1 = block;
            }
            Check(think0 != null && think0 == think1 && cfg.ExperimentSettingsJson() == cfg.ExperimentSettingsJson()
                  && runner.DeliberationBudget.Seats.Count == 2
                  && runner.DeliberationBudget.Seats.Select(s => s.Requests).Distinct().Count() == 1,
                "fairness symmetry: identical stage prompt text and identical per-seat request totals for both seats");

            bool isolated = true;
            for (int i = 0; i < transport.Seen.Count; i++)
            {
                string seat = LoopSeatOf(transport.Seen[i]), other = seat == "seat-0" ? "seat-1" : "seat-0";
                if (transport.Seen[i].User.Contains("N-" + other + "-")) isolated = false;
            }
            Check(isolated, "seat isolation: neither seat's THINK or CLOSE note ever appears in the other seat's prompts");

            LlmRequest s2think0 = transport.Seen.Where((r, i) => transport.Stages[i] == "think" && LoopSeatOf(r) == "seat-0"
                && LoopSeasonOf(r) == "2").First();
            LlmRequest s2think1 = transport.Seen.Where((r, i) => transport.Stages[i] == "think" && LoopSeatOf(r) == "seat-1"
                && LoopSeasonOf(r) == "2").First();
            Check(s2think0.User.Contains("CN-seat-0-1") && !s2think0.User.Contains("TN-seat-0-1")
                  && s2think1.User.Contains("TN-seat-1-1"),
                "note replacement and delivery: season-2 THINK carries the latest note (close note, or THINK note when CLOSE saved none)");

            string records = LoopReadAll(dir);
            Check(Regex.Matches(records, "\"closing\":\\{\"attempted\":true,\"outcome\":\"completed\"").Count == 2
                  && Regex.Matches(records, "\"outcome\":\"completed_no_note\"").Count == 2
                  && Regex.Matches(records, "\"loop_turn\":").Count == 4
                  && records.Contains("\"previous_note_delivered_at_think\":true"),
                "turn records: 2 completed and 2 completed-no-note closes, 4 loop_turn summaries, delivery true at later THINK");

            string summaryFile = Directory.GetFiles(dir).FirstOrDefault(f => f.Contains("summary"));
            string summaryText = summaryFile == null ? "" : File.ReadAllText(summaryFile);
            string recordHash = Regex.Match(records, "\"schema_hash\":\"([0-9a-f]+)\"").Groups[1].Value;
            string recordVersion = Regex.Match(records, "\"prompt_version\":\"([^\"]+)\"").Groups[1].Value;
            Check(recordVersion.EndsWith("+loop-1") && summaryText.Contains(recordVersion)
                  && recordHash.Length > 0 && summaryText.Contains(recordHash)
                  && Directory.GetFiles(dir, "*bootstrap.json").Any(f => File.ReadAllText(f).Contains("\"reflection_loop\":true")),
                "prompt identity: records, run summary and replay bootstrap agree on the loop version, schema hash and flag");
            WriteLoopSampleLedger(transport, records, dir);
            var opened = ReplayCatalog.Open(runner.RunId, new[] { dir }, DemoMapWithAllNeighborArrays());
            if (opened.Ok) opened.Session.RunToCompletion();
            Check(opened.Ok && opened.Session.IsCompleted && !opened.Session.HasDivergence
                  && opened.Session.ObservationHashesMatched == 12 && opened.Session.ActionOutcomeMismatches == 0
                  && opened.Session.VoluntaryEndTurnsReplayed == opened.Session.ExpectedVoluntaryEndTurns,
                "recording and replay round trip: 12/12 observations match, no outcome mismatch, CLOSE after end_turn replays");
        }
        finally { LlmDelete(dir); }

        string offDir = LlmTempDir("loop-off");
        try
        {
            var engine = new GameEngine(5151, "loop-off", BalanceProfile.Standard);
            engine.State.Map = DemoMapWithAllNeighborArrays();
            CompactScenario.FourFrontiers.Apply(engine);
            engine.BeginSeason();
            var transport = new LoopFixtureTransport(new List<string>()) { Script = LoopSeatScript };
            LlmConfig cfg = LoopConfig(c => { c.MaxActionsPerTurn = 1; c.EnableReflectionLoop = false; });
            var recorder = new LlmRunRecorder(offDir);
            var runner = new LlmTurnRunner(transport, cfg, recorder);
            var spectator = new SpectatorSession(engine, runner, 2, 5151, recorder);
            recorder.WriteReplayBootstrap(engine, 5151, cfg, "loop-off", "spectator", 2);
            spectator.Start();
            for (int n = 0; spectator.State == SpectatorState.Running && n < 20000; n++)
            { spectator.Tick(); Thread.Sleep(1); }
            string rec = LoopReadAll(offDir);
            bool clean = transport.Seen.All(r => !r.User.Contains("TURN STAGE") && !r.User.Contains("LAST ACTION RESULT")
                                                 && !r.System.Contains("REFLECTION LOOP") && !r.User.Contains("+loop-"));
            Check(spectator.State == SpectatorState.Completed && transport.Seen.Count == 4 && clean
                  && !rec.Contains("\"loop\"") && !rec.Contains("loop_turn") && !rec.Contains("reflection"),
                "flag OFF: no THINK, no CLOSE, no account header, no loop record field; same request sequence as before");
        }
        finally { LlmDelete(offDir); }

        Section("[LOOP-NOTE] a saved note that does not fit is disclosed, not claimed delivered");
        var om = RunLoop(c => c.MaxPromptChars = 60000, (i, s, r) =>
            s == "think" ? LNote("fresh note") : s == "close" ? LNote("closing") : LEnd(),
            new string('x', 90000), record: true);
        try
        {
            string rec = om.Records();
            Check(om.Transport.Seen.Count >= 1 && om.Transport.Seen[0].User.Contains("did not fit this")
                  && !om.Transport.Seen[0].User.Contains(new string('x', 200))
                  && rec.Contains("\"note_present\":true,\"note_delivered\":false,\"note_omitted_chars\":90000"),
                "an oversized earlier note is omitted with a notice at THINK and the record says it was not delivered");
        }
        finally { if (om.Dir != null) LlmDelete(om.Dir); }
    }
}
