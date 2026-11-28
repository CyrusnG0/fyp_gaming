using System;
using System.Collections.Generic;
using System.Globalization;

namespace LuanShi.Engine
{
    /// <summary>
    /// Pure C# formatter for read-only city/army/battle/diplomacy inspection and replay step-boundary
    /// disclosure. Uses exclusively seat-permitted Observation views and recorded logs; never reads
    /// canonical state and never guesses hidden opponent data.
    /// </summary>
    public static class DemoInspectionFormatter
    {
        public static string BuildNextBoundaryHint(ReplayRequestRecord applied, ReplayRequestRecord next,
            bool isCompleted, string viewedFactionName, string perspectiveSeatId,
            Func<string, string> seatName)
        {
            string viewName = string.IsNullOrEmpty(viewedFactionName) ? "selected seat" : viewedFactionName;
            bool locked = !string.IsNullOrEmpty(perspectiveSeatId);

            if (isCompleted || next == null)
            {
                if (applied == null) return "No requests available in replay.";
                int apNum = applied.TotalRequests > 0 ? applied.TotalRequests : applied.RequestIndex;
                string apName = Faction(applied.SeatId, seatName);
                return $"End of recorded requests (last applied: #{apNum} {apName}, S{applied.Season}) · No upcoming request.";
            }

            string nextFaction = Faction(next.SeatId, seatName);
            int nextNum = next.TotalRequests > 0 ? next.TotalRequests : (next.RequestIndex);
            if (applied == null)
            {
                return $"Up next: #{nextNum} {nextFaction} (Season {next.Season} R{next.RequestIndex}) · Map shows opening {viewName} fog";
            }

            string viewNote = locked
                ? $"View locked to {viewName} (privacy enforced)"
                : $"Acting view now shows {viewName}'s fog";

            if (next.Season != applied.Season)
            {
                string sName = BalanceConfig.SeasonName(Math.Max(1, next.Season));
                return $"TURN FINAL + SEASON ROLLOVER -> S{next.Season} ({sName}) · Up next: #{nextNum} {nextFaction} · {viewNote}";
            }
            if (next.TurnToken != applied.TurnToken || !string.Equals(next.SeatId, applied.SeatId, StringComparison.Ordinal))
            {
                return $"TURN ENDED -> Next seat: #{nextNum} {nextFaction} (S{next.Season} R{next.RequestIndex}) · {viewNote}";
            }
            return $"Up next: #{nextNum} {nextFaction} (S{next.Season} R{next.RequestIndex}) · Map shows {viewName}'s fog";
        }

        public static string BuildCityRecentChanges(CityView city, Observation obs, string viewerSeatId,
            Func<string, string> seatName)
        {
            if (city == null || obs?.Events == null || obs.Events.Count == 0)
                return "Recent permitted changes: none recorded in observation.";

            var lines = new List<string>(4);
            for (int i = obs.Events.Count - 1; i >= 0 && lines.Count < 4; i--)
            {
                EventView ev = obs.Events[i];
                if (ev == null) continue;
                string cid = Val(ev, "city_id");
                if (!string.Equals(cid, city.Id, StringComparison.Ordinal)) continue;

                switch (ev.EventType)
                {
                    case "recruit":
                    {
                        string troops = Val(ev, "troops") ?? "?";
                        string unit = Val(ev, "unit_type") ?? "infantry";
                        lines.Add($"S{ev.Season}: Recruited +{troops} {unit} into city garrison (no field army until convert_garrison)");
                        break;
                    }
                    case "garrison_converted":
                    {
                        string troops = Val(ev, "troops") ?? "?";
                        string armyId = Val(ev, "army_id");
                        string unit = Val(ev, "unit_type") ?? "infantry";
                        string mode = Val(ev, "mode") ?? "spawned";
                        lines.Add($"S{ev.Season}: Converted {troops} {unit} from garrison -> field army {(armyId ?? "")} ({mode})".Trim());
                        break;
                    }
                    case "army_garrisoned":
                    {
                        string troops = Val(ev, "troops") ?? "?";
                        lines.Add($"S{ev.Season}: Field army absorbed +{troops} into garrison");
                        break;
                    }
                    case "battle_siege":
                    {
                        string outText = DemoActionDescriber.OutcomeLabel(Val(ev, "outcome"));
                        string tb = Val(ev, "troops_before"), ta = Val(ev, "troops_after");
                        string gb = Val(ev, "garrison_before"), ga = Val(ev, "garrison_after");
                        bool known = IsKnown(tb) && IsKnown(ta) && IsKnown(gb) && IsKnown(ga);
                        string nums = known ? $"attacker {tb}->{ta}, garrison {gb}->{ga}" : "casualties hidden (fog)";
                        lines.Add($"S{ev.Season}: Siege {outText} ({nums})");
                        break;
                    }
                    case "city_captured":
                    {
                        string winner = Faction(Val(ev, "winner_seat_id") ?? ev.ActorSeatId, seatName);
                        lines.Add(DemoActionDescriber.HasMatchingSiegeCapture(obs.Events, ev)
                            ? $"S{ev.Season}: Captured after siege by {winner}"
                            : $"S{ev.Season}: Control taken by {winner}");
                        break;
                    }
                    case "land_reclaimed":
                    {
                        string pct = Val(ev, "reclaim_pct") ?? Val(ev, "gain_pct");
                        if (!string.IsNullOrEmpty(pct)) lines.Add($"S{ev.Season}: Land reclaimed (yield {pct}%)");
                        break;
                    }
                }
            }
            return lines.Count > 0
                ? string.Join("\n", lines)
                : "Recent permitted city/garrison changes: none in view.";
        }

        public static string BuildArmyRecentChanges(ArmyView army, Observation obs,
            Func<string, string> seatName, Func<string, string> cityName)
        {
            if (army == null || obs?.Events == null || obs.Events.Count == 0)
                return "Recent permitted changes: none recorded in observation.";

            var lines = new List<string>(4);
            for (int i = obs.Events.Count - 1; i >= 0 && lines.Count < 4; i--)
            {
                EventView ev = obs.Events[i];
                if (ev == null) continue;

                switch (ev.EventType)
                {
                    case "battle_field":
                    {
                        string attArmy = Val(ev, "attacker_army_id");
                        string defArmy = Val(ev, "defender_army_id");
                        bool isAtt = string.Equals(attArmy, army.Id, StringComparison.Ordinal);
                        bool isDef = string.Equals(defArmy, army.Id, StringComparison.Ordinal);
                        if (!isAtt && !isDef) continue;
                        string outText = DemoActionDescriber.OutcomeLabel(Val(ev, "outcome"));
                        string ab = Val(ev, "attacker_troops_before"), aa = Val(ev, "attacker_troops_after");
                        string db = Val(ev, "defender_troops_before"), da = Val(ev, "defender_troops_after");
                        bool known = IsKnown(ab) && IsKnown(aa) && IsKnown(db) && IsKnown(da);
                        string sideNums = known
                            ? (isAtt ? $"this army {ab}->{aa} (enemy {db}->{da})" : $"this army {db}->{da} (enemy {ab}->{aa})")
                            : "troop counts hidden (fog)";
                        lines.Add($"S{ev.Season}: Field battle ({outText}; {sideNums})");
                        break;
                    }
                    case "battle_siege":
                    {
                        string attArmy = Val(ev, "army_id") ?? Val(ev, "attacker_army_id");
                        if (!string.Equals(attArmy, army.Id, StringComparison.Ordinal)) continue;
                        string outText = DemoActionDescriber.OutcomeLabel(Val(ev, "outcome"));
                        string city = Entity(Val(ev, "city_id"), cityName, "city");
                        string tb = Val(ev, "troops_before"), ta = Val(ev, "troops_after");
                        string gb = Val(ev, "garrison_before"), ga = Val(ev, "garrison_after");
                        bool known = IsKnown(tb) && IsKnown(ta) && IsKnown(gb) && IsKnown(ga);
                        string nums = known ? $"troops {tb}->{ta}, garrison {gb}->{ga}" : "troop counts hidden (fog)";
                        lines.Add($"S{ev.Season}: Assaulted {city} ({outText}; {nums})");
                        break;
                    }
                    case "army_routed":
                    {
                        if (!string.Equals(Val(ev, "army_id"), army.Id, StringComparison.Ordinal)) continue;
                        string lost = Val(ev, "rout_loss") ?? Val(ev, "troops_lost");
                        string lostText = IsKnown(lost) ? lost : "?";
                        lines.Add($"S{ev.Season}: Routed to {Val(ev, "to") ?? "rear"} (lost {lostText} extra troops)");
                        break;
                    }
                    case "garrison_converted":
                    {
                        if (!string.Equals(Val(ev, "army_id"), army.Id, StringComparison.Ordinal)) continue;
                        string cid = Entity(Val(ev, "city_id"), cityName, "city");
                        lines.Add($"S{ev.Season}: Formed/reinforced from {cid} garrison (+{Val(ev, "troops") ?? "?"})");
                        break;
                    }
                    case "army_moved":
                    {
                        if (!string.Equals(Val(ev, "army_id"), army.Id, StringComparison.Ordinal)) continue;
                        string from = Val(ev, "from"), to = Val(ev, "to");
                        if (!string.IsNullOrEmpty(from) && !string.IsNullOrEmpty(to))
                            lines.Add($"S{ev.Season}: Marched {from} -> {to}");
                        else if (!string.IsNullOrEmpty(to))
                            lines.Add($"S{ev.Season}: Spotted moving to {to}");
                        break;
                    }
                }
            }
            return lines.Count > 0
                ? string.Join("\n", lines)
                : "Recent permitted battle/move changes: none in view.";
        }

        public static string FormatDiplomacySummarySections(Observation obs, string viewerSeatId, int currentSeason,
            Func<string, string> seatName)
        {
            if (obs == null) return "Diplomacy details unavailable (no observation).";
            var lines = new List<string>();

            // 1. Active treaties (in force)
            lines.Add($"Active treaties ({obs.Treaties.Count}):");
            if (obs.Treaties.Count == 0)
            {
                lines.Add("  (none currently in force)");
            }
            else
            {
                foreach (TreatyView t in obs.Treaties)
                {
                    if (t == null) continue;
                    int left = Math.Max(1, t.ExpirySeason - currentSeason + 1);
                    lines.Add($"  • ACTIVE: {DemoActionDescriber.TreatyLabel(t.Type)} between {Faction(t.FactionA, seatName)} & {Faction(t.FactionB, seatName)} (through S{t.ExpirySeason}, {left}s left)");
                }
            }

            // 2. Proposals: strictly separate Accepted (awaiting rollover ratification) vs Proposed (pending reply)
            var acceptedAwaiting = new List<ProposalView>();
            var pendingOffers = new List<ProposalView>();
            foreach (ProposalView p in obs.Proposals)
            {
                if (p == null) continue;
                if (p.Accepted) acceptedAwaiting.Add(p);
                else pendingOffers.Add(p);
            }

            lines.Add($"Accepted (awaiting next-season ratification: {acceptedAwaiting.Count}):");
            if (acceptedAwaiting.Count == 0) lines.Add("  (none)");
            foreach (ProposalView p in acceptedAwaiting)
            {
                string note = string.IsNullOrEmpty(p.Text) ? "" : $" | text: \"{p.Text}\"";
                lines.Add($"  • ACCEPTED (not active yet): {DemoActionDescriber.TreatyLabel(p.Type)} ({p.DurationSeasons}s) {Faction(p.FromSeatId, seatName)} -> {Faction(p.ToSeatId, seatName)}{note}");
            }

            lines.Add($"Proposed / unanswered ({pendingOffers.Count}):");
            if (pendingOffers.Count == 0) lines.Add("  (none)");
            foreach (ProposalView p in pendingOffers)
            {
                string dir = string.Equals(p.FromSeatId, viewerSeatId, StringComparison.Ordinal)
                    ? $"Outgoing ({Faction(p.FromSeatId, seatName)} -> {Faction(p.ToSeatId, seatName)})"
                    : $"Incoming ({Faction(p.FromSeatId, seatName)} -> {Faction(p.ToSeatId, seatName)})";
                string textPart = string.IsNullOrEmpty(p.Text) ? " | proposal text: (none recorded)" : $" | proposal text: \"{p.Text}\"";
                lines.Add($"  • PROPOSED (not active): {DemoActionDescriber.TreatyLabel(p.Type)} ({p.DurationSeasons}s, sent S{p.ProposedSeason}) — {dir}{textPart}");
            }

            // 3. Recent permitted diplomatic messages from obs.Events
            var msgs = new List<string>();
            if (obs.Events != null)
            {
                for (int i = obs.Events.Count - 1; i >= 0 && msgs.Count < 6; i--)
                {
                    EventView ev = obs.Events[i];
                    if (ev == null || !string.Equals(ev.EventType, "message_sent", StringComparison.Ordinal)) continue;
                    string from = Faction(ev.ActorSeatId, seatName);
                    string to = Faction(Val(ev, "to_seat_id"), seatName);
                    string text = Val(ev, "text") ?? "(unavailable)";
                    msgs.Add($"  • S{ev.Season} {from} -> {to}: \"{text}\"");
                }
            }
            lines.Add($"Recent diplomatic messages ({msgs.Count} shown from seat view):");
            if (msgs.Count == 0) lines.Add("  (none)");
            else lines.AddRange(msgs);

            return string.Join("\n", lines);
        }

        private static string Val(EventView ev, string key)
            => ev.Payload != null && ev.Payload.TryGetValue(key, out string v) ? v : null;

        private static bool IsKnown(string s)
            => !string.IsNullOrEmpty(s) && s != "?" && !string.Equals(s, "unknown", StringComparison.OrdinalIgnoreCase);

        private static string Faction(string seatId, Func<string, string> resolver)
        {
            if (string.IsNullOrEmpty(seatId)) return "unknown faction";
            string r = resolver != null ? resolver(seatId) : null;
            return !string.IsNullOrEmpty(r) ? r : seatId;
        }

        private static string Entity(string id, Func<string, string> resolver, string fallback)
        {
            if (string.IsNullOrEmpty(id)) return fallback;
            string r = resolver != null ? resolver(id) : null;
            return !string.IsNullOrEmpty(r) ? r : id;
        }

        public static string FormatCityTrainingMetric(bool isOwnCity, int training, int viewerCap)
            => isOwnCity ? $"{training}/{viewerCap}" : training.ToString(CultureInfo.InvariantCulture);

        public static string FormatEvidenceInquiryAndNoteBlock(ReplayEvidenceInput input)
        {
            if (input == null) return null;
            var lines = new List<string>();
            if (!string.IsNullOrEmpty(input.InquiryQuerySummary))
                lines.Add("Inquiry query: " + input.InquiryQuerySummary);
            if (input.LinkedInquiryDeliveredToNextPrompt && !string.IsNullOrEmpty(input.LinkedInquiryResultText))
            {
                lines.Add($"Linked tool result (carried in next request #{input.LinkedNextRequestNumber} prompt): {input.LinkedInquiryResultText}");
            }
            else if (!string.IsNullOrEmpty(input.InquiryQuerySummary))
            {
                lines.Add("Linked tool result: unavailable in replay artifact (delivery to next prompt not established).");
            }
            if (input.IsStrategicNote)
            {
                lines.Add(input.NoteSavedOk && !string.IsNullOrEmpty(input.RecordedNoteText)
                    ? $"Strategic note text: \"{input.RecordedNoteText}\""
                    : "Strategic note: rejected or text unavailable.");
                if (input.LinkedNoteTrimmedInNextPrompt && input.LinkedNextRequestNumber.HasValue)
                    lines.Add($"Next prompt link (#{input.LinkedNextRequestNumber.Value}): dropped by prompt-assembly trim.");
                else if (input.LinkedNoteInNextPrompt && input.LinkedNextRequestNumber.HasValue)
                    lines.Add($"Next prompt link (#{input.LinkedNextRequestNumber.Value}): carried in prompt.");
            }
            return lines.Count > 0 ? string.Join("\n", lines) : null;
        }
    }
}
