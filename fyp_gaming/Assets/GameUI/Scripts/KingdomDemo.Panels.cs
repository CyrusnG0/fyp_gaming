// KingdomDemo (partial) — the IMGUI shell and shared panel helpers.
//
// City/army order panels live in KingdomDemo.SelectionPanels.cs; the docked agent details live in
// KingdomDemo.AgentPanel.cs. This file keeps the per-frame OnGUI order and the small shared helpers.

using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        // ------------------------------------------------------------------ UI

        void OnGUI()
        {
            uiRects.Clear();
            BeginUiFrame();
            PrepareUiTheme();

            if (!ready)
            {
                GUI.Label(new Rect(20, 20, 900, 40), "KingdomDemo init failed: " + initError, uiTitle);
                return;
            }

            if (pauseMenuOpen)
            {
                DrawPauseMenu();
                return;
            }

            if (battleResultShowing)
            {
                DrawBattleResultModal(uiBody, uiButton, uiTitle);
                return;
            }

            // The spectator loop must never be blocked by a court report or a hotseat handover.
            if (spectatorMode) DismissSpectatorModals();
            if (replayMode) DismissReplayModals();

            // Between human seats the whole screen is replaced by the handover blocker: the previous
            // player must not see the next player's map, panels or report (hotseat rule).
            if (handoverShowing)
            {
                DrawHandoverOverlay(uiTitle, uiBody);
                return;
            }

            if (engine == null || obs == null || string.IsNullOrEmpty(currentSeat))
            {
                GUI.Label(new Rect(20, 20, 1100, 40),
                    "KingdomDemo is waiting for game state to finish initializing.", uiTitle);
                return;
            }

            var fac = engine.State.FindFaction(currentSeat);
            if (fac == null)
            {
                GUI.Label(new Rect(20, 20, 1100, 40),
                    "KingdomDemo cannot find the current seat: " + currentSeat, uiTitle);
                return;
            }

            // 一統天下 (design §13): the game is decided — the land is one, there is nothing left to order.
            bool scoredReplayOrSpectator = (spectatorMode || replayMode)
                && CompactScenario.UsesFrontierScore(engine.State.ScenarioId);
            if (!scoredReplayOrSpectator && (engine.State.WinnerSeatId != null || engine.HasEndedInDraw)
                && !ReplayEffectsHoldVictory())   // replay: let the capture be seen before the banner covers the map
            {
                DrawVictoryBanner(uiTitle, uiBody);
                return;
            }

            bool hotseat = SeatRotation.HumanSeats(engine.State).Count > 1;
            DrawTopBar(fac);
            DrawTabColumn();
            DrawEndTurnButton(fac, hotseat);

            // Observation-authorized name tags are drawn early so every panel and modal sits above them.
            DrawCityLabels();
            DrawReplayEffectLabels();
            DrawSelectedArmyLabel();

            // selection + location popup (map view only; the court report / reclaim briefing are modals over it)
            if (activeTab == "map")
            {
                if (!reportShowing && !reclaimBriefingShowing)
                {
                    if (replayMode)
                    {
                        DrawReplayPanel();
                        DrawReadOnlySelectionPanels();
                    }
                    else if (spectatorMode)
                    {
                        // Read-only selection inspection; the spectator cannot issue orders.
                        DrawSpectatorPanel();
                        DrawReadOnlySelectionPanels();
                    }
                    else
                    {
                        if (selCity != null) DrawCityPanel(selCity, uiBody, uiButton);
                        else if (selArmy != null) DrawArmyPanel(selArmy, uiBody, uiButton);
                        DrawLocationChoice(uiBody, uiButton);
                    }
                }
            }

            DrawStatusBar();

            // A locked LLM turn may never expose a tab body. ShowTab also refuses to switch, but the
            // draw path keeps the invariant even if some other code changes activeTab.
            bool tabBodyAllowed = !(uiInputLocked && !spectatorMode && !replayMode);
            if (activeTab != "map" && !reportShowing && !reclaimBriefingShowing && tabBodyAllowed)
                DrawTabPanel(uiBody, uiButton, uiTitle, uiMono);
            if (reportShowing) DrawReport(uiBody, uiButton, uiTitle);
            else if (reclaimBriefingShowing) DrawReclaimBriefingModal();

            // HUD overlay, not the map-tab branch: Cancel / Take control stay reachable even while locked.
            if (!spectatorMode && !replayMode && !reportShowing && !reclaimBriefingShowing && agentHasSeat)
                DrawAgentPanel(AgentPanelArea());

            if (!reportShowing && !reclaimBriefingShowing && !replayMode) DrawAgentChat();

            if (!reportShowing && !reclaimBriefingShowing) DrawFactionControlPanel();

            HandleClicks();

            // Tooltips are drawn last, above every panel, and never influence the click test above.
            DrawTooltip();
        }

        void PlannedLabel(Rect r, string text, GUIStyle style)
        {
            bool prev = GUI.enabled;
            GUI.enabled = false;      // grayed out: designed, not yet implemented
            GUI.Label(r, text, style);
            GUI.enabled = prev;
        }

        string OwnerName(CityView city)
        {
            if (city.IsNeutral) return "Neutral";
            var f = engine.State.FindFaction(city.OwnerSeatId);
            return f != null ? f.Name : "?";
        }
    }
}
