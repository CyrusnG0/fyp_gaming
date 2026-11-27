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
            bool cleanPass = rpt.FullyVerifiedPass;
            bool stoppedEarly = rpt.IsIncompleteRun || (_replaySession != null && _replaySession.StoppedEarlyInRecording);
            Color headerBg = cleanPass ? new Color(0.15f, 0.25f, 0.15f, 0.8f) : new Color(0.25f, 0.18f, 0.15f, 0.8f);
            DrawSolidColor(new Rect(0, rowY, innerW, 16f), headerBg);
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 16f), "[CURRENT REPLAY COMPUTED STATUS]", uiPanelTitle);
            rowY += 18f;

            string statusStr = "Status: " + DemoEvidenceFormatter.FormatVerificationHeadline(rpt, stoppedEarly);
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), statusStr, cleanPass ? uiSmall : uiReason);
            rowY += 15f;
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f),
                $"Snapshot integrity: {rpt.SnapshotIntegrityStatus ?? "unavailable"}",
                rpt.SnapshotIntegrityVerified ? uiSmall : uiReason);
            rowY += 15f;
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), $"Observation Hashes: {rpt.ObservationHashesMatched}/{rpt.TotalRequests} matched ({rpt.ObservationHashMismatches} mismatches)", uiSmall);
            rowY += 15f;
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), $"Action-Outcome Mismatches: {rpt.ActionOutcomeMismatches}", rpt.ActionOutcomeMismatches == 0 ? uiSmall : uiReason);
            rowY += 15f;

            bool anyMaskedSeat = false;
            var seatRows = rpt.SeatScores;
            if (seatRows != null && seatRows.Count > 0)
            {
                for (int si = 0; si < seatRows.Count; si++)
                {
                    ReplaySeatComparisonScore ss = seatRows[si];
                    if (ss == null) continue;
                    string label = string.IsNullOrEmpty(ss.Faction) ? (ss.SeatId ?? $"seat-{si}") : ss.Faction;
                    if (IsForeignSeatHiddenInView(ss.SeatId))
                    {
                        anyMaskedSeat = true;
                        GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), $"{label} Final: hidden in locked seat view (fog)", uiSmall);
                    }
                    else if (ss.ActualScore != null)
                    {
                        string g = DemoEvidenceFormatter.FormatDiffField(ss.ActualScore.Gold, ss.ExpectedScore?.Gold ?? 0, ss.ExpectedScore, "gold");
                        string f = DemoEvidenceFormatter.FormatDiffField(ss.ActualScore.Food, ss.ExpectedScore?.Food ?? 0, ss.ExpectedScore, "food");
                        string p = DemoEvidenceFormatter.FormatDiffField(ss.ActualScore.Population, ss.ExpectedScore?.Population ?? 0, ss.ExpectedScore, "population");
                        string gar = DemoEvidenceFormatter.FormatDiffField(ss.ActualScore.Garrison, ss.ExpectedScore?.Garrison ?? 0, ss.ExpectedScore, "garrison");
                        GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), $"{label} Final: Gold {g}, Food {f}, Pop {p}, Gar {gar}", uiSmall);
                    }
                    else
                    {
                        GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), $"{label} Final: unavailable", uiSmall);
                    }
                    rowY += 15f;
                }
            }
            else
            {
                GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), "Final seat comparison: unavailable", uiSmall);
                rowY += 15f;
            }

            if (rpt.RawScoreboardMismatches != null && rpt.RawScoreboardMismatches.Count > 0)
            {
                string mismatchLine = anyMaskedSeat
                    ? $"Scoreboard Deltas: {rpt.RawScoreboardMismatches.Count} mismatching entries detected (opponent figures hidden in locked seat view)"
                    : $"Scoreboard Deltas: {rpt.RawScoreboardMismatches.Count} mismatching entries detected";
                GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), mismatchLine, uiReason);
                rowY += 15f;
            }
            if (rpt.ProposedFloatingPointNotes != null)
            {
                for (int n = 0; n < rpt.ProposedFloatingPointNotes.Count; n++)
                {
                    string note = anyMaskedSeat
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
            string inferredDetail = DemoEvidenceFormatter.FormatCommandInferredDetail(rpt, _demoPerspectiveSeat);
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f),
                $"Command Inferred: {rpt.CommandInferredMatched}/{rpt.CommandInferredCount} matched ({inferredDetail})",
                uiSmall);
            rowY += 15f;
            string unverifiedDetail = DemoEvidenceFormatter.FormatUnverifiedEntitiesDetail(rpt, _demoPerspectiveSeat);
            GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f),
                $"Unverified Scene Setup: {rpt.UnverifiedSceneSetupCount} ({unverifiedDetail})",
                uiSmall);

            GUI.EndScrollView();
        }

        void DrawReplaySeasonSummaries(float x, float y, float width, float height)
        {
            GUI.Label(new Rect(x, y, width, 16f), "SEASON-BY-SEASON SUMMARY:", uiPanelTitle);
            y += 18f;
            GUI.Label(new Rect(x, y, width, 14f), EllipsizeToWidth(uiMonoTiny, "Recorded historical results from the saved run, not live playback state.", width), uiMonoTiny);
            y += 15f;
            float viewH = height - 33f;

            var summaries = _replaySession != null ? _replaySession.SeasonSummaries : null;
            if (summaries == null || summaries.Count == 0)
            {
                GUI.Label(new Rect(x, y, width, 40f), "No season summaries available.", uiHint);
                return;
            }

            float totalSides = 0f;
            for (int i = 0; i < summaries.Count; i++)
                totalSides += Math.Max(1, summaries[i]?.Sides?.Count ?? 0);
            float contentHeight = summaries.Count * 24f + totalSides * 75f + 10f;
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
                if (s.Sides == null || s.Sides.Count == 0)
                {
                    GUI.Label(new Rect(4f, rowY, innerW - 8f, 14f), "Seat summaries unavailable.", uiHint);
                    rowY += 18f;
                }
                else
                {
                    for (int si = 0; si < s.Sides.Count; si++)
                        rowY = DrawReplaySideSummary(s.Sides[si], rowY, innerW);
                }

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
            GUI.Label(new Rect(12f, rowY, innerW - 16f, 14f), EllipsizeToWidth(uiMonoTiny, $"Requests: {side.ActionCountsSummary}", innerW - 16f), uiMonoTiny);
            rowY += 15f;
            if (!string.IsNullOrEmpty(side.TurnEndReasonsSummary))
            {
                GUI.Label(new Rect(12f, rowY, innerW - 16f, 14f), EllipsizeToWidth(uiMonoTiny, $"End: {side.TurnEndReasonsSummary}", innerW - 16f), uiMonoTiny);
                rowY += 15f;
            }
            GUI.Label(new Rect(12f, rowY, innerW - 16f, 14f), EllipsizeToWidth(uiMonoTiny, $"Troops: {side.TroopSummary}", innerW - 16f), uiMonoTiny);
            return rowY + 15f + 6f;
        }
    }
}
