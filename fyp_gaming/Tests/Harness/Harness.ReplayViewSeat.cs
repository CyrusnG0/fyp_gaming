using System.IO;
using LuanShi.Engine;

internal static partial class Harness
{
    private static void RunReplayViewSeat()
    {
        Section("[VIEW-SEAT] the followed map belongs to the faction whose step the card shows");
        string dir = null;
        for (string cur = Directory.GetCurrentDirectory(); cur != null && dir == null; cur = Path.GetDirectoryName(cur))
            if (Directory.Exists(Path.Combine(cur, "demo-replays"))) dir = Path.Combine(cur, "demo-replays");
        ReplayOpenResult open = dir == null ? null : ReplayCatalog.Open(ReplayCatalog.PactEarlyVictoryRunId, new[] { dir });
        Check(open != null && open.Ok && open.Session != null, "[VIEW-SEAT] the tracked short-win recording opens");
        if (open == null || !open.Ok || open.Session == null) return;

        ReplaySession s = open.Session;
        s.PauseOnDivergence = false; // CoreCLR float differs from Unity Mono, as in REPLAY-NAV
        Check(ReplayPanelNavigation.FollowViewSeat(s) == s.CurrentSeatId,
            "[VIEW-SEAT] before the first step the view is the seat about to act");

        int steps = 0, mismatches = 0, handovers = 0;
        while (s.StepRequest())
        {
            steps++;
            string shown = s.LastAppliedFeedEvent.SeatId;
            if (ReplayPanelNavigation.FollowViewSeat(s) != shown) mismatches++;
            if (s.CurrentSeatId != shown) handovers++;
        }
        Check(s.IsCompleted && handovers > 0 && mismatches == 0,
            "[VIEW-SEAT] every step views the card's faction, including turn handovers ("
            + mismatches + " mismatches, " + handovers + " handovers, " + steps + " steps)");
    }
}
