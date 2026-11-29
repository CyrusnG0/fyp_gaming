// KingdomDemo (partial) — story-first side panel for LIVE SPECTATOR mode.
//
// Shows which faction is acting, what seat-filtered observation is displayed, what action the model
// chose alongside its own authored explanation, and what changed as a result. Developer telemetry
// (token usage, file paths, truncation reports, prompt/response payloads) sits behind [Evidence].

using System;
using System.Globalization;
using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        static Rect SpectatorPanelArea()
            => new Rect(SidePanelX, SidePanelY, SidePanelWidth, SpectatorPanelHeight);

        private string _spectatorSubTab = "story";

        void DrawSpectatorPanel()
        {
            Rect area = SpectatorPanelArea();
            uiRects.Add(area);
            DrawBackdrop(area, CurrentSeatAccent());

            SpectatorSession session = spectatorSession;
            float x = area.x + PanelPadX;
            float width = area.width - PanelPadX * 2f;
            float y = area.y + 8f;

            string title = agentFakeMode ? "LIVE SPECTATOR (FAKE)" : "LIVE SPECTATOR";
            GUI.Label(new Rect(x, y, width - 168f, 20f),
                EllipsizeToWidth(uiPanelTitle, title, width - 168f), uiPanelTitle);
            GUIStyle cAct = CompactButtonStyle(uiTabActive);
            GUIStyle cIdle = CompactButtonStyle(uiButton);
            if (GUI.Button(new Rect(x + width - 164f, y, 52f, 20f), "Story", _spectatorSubTab == "story" ? cAct : cIdle))
            { _spectatorSubTab = "story"; _spectatorShowEvidence = false; }
            if (GUI.Button(new Rect(x + width - 108f, y, 50f, 20f), "Notes", _spectatorSubTab == "notes" ? cAct : cIdle))
            { _spectatorSubTab = "notes"; _spectatorShowEvidence = false; }
            if (GUI.Button(new Rect(x + width - 54f, y, 54f, 20f), "Evid.", _spectatorSubTab == "evidence" || _spectatorShowEvidence ? cAct : cIdle))
            { _spectatorSubTab = "evidence"; _spectatorShowEvidence = true; }
            y += 22f;

            if (session == null)
            {
                GUI.Label(new Rect(x, y, width, 28f),
                    "Unavailable: " + (spectatorSetupError ?? "spectator has not started"), uiReasonWrap);
                y += 30f;
                GUI.Label(new Rect(x, y, width, 28f),
                    DemoDisclosurePolicy.SeatObservationLabel(ViewedFactionNameFromObservation()), uiSmallWrap);
                DrawSpectatorControls(area, null);
                return;
            }

            string activeName = !string.IsNullOrEmpty(session.ActiveFactionName)
                ? session.ActiveFactionName
                : ViewedFactionNameFromObservation();
            string personaSeat = !string.IsNullOrEmpty(session.ActiveSeatId) ? session.ActiveSeatId : currentSeat;
            string persona = session.PersonaFor(personaSeat, agentConfig);
            string statusLine = $"S{Mathf.Max(1, session.CurrentSeason)}/{session.SeasonsPlanned} ({BalanceConfig.SeasonName(Mathf.Max(1, session.CurrentSeason))}) | {activeName} (persona: {persona}) | {session.HonestStatusLabel}";
            if (!string.IsNullOrEmpty(FinalOutcomeLabel())) statusLine = FinalOutcomeLabel();
            bool warnStatus = session.State == SpectatorState.Failed
                || (session.State == SpectatorState.Paused && !string.Equals(session.PauseReason, "stopped by host", StringComparison.Ordinal));
            GUI.Label(new Rect(x, y, width, 16f),
                EllipsizeToWidth(warnStatus ? uiReason : uiSmall, statusLine, width),
                warnStatus ? uiReason : uiSmall);
            y += 18f;

            DrawDemoPerspectiveBar(x, ref y, width, session.ActiveSeatId, RefreshSpectatorView);
            DrawSpectatorSeasonPipsCompact(x, y, width, session);
            y += 10f;

            float bodyBottom = area.y + SpectatorControlsRowY - 6f;
            float bodyH = Mathf.Max(80f, bodyBottom - y);

            if (_spectatorShowEvidence || _spectatorSubTab == "evidence")
            {
                DrawSpectatorEvidence(x, y, width, bodyH, session);
                DrawSpectatorControls(area, session);
                return;
            }
            if (_spectatorSubTab == "notes")
            {
                DrawSpectatorNotes(x, y, width, bodyH, session);
                DrawSpectatorControls(area, session);
                return;
            }

            DrawSpectatorStoryView(x, y, width, bodyH, session);
            DrawSpectatorControls(area, session);
        }

        void DrawSpectatorStoryView(float x, float y, float width, float bodyH, SpectatorSession session)
        {
            SpectatorActionEntry latest = session.LatestActionEntry;
            float cardH = Mathf.Min(190f, Mathf.Max(130f, bodyH * 0.68f));

            if (latest == null)
            {
                string activeWho = !string.IsNullOrEmpty(session.ActiveFactionName) ? session.ActiveFactionName : "model";
                string waiting = session.State == SpectatorState.Running
                    ? $"Waiting for {activeWho}'s first decision..."
                    : "No model actions have executed yet.";
                DrawActionExplanationCard(x, y, width, cardH,
                    $"{activeWho} — {session.HonestStatusLabel}",
                    "No engine outcome yet",
                    true,
                    DemoDisclosurePolicy.NoExplanationRecorded,
                    "No state change recorded yet.",
                    null);
            }
            else
            {
                bool maskForeign = IsForeignSeatHiddenInView(latest.SeatId);
                string header = maskForeign
                    ? $"{latest.FactionName} (S{latest.Season}) — opponent turn"
                    : $"{latest.FactionName} (S{latest.Season} R{latest.RequestIndex}) — {latest.PlainAction}";
                string outcome = DemoDisclosurePolicy.ResolveCardOutcome(
                    maskForeign, latest.ResultOk, latest.OutcomeLabel, out bool displayOk);
                string explanation = maskForeign
                    ? DemoDisclosurePolicy.HiddenOpponentExplanation
                    : latest.ExplanationOrNone();
                string consequence = maskForeign
                    ? latest.ConsequenceForPerspective(_demoPerspectiveSeat)
                    : latest.ConsequenceForPerspective(null);
                string recContext = maskForeign
                    ? "Hidden in locked seat view (opponent observation & prompt trim hidden)."
                    : (!string.IsNullOrEmpty(latest.RecordedContextSummary) ? latest.RecordedContextSummary : null);
                string nextHint = !string.IsNullOrEmpty(session.ActiveFactionName)
                    ? $"Active/next seat: {session.ActiveFactionName} (S{session.CurrentSeason}) · Viewing {ViewedFactionNameFromObservation()}"
                    : null;
                DrawActionExplanationCard(x, y, width, cardH,
                    header, outcome, displayOk, explanation, consequence, nextHint, recContext);
            }
            y += cardH + 4f;

            float rem = Mathf.Max(0f, bodyH - (cardH + 4f));
            if (rem >= 40f)
            {
                DrawSpectatorScoreStrip(x, y, width, session);
                y += 38f;
                rem -= 38f;
            }

            if (rem >= 26f)
            {
                DrawSpectatorRecentFeed(x, y, width, rem, session);
            }
        }

        void DrawSpectatorScoreStrip(float x, float y, float width, SpectatorSession session)
        {
            int factions = Mathf.Min(2, engine.State.Factions.Count);
            float colW = (width - SpectatorColumnGap) * 0.5f;
            var scores = session.Scoreboard();

            for (int i = 0; i < factions; i++)
            {
                FactionState fac = engine.State.Factions[i];
                SpectatorScore sc = scores.Find(s => s.SeatId == fac.SeatId);
                float colX = x + i * (colW + SpectatorColumnGap);
                Color color = factionColors.TryGetValue(fac.SeatId, out var fc) ? fc : Ink;
                bool masked = IsForeignSeatHiddenInView(fac.SeatId);

                var prev = uiSmall.normal.textColor;
                uiSmall.normal.textColor = color;
                GUI.Label(new Rect(colX, y, colW, 14f),
                    EllipsizeToWidth(uiSmall, $"{fac.Name} ({SpectatorControllerLabel(fac.SeatId)})", colW), uiSmall);
                uiSmall.normal.textColor = prev;

                string line1 = masked
                    ? "Resources: hidden (fog)"
                    : $"G:{sc?.Gold ?? 0} F:{sc?.Food ?? 0} P:{sc?.Population ?? 0} Gar:{sc?.Garrison ?? 0}";
                GUI.Label(new Rect(colX, y + 14f, colW, 14f),
                    EllipsizeToWidth(uiMonoTiny, line1, colW), uiMonoTiny);
            }
        }

        void DrawSpectatorRecentFeed(float x, float y, float width, float height, SpectatorSession session)
        {
            GUI.Label(new Rect(x, y, width, 14f), "Recent steps (actions, inquiries, notes & replies)", uiSmall);
            y += 14f;
            var feed = session.ActionFeed;
            int maxLines = Mathf.Min(3, Mathf.Max(0, Mathf.FloorToInt((height - 14f) / 14f)));
            int start = Mathf.Max(0, feed.Count - maxLines);
            for (int i = start; i < feed.Count; i++)
            {
                SpectatorActionEntry entry = feed[i];
                bool masked = IsForeignSeatHiddenInView(entry.SeatId);
                string text = masked
                    ? $"S{entry.Season} {entry.FactionName}: (opponent details hidden in seat view)"
                    : $"S{entry.Season} {entry.FactionName}: {entry.PlainAction} -> {(entry.ResultOk ? "ok" : "no")}";
                GUI.Label(new Rect(x, y + (i - start) * 14f, width, 14f),
                    EllipsizeToWidth(uiMonoTiny, text, width), uiMonoTiny);
            }
        }

        void DrawSpectatorSeasonPipsCompact(float x, float y, float width, SpectatorSession session)
        {
            int planned = Mathf.Max(1, Mathf.Min(session.SeasonsPlanned, 12));
            float pipW = Mathf.Min(SpectatorPipWidth, (width - 80f) / planned);
            for (int i = 0; i < planned; i++)
            {
                var pip = new Rect(x + i * pipW, y, Mathf.Max(4f, pipW - 3f), SpectatorPipHeight);
                bool played = i < session.SeasonsPlayed;
                bool current = !played && i == session.SeasonsPlayed
                    && session.State != SpectatorState.Completed;
                FillRect(pip, played ? AccentGold : current ? TabSelected : ButtonDisabled);
            }
        }

        void DrawSpectatorControls(Rect area, SpectatorSession session)
        {
            float x = area.x + PanelPadX;
            float width = area.width - PanelPadX * 2f;
            float y = area.y + SpectatorControlsRowY;
            int cap = agentConfig != null ? agentConfig.MaxTotalRequests : 0;
            int requests = session != null ? session.TotalRequests : 0;
            bool running = session != null && session.State == SpectatorState.Running;
            bool paused = session != null && session.State == SpectatorState.Paused;
            bool canExtend = session != null && session.State != SpectatorState.Failed
                && cap - requests >= 12 && engine.State.WinnerSeatId == null;

            float buttonWidth = (width - SpectatorButtonGap * 2f) / 3f;
            SpectatorButton(new Rect(x, y, buttonWidth, SpectatorButtonHeight), "Stop", running, StopSpectator);
            SpectatorButton(new Rect(x + buttonWidth + SpectatorButtonGap, y, buttonWidth, SpectatorButtonHeight),
                            "Resume", paused, ResumeSpectator);
            SpectatorButton(new Rect(x + (buttonWidth + SpectatorButtonGap) * 2f, y, buttonWidth, SpectatorButtonHeight),
                            "+3 seasons", canExtend, () => ExtendSpectator(3));

            string footerStatus = session != null && !string.IsNullOrEmpty(session.PauseReason) && session.State != SpectatorState.Running
                ? "Status note: " + session.PauseReason
                : (string.IsNullOrEmpty(spectatorSummaryPath) ? "Run record: pending"
                    : spectatorSummaryPath.StartsWith("runs/", StringComparison.Ordinal)
                        ? "Run record saved (see Evidence for path)" : "Run record save failed");
            DrawFittedLabel(new Rect(x, area.y + SpectatorSummaryRowY, width, SpectatorSummaryHeight),
                            EllipsizeToWidth(uiMono, footerStatus, width), uiMono, spectatorSummaryPath);
        }

        void DrawSpectatorTurnControl()
        {
            var rect = new Rect(EndTurnX, EndTurnY, EndTurnWidth, EndTurnHeight);
            uiRects.Add(rect);
            SpectatorSession session = spectatorSession;
            if (session != null && session.State == SpectatorState.Running)
            {
                if (GUI.Button(rect, "Stop pilot", uiButton)) StopSpectator();
            }
            else if (session != null && session.State == SpectatorState.Paused)
            {
                if (GUI.Button(rect, "Resume", uiButton)) ResumeSpectator();
            }
            else
            {
                var previous = GUI.enabled;
                GUI.enabled = false;
                string label = session == null ? "Unavailable"
                    : session.State == SpectatorState.Completed ? session.HonestStatusLabel
                    : session.State == SpectatorState.Failed ? "Pilot failed"
                    : "Starting";
                GUI.Button(rect, EllipsizeToWidth(uiSmall, label, EndTurnWidth - 8f), uiButtonDisabled);
                GUI.enabled = previous;
            }
        }

        void SpectatorButton(Rect rect, string label, bool enabled, Action action)
        {
            if (GUI.Button(rect, label, enabled ? uiButton : uiButtonDisabledSmall) && enabled) action?.Invoke();
        }

        string SpectatorControllerLabel(string seatId)
        {
            if (engine == null || string.IsNullOrEmpty(seatId)) return "LLM";
            int index = engine.State.Factions.FindIndex(f => f.SeatId == seatId);
            return index >= 0 && index < 26 ? "LLM " + (char)('A' + index) : "LLM";
        }

        string SpectatorElapsed(SpectatorSession session)
        {
            DateTime end = session.EndedUtc ?? DateTime.UtcNow;
            double seconds = (end - session.StartedUtc).TotalSeconds;
            if (seconds < 0) seconds = 0;
            return Math.Round(seconds).ToString("0", CultureInfo.InvariantCulture) + "s";
        }

        static string SpectatorCommandField(string json, string field)
        {
            if (string.IsNullOrEmpty(json)) return null;
            if (!StrictJson.TryParse(json, out JsonNode root, out _) || !(root is JsonObject obj)) return null;
            if (!obj.TryGet(field, out JsonNode node) || node == null) return null;
            if (node is JsonString text) return text.Value;
            if (node is JsonInt number) return number.Value.ToString(CultureInfo.InvariantCulture);
            return null;
        }

        static string CompactCount(long value)
        {
            if (value < 1000) return value.ToString(CultureInfo.InvariantCulture);
            if (value < 1000000)
                return (value / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "k";
            return (value / 1000000.0).ToString("0.#", CultureInfo.InvariantCulture) + "M";
        }
    }
}
