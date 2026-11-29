// KingdomDemo (partial) — story-first offline match replay panel.
//
// Zero live API calls. Separates plain audience storytelling (who is acting, what seat-filtered
// world they observe, what action & explanation the model gave, and what demonstrably changed)
// from developer telemetry & verification counters (inside the Evidence subtab).

using System;
using System.Collections.Generic;
using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        private Vector2 _replayFeedScroll;
        private Vector2 _replayComparisonScroll;
        private Vector2 _replaySeasonsScroll;
        private string _replaySubTab = "feed";

        static Rect ReplayPanelArea()
            => new Rect(SidePanelX, SidePanelY, SidePanelWidth,
                Mathf.Min(610f, Mathf.Max(420f, uiLayout.ChatBottomY - SidePanelY)));

        void DrawReplayPanel()
        {
            Rect area = ReplayPanelArea();
            uiRects.Add(area);
            DrawBackdrop(area, CurrentSeatAccent());

            float x = area.x + PanelPadX;
            float width = area.width - PanelPadX * 2f;
            float y = area.y + 8f;

            ReplayProviderProvenance prov = _replayProviderProvenance ?? _replaySession?.ProviderProvenance;
            string panelTitle = prov != null && prov.IsFakeOrScripted
                ? "OFFLINE REPLAY (FAKE / SCRIPTED)"
                : (prov != null && prov.IsUnknown ? "OFFLINE REPLAY (Provider unknown)" : "OFFLINE REPLAY (0 API)");
            GUI.Label(new Rect(x, y, width - 96f, 20f), panelTitle, uiPanelTitle);
            if (GUI.Button(new Rect(x + width - 90f, y, 90f, 20f), _replayChooserOpen ? "Back" : "Load run...", uiButton))
                ToggleReplayChooser();
            y += 22f;

            ReplaySummaryData sum = _replayBundle != null ? _replayBundle.Summary : null;
            string profKey = sum != null && !string.IsNullOrEmpty(sum.BalanceProfileKey) ? sum.BalanceProfileKey : "unknown";
            string provLine = ReplayProvenanceLabels.PanelLine(_replayProvenance) + $" | Profile: {profKey}";
            GUI.Label(new Rect(x, y, width, 14f), EllipsizeToWidth(uiMonoTiny, provLine, width), uiMonoTiny);
            y += 15f;

            if (prov != null)
            {
                string providerLine = "Provider: " + prov.DisplayLabel;
                GUIStyle pStyle = prov.IsFakeOrScripted || prov.IsUnknown ? uiReason : uiMonoTiny;
                GUI.Label(new Rect(x, y, width, 14f), EllipsizeToWidth(pStyle, providerLine, width), pStyle);
                y += 15f;
            }

            if (_replayChooserOpen || _replaySession == null)
            {
                if (_replaySession == null && !_replayChooserOpen)
                {
                    GUI.Label(new Rect(x, y, width, 24f),
                        "Unavailable: " + (_replayInitError ?? "no recording loaded"), uiReasonWrap);
                    y += 26f;
                }
                DrawReplayChooser(x, y, width, area);
                return;
            }

            string rulesLine = _replaySession.ConciseRuleDifferencesLabel();
            GUI.Label(new Rect(x, y, width, 14f), EllipsizeToWidth(uiMonoTiny, rulesLine, width), uiMonoTiny);
            y += 14f;

            int curSeason = _replaySession.CurrentSeason;
            int totalSeasons = _replaySession.TotalSeasons;
            string sSeasons = totalSeasons > 0 ? totalSeasons.ToString() : "unknown";
            string sName = BalanceConfig.SeasonName(Math.Max(1, curSeason));
            string persona = _replaySession.PersonaFor(curSeason, currentSeat);
            string viewed = ViewedFactionNameFromObservation();
            bool warnStatus = _replaySession.HasMismatch || _replaySession.StoppedEarlyInRecording;
            string progressLine =
                $"S{curSeason}/{sSeasons} ({sName}) | {viewed} (persona: {persona}) | {_replaySession.HonestStatusLabel}";
            if (!string.IsNullOrEmpty(FinalOutcomeLabel()))
                progressLine = FinalOutcomeLabel() + " | " + _replaySession.HonestStatusLabel;
            GUIStyle progStyle = warnStatus ? uiReasonWrap : uiSmallWrap;
            float hProg = Mathf.Clamp(progStyle.CalcHeight(new GUIContent(progressLine), width), 16f, 28f);
            GUI.Label(new Rect(x, y, width, hProg), progressLine, progStyle);
            y += hProg + 1f;

            DrawReplayPips(x, y, width, curSeason, totalSeasons);
            y += 12f;

            // Playback controls
            float btnW = (width - 16f) / 5f;
            GUIStyle cAct = CompactButtonStyle(uiTabActive);
            GUIStyle cIdle = CompactButtonStyle(uiButton);
            GUIStyle playStyle = _replaySession.IsPlaying ? cAct : cIdle;
            GUIStyle pauseStyle = (!_replaySession.IsPlaying && !_replaySession.IsCompleted && _replaySession.State == ReplayState.Paused) ? cAct : cIdle;
            if (GUI.Button(new Rect(x, y, btnW, 20f), "Play", playStyle)) ReplayPlay();
            if (GUI.Button(new Rect(x + btnW + 4f, y, btnW, 20f), "Pause", pauseStyle)) ReplayPause();
            if (GUI.Button(new Rect(x + (btnW + 4f) * 2f, y, btnW, 20f), "Season", cIdle)) ReplayStepSeason();
            if (GUI.Button(new Rect(x + (btnW + 4f) * 3f, y, btnW, 20f), "Step req", cIdle)) ReplayStepRequest();
            if (GUI.Button(new Rect(x + (btnW + 4f) * 4f, y, btnW, 20f), "Reset", cIdle)) ReplayReset();
            y += 23f;

            float spdW = (width - 12f) / 4f;
            float curSpd = _replaySession.Speed;
            if (GUI.Button(new Rect(x, y, spdW, 19f), "0.5x", Math.Abs(curSpd - 0.5f) < 0.05f ? cAct : cIdle)) ReplaySetSpeed(0.5f);
            if (GUI.Button(new Rect(x + spdW + 4f, y, spdW, 19f), "1.0x", Math.Abs(curSpd - 1.0f) < 0.05f ? cAct : cIdle)) ReplaySetSpeed(1.0f);
            if (GUI.Button(new Rect(x + (spdW + 4f) * 2f, y, spdW, 19f), "2.0x", Math.Abs(curSpd - 2.0f) < 0.05f ? cAct : cIdle)) ReplaySetSpeed(2.0f);
            if (GUI.Button(new Rect(x + (spdW + 4f) * 3f, y, spdW, 19f), "4.0x", Math.Abs(curSpd - 4.0f) < 0.05f ? cAct : cIdle)) ReplaySetSpeed(4.0f);
            y += 22f;

            DrawDemoPerspectiveBar(x, ref y, width, _replaySession.CurrentSeatId, RefreshReplayView);

            // Aligned Action / Result / Model's Explanation Card (strictly the last APPLIED request!)
            float cardH = Mathf.Clamp(area.height * 0.34f, 185f, 225f);
            DrawReplayCurrentActionCard(x, y, width, cardH);
            y += cardH + 4f;

            // Compact Audience Scoreboards
            DrawReplayScoreboards(x, y, width);
            y += 38f;

            // Sub-navigation: Feed | Seasons | Notes | Evidence (P1 developer view off by default)
            float tabW = (width - 12f) / 4f;
            GUIStyle tAct = CompactButtonStyle(uiTabActive);
            GUIStyle tIdle = CompactButtonStyle(uiButton);
            if (GUI.Button(new Rect(x, y, tabW, 20f), "Feed", _replaySubTab == "feed" ? tAct : tIdle)) _replaySubTab = "feed";
            if (GUI.Button(new Rect(x + tabW + 4f, y, tabW, 20f), "Seasons", _replaySubTab == "seasons" ? tAct : tIdle)) _replaySubTab = "seasons";
            if (GUI.Button(new Rect(x + (tabW + 4f) * 2f, y, tabW, 20f), "Notes", _replaySubTab == "notes" ? tAct : tIdle)) _replaySubTab = "notes";
            if (GUI.Button(new Rect(x + (tabW + 4f) * 3f, y, tabW, 20f), "Evidence", _replaySubTab == "evidence" ? tAct : tIdle)) _replaySubTab = "evidence";
            y += 24f;

            float subH = Mathf.Max(80f, area.yMax - y - 8f);
            if (_replaySubTab == "seasons")
                DrawReplaySeasonSummaries(x, y, width, subH);
            else if (_replaySubTab == "notes")
                DrawReplayNotes(x, y, width, subH);
            else if (_replaySubTab == "evidence")
                DrawReplayEvidence(x, y, width, subH);
            else
                DrawReplayEventFeed(x, y, width, subH);
        }

        void DrawReplayCurrentActionCard(float x, float y, float width, float height)
        {
            ReplayFeedEvent lastEvt = _replaySession.LastAppliedFeedEvent;
            ReplayRequestRecord appliedRec = _replaySession.LastAppliedRecord;
            ReplayRequestRecord nextRec = _replaySession.NextQueuedRecord;
            string upNext = DemoInspectionFormatter.BuildNextBoundaryHint(
                appliedRec,
                nextRec,
                _replaySession.IsCompleted,
                ViewedFactionNameFromObservation(),
                _demoPerspectiveSeat,
                seat => engine?.State?.FindFaction(seat)?.Name ?? seat);

            if (lastEvt == null)
            {
                DrawActionExplanationCard(x, y, width, height,
                    "Opening state (0 requests replayed)",
                    "Press Play or Step req to begin",
                    true,
                    DemoDisclosurePolicy.NoExplanationRecorded,
                    "No state change yet.",
                    upNext,
                    "Click any visible city or army on the map to inspect permitted details.");
                return;
            }

            bool maskForeign = IsForeignSeatHiddenInView(lastEvt.SeatId);
            string persona = string.IsNullOrEmpty(lastEvt.PersonaId) ? "unknown" : lastEvt.PersonaId;
            string header = maskForeign
                ? $"Last step #{lastEvt.TotalRequestsIndex} · {lastEvt.Faction} (S{lastEvt.Season}) — opponent turn"
                : $"Last step #{lastEvt.TotalRequestsIndex} · {lastEvt.Faction} ({persona}, S{lastEvt.Season} R{lastEvt.RequestIndex}) · {lastEvt.PlainActionOrSummary()}";
            string outcome = DemoDisclosurePolicy.ResolveCardOutcome(
                maskForeign, lastEvt.ResultOk, lastEvt.OutcomeLabel, out bool displayOk);
            string explanation = maskForeign
                ? DemoDisclosurePolicy.HiddenOpponentExplanation
                : (lastEvt.HasRecordedExplanation ? lastEvt.ExplanationOrNone() : DemoDisclosurePolicy.NoExplanationRecorded);
            string consequence = lastEvt.ConsequenceForPerspective(_demoPerspectiveSeat);
            string recContext = maskForeign
                ? "Hidden in locked seat view (opponent observation & prompt trim hidden)."
                : (!string.IsNullOrEmpty(lastEvt.RecordedContextSummary)
                    ? lastEvt.RecordedContextSummary
                    : "Recorded observation summary unavailable.");

            DrawActionExplanationCard(x, y, width, height,
                header, outcome, displayOk, explanation, consequence, upNext, recContext);
        }

        void DrawReplayPips(float x, float y, float width, int currentSeason, int totalSeasons)
        {
            int count = Math.Max(1, totalSeasons);
            float pipW = (width - (count - 1) * 3f) / count;
            for (int s = 1; s <= count; s++)
            {
                Rect r = new Rect(x + (s - 1) * (pipW + 3f), y, pipW, 7f);
                Color c = s <= currentSeason ? new Color(0.2f, 0.7f, 0.3f, 0.9f) : new Color(0.3f, 0.3f, 0.3f, 0.5f);
                DrawSolidColor(r, c);
            }
        }

        static string FormatScoreField(ReplaySeatScore sc, string field, int val)
        {
            if (sc == null) return "unavailable";
            if (sc.MissingFields != null)
            {
                for (int i = 0; i < sc.MissingFields.Count; i++)
                {
                    if (string.Equals(sc.MissingFields[i], field, StringComparison.Ordinal))
                        return "unavailable";
                }
            }
            return val.ToString();
        }

        void DrawReplayScoreboards(float x, float y, float width)
        {
            var scores = _replaySession != null ? _replaySession.CurrentScores() : null;
            if (scores == null || scores.Count == 0)
            {
                GUI.Label(new Rect(x, y, width, 15f), "Faction totals: unavailable", uiSmall);
                return;
            }
            int count = Math.Min(2, scores.Count);
            float colW = count == 1 ? width : (width - 8f) * 0.5f;
            for (int i = 0; i < count; i++)
            {
                ReplaySeatScore sc = scores[i];
                float colX = x + i * (colW + 8f);
                string title = !string.IsNullOrEmpty(sc?.Faction) ? sc.Faction : (sc?.SeatId ?? $"Seat {i + 1}");
                bool masked = !string.IsNullOrEmpty(sc?.SeatId) && IsForeignSeatHiddenInView(sc.SeatId);
                GUI.Label(new Rect(colX, y, colW, 15f), EllipsizeToWidth(uiSmall, title, colW), uiSmall);
                GUI.Label(new Rect(colX, y + 15f, colW, 14f), masked
                    ? "Resources: hidden (fog)"
                    : $"G:{FormatScoreField(sc, "gold", sc?.Gold ?? 0)} F:{FormatScoreField(sc, "food", sc?.Food ?? 0)} P:{FormatScoreField(sc, "population", sc?.Population ?? 0)} Gar:{FormatScoreField(sc, "garrison", sc?.Garrison ?? 0)}",
                    uiMonoTiny);
            }
        }

        void DrawReplayTurnControl()
        {
            var rect = new Rect(EndTurnX, EndTurnY, EndTurnWidth, EndTurnHeight);
            uiRects.Add(rect);

            if (_replaySession == null)
            {
                GUI.Button(rect, "Replay...", uiButtonDisabled);
                return;
            }

            if (_replaySession.IsCompleted)
            {
                if (GUI.Button(rect, "Replay Reset", uiButton)) ReplayReset();
            }
            else if (_replaySession.IsPlaying)
            {
                if (GUI.Button(rect, "Pause Replay", uiButton)) ReplayPause();
            }
            else
            {
                if (GUI.Button(rect, "Step request", uiButton)) ReplayStepRequest();
            }
        }

        void DrawReplayEventFeed(float x, float y, float width, float height)
        {
            var feed = _replaySession != null ? _replaySession.EventFeed : null;
            int count = feed != null ? feed.Count : 0;
            GUI.Label(new Rect(x, y, width, 16f), $"EVENT FEED ({count} replayed — newest first):", uiSmall);
            y += 17f;
            float viewH = Mathf.Max(20f, height - 17f);

            if (count == 0)
            {
                GUI.Label(new Rect(x, y, width, 34f), "Replay at opening state. Click Play or Step req to begin.", uiSmallWrap);
                return;
            }

            float rowHeight = 52f;
            float contentHeight = count * rowHeight;
            Rect viewRect = new Rect(x, y, width, viewH);
            _replayFeedScroll = GUI.BeginScrollView(viewRect, _replayFeedScroll, new Rect(0, 0, width - 18f, contentHeight));

            for (int i = 0; i < count; i++)
            {
                var evt = feed[count - 1 - i];
                float rowY = i * rowHeight;
                Rect r = new Rect(0, rowY, width - 18f, rowHeight - 2f);
                DrawSolidColor(r, i % 2 == 0 ? new Color(0.12f, 0.12f, 0.12f, 0.12f) : new Color(0.08f, 0.08f, 0.08f, 0.06f));

                bool maskForeign = IsForeignSeatHiddenInView(evt.SeatId);
                float rowW = width - 26f;
                if (maskForeign)
                {
                    GUI.Label(new Rect(4f, rowY + 2f, rowW, 15f),
                        EllipsizeToWidth(uiSmall, $"#{evt.TotalRequestsIndex} S{evt.Season} | {evt.Faction} (seat view filtered)", rowW), uiSmall);
                    GUI.Label(new Rect(4f, rowY + 18f, rowW, 28f),
                        EllipsizeToWidth(uiMonoTiny, evt.ConsequenceForPerspective(_demoPerspectiveSeat), rowW), uiMonoTiny);
                    continue;
                }

                string mark = evt.ResultOk ? "✓" : "✗";
                string header = $"#{evt.TotalRequestsIndex} S{evt.Season} | {evt.Faction} | {mark} {evt.OutcomeLabel}";
                GUI.Label(new Rect(4f, rowY + 1f, rowW, 14f), EllipsizeToWidth(uiSmall, header, rowW), uiSmall);
                GUI.Label(new Rect(4f, rowY + 15f, rowW, 13f), EllipsizeToWidth(uiMonoTiny, evt.PlainActionOrSummary(), rowW), uiMonoTiny);
                string conseq = evt.ConsequenceForPerspective(null);
                string line3 = !string.IsNullOrEmpty(conseq)
                    ? conseq
                    : (evt.HasRecordedExplanation ? $"{DemoDisclosurePolicy.ExplanationLabel}: {evt.ExplanationOrNone()}" : "");
                GUI.Label(new Rect(4f, rowY + 28f, rowW, 14f), EllipsizeToWidth(uiMonoTiny, line3, rowW), uiMonoTiny);
            }

            GUI.EndScrollView();
        }

        void DrawSolidColor(Rect rect, Color color)
        {
            Color prev = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = prev;
        }
    }
}
