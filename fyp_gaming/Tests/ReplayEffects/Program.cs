using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using LuanShi.Engine;

// Replays the packaged semester recordings step by step, the way the scene does, and checks what the
// presentation planner would show. Headless: no Unity, no network, no model calls. This proves the planner's
// decisions on the real recordings; how long a cue lasts and how it looks is checked in the scene.
internal static partial class Program
{
    private const string Pact = "run-20261130155425779-38a4f5e9";
    private const string Alliance = "run-20261130164803769-ddfb40e2";
    private static int failures;

    private static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
        if (!ok) failures++;
    }

    private static int Main(string[] args)
    {
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        string runs = args.Length > 0 ? args[0] : FindRuns();
        Console.WriteLine("runs: " + runs);
        PactAndEarlyVictory(runs);
        AllianceAndFinalPlan(runs);
        if (args.Length > 1 && args[1] == "index") { Index(runs, Alliance); Index(runs, Pact); return 0; }
        CaptureEvidence(runs);
        FogCases(runs);
        PlaybackNavigation(runs);
        Console.WriteLine(failures == 0 ? "ALL REPLAY EFFECT CHECKS PASSED" : failures + " CHECK(S) FAILED");
        return failures == 0 ? 0 : 1;
    }

    private static string FindRuns()
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !Directory.Exists(Path.Combine(dir, "demo-replays"))) dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir ?? ".", "demo-replays");
    }

    /// <summary>The shipped scene's hex grid, exported once; a recording replays on the scene's own terrain.</summary>
    private static MapData DemoMap()
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Harness", "demo-map.json"))) dir = Path.GetDirectoryName(dir);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "Harness", "demo-map.json")));
        JsonElement root = doc.RootElement;
        int width = root.GetProperty("width").GetInt32(), height = root.GetProperty("height").GetInt32();
        var map = new MapData { Width = width, Height = height, Walkable = new bool[width * height], Cost = new int[width * height], Neighbors = new int[width * height][] };
        for (int i = 0; i < map.Cost.Length; i++) map.Cost[i] = 1;
        foreach (JsonElement node in root.GetProperty("nodes").EnumerateArray())
        {
            int x = node.GetProperty("x").GetInt32(), z = node.GetProperty("z").GetInt32();
            map.Walkable[map.Index(x, z)] = node.GetProperty("walkable").GetBoolean();
            map.Cost[map.Index(x, z)] = node.GetProperty("cost").GetInt32();
        }
        foreach (JsonProperty pair in root.GetProperty("neighbors").EnumerateObject())
        {
            string[] parts = pair.Name.Split(',');
            var list = new List<int>();
            foreach (JsonElement n in pair.Value.EnumerateArray()) list.Add(map.Index(n[0].GetInt32(), n[1].GetInt32()));
            map.Neighbors[map.Index(int.Parse(parts[0]), int.Parse(parts[1]))] = list.ToArray();
        }
        return map;
    }

    private static ReplaySession Open(string runs, string runId)
    {
        ReplayOpenResult open = ReplayCatalog.Open(runId, new[] { runs }, DemoMap());
        if (!open.Ok) throw new Exception("cannot open " + runId + ": " + open.Message);
        // Observation hashes are serialised text; this runtime prints some numbers differently from the Unity
        // Mono runtime the recordings were verified on, so a hash difference must not stop the walk here.
        // The engine decisions are still compared: see the action-mismatch check in each case.
        open.Session.PauseOnDivergence = false;
        return open.Session;
    }

    /// <summary>
    /// Steps a recording to the end the way the scene does (a sync after each request, from the seat the
    /// scene is showing) and returns what each request would have shown, keyed by request number.
    /// <paramref name="fixedSeat"/> pins the viewer; null follows the replay's acting seat like the scene.
    /// </summary>
    private static Dictionary<int, List<ReplayEffect>> Walk(ReplaySession session, string fixedSeat)
    {
        var shown = new Dictionary<int, List<ReplayEffect>>();
        string view = fixedSeat ?? SeatRotation.FirstSeat(session.Engine.State);
        ReplayBoardSnapshot before = ReplayBoardSnapshot.Capture(session.Engine, session.Engine.Observe(view), view);
        while (!session.IsCompleted)
        {
            int number = session.CurrentRequestIndex + 1;
            if (!session.StepRequest())
            {
                Console.WriteLine("  (stopped at request " + number + ": diverged=" + session.HasDivergence + " " + session.DivergenceSummary + ")");
                break;
            }
            if (fixedSeat == null && !string.IsNullOrEmpty(session.CurrentSeatId)) view = session.CurrentSeatId;
            Observation obs = session.Engine.Observe(view);
            shown[number] = ReplayEffectPlanner.Plan(before, session.Engine, obs, view);
            before = ReplayBoardSnapshot.Capture(session.Engine, obs, view);
        }
        return shown;
    }

    private static void Dump(string title, Dictionary<int, List<ReplayEffect>> shown, int from, int to)
    {
        Console.WriteLine(title);
        for (int n = from; n <= to; n++)
        {
            if (!shown.TryGetValue(n, out var list)) { Console.WriteLine("  request " + n + ": (not stepped)"); continue; }
            Console.WriteLine("  request " + n + ": " + (list.Count == 0 ? "(none)" : ""));
            foreach (ReplayEffect e in list) Console.WriteLine("      " + e);
        }
    }

    private static bool Has(Dictionary<int, List<ReplayEffect>> shown, int request, ReplayEffectKind kind)
    {
        if (!shown.TryGetValue(request, out var list)) return false;
        foreach (ReplayEffect e in list) if (e.Kind == kind) return true;
        return false;
    }

    /// <summary>Lists which request shows which cue, to choose clip start points. Not a check.</summary>
    private static void Index(string runs, string runId)
    {
        ReplaySession s = Open(runs, runId);
        var shown = Walk(s, null);
        Console.WriteLine("== cue index " + runId + " ==");
        foreach (var kv in new SortedDictionary<int, List<ReplayEffect>>(shown))
            foreach (ReplayEffect e in kv.Value)
                if (e.Kind != ReplayEffectKind.March || e.Retreat || e.Occupy)
                    Console.WriteLine("  req " + kv.Key + ": " + e);
    }

    private static void PactAndEarlyVictory(string runs)
    {
        Console.WriteLine("== Pact and early victory ==");
        ReplaySession s = Open(runs, Pact);
        var shown = Walk(s, null);
        Dump("requests 59-61", shown, 59, 61);
        Check(s.IsCompleted && s.Engine.State.WinnerSeatId != null, "recording completes with a winner");
        Check(s.ActionOutcomeMismatches == 0, "every recorded order has the same outcome in this walk (" + s.ActionOutcomeMismatches + " differ)");
        Check(Has(shown, 61, ReplayEffectKind.Clash), "request 61 shows the assault");
        Check(Has(shown, 61, ReplayEffectKind.CityFall), "request 61 shows the city falling");
        bool march = false;
        for (int n = 55; n <= 61; n++) if (Has(shown, n, ReplayEffectKind.March)) march = true;
        Check(march, "an army march is shown in the run-up to the capture");
    }

    private static void AllianceAndFinalPlan(string runs)
    {
        Console.WriteLine("== Alliance and final plan ==");
        ReplaySession s = Open(runs, Alliance);
        var shown = Walk(s, null);
        Dump("requests 324-325", shown, 324, 325);
        Check(s.IsCompleted && s.Engine.State.WinnerSeatId != null, "recording completes with a winner");
        Check(s.ActionOutcomeMismatches == 0, "every recorded order has the same outcome in this walk (" + s.ActionOutcomeMismatches + " differ)");
        Check(Has(shown, 324, ReplayEffectKind.Clash), "request 324 shows the field battle");
        Check(Has(shown, 324, ReplayEffectKind.Defeat), "request 324 shows the destroyed army");
        Check(Has(shown, 325, ReplayEffectKind.CityFall), "request 325 shows the city falling");
    }

    /// <summary>The final-position check must accept the engine's move onto a captured city and still catch a wrong position.</summary>
    private static void CaptureEvidence(string runs)
    {
        Console.WriteLine("== Capture-position check ==");
        foreach (string runId in new[] { Pact, Alliance })
        {
            ReplaySession s = Open(runs, runId);
            Walk(s, null);
            ReplayComparisonReport report = s.FinalReport;
            string seat = s.Engine.State.WinnerSeatId;
            var captors = new List<ReplayPositionCheck>();
            foreach (ReplayPositionCheck pc in report.PositionChecks)
                if (pc.EntityKind == "army" && pc.VerificationBasis != null && pc.VerificationBasis.StartsWith("recorded capture", StringComparison.Ordinal))
                    captors.Add(pc);
            bool anyMismatch = false;
            foreach (ReplayPositionCheck pc in report.PositionChecks) if (pc.VerifiedByLogs && !pc.Matched) anyMismatch = true;
            Console.WriteLine("  " + runId + ": capture-verified armies=" + captors.Count + " any position mismatch=" + anyMismatch);
            Check(captors.Count == 1 && captors[0].Matched, runId + ": the capturing army is verified on the city tile from recorded evidence");
            Check(!anyMismatch, runId + ": no position check is reported as a mismatch");

            // A genuine wrong position: put that army on any other hex and rebuild the report.
            ArmyState army = s.Engine.State.FindArmy(captors[0].EntityId);
            int rightX = army.X, rightZ = army.Z;
            army.X = rightX - 1; army.Z = rightZ;
            Rebuild(s);
            bool caught = false;
            foreach (ReplayPositionCheck pc in s.FinalReport.PositionChecks)
                if (pc.EntityId == army.Id && !pc.Matched && pc.VerifiedByLogs) caught = true;
            Check(caught, runId + ": an army on the wrong hex is still reported as a mismatch");
            // And one that stayed on its approach hex (the assault 'did not move in'): the old, real fault.
            army.X = rightX; army.Z = rightZ;
        }
    }

    private static void Rebuild(ReplaySession s)
        => typeof(ReplaySession).GetMethod("GenerateComparisonReport", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(s, null);

    private static void FogCases(string runs)
    {
        Console.WriteLine("== Fog ==");
        // Watch the recording from each faction in turn. A faction must never be shown a defeat for an army it
        // could not see, nor a march for an army outside its observation; an army that only leaves view is
        // OutOfSight, never Defeat.
        string[] seats = new List<string>(SeatRotation.PlayOrder(Open(runs, Alliance).Engine.State)).ToArray();
        int leaks = 0, outOfSight = 0, defeats = 0, defeatOfUnseen = 0;
        foreach (string seat in seats)
        {
            ReplaySession probe = Open(runs, Alliance);
            ReplayBoardSnapshot before = ReplayBoardSnapshot.Capture(probe.Engine, probe.Engine.Observe(seat), seat);
            while (!probe.IsCompleted && probe.StepRequest())
            {
                Observation obs = probe.Engine.Observe(seat);
                foreach (ReplayEffect e in ReplayEffectPlanner.Plan(before, probe.Engine, obs, seat))
                {
                    if (e.Kind == ReplayEffectKind.OutOfSight) outOfSight++;
                    if (e.Kind == ReplayEffectKind.Defeat)
                    {
                        defeats++;
                        bool seen = before.Armies.TryGetValue(e.ArmyId, out var snap) && (snap.Visible || snap.OwnerSeatId == seat);
                        if (!seen) defeatOfUnseen++;
                    }
                    if (e.Kind == ReplayEffectKind.March && obs.FindArmy(e.ArmyId) == null) leaks++;
                }
                before = ReplayBoardSnapshot.Capture(probe.Engine, obs, seat);
            }
        }
        Console.WriteLine("  (" + seats.Length + " viewers: " + defeats + " defeat cue(s), " + outOfSight + " out-of-sight cue(s))");
        Check(leaks == 0, "no march cue is drawn for an army outside the viewer's observation");
        Check(defeatOfUnseen == 0, "no defeat cue is drawn for an army the viewer could not see");
        Check(outOfSight > 0, "armies that leave a viewer's sight are cued as out of sight, not as defeated");
    }
}
