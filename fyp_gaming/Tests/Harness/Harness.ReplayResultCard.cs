using System;
using System.Collections.Generic;
using System.IO;
using LuanShi.Engine;

internal static partial class Harness
{
    private static void RrcCheck(bool ok, string name) => Check(ok, "[REPLAY-CARD] " + name);

    private static EventView MakeEventView(int seq, string type, string actorSeatId, Dictionary<string, string> payload)
    {
        var rec = new EventRecord { Seq = seq, EventType = type, ActorSeatId = actorSeatId };
        return new EventView(rec, payload, null, null);
    }

    private static void RunReplayResultCard()
    {
        Section("[REPLAY-CARD] What changed hero card, Season 24/24 header, winner vs Evidence failures, fog & out-of-sight");

        // 1. Direct formatter unit checks: Wei Vanguard moved east, out-of-sight battle, inquiry & memory
        var marchEvents = new List<EventView>
        {
            MakeEventView(10, "army_moved", "seat-0", new Dictionary<string, string>
            {
                ["army_id"] = "army-vanguard",
                ["from"] = "[14,8]",
                ["to"] = "[17,8]",
                ["cost"] = "3",
            })
        };
        ReplayCardResult marchCard = ReplayResultFormatter.Build(
            new ActionCommand { Type = ActionType.March, TargetId = "army-vanguard", ParamA = 17, ParamB = 8 },
            false, false, false, false, null, false, false, null, null, null, null, null, false,
            true, true, true, null, false, false, "seat-0", null, null, marchEvents, null,
            s => s == "seat-0" ? "Wei" : s, _ => "City", id => id == "army-vanguard" ? "Wei Vanguard" : id);
        RrcCheck(marchCard.Tone == ReplayResultTone.March
                 && marchCard.Headline == "Wei Vanguard moved east"
                 && marchCard.Lines.Count >= 1
                 && marchCard.Lines[0].Contains("(14,8)") && marchCard.Lines[0].Contains("(17,8)"),
            "March headline reads 'Wei Vanguard moved east' with origin and destination");

        // 2. Battle leaving defender out of sight (fog): must say 'out of sight', never 'destroyed'
        var beforeOos = new Observation { SeatId = "seat-0" };
        beforeOos.Armies.Add(new ArmyView { Id = "att", Name = "Luoyang Army", OwnerSeatId = "seat-0", X = 18, Z = 8, Troops = 3000 });
        beforeOos.Armies.Add(new ArmyView { Id = "def", Name = "Hanzhong Corps", OwnerSeatId = "seat-1", X = 19, Z = 8, Troops = 1800 });

        var afterOos = new Observation { SeatId = "seat-0" };
        afterOos.Armies.Add(new ArmyView { Id = "att", Name = "Luoyang Army", OwnerSeatId = "seat-0", X = 18, Z = 8, Troops = 2650 });

        var oosEvents = new List<EventView>
        {
            MakeEventView(20, "battle_field", "seat-0", new Dictionary<string, string>
            {
                ["attacker_seat_id"] = "seat-0",
                ["defender_seat_id"] = "seat-1",
                ["attacker_army_id"] = "att",
                ["defender_army_id"] = "def",
                ["attacker_troops_before"] = "3000",
                ["attacker_troops_after"] = "2650",
                ["attacker_losses"] = "350",
                ["defender_troops_before"] = "1800",
                ["defender_troops_after"] = "1100",
                ["defender_losses"] = "700",
                ["outcome"] = "defender_holds",
            })
        };
        ReplayCardResult oosCard = ReplayResultFormatter.Build(
            new ActionCommand { Type = ActionType.AttackArmy, TargetId = "att", ParamA = 19, ParamB = 8 },
            false, false, false, false, null, false, false, null, null, null, null, null, false,
            true, true, true, null, false, false, "seat-0", beforeOos, afterOos, oosEvents, null,
            s => s == "seat-0" ? "Wei" : "Shu", _ => "City",
            id => id == "att" ? "Luoyang Army" : (id == "def" ? "Hanzhong Corps" : id));
        string oosJoined = string.Join(" | ", oosCard.Lines);
        RrcCheck(oosCard.Tone == ReplayResultTone.Battle
                 && oosCard.Headline.Contains("out of sight")
                 && !oosCard.Headline.Contains("destroyed")
                 && oosJoined.Contains("-350") && oosJoined.Contains("-700")
                 && oosJoined.Contains("out of sight"),
            "Fog battle where enemy vanished uses 'out of sight' and shows both troop losses");

        // 3. Real packaged runs checks
        string root = FindRepoRootForDemoReplays();
        if (root == null)
        {
            Console.WriteLine("  [REPLAY-CARD] skipped demo-replays integration checks (demo-replays/ not found)");
            return;
        }

        string prevCwd = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(Path.Combine(root, "fyp_gaming"));
            ReplayPresetSet presets = ReplayCatalog.LoadPresets();

            // Alliance and final plan (ddfb40e2)
            ReplayOpenResult allianceOpen = ReplayCatalog.Open(ReplayCatalog.AllianceFinalPlanRunId, presets.SearchRoots);
            RrcCheck(allianceOpen.Ok && allianceOpen.Session != null, "Alliance run opens cleanly");
            if (!allianceOpen.Ok || allianceOpen.Session == null) return;

            ReplaySession s = allianceOpen.Session;
            s.PauseOnDivergence = false;

            // Season 24/23 fix + StoppedEarlyInRecording false during victory replay
            RrcCheck(s.TotalSeasons == 24, $"Alliance TotalSeasons resolves to 24 instead of 23 (got {s.TotalSeasons})");
            ReplayPanelNavigation.JumpSessionToAppliedRequest(s, 316);
            ReplayFeedEvent evt316 = s.LastAppliedFeedEvent;
            ReplayCardResult c316 = evt316?.CardResultForPerspective(null);
            RrcCheck(c316 != null && c316.Tone == ReplayResultTone.March
                     && c316.Headline == "Luoyang Army moved east"
                     && c316.Lines.Count >= 1
                     && c316.Lines[0].Contains("13,8") && c316.Lines[0].Contains("19,8"),
                $"#316 March shows direction and origin/dest ('{c316?.Headline}' / '{(c316?.Lines.Count > 0 ? c316.Lines[0] : "")}')");

            // #317 Model Memory
            s.StepRequest();
            ReplayFeedEvent evt317 = s.LastAppliedFeedEvent;
            ReplayCardResult c317 = evt317?.CardResultForPerspective(null);
            string j317 = c317 != null ? string.Join(" | ", c317.Lines) : "";
            RrcCheck(c317 != null && c317.Tone == ReplayResultTone.MemorySaved && !c317.BoardChanged
                     && j317.Contains("Board unchanged") && j317.Contains("Saved"),
                "#317 Memory states what was saved and that the board did not change");

            ReplayCardResult c317Masked = evt317?.CardResultForPerspective("seat-1");
            string j317Masked = c317Masked != null ? (c317Masked.Headline + " " + string.Join(" ", c317Masked.Lines)) : "";
            RrcCheck(c317Masked != null && !j317Masked.Contains("PLAN for S24") && c317Masked.Tone == ReplayResultTone.ForeignMasked,
                "#317 locked Shu view masks Wei saved note in CardResult");

            // #324 Field battle destroying Chengdu Army
            ReplayPanelNavigation.JumpSessionToAppliedRequest(s, 323);
            RrcCheck(s.CurrentSeason == 24 && s.TotalSeasons == 24 && !s.StoppedEarlyInRecording,
                $"At #323, Season reads 24/24 and StoppedEarlyInRecording is false (season={s.CurrentSeason}/{s.TotalSeasons})");

            s.StepRequest(); // #324
            ReplayFeedEvent evt324 = s.LastAppliedFeedEvent;
            ReplayCardResult c324 = evt324?.CardResultForPerspective(null);
            string j324 = c324 != null ? string.Join(" | ", c324.Lines) : "";
            RrcCheck(c324 != null && c324.Tone == ReplayResultTone.Battle
                     && c324.AttackerSeatId == "seat-0" && c324.DefenderSeatId == "seat-1"
                     && c324.Headline.Contains("Luoyang Army") && c324.Headline.Contains("Chengdu Army")
                     && (c324.Headline.Contains("destroyed") || j324.Contains("destroyed"))
                     && j324.Contains("-331") && (j324.Contains("-1340") || j324.Contains("-1341")),
                $"#324 Battle names both sides, losses, and routed/destroyed status ('{c324?.Headline}' / '{j324}')");

            // #325 Capture & Victory
            s.StepRequest(); // #325
            ReplayFeedEvent evt325 = s.LastAppliedFeedEvent;
            ReplayCardResult c325 = evt325?.CardResultForPerspective(null);
            RrcCheck(c325 != null && c325.IsCapture && c325.Headline == "Chengdu captured by Wei"
                     && c325.CaptureCityId == "city-shu"
                     && c325.CaptureOldOwnerSeatId == "seat-1" && c325.CaptureOldOwnerName == "Shu"
                     && c325.CaptureNewOwnerSeatId == "seat-0" && c325.CaptureNewOwnerName == "Wei"
                     && c325.CapturePendingHeadline == "Assaulting Chengdu...",
                $"#325 Capture provides headline, faction ids/names, and colour-hold pending headline ('{c325?.Headline}')");

            string winHeader = s.AudienceStatusLabel("Wei", false);
            string heldHeader = s.AudienceStatusLabel("Wei", true);
            string errSummary = s.OriginalRecordingErrorsSummary();
            RrcCheck(winHeader.Contains("Wei won") && !winHeader.Contains("provider failure") && !winHeader.Contains("NOT clean")
                     && heldHeader == "Final assault in progress"
                     && !string.IsNullOrEmpty(errSummary) && errSummary.Contains("provider failure"),
                $"Winner stays prominent in header ('{winHeader}'), held during capture ('{heldHeader}'), while original errors move to Evidence ('{errSummary}')");

            // Contested Wancheng (#2 manual_lookup inquiry)
            ReplayOpenResult wanchengOpen = ReplayCatalog.Open(ReplayCatalog.ContestedWanchengRunId, presets.SearchRoots);
            if (wanchengOpen.Ok && wanchengOpen.Session != null)
            {
                ReplaySession ws = wanchengOpen.Session;
                ws.PauseOnDivergence = false;
                ws.StepRequest(); // #1
                ws.StepRequest(); // #2 manual_lookup
                ReplayCardResult cInq = ws.LastAppliedFeedEvent?.CardResultForPerspective(null);
                string jInq = cInq != null ? string.Join(" | ", cInq.Lines) : "";
                RrcCheck(cInq != null && cInq.Tone == ReplayResultTone.Inquiry && !cInq.BoardChanged
                         && cInq.Headline.Contains("manual") && jInq.Contains("Board unchanged"),
                    $"#2 Inquiry explains what was looked up and that board stayed unchanged ('{cInq?.Headline}')");
            }

            // Genuine replay discrepancy still preserved prominently
            var divSession = new ReplaySession(allianceOpen.Bundle) { PauseOnDivergence = true };
            allianceOpen.Bundle.Requests[0].ObservationHash = "forced-mismatch-hash";
            divSession.StepRequest();
            string divHeader = divSession.AudienceStatusLabel(null, false);
            RrcCheck(divSession.HasGenuineReplayDiscrepancy && divHeader.Contains("mismatch"),
                $"Genuine replay discrepancy warning is preserved in header ('{divHeader}')");
        }
        finally
        {
            Directory.SetCurrentDirectory(prevCwd);
        }
    }
}
