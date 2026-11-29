using System.Collections.Generic;

namespace LuanShi.Engine
{
    public sealed partial class CompactScenario
    {
        public const string CityApproachId = "city-approach-v1";
        public const string CityApproachSwappedId = CityApproachId + "-swapped";

        /// <summary>
        /// Opt-in live enemy-city approach setup (mirrors the geometry and starting stock of
        /// <c>cs-city-approach-v1</c> as pure data, with zero scenario goal, strategic advice or
        /// scripted orders). Both seats remain free to choose their own actions under normal
        /// production rules and prompts:
        /// <list type="bullet">
        /// <item><c>seat-0</c> (Wei) opens at <c>Luoyang</c> (6,8) with 0 field armies, 1,500
        /// garrison, 5,000 food, 5,000 gold, 10,000 population and 30 opening research points
        /// (+15 seasonal income at Season 1 start).</item>
        /// <item><c>seat-1</c> (Shu) holds a visible frontier city <c>Wancheng</c> at (9,8) (3 hexes
        /// away, 500 garrison, 5,000 food) plus a distant reserve capital <c>Chengdu</c> at (20,8)
        /// and two armies at (19,8) and (22,9) outside Wei's initial sight, so the match continues
        /// if the frontier city falls.</item>
        /// </list>
        /// </summary>
        public static CompactScenario CityApproach { get; } = new CompactScenario(
            CityApproachId,
            "Enemy-city approach",
            new List<ScenarioFaction>
            {
                new ScenarioFaction { SeatId = "seat-0", Name = "Wei", ResearchPoints = 30 },
                new ScenarioFaction { SeatId = "seat-1", Name = "Shu", ResearchPoints = 30 },
            },
            new List<ScenarioCity>
            {
                new ScenarioCity
                {
                    Id = "city-wei", Name = "Luoyang", X = 6, Z = 8, OwnerSeatId = "seat-0",
                    Population = 10000, FoodOverride = 5000, GoldOverride = 5000, Garrison = 1500,
                },
                new ScenarioCity
                {
                    Id = "city-shu-front", Name = "Wancheng", X = 9, Z = 8, OwnerSeatId = "seat-1",
                    Population = 10000, FoodOverride = 5000, Garrison = 500,
                },
                new ScenarioCity
                {
                    Id = "city-shu", Name = "Chengdu", X = 20, Z = 8, OwnerSeatId = "seat-1",
                    Population = 10000, FoodOverride = 5000, GoldOverride = 500, Garrison = 500,
                },
            },
            new List<ScenarioArmy>
            {
                new ScenarioArmy
                {
                    Id = "army-shu-1", Name = "Shu Main Host", OwnerSeatId = "seat-1",
                    X = 19, Z = 8, Troops = 3000, UnitType = UnitTypes.Infantry,
                },
                new ScenarioArmy
                {
                    Id = "army-shu-2", Name = "Shu Reserve Host", OwnerSeatId = "seat-1",
                    X = 22, Z = 9, Troops = 500, UnitType = UnitTypes.Infantry,
                },
            },
            new List<ScenarioTower>());
    }
}
