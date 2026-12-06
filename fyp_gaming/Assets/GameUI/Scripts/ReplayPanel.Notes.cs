// KingdomDemo (partial) — read-only Model Memory subtab for Replay & Spectator.
//
// Displays ONLY memory notes explicitly written by the currently viewed seat up to the active step,
// respecting perspective lock and never synthesizing memory from engine logs or provider reasoning.

using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        private Vector2 _replayNotesScroll;
        private Vector2 _spectatorNotesScroll;

        void DrawReplayNotes(float x, float y, float width, float height)
        {
            if (_replaySession == null) return;
            string viewedFaction = ViewedFactionNameFromObservation();
            GUI.Label(new Rect(x, y, width, 16f),
                EllipsizeToWidth(uiPanelTitle, $"MODEL MEMORY — {viewedFaction}", width), uiPanelTitle);
            y += 16f;
            GUI.Label(new Rect(x, y, width, 15f), ReplayPanelNavigation.ModelMemoryHelperText, uiSmall);
            y += 17f;
            float viewH = Mathf.Max(24f, height - 33f);

            var notes = _replaySession.VisibleNotesForSeat(currentSeat);
            string body = ReplayPanelNavigation.FormatModelMemoryBody(
                notes,
                viewedFaction,
                _replaySession.HasDeliberationNotesSupport(),
                _replaySession.HasHistoricalNotesCaptureUnavailable(),
                currentSeat);

            float innerW = Mathf.Max(80f, width - 18f);
            float contentH = Mathf.Max(viewH, uiSmallWrap.CalcHeight(new GUIContent(body), innerW) + 12f);
            _replayNotesScroll = GUI.BeginScrollView(
                new Rect(x, y, width, viewH), _replayNotesScroll, new Rect(0f, 0f, innerW, contentH));
            GUI.TextArea(new Rect(0f, 0f, innerW, contentH), body, uiSmallWrap);
            GUI.EndScrollView();
        }

        void DrawSpectatorNotes(float x, float y, float width, float height, SpectatorSession session)
        {
            if (session == null)
            {
                GUI.Label(new Rect(x, y, width, 30f), "Model Memory unavailable before spectator starts.", uiSmallWrap);
                return;
            }
            var notes = session.VisibleNotesForSeat(currentSeat);
            string body = DemoInspectionExtractor.FormatNotesList(
                notes,
                ViewedFactionNameFromObservation(),
                session.HasDeliberationNotesSupport(agentConfig),
                false,
                currentSeat);

            float innerW = Mathf.Max(80f, width - 18f);
            float contentH = Mathf.Max(height, uiMonoWrap.CalcHeight(new GUIContent(body), innerW) + 12f);
            _spectatorNotesScroll = GUI.BeginScrollView(
                new Rect(x, y, width, height), _spectatorNotesScroll, new Rect(0f, 0f, innerW, contentH));
            GUI.TextArea(new Rect(0f, 0f, innerW, contentH), body, uiMonoWrap);
            GUI.EndScrollView();
        }
    }
}
