using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LuanShi.Engine
{
    /// <summary>
    /// Shared plain-language presentation, disclosure policy and telemetry formatting for the
    /// spectator and offline replay UIs. Never touches canonical state or invents unrecorded data.
    /// </summary>
    public static class DemoDisclosurePolicy
    {
        public const string ExplanationLabel = "Model's explanation";
        public const string ExplanationDisclaimer =
            "Model-authored statement; not verified private reasoning.";
        public const string NoExplanationRecorded = "No explanation recorded.";
        public const string HiddenOpponentExplanation =
            "Hidden in this seat view (opponent private statement).";
        public const string HiddenOpponentConsequence =
            "Not visible from this seat's observation (fog or private action).";
        public const string AudienceOverviewPolicy =
            "Audience overview (both factions — presenter view, NOT shown to models)";
        public const string SeatOverviewPolicyPrefix =
            "Seat-filtered view (strict fog/privacy active — foreign private actions hidden)";

        public static string SeatObservationLabel(string factionName)
        {
            string who = string.IsNullOrEmpty(factionName) ? "Active faction" : factionName;
            return $"Map & tabs: {who}'s seat observation (partial fog-of-war snapshot — NOT all prompt context)";
        }

        public static string FormatModelExplanation(string summary, string reason, string fallbackExplanation)
        {
            string s = CleanText(summary);
            string r = CleanText(reason);
            if (!string.IsNullOrEmpty(s) && !string.IsNullOrEmpty(r))
            {
                if (string.Equals(s, r, StringComparison.Ordinal)) return s;
                return $"{s} (Reason: {r})";
            }
            if (!string.IsNullOrEmpty(s)) return s;
            if (!string.IsNullOrEmpty(r)) return r;
            string fb = CleanText(fallbackExplanation);
            return !string.IsNullOrEmpty(fb) ? fb : NoExplanationRecorded;
        }

        public static string CleanText(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string trimmed = value.Trim();
            return string.Equals(trimmed, "unknown", StringComparison.OrdinalIgnoreCase)
                ? null : trimmed;
        }

        public static string FormatPersona(string recordedOrEffectivePersona)
        {
            if (string.IsNullOrWhiteSpace(recordedOrEffectivePersona)) return "unknown";
            return recordedOrEffectivePersona.Trim();
        }

        public static string FormatProviderUsage(int? inputTokens, int? outputTokens,
            int? reasoningTokens, int? latencyMs, double? costUsd)
        {
            string sIn = inputTokens.HasValue && inputTokens.Value > 0
                ? inputTokens.Value.ToString(CultureInfo.InvariantCulture) : "unknown";
            string sOut = outputTokens.HasValue && outputTokens.Value > 0
                ? outputTokens.Value.ToString(CultureInfo.InvariantCulture) : "unknown";
            string sReason = reasoningTokens.HasValue
                ? reasoningTokens.Value.ToString(CultureInfo.InvariantCulture) : "not reported";
            string sLat = latencyMs.HasValue && latencyMs.Value > 0
                ? latencyMs.Value.ToString(CultureInfo.InvariantCulture) + "ms" : "unknown";
            string sCost = costUsd.HasValue
                ? "$" + costUsd.Value.ToString("0.######", CultureInfo.InvariantCulture) : "unknown";
            return $"Provider-reported usage: in {sIn} | out {sOut} | reasoning tokens {sReason} (provider figure) | {sLat} | cost {sCost}";
        }

        public static string FormatTruncationSummary(string contextReportJson, string spatialTruncationJson,
            int? eventsIncluded, int? eventsAvailable)
        {
            var lines = new List<string>();
            if (!string.IsNullOrEmpty(contextReportJson)
                && StrictJson.TryParseLenientNumbers(contextReportJson, out JsonNode root, out _)
                && root is JsonObject obj)
            {
                int trim = GetInt(obj, "trim_level", -1);
                int chars = GetInt(obj, "prompt_chars", -1);
                int maxChars = GetInt(obj, "max_prompt_chars", -1);
                string header = trim >= 0 ? $"Trim level {trim}" : "Context report";
                if (chars >= 0 && maxChars > 0)
                    header += $" ({chars.ToString(CultureInfo.InvariantCulture)}/{maxChars.ToString(CultureInfo.InvariantCulture)} chars)";
                lines.Add(header);

                if (obj.TryGet("sections", out JsonNode secNode) && secNode is JsonArray secArr)
                {
                    var secParts = new List<string>();
                    foreach (JsonNode item in secArr.Items)
                    {
                        if (!(item is JsonObject sec)) continue;
                        string name = GetStr(sec, "name");
                        if (string.IsNullOrEmpty(name)) continue;
                        int inc = GetInt(sec, "included", -1);
                        int? avail = sec.TryGet("available", out JsonNode avN) && avN is JsonInt avI
                            ? (int?)avI.Value : null;
                        bool trunc = sec.TryGet("truncated", out JsonNode trN) && trN is JsonBool trB && trB.Value;
                        if (trunc || name.StartsWith("other factions", StringComparison.OrdinalIgnoreCase))
                        {
                            string shortName = ShortSectionName(name);
                            string count = avail.HasValue
                                ? $"{inc}/{avail.Value}"
                                : (inc >= 0 ? inc.ToString(CultureInfo.InvariantCulture) : "?");
                            secParts.Add(trunc ? $"{shortName} {count} (truncated)" : $"{shortName}: {count}");
                        }
                    }
                    if (secParts.Count > 0) lines.Add(string.Join(" | ", secParts));
                }
            }
            else if (eventsIncluded.HasValue)
            {
                string avail = eventsAvailable.HasValue
                    ? eventsAvailable.Value.ToString(CultureInfo.InvariantCulture) : "unknown";
                string truncNote = eventsAvailable.HasValue && eventsIncluded.Value < eventsAvailable.Value
                    ? " (truncated)" : "";
                lines.Add($"Observation events in prompt: {eventsIncluded.Value}/{avail}{truncNote}");
            }

            if (!string.IsNullOrEmpty(spatialTruncationJson)
                && StrictJson.TryParseLenientNumbers(spatialTruncationJson, out JsonNode stNode, out _)
                && stNode is JsonObject stObj)
            {
                bool truncated = stObj.TryGet("truncated", out JsonNode tn) && tn is JsonBool tb && tb.Value;
                if (truncated)
                {
                    string reason = GetStr(stObj, "reason");
                    int movesDrop = GetInt(stObj, "move_options_dropped", 0);
                    int rowsDrop = GetInt(stObj, "visible_rows_dropped", 0);
                    var bits = new List<string>();
                    if (!string.IsNullOrEmpty(reason)) bits.Add("reason=" + reason);
                    if (movesDrop > 0) bits.Add($"move options dropped={movesDrop}");
                    if (rowsDrop > 0) bits.Add($"visible rows dropped={rowsDrop}");
                    if (bits.Count > 0) lines.Add("Spatial truncation: " + string.Join(", ", bits));
                }
                else if (lines.Count == 0)
                {
                    lines.Add("Spatial context: included without spatial truncation");
                }
            }

            return lines.Count > 0
                ? string.Join("\n", lines)
                : "Truncation report: not recorded in this file.";
        }

        private static string ShortSectionName(string name)
        {
            if (name.StartsWith("observation events", StringComparison.OrdinalIgnoreCase)) return "events";
            if (name.StartsWith("own action feedback", StringComparison.OrdinalIgnoreCase)) return "prior feedback";
            if (name.StartsWith("long-term memories", StringComparison.OrdinalIgnoreCase)) return "memories";
            if (name.StartsWith("prior inquiry", StringComparison.OrdinalIgnoreCase)) return "inquiries";
            if (name.StartsWith("march destinations", StringComparison.OrdinalIgnoreCase)) return "march options";
            if (name.StartsWith("other factions", StringComparison.OrdinalIgnoreCase)) return "other factions' private info";
            return name;
        }

        private static int GetInt(JsonObject o, string k, int fallback)
            => o != null && o.TryGet(k, out JsonNode n) && n is JsonInt i ? (int)i.Value : fallback;

        private static string GetStr(JsonObject o, string k)
            => o != null && o.TryGet(k, out JsonNode n) && n is JsonString s ? s.Value : null;
    }

    /// <summary>
    /// Converts commands and engine events into concise plain-language statements and verified
    /// before/after deltas without ever fabricating unrecorded values or exposing hidden state.
    /// </summary>
    public static class DemoActionDescriber
    {
        public static string DescribePlain(ActionCommand cmd,
            Func<string, string> seatLabel = null,
            Func<string, string> cityLabel = null,
            Func<string, string> armyLabel = null)
        {
            if (cmd == null || string.IsNullOrEmpty(cmd.Type)) return "Unknown action";
            string targetSeat = FactionText(cmd.TargetId, seatLabel);
            string targetCity = EntityText(cmd.TargetId, cityLabel, "city");
            string targetArmy = EntityText(cmd.TargetId, armyLabel, "army");

            switch (cmd.Type)
            {
                case ActionType.LevyTax: return $"Levied tax in {targetCity}";
                case ActionType.LightenLabor: return $"Lightened labor in {targetCity}";
                case ActionType.Reclaim: return $"Reclaimed farmland in {targetCity}";
                case ActionType.Recruit:
                {
                    string unit = Arg(cmd, "unit_type");
                    string unitWord = string.IsNullOrEmpty(unit) ? "infantry" : unit;
                    return $"Recruited {unitWord} garrison in {targetCity}";
                }
                case ActionType.ConvertGarrison:
                    return cmd.ParamA > 0
                        ? $"Converted {cmd.ParamA} garrison troops into field army at {targetCity}"
                        : $"Converted garrison into field army at {targetCity}";
                case ActionType.GarrisonArmy:
                    return cmd.ParamA > 0
                        ? $"Garrisoned {cmd.ParamA} troops from {targetArmy} into city"
                        : $"Garrisoned {targetArmy} into city";
                case ActionType.Train: return $"Trained garrison in {targetCity}";
                case ActionType.Fortify: return $"Fortified defenses in {targetCity}";
                case ActionType.Relief: return $"Distributed food relief in {targetCity}";
                case ActionType.March:
                    return $"Marched {targetArmy} to ({cmd.ParamA},{cmd.ParamB})";
                case ActionType.AttackArmy:
                    return $"Attacked enemy army at ({cmd.ParamA},{cmd.ParamB}) with {targetArmy}";
                case ActionType.AttackCity:
                    return $"Assaulted city at ({cmd.ParamA},{cmd.ParamB}) with {targetArmy}";
                case ActionType.Research:
                {
                    string line = Arg(cmd, "line");
                    return string.IsNullOrEmpty(line)
                        ? "Conducted research"
                        : $"Researched {ResearchLineLabel(line)}";
                }
                case ActionType.Scout: return $"Sent scout to {targetCity}";
                case ActionType.Rumor: return $"Spread rumors in {targetCity}";
                case ActionType.SowDistrust:
                {
                    string targetB = FactionText(Arg(cmd, "target_b"), seatLabel);
                    return $"Sowed distrust between {targetSeat} and {targetB}";
                }
                case ActionType.SendMessage: return $"Sent diplomatic message to {targetSeat}";
                case ActionType.ProposeTreaty:
                {
                    string treaty = TreatyLabel(Arg(cmd, "treaty_type"));
                    string dur = Arg(cmd, "duration");
                    string durText = string.IsNullOrEmpty(dur) ? "" : $" ({dur} seasons)";
                    return $"Proposed {treaty}{durText} to {targetSeat}";
                }
                case ActionType.RespondTreaty:
                {
                    string resp = Arg(cmd, "response");
                    string verb = resp == "accept" ? "Accepted"
                        : resp == "reject" ? "Rejected"
                        : resp == "counter" ? "Countered"
                        : "Responded to";
                    return $"{verb} treaty proposal from {targetSeat}";
                }
                case ActionType.Gift:
                    return $"Sent gift of {cmd.ParamA} gold to {targetSeat}";
                case ActionType.DeclareWar:
                    return $"Declared war on {targetSeat}";
                case ActionType.BreakTreaty:
                {
                    string treaty = TreatyLabel(Arg(cmd, "treaty_type"));
                    return $"Broke {treaty} with {targetSeat}";
                }
                case "end_turn": return "Ended turn voluntarily";
                default:
                    return string.IsNullOrEmpty(cmd.TargetId) ? cmd.Type : $"{cmd.Type} {cmd.TargetId}";
            }
        }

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
            Func<string, string> armyLabel)
        {
            if (isInquiryOrNote) return "No game-state change (read-only inquiry or private note).";
            if (!parseOk) return "No game-state change (model reply did not produce a valid action).";
            if (isEndTurn) return "Turn ended; no action submitted.";
            if (!resultRecorded) return "Outcome unestablished in recording (delta unavailable).";
            if (!resultOk)
                return string.IsNullOrEmpty(resultError)
                    ? "No game-state change (action rejected)."
                    : $"No game-state change (rejected: {resultError}).";

            var parts = new List<string>();
            if (newEventsForViewer != null)
            {
                AppendEventConsequences(parts, newEventsForViewer, seatLabel, cityLabel, armyLabel);
            }

            // Fill domestic/research/reputation before -> after from observations when available.
            if (cmd != null && beforeObs != null && afterObs != null
                && string.Equals(beforeObs.SeatId, actorSeatId, StringComparison.Ordinal)
                && string.Equals(afterObs.SeatId, actorSeatId, StringComparison.Ordinal))
            {
                AppendActorObservationDeltas(parts, cmd, beforeObs, afterObs, actorNewEvents,
                    seatLabel, cityLabel, armyLabel);
            }

            if (includePublicCrossSeatTotals && beforeObs != null && afterObs != null)
            {
                AppendPublicPrestigeDeltas(parts, beforeObs, afterObs, actorSeatId, seatLabel);
            }

            if (parts.Count == 0)
                return "Action accepted (specific before/after delta not visible in this view).";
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
                        string a = FactionText(Val(ev, "faction_a"), seatLabel);
                        string b = FactionText(Val(ev, "faction_b"), seatLabel);
                        string tt = TreatyLabel(Val(ev, "treaty_type"));
                        string exp = Val(ev, "expiry_season");
                        parts.Add($"Season rollover: {tt} ratified ({a}<->{b}, to S{exp})");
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
            Func<string, string> seatLabel, Func<string, string> cityLabel, Func<string, string> armyLabel)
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
                        if (!string.IsNullOrEmpty(tt))
                            parts.Add($"Pending offer: {tt} ({dur}s) {from}->{to} (unanswered, not active)");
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
                        string troops = (ab != "?" && aa != "?" && !string.IsNullOrEmpty(ab) && !string.IsNullOrEmpty(aa))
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
                        string numbers = (gb != "?" && ga != "?" && !string.IsNullOrEmpty(gb) && !string.IsNullOrEmpty(ga))
                            ? $"; attacker {tb}->{ta}, garrison {gb}->{ga}"
                            : "; troop counts hidden by fog";
                        parts.Add($"Siege at {city}: {outText}{numbers}");
                        break;
                    }
                    case "city_captured":
                    {
                        string city = EntityText(Val(ev, "city_id"), cityLabel, "city");
                        parts.Add($"City captured: {city}");
                        break;
                    }
                    case "watch_tower_captured":
                    {
                        string tower = Val(ev, "watch_tower_id");
                        parts.Add($"Watch tower captured ({tower})");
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
                }
            }
        }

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
                        parts.Add($"Scout report on {EntityText(cid, cityLabel, "city")} ({acc})");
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

        private static string Arg(ActionCommand cmd, string key)
            => cmd.Args != null && cmd.Args.TryGetValue(key, out string v) ? v : null;

        private static string Val(EventView ev, string key)
            => ev.Payload != null && ev.Payload.TryGetValue(key, out string v) ? v : null;

        private static bool TryInt(string s, out int v)
            => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);

        private static string FactionText(string seatId, Func<string, string> seatLabel)
        {
            if (string.IsNullOrEmpty(seatId)) return "unknown faction";
            string resolved = seatLabel != null ? seatLabel(seatId) : null;
            return !string.IsNullOrEmpty(resolved) ? resolved : seatId;
        }

        private static string EntityText(string id, Func<string, string> resolver, string fallbackKind)
        {
            if (string.IsNullOrEmpty(id)) return fallbackKind;
            string resolved = resolver != null ? resolver(id) : null;
            return !string.IsNullOrEmpty(resolved) ? resolved : id;
        }

        private static string ResearchLineLabel(string line)
        {
            switch (line)
            {
                case ResearchLine.Agri: return "Agriculture";
                case ResearchLine.Military: return "Military";
                case ResearchLine.Espionage: return "Espionage";
                case ResearchLine.Governance: return "Governance";
                default: return line;
            }
        }

        private static string TreatyLabel(string type)
        {
            switch (type)
            {
                case TreatyType.Nap: return "Non-aggression pact";
                case TreatyType.Alliance: return "Alliance";
                case TreatyType.Truce: return "Truce";
                default: return string.IsNullOrEmpty(type) ? "treaty" : type;
            }
        }

        private static string OutcomeLabel(string outcome)
        {
            switch (outcome)
            {
                case "defender_holds": return "Defender holds";
                case "defender_destroyed": return "Defender destroyed";
                case "attacker_destroyed": return "Attacker destroyed";
                case "attacker_routed": return "Attacker routed";
                case "defender_routed": return "Defender routed";
                case "mutual_rout": return "Mutual rout";
                case "mutual_destruction": return "Mutual destruction";
                case "captured": return "City captured";
                case "city_held": return "City held";
                case "assault_failed": return "Assault failed";
                default: return string.IsNullOrEmpty(outcome) ? "resolved" : outcome;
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
