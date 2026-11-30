// KingdomDemo (partial) — optional LLM-vs-LLM spectator pilot ("domestic-management").
//
// Both seats are driven by the SAME shared LlmTurnRunner built by KingdomDemo.Agent.cs. The headless
// SpectatorSession owns the authoritative turn/season flow; this file only ticks it, keeps the map on
// the active seat's filtered observation and exposes rehearsal hooks. The researcher panel lives in
// KingdomDemo.SpectatorPanel.cs. Scoreboard data stays in the UI and never enters a prompt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        private const string SpectatorLockReason = "Spectating LLM-vs-LLM pilot";

        private SpectatorSession spectatorSession;
        private FakeRehearsalDirector fakeDirector;
        private FakeLoopReplies fakeLoopReplies;
        private string spectatorLastActiveSeat;
        private string spectatorSummaryPath;
        private string spectatorSetupError;
        private SpectatorState spectatorSummaryNotified = SpectatorState.NotStarted;
        // Command counters of the last frame whose accepted commands were already reflected on the map.
        private int spectatorSyncedTotalActions = -1;
        private int spectatorSyncedTurnActions = -1;

        // ------------------------------------------------------------------ setup & tick

        /// <summary>Builds the conductor after InitGame/InitializeAgent. Never starts a human seat turn.</summary>
        void InitializeSpectator()
        {
            if (!spectatorMode) return;

            uiInputLocked = true;
            uiLockReason = SpectatorLockReason;
            ClearReadOnlyInspectionSelection();
            statusMsg = "Live spectator — LLM-controlled factions; click visible city/army to inspect";
            _demoPerspectiveSeat = null;
            _spectatorShowEvidence = false;
            _spectatorSubTab = "story";
            spectatorSummaryNotified = SpectatorState.NotStarted;
            spectatorSyncedTotalActions = -1;
            spectatorSyncedTurnActions = -1;

            if (engine == null || agentRunner == null)
            {
                spectatorSetupError = string.IsNullOrEmpty(agentUnavailableReason)
                    ? "Agent setup failed" : agentUnavailableReason;
                RefreshObservation();
                return;
            }

            try
            {
                spectatorSession = new SpectatorSession(engine, agentRunner, Mathf.Max(0, spectatorSeasons),
                    randomSeed, agentRecorder);
                spectatorLastActiveSeat = SeatRotation.FirstSeat(engine.State);
                if (useFakeLlm && agentFake != null)
                    ResetFakeSpectatorQueue(FirstSpectatorSeat(), Mathf.Max(0, spectatorSeasons));
                RefreshSpectatorView();
                string activeScenario = string.IsNullOrEmpty(engine.State.ScenarioId)
                    ? "default" : engine.State.ScenarioId;
                Debug.Log("[KingdomDemo] spectator pilot ready: " + spectatorSeasons + " seasons, scenario "
                          + activeScenario + ", run " + agentRunner.RunId);
            }
            catch (Exception e)
            {
                spectatorSession = null;
                spectatorSetupError = "Spectator setup failed";
                Debug.LogWarning("[KingdomDemo] spectator setup failed: " + e.Message);
            }
        }

        /// <summary>Called once per frame from the existing agent tick coroutine.</summary>
        void TickSpectator()
        {
            DismissSpectatorModals();
            SpectatorSession session = spectatorSession;
            if (session == null) return;

            session.Tick();
            // SpectatorSession executes each seat's orders inside its own host, so the UI's
            // SubmitAgentCommand (the single-LLM sync point) never sees them. Watch the conductor's
            // command counters and re-sync the banners whenever a command advanced.
            bool advanced = SpectatorCommandsAdvanced(session);
            if (advanced)
            {
                foreach (var kv in armyObjs)
                    if (kv.Value != null && kv.Value.activeSelf && engine.State.FindArmy(kv.Key) == null)
                        kv.Value.SetActive(false);
                SyncSpectatorArmyVisuals();
            }
            RefreshSpectatorView();
            UpdateSpectatorSummary(session);
        }

        /// <summary>
        /// True when the session executed at least one more command since the previous frame. The
        /// closed-turn total plus the open turn's action count covers both a march in flight and a
        /// turn that closed in this Tick, while an idle frame does no banner work.
        /// </summary>
        bool SpectatorCommandsAdvanced(SpectatorSession session)
        {
            int total = session.TotalActions;
            int current = session.Runner != null ? session.Runner.ActionsThisTurn : 0;
            bool advanced = total != spectatorSyncedTotalActions
                         || current != spectatorSyncedTurnActions;
            spectatorSyncedTotalActions = total;
            spectatorSyncedTurnActions = current;
            return advanced;
        }

        /// <summary>
        /// Presentation-only: places every banner from the engine's authoritative army positions, the
        /// same routine the human and single-LLM march paths use. Visibility is still decided by
        /// ApplyFog from the viewed seat's filtered observation, so hidden banners stay hidden.
        /// </summary>
        void SyncSpectatorArmyVisuals()
        {
            if (engine == null) return;
            foreach (ArmyState army in engine.State.Armies) EnsureArmyVisual(army);
        }

        /// <summary>Keeps the map on the selected perspective or active seat's filtered observation.</summary>
        void RefreshSpectatorView()
        {
            if (engine == null) return;
            string active = spectatorSession != null ? spectatorSession.ActiveSeatId : null;
            if (!string.IsNullOrEmpty(active)) spectatorLastActiveSeat = active;
            string fallback = !string.IsNullOrEmpty(spectatorLastActiveSeat) ? spectatorLastActiveSeat : currentSeat;
            string seat = EffectiveDemoSeat(!string.IsNullOrEmpty(active) ? active : fallback);
            if (string.IsNullOrEmpty(seat)) return;
            currentSeat = seat;
            RefreshObservation();
        }

        /// <summary>The court report/handover modals must never block a spectator loop.</summary>
        void DismissSpectatorModals()
        {
            if (!spectatorMode) return;
            handoverShowing = false;
            pendingReport = false;
            if (reportShowing)
            {
                reportShowing = false;
                reportScroll = Vector2.zero;
            }
        }

        // ------------------------------------------------------------------ fake rehearsal

        string UpcomingSpectatorSeat(SpectatorSession session)
        {
            var order = SeatRotation.PlayOrder(engine.State);
            if (order.Count == 0) return null;
            if (session == null || session.State == SpectatorState.NotStarted) return order[0];

            // After Stop/failure the last completed record is the seat that was closed; Resume
            // continues at the next boundary. With no record yet, the plan starts at the first seat.
            var records = session.TurnRecords;
            if (records.Count == 0) return order[0];
            string last = records[records.Count - 1].SeatId;
            int index = order.IndexOf(last);
            return index >= 0 && index + 1 < order.Count ? order[index + 1] : order[0];
        }

        string FirstSpectatorSeat()
        {
            var order = SeatRotation.PlayOrder(engine.State);
            return order.Count > 0 ? order[0] : null;
        }

        /// <summary>
        /// FAKE rehearsal script. Responses are queued for the whole run in turn order because the
        /// conductor opens the next seat inside Tick(); a per-frame queue would arrive too late.
        /// Every turn uses the shared FakeTurnPlan (capture march when advertised, levy, end_turn),
        /// plus scripted research, an opening treaty offer/answer and recruit -> convert_garrison -> march
        /// when those switches are on (see EnsureFakeDirector).
        /// Every summary is labelled FAKE; the deliberation rehearsal is unchanged.
        /// </summary>
        void EnqueueFakeSeatTurn(string seatId, bool openingSeason, bool firstFaction)
        {
            if (agentFake == null || engine == null || string.IsNullOrEmpty(seatId)) return;
            if (agentConfig != null && agentConfig.ReflectionLoopActive)
            {
                // THINK -> ACT -> CLOSE: replies follow the stage and seat named in each prompt.
                if (fakeLoopReplies == null) fakeLoopReplies = new FakeLoopReplies(engine);
                fakeLoopReplies.Enqueue(agentFake, FakeLoopReplies.SlotsPerSeatTurn, 200);
                return;
            }
            if (agentConfig != null && agentConfig.EnableDeliberation)
            {
                Observation seatObs = engine.Observe(seatId);
                foreach (string command in FakeTurnPlan.DeliberationRehearsal(seatObs, seatId, openingSeason, firstFaction))
                    agentFake.EnqueueSuccess(command, 200, 120, 20);
                return;
            }

            FakeRehearsalDirector director = EnsureFakeDirector();
            if (director != null) director.EnqueueSeatTurn(agentFake, 200);
        }

        /// <summary>
        /// One director per queued run. Its slots are interchangeable: each is resolved when it is dispatched,
        /// for the seat that is acting then, so a turn that ends early (a cap, a rejected order, end_turn)
        /// can never leave replies that the next seat reads as its own. Orders are scripted only when their
        /// config switch is on; the march options come from the same planner the real runner uses.
        /// </summary>
        FakeRehearsalDirector EnsureFakeDirector()
        {
            if (fakeDirector != null) return fakeDirector;
            if (engine == null) return null;
            bool spatialOn = agentConfig != null && agentConfig.SpatialContext != null
                && agentConfig.SpatialContext.IsEnabled;
            bool visibleRoutes = (agentConfig != null && agentConfig.RequireVisibleMarchRoutes) || spatialOn;
            var options = new FakeRehearsalOptions
            {
                ManualLookup = agentConfig != null && agentConfig.EnableManualLookup,
                Research = agentConfig != null && agentConfig.EnableResearch,
                Diplomacy = agentConfig != null && agentConfig.EnableDiplomacy,
                Garrison = agentConfig != null && agentConfig.EnableGarrisonConversion,
            };
            if (agentConfig != null)
            {
                options.MaxActionsPerTurn = agentConfig.MaxActionsPerTurn;
                options.MaxRequestsPerTurn = agentConfig.MaxRequestsPerTurn;
            }
            fakeDirector = new FakeRehearsalDirector(engine,
                () => spectatorSession != null ? spectatorSession.ActiveSeatId : null, options,
                seat => visibleRoutes
                    ? MovementPlanner.BuildDiversified(engine, seat, MovementPlanner.DefaultMaxOptionsPerArmy, null,
                        agentConfig.SpatialContext)
                    : MovementPlanner.Build(engine, seat),
                engine.State.Season == 1 ? 1 : 0);
            return fakeDirector;
        }

        void ResetFakeSpectatorQueue(string firstSeatId, int seasons)
        {
            if (agentFake == null) return;
            agentFake.Reset();
            fakeDirector = null;
            fakeLoopReplies = null;
            AppendFakeSpectatorPlan(firstSeatId, seasons);
        }

        void AppendFakeSpectatorPlan(string firstSeatId, int seasons)
        {
            if (agentFake == null || engine == null || seasons <= 0) return;
            var order = SeatRotation.PlayOrder(engine.State);
            if (order.Count == 0) return;
            int start = Mathf.Max(0, order.IndexOf(firstSeatId));
            for (int season = 0; season < seasons; season++)
                for (int i = 0; i < order.Count; i++)
                {
                    if (season == 0 && i < start) continue;   // resuming mid-season
                    EnqueueFakeSeatTurn(order[i], season == 0 && engine.State.Season == 1, i == 0);
                }
        }

        // ------------------------------------------------------------------ summary & controls

        /// <summary>Writes the pilot summary once per transition into Paused/Completed.</summary>
        void UpdateSpectatorSummary(SpectatorSession session)
        {
            if (session == null) return;
            if (session.State == SpectatorState.Running || session.State == SpectatorState.NotStarted)
            {
                spectatorSummaryNotified = session.State;
                return;
            }
            if (session.State != SpectatorState.Paused
                && session.State != SpectatorState.Completed
                && session.State != SpectatorState.Failed) return;
            if (spectatorSummaryNotified == session.State) return;
            spectatorSummaryNotified = session.State;

            try
            {
                string directory = agentRecorder != null ? agentRecorder.DirectoryPath
                    : Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "runs"));
                string path = new SpectatorSummary(directory)
                    .Write(session, agentConfig, agentTransport, session.Runner);
                spectatorSummaryPath = ShortSpectatorPath(path);
                Debug.Log("[KingdomDemo] spectator summary written: " + spectatorSummaryPath);
            }
            catch (Exception)
            {
                spectatorSummaryPath = "summary write failed";
                Debug.LogWarning("[KingdomDemo] spectator summary could not be written");
            }
        }

        static string ShortSpectatorPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string file = Path.GetFileName(path);
            return string.IsNullOrEmpty(file) ? path : "runs/" + file;
        }

        void StopSpectator()
        {
            SpectatorSession session = spectatorSession;
            if (session != null
                && (session.State == SpectatorState.Running || session.State == SpectatorState.NotStarted))
            {
                session.Stop();
                UpdateSpectatorSummary(session);
            }
            RefreshSpectatorView();
        }

        void ResumeSpectator()
        {
            SpectatorSession session = spectatorSession;
            if (session == null || session.State != SpectatorState.Paused) return;
            if (useFakeLlm && agentFake != null)
                ResetFakeSpectatorQueue(UpcomingSpectatorSeat(session),
                    Mathf.Max(0, session.SeasonsPlanned - session.SeasonsPlayed));
            session.Resume();
            RefreshSpectatorView();
            UpdateSpectatorSummary(session);
        }

        void ExtendSpectator(int seasons)
        {
            SpectatorSession session = spectatorSession;
            if (session == null || seasons <= 0) return;
            int cap = agentConfig != null ? agentConfig.MaxTotalRequests : 0;
            if (cap - session.TotalRequests < 12) return;
            if (useFakeLlm && agentFake != null
                && (session.State != SpectatorState.Completed || engine.State.WinnerSeatId == null))
                AppendFakeSpectatorPlan(FirstSpectatorSeat(), seasons);
            session.ExtendBy(seasons);
            RefreshSpectatorView();
        }

        /// <summary>Play-mode exit: cancel the in-flight request, write an incomplete summary, and close the gate.</summary>
        void StopSpectatorSession()
        {
            SpectatorSession session = spectatorSession;
            if (session != null
                && (session.State == SpectatorState.Running || session.State == SpectatorState.NotStarted))
            {
                try { session.Stop("play mode ended"); } catch (Exception) { }
            }
            if (spectatorMode && agentRunner != null
                && (agentRunner.State == RunnerState.Requesting || agentRunner.State == RunnerState.Executing))
                agentRunner.Cancel("play mode ended");
            if (session != null) UpdateSpectatorSummary(session);
            spectatorSession = null;
        }

        // ------------------------------------------------------------------ debug hooks

        /// <summary>One-line rehearsal status: state|season/seasons|activeSeat|requests|in|out|pause|summary.</summary>
        public string DebugSpectatorStatus()
        {
            SpectatorSession session = spectatorSession;
            string state = !spectatorMode ? "off" : session != null ? session.State.ToString() : "unavailable";
            string season = session != null
                ? session.CurrentSeason + "/" + session.SeasonsPlanned
                : "0/" + Mathf.Max(0, spectatorSeasons);
            string active = session != null && !string.IsNullOrEmpty(session.ActiveSeatId)
                ? session.ActiveSeatId : "-";
            int requests = session != null ? session.TotalRequests : 0;
            string input = session != null && session.TotalInputTokens.HasValue
                ? session.TotalInputTokens.Value.ToString(CultureInfo.InvariantCulture) : "unknown";
            string output = session != null && session.TotalOutputTokens.HasValue
                ? session.TotalOutputTokens.Value.ToString(CultureInfo.InvariantCulture) : "unknown";
            string reason = session != null ? session.PauseReason : spectatorSetupError;
            return SpectatorField(state) + "|" + season + "|" + SpectatorField(active) + "|" + requests
                 + "|" + input + "|" + output + "|" + SpectatorField(reason) + "|"
                 + SpectatorField(spectatorSummaryPath);
        }

        public void DebugStopSpectator() => StopSpectator();

        public void DebugResumeSpectator() => ResumeSpectator();

        public void DebugExtendSpectator(int seasons) => ExtendSpectator(seasons);

        static string SpectatorField(string value)
        {
            if (string.IsNullOrEmpty(value)) return "-";
            return value.Replace('|', '/').Replace('\r', ' ').Replace('\n', ' ').Trim();
        }
    }
}
