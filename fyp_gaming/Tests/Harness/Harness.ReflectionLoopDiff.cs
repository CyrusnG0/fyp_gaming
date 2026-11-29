using System;
using System.Collections.Generic;
using System.Linq;
using LuanShi.Engine;

// Last-action account: same-seat before/after views only. Fog probe: a vanished entity is
// "no longer visible", never "destroyed".
internal static partial class Harness
{
    private static Observation LoopObs(string seat, int cp = 5)
        => new Observation { GameId = "g", SeatId = seat, Season = 1, CommandPoints = cp, Prestige = 10 };

    private static ArmyView LoopArmy(string id, string owner, int x, int troops = 1000)
        => new ArmyView { Id = id, Name = id, OwnerSeatId = owner, Troops = troops, X = x, Z = 0, Morale = 100 };

    private static void RunReflectionLoopDiff()
    {
        Section("[LOOP-DIFF] fog-correct last-action account");
        var before = LoopObs("seat-a");
        before.Armies.Add(LoopArmy("mine-1", "seat-a", 2, 1500));
        before.Armies.Add(LoopArmy("enemy-1", "seat-b", 3));
        before.Cities.Add(new CityView { Id = "city-a", Name = "City A", OwnerSeatId = "seat-a", Gold = 100, Food = 50 });
        var after = LoopObs("seat-a", 4);
        after.Armies.Add(LoopArmy("mine-1", "seat-a", 3, 1400));
        after.Armies.Add(LoopArmy("enemy-2", "seat-b", 6, 700));
        after.Cities.Add(new CityView { Id = "city-a", Name = "City A", OwnerSeatId = "seat-a", Gold = 80, Food = 50 });
        LoopDiffResult d = LoopObservationDiff.Render(before, after, "march mine-1 -> (3,0)", true, null);
        string lower = d.Text.ToLowerInvariant();
        Check(d.DiffAvailable && d.Text.Contains("enemy-1") && d.Text.Contains("no longer visible")
              && d.Text.Contains("its state is unknown")
              && !lower.Contains("destroy") && !lower.Contains("killed") && !lower.Contains("defeated")
              && !lower.Contains("eliminat") && !lower.Contains("died"),
            "FOG PROBE: an enemy that left the view is 'no longer visible' with unknown state, never destroyed");
        Check(d.Text.Contains("newly visible: army enemy-2") && !lower.Contains("appeared") && !lower.Contains("created")
              && !lower.Contains("spawn"),
            "an entity only in the later view is 'newly visible', not created");
        Check(d.Text.Contains("army mine-1: moved (2,0) -> (3,0), troops 1500 -> 1400")
              && d.Text.Contains("city City A (city-a): gold 100 -> 80") && d.Text.Contains("command points 5 -> 4"),
            "own changes are reported field by field with before -> after values");
        Check(d.Text.Contains("-> ACCEPTED") && d.Text.EndsWith("Details your view cannot show are unknown."),
            "the account states the engine outcome and that unseen detail is unknown");

        var gone = LoopObs("seat-a");
        gone.Armies.Add(LoopArmy("mine-9", "seat-a", 1));
        LoopDiffResult own = LoopObservationDiff.Render(gone, LoopObs("seat-a"), "attack_army x", true, null);
        Check(own.Text.Contains("no longer in your view; cause unknown") && !own.Text.ToLowerInvariant().Contains("destroy"),
            "an own entity missing from the later view is reported with an unknown cause, not as destroyed");

        Check(LoopObservationDiff.Render(null, after, "x", true, null).Text.Contains("Changes: unknown")
              && !LoopObservationDiff.Render(null, after, "x", true, null).DiffAvailable
              && LoopObservationDiff.Render(LoopObs("seat-b"), after, "x", true, null).Text.Contains("Changes: unknown")
              && LoopObservationDiff.Render(before, null, "x", false, "no").Text.Contains("REJECTED: no"),
            "a missing or other-seat view gives 'unknown' instead of a guess (never compares different seats)");
        Check(LoopObservationDiff.Render(before, before, "x", true, null).Text.Contains("No change in your own view."),
            "an unchanged view says so");

        var big = LoopObs("seat-a");
        var bigAfter = LoopObs("seat-a");
        for (int i = 0; i < 80; i++)
        {
            big.Armies.Add(LoopArmy("a-" + i.ToString("D3"), "seat-a", 1, 100));
            bigAfter.Armies.Add(LoopArmy("a-" + i.ToString("D3"), "seat-a", 2, 90));
        }
        LoopDiffResult bounded = LoopObservationDiff.Render(big, bigAfter, "march", true, null);
        Check(bounded.Text.Length <= LoopObservationDiff.MaxChars && bounded.Truncated
              && bounded.Text.Contains("more changes not shown"),
            "the account is bounded and says when changes were not shown");

        // Engine-driven: a real fog change. The enemy is still in the canonical state afterwards.
        GameEngine engine = Build(31, 3, morale: 100, food: 5000, sight: false);
        engine.State.Factions.Add(new FactionState { SeatId = "seat-b", Name = "Shu", Controller = ControllerType.Human });
        engine.State.Armies.Add(new ArmyState { Id = "army-b-1", Name = "Scout", OwnerSeatId = "seat-b", Troops = 500, X = 1, Z = 0 });
        Observation seen = engine.Observe("seat-a");
        engine.State.FindArmy("army-b-1").X = 9;
        Observation unseen = engine.Observe("seat-a");
        LoopDiffResult fog = LoopObservationDiff.Render(seen, unseen, "end_turn", true, null);
        Check(seen.FindArmy("army-b-1") != null && unseen.FindArmy("army-b-1") == null
              && engine.State.FindArmy("army-b-1") != null
              && fog.Text.Contains("army-b-1") && fog.Text.Contains("no longer visible")
              && !fog.Text.ToLowerInvariant().Contains("destroy"),
            "FOG PROBE (engine): the army left sight but still exists; the account says only 'no longer visible'");

        // Engine-driven: the account matches the canonical before/after state and the engine's events.
        GameEngine e2 = Build(32, 3, morale: 80, food: 5000);
        int token = e2.BeginSeatTurn("seat-a");
        Observation b2 = e2.Observe("seat-a");
        CityState canonBefore = CopyCity(e2.State.FindCity("city-a"));
        ParseResult pr = LlmActionParser.Parse("{\"type\":\"reclaim\",\"target_id\":\"city-a\"}", false, false, false, false, false);
        ValidationResult res = e2.SubmitAs("seat-a", token, LlmActionParser.ToCommand(pr.Action));
        Observation a2 = e2.Observe("seat-a");
        CityState canonAfter = e2.State.FindCity("city-a");
        LoopDiffResult account = LoopObservationDiff.Render(b2, a2, "reclaim city-a", res.Ok, res.Ok ? null : res.Error);
        string cityLine = account.Text.Split('\n').FirstOrDefault(l => l.StartsWith("- city City A")) ?? "";
        bool numbersAgree =
            Agree(cityLine, "food", canonBefore.Food, canonAfter.Food)
            && Agree(cityLine, "gold", canonBefore.Gold, canonAfter.Gold)
            && Agree(cityLine, "morale", canonBefore.Morale, canonAfter.Morale)
            && Agree(cityLine, "population", canonBefore.Population, canonAfter.Population)
            && Agree(cityLine, "garrison", canonBefore.Garrison, canonAfter.Garrison);
        Check(res.Ok && numbersAgree && account.Text.Contains("ACCEPTED"),
            "engine-driven: every city figure in the account equals the engine's canonical before/after state");
        var newEventTypes = a2.Events.Where(ev => b2.Events.All(old => old.Seq != ev.Seq)).Select(ev => ev.EventType).ToList();
        Check(newEventTypes.Count > 0 && newEventTypes.All(t => account.Text.Contains(t)),
            "engine-driven: the new events listed are exactly the seat's own new filtered events");
    }

    private static void RunReflectionLoopMetrics()
    {
        Section("[LOOP-METRIC] note-reference heuristic (offline)");
        string prev = "Hold the river line, then train spearmen before marching north.";
        Check(LoopMetrics.BuildsOnPreviousNote(prev, "Update: still hold the river line then train; enemy unseen.")
              && !LoopMetrics.BuildsOnPreviousNote(prev, "A fresh plan: attack the eastern city immediately.")
              && !LoopMetrics.BuildsOnPreviousNote("", "anything at all goes here today")
              && !LoopMetrics.BuildsOnPreviousNote(prev, "")
              && LoopMetrics.BuildsOnPreviousNote(prev, prev),
            "a THINK note counts as building on the previous one when it repeats a 5-word run of it (heuristic, not proof of use)");
        Check(LoopMetrics.LongestSharedRun(prev, "Update: still hold the river line then train; enemy unseen.") == "hold the river line then train"
              && LoopMetrics.LongestSharedRun(prev, "A fresh plan: attack the eastern city immediately.") == null
              && LoopMetrics.LongestSharedRun("", prev) == null,
            "the overlap behind a note-reference result can be quoted (longest shared word run, or none)");
    }

    private static CityState CopyCity(CityState c) => new CityState
    {
        Id = c.Id, Food = c.Food, Gold = c.Gold, Morale = c.Morale, Population = c.Population, Garrison = c.Garrison,
    };

    // A figure appears as "name A -> B" exactly when the canonical values differ.
    private static bool Agree(string line, string name, int was, int now)
        => was != now ? line.Contains(name + " " + was + " -> " + now) : !line.Contains(name + " ");
}
