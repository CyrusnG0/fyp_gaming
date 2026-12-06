using System;
using System.Collections.Generic;
using System.IO;
using LuanShi.Engine;

internal static partial class Harness
{
    private static void RpnCheck(bool ok, string name) => Check(ok, "[REPLAY-NAV] " + name);

    private static string FindRepoRootForDemoReplays()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            string dir = start;
            for (int i = 0; i < 10 && dir != null; i++)
            {
                if (Directory.Exists(Path.Combine(dir, "demo-replays"))) return dir;
                dir = Path.GetDirectoryName(dir);
            }
        }
        return null;
    }

    private static void RunReplayPanelNav()
    {
        Section("[REPLAY-NAV] audience labels, Model Memory, demo cues (#317/#324), playback & run switching");

        string root = FindRepoRootForDemoReplays();
        if (root == null)
        {
            Console.WriteLine("  [REPLAY-NAV] skipped demo-replays lookup checks (demo-replays/ not found)");
            return;
        }

        string prevCwd = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(Path.Combine(root, "fyp_gaming"));

            // 1. Named discovery & presets without needing install.ps1 or LUANSHI_RUNS_DIR
            ReplayPresetSet presets = ReplayCatalog.LoadPresets();
            List<ReplayPreset> ordered = ReplayPanelNavigation.BuildOrderedChooserPresets(presets);
            RpnCheck(ordered.Count >= 4
                     && ordered[0].Name == ReplayCatalog.AllianceFinalPlanName
                     && ordered[0].RunId == ReplayCatalog.AllianceFinalPlanRunId,
                "Alliance and final plan appears first by name in the chooser presets");

            RpnCheck(ReplayCatalog.ResolveMatchDisplayName(ReplayCatalog.AllianceFinalPlanRunId, presets) == "Alliance and final plan"
                     && ReplayCatalog.ResolveMatchDisplayName(ReplayCatalog.PactEarlyVictoryRunId, presets) == "Pact and early victory"
                     && ReplayCatalog.ResolveMatchDisplayName(ReplayCatalog.ContestedWanchengRunId, presets) == "Contested Wancheng"
                     && ReplayCatalog.ResolveMatchDisplayName(ReplayCatalog.TreatyAttackRunId, presets) == "Treaty & Attack",
                "ResolveMatchDisplayName resolves friendly names for all curated matches and Treaty & Attack");

            ReplayOpenStatus allianceProbe = ReplayCatalog.Probe(ReplayCatalog.AllianceFinalPlanRunId, presets.SearchRoots, out _);
            ReplayOpenStatus pactProbe = ReplayCatalog.Probe(ReplayCatalog.PactEarlyVictoryRunId, presets.SearchRoots, out _);
            ReplayOpenStatus wanchengProbe = ReplayCatalog.Probe(ReplayCatalog.ContestedWanchengRunId, presets.SearchRoots, out _);
            RpnCheck(allianceProbe == ReplayOpenStatus.Ready
                     && pactProbe == ReplayOpenStatus.Ready
                     && wanchengProbe == ReplayOpenStatus.Ready,
                "All three packaged semester replays resolve directly from demo-replays/ without extra setup");

            // 2. Model Memory label & helper text
            RpnCheck(ReplayPanelNavigation.ModelMemoryTabLabel == "Model Memory"
                     && ReplayPanelNavigation.ModelMemoryHelperText == "What this faction saved for its next turn.",
                "Model Memory tab label and helper text match requested wording");

            // 3. Open Alliance and final plan and verify demo cues + labels + zero prompt/hash/token leaks
            ReplayOpenResult allianceOpen = ReplayCatalog.Open(ReplayCatalog.AllianceFinalPlanRunId, presets.SearchRoots);
            RpnCheck(allianceOpen.Ok && allianceOpen.Session != null,
                "Alliance and final plan opens cleanly through ReplayCatalog (" + allianceOpen.Message + ")");
            if (!allianceOpen.Ok) return;

            IReadOnlyList<ReplayDemoCue> cues = ReplayPanelNavigation.DemoCuesForRun(allianceOpen.Bundle);
            RpnCheck(cues.Count == 2
                     && cues[0].AppliedRequestTarget == 317
                     && cues[0].ButtonLabel.Contains("317")
                     && cues[1].AppliedRequestTarget == 323
                     && cues[1].ButtonLabel.Contains("324"),
                "Alliance and final plan exposes the #317 closing plan cue and pre-#324 field attack cue");

            // Non-Alliance runs do not expose #317/#324 shortcuts
            ReplayOpenResult pactOpen = ReplayCatalog.Open(ReplayCatalog.PactEarlyVictoryRunId, presets.SearchRoots);
            RpnCheck(pactOpen.Ok && ReplayPanelNavigation.DemoCuesForRun(pactOpen.Bundle).Count == 0,
                "Other replays switch cleanly and do not show Alliance-specific #317/#324 cues");

            // 4. Playback controls: Play, Pause, Speed, Step, Reset, and switching back
            ReplaySession session = allianceOpen.Session;
            session.PauseOnDivergence = false; // CoreCLR float differs from Unity Mono; tested in Unity Mono separately
            session.SetSpeed(2.0f);
            RpnCheck(Math.Abs(session.Speed - 2.0f) < 0.01f, "Speed change to 2.0x updates session speed");
            session.Play();
            RpnCheck(session.IsPlaying, "Play enters Playing state");
            session.Tick(0.45f); // at 2.0x, interval is 0.4s -> advances 1 request
            int afterTick = session.CurrentRequestIndex;
            session.Pause();
            session.Tick(2.0f);
            RpnCheck(afterTick == 1 && !session.IsPlaying && session.CurrentRequestIndex == 1,
                "Pause stops Tick from advancing requests");
            session.Reset();
            RpnCheck(session.CurrentRequestIndex == 0 && session.EventFeed.Count == 0 && session.State == ReplayState.NotStarted,
                "Reset returns replay to step 0 and clears event feed");

            // 5. Jump to Cue 1: Wei's closing plan at request #317
            int reached317 = ReplayPanelNavigation.JumpSessionToAppliedRequest(session, cues[0].AppliedRequestTarget);
            RpnCheck(reached317 == 317 && session.LastAppliedRecord?.TotalRequests == 317 && session.State != ReplayState.Playing,
                "Cue 1 jumps cleanly to request #317 and remains paused");

            ReplayFeedEvent evt317 = session.LastAppliedFeedEvent;
            string hdr317 = ReplayPanelNavigation.FormatPlainActionHeader(evt317, false);
            string out317 = ReplayPanelNavigation.FormatPlainOutcome(evt317, false, out bool ok317);
            ReplayPanelNavigation.ResolvePlainStatement(evt317, false, out string stmtHdr317, out string stmtBody317);
            string conseq317 = ReplayPanelNavigation.FormatPlainConsequence(evt317, null);
            List<DemoNoteEntry> weiMem317 = session.VisibleNotesForSeat("seat-0");
            string memBody317 = ReplayPanelNavigation.FormatModelMemoryBody(
                weiMem317, "Wei", session.HasDeliberationNotesSupport(), session.HasHistoricalNotesCaptureUnavailable(), "seat-0");

            RpnCheck(ok317
                     && hdr317.Contains("Step 317") && hdr317.Contains("Wei")
                     && out317.Contains("Model Memory")
                     && stmtHdr317.Contains(ReplayPanelNavigation.ModelMemoryHelperText)
                     && stmtBody317.Contains("PLAN for S24")
                     && conseq317.Contains("Model Memory")
                     && memBody317.Contains("PLAN for S24") && memBody317.Contains("ACTIVE FOR NEXT TURN"),
                "At #317, plain labels and Model Memory display Wei's closing plan without raw prompts, hashes, or tokens");

            RpnCheck(!hdr317.Contains("sha256", StringComparison.OrdinalIgnoreCase)
                     && !conseq317.Contains("tokens", StringComparison.OrdinalIgnoreCase)
                     && !conseq317.Contains("trim lvl", StringComparison.OrdinalIgnoreCase)
                     && !memBody317.Contains("ObservationHash")
                     && !memBody317.Contains("tokens", StringComparison.OrdinalIgnoreCase),
                "Main panel card and Model Memory exclude raw prompts, hashes, and token counts");

            // Privacy: locking view to Shu at #317 hides Wei's note and explanation
            string maskedBody317 = "";
            ReplayPanelNavigation.ResolvePlainStatement(evt317, true, out _, out maskedBody317);
            List<DemoNoteEntry> shuMem317 = session.VisibleNotesForSeat("seat-1");
            RpnCheck(maskedBody317 == DemoDisclosurePolicy.HiddenOpponentExplanation
                     && (shuMem317.Count == 0 || !shuMem317[shuMem317.Count - 1].Text.Contains("PLAN for S24")),
                "Locked opponent seat view masks Wei's #317 closing plan in both card and Model Memory");

            // 6. Jump to Cue 2: Position immediately before field attack at #324 (applied 323)
            int reached323 = ReplayPanelNavigation.JumpSessionToAppliedRequest(session, cues[1].AppliedRequestTarget);
            RpnCheck(reached323 == 323
                     && session.LastAppliedRecord?.TotalRequests == 323
                     && session.NextQueuedRecord?.TotalRequests == 324
                     && session.CurrentSeatId == "seat-0",
                "Cue 2 jumps cleanly to applied #323, immediately before Wei's #324 field attack");

            string acting323 = ReplayPanelNavigation.FormatWhoIsActingLine(
                session, id => session.Engine.State.FindFaction(id)?.Name ?? id);
            string view323 = ReplayPanelNavigation.FormatViewShownLine("Wei", false);
            RpnCheck(acting323.Contains("Wei") && acting323.Contains("Season 24")
                     && view323.Contains("Wei") && view323.Contains("fog of war"),
                "Plain actor and view labels identify Wei and Wei's map view at Cue 2");

            // Step #324 (field attack) and #325 (Chengdu capture & win)
            bool step324 = session.StepRequest();
            ReplayFeedEvent evt324 = session.LastAppliedFeedEvent;
            RpnCheck(step324 && evt324.TotalRequestsIndex == 324 && evt324.ResultOk
                     && session.Engine.State.FindArmy("army-seat-1-5") == null,
                "Stepping from Cue 2 executes #324 and destroys Shu's defending field army at Chengdu");

            bool step325 = session.StepRequest();
            ReplayFeedEvent evt325 = session.LastAppliedFeedEvent;
            RpnCheck(step325 && evt325.TotalRequestsIndex == 325 && evt325.ResultOk
                     && session.IsCompleted
                     && session.Engine.State.WinnerSeatId == "seat-0"
                     && session.Engine.State.FindCity("city-shu")?.OwnerSeatId == "seat-0",
                "Stepping #325 captures Chengdu and completes the match with Wei as winner");

            string endHint = ReplayPanelNavigation.FormatPlainNextHint(
                session.LastAppliedRecord, session.NextQueuedRecord, session.IsCompleted, "Wei",
                id => session.Engine.State.FindFaction(id)?.Name ?? id);
            RpnCheck(endHint.Contains("Wei won") && endHint.Contains("Reset"),
                "Completion footer explains the winner and how to reset");
        }
        finally
        {
            Directory.SetCurrentDirectory(prevCwd);
        }
    }
}
