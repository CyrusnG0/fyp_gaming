// KingdomDemo (partial) — audience-friendly navigation, demo cue shortcuts, and plain actor/view bars.
//
// Owns panel navigation and shortcuts; leaves shared playback transitions (ReplayController /
// ReplayEffects) untouched so visual transition hooks integrate cleanly.

using System;
using System.Collections.Generic;
using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        void ResetReplayPanelScrolls()
        {
            _replayFeedScroll = Vector2.zero;
            _replayNotesScroll = Vector2.zero;
            _replayComparisonScroll = Vector2.zero;
            _replaySeasonsScroll = Vector2.zero;
            _replayEvidenceScroll = Vector2.zero;
            _demoActionCardScroll = Vector2.zero;
        }

        void SelectReplayRunFromUi(string runId)
        {
            OpenReplayRun(runId);
            ResetReplayPanelScrolls();
            if (_replaySession != null)
            {
                string name = ReplayCatalog.ResolveMatchDisplayName(
                    _replayBundle?.Summary?.RunId ?? runId, _replayPresets);
                statusMsg = $"Opened {name} — press Play, Step, or choose a demo cue.";
            }
        }

        void SwitchToAllianceAndFinalPlan()
        {
            _replayRunInput = ReplayCatalog.AllianceFinalPlanRunId;
            SelectReplayRunFromUi(ReplayCatalog.AllianceFinalPlanRunId);
        }

        void JumpToReplayCue(ReplayDemoCue cue)
        {
            if (_replaySession == null || cue == null) return;

            CancelReplaySeasonRun();
            ReplayPanelNavigation.JumpSessionToAppliedRequest(_replaySession, cue.AppliedRequestTarget);
            _demoPerspectiveSeat = cue.PreferredPerspectiveSeat;
            SnapReplayToSession();   // a cue jump snaps to the target board: the turns in between are not animated
            if (cue.FrameUpcomingAssault) FrameReplayUpcomingAssault();
            else ReleaseReplayCameraFrame();
            statusMsg = cue.StatusMessage;
        }

        void DrawReplayTransport(float x, ref float y, float width)
        {
            GUIStyle cAct = CompactButtonStyle(uiTabActive);
            GUIStyle cIdle = CompactButtonStyle(uiButton);
            GUIStyle cDis = CompactButtonStyle(uiButtonDisabled);
            bool done = _replaySession.IsCompleted;
            bool seasonRun = ReplaySeasonRunning;
            const float gap = 4f;

            float btnW = (width - gap * 3f) / 4f;
            GUIStyle playStyle = done ? cDis : (_replaySession.IsPlaying && !seasonRun ? cAct : cIdle);
            GUIStyle pauseStyle = done ? cDis : (!_replaySession.IsPlaying && _replaySession.State == ReplayState.Paused ? cAct : cIdle);
            if (GUI.Button(new Rect(x, y, btnW, 20f), done ? "Done" : "Play", playStyle) && !done)
                ReplayPlay();
            if (GUI.Button(new Rect(x + (btnW + gap), y, btnW, 20f), "Pause", pauseStyle) && !done)
                ReplayPause();
            if (GUI.Button(new Rect(x + (btnW + gap) * 2f, y, btnW, 20f), "Step", done ? cDis : cIdle) && !done)
            {
                ReplayPause();
                ReplayStepRequest();
                statusMsg = $"Replayed step {_replaySession.EventFeed.Count}/{_replaySession.TotalRequests} — click any city/army to inspect.";
            }
            if (GUI.Button(new Rect(x + (btnW + gap) * 3f, y, btnW, 20f), "Reset", cIdle))
            {
                string runId = _replayBundle?.Summary?.RunId ?? _replayRunInput;
                ReplayReset();
                ResetReplayPanelScrolls();
                statusMsg = $"Reset {ReplayCatalog.ResolveMatchDisplayName(runId, _replayPresets)} to opening state.";
            }
            y += 23f;

            float halfW = (width - gap) / 2f;
            bool canBack = ReplayPlaybackNavigation.CanGoToPreviousSeason(_replaySession);
            string backTip = canBack
                ? $"Jump to the start of Season {ReplayPlaybackNavigation.PreviousSeason(_replaySession)} and pause."
                : "Already in the first season.";
            if (GUI.Button(new Rect(x, y, halfW, 20f), new GUIContent("Previous season", backTip), canBack ? cIdle : cDis) && canBack)
                ReplayPreviousSeason();
            string forwardTip = "Play the rest of this season, then pause when the next one begins.";
            if (GUI.Button(new Rect(x + halfW + gap, y, halfW, 20f),
                    new GUIContent(seasonRun ? "Playing season..." : "Next season", forwardTip),
                    done ? cDis : (seasonRun ? cAct : cIdle)) && !done && !seasonRun)
                ReplayPlaySeason();
            y += 23f;

            float spdLblW = 46f;
            GUI.Label(new Rect(x, y + 1f, spdLblW, 18f), "Speed:", uiSmall);
            float spdW = (width - spdLblW - 12f) / 4f;
            float curSpd = _replaySession.Speed;
            float spdX = x + spdLblW;
            if (GUI.Button(new Rect(spdX, y, spdW, 19f), "0.5x", Math.Abs(curSpd - 0.5f) < 0.05f ? cAct : cIdle)) ReplaySetSpeed(0.5f);
            if (GUI.Button(new Rect(spdX + spdW + 4f, y, spdW, 19f), "1.0x", Math.Abs(curSpd - 1.0f) < 0.05f ? cAct : cIdle)) ReplaySetSpeed(1.0f);
            if (GUI.Button(new Rect(spdX + (spdW + 4f) * 2f, y, spdW, 19f), "2.0x", Math.Abs(curSpd - 2.0f) < 0.05f ? cAct : cIdle)) ReplaySetSpeed(2.0f);
            if (GUI.Button(new Rect(spdX + (spdW + 4f) * 3f, y, spdW, 19f), "4.0x", Math.Abs(curSpd - 4.0f) < 0.05f ? cAct : cIdle)) ReplaySetSpeed(4.0f);
            y += 22f;
        }

        void DrawReplayDemoShortcuts(float x, ref float y, float width)
        {
            IReadOnlyList<ReplayDemoCue> cues = ReplayPanelNavigation.DemoCuesForRun(_replayBundle, _replayRunInput);
            GUIStyle cAct = CompactButtonStyle(uiTabActive);
            GUIStyle cIdle = CompactButtonStyle(uiButton);

            if (cues.Count == 0)
            {
                float lblW = 148f;
                GUI.Label(new Rect(x, y + 1f, lblW, 18f), "Featured match:", uiSmall);
                if (GUI.Button(new Rect(x + lblW + 4f, y, width - lblW - 4f, 20f),
                    "Open: " + ReplayCatalog.AllianceFinalPlanName, cIdle))
                {
                    SwitchToAllianceAndFinalPlan();
                }
                y += 23f;
                return;
            }

            float cueLblW = 74f;
            GUI.Label(new Rect(x, y + 1f, cueLblW, 18f), "Demo cues:", uiSmall);
            float btnAreaW = width - cueLblW - 4f;
            float gap = 4f;
            float btnW = (btnAreaW - gap * Math.Max(0, cues.Count - 1)) / Math.Max(1, cues.Count);
            int curReq = _replaySession != null ? _replaySession.CurrentRequestIndex : 0;

            for (int i = 0; i < cues.Count; i++)
            {
                ReplayDemoCue cue = cues[i];
                bool active = curReq == cue.AppliedRequestTarget;
                float bx = x + cueLblW + 4f + i * (btnW + gap);
                if (GUI.Button(new Rect(bx, y, btnW, 20f), new GUIContent(cue.ButtonLabel, cue.Description),
                    active ? cAct : cIdle))
                {
                    JumpToReplayCue(cue);
                }
            }
            y += 23f;
        }

        void DrawReplayActorsAndView(float x, ref float y, float width)
        {
            string actingLine = ReplayEffectsHoldVictory()   // do not name the winner until the city has changed hands
                ? "Final assault in progress"
                : ReplayPanelNavigation.FormatWhoIsActingLine(
                    _replaySession, seat => engine?.State?.FindFaction(seat)?.Name ?? seat);
            GUI.Label(new Rect(x, y, width, 16f), EllipsizeToWidth(uiSmall, actingLine, width), uiSmall);
            y += 17f;

            float labelW = 78f;
            GUI.Label(new Rect(x, y + 1f, labelW, 18f), "View shown:", uiSmall);
            float btnAreaW = width - labelW;
            var seats = engine != null && engine.State != null ? engine.State.Factions : null;
            int optionCount = 1 + (seats != null ? Mathf.Min(2, seats.Count) : 0);
            float gap = 4f;
            float btnW = (btnAreaW - gap * Math.Max(0, optionCount - 1)) / Math.Max(1, optionCount);

            GUIStyle btnAct = CompactButtonStyle(uiTabActive);
            GUIStyle btnIdle = CompactButtonStyle(uiButton);
            bool followSelected = string.IsNullOrEmpty(_demoPerspectiveSeat);
            if (GUI.Button(new Rect(x + labelW, y, btnW, 20f), "Follow acting", followSelected ? btnAct : btnIdle))
            {
                if (!followSelected)
                {
                    _demoPerspectiveSeat = null;
                    RefreshReplayView();
                }
            }

            if (seats != null)
            {
                for (int i = 0; i < Mathf.Min(2, seats.Count); i++)
                {
                    FactionState fac = seats[i];
                    if (fac == null) continue;
                    bool selected = string.Equals(_demoPerspectiveSeat, fac.SeatId, StringComparison.Ordinal);
                    float bx = x + labelW + (i + 1) * (btnW + gap);
                    if (GUI.Button(new Rect(bx, y, btnW, 20f), EllipsizeToWidth(uiSmall, fac.Name, btnW - 6f),
                        selected ? btnAct : btnIdle))
                    {
                        if (!selected)
                        {
                            _demoPerspectiveSeat = fac.SeatId;
                            RefreshReplayView();
                        }
                    }
                }
            }
            y += 21f;

            string viewDesc = ReplayPanelNavigation.FormatViewShownLine(
                ViewedFactionNameFromObservation(), !string.IsNullOrEmpty(_demoPerspectiveSeat));
            var tinyWrap = new GUIStyle(uiMonoTiny) { wordWrap = true, clipping = TextClipping.Clip };
            float hView = Mathf.Max(13f, tinyWrap.CalcHeight(new GUIContent(viewDesc), width));
            GUI.Label(new Rect(x, y, width, hView), viewDesc, tinyWrap);
            y += hView + 3f;
        }
    }
}
