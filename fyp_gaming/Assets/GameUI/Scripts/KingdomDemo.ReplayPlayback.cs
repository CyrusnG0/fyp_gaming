// KingdomDemo (partial) - replay transport: play the rest of a season, jump to the previous one, snap to a rebuilt session.
//
// ReplaySession still owns what happened and in what order; this file only decides when the next request is applied
// and keeps the scene in step with a session that was rebuilt. A season run steps each recorded request through the same
// sync as the Step button, so marches, battles, defeats and captures play exactly as they do for Step. Requests that draw
// nothing (notes, inquiries, orders) are applied back to back in the same frame, so they update the panel without a wait.

using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        private const int ReplaySeasonRunStepsPerFrame = 40;

        private bool _replaySeasonRun;          // the rest of a season is being played
        private bool _replaySeasonRunEnding;    // the next season has begun; waiting for the last cue before pausing
        private int _replaySeasonRunFrom;

        bool ReplaySeasonRunning => _replaySeasonRun;

        /// <summary>Plays the rest of the current season in order, then pauses at the start of the next one (or finishes with the match).</summary>
        void ReplayPlaySeason()
        {
            if (_replaySession == null || _replaySession.IsCompleted || _replayChooserOpen) return;
            _replaySeasonRunFrom = _replaySession.CurrentSeason;
            _replaySeasonRun = true;
            _replaySeasonRunEnding = false;
            _replaySession.Play();   // reads as Playing and Pause freezes cues; this run, not the ticker, paces the steps
            statusMsg = $"Playing the rest of Season {_replaySeasonRunFrom}. It pauses when Season {_replaySeasonRunFrom + 1} begins; Pause stops it.";
        }

        void CancelReplaySeasonRun()
        {
            _replaySeasonRun = false;
            _replaySeasonRunEnding = false;
        }

        /// <summary>Called every frame from the replay tick, after the cues have advanced.</summary>
        void TickReplaySeasonRun()
        {
            if (!_replaySeasonRun) return;
            if (_replaySession == null || _replaySession.IsCompleted) { CancelReplaySeasonRun(); return; }
            if (ReplayEffectsAnimating || ReplayEffectsHoldVictory()) return;   // every cue plays out before the next order

            for (int n = 0; n < ReplaySeasonRunStepsPerFrame && _replaySeasonRun && !_replaySeasonRunEnding; n++)
            {
                bool applied = _replaySession.StepRequest();
                _replaySyncedRequestIndex = _replaySession.CurrentRequestIndex;
                if (!applied)
                {
                    // The recording ended (the session finished the match) or the replay stopped on a divergence.
                    CancelReplaySeasonRun();
                    if (!_replaySession.IsCompleted) _replaySession.Pause();
                    break;
                }
                SyncReplayBoardAndFog();
                if (_replaySession.CurrentSeason != _replaySeasonRunFrom) _replaySeasonRunEnding = true;
                if (ReplayEffectsAnimating || ReplayEffectsHoldVictory()) break;
            }

            if (_replaySeasonRunEnding && !ReplayEffectsAnimating && !ReplayEffectsHoldVictory())
            {
                CancelReplaySeasonRun();
                _replaySession.Pause();
                statusMsg = $"Season {_replaySession.CurrentSeason} begins. Paused: press Next season or Play to continue.";
            }
        }

        /// <summary>Jumps to the start of the previous season and pauses there. The chosen faction view is kept.</summary>
        void ReplayPreviousSeason()
        {
            if (_replaySession == null || _replayChooserOpen) return;
            int previous = ReplayPlaybackNavigation.PreviousSeason(_replaySession);
            if (previous <= 0) return;
            CancelReplaySeasonRun();
            ReplayPlaybackNavigation.JumpToSeasonStart(_replaySession, previous);
            SnapReplayToSession();
            ReleaseReplayCameraFrame();
            statusMsg = $"Back at the start of Season {_replaySession.CurrentSeason}. Paused: press Next season or Play to go forward.";
        }

        /// <summary>
        /// Brings the scene to a session that was just rebuilt and stepped silently (a cue or a season jump): drops in-flight
        /// cues, takes the session's new engine, redraws the board and fog for the viewed seat and shows the target as it
        /// is, with no cues for the requests in between. The viewed faction (<see cref="_demoPerspectiveSeat"/>) is the caller's to set.
        /// </summary>
        void SnapReplayToSession()
        {
            ResetReplayEffects();
            jsonFeed.Clear();
            BindReplayEngine();   // ApplyReplayVisuals below reads the engine, so rebind before it, not only at the sync
            _replaySyncedRequestIndex = _replaySession.CurrentRequestIndex;
            _replayFinalReportLogged = _replaySession.IsCompleted;
            ApplyReplayVisuals();
            ClearReadOnlyInspectionSelection();
            _fxAnimateNext = false;
            SyncReplayBoardAndFog();
            ResetReplayPanelScrolls();
        }
    }
}
