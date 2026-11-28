// KingdomDemo (partial) — read-only map entity inspection for Offline Replay and Live Spectator.
//
// Reads exclusively from the viewed seat's fog-filtered Observation (obs) and never mutates game
// state or exposes canonical enemy values outside sight or scout validity.

using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        private ScoutedCityView selScoutedCity;
        private Vector2 _inspectScroll;

        bool IsReadOnlyMapInspection => replayMode || spectatorMode;

        void ClearReadOnlyInspectionSelection()
        {
            selCity = null;
            selArmy = null;
            selScoutedCity = null;
            locationChoiceOpen = false;
        }

        void RefreshReadOnlySelection()
        {
            if (selScoutedCity == null) return;
            if (obs == null || obs.FindCity(selScoutedCity.CityId) != null)
            {
                selScoutedCity = null;
                return;
            }
            selScoutedCity = obs.FindScoutedCity(selScoutedCity.CityId);
        }

        void HandleReadOnlyMapClick(TBTK.Node node)
        {
            if (node == null || obs == null)
            {
                ClearReadOnlyInspectionSelection();
                return;
            }

            if (locationChoiceOpen && node.idxX == locationChoiceX && node.idxZ == locationChoiceZ)
            {
                locationChoiceOpen = false;
                return;
            }
            locationChoiceOpen = false;

            CityView cityView = obs.Cities.Find(c => c != null && c.X == node.idxX && c.Z == node.idxZ);
            ScoutedCityView scoutedView = cityView == null
                ? obs.ScoutedCities.Find(s => s != null && s.X == node.idxX && s.Z == node.idxZ && obs.FindCity(s.CityId) == null)
                : null;
            ArmyView armyView = obs.Armies.Find(a => a != null && a.X == node.idxX && a.Z == node.idxZ);

            if (armyView != null && (cityView != null || scoutedView != null))
            {
                if (cityView != null)
                {
                    locationChoiceOpen = true;
                    locationChoiceX = node.idxX;
                    locationChoiceZ = node.idxZ;
                    selCity = null;
                    selArmy = null;
                    selScoutedCity = null;
                    return;
                }
            }

            if (armyView != null)
            {
                selArmy = armyView;
                selCity = null;
                selScoutedCity = null;
                return;
            }
            if (cityView != null)
            {
                selCity = cityView;
                selArmy = null;
                selScoutedCity = null;
                return;
            }
            if (scoutedView != null)
            {
                selScoutedCity = scoutedView;
                selCity = null;
                selArmy = null;
                return;
            }

            ClearReadOnlyInspectionSelection();
        }

        void DrawReadOnlySelectionPanels()
        {
            if (selCity != null) DrawReadOnlyCityPanel(selCity);
            else if (selScoutedCity != null) DrawReadOnlyScoutedCityPanel(selScoutedCity);
            else if (selArmy != null) DrawReadOnlyArmyPanel(selArmy);
            DrawLocationChoice(uiBody, uiButton);
        }

        void DrawReadOnlyCityPanel(CityView city)
        {
            bool mine = string.Equals(city.OwnerSeatId, currentSeat, System.StringComparison.Ordinal);
            string owner = city.IsNeutral ? "Neutral" : SeatShort(city.OwnerSeatId);
            string moraleWarn = city.Morale < BalanceConfig.MoraleYieldPenaltyThreshold ? " (yield halved)" : "";
            string recent = DemoInspectionFormatter.BuildCityRecentChanges(city, obs, currentSeat, SeatShort);
            string trainingText = DemoInspectionFormatter.FormatCityTrainingMetric(mine, city.Training, MyTrainingCap());
            string stats =
                $"Source: {ViewedFactionNameFromObservation()}'s seat obs ({(mine ? "own city" : "in sight")})\n" +
                $"Population {city.Population}  |  Food {city.Food}  |  Gold {city.Gold}\n" +
                $"Garrison {city.Garrison} {UnitTypeName(city.GarrisonType)}  |  Morale {city.Morale}{moraleWarn}\n" +
                $"Reclaimed {city.ReclaimPct}%  |  Defense {city.Defense}/{BalanceConfig.DefenseMax}  |  Training {trainingText}";

            DrawReadOnlyInspectBox(
                $"{city.Name} ({owner}) — City",
                OwnerColor(city.OwnerSeatId),
                stats,
                "City / garrison / control events (viewed seat obs):",
                recent);
        }

        void DrawReadOnlyScoutedCityPanel(ScoutedCityView scouted)
        {
            string owner = string.IsNullOrEmpty(scouted.OwnerSeatId) ? "Neutral" : SeatShort(scouted.OwnerSeatId);
            string detail = scouted.Accuracy == BalanceConfig.ScoutAccuracyExact
                ? $"Garrison {scouted.Garrison}  |  Food {scouted.Food}  |  Gold {scouted.Gold}\nPopulation {scouted.Population}  |  Morale {scouted.Morale}  |  Defense {scouted.Defense}  |  Training {scouted.Training}"
                : $"Troops: {scouted.GarrisonBand}  |  Food: {scouted.FoodBand}";
            string stats =
                $"Source: {ViewedFactionNameFromObservation()}'s scout report ({scouted.Accuracy}; city outside live fog)\n" +
                $"{detail}\nReport valid through season {scouted.UntilSeason}";

            DrawReadOnlyInspectBox(
                $"{scouted.Name} ({owner}) — Scouted",
                MutedInk,
                stats,
                "Scope:",
                "Scouted report snapshot only (live fog values unavailable outside sight).");
        }

        void DrawReadOnlyArmyPanel(ArmyView army)
        {
            bool mine = string.Equals(army.OwnerSeatId, currentSeat, System.StringComparison.Ordinal);
            string owner = SeatShort(army.OwnerSeatId);
            string recent = DemoInspectionFormatter.BuildArmyRecentChanges(
                army, obs, SeatShort, id => DemoActionDescriber.SeatCityName(obs, id));
            string ownExtra = "";
            if (mine && engine != null)
            {
                int upkeep = (int)engine.Balance.TroopFoodUpkeep(army.Troops, army.UnitType);
                int marchesLeft = Mathf.Max(0, UnitTypes.MarchesPerSeason(army.UnitType) - army.MarchCountThisSeason);
                ownExtra = $"\nUpkeep {upkeep} food/season  |  Marches left {marchesLeft}/{UnitTypes.MarchesPerSeason(army.UnitType)}";
            }
            string stats =
                $"Source: {ViewedFactionNameFromObservation()}'s seat obs ({(mine ? "own army" : "enemy/other army in sight")})\n" +
                $"Owner: {owner}  |  Unit type: {UnitTypeName(army.UnitType)}\n" +
                $"Troops: {army.Troops}  |  Morale: {army.Morale}  |  Position: ({army.X}, {army.Z}){ownExtra}";

            DrawReadOnlyInspectBox(
                $"{army.Name} · {UnitTypeName(army.UnitType)} ({army.Troops})",
                OwnerColor(army.OwnerSeatId),
                stats,
                "Battle / casualty / movement events (viewed seat obs):",
                recent);
        }

        void DrawReadOnlyInspectBox(string title, Color accent, string stats, string eventsHeader, string eventsBody)
        {
            float width = ArmyPanelWidth;
            float innerW = width - 24f;
            float hStats = Mathf.Max(40f, uiSmallWrap.CalcHeight(new GUIContent(stats), innerW));
            float hEv = Mathf.Max(26f, uiMonoWrap.CalcHeight(new GUIContent(eventsBody), innerW));
            float totalH = 40f + hStats + 22f + hEv + 26f;

            Rect outer = PlaceSelectionPanel(width, Mathf.Min(360f, totalH));
            uiRects.Add(outer);
            DrawBackdrop(outer, accent);

            GUI.Label(new Rect(outer.x + 12f, outer.y + 8f, outer.width - 42f, 22f),
                EllipsizeToWidth(uiPanelTitle, title, outer.width - 44f), uiPanelTitle);
            if (GUI.Button(new Rect(outer.xMax - 28f, outer.y + 7f, 20f, 20f), "x", CompactButtonStyle(uiButton)))
            {
                ClearReadOnlyInspectionSelection();
                return;
            }

            float bodyContentH = hStats + 20f + hEv + 18f;
            Rect view = new Rect(outer.x + 8f, outer.y + 34f, outer.width - 16f, Mathf.Max(30f, outer.height - 40f));
            bool needsScroll = bodyContentH > view.height;
            float scrollW = view.width - (needsScroll ? 18f : 2f);
            if (needsScroll)
            {
                hStats = Mathf.Max(40f, uiSmallWrap.CalcHeight(new GUIContent(stats), scrollW));
                hEv = Mathf.Max(26f, uiMonoWrap.CalcHeight(new GUIContent(eventsBody), scrollW));
                bodyContentH = hStats + 20f + hEv + 18f;
            }
            _inspectScroll = GUI.BeginScrollView(view, _inspectScroll, new Rect(0f, 0f, scrollW, Mathf.Max(view.height, bodyContentH)));

            float cy = 0f;
            GUI.Label(new Rect(0f, cy, scrollW, hStats), stats, uiSmallWrap);
            cy += hStats + 6f;
            GUI.Label(new Rect(0f, cy, scrollW, 14f), eventsHeader, uiMonoTiny);
            cy += 15f;
            GUI.Label(new Rect(0f, cy, scrollW, hEv), eventsBody, uiMonoWrap);
            GUI.EndScrollView();
        }
    }
}
