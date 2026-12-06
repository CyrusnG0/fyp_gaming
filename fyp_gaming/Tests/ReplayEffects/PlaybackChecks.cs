using System;
using System.Collections.Generic;
using LuanShi.Engine;

// Season navigation and the assault framing hexes, on the real recordings. Headless: no Unity, no network.
internal static partial class Program
{
    private static void PlaybackNavigation(string runs)
    {
        Console.WriteLine("== playback navigation");
        foreach (string run in new[] { Pact, Alliance })
        {
            ReplaySession s = Open(runs, run);
            // The season a request belongs to must be the season the session reports once the one before it is applied.
            int rollMismatches = 0, seasons = 0, lastSeason = 0;
            var firstApplied = new Dictionary<int, int>();   // season -> applied count at which the session reports it
            firstApplied[s.CurrentSeason] = 0;
            while (!s.IsCompleted)
            {
                int next = s.CurrentRequestIndex;
                if (next < s.TotalRequests)
                {
                    int recorded = s.Bundle.Requests[next].Season;
                    if (recorded != s.CurrentSeason && next > 0 && s.Bundle.Requests[next - 1].Season == s.CurrentSeason) rollMismatches++;
                }
                if (!s.StepRequest()) break;
                if (!firstApplied.ContainsKey(s.CurrentSeason)) firstApplied[s.CurrentSeason] = s.CurrentRequestIndex;
            }
            foreach (int k in firstApplied.Keys) { seasons++; lastSeason = Math.Max(lastSeason, k); }
            Console.WriteLine($"  {run}: seasons seen {seasons}, last {lastSeason}, completed={s.IsCompleted}, requests={s.TotalRequests}, rollMismatches={rollMismatches}");

            // Previous season from the end lands on the start of the season before the last one, and Next lands back.
            Check(!ReplayPlaybackNavigation.CanGoToPreviousSeason(Open(runs, run)), run + ": Previous season is disabled in season one");
            int prev = ReplayPlaybackNavigation.PreviousSeason(s);
            Check(prev == s.CurrentSeason - 1, run + ": previous season of " + s.CurrentSeason + " is " + prev);
            int at = ReplayPlaybackNavigation.JumpToSeasonStart(s, prev);
            Check(s.CurrentSeason == prev && !s.IsCompleted && !s.IsPlaying, run + ": jump lands at the start of season " + prev + " paused (applied " + at + ")");
            Check(firstApplied.TryGetValue(prev, out int want) && want == at, run + ": the jump target equals where a forward walk first reported season " + prev + " (" + at + ")");
            Check(s.EventFeed.Count == at, run + ": the event feed was rebuilt to the jump point (" + s.EventFeed.Count + ")");
            // Step the rest of that season and confirm the next season starts exactly where the forward walk said.
            int target = s.CurrentSeason;
            while (!s.IsCompleted && s.CurrentSeason == target) if (!s.StepRequest()) break;
            Check(firstApplied.TryGetValue(prev + 1, out int want2) && want2 == s.CurrentRequestIndex, run + ": playing out season " + prev + " stops at the start of season " + s.CurrentSeason);
        }

        ReplaySession a = Open(runs, Alliance);
        ReplayPanelNavigation.JumpSessionToAppliedRequest(a, ReplayPanelNavigation.BeforeFieldAttackCueAppliedRequest);
        Console.WriteLine($"  before-attack cue: applied {a.CurrentRequestIndex}, season {a.CurrentSeason}, seat {a.CurrentSeatId}");
        for (int i = a.CurrentRequestIndex; i < Math.Min(a.TotalRequests, a.CurrentRequestIndex + 4); i++)
            Console.WriteLine($"    next #{a.Bundle.Requests[i].TotalRequests} S{a.Bundle.Requests[i].Season} {a.Bundle.Requests[i].SeatId} {a.Bundle.Requests[i].CommandJson}");
        // Fog: the framing never includes what the viewed seat cannot see.
        Observation clear = a.Engine.Observe("seat-0");
        Check(ReplayPlaybackNavigation.UpcomingAssaultHexes(a, clear).Count == 2, "a viewer who sees both frames the attacker (19,8) and Chengdu (20,8)");
        Observation noCity = a.Engine.Observe("seat-0");
        noCity.Cities.RemoveAll(c => c.X == 20 && c.Z == 8);
        noCity.Armies.RemoveAll(x => x.X == 20 && x.Z == 8);   // the field army standing in the city
        List<KeyValuePair<int, int>> onlyArmy = ReplayPlaybackNavigation.UpcomingAssaultHexes(a, noCity);
        Check(onlyArmy.Count == 1 && onlyArmy[0].Key == 19, "a viewer who cannot see Chengdu or its field army is not pointed at them");
        Observation blind = a.Engine.Observe("seat-0");
        blind.Cities.RemoveAll(c => c.X == 20 && c.Z == 8);
        blind.Armies.RemoveAll(x => x.X == 20 && x.Z == 8);
        blind.Armies.RemoveAll(x => x.Id == "army-seat-0-3");
        Check(ReplayPlaybackNavigation.UpcomingAssaultHexes(a, blind).Count == 0, "a viewer who sees neither is given nothing to frame");
        foreach (string seat in new[] { "seat-0", "seat-1" })
        {
            Observation view = a.Engine.Observe(seat);
            List<KeyValuePair<int, int>> hexes = ReplayPlaybackNavigation.UpcomingAssaultHexes(a, view);
            Console.WriteLine($"  {seat} sees assault hexes: " + string.Join(" ", hexes.ConvertAll(h => $"({h.Key},{h.Value})")));
            foreach (CityView c in view.Cities) Console.WriteLine($"    {seat} city {c.Name} ({c.X},{c.Z}) owner {c.OwnerSeatId}");
            foreach (ArmyView ar in view.Armies) Console.WriteLine($"    {seat} army {ar.Id} ({ar.X},{ar.Z}) owner {ar.OwnerSeatId}");
        }
    }
}
