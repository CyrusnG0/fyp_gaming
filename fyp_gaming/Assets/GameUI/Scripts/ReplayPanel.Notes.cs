// KingdomDemo (partial) — read-only model-authored strategic notes subtab for Replay & Spectator.
//
// Displays ONLY notes explicitly written by the currently viewed seat up to the active step,
// respecting perspective lock and never synthesizing notes from engine memory or provider reasoning.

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
            var notes = _replaySession.VisibleNotesForSeat(currentSeat);
            string body = DemoInspectionExtractor.FormatNotesList(
                notes,
                ViewedFactionNameFromObservation(),
                _replaySession.HasDeliberationNotesSupport(),
                _replaySession.HasHistoricalNotesCaptureUnavailable(),
                currentSeat);

            float innerW = Mathf.Max(80f, width - 18f);
            float contentH = Mathf.Max(height, uiMonoWrap.CalcHeight(new GUIContent(body), innerW) + 12f);
            _replayNotesScroll = GUI.BeginScrollView(
                new Rect(x, y, width, height), _replayNotesScroll, new Rect(0f, 0f, innerW, contentH));
            GUI.TextArea(new Rect(0f, 0f, innerW, contentH), body, uiMonoWrap);
            GUI.EndScrollView();
        }

        void DrawSpectatorNotes(float x, float y, float width, float height, SpectatorSession session)
        {
            if (session == null)
            {
                GUI.Label(new Rect(x, y, width, 30f), "Notes unavailable before spectator starts.", uiSmallWrap);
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
