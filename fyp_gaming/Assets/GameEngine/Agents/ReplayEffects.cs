using System;
using System.Collections.Generic;

namespace LuanShi.Engine
{
    /// <summary>What a replay step should look like on the map, as the viewed seat is allowed to see it.</summary>
    public enum ReplayEffectKind
    {
        /// <summary>A visible army went from one hex to another (<see cref="ReplayEffect.HasOrigin"/> is false when only the arrival was seen).</summary>
        March,
        /// <summary>An army fought another army or assaulted a city; the losses are the public battle record's.</summary>
        Clash,
        /// <summary>A visible army was destroyed: the engine removed it and said so.</summary>
        Defeat,
        /// <summary>A visible army went into a city's garrison, so it leaves the field without being beaten.</summary>
        Garrison,
        /// <summary>An army the viewer was watching is no longer in the viewer's observation. Nothing says what happened to it.</summary>
        OutOfSight,
        /// <summary>A city the viewer can see changed hands.</summary>
        CityFall,
    }

    /// <summary>One presentation cue. Plain data; the scene decides how long and how loud it is.</summary>
    public sealed class ReplayEffect
    {
        public ReplayEffectKind Kind;
        public string ArmyId;
        public string OwnerSeatId;
        public bool HasOrigin;
        public int FromX, FromZ, ToX, ToZ;
        /// <summary>March: the army was thrown back to a friendly city by a lost fight.</summary>
        public bool Retreat;
        /// <summary>March: the army moved onto the city it just took, so it plays after the assault, not before.</summary>
        public bool Occupy;
        public string DefenderArmyId;
        public string CityId;
        public int AttackerLoss, DefenderLoss;
        public string Outcome;
        public string Cause;
        public string OldOwnerSeatId, NewOwnerSeatId;
        public int SourceSeq;

        public override string ToString()
        {
            switch (Kind)
            {
                case ReplayEffectKind.March:
                    return "march " + ArmyId + (HasOrigin ? " [" + FromX + "," + FromZ + "]" : " (origin unseen)")
                        + " -> [" + ToX + "," + ToZ + "]" + (Retreat ? " retreat" : "");
                case ReplayEffectKind.Clash:
                    return "clash " + ArmyId + " vs " + (DefenderArmyId ?? CityId) + " losses " + AttackerLoss + "/" + DefenderLoss + " " + Outcome;
                case ReplayEffectKind.Defeat: return "defeat " + ArmyId + " (" + Cause + ") at [" + FromX + "," + FromZ + "]";
                case ReplayEffectKind.Garrison: return "garrison " + ArmyId + " at [" + FromX + "," + FromZ + "]";
                case ReplayEffectKind.OutOfSight: return "out of sight " + ArmyId + " last seen [" + FromX + "," + FromZ + "]";
                default: return "city fall " + CityId + " " + OldOwnerSeatId + " -> " + NewOwnerSeatId;
            }
        }
    }

    /// <summary>The board as one viewer last saw it: the baseline the next step is compared against.</summary>
    public sealed class ReplayBoardSnapshot
    {
        public sealed class ArmySnap
        {
            public string OwnerSeatId;
            public int X, Z;
            public bool Visible;
        }

        public string ViewSeat;
        public int LastEventSeq;
        public readonly Dictionary<string, ArmySnap> Armies = new Dictionary<string, ArmySnap>(StringComparer.Ordinal);
        public readonly Dictionary<string, string> CityOwner = new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly HashSet<string> VisibleCities = new HashSet<string>(StringComparer.Ordinal);

        public static ReplayBoardSnapshot Capture(GameEngine engine, Observation view, string viewSeat)
        {
            var snap = new ReplayBoardSnapshot { ViewSeat = viewSeat };
            if (engine == null) return snap;
            IReadOnlyList<EventRecord> records = engine.Log.Records;
            snap.LastEventSeq = records.Count > 0 ? records[records.Count - 1].Seq : 0;
            foreach (ArmyState army in engine.State.Armies)
                snap.Armies[army.Id] = new ArmySnap
                {
                    OwnerSeatId = army.OwnerSeatId, X = army.X, Z = army.Z,
                    Visible = view != null && view.FindArmy(army.Id) != null,
                };
            foreach (CityState city in engine.State.Cities)
            {
                snap.CityOwner[city.Id] = city.OwnerSeatId;
                if (view != null && view.FindCity(city.Id) != null) snap.VisibleCities.Add(city.Id);
            }
            return snap;
        }
    }

    /// <summary>
    /// Turns "the board before" and "the engine now" into presentation cues. It reads canonical state only
    /// to decide what happened, and shows a cue only where the viewed seat's own observation (before or
    /// after the step) contains the army or city, so a replay never draws what that faction could not see.
    /// The recordings carry no march route (only origin and destination), so a march is an origin-to-destination
    /// cue; a path would have to be invented, and an invented path could cross hexes the viewer cannot see.
    /// </summary>
    public static class ReplayEffectPlanner
    {
        public static List<ReplayEffect> Plan(ReplayBoardSnapshot before, GameEngine engine, Observation viewAfter, string viewSeat)
        {
            var effects = new List<ReplayEffect>();
            if (before == null || engine == null) return effects;
            bool sameViewer = string.Equals(before.ViewSeat, viewSeat, StringComparison.Ordinal);

            var fresh = new List<EventRecord>();
            foreach (EventRecord record in engine.Log.Records)
                if (record.Seq > before.LastEventSeq) fresh.Add(record);

            foreach (var kv in before.Armies)
            {
                string id = kv.Key;
                ReplayBoardSnapshot.ArmySnap was = kv.Value;
                bool wasVisible = was.OwnerSeatId == viewSeat || (sameViewer && was.Visible);
                ArmyState now = engine.State.FindArmy(id);
                if (now == null)
                {
                    if (!wasVisible) continue;
                    EventRecord gone = Latest(fresh, "army_destroyed", "army_id", id);
                    string cause = gone != null ? Value(gone, "cause") : null;
                    effects.Add(new ReplayEffect
                    {
                        Kind = cause == "garrisoned" ? ReplayEffectKind.Garrison : ReplayEffectKind.Defeat,
                        ArmyId = id, OwnerSeatId = was.OwnerSeatId, FromX = was.X, FromZ = was.Z, ToX = was.X, ToZ = was.Z,
                        Cause = cause ?? "removed", SourceSeq = gone != null ? gone.Seq : 0,
                    });
                    continue;
                }

                bool visibleNow = viewAfter != null && viewAfter.FindArmy(id) != null;
                bool moved = now.X != was.X || now.Z != was.Z;
                if (visibleNow && moved)
                {
                    EventRecord routed = Latest(fresh, "army_routed", "army_id", id);
                    effects.Add(new ReplayEffect
                    {
                        Kind = ReplayEffectKind.March, ArmyId = id, OwnerSeatId = now.OwnerSeatId, HasOrigin = wasVisible,
                        FromX = was.X, FromZ = was.Z, ToX = now.X, ToZ = now.Z, Retreat = routed != null,
                        SourceSeq = routed != null ? routed.Seq : 0,
                    });
                }
                else if (wasVisible && !visibleNow)
                {
                    // No destination and no cause: the viewer's observation just stopped containing the army.
                    effects.Add(new ReplayEffect
                    {
                        Kind = ReplayEffectKind.OutOfSight, ArmyId = id, OwnerSeatId = was.OwnerSeatId,
                        FromX = was.X, FromZ = was.Z, ToX = was.X, ToZ = was.Z,
                    });
                }
            }

            foreach (EventRecord ev in fresh)
            {
                if (ev.EventType == "battle_field")
                {
                    string a = Value(ev, "attacker_army_id"), d = Value(ev, "defender_army_id");
                    if (!(SeenArmy(before, viewAfter, a, viewSeat, sameViewer) || SeenArmy(before, viewAfter, d, viewSeat, sameViewer))) continue;
                    ReplayBoardSnapshot.ArmySnap at = before.Armies.TryGetValue(d, out var ds) ? ds : null;
                    ArmyState defenderNow = engine.State.FindArmy(d);
                    effects.Add(new ReplayEffect
                    {
                        Kind = ReplayEffectKind.Clash, ArmyId = a, DefenderArmyId = d, SourceSeq = ev.Seq,
                        OwnerSeatId = Value(ev, "attacker_seat_id"),
                        ToX = at != null ? at.X : (defenderNow != null ? defenderNow.X : 0),
                        ToZ = at != null ? at.Z : (defenderNow != null ? defenderNow.Z : 0),
                        AttackerLoss = Int(ev, "attacker_losses"), DefenderLoss = Int(ev, "defender_losses"),
                        Outcome = Value(ev, "outcome"),
                    });
                }
                else if (ev.EventType == "battle_siege")
                {
                    string a = Value(ev, "army_id"), c = Value(ev, "city_id");
                    bool cityShown = before.VisibleCities.Contains(c) && sameViewer || (viewAfter != null && viewAfter.FindCity(c) != null);
                    if (!(cityShown || SeenArmy(before, viewAfter, a, viewSeat, sameViewer))) continue;
                    CityState city = engine.State.FindCity(c);
                    effects.Add(new ReplayEffect
                    {
                        Kind = ReplayEffectKind.Clash, ArmyId = a, CityId = c, SourceSeq = ev.Seq,
                        OwnerSeatId = Value(ev, "attacker_seat_id"),
                        ToX = city != null ? city.X : 0, ToZ = city != null ? city.Z : 0,
                        AttackerLoss = Int(ev, "army_losses"), DefenderLoss = Int(ev, "garrison_losses"),
                        Outcome = Value(ev, "outcome"),
                    });
                }
                else if (ev.EventType == "city_captured")
                {
                    string c = Value(ev, "city_id");
                    CityState city = engine.State.FindCity(c);
                    if (city == null) continue;
                    bool cityShown = (sameViewer && before.VisibleCities.Contains(c)) || (viewAfter != null && viewAfter.FindCity(c) != null);
                    if (!cityShown) continue;
                    before.CityOwner.TryGetValue(c, out string oldOwner);
                    if (oldOwner == city.OwnerSeatId) continue;
                    effects.Add(new ReplayEffect
                    {
                        Kind = ReplayEffectKind.CityFall, CityId = c, ArmyId = Value(ev, "army_id"),
                        ToX = city.X, ToZ = city.Z, OldOwnerSeatId = oldOwner, NewOwnerSeatId = city.OwnerSeatId, SourceSeq = ev.Seq,
                    });
                }
            }
            foreach (ReplayEffect fall in effects)
            {
                if (fall.Kind != ReplayEffectKind.CityFall) continue;
                foreach (ReplayEffect move in effects)
                    if (move.Kind == ReplayEffectKind.March && move.ArmyId == fall.ArmyId && move.ToX == fall.ToX && move.ToZ == fall.ToZ)
                        move.Occupy = true;
            }
            // Play order: approach, fight, who is lost, the winner moving in, the city changing hands.
            effects.Sort((a, b) => Phase(a).CompareTo(Phase(b)));
            return effects;
        }

        /// <summary>The order cues play in. Stable within a phase because List.Sort is applied to distinct phases only where it matters.</summary>
        public static int Phase(ReplayEffect e)
        {
            switch (e.Kind)
            {
                case ReplayEffectKind.March: return e.Occupy ? 3 : 0;
                case ReplayEffectKind.Clash: return 1;
                case ReplayEffectKind.Defeat:
                case ReplayEffectKind.Garrison:
                case ReplayEffectKind.OutOfSight: return 2;
                default: return 4;
            }
        }

        private static bool SeenArmy(ReplayBoardSnapshot before, Observation after, string id, string viewSeat, bool sameViewer)
        {
            if (string.IsNullOrEmpty(id)) return false;
            if (after != null && after.FindArmy(id) != null) return true;
            return before.Armies.TryGetValue(id, out var snap) && (snap.OwnerSeatId == viewSeat || (sameViewer && snap.Visible));
        }

        private static EventRecord Latest(List<EventRecord> events, string type, string key, string value)
        {
            for (int i = events.Count - 1; i >= 0; i--)
                if (events[i].EventType == type && Value(events[i], key) == value) return events[i];
            return null;
        }

        private static string Value(EventRecord ev, string key)
            => ev.Payload != null && ev.Payload.TryGetValue(key, out string v) ? v : null;

        private static int Int(EventRecord ev, string key)
            => int.TryParse(Value(ev, key), out int n) ? n : 0;
    }
}
