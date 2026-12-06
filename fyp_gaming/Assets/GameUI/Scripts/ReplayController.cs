// KingdomDemo (partial) — offline match replay controller.
//
// Replays recorded matches with ZERO live LLM or network calls.
// ReplaySession owns the authoritative replay stepping; this file connects it to
// KingdomDemo's lifecycle, updates visuals and fog-of-war, and handles UI input locks.

using System;
using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        private const string ReplayLockReason = "Offline match replay (zero model calls)";

        private ReplaySession _replaySession;
        private ReplayBundle _replayBundle;
        private string _replayInitError;
        private string _replayLastViewedSeat;
        private int _replaySyncedRequestIndex = -1;
        private bool _replayFinalReportLogged;
        private ReplayPresetSet _replayPresets;

        void InitializeReplay()
        {
            if (!replayMode) return;

            uiInputLocked = true;
            uiLockReason = ReplayLockReason;
            ClearReadOnlyInspectionSelection();
            _demoPerspectiveSeat = null;
            _replayEvidenceShowVerification = false;
            _replayEvidenceInspectNext = false;
            statusMsg = "Offline match replay (0 API calls) — click visible city/army to inspect";

            _replayPresets = ReplayCatalog.LoadPresets();
            string runKey = !string.IsNullOrEmpty(replayRunId) ? replayRunId : ReplayCatalog.TreatyAttackRunId;
            _replayRunInput = runKey;
            OpenReplayRun(runKey);
        }

        /// <summary>
        /// Opens a recorded run through <see cref="ReplayCatalog"/>: discovery, validation and the LLM-only
        /// check. A failure keeps any run that is already loaded and says why; it never loads a guess.
        /// </summary>
        void OpenReplayRun(string runKey)
        {
            ReplayOpenResult open = ReplayCatalog.Open(runKey, _replayPresets != null ? _replayPresets.SearchRoots : null,
                engine != null ? engine.State.Map : null);
            if (open.Ok)
            {
                // The files are valid; can this scene draw them? Terrain cannot be rebuilt while playing.
                string cannotShow = CheckReplayVisuals(open);
                if (cannotShow != null)
                {
                    open.Status = ReplayOpenStatus.Unsupported;
                    open.Session = null;
                    open.Message = "This recording cannot be shown on the loaded scene: " + cannotShow
                        + (_replaySession != null ? ". The run already open was not changed." : ".");
                }
            }
            _replayOpenMessage = open.Message;
            _replayOpenOk = open.Ok;
            if (!open.Ok)
            {
                if (_replaySession == null)
                {
                    _replayInitError = open.Message;
                    _replayChooserOpen = true;
                }
                Debug.LogWarning("[Replay] " + open.Status + ": " + open.Message);
                return;
            }

            CancelReplaySeasonRun();
            ResetReplayEffects();   // presentation cues belong to the run being replaced
            ReleaseReplayCameraFrame();
            if (_replaySession != null) _replaySession.OnEventReplayed -= HandleReplayEvent;
            _replayInitError = null;
            _replayBundle = open.Bundle;
            _replayOpenNotes = open.Notes;
            _replayProvenance = open.Provenance;
            _replayProviderProvenance = open.ProviderProvenance;
            if (_replayBundle.Summary != null)
            {
                randomSeed = _replayBundle.Summary.Seed;
                if (!string.IsNullOrEmpty(_replayBundle.Summary.BalanceProfileKey))
                    balanceProfile = _replayBundle.Summary.BalanceProfileKey;
            }
            _replaySession = open.Session;
            _replaySession.OnEventReplayed += HandleReplayEvent;
            BindReplayEngine();
            jsonFeed.Clear();
            _replayLastViewedSeat = _replaySession.CurrentSeatId ?? SeatRotation.FirstSeat(engine.State);
            _demoPerspectiveSeat = null;
            _replaySyncedRequestIndex = -1;
            _replayFinalReportLogged = false;
            _replayShowProviderReasoning = false;
            _replayEvidenceShowVerification = false;
            _replayEvidenceInspectNext = false;
            _replayChooserOpen = false;
            _replaySubTab = "feed";
            ApplyReplayVisuals();
            ClearReadOnlyInspectionSelection();
            SyncReplayBoardAndFog();
            // With no default recording the scene starts without a replay ticker; a run opened later from the chooser
            // needs one or Play never advances. Start() starts it for the default run (ready is still false then),
            // and StartAgentTicker never starts a second loop.
            if (ready) StartAgentTicker();
            Debug.Log("[Replay] initialized with " + _replayBundle.Requests.Count + " requests from " + runKey);
        }

        void TickReplay()
        {
            if (!replayMode || _replaySession == null) return;

            HandleReplayKeyboardControls();

            // Playback is paused while the chooser is open (see ToggleReplayChooser); never advance behind it.
            // Auto-play also waits for the presentation cues of the last request to finish, so a long clash or a
            // city falling is never cut short by the next request. Pause, a manual step and reset all bypass this.
            if (_replaySession.IsPlaying && !_replayChooserOpen && !ReplayEffectsAnimating && !ReplaySeasonRunning)
            {
                _replaySession.Tick(Time.deltaTime);
            }

            if (_replaySession.CurrentRequestIndex != _replaySyncedRequestIndex)
            {
                _replaySyncedRequestIndex = _replaySession.CurrentRequestIndex;
                SyncReplayBoardAndFog();
            }

            TickReplayEffects(Time.deltaTime);
            TickReplaySeasonRun();

            if (_replaySession.IsCompleted && !_replayFinalReportLogged)
            {
                _replayFinalReportLogged = true;
                if (_replaySession.FinalReport != null)
                {
                    Debug.Log(_replaySession.FinalReport.FormatReport());
                }
            }
        }

        void HandleReplayKeyboardControls()
        {
            if (pauseMenuOpen || reportShowing || battleResultShowing || handoverShowing) return;
            if (_replayChooserOpen) return;   // typing a run id must not trigger playback keys

            if (Input.GetKeyDown(KeyCode.Space))
            {
                if (_replaySession.IsPlaying) ReplayPause();   // also interrupts a season run
                else ReplayPlay();
            }
            else if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.Period))
            {
                ReplayStepRequest();
            }
            else if (Input.GetKeyDown(KeyCode.S))
            {
                ReplayPlaySeason();
            }
            else if (Input.GetKeyDown(KeyCode.Comma))
            {
                ReplayPreviousSeason();
            }
            else if (Input.GetKeyDown(KeyCode.R))
            {
                ReplayReset();
            }
            else if (Input.GetKeyDown(KeyCode.Alpha1)) ReplaySetSpeed(0.5f);
            else if (Input.GetKeyDown(KeyCode.Alpha2)) ReplaySetSpeed(1.0f);
            else if (Input.GetKeyDown(KeyCode.Alpha3)) ReplaySetSpeed(2.0f);
            else if (Input.GetKeyDown(KeyCode.Alpha4)) ReplaySetSpeed(4.0f);
        }

        /// <summary>
        /// The one place the scene follows the replay session's engine. ReplaySession.Reset (a reset, a cue jump, a season
        /// jump) builds a new engine, so the field held here goes stale; every path that rebuilds the session, and every
        /// board sync, rebinds through this before anything reads <c>engine</c>.
        /// </summary>
        void BindReplayEngine()
        {
            if (_replaySession != null && _replaySession.Engine != null) engine = _replaySession.Engine;
        }

        void SyncReplayBoardAndFog(bool manualStep = false)
        {
            BindReplayEngine();   // whatever rebuilt the session, a sync always draws its current engine
            ReplayEffectsBeforeSync();   // end any cue still playing so this sync starts from the true board
            if (engine != null)
            {
                foreach (var kv in armyObjs)
                    if (kv.Value != null && kv.Value.activeSelf && engine.State.FindArmy(kv.Key) == null)
                        kv.Value.SetActive(false);
            }
            SyncSpectatorArmyVisuals();
            RefreshReplayView();
            ReplayEffectsAfterSync(manualStep);   // compares with the board this viewer last saw and starts the cues
        }

        void RefreshReplayView()
        {
            if (engine == null) return;
            string acting = _replaySession != null ? _replaySession.CurrentSeatId : null;
            if (!string.IsNullOrEmpty(acting)) _replayLastViewedSeat = acting;
            string fallback = !string.IsNullOrEmpty(_replayLastViewedSeat) ? _replayLastViewedSeat
                : (!string.IsNullOrEmpty(currentSeat) ? currentSeat : SeatRotation.FirstSeat(engine.State));
            currentSeat = EffectiveDemoSeat(!string.IsNullOrEmpty(acting) ? acting : fallback);
            RebuildReplayBottomFeed();
            RefreshObservation();
        }

        void DismissReplayModals()
        {
            if (!replayMode) return;
            handoverShowing = false;
            pendingReport = false;
            if (reportShowing)
            {
                reportShowing = false;
                reportScroll = Vector2.zero;
            }
        }

        string ReplayHeaderLine()
        {
            if (_replaySession == null)
            {
                return "OFFLINE REPLAY (Unavailable) — " + (_replayInitError ?? "no run loaded");
            }
            string viewed = ViewedFactionNameFromObservation();
            int season = _replaySession.CurrentSeason;
            int displayTotal = Math.Max(season, _replaySession.TotalSeasons);
            string sTotal = displayTotal > 0 ? displayTotal.ToString() : "unknown";
            string seasonName = BalanceConfig.SeasonName(Math.Max(1, season));
            string persona = _replaySession.PersonaFor(season, currentSeat);
            string winnerId = engine?.State?.WinnerSeatId;
            string winnerName = !string.IsNullOrEmpty(winnerId)
                ? (engine?.State?.FindFaction(winnerId)?.Name ?? winnerId) : null;
            string statusText = _replaySession.AudienceStatusLabel(winnerName, AnyCaptureColourHoldActive());
            ReplayProviderProvenance prov = _replayProviderProvenance ?? _replaySession.ProviderProvenance;
            string modeTag = prov != null && prov.IsFakeOrScripted
                ? "OFFLINE REPLAY [FAKE / SCRIPTED] (0 API calls)"
                : (prov != null && prov.IsUnknown
                    ? "OFFLINE REPLAY (Provider unknown, 0 API calls)"
                    : $"OFFLINE REPLAY (LLM-only, 0 API calls | {prov.SummaryTag})");
            return $"{modeTag}  |  Season {season}/{sTotal} ({seasonName})  |  {statusText}  |  Viewing: {viewed} (Persona: {persona})";
        }

        string ReplayDetailLine()
        {
            if (_replaySession == null) return "Zero API calls · mixed human/LLM replay unsupported";
            int applied = _replaySession.EventFeed.Count;
            int totalReq = _replaySession.TotalRequests;
            string viewed = ViewedFactionNameFromObservation();
            return $"Step {applied}/{totalReq}  |  Map & tabs: {viewed}'s observation (fog)  |  {_replaySession.ConciseRuleDifferencesLabel()}";
        }

        public string GetDisplayedSummarySnapshot()
            => _replaySession != null ? _replaySession.GetDisplayedSummarySnapshot() : ("OFFLINE REPLAY — " + (_replayInitError ?? "loading"));

        void ReplayPlay()
        {
            CancelReplaySeasonRun();   // Play is ordinary auto-play, not a season run
            if (_replaySession != null) _replaySession.Play();
        }

        void ReplayPause()
        {
            CancelReplaySeasonRun();   // Pause interrupts a season run
            if (_replaySession != null) _replaySession.Pause();
        }

        void ReplayStepRequest()
        {
            if (_replaySession == null) return;
            CancelReplaySeasonRun();
            _replaySession.StepRequest();
            _replaySyncedRequestIndex = _replaySession.CurrentRequestIndex;
            SyncReplayBoardAndFog(true);
        }

        void ReplayReset()
        {
            if (_replaySession == null) return;
            CancelReplaySeasonRun();
            ResetReplayEffects();
            ReleaseReplayCameraFrame();
            jsonFeed.Clear();
            _replaySession.Reset();
            BindReplayEngine();
            _demoPerspectiveSeat = null;
            _replaySyncedRequestIndex = -1;
            _replayFinalReportLogged = false;
            ApplyReplayVisuals();
            ClearReadOnlyInspectionSelection();
            SyncReplayBoardAndFog();
        }

        void HandleReplayEvent(ReplayFeedEvent evt)
        {
            if (evt == null) return;
            RebuildReplayBottomFeed();
        }

        void RebuildReplayBottomFeed()
        {
            jsonFeed.Clear();
            var feed = _replaySession != null ? _replaySession.EventFeed : null;
            if (feed == null || feed.Count == 0) return;
            int start = Math.Max(0, feed.Count - 4);
            for (int i = start; i < feed.Count; i++)
            {
                var evt = feed[i];
                if (evt == null) continue;
                if (IsForeignSeatHiddenInView(evt.SeatId))
                {
                    jsonFeed.Add($"[Replay S{evt.Season} {evt.Faction}] {evt.ConsequenceForPerspective(_demoPerspectiveSeat)}");
                }
                else
                {
                    string okMark = evt.ResultOk ? "✓ " : "✗ ";
                    jsonFeed.Add($"{okMark}[Replay S{evt.Season} {evt.Faction}] {evt.PlainActionOrSummary()} — {evt.FormatInlineFeedStatement()}");
                }
            }
        }

        void ReplaySetSpeed(float multiplier)
        {
            if (_replaySession != null) _replaySession.SetSpeed(multiplier);
        }
    }
}
