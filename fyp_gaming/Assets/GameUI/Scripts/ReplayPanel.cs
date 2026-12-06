// KingdomDemo (partial) — audience-first offline match replay panel.
//
// Zero live API calls. Presents plain-language navigation and story labels (who is acting,
// whose map view is shown, what happened, what changed, and Model Memory) while keeping raw
// prompts, SHA-256 hashes, token counts, and verification counters behind the Evidence tab.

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
                Mathf.Min(700f, Mathf.Max(460f, uiLayout.ChatBottomY - SidePanelY)));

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
                ? "MATCH REPLAY (FAKE / SCRIPTED)"
                : (prov != null && prov.IsUnknown ? "MATCH REPLAY (Provider unknown)" : "MATCH REPLAY (OFFLINE)");
            GUI.Label(new Rect(x, y, width - 108f, 20f), panelTitle, uiPanelTitle);
            if (GUI.Button(new Rect(x + width - 104f, y, 104f, 20f),
                _replayChooserOpen ? "Back" : "Switch match...", CompactButtonStyle(uiButton)))
                ToggleReplayChooser();
            y += 22f;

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

            string currentRunId = _replayBundle?.Summary?.RunId ?? _replayRunInput;
            string matchName = ReplayCatalog.ResolveMatchDisplayName(currentRunId, _replayPresets);
            int curSeason = Math.Max(1, _replaySession.CurrentSeason);
            int displayTotal = Math.Max(curSeason, _replaySession.TotalSeasons);
            string sName = BalanceConfig.SeasonName(curSeason);
            int applied = _replaySession.EventFeed.Count;
            int totalReq = _replaySession.TotalRequests;
            string stateWord = _replaySession.IsPlaying ? "Playing"
                : (_replaySession.IsCompleted ? "Finished" : (applied == 0 ? "Ready" : "Paused"));
            string seasonPart = displayTotal > 0
                ? $"Season {curSeason}/{displayTotal} ({sName})"
                : $"Season {curSeason} ({sName})";

            GUI.Label(new Rect(x, y, width, 16f),
                EllipsizeToWidth(uiSmall, $"Match: {matchName} · {stateWord}", width), uiSmall);
            y += 16f;
            GUI.Label(new Rect(x, y, width, 15f),
                EllipsizeToWidth(uiMonoTiny, $"{seasonPart} · Step {applied}/{totalReq}", width), uiMonoTiny);
            y += 16f;

            string winnerId = engine?.State?.WinnerSeatId;
            bool showWinnerBar = !string.IsNullOrEmpty(winnerId) && !AnyCaptureColourHoldActive();
            if (showWinnerBar)
            {
                string winnerName = engine?.State?.FindFaction(winnerId)?.Name ?? winnerId;
                Color winCol = DarkenForProjector(OwnerColor(winnerId), 0.25f);
                DrawSolidColor(new Rect(x, y, width, 20f), winCol);
                var winLbl = new GUIStyle(uiSmall) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                winLbl.normal.textColor = Color.white;
                GUI.Label(new Rect(x + 4f, y, width - 8f, 20f),
                    EllipsizeToWidth(winLbl, $"WINNER: {winnerName} — Unification (all cities held)", width - 8f), winLbl);
                y += 22f;
            }

            bool hasDiscrepancy = _replaySession.HasGenuineReplayDiscrepancy;
            bool showIncomplete = _replaySession.IsCompleted && _replaySession.StoppedEarlyInRecording;
            bool showWarning = hasDiscrepancy
                || showIncomplete
                || (prov != null && (prov.IsFakeOrScripted || prov.IsUnknown));
            if (showWarning)
            {
                string warnText = hasDiscrepancy
                    ? _replaySession.HonestStatusLabel
                    : _replaySession.AudienceStatusLabel(null, false);
                if (prov != null && prov.IsFakeOrScripted)
                    warnText = "Scripted fake recording · " + warnText;
                float hWarn = Mathf.Clamp(uiReasonWrap.CalcHeight(new GUIContent(warnText), width), 15f, 30f);
                GUI.Label(new Rect(x, y, width, hWarn), warnText, uiReasonWrap);
                y += hWarn + 2f;
            }

            DrawReplayPips(x, y, width, curSeason, displayTotal);
            y += 10f;

            // Playback controls (no hotkeys required): ReplayPanel.Navigation.cs
            DrawReplayTransport(x, ref y, width);

            DrawReplayDemoShortcuts(x, ref y, width);
            DrawReplayActorsAndView(x, ref y, width);

            // Main Result Card ("What changed" centerpiece + smaller Model Explanation below)
            float cardH = Mathf.Clamp(area.height * 0.34f, 200f, 236f);
            DrawReplayResultCard(x, y, width, cardH);
            y += cardH + 4f;

            // Plain-label Faction Totals
            DrawReplayScoreboards(x, y, width);
            y += 46f;

            // Sub-navigation: Feed | Seasons | Model Memory | Evidence
            float gap = 4f;
            float feedW = 58f, seasonsW = 70f, evidW = 78f;
            float memW = Mathf.Max(100f, width - feedW - seasonsW - evidW - gap * 3f);
            GUIStyle tAct = CompactButtonStyle(uiTabActive);
            GUIStyle tIdle = CompactButtonStyle(uiButton);
            float tx = x;
            if (GUI.Button(new Rect(tx, y, feedW, 20f), "Feed", _replaySubTab == "feed" ? tAct : tIdle)) _replaySubTab = "feed";
            tx += feedW + gap;
            if (GUI.Button(new Rect(tx, y, seasonsW, 20f), "Seasons", _replaySubTab == "seasons" ? tAct : tIdle)) _replaySubTab = "seasons";
            tx += seasonsW + gap;
            if (GUI.Button(new Rect(tx, y, memW, 20f), ReplayPanelNavigation.ModelMemoryTabLabel, _replaySubTab == "notes" ? tAct : tIdle)) _replaySubTab = "notes";
            tx += memW + gap;
            if (GUI.Button(new Rect(tx, y, evidW, 20f), "Evidence", _replaySubTab == "evidence" ? tAct : tIdle)) _replaySubTab = "evidence";
            y += 23f;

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

        void DrawReplayPips(float x, float y, float width, int currentSeason, int totalSeasons)
        {
            int count = Math.Max(1, totalSeasons);
            float pipW = (width - (count - 1) * 3f) / count;
            for (int s = 1; s <= count; s++)
            {
                Rect r = new Rect(x + (s - 1) * (pipW + 3f), y, pipW, 6f);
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
                if (masked)
                {
                    GUI.Label(new Rect(colX, y, colW, 15f), EllipsizeToWidth(uiSmall, title, colW), uiSmall);
                    GUI.Label(new Rect(colX, y + 15f, colW, 28f), "Hidden in this view\n(fog of war)", uiMonoTiny);
                }
                else
                {
                    int cities = sc?.Cities ?? 0;
                    string cityWord = cities == 1 ? "1 city" : $"{cities} cities";
                    GUI.Label(new Rect(colX, y, colW, 15f), EllipsizeToWidth(uiSmall, $"{title} · {cityWord}", colW), uiSmall);
                    GUI.Label(new Rect(colX, y + 15f, colW, 13f),
                        EllipsizeToWidth(uiMonoTiny, $"Gold {FormatScoreField(sc, "gold", sc?.Gold ?? 0)} · Food {FormatScoreField(sc, "food", sc?.Food ?? 0)}", colW),
                        uiMonoTiny);
                    GUI.Label(new Rect(colX, y + 28f, colW, 13f),
                        EllipsizeToWidth(uiMonoTiny, $"Pop {FormatScoreField(sc, "population", sc?.Population ?? 0)} · Garrison {FormatScoreField(sc, "garrison", sc?.Garrison ?? 0)}", colW),
                        uiMonoTiny);
                }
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
                if (GUI.Button(rect, "Replay Reset", uiButton))
                {
                    ReplayReset();
                    ResetReplayPanelScrolls();
                }
            }
            else if (_replaySession.IsPlaying)
            {
                if (GUI.Button(rect, "Pause Replay", uiButton)) ReplayPause();
            }
            else
            {
                if (GUI.Button(rect, "Next Step", uiButton))
                {
                    ReplayPause();
                    ReplayStepRequest();
                }
            }
        }

        void DrawReplayEventFeed(float x, float y, float width, float height)
        {
            var feed = _replaySession != null ? _replaySession.EventFeed : null;
            int count = feed != null ? feed.Count : 0;
            GUI.Label(new Rect(x, y, width, 16f), $"WHAT HAPPENED ({count} steps — newest first):", uiSmall);
            y += 17f;
            float viewH = Mathf.Max(20f, height - 17f);

            if (count == 0)
            {
                GUI.Label(new Rect(x, y, width, 34f), "Replay at opening state. Click Play, Step, or a Demo cue above.", uiSmallWrap);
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
                        EllipsizeToWidth(uiSmall, $"Step {evt.TotalRequestsIndex} (S{evt.Season}) · {evt.Faction} (hidden in view)", rowW), uiSmall);
                    GUI.Label(new Rect(4f, rowY + 18f, rowW, 28f),
                        EllipsizeToWidth(uiMonoTiny, evt.ConsequenceForPerspective(_demoPerspectiveSeat), rowW), uiMonoTiny);
                    continue;
                }

                string mark = evt.ResultOk ? "✓" : "✗";
                string plainOut = ReplayPanelNavigation.FormatPlainOutcome(evt, false, out _);
                string header = $"Step {evt.TotalRequestsIndex} (S{evt.Season}) · {evt.Faction} · {mark} {plainOut}";
                GUI.Label(new Rect(4f, rowY + 1f, rowW, 14f), EllipsizeToWidth(uiSmall, header, rowW), uiSmall);
                string what = evt.IsStrategicNote
                    ? (evt.NoteSavedOk ? "Saved Model Memory for next turn" : "Attempted Model Memory (rejected)")
                    : evt.PlainActionOrSummary();
                GUI.Label(new Rect(4f, rowY + 15f, rowW, 13f), EllipsizeToWidth(uiMonoTiny, what, rowW), uiMonoTiny);
                string conseq = ReplayPanelNavigation.FormatPlainConsequence(evt, null);
                string line3 = !string.IsNullOrEmpty(conseq)
                    ? conseq
                    : (evt.HasRecordedExplanation || evt.HasRecordedProposalText ? evt.FormatInlineFeedStatement() : "");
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
