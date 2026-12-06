using System;
using System.Collections.Generic;
using System.Globalization;

namespace LuanShi.Engine
{
    public enum ReplayResultTone
    {
        Neutral = 0,
        March = 1,
        Battle = 2,
        VictoryOrCapture = 3,
        MemorySaved = 4,
        Inquiry = 5,
        WarningOrRejected = 6,
        ForeignMasked = 7,
    }

    /// <summary>
    /// Structured engine-verified summary of what changed (or stayed unchanged) during one replay step.
    /// Built purely from recorded events, before/after seat observations, and command metadata so the UI
    /// renders the actual outcome prominently without inventing state.
    /// </summary>
    public sealed class ReplayCardResult
    {
        public ReplayResultTone Tone;
        public string BadgeLabel;
        public string Headline;
        public readonly List<string> Lines = new List<string>(4);
        public string PrimarySeatId;
        public string AttackerSeatId;
        public string AttackerSideLabel;
        public string DefenderSeatId;
        public string DefenderSideLabel;
        public bool BoardChanged;

        public bool IsCapture;
        public string CaptureCityId;
        public string CaptureCityName;
        public string CaptureOldOwnerSeatId;
        public string CaptureOldOwnerName;
        public string CaptureNewOwnerSeatId;
        public string CaptureNewOwnerName;
        public string CapturePendingHeadline;

        public string ToSingleLineSummary()
        {
            if (Lines.Count == 0) return Headline ?? "No details recorded.";
            return (Headline ?? "") + " — " + string.Join("; ", Lines);
        }
    }

    /// <summary>
    /// Pure C# formatter turning recorded step events and before/after observations into a structured
    /// <see cref="ReplayCardResult"/> suitable for projector-clear replay cards.
    /// </summary>
    public static class ReplayResultFormatter
    {
        public static ReplayCardResult Build(
            ActionCommand cmd,
            bool isEndTurn,
            bool isInquiry,
            bool isNote,
            bool noteSavedOk,
            string noteText,
            bool noteLinkedInNextPrompt,
            bool noteTrimmedInNextPrompt,
            int? linkedNextReqNumber,
            string inquiryTool,
            string inquiryQuerySummary,
            int? inquiryResultChars,
            string linkedInquiryResultText,
            bool linkedInquiryDelivered,
            bool parseOk,
            bool resultOk,
            bool resultRecorded,
            string resultError,
            bool isProviderFailure,
            bool isEmptyResponse,
            string actorSeatId,
            Observation beforeObs,
            Observation afterObs,
            IReadOnlyList<EventView> events,
            IReadOnlyList<EventView> rolloverEvents,
            Func<string, string> seatLabel,
            Func<string, string> cityLabel,
            Func<string, string> armyLabel)
        {
            var r = new ReplayCardResult { PrimarySeatId = actorSeatId };
            string actorFaction = FactionName(actorSeatId, seatLabel);

            if (isInquiry)
                return BuildInquiryResult(r, actorFaction, inquiryTool, inquiryQuerySummary,
                    inquiryResultChars, linkedInquiryResultText, linkedInquiryDelivered,
                    linkedNextReqNumber, parseOk, resultError);

            if (isNote)
                return BuildMemoryResult(r, actorFaction, noteSavedOk, noteText,
                    noteLinkedInNextPrompt, noteTrimmedInNextPrompt, linkedNextReqNumber, resultError);

            if (isProviderFailure)
                return BuildNoChange(r, ReplayResultTone.WarningOrRejected, "PROVIDER ERROR · NO BOARD CHANGE",
                    $"{actorFaction} turn had a provider failure",
                    "No order was submitted because the model request failed.",
                    "Board unchanged.");

            if (isEmptyResponse)
                return BuildNoChange(r, ReplayResultTone.WarningOrRejected, "EMPTY REPLY · NO BOARD CHANGE",
                    $"{actorFaction} returned an empty reply",
                    "No valid JSON order was produced.",
                    "Board unchanged.");

            if (!parseOk)
                return BuildNoChange(r, ReplayResultTone.WarningOrRejected, "INVALID REPLY · NO BOARD CHANGE",
                    $"{actorFaction} reply could not be parsed",
                    string.IsNullOrEmpty(resultError) ? "Reply did not form a legal command." : $"Reason: {resultError}",
                    "Board unchanged.");

            if (isEndTurn)
                return BuildNoChange(r, ReplayResultTone.Neutral, "TURN ENDED · NO BOARD CHANGE",
                    $"{actorFaction} ended its turn",
                    "No further orders spent this turn.",
                    "Board unchanged.",
                    rolloverEvents, seatLabel, cityLabel);

            if (!resultRecorded)
                return BuildNoChange(r, ReplayResultTone.Neutral, "OUTCOME UNRECORDED",
                    "Outcome unestablished in recording",
                    "Before/after board delta is unavailable.",
                    null);

            if (!resultOk)
                return BuildNoChange(r, ReplayResultTone.WarningOrRejected, "REJECTED · NO BOARD CHANGE",
                    $"{actorFaction} order rejected by rules",
                    string.IsNullOrEmpty(resultError) ? "Command failed engine validation." : $"Reason: {resultError}",
                    "Board unchanged.");

            r.BoardChanged = true;

            // Prioritize highest-signal outcome from viewer-visible events: capture > field/siege battle > march > other.
            EventView capEv = LastEvent(events, "city_captured");
            if (capEv != null)
                return BuildCaptureResult(r, capEv, cmd, events, rolloverEvents, beforeObs, afterObs, seatLabel, cityLabel, armyLabel);

            EventView fieldEv = LastEvent(events, "battle_field");
            if (fieldEv != null)
                return BuildFieldBattleResult(r, fieldEv, events, rolloverEvents, beforeObs, afterObs, seatLabel, cityLabel, armyLabel);

            EventView siegeEv = LastEvent(events, "battle_siege");
            if (siegeEv != null)
                return BuildSiegeBattleResult(r, siegeEv, events, rolloverEvents, beforeObs, afterObs, seatLabel, cityLabel, armyLabel);

            EventView moveEv = LastEvent(events, "army_moved");
            if (moveEv != null)
                return BuildMarchResult(r, moveEv, events, rolloverEvents, beforeObs, afterObs, seatLabel, cityLabel, armyLabel);

            return BuildGeneralAcceptedResult(r, cmd, actorSeatId, actorFaction, events, rolloverEvents,
                beforeObs, afterObs, seatLabel, cityLabel, armyLabel);
        }

        public static ReplayCardResult BuildForeignMasked(
            string actingSeatId, string lockedSeatId, Func<string, string> seatLabel,
            Observation beforeObs, Observation afterObs,
            IReadOnlyList<EventView> viewerEvents, IReadOnlyList<EventView> rolloverEvents,
            Func<string, string> cityLabel, Func<string, string> armyLabel)
        {
            string actingFaction = FactionName(actingSeatId, seatLabel);
            string lockedFaction = FactionName(lockedSeatId, seatLabel);
            var r = new ReplayCardResult { PrimarySeatId = actingSeatId };

            EventView capEv = LastEvent(viewerEvents, "city_captured");
            if (capEv != null)
                return BuildCaptureResult(r, capEv, null, viewerEvents, rolloverEvents, beforeObs, afterObs, seatLabel, cityLabel, armyLabel);

            EventView fieldEv = LastEvent(viewerEvents, "battle_field");
            if (fieldEv != null)
                return BuildFieldBattleResult(r, fieldEv, viewerEvents, rolloverEvents, beforeObs, afterObs, seatLabel, cityLabel, armyLabel);

            EventView siegeEv = LastEvent(viewerEvents, "battle_siege");
            if (siegeEv != null)
                return BuildSiegeBattleResult(r, siegeEv, viewerEvents, rolloverEvents, beforeObs, afterObs, seatLabel, cityLabel, armyLabel);

            EventView moveEv = LastEvent(viewerEvents, "army_moved");
            if (moveEv != null)
                return BuildMarchResult(r, moveEv, viewerEvents, rolloverEvents, beforeObs, afterObs, seatLabel, cityLabel, armyLabel);

            r.Tone = ReplayResultTone.ForeignMasked;
            r.BadgeLabel = "HIDDEN BY FOG";
            r.Headline = $"{actingFaction} acted outside {lockedFaction}'s sight";
            if (viewerEvents != null && viewerEvents.Count > 0)
            {
                string extra = DemoActionDescriber.BuildConsequences(
                    null, false, false, true, true, true, null, lockedSeatId,
                    beforeObs, afterObs, viewerEvents, null, false, seatLabel, cityLabel, armyLabel);
                if (!string.IsNullOrEmpty(extra) && extra != DemoDisclosurePolicy.HiddenOpponentConsequence)
                {
                    r.Headline = $"Public/visible update from {actingFaction}'s turn";
                    r.BoardChanged = true;
                    AddSplitParts(r.Lines, extra, 2);
                    AppendRolloverLine(r.Lines, rolloverEvents, seatLabel, cityLabel);
                    return r;
                }
            }
            r.Lines.Add($"Details masked in {lockedFaction}'s locked fog-of-war view.");
            r.Lines.Add("Switch View shown to Follow acting (or " + actingFaction + ") to inspect.");
            AppendRolloverLine(r.Lines, rolloverEvents, seatLabel, cityLabel);
            return r;
        }

        private static ReplayCardResult BuildCaptureResult(
            ReplayCardResult r, EventView capEv, ActionCommand cmd,
            IReadOnlyList<EventView> events, IReadOnlyList<EventView> rolloverEvents,
            Observation beforeObs, Observation afterObs,
            Func<string, string> seatLabel, Func<string, string> cityLabel, Func<string, string> armyLabel)
        {
            string cityId = Val(capEv, "city_id");
            string cityName = EntityName(cityId, cityLabel, "City");
            string newOwnerId = !string.IsNullOrEmpty(capEv.ActorSeatId) ? capEv.ActorSeatId : r.PrimarySeatId;
            string newOwnerName = FactionName(newOwnerId, seatLabel);

            EventView siegeEv = LastEvent(events, "battle_siege");
            string oldOwnerId = siegeEv != null ? Val(siegeEv, "defender_seat_id") : null;
            if (string.IsNullOrEmpty(oldOwnerId) && beforeObs != null && !string.IsNullOrEmpty(cityId))
                oldOwnerId = beforeObs.FindCity(cityId)?.OwnerSeatId;
            string oldOwnerName = string.IsNullOrEmpty(oldOwnerId) ? "Neutral" : FactionName(oldOwnerId, seatLabel);

            r.Tone = ReplayResultTone.VictoryOrCapture;
            r.BadgeLabel = "CAPTURED";
            r.IsCapture = true;
            r.CaptureCityId = cityId;
            r.CaptureCityName = cityName;
            r.CaptureOldOwnerSeatId = oldOwnerId;
            r.CaptureOldOwnerName = oldOwnerName;
            r.CaptureNewOwnerSeatId = newOwnerId;
            r.CaptureNewOwnerName = newOwnerName;
            r.CapturePendingHeadline = $"Assaulting {cityName}...";
            r.Headline = $"{cityName} captured by {newOwnerName}";
            r.AttackerSeatId = newOwnerId;
            r.DefenderSeatId = oldOwnerId;

            r.Lines.Add($"Ownership: {oldOwnerName} -> {newOwnerName}");

            if (siegeEv != null)
            {
                string armyId = Val(siegeEv, "army_id") ?? Val(capEv, "army_id");
                string attSide = FormatSideName(newOwnerName, EntityName(armyId, armyLabel, "army"));
                r.AttackerSideLabel = attSide;
                r.DefenderSideLabel = $"{oldOwnerName} ({cityName})";

                string tb = Val(siegeEv, "troops_before"), ta = Val(siegeEv, "troops_after"), aLoss = Val(siegeEv, "army_losses");
                string gb = Val(siegeEv, "garrison_before"), ga = Val(siegeEv, "garrison_after"), gLoss = Val(siegeEv, "garrison_losses");
                if (HasMetric(tb) && HasMetric(ta) && HasMetric(gb) && HasMetric(ga))
                {
                    string aDelta = FormatLossSuffix(tb, ta, aLoss);
                    string gDelta = FormatLossSuffix(gb, ga, gLoss);
                    r.Lines.Add($"{attSide}: {tb} -> {ta}{aDelta}  |  Garrison: {gb} -> {ga}{gDelta}");
                }
                else
                {
                    r.Lines.Add($"{attSide} breached {cityName} garrison");
                }
            }
            else if (cmd != null && string.Equals(cmd.Type, ActionType.March, StringComparison.Ordinal))
            {
                string armyId = Val(capEv, "army_id") ?? cmd.TargetId;
                string attSide = FormatSideName(newOwnerName, EntityName(armyId, armyLabel, "army"));
                r.Lines.Add($"{attSide} occupied unguarded neutral {cityName}");
            }

            AppendPrestigeOrDiplomacyLine(r.Lines, events, seatLabel);
            AppendRolloverLine(r.Lines, rolloverEvents, seatLabel, cityLabel);
            CapLines(r.Lines, 3);
            return r;
        }

        private static ReplayCardResult BuildFieldBattleResult(
            ReplayCardResult r, EventView ev, IReadOnlyList<EventView> events, IReadOnlyList<EventView> rolloverEvents,
            Observation beforeObs, Observation afterObs,
            Func<string, string> seatLabel, Func<string, string> cityLabel, Func<string, string> armyLabel)
        {
            string attSeat = Val(ev, "attacker_seat_id");
            string defSeat = Val(ev, "defender_seat_id");
            string attId = Val(ev, "attacker_army_id");
            string defId = Val(ev, "defender_army_id");
            string outcome = Val(ev, "outcome");

            string attFaction = FactionName(attSeat, seatLabel);
            string defFaction = FactionName(defSeat, seatLabel);
            string attArmy = ResolveArmyFriendly(beforeObs, afterObs, attId, armyLabel);
            string defArmy = ResolveArmyFriendly(beforeObs, afterObs, defId, armyLabel);
            string attSide = FormatSideName(attFaction, attArmy);
            string defSide = FormatSideName(defFaction, defArmy);

            bool attDestroyed = outcome == "attacker_destroyed" || outcome == "mutual_destruction" || HasArmyEvent(events, "army_destroyed", attId, out string attDesCause);
            attDestroyed = HasArmyEvent(events, "army_destroyed", attId, out attDesCause) || attDestroyed;
            bool defDestroyed = HasArmyEvent(events, "army_destroyed", defId, out string defDesCause) || outcome == "defender_destroyed" || outcome == "mutual_destruction";
            bool attRouted = !attDestroyed && (outcome == "attacker_routed" || outcome == "mutual_rout" || HasArmyEvent(events, "army_routed", attId, out _));
            bool defRouted = !defDestroyed && (outcome == "defender_routed" || outcome == "mutual_rout" || HasArmyEvent(events, "army_routed", defId, out _));
            bool defNoRetreat = defDestroyed && string.Equals(defDesCause, "field_battle_no_retreat", StringComparison.Ordinal);
            bool attNoRetreat = attDestroyed && string.Equals(attDesCause, "field_battle_no_retreat", StringComparison.Ordinal);

            bool attOutOfSight = !attDestroyed && !attRouted && WasSeenAndLeftSight(beforeObs, afterObs, attId);
            bool defOutOfSight = !defDestroyed && !defRouted && WasSeenAndLeftSight(beforeObs, afterObs, defId);

            r.Tone = ReplayResultTone.Battle;
            r.AttackerSeatId = attSeat;
            r.DefenderSeatId = defSeat;
            r.AttackerSideLabel = attSide;
            r.DefenderSideLabel = defSide;

            string statusTag;
            if (defDestroyed && attDestroyed) { statusTag = "MUTUAL DESTRUCTION"; r.Headline = $"{attSide} & {defSide}: both destroyed"; }
            else if (defDestroyed) { statusTag = "DESTROYED"; r.Headline = defNoRetreat ? $"{attSide} routed & destroyed {defSide}" : $"{attSide} destroyed {defSide}"; }
            else if (attDestroyed) { statusTag = "ATTACKER DESTROYED"; r.Headline = $"{defSide} destroyed {attSide}"; }
            else if (defOutOfSight) { statusTag = "OUT OF SIGHT"; r.Headline = $"{attSide} vs {defSide}: enemy out of sight"; }
            else if (attOutOfSight) { statusTag = "OUT OF SIGHT"; r.Headline = $"{defSide} vs {attSide}: attacker out of sight"; }
            else if (defRouted && attRouted) { statusTag = "MUTUAL ROUT"; r.Headline = $"{attSide} & {defSide}: both routed"; }
            else if (defRouted) { statusTag = "ROUTED"; r.Headline = $"{attSide} routed {defSide}"; }
            else if (attRouted) { statusTag = "ATTACKER ROUTED"; r.Headline = $"{defSide} routed {attSide}"; }
            else { statusTag = "DEFENDER HOLDS"; r.Headline = $"{defSide} held against {attSide}"; }
            r.BadgeLabel = "BATTLE · " + statusTag;

            string ab = Val(ev, "attacker_troops_before"), aa = Val(ev, "attacker_troops_after"), aLoss = Val(ev, "attacker_losses");
            string db = Val(ev, "defender_troops_before"), da = Val(ev, "defender_troops_after"), dLoss = Val(ev, "defender_losses");
            bool countsOk = HasMetric(ab) && HasMetric(aa) && HasMetric(db) && HasMetric(da);

            string attStatus = attDestroyed ? (attNoRetreat ? " · routed & destroyed" : " · destroyed")
                : attRouted ? " · routed"
                : attOutOfSight ? " · out of sight"
                : "";
            string defStatus = defDestroyed ? (defNoRetreat ? " · routed & destroyed (no retreat)" : " · destroyed")
                : defRouted ? " · routed"
                : defOutOfSight ? " · out of sight"
                : (outcome == "defender_holds" ? " · holds field" : "");

            if (countsOk)
            {
                r.Lines.Add($"{attSide}: {ab} -> {aa}{FormatLossSuffix(ab, aa, aLoss)}{attStatus}");
                r.Lines.Add($"{defSide}: {db} -> {da}{FormatLossSuffix(db, da, dLoss)}{defStatus}");
            }
            else
            {
                r.Lines.Add($"{attSide} vs {defSide}: troop losses hidden by fog");
                string fate = !string.IsNullOrEmpty(defStatus) ? defSide + defStatus : (!string.IsNullOrEmpty(attStatus) ? attSide + attStatus : OutcomeLabel(outcome));
                r.Lines.Add("Recorded outcome: " + fate.TrimStart(' ', '·'));
            }

            AppendRoutDestinationOrPrestige(r.Lines, events, seatLabel, cityLabel);
            AppendRolloverLine(r.Lines, rolloverEvents, seatLabel, cityLabel);
            CapLines(r.Lines, 3);
            return r;
        }

        private static ReplayCardResult BuildSiegeBattleResult(
            ReplayCardResult r, EventView ev, IReadOnlyList<EventView> events, IReadOnlyList<EventView> rolloverEvents,
            Observation beforeObs, Observation afterObs,
            Func<string, string> seatLabel, Func<string, string> cityLabel, Func<string, string> armyLabel)
        {
            string attSeat = Val(ev, "attacker_seat_id");
            string defSeat = Val(ev, "defender_seat_id");
            string attId = Val(ev, "army_id");
            string cityId = Val(ev, "city_id");
            string outcome = Val(ev, "outcome");

            string attFaction = FactionName(attSeat, seatLabel);
            string defFaction = FactionName(defSeat, seatLabel);
            string attArmy = ResolveArmyFriendly(beforeObs, afterObs, attId, armyLabel);
            string cityName = EntityName(cityId, cityLabel, "City");
            string attSide = FormatSideName(attFaction, attArmy);
            string defSide = $"{defFaction} ({cityName} garrison)";

            bool attDestroyed = HasArmyEvent(events, "army_destroyed", attId, out _) || outcome == "assault_failed";
            bool attRouted = !attDestroyed && (outcome == "attacker_routed" || HasArmyEvent(events, "army_routed", attId, out _));
            bool attOutOfSight = !attDestroyed && !attRouted && WasSeenAndLeftSight(beforeObs, afterObs, attId);

            r.Tone = ReplayResultTone.Battle;
            r.AttackerSeatId = attSeat;
            r.DefenderSeatId = defSeat;
            r.AttackerSideLabel = attSide;
            r.DefenderSideLabel = defSide;

            string statusTag = attDestroyed ? "DESTROYED" : attRouted ? "ROUTED" : attOutOfSight ? "OUT OF SIGHT" : "CITY HELD";
            r.BadgeLabel = "SIEGE · " + statusTag;
            r.Headline = attDestroyed
                ? $"{attSide} destroyed assaulting {cityName}"
                : attRouted ? $"{attSide} routed at {cityName}"
                : attOutOfSight ? $"Siege at {cityName}: attacker out of sight"
                : $"{defFaction} held {cityName} against {attSide}";

            string tb = Val(ev, "troops_before"), ta = Val(ev, "troops_after"), aLoss = Val(ev, "army_losses");
            string gb = Val(ev, "garrison_before"), ga = Val(ev, "garrison_after"), gLoss = Val(ev, "garrison_losses");
            if (HasMetric(tb) && HasMetric(ta) && HasMetric(gb) && HasMetric(ga))
            {
                string attTag = attDestroyed ? " · destroyed" : attRouted ? " · routed" : attOutOfSight ? " · out of sight" : "";
                r.Lines.Add($"{attSide}: {tb} -> {ta}{FormatLossSuffix(tb, ta, aLoss)}{attTag}");
                r.Lines.Add($"{defSide}: {gb} -> {ga}{FormatLossSuffix(gb, ga, gLoss)}");
            }
            else
            {
                r.Lines.Add($"{attSide} vs {defSide}: losses hidden by fog");
            }

            AppendRoutDestinationOrPrestige(r.Lines, events, seatLabel, cityLabel);
            AppendRolloverLine(r.Lines, rolloverEvents, seatLabel, cityLabel);
            CapLines(r.Lines, 3);
            return r;
        }

        private static ReplayCardResult BuildMarchResult(
            ReplayCardResult r, EventView moveEv, IReadOnlyList<EventView> events, IReadOnlyList<EventView> rolloverEvents,
            Observation beforeObs, Observation afterObs,
            Func<string, string> seatLabel, Func<string, string> cityLabel, Func<string, string> armyLabel)
        {
            string armyId = Val(moveEv, "army_id");
            string armyName = ResolveArmyFriendly(beforeObs, afterObs, armyId, armyLabel);
            string fromRaw = Val(moveEv, "from");
            string toRaw = Val(moveEv, "to");
            bool hasFrom = TryParseHex(fromRaw, out int fx, out int fz);
            bool hasTo = TryParseHex(toRaw, out int tx, out int tz);

            r.Tone = ReplayResultTone.March;
            r.BadgeLabel = "MOVED";

            if (hasFrom && hasTo)
            {
                string dirWord = CompassWord(SpatialGeometry.CompassDirection(tx - fx, tz - fz));
                r.Headline = dirWord == "here"
                    ? $"{armyName} held position"
                    : $"{armyName} moved {dirWord}";
                string fromLabel = FormatHexWithVisibleCity(fx, fz, beforeObs, afterObs);
                string toLabel = FormatHexWithVisibleCity(tx, tz, afterObs, beforeObs);
                r.Lines.Add($"From {fromLabel} to {toLabel}");
            }
            else if (hasTo)
            {
                r.BadgeLabel = "SPOTTED";
                string toLabel = FormatHexWithVisibleCity(tx, tz, afterObs, beforeObs);
                r.Headline = $"{armyName} arrived at {toLabel}";
                r.Lines.Add($"Origin outside sight -> Destination: {toLabel}");
            }
            else
            {
                r.Headline = $"{armyName} marched";
            }

            EventView tower = LastEvent(events, "watch_tower_captured");
            if (tower != null)
            {
                string tid = Val(tower, "watch_tower_id");
                r.Lines.Add(string.IsNullOrEmpty(tid) ? "Captured watch tower" : $"Captured watch tower ({tid})");
            }
            else if (HasArmyEvent(events, "army_routed", armyId, out _))
            {
                r.Lines.Add("Forced retreat to friendly city");
            }
            else
            {
                string cost = Val(moveEv, "cost");
                r.Lines.Add(HasMetric(cost) ? $"March cost: {cost} movement · No combat" : "Position updated on map");
            }

            AppendRolloverLine(r.Lines, rolloverEvents, seatLabel, cityLabel);
            CapLines(r.Lines, 3);
            return r;
        }

        private static ReplayCardResult BuildMemoryResult(
            ReplayCardResult r, string actorFaction, bool savedOk, string noteText,
            bool linkedInNext, bool trimmedInNext, int? nextReqNum, string error)
        {
            r.BoardChanged = false;
            if (savedOk)
            {
                r.Tone = ReplayResultTone.MemorySaved;
                r.BadgeLabel = "MODEL MEMORY · NO BOARD CHANGE";
                r.Headline = $"{actorFaction} saved plan to Model Memory";
                string preview = !string.IsNullOrWhiteSpace(noteText) ? ClipSingleLine(noteText, 88) : "(text unavailable)";
                int chars = noteText?.Length ?? 0;
                r.Lines.Add($"Saved ({chars} chars): \"{preview}\"");
                if (trimmedInNext && nextReqNum.HasValue)
                    r.Lines.Add($"Board unchanged · Trimmed before step #{nextReqNum.Value} prompt.");
                else if (linkedInNext && nextReqNum.HasValue)
                    r.Lines.Add($"Board unchanged · Delivered into step #{nextReqNum.Value} for next turn.");
                else
                    r.Lines.Add("Board unchanged · Kept privately in Model Memory.");
            }
            else
            {
                r.Tone = ReplayResultTone.WarningOrRejected;
                r.BadgeLabel = "MEMORY REJECTED · NO BOARD CHANGE";
                r.Headline = $"{actorFaction} Model Memory entry rejected";
                r.Lines.Add(string.IsNullOrEmpty(error) ? "Note violated format/solo rules." : $"Rejected: {error}");
                r.Lines.Add("Board unchanged · Model Memory was not updated.");
            }
            return r;
        }

        private static ReplayCardResult BuildInquiryResult(
            ReplayCardResult r, string actorFaction, string tool, string querySummary,
            int? resultChars, string linkedResultText, bool delivered, int? nextReqNum,
            bool parseOk, string resultError)
        {
            r.BoardChanged = false;
            if (!parseOk)
            {
                r.Tone = ReplayResultTone.WarningOrRejected;
                r.BadgeLabel = "INVALID INQUIRY · NO BOARD CHANGE";
                r.Headline = $"{actorFaction} inquiry request invalid";
                r.Lines.Add(string.IsNullOrEmpty(resultError) ? "Lookup request could not be parsed." : $"Reason: {resultError}");
                r.Lines.Add("Board unchanged · Read-only lookup (0 orders spent).");
                return r;
            }

            r.Tone = ReplayResultTone.Inquiry;
            r.BadgeLabel = "INQUIRY · NO BOARD CHANGE";
            r.Headline = FormatInquiryHeadline(actorFaction, tool, querySummary);

            if (!string.IsNullOrEmpty(resultError))
                r.Lines.Add($"Lookup error: {resultError}");
            else if (delivered && !string.IsNullOrEmpty(linkedResultText))
                r.Lines.Add($"Result returned: {DemoInspectionExtractor.SummarizeInquiryResultJson(linkedResultText)}");
            else if (resultChars.HasValue)
                r.Lines.Add($"Lookup returned {resultChars.Value.ToString(CultureInfo.InvariantCulture)} chars to {actorFaction}.");
            else
                r.Lines.Add("Read-only lookup recorded.");

            if (delivered && nextReqNum.HasValue)
                r.Lines.Add($"Board unchanged · Result carried into step #{nextReqNum.Value} prompt.");
            else
                r.Lines.Add("Board unchanged · Read-only inquiry (0 orders spent).");
            return r;
        }

        private static ReplayCardResult BuildGeneralAcceptedResult(
            ReplayCardResult r, ActionCommand cmd, string actorSeatId, string actorFaction,
            IReadOnlyList<EventView> events, IReadOnlyList<EventView> rolloverEvents,
            Observation beforeObs, Observation afterObs,
            Func<string, string> seatLabel, Func<string, string> cityLabel, Func<string, string> armyLabel)
        {
            string plain = cmd != null ? DemoActionDescriber.DescribePlain(cmd, seatLabel, cityLabel, armyLabel) : "Action accepted";
            r.Tone = ReplayResultTone.Neutral;
            r.BadgeLabel = "ACCEPTED";
            r.Headline = plain;

            string raw = DemoActionDescriber.BuildConsequences(
                cmd, false, false, true, true, true, null, actorSeatId,
                beforeObs, afterObs, events, events, true, seatLabel, cityLabel, armyLabel);
            AddSplitParts(r.Lines, raw, 2);

            if (r.Lines.Count == 0) r.Lines.Add($"{actorFaction} action executed.");
            AppendRolloverLine(r.Lines, rolloverEvents, seatLabel, cityLabel);
            CapLines(r.Lines, 3);
            return r;
        }

        private static ReplayCardResult BuildNoChange(
            ReplayCardResult r, ReplayResultTone tone, string badge, string headline,
            string line1, string line2, IReadOnlyList<EventView> rolloverEvents = null,
            Func<string, string> seatLabel = null, Func<string, string> cityLabel = null)
        {
            r.Tone = tone;
            r.BadgeLabel = badge;
            r.Headline = headline;
            r.BoardChanged = false;
            if (!string.IsNullOrEmpty(line1)) r.Lines.Add(line1);
            if (!string.IsNullOrEmpty(line2)) r.Lines.Add(line2);
            AppendRolloverLine(r.Lines, rolloverEvents, seatLabel, cityLabel);
            CapLines(r.Lines, 3);
            return r;
        }

        private static string FormatInquiryHeadline(string actorFaction, string tool, string summary)
        {
            string t = tool ?? "";
            string s = summary ?? "";
            if (t == "manual_lookup")
            {
                string topic = ExtractArgValue(s, "topic");
                return !string.IsNullOrEmpty(topic)
                    ? $"{actorFaction} looked up manual: {topic.Replace('_', ' ')}"
                    : $"{actorFaction} looked up game manual";
            }
            if (t == "inspect_entity")
            {
                string kind = ExtractArgValue(s, "kind");
                string id = ExtractArgValue(s, "id");
                if (!string.IsNullOrEmpty(id))
                    return $"{actorFaction} inspected {(!string.IsNullOrEmpty(kind) ? kind + " " : "")}{id}";
                return $"{actorFaction} inspected unit/city";
            }
            if (t == "search_history")
            {
                string query = ExtractArgValue(s, "query");
                return !string.IsNullOrEmpty(query)
                    ? $"{actorFaction} searched history: \"{query}\""
                    : $"{actorFaction} searched match history";
            }
            return !string.IsNullOrEmpty(s) ? $"{actorFaction} consulted {s}" : $"{actorFaction} ran read-only inquiry";
        }

        private static string ExtractArgValue(string summary, string key)
        {
            if (string.IsNullOrEmpty(summary)) return null;
            string needle = key + "=\"";
            int idx = summary.IndexOf(needle, StringComparison.Ordinal);
            if (idx < 0) return null;
            int start = idx + needle.Length;
            int end = summary.IndexOf('"', start);
            return end > start ? summary.Substring(start, end - start) : null;
        }

        private static void AppendRoutDestinationOrPrestige(List<string> lines, IReadOnlyList<EventView> events,
            Func<string, string> seatLabel, Func<string, string> cityLabel)
        {
            var bits = new List<string>(2);
            if (events != null)
            {
                for (int i = 0; i < events.Count; i++)
                {
                    EventView ev = events[i];
                    if (ev == null) continue;
                    if (ev.EventType == "army_routed")
                    {
                        string cityId = Val(ev, "city_id");
                        string to = Val(ev, "to");
                        string dest = !string.IsNullOrEmpty(cityId) ? EntityName(cityId, cityLabel, to ?? "rear") : (to ?? "rear");
                        bits.Add($"Routed to {dest}");
                    }
                    else if (ev.EventType == "army_destroyed" && Val(ev, "cause") == "field_battle_no_retreat")
                    {
                        // Already shown cleanly on the defeated side's loss line
                    }
                }
            }
            AppendPrestigeOrDiplomacyBits(bits, events, seatLabel);
            if (bits.Count > 0) lines.Add(string.Join(" · ", bits));
        }

        private static void AppendPrestigeOrDiplomacyLine(List<string> lines, IReadOnlyList<EventView> events,
            Func<string, string> seatLabel)
        {
            var bits = new List<string>(2);
            AppendPrestigeOrDiplomacyBits(bits, events, seatLabel);
            if (bits.Count > 0) lines.Add(string.Join(" · ", bits));
        }

        private static void AppendPrestigeOrDiplomacyBits(List<string> bits, IReadOnlyList<EventView> events,
            Func<string, string> seatLabel)
        {
            if (events == null) return;
            for (int i = 0; i < events.Count; i++)
            {
                EventView ev = events[i];
                if (ev == null) continue;
                if (ev.EventType == "treaty_broken")
                {
                    string breaker = FactionName(Val(ev, "breaker_seat_id"), seatLabel);
                    bits.Add($"{breaker} broke pact");
                }
                else if (ev.EventType == "prestige_changed")
                {
                    string who = FactionName(Val(ev, "seat_id"), seatLabel);
                    string deltaStr = Val(ev, "delta"), afterStr = Val(ev, "prestige");
                    if (int.TryParse(deltaStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int d)
                        && int.TryParse(afterStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int after))
                    {
                        string sign = d >= 0 ? $"+{d}" : d.ToString(CultureInfo.InvariantCulture);
                        bits.Add($"{who} prestige {after - d} -> {after} ({sign})");
                    }
                }
            }
        }

        private static void AppendRolloverLine(List<string> lines, IReadOnlyList<EventView> rolloverEvents,
            Func<string, string> seatLabel, Func<string, string> cityLabel)
        {
            if (rolloverEvents == null || rolloverEvents.Count == 0) return;
            string text = DemoActionDescriber.BuildRolloverConsequences(rolloverEvents, seatLabel, cityLabel);
            if (!string.IsNullOrEmpty(text)) AddSplitParts(lines, text, 1);
        }

        private static void AddSplitParts(List<string> lines, string joined, int maxParts)
        {
            if (string.IsNullOrEmpty(joined) || maxParts <= 0) return;
            string[] segs = joined.Split(new[] { " | " }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segs.Length && i < maxParts; i++)
            {
                string s = segs[i].Trim();
                if (!string.IsNullOrEmpty(s)) lines.Add(s);
            }
        }

        private static void CapLines(List<string> lines, int max)
        {
            while (lines.Count > max) lines.RemoveAt(lines.Count - 1);
        }

        private static EventView LastEvent(IReadOnlyList<EventView> events, string type)
        {
            if (events == null) return null;
            for (int i = events.Count - 1; i >= 0; i--)
                if (events[i] != null && string.Equals(events[i].EventType, type, StringComparison.Ordinal))
                    return events[i];
            return null;
        }

        private static bool HasArmyEvent(IReadOnlyList<EventView> events, string eventType, string armyId, out string cause)
        {
            cause = null;
            if (events == null || string.IsNullOrEmpty(armyId)) return false;
            for (int i = 0; i < events.Count; i++)
            {
                EventView ev = events[i];
                if (ev != null && string.Equals(ev.EventType, eventType, StringComparison.Ordinal)
                    && string.Equals(Val(ev, "army_id"), armyId, StringComparison.Ordinal))
                {
                    cause = Val(ev, "cause");
                    return true;
                }
            }
            return false;
        }

        private static bool WasSeenAndLeftSight(Observation beforeObs, Observation afterObs, string armyId)
        {
            if (beforeObs == null || string.IsNullOrEmpty(armyId)) return false;
            return beforeObs.FindArmy(armyId) != null && (afterObs == null || afterObs.FindArmy(armyId) == null);
        }

        private static string ResolveArmyFriendly(Observation beforeObs, Observation afterObs, string armyId, Func<string, string> armyLabel)
        {
            string resolved = armyLabel != null && !string.IsNullOrEmpty(armyId) ? armyLabel(armyId) : null;
            if (!string.IsNullOrEmpty(resolved) && !string.Equals(resolved, armyId, StringComparison.Ordinal)
                && !string.Equals(resolved, "unidentified army", StringComparison.Ordinal))
                return resolved;
            ArmyView a = afterObs?.FindArmy(armyId) ?? beforeObs?.FindArmy(armyId);
            if (a != null && !string.IsNullOrEmpty(a.Name)) return a.Name;
            return "army";
        }

        private static string FormatSideName(string faction, string entityName)
        {
            if (string.IsNullOrEmpty(entityName) || string.Equals(entityName, "army", StringComparison.OrdinalIgnoreCase)
                || string.Equals(entityName, "unidentified army", StringComparison.OrdinalIgnoreCase))
                return faction + " army";
            if (!string.IsNullOrEmpty(faction) && entityName.StartsWith(faction, StringComparison.OrdinalIgnoreCase))
                return entityName;
            return $"{faction} · {entityName}";
        }

        private static string FormatLossSuffix(string before, string after, string lossStr)
        {
            if (HasMetric(lossStr) && int.TryParse(lossStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int loss) && loss > 0)
                return $" (-{loss})";
            if (int.TryParse(before, NumberStyles.Integer, CultureInfo.InvariantCulture, out int b)
                && int.TryParse(after, NumberStyles.Integer, CultureInfo.InvariantCulture, out int a)
                && b > a)
                return $" (-{b - a})";
            return "";
        }

        private static string FormatHexWithVisibleCity(int x, int z, Observation primary, Observation secondary)
        {
            string city = FindVisibleCityAtHex(primary, x, z) ?? FindVisibleCityAtHex(secondary, x, z);
            return !string.IsNullOrEmpty(city) ? $"{city} ({x},{z})" : $"({x},{z})";
        }

        private static string FindVisibleCityAtHex(Observation obs, int x, int z)
        {
            if (obs?.Cities != null)
            {
                for (int i = 0; i < obs.Cities.Count; i++)
                {
                    CityView c = obs.Cities[i];
                    if (c != null && c.X == x && c.Z == z && !string.IsNullOrEmpty(c.Name)) return c.Name;
                }
            }
            if (obs?.ScoutedCities != null)
            {
                for (int i = 0; i < obs.ScoutedCities.Count; i++)
                {
                    ScoutedCityView sc = obs.ScoutedCities[i];
                    if (sc != null && sc.X == x && sc.Z == z && !string.IsNullOrEmpty(sc.Name)) return sc.Name;
                }
            }
            return null;
        }

        private static bool TryParseHex(string raw, out int x, out int z)
        {
            x = 0; z = 0;
            if (string.IsNullOrEmpty(raw)) return false;
            string inner = raw.Trim('[', ']', '(', ')', ' ');
            int comma = inner.IndexOf(',');
            if (comma <= 0) return false;
            return int.TryParse(inner.Substring(0, comma).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out x)
                && int.TryParse(inner.Substring(comma + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out z);
        }

        private static string CompassWord(string code)
        {
            switch (code)
            {
                case "E": return "east";
                case "W": return "west";
                case "N": return "north";
                case "S": return "south";
                case "NE": return "northeast";
                case "NW": return "northwest";
                case "SE": return "southeast";
                case "SW": return "southwest";
                default: return code ?? "here";
            }
        }

        private static string ClipSingleLine(string text, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            string clean = string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            return clean.Length <= maxLen ? clean : clean.Substring(0, maxLen - 3) + "...";
        }

        private static string FactionName(string seatId, Func<string, string> seatLabel)
            => DemoActionDescriber.FactionText(seatId, seatLabel);

        private static string EntityName(string id, Func<string, string> resolver, string fallback)
            => DemoActionDescriber.EntityText(id, resolver, fallback);

        private static string Val(EventView ev, string key) => DemoActionDescriber.Val(ev, key);

        private static string OutcomeLabel(string o) => DemoActionDescriber.OutcomeLabel(o);

        private static bool HasMetric(string s)
            => !string.IsNullOrEmpty(s) && s != "?" && !string.Equals(s, "unknown", StringComparison.OrdinalIgnoreCase);
    }
}
