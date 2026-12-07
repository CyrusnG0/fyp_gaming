using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LuanShi.Engine
{
    /// <summary>One-click demo cue on a named match recording.</summary>
    public sealed class ReplayDemoCue
    {
        public string ButtonLabel;
        public int AppliedRequestTarget;
        public string PreferredPerspectiveSeat;
        public string StatusMessage;
        public string Description;
        /// <summary>The scene frames the attacking army and the city it will strike, in the map area clear of the replay panel.</summary>
        public bool FrameUpcomingAssault;
    }

    /// <summary>
    /// Pure C# presentation and navigation helpers for the audience-facing Replay panel.
    /// Converts internal protocol labels into plain descriptions while keeping raw prompts,
    /// SHA-256 hashes, and token counts strictly inside the Evidence panel.
    /// </summary>
    public static class ReplayPanelNavigation
    {
        public const string ModelMemoryTabLabel = "Model Memory";
        public const string ModelMemoryHelperText = "What this faction saved for its next turn.";
        public const int ClosingPlanCueRequest = 317;
        public const int BeforeFieldAttackCueAppliedRequest = 323; // Immediately before request #324.
        public const int FieldAttackCueRequest = 324;

        private static readonly ReplayDemoCue[] AllianceCues =
        {
            new ReplayDemoCue
            {
                ButtonLabel = "1. Closing plan (#317)",
                AppliedRequestTarget = ClosingPlanCueRequest,
                PreferredPerspectiveSeat = "seat-0",
                StatusMessage = "At #317 (Season 23): Wei's closing plan. Open Model Memory or jump to Cue 2.",
                Description = "Wei writes its two-step victory plan at the end of Season 23.",
            },
            new ReplayDemoCue
            {
                ButtonLabel = "2. Before attack (#324)",
                AppliedRequestTarget = BeforeFieldAttackCueAppliedRequest,
                PreferredPerspectiveSeat = null,
                StatusMessage = "Before #324 (Season 24): Wei carried its plan forward. Click Step or Play for the attack.",
                Description = "Season 24 opening reflection immediately before Wei attacks Shu's field army at #324.",
                FrameUpcomingAssault = true,
            },
        };

        public static bool IsAllianceAndFinalPlan(ReplayBundle bundle, string fallbackRunId = null)
        {
            string id = !string.IsNullOrEmpty(bundle?.Summary?.RunId) ? bundle.Summary.RunId : fallbackRunId;
            return string.Equals(id?.Trim(), ReplayCatalog.AllianceFinalPlanRunId, StringComparison.Ordinal);
        }

        public static IReadOnlyList<ReplayDemoCue> DemoCuesForRun(ReplayBundle bundle, string fallbackRunId = null)
            => IsAllianceAndFinalPlan(bundle, fallbackRunId) ? AllianceCues : Array.Empty<ReplayDemoCue>();

        /// <summary>
        /// Steps a replay session cleanly to <paramref name="targetAppliedCount"/> applied requests.
        /// Always resets from opening state and pauses playback so the presenter remains in control.
        /// </summary>
        public static int JumpSessionToAppliedRequest(ReplaySession session, int targetAppliedCount)
        {
            if (session == null) return 0;
            int clamped = Math.Max(0, Math.Min(targetAppliedCount, session.TotalRequests));
            session.Reset();
            session.Pause();
            while (session.CurrentRequestIndex < clamped && !session.IsCompleted)
            {
                if (!session.StepRequest()) break;
            }
            session.Pause();
            return session.CurrentRequestIndex;
        }

        /// <summary>
        /// Returns chooser presets with Alliance and final plan placed first by name, merging
        /// curated semester matches if a custom local file omitted them.
        /// </summary>
        public static List<ReplayPreset> BuildOrderedChooserPresets(ReplayPresetSet presetSet)
        {
            var ordered = new List<ReplayPreset>();
            var seenRunIds = new HashSet<string>(StringComparer.Ordinal);

            void AddUnique(ReplayPreset p)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.RunId)) return;
                if (seenRunIds.Add(p.RunId.Trim())) ordered.Add(p);
            }

            if (presetSet?.Presets != null)
            {
                foreach (ReplayPreset p in presetSet.Presets)
                    if (p != null && string.Equals(p.RunId?.Trim(), ReplayCatalog.AllianceFinalPlanRunId, StringComparison.Ordinal))
                        AddUnique(p);
            }
            foreach (ReplayPreset p in ReplayCatalog.CuratedSemesterPresets)
                if (string.Equals(p.RunId, ReplayCatalog.AllianceFinalPlanRunId, StringComparison.Ordinal))
                    AddUnique(p);

            if (presetSet?.Presets != null)
                foreach (ReplayPreset p in presetSet.Presets) AddUnique(p);

            foreach (ReplayPreset p in ReplayCatalog.CuratedSemesterPresets) AddUnique(p);
            foreach (ReplayPreset p in ReplayCatalog.BuiltInPresets) AddUnique(p);
            return ordered;
        }

        /// <summary>
        /// The seat whose map the "Follow acting" view draws: the one whose step the result card is showing, so
        /// card and map never describe different factions. Before the first step it is the seat about to act.
        /// </summary>
        public static string FollowViewSeat(ReplaySession session)
        {
            if (session == null) return null;
            string shown = session.LastAppliedFeedEvent?.SeatId;
            return !string.IsNullOrEmpty(shown) ? shown : session.CurrentSeatId;
        }

        public static string FormatWhoIsActingLine(ReplaySession session, Func<string, string> seatName)
        {
            if (session == null) return "Acting now: no match loaded";
            if (session.IsCompleted)
            {
                ReplayFeedEvent last = session.LastAppliedFeedEvent;
                string winnerId = session.Engine?.State?.WinnerSeatId;
                if (!string.IsNullOrEmpty(winnerId))
                    return $"Match finished: {ResolveSeat(winnerId, seatName)} won the game";
                return last != null
                    ? $"Match finished (last step by {last.Faction})"
                    : "Match finished";
            }

            ReplayRequestRecord next = session.NextQueuedRecord;
            if (session.CurrentRequestIndex == 0 && next != null)
                return $"Acting next: {ResolveSeat(next.SeatId, seatName)} (Season {next.Season} — press Play or Step)";

            string actingId = !string.IsNullOrEmpty(session.CurrentSeatId)
                ? session.CurrentSeatId
                : next?.SeatId;
            return $"Next to act: {ResolveSeat(actingId, seatName)} (Season {Math.Max(1, session.CurrentSeason)})";
        }

        public static string FormatViewShownLine(string viewedFactionName, bool lockedToSeat)
        {
            string who = string.IsNullOrEmpty(viewedFactionName) ? "Active faction" : viewedFactionName;
            return lockedToSeat
                ? $"View shown: Locked to {who} (fog of war — opponent plans & hidden units masked)"
                : $"View shown: {who}'s map (fog of war — follows the faction in the step shown)";
        }

        public static string FormatPlainActionHeader(ReplayFeedEvent evt, bool maskForeign)
        {
            if (evt == null) return "Opening map — no actions played yet";
            if (maskForeign)
                return $"Step {evt.TotalRequestsIndex} (Season {evt.Season}) · {evt.Faction} took an opponent turn";

            string what = evt.IsStrategicNote
                ? (evt.NoteSavedOk ? "Saved a plan to Model Memory for next turn" : "Attempted to save Model Memory (rejected)")
                : evt.PlainActionOrSummary();
            return $"Step {evt.TotalRequestsIndex} (Season {evt.Season}) · {evt.Faction}: {what}";
        }

        public static string FormatPlainOutcome(ReplayFeedEvent evt, bool maskForeign, out bool displayOk)
        {
            if (evt == null)
            {
                displayOk = true;
                return "Press Play or Step to watch the match";
            }
            if (maskForeign)
            {
                displayOk = true;
                return "Opponent action (details hidden in locked faction view)";
            }

            displayOk = evt.ResultOk;
            if (evt.IsStrategicNote && evt.ResultOk)
                return "Saved to Model Memory (no board change)";
            if (!string.IsNullOrEmpty(evt.ActionType) && evt.OutcomeLabel != null
                && evt.OutcomeLabel.StartsWith("Read-only inquiry answered", StringComparison.Ordinal))
                return "Rule/history lookup answered (no board change)";
            if (string.Equals(evt.OutcomeLabel, "Accepted by engine", StringComparison.Ordinal))
                return "Accepted by game rules";
            if (string.Equals(evt.OutcomeLabel, "Turn ended by model", StringComparison.Ordinal))
                return "Ended faction turn";
            return !string.IsNullOrEmpty(evt.OutcomeLabel) ? evt.OutcomeLabel : "Recorded";
        }

        public static void ResolvePlainStatement(ReplayFeedEvent evt, bool maskForeign,
            out string headerLabel, out string bodyText)
        {
            if (evt == null)
            {
                headerLabel = "How to watch:";
                bodyText = "Wei and Shu spend orders each season to recruit, march, negotiate, or attack. Controlling every city wins immediately.";
                return;
            }
            if (maskForeign)
            {
                headerLabel = "Model's explanation (hidden in this view):";
                bodyText = DemoDisclosurePolicy.HiddenOpponentExplanation;
                return;
            }
            if (evt.IsStrategicNote)
            {
                headerLabel = $"Saved Model Memory ({ModelMemoryHelperText}):";
                bodyText = !string.IsNullOrEmpty(evt.RecordedNoteText)
                    ? evt.RecordedNoteText
                    : "No memory text recorded.";
                return;
            }
            evt.ResolveStatementDisplay(false, out _, out bodyText, out bool isOffer);
            headerLabel = isOffer
                ? "Treaty offer sent to the other faction (no separate reason given):"
                : "Model's explanation (model's own words, not verified reasoning):";
        }

        public static string FormatPlainConsequence(ReplayFeedEvent evt, string lockedPerspectiveSeat)
        {
            if (evt == null) return "No board changes yet.";
            bool maskForeign = !string.IsNullOrEmpty(lockedPerspectiveSeat)
                && !string.Equals(lockedPerspectiveSeat, evt.SeatId, StringComparison.Ordinal);

            if (evt.IsStrategicNote && !maskForeign)
            {
                return evt.NoteSavedOk
                    ? "No board change — saved into this faction's Model Memory for its next turn."
                    : "No board change — saved memory entry was rejected.";
            }
            return evt.ConsequenceForPerspective(lockedPerspectiveSeat);
        }

        public static string FormatPlainNextHint(ReplayRequestRecord applied, ReplayRequestRecord next,
            bool isCompleted, string winnerName, Func<string, string> seatName)
        {
            if (isCompleted || next == null)
            {
                return !string.IsNullOrEmpty(winnerName)
                    ? $"Match ended ({winnerName} won) — click Reset to watch again."
                    : "End of match — click Reset to watch again, or Switch match.";
            }

            string nextFaction = ResolveSeat(next.SeatId, seatName);
            int nextNum = next.TotalRequests > 0 ? next.TotalRequests : next.RequestIndex;
            if (applied == null)
                return $"Up next (Step {nextNum}): {nextFaction} starts Season {next.Season} — click Play or Step.";
            if (next.Season != applied.Season)
            {
                string sName = BalanceConfig.SeasonName(Math.Max(1, next.Season));
                return $"Season {applied.Season} finished -> Season {next.Season} ({sName}) · Up next (Step {nextNum}): {nextFaction}";
            }
            if (next.TurnToken != applied.TurnToken || !string.Equals(next.SeatId, applied.SeatId, StringComparison.Ordinal))
                return $"Turn passed -> Up next (Step {nextNum}): {nextFaction} (Season {next.Season})";
            return $"Up next (Step {nextNum}): {nextFaction} continues Season {next.Season}";
        }

        public static string FormatModelMemoryBody(IReadOnlyList<DemoNoteEntry> notes, string factionName,
            bool notesSupported, bool historicalUnavailable, string viewerSeatId)
        {
            string who = string.IsNullOrEmpty(factionName) ? (viewerSeatId ?? "this faction") : factionName;
            var sb = new StringBuilder(512);
            sb.AppendLine($"Viewing {who}'s saved Model Memory (private to {who}).");

            if (historicalUnavailable)
            {
                sb.AppendLine();
                sb.Append("Model Memory was not recorded in this historical match.");
                return sb.ToString();
            }

            if (notes == null || notes.Count == 0)
            {
                sb.AppendLine();
                sb.Append(notesSupported
                    ? $"{who} has not saved any Model Memory up to this step."
                    : $"Model Memory was turned off for {who} in this match.");
                return sb.ToString();
            }

            sb.AppendLine();
            for (int i = notes.Count - 1; i >= 0; i--)
            {
                DemoNoteEntry n = notes[i];
                if (n == null) continue;
                int stepNum = n.TotalRequestsIndex > 0 ? n.TotalRequestsIndex : n.RequestIndex;
                if (!n.IsValid)
                {
                    sb.AppendLine($"[Season {n.Season}, Step {stepNum} · Rejected ({n.ErrorCode ?? "invalid"})]");
                    if (!string.IsNullOrEmpty(n.Text)) sb.AppendLine(n.Text);
                }
                else
                {
                    string statusTag = n.IsLatestForSeat ? "ACTIVE FOR NEXT TURN" : "Earlier saved entry";
                    sb.AppendLine($"[Season {n.Season}, Step {stepNum} · {statusTag}]");
                    sb.AppendLine(n.Text);
                    if (n.TrimmedByPromptAssembly && n.NextPromptRequestNumber.HasValue)
                        sb.AppendLine($"Delivery: dropped by prompt limit before step #{n.NextPromptRequestNumber.Value}");
                    else if (n.LinkedToNextPrompt && n.NextPromptRequestNumber.HasValue)
                        sb.AppendLine($"Delivery: shown to {who} at step #{n.NextPromptRequestNumber.Value}");
                }
                if (i > 0) sb.AppendLine();
            }
            return sb.ToString().TrimEnd();
        }

        private static string ResolveSeat(string seatId, Func<string, string> seatName)
        {
            if (string.IsNullOrEmpty(seatId)) return "Unknown faction";
            string resolved = seatName != null ? seatName(seatId) : null;
            return !string.IsNullOrEmpty(resolved) ? resolved : seatId;
        }
    }
}
