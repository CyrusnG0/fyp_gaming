using System;
using System.Collections.Generic;

namespace LuanShi.Engine
{
    public static partial class DemoActionDescriber
    {
        private static string FormatCityCaptureConsequence(
            IReadOnlyList<EventView> events,
            EventView capEv,
            ActionCommand cmd,
            Observation beforeObs,
            Func<string, string> cityLabel)
        {
            string cityId = Val(capEv, "city_id");
            string city = EntityText(cityId, cityLabel, "city");
            if (HasMatchingSiegeCapture(events, capEv))
                return $"City captured after siege: {city}";
            if (IsNeutralOccupationConfirmed(events, capEv, cmd, beforeObs, cityId))
                return $"Neutral city occupied (march, no siege): {city}";
            return $"City control changed: {city}";
        }

        internal static bool HasMatchingSiegeCapture(IReadOnlyList<EventView> events, EventView capEv)
        {
            if (events == null || capEv == null) return false;
            string cityId = Val(capEv, "city_id");
            string actionId = capEv.SourceActionId;
            if (string.IsNullOrEmpty(cityId) || string.IsNullOrEmpty(actionId)) return false;
            for (int i = 0; i < events.Count; i++)
            {
                EventView s = events[i];
                if (s == null || !string.Equals(s.EventType, "battle_siege", StringComparison.Ordinal)) continue;
                if (!string.Equals(s.SourceActionId, actionId, StringComparison.Ordinal)) continue;
                if (!string.Equals(Val(s, "city_id"), cityId, StringComparison.Ordinal)) continue;
                if (s.Season != capEv.Season) continue;
                if (capEv.Seq > 0 && s.Seq > capEv.Seq) continue;
                if (string.Equals(Val(s, "outcome"), "captured", StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static bool IsNeutralOccupationConfirmed(
            IReadOnlyList<EventView> events,
            EventView capEv,
            ActionCommand cmd,
            Observation beforeObs,
            string cityId)
        {
            if (capEv == null || string.IsNullOrEmpty(capEv.SourceActionId)) return false;
            if (cmd == null || !string.Equals(cmd.Type, ActionType.March, StringComparison.Ordinal)) return false;
            if (string.IsNullOrEmpty(cmd.ActionId)
                || !string.Equals(cmd.ActionId, capEv.SourceActionId, StringComparison.Ordinal))
                return false;
            if (beforeObs == null || string.IsNullOrEmpty(cityId)) return false;

            CityView beforeCity = beforeObs.FindCity(cityId);
            if (beforeCity == null || !beforeCity.IsNeutral) return false;
            if (beforeCity.X != cmd.ParamA || beforeCity.Z != cmd.ParamB) return false;

            string capArmyId = Val(capEv, "army_id");
            if (!string.IsNullOrEmpty(capArmyId) && !string.IsNullOrEmpty(cmd.TargetId)
                && !string.Equals(capArmyId, cmd.TargetId, StringComparison.Ordinal))
                return false;

            if (events != null)
            {
                for (int i = 0; i < events.Count; i++)
                {
                    EventView m = events[i];
                    if (m == null || !string.Equals(m.EventType, "army_moved", StringComparison.Ordinal)) continue;
                    if (!string.Equals(m.SourceActionId, capEv.SourceActionId, StringComparison.Ordinal)) continue;
                    string to = Val(m, "to");
                    if (!string.IsNullOrEmpty(to) && !string.Equals(to, $"[{cmd.ParamA},{cmd.ParamB}]", StringComparison.Ordinal))
                        return false;
                }
            }
            return true;
        }
    }
}
