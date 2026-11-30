using System;
using System.Collections.Generic;
using System.Globalization;

namespace LuanShi.Engine
{
    /// <summary>
    /// Builds verified before/after consequences and rollover deltas exclusively from recorded
    /// events and seat observations, displaying unrecorded values explicitly as unavailable.
    /// </summary>
    public static partial class DemoActionDescriber
    {
        public static string BuildConsequences(
            ActionCommand cmd,
            bool isEndTurn,
            bool isInquiryOrNote,
            bool parseOk,
            bool resultOk,
            bool resultRecorded,
            string resultError,
            string actorSeatId,
            Observation beforeObs,
            Observation afterObs,
            IReadOnlyList<EventView> newEventsForViewer,
            IReadOnlyList<EventView> actorNewEvents,
            bool includePublicCrossSeatTotals,
            Func<string, string> seatLabel,
            Func<string, string> cityLabel,
            Func<string, string> armyLabel,
            bool isProviderFailure = false,
            bool isEmptyResponse = false)
        {
            if (isInquiryOrNote) return "No game-state change (read-only inquiry or private note).";
            if (isProviderFailure) return "No game-state change (provider/transport failure; no model reply received).";
            if (isEmptyResponse) return "No game-state change (empty model response).";
            if (!parseOk) return "No game-state change (model reply did not produce a valid action).";
            if (isEndTurn) return "Turn ended; no action submitted.";
            if (!resultRecorded) return "Outcome unestablished in recording (delta unavailable).";
            if (!resultOk)
                return string.IsNullOrEmpty(resultError)
                    ? "No game-state change (action rejected)."
                    : $"No game-state change (rejected: {resultError}).";

            var parts = new List<string>();
            if (newEventsForViewer != null)
                AppendEventConsequences(parts, newEventsForViewer, seatLabel, cityLabel, armyLabel, cmd, beforeObs);

            if (cmd != null && beforeObs != null && afterObs != null
                && string.Equals(beforeObs.SeatId, actorSeatId, StringComparison.Ordinal)
                && string.Equals(afterObs.SeatId, actorSeatId, StringComparison.Ordinal))
            {
                AppendActorObservationDeltas(parts, cmd, beforeObs, afterObs, actorNewEvents,
                    seatLabel, cityLabel, armyLabel);
            }

            if (includePublicCrossSeatTotals && beforeObs != null && afterObs != null)
                AppendPublicPrestigeDeltas(parts, beforeObs, afterObs, actorSeatId, seatLabel);

            if (parts.Count == 0)
                return cmd == null
                    ? DemoDisclosurePolicy.HiddenOpponentConsequence
                    : "Action accepted (specific before/after delta unavailable in this view).";
            return string.Join(" | ", parts);
        }

        public static string BuildRolloverConsequences(
            IReadOnlyList<EventView> rolloverEvents,
            Func<string, string> seatLabel,
            Func<string, string> cityLabel)
        {
            if (rolloverEvents == null || rolloverEvents.Count == 0) return null;
            var parts = new List<string>();
            for (int i = 0; i < rolloverEvents.Count; i++)
            {
                EventView ev = rolloverEvents[i];
                if (ev == null) continue;
                switch (ev.EventType)
                {
                    case "treaty_lapsed":
                    {
                        string from = FactionText(Val(ev, "from_seat_id"), seatLabel);
                        string to = FactionText(Val(ev, "to_seat_id"), seatLabel);
                        string tt = TreatyLabel(Val(ev, "treaty_type"));
                        if (!string.IsNullOrEmpty(from) || !string.IsNullOrEmpty(to))
                            parts.Add($"Season rollover: unanswered {tt} offer ({from}->{to}) lapsed");
                        break;
                    }
                    case "treaty_ratified":
                    {
                        string aId = Val(ev, "faction_a");
                        if (string.IsNullOrEmpty(aId)) aId = Val(ev, "from_seat_id");
                        string bId = Val(ev, "faction_b");
                        if (string.IsNullOrEmpty(bId)) bId = Val(ev, "to_seat_id");
                        string a = FactionText(aId, seatLabel);
                        string b = FactionText(bId, seatLabel);
                        string tt = TreatyLabel(Val(ev, "treaty_type"));
                        string exp = Val(ev, "expiry_season");
                        string expText = !string.IsNullOrEmpty(exp) ? $"to S{exp}" : "expiry unavailable";
                        parts.Add($"Season rollover: {tt} ratified ({a}<->{b}, {expText})");
                        break;
                    }
                    case "treaty_expired":
                    {
                        string tt = TreatyLabel(Val(ev, "treaty_type"));
                        parts.Add($"Season rollover: {tt} expired");
                        break;
                    }
                    case "revolt":
                    {
                        string city = EntityText(Val(ev, "city_id"), cityLabel, "city");
                        parts.Add($"Revolt in {city} (harvest/tax halted)");
                        break;
                    }
                    case "starvation":
                    {
                        string city = EntityText(Val(ev, "city_id"), cityLabel, "city");
                        parts.Add($"Starvation in {city}");
                        break;
                    }
                }
            }
            return parts.Count > 0 ? string.Join(" | ", parts) : null;
        }

        private static void AppendEventConsequences(List<string> parts, IReadOnlyList<EventView> events,
            Func<string, string> seatLabel, Func<string, string> cityLabel, Func<string, string> armyLabel,
            ActionCommand cmd = null, Observation beforeObs = null)
        {
            for (int i = 0; i < events.Count; i++)
            {
                EventView ev = events[i];
                if (ev == null) continue;
                switch (ev.EventType)
                {
                    case "treaty_proposed":
                    {
                        string from = FactionText(Val(ev, "from_seat_id"), seatLabel);
                        string to = FactionText(Val(ev, "to_seat_id"), seatLabel);
                        string tt = TreatyLabel(Val(ev, "treaty_type"));
                        string dur = Val(ev, "duration");
                        string durLabel = !string.IsNullOrEmpty(dur) ? $" ({dur}s)" : "";
                        if (!string.IsNullOrEmpty(tt))
                            parts.Add($"Pending offer: {tt}{durLabel} {from}->{to} (unanswered, not active)");
                        break;
                    }
                    case "treaty_responded":
                    {
                        string resp = Val(ev, "response");
                        string tt = TreatyLabel(Val(ev, "treaty_type"));
                        if (resp == "accept") parts.Add($"Accepted {tt} (ratifies at next season)");
                        else if (resp == "reject") parts.Add($"Rejected {tt} offer");
                        else if (resp == "counter") parts.Add($"Countered {tt} offer");
                        break;
                    }
                    case "war_declared":
                    {
                        string att = FactionText(Val(ev, "attacker_seat_id"), seatLabel);
                        string def = FactionText(Val(ev, "defender_seat_id"), seatLabel);
                        string cause = Val(ev, "cause");
                        string causeText = cause == "sneak_attack" ? " (sneak attack)"
                            : string.IsNullOrEmpty(cause) ? "" : $" ({cause})";
                        parts.Add($"Peace -> At war: {att} vs {def}{causeText}");
                        break;
                    }
                    case "trust_changed":
                    {
                        string from = FactionText(Val(ev, "from_seat_id"), seatLabel);
                        string to = FactionText(Val(ev, "to_seat_id"), seatLabel);
                        if (TryInt(Val(ev, "delta"), out int delta) && TryInt(Val(ev, "trust"), out int after))
                        {
                            int before = after - delta;
                            string sign = delta >= 0 ? $"+{delta}" : delta.ToString(CultureInfo.InvariantCulture);
                            parts.Add($"{from}->{to} trust {before}->{after} ({sign})");
                        }
                        break;
                    }
                    case "prestige_changed":
                    {
                        string who = FactionText(Val(ev, "seat_id"), seatLabel);
                        if (TryInt(Val(ev, "delta"), out int delta) && TryInt(Val(ev, "prestige"), out int after))
                        {
                            int before = after - delta;
                            string sign = delta >= 0 ? $"+{delta}" : delta.ToString(CultureInfo.InvariantCulture);
                            parts.Add($"{who} prestige {before}->{after} ({sign})");
                        }
                        else if (TryInt(Val(ev, "prestige"), out int val))
                        {
                            parts.Add($"{who} prestige -> {val}");
                        }
                        break;
                    }
                    case "battle_field":
                    {
                        string att = FactionText(Val(ev, "attacker_seat_id"), seatLabel);
                        string def = FactionText(Val(ev, "defender_seat_id"), seatLabel);
                        string outText = OutcomeLabel(Val(ev, "outcome"));
                        string ab = Val(ev, "attacker_troops_before"), aa = Val(ev, "attacker_troops_after");
                        string db = Val(ev, "defender_troops_before"), da = Val(ev, "defender_troops_after");
                        bool countsOk = HasKnownMetric(ab) && HasKnownMetric(aa) && HasKnownMetric(db) && HasKnownMetric(da);
                        string troops = countsOk
                            ? $"; {att} troops {ab}->{aa}, {def} {db}->{da}"
                            : "; troop counts hidden by fog";
                        parts.Add($"Field battle: {outText}{troops}");
                        break;
                    }
                    case "battle_siege":
                    {
                        string city = EntityText(Val(ev, "city_id"), cityLabel, "city");
                        string outText = OutcomeLabel(Val(ev, "outcome"));
                        string gb = Val(ev, "garrison_before"), ga = Val(ev, "garrison_after");
                        string tb = Val(ev, "troops_before"), ta = Val(ev, "troops_after");
                        bool countsOk = HasKnownMetric(gb) && HasKnownMetric(ga) && HasKnownMetric(tb) && HasKnownMetric(ta);
                        string numbers = countsOk
                            ? $"; attacker {tb}->{ta}, garrison {gb}->{ga}"
                            : "; troop counts hidden by fog";
                        parts.Add($"Siege at {city}: {outText}{numbers}");
                        break;
                    }
                    case "city_captured":
                        parts.Add(FormatCityCaptureConsequence(events, ev, cmd, beforeObs, cityLabel));
                        break;
                    case "watch_tower_captured":
                    {
                        string tower = Val(ev, "watch_tower_id");
                        parts.Add(string.IsNullOrEmpty(tower) ? "Watch tower captured" : $"Watch tower captured ({tower})");
                        break;
                    }
                    case "treaty_broken":
                    {
                        string breaker = FactionText(Val(ev, "breaker_seat_id"), seatLabel);
                        string tt = TreatyLabel(Val(ev, "treaty_type"));
                        parts.Add($"{breaker} broke {tt}");
                        break;
                    }
                    case "army_moved":
                    {
                        string army = EntityText(Val(ev, "army_id"), armyLabel, "army");
                        string from = Val(ev, "from");
                        string to = Val(ev, "to");
                        if (!string.IsNullOrEmpty(from) && !string.IsNullOrEmpty(to))
                            parts.Add($"{army} moved {from}->{to}");
                        else if (!string.IsNullOrEmpty(to))
                            parts.Add($"Army spotted moving to {to}");
                        break;
                    }
                    case "spy_exposed":
                    {
                        string actor = FactionText(ev.ActorSeatId, seatLabel);
                        parts.Add($"Spy mission exposed ({actor})");
                        break;
                    }
                    case "garrison_converted":
                    {
                        string armyId = Val(ev, "army_id");
                        string troops = Val(ev, "troops");
                        string unit = Val(ev, "unit_type") ?? "infantry";
                        string mode = Val(ev, "mode");
                        string armyText = !string.IsNullOrEmpty(armyId) ? EntityText(armyId, armyLabel, "army") : null;
                        string armyRef = string.IsNullOrEmpty(armyId)
                            ? "field army"
                            : (!string.IsNullOrEmpty(armyText) && !string.Equals(armyText, armyId, StringComparison.Ordinal)
                                ? $"{armyText} ({armyId})"
                                : armyId);
                        string verb = mode == "merged" ? "Reinforced"
                            : mode == "formed" ? "Formed"
                            : "Converted to";
                        if (!string.IsNullOrEmpty(troops) && !string.IsNullOrEmpty(armyId))
                            parts.Add($"{verb} {armyRef} (+{troops} {unit})");
                        else if (!string.IsNullOrEmpty(mode))
                            parts.Add($"Garrison converted ({mode})");
                        break;
                    }
                    case "army_garrisoned":
                    {
                        string mode = Val(ev, "mode");
                        string cityId = Val(ev, "city_id");
                        string armyId = Val(ev, "army_id");
                        string troops = Val(ev, "troops");
                        string unit = Val(ev, "unit_type");
                        if (mode == "defensive_assault")
                        {
                            if (!string.IsNullOrEmpty(cityId) && HasKnownMetric(troops))
                            {
                                string city = EntityText(cityId, cityLabel, "city");
                                string armyText = !string.IsNullOrEmpty(armyId) ? EntityText(armyId, armyLabel, "army") : null;
                                string armyRef = !string.IsNullOrEmpty(armyText)
                                    && !string.Equals(armyText, "army", StringComparison.Ordinal)
                                    && !string.Equals(armyText, "unidentified army", StringComparison.Ordinal)
                                    ? (!string.IsNullOrEmpty(armyId) && !string.Equals(armyText, armyId, StringComparison.Ordinal)
                                        ? $"{armyText} ({armyId})" : armyText)
                                    : (!string.IsNullOrEmpty(armyId) ? armyId : "field army");
                                string unitSuffix = HasKnownMetric(unit) ? $" {unit}" : "";
                                parts.Add($"Defending army {armyRef} (+{troops}{unitSuffix}) joined {city} garrison before siege");
                            }
                            else
                            {
                                parts.Add("Defending army joined garrison before siege (details hidden by fog)");
                            }
                        }
                        else if (!string.IsNullOrEmpty(cityId) && HasKnownMetric(troops))
                        {
                            string city = EntityText(cityId, cityLabel, "city");
                            string armyText = !string.IsNullOrEmpty(armyId) ? EntityText(armyId, armyLabel, "army") : "army";
                            string unitSuffix = HasKnownMetric(unit) ? $" {unit}" : "";
                            parts.Add($"Garrisoned {armyText} (+{troops}{unitSuffix}) into {city}");
                        }
                        break;
                    }
                }
            }
        }

        private static bool HasKnownMetric(string s)
            => !string.IsNullOrEmpty(s) && s != "?" && !string.Equals(s, "unknown", StringComparison.OrdinalIgnoreCase);

        private static void AppendActorObservationDeltas(List<string> parts, ActionCommand cmd,
            Observation beforeObs, Observation afterObs, IReadOnlyList<EventView> actorNewEvents,
            Func<string, string> seatLabel, Func<string, string> cityLabel, Func<string, string> armyLabel)
        {
            if (cmd.Type == ActionType.Research)
            {
                string line = Arg(cmd, "line");
                if (!string.IsNullOrEmpty(line))
                {
                    int bLvl = beforeObs.ResearchLevel(line), aLvl = afterObs.ResearchLevel(line);
                    if (aLvl != bLvl)
                        parts.Add($"{ResearchLineLabel(line)} level {bLvl}->{aLvl}, points {beforeObs.ResearchPoints}->{afterObs.ResearchPoints}");
                }
                return;
            }

            CityView bc = !string.IsNullOrEmpty(cmd.TargetId) ? beforeObs.FindCity(cmd.TargetId) : null;
            CityView ac = !string.IsNullOrEmpty(cmd.TargetId) ? afterObs.FindCity(cmd.TargetId) : null;
            if (bc != null && ac != null)
            {
                if (bc.Gold != ac.Gold) parts.Add($"Gold {bc.Gold}->{ac.Gold}");
                if (bc.Food != ac.Food) parts.Add($"Food {bc.Food}->{ac.Food}");
                if (bc.Population != ac.Population) parts.Add($"Pop {bc.Population}->{ac.Population}");
                if (bc.Garrison != ac.Garrison) parts.Add($"Garrison {bc.Garrison}->{ac.Garrison}");
                if (bc.Morale != ac.Morale) parts.Add($"Morale {bc.Morale}->{ac.Morale}");
                if (bc.ReclaimPct != ac.ReclaimPct) parts.Add($"Reclaimed {bc.ReclaimPct}%->{ac.ReclaimPct}%");
                if (bc.Training != ac.Training) parts.Add($"Training {bc.Training}->{ac.Training}");
                if (bc.Defense != ac.Defense) parts.Add($"Defense {bc.Defense}->{ac.Defense}");
            }

            if (cmd.Type == ActionType.Scout && actorNewEvents != null)
            {
                foreach (EventView ev in actorNewEvents)
                {
                    if (ev.EventType == "scout_report")
                    {
                        string cid = Val(ev, "city_id");
                        string acc = Val(ev, "accuracy");
                        parts.Add($"Scout report on {EntityText(cid, cityLabel, "city")} ({acc ?? "accuracy unavailable"})");
                    }
                }
            }
        }

        private static void AppendPublicPrestigeDeltas(List<string> parts, Observation beforeObs,
            Observation afterObs, string actorSeatId, Func<string, string> seatLabel)
        {
            if (beforeObs.Factions == null || afterObs.Factions == null) return;
            foreach (FactionView af in afterObs.Factions)
            {
                if (af == null || string.Equals(af.SeatId, actorSeatId, StringComparison.Ordinal)) continue;
                FactionView bf = beforeObs.Faction(af.SeatId);
                if (bf != null && bf.Prestige != af.Prestige)
                {
                    string already = FactionText(af.SeatId, seatLabel) + " prestige ";
                    bool covered = false;
                    for (int i = 0; i < parts.Count; i++)
                        if (parts[i].StartsWith(already, StringComparison.Ordinal)) { covered = true; break; }
                    if (!covered)
                        parts.Add($"{FactionText(af.SeatId, seatLabel)} prestige {bf.Prestige}->{af.Prestige}");
                }
            }
        }

        public static List<EventView> NewEventsSince(Observation before, Observation after)
        {
            var list = new List<EventView>();
            if (after?.Events == null) return list;
            int maxSeq = 0;
            if (before?.Events != null)
                for (int i = 0; i < before.Events.Count; i++)
                    if (before.Events[i] != null && before.Events[i].Seq > maxSeq) maxSeq = before.Events[i].Seq;
            for (int i = 0; i < after.Events.Count; i++)
                if (after.Events[i] != null && after.Events[i].Seq > maxSeq) list.Add(after.Events[i]);
            return list;
        }

        public static string SeatCityName(Observation obs, string cityId)
        {
            if (obs == null || string.IsNullOrEmpty(cityId)) return "distant city";
            CityView c = obs.FindCity(cityId);
            if (c != null && !string.IsNullOrEmpty(c.Name)) return c.Name;
            ScoutedCityView sc = obs.FindScoutedCity(cityId);
            if (sc != null && !string.IsNullOrEmpty(sc.Name)) return sc.Name;
            return "distant city";
        }

        public static string SeatArmyName(Observation obs, string armyId)
        {
            if (obs == null || string.IsNullOrEmpty(armyId)) return "army";
            ArmyView a = obs.FindArmy(armyId);
            return a != null && !string.IsNullOrEmpty(a.Name) ? a.Name : "unidentified army";
        }
    }
}
