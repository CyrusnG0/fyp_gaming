using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LuanShi.Engine
{
    /// <summary>What the last-action account carried, for the prompt and for the run record.</summary>
    public sealed class LoopDiffResult
    {
        /// <summary>The prompt block (header, order outcome, changes). Never null.</summary>
        public string Text = "";
        /// <summary>False when no before/after pair could be compared; the block then says unknown.</summary>
        public bool DiffAvailable;
        public int Changes;
        public int NewEventsShown;
        public int NewEventsOmitted;
        /// <summary>True when lines were dropped to respect <see cref="LoopObservationDiff.MaxChars"/>.</summary>
        public bool Truncated;
    }

    /// <summary>
    /// The engine-confirmed account of one order for the next request of the same seat. It compares
    /// two observations of that SAME seat, so it can only say what that seat could see:
    /// an entity absent from the later view is "no longer visible" (it may merely be out of sight
    /// range; its fate is unknown), never destroyed; one present only in the later view is "newly
    /// visible", never "created". Events are the seat's own filtered events newer than the earlier
    /// view. Player-written event text is not rendered. Anything the views cannot show is unknown.
    /// </summary>
    public static class LoopObservationDiff
    {
        public const int MaxChars = 1800;
        public const int MaxEvents = 6;
        private const int MaxEventChars = 140;
        public const string Header = "LAST ACTION RESULT (engine-confirmed; the changes compare your own "
            + "filtered view before and after this order):";

        public static LoopDiffResult Render(Observation before, Observation after, string orderText,
            bool accepted, string rejectionText)
        {
            var result = new LoopDiffResult();
            var head = new StringBuilder(256);
            head.Append(Header).Append('\n');
            head.Append("Order: ").Append(Clip(orderText, 160)).Append(" -> ")
                .Append(accepted ? "ACCEPTED" : "REJECTED" + (string.IsNullOrEmpty(rejectionText)
                    ? "" : ": " + Clip(rejectionText, 200))).Append('\n');

            if (before == null || after == null
                || !string.Equals(before.SeatId, after.SeatId, StringComparison.Ordinal)
                || !string.Equals(before.GameId, after.GameId, StringComparison.Ordinal))
            {
                head.Append("Changes: unknown (no comparable before/after view of your seat).");
                result.Text = head.ToString();
                return result;
            }
            result.DiffAvailable = true;

            var lines = new List<string>();
            DiffCities(before, after, lines);
            DiffArmies(before, after, lines);
            DiffTowers(before, after, lines);
            DiffScalars(before, after, lines);
            DiffDiplomacy(before, after, lines);
            result.Changes = lines.Count;

            List<string> events = NewEvents(before, after, out int omitted);
            result.NewEventsShown = events.Count;
            result.NewEventsOmitted = omitted;

            var body = new StringBuilder(512);
            int used = head.Length;
            int dropped = 0;
            foreach (string line in lines)
            {
                if (used + line.Length + 1 > MaxChars - 120) { dropped++; continue; }
                body.Append("- ").Append(line).Append('\n');
                used += line.Length + 3;
            }
            if (lines.Count == 0) body.Append("- No change in your own view.\n");
            if (dropped > 0)
            {
                body.Append("- (").Append(dropped.ToString(CultureInfo.InvariantCulture))
                    .Append(" more changes not shown; the observation above is current.)\n");
                result.Truncated = true;
            }
            if (events.Count > 0 || omitted > 0)
            {
                body.Append("New events in your view:\n");
                foreach (string e in events)
                {
                    if (used + e.Length + 3 > MaxChars) { result.Truncated = true; break; }
                    body.Append("- ").Append(e).Append('\n');
                    used += e.Length + 3;
                }
                if (omitted > 0)
                    body.Append("- (").Append(omitted.ToString(CultureInfo.InvariantCulture))
                        .Append(" more new events not shown.)\n");
            }
            body.Append("Details your view cannot show are unknown.");
            result.Text = head.ToString() + body;
            return result;
        }

        /// <summary>The block used when the account would not fit the prompt budget.</summary>
        public static string Unavailable(string orderText, bool accepted)
            => Header + "\nOrder: " + Clip(orderText, 160) + " -> " + (accepted ? "ACCEPTED" : "REJECTED")
               + "\nChanges: unknown (omitted: prompt size budget).";

        // ---- entities ------------------------------------------------------------------

        private static void DiffCities(Observation before, Observation after, List<string> lines)
        {
            foreach (CityView now in SortedById(after.Cities, c => c.Id))
            {
                CityView old = before.FindCity(now.Id);
                if (old == null)
                {
                    lines.Add("newly visible: city " + Label(now.Name, now.Id) + OwnerText(now.OwnerSeatId, after)
                        + " at (" + now.X + "," + now.Z + "), garrison " + now.Garrison);
                    continue;
                }
                var parts = new List<string>();
                Change(parts, "owner", OwnerName(old.OwnerSeatId, before), OwnerName(now.OwnerSeatId, after));
                Change(parts, "population", old.Population, now.Population);
                Change(parts, "food", old.Food, now.Food);
                Change(parts, "gold", old.Gold, now.Gold);
                Change(parts, "garrison", old.Garrison, now.Garrison);
                Change(parts, "garrison type", old.GarrisonType, now.GarrisonType);
                Change(parts, "morale", old.Morale, now.Morale);
                Change(parts, "defense", old.Defense, now.Defense);
                Change(parts, "training", old.Training, now.Training);
                if (parts.Count > 0)
                    lines.Add("city " + Label(now.Name, now.Id) + ": " + string.Join(", ", parts));
            }
            foreach (CityView old in SortedById(before.Cities, c => c.Id))
                if (after.FindCity(old.Id) == null)
                    lines.Add(Gone("city", Label(old.Name, old.Id), old.OwnerSeatId, before));
        }

        private static void DiffArmies(Observation before, Observation after, List<string> lines)
        {
            foreach (ArmyView now in SortedById(after.Armies, a => a.Id))
            {
                ArmyView old = before.FindArmy(now.Id);
                if (old == null)
                {
                    lines.Add("newly visible: army " + Label(now.Name, now.Id) + OwnerText(now.OwnerSeatId, after)
                        + " at (" + now.X + "," + now.Z + "), troops " + now.Troops);
                    continue;
                }
                var parts = new List<string>();
                if (old.X != now.X || old.Z != now.Z)
                    parts.Add("moved (" + old.X + "," + old.Z + ") -> (" + now.X + "," + now.Z + ")");
                Change(parts, "troops", old.Troops, now.Troops);
                Change(parts, "morale", old.Morale, now.Morale);
                Change(parts, "unit type", old.UnitType, now.UnitType);
                Change(parts, "owner", OwnerName(old.OwnerSeatId, before), OwnerName(now.OwnerSeatId, after));
                if (parts.Count > 0)
                    lines.Add("army " + Label(now.Name, now.Id) + ": " + string.Join(", ", parts));
            }
            foreach (ArmyView old in SortedById(before.Armies, a => a.Id))
                if (after.FindArmy(old.Id) == null)
                    lines.Add(Gone("army", Label(old.Name, old.Id), old.OwnerSeatId, before));
        }

        private static void DiffTowers(Observation before, Observation after, List<string> lines)
        {
            foreach (WatchTowerView now in SortedById(after.WatchTowers, t => t.Id))
            {
                WatchTowerView old = before.FindWatchTower(now.Id);
                if (old == null)
                    lines.Add("newly visible: watchtower " + Label(now.Name, now.Id)
                        + OwnerText(now.OwnerSeatId, after) + " at (" + now.X + "," + now.Z + ")");
                else if (!string.Equals(old.OwnerSeatId ?? "", now.OwnerSeatId ?? "", StringComparison.Ordinal))
                    lines.Add("watchtower " + Label(now.Name, now.Id) + ": owner "
                        + OwnerName(old.OwnerSeatId, before) + " -> " + OwnerName(now.OwnerSeatId, after));
            }
            foreach (WatchTowerView old in SortedById(before.WatchTowers, t => t.Id))
                if (after.FindWatchTower(old.Id) == null)
                    lines.Add(Gone("watchtower", Label(old.Name, old.Id), old.OwnerSeatId, before));
        }

        /// <summary>
        /// An entity that left the later view. Own entities are always visible to their seat, so an own
        /// one that is absent is reported as absent with an unknown cause; any other is "no longer
        /// visible" and explicitly not a statement that it ceased to exist.
        /// </summary>
        private static string Gone(string kind, string label, string ownerSeat, Observation before)
        {
            bool own = string.Equals(ownerSeat, before.SeatId, StringComparison.Ordinal);
            return own
                ? kind + " " + label + ": no longer in your view; cause unknown"
                : kind + " " + label + ": no longer visible (it may have left your sight range; its state is unknown)";
        }

        private static void DiffScalars(Observation before, Observation after, List<string> lines)
        {
            var parts = new List<string>();
            Change(parts, "command points", before.CommandPoints, after.CommandPoints);
            Change(parts, "prestige", before.Prestige, after.Prestige);
            Change(parts, "research points", before.ResearchPoints, after.ResearchPoints);
            if (parts.Count > 0) lines.Add(string.Join(", ", parts));
        }

        private static void DiffDiplomacy(Observation before, Observation after, List<string> lines)
        {
            foreach (RelationView now in SortedById(after.Relations, r => r.SeatId))
            {
                RelationView old = before.Relation(now.SeatId);
                if (old != null && old.AtWar != now.AtWar)
                    lines.Add("relation with " + OwnerName(now.SeatId, after) + ": at war "
                        + old.AtWar.ToString().ToLowerInvariant() + " -> " + now.AtWar.ToString().ToLowerInvariant());
            }
            if (before.Treaties.Count != after.Treaties.Count)
                lines.Add("treaties in force: " + before.Treaties.Count + " -> " + after.Treaties.Count);
            if (before.Proposals.Count != after.Proposals.Count)
                lines.Add("open proposals: " + before.Proposals.Count + " -> " + after.Proposals.Count);
        }

        // ---- events --------------------------------------------------------------------

        private static List<string> NewEvents(Observation before, Observation after, out int omitted)
        {
            omitted = 0;
            var shown = new List<string>();
            int baseline = int.MinValue;
            foreach (EventView e in before.Events) if (e.Seq > baseline) baseline = e.Seq;
            var fresh = new List<EventView>();
            foreach (EventView e in after.Events) if (e.Seq > baseline) fresh.Add(e);
            fresh.Sort((a, b) => a.Seq.CompareTo(b.Seq));
            foreach (EventView e in fresh)
            {
                if (shown.Count >= MaxEvents) { omitted++; continue; }
                shown.Add(RenderEvent(e));
            }
            return shown;
        }

        /// <summary>Event type and payload only. The free text field is never rendered.</summary>
        private static string RenderEvent(EventView e)
        {
            var sb = new StringBuilder(96);
            sb.Append('#').Append(e.Seq.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(e.EventType);
            if (e.Payload != null && e.Payload.Count > 0)
            {
                var keys = new List<string>(e.Payload.Keys);
                keys.Sort(StringComparer.Ordinal);
                sb.Append(':');
                foreach (string k in keys)
                    sb.Append(' ').Append(k).Append('=').Append(e.Payload[k]);
            }
            return Clip(sb.ToString(), MaxEventChars);
        }

        // ---- helpers -------------------------------------------------------------------

        private static List<T> SortedById<T>(List<T> items, Func<T, string> id)
        {
            var copy = new List<T>(items);
            copy.Sort((a, b) => string.CompareOrdinal(id(a), id(b)));
            return copy;
        }

        private static void Change(List<string> parts, string name, int was, int now)
        {
            if (was != now) parts.Add(name + " " + was + " -> " + now);
        }

        private static void Change(List<string> parts, string name, string was, string now)
        {
            if (!string.Equals(was ?? "", now ?? "", StringComparison.Ordinal))
                parts.Add(name + " " + (was ?? "none") + " -> " + (now ?? "none"));
        }

        private static string Label(string name, string id)
            => string.IsNullOrEmpty(name) || string.Equals(name, id, StringComparison.Ordinal)
                ? id : name + " (" + id + ")";

        private static string OwnerName(string seatId, Observation view)
        {
            if (string.IsNullOrEmpty(seatId)) return "neutral";
            if (string.Equals(seatId, view.SeatId, StringComparison.Ordinal)) return "you";
            return view.Faction(seatId)?.Name ?? seatId;
        }

        private static string OwnerText(string seatId, Observation view) => ", owner " + OwnerName(seatId, view);

        private static string Clip(string value, int max)
        {
            if (string.IsNullOrEmpty(value)) return "";
            value = value.Replace('\r', ' ').Replace('\n', ' ');
            return value.Length <= max ? value : value.Substring(0, max);
        }
    }
}
