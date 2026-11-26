// KingdomDemo (partial) -- offline match replay comparison and season summary subtabs.

using System;
using System.Collections.Generic;
using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        void DrawReplayComparison(float x, float y, float width, float height)
        {
            GUI.Label(new Rect(x, y, width, 16f), "FINAL-STATE COMPARISON:", uiPanelTitle);
            y += 18f;
            float viewH = height - 18f;

            var rpt = _replaySession != null ? _replaySession.FinalReport : null;
            if (rpt == null)
            {
                string hint = (_replaySession != null && _replaySession.IsPlaying)
                    ? "Replaying match... Complete playback to view final comparison."
                    : "Step or Play replay to completion to view final comparison.";
                GUI.Label(new Rect(x, y, width, 40f), hint, uiHint);
                return;
            }

            float contentHeight = 360f;
            Rect viewRect = new Rect(x, y, width, viewH);
            _replayComparisonScroll = GUI.BeginScrollView(viewRect, _replayComparisonScroll, new Rect(0, 0, width - 20f, contentHeight));

            float rowY = 0f;
            float innerW = width - 20f;

            // Computed Status for Current Replay
            bool exactPass = rpt.RawExactMatch;
            Color headerBg = exactPass ? new Color(0.15f, 0.25f, 0.15f, 0.8f) : new Color(0.25f, 0.18f, 0.15f, 0.8f);
            DrawSolidColor(new Rect(0, rowY, innerW, 16f), headerBg);
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 16f), "[CURRENT REPLAY COMPUTED STATUS]", uiPanelTitle);
            rowY += 18f;

            string statusStr = exactPass
                ? "Status: PASS (all observation hashes and scoreboards match recorded summary)"
                : "Status: FAIL (raw mismatches reported honestly; not smoothed over)";
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), statusStr, exactPass ? uiSmall : uiReason);
            rowY += 15f;
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), $"Observation Hashes: {rpt.ObservationHashesMatched}/{rpt.TotalRequests} matched ({rpt.ObservationHashMismatches} mismatches)", uiSmall);
            rowY += 15f;

            bool maskWei = IsForeignSeatHiddenInView("seat-0");
            bool maskShu = IsForeignSeatHiddenInView("seat-1");

            if (maskWei)
                GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), "Wei Final: hidden in locked seat view (fog)", uiSmall);
            else
            {
                string weiG = DemoEvidenceFormatter.FormatDiffField(rpt.WeiFinalGold, rpt.WeiExpectedGold, rpt.WeiExpectedScore, "gold");
                string weiF = DemoEvidenceFormatter.FormatDiffField(rpt.WeiFinalFood, rpt.WeiExpectedFood, rpt.WeiExpectedScore, "food");
                string weiP = DemoEvidenceFormatter.FormatDiffField(rpt.WeiFinalPop, rpt.WeiExpectedPop, rpt.WeiExpectedScore, "population");
                string weiGar = DemoEvidenceFormatter.FormatDiffField(rpt.WeiFinalGarrison, rpt.WeiExpectedGarrison, rpt.WeiExpectedScore, "garrison");
                GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), $"Wei Final: Gold {weiG}, Food {weiF}, Pop {weiP}, Gar {weiGar}", uiSmall);
            }
            rowY += 15f;

            if (maskShu)
                GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), "Shu Final: hidden in locked seat view (fog)", uiSmall);
            else
            {
                string shuG = DemoEvidenceFormatter.FormatDiffField(rpt.ShuFinalGold, rpt.ShuExpectedGold, rpt.ShuExpectedScore, "gold");
                string shuF = DemoEvidenceFormatter.FormatDiffField(rpt.ShuFinalFood, rpt.ShuExpectedFood, rpt.ShuExpectedScore, "food");
                string shuP = DemoEvidenceFormatter.FormatDiffField(rpt.ShuFinalPop, rpt.ShuExpectedPop, rpt.ShuExpectedScore, "population");
                string shuGar = DemoEvidenceFormatter.FormatDiffField(rpt.ShuFinalGarrison, rpt.ShuExpectedGarrison, rpt.ShuExpectedScore, "garrison");
                GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), $"Shu Final: Gold {shuG}, Food {shuF}, Pop {shuP}, Gar {shuGar}", uiSmall);
            }
            rowY += 15f;

            if (rpt.RawScoreboardMismatches != null && rpt.RawScoreboardMismatches.Count > 0)
            {
                string mismatchLine = (maskWei || maskShu)
                    ? $"Scoreboard Deltas: {rpt.RawScoreboardMismatches.Count} mismatching entries detected (opponent figures hidden in locked seat view)"
                    : $"Scoreboard Deltas: {rpt.RawScoreboardMismatches.Count} mismatching entries detected";
                GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), mismatchLine, uiReason);
                rowY += 15f;
            }
            if (rpt.ProposedFloatingPointNotes != null)
            {
                for (int n = 0; n < rpt.ProposedFloatingPointNotes.Count; n++)
                {
                    string note = (maskWei || maskShu)
                        ? "Floating-point/scoreboard note hidden in locked seat view."
                        : rpt.ProposedFloatingPointNotes[n];
                    GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), note, uiHint);
                    rowY += 15f;
                }
            }
            rowY += 20f;

            // Entity Position Breakdown
            DrawSolidColor(new Rect(0, rowY, innerW, 16f), new Color(0.18f, 0.18f, 0.22f, 0.8f));
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 16f), "[ENTITY POSITION VERIFICATION]", uiPanelTitle);
            rowY += 18f;
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), $"Direct Observations: {rpt.DirectObservationMatched}/{rpt.DirectObservationCount} matched", uiSmall);
            rowY += 15f;
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f),
                $"Command Inferred: {rpt.CommandInferredMatched}/{rpt.CommandInferredCount} matched ({DemoEvidenceFormatter.MaskForeignCommandInferredNote(_demoPerspectiveSeat)})",
                uiSmall);
            rowY += 15f;
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), $"Unverified Scene Setup: {rpt.UnverifiedSceneSetupCount} neutral entities (city-south, watch-tower-1 in fog)", uiSmall);

            GUI.EndScrollView();
        }

        void DrawReplaySeasonSummaries(float x, float y, float width, float height)
        {
            GUI.Label(new Rect(x, y, width, 16f), "SEASON-BY-SEASON SUMMARY:", uiPanelTitle);
            y += 18f;
            GUI.Label(new Rect(x, y, width, 14f), "Recorded historical results from the saved run, not live playback state.", uiHint);
            y += 15f;
            float viewH = height - 33f;

            var summaries = _replaySession != null ? _replaySession.SeasonSummaries : null;
            if (summaries == null || summaries.Count == 0)
            {
                GUI.Label(new Rect(x, y, width, 40f), "No season summaries available.", uiHint);
                return;
            }

            float contentHeight = summaries.Count * 155f + 10f;
            Rect viewRect = new Rect(x, y, width, viewH);
            _replaySeasonsScroll = GUI.BeginScrollView(viewRect, _replaySeasonsScroll, new Rect(0, 0, width - 20f, contentHeight));

            float rowY = 0f;
            float innerW = width - 20f;

            for (int i = 0; i < summaries.Count; i++)
            {
                var s = summaries[i];
                DrawSolidColor(new Rect(0, rowY, innerW, 16f), new Color(0.2f, 0.2f, 0.25f, 0.8f));
                GUI.Label(new Rect(4f, rowY, innerW - 8f, 16f), $"[SEASON {s.Season} SUMMARY - recorded result{ReplaySeasonProgressNote(s.Season)}]", uiPanelTitle);
                rowY += 18f;
                rowY = DrawReplaySideSummary(s.Wei, rowY, innerW);
                rowY = DrawReplaySideSummary(s.Shu, rowY, innerW);

                rowY += 6f;
            }

            GUI.EndScrollView();
        }

        // Summaries are recorded history and can be opened at any time; say so when playback has
        // not finished the season they describe.
        private string ReplaySeasonProgressNote(int season)
        {
            if (_replaySession == null || _replaySession.IsCompleted || season < _replaySession.CurrentSeason) return "";
            return season == _replaySession.CurrentSeason
                ? "; playback is in this season now"
                : "; playback has not reached this season";
        }

        private float DrawReplaySideSummary(ReplaySideSeasonSummary side, float rowY, float innerW)
        {
            if (side == null) return rowY;
            if (IsForeignSeatHiddenInView(side.SeatId))
            {
                GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f),
                    $"{side.Faction}: hidden in current seat-filtered view", uiSmall);
                return rowY + 20f;
            }
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f),
                $"{side.Faction}: Food {side.BeforeFood}->{side.AfterFood}, Gold {side.BeforeGold}->{side.AfterGold} | Lookups: {side.LookupsDisplay}", uiSmall);
            rowY += 15f;
            GUI.Label(new Rect(12f, rowY, innerW - 16f, 14f), $"Requests: {side.ActionCountsSummary}", uiHint);
            rowY += 15f;
            if (!string.IsNullOrEmpty(side.TurnEndReasonsSummary))
            {
                GUI.Label(new Rect(12f, rowY, innerW - 16f, 14f), $"End: {side.TurnEndReasonsSummary}", uiHint);
                rowY += 15f;
            }
            GUI.Label(new Rect(12f, rowY, innerW - 16f, 14f), $"Troops: {side.TroopSummary}", uiHint);
            return rowY + 15f + 6f;
        }
    }
}
