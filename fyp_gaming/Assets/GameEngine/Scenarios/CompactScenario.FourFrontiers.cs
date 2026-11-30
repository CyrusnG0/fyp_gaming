using System.Collections.Generic;

namespace LuanShi.Engine
{
    public sealed partial class CompactScenario
    {
        public const string FourFrontiersId = "four-frontiers-v1";
        public const string ThreeCitiesId = "three-cities-v1";
        public static bool UsesFrontierScore(string id) => id == FourFrontiersId || id == ThreeCitiesId;

        public static CompactScenario ThreeCities { get; } = new CompactScenario(
            ThreeCitiesId, "Central City",
            new List<ScenarioFaction>
            {
                new ScenarioFaction { SeatId = "seat-0", Name = "Wei" },
                new ScenarioFaction { SeatId = "seat-1", Name = "Shu" },
            },
            new List<ScenarioCity>
            {
                new ScenarioCity { Id = "city-wei", Name = "Luoyang", X = 6, Z = 8, OwnerSeatId = "seat-0", Garrison = 500 },
                new ScenarioCity { Id = "city-shu", Name = "Chengdu", X = 20, Z = 8, OwnerSeatId = "seat-1", Garrison = 500 },
                new ScenarioCity { Id = "city-neutral-east", Name = "Wancheng", X = 13, Z = 8, Garrison = 300 },
            },
            new List<ScenarioArmy>
            {
                new ScenarioArmy { Id = "army-wei-1", Name = "Wei Vanguard", OwnerSeatId = "seat-0", X = 8, Z = 8, Troops = 2000 },
                new ScenarioArmy { Id = "army-wei-2", Name = "Wei Main Host", OwnerSeatId = "seat-0", X = 6, Z = 9, Troops = 2000 },
                new ScenarioArmy { Id = "army-shu-1", Name = "Shu Vanguard", OwnerSeatId = "seat-1", X = 18, Z = 8, Troops = 2000 },
                new ScenarioArmy { Id = "army-shu-2", Name = "Shu Main Host", OwnerSeatId = "seat-1", X = 20, Z = 9, Troops = 2000 },
            }, new List<ScenarioTower>());

        /// <summary>Two capitals, one nearby neutral city per side, and two central neutral cities.
        /// This is starting data only; it does not prescribe either controller's decisions.</summary>
        public static CompactScenario FourFrontiers { get; } = new CompactScenario(
            FourFrontiersId, "Four Frontiers",
            new List<ScenarioFaction>
            {
                new ScenarioFaction { SeatId = "seat-0", Name = "Wei" },
                new ScenarioFaction { SeatId = "seat-1", Name = "Shu" },
            },
            new List<ScenarioCity>
            {
                new ScenarioCity { Id = "city-wei", Name = "Luoyang", X = 6, Z = 8, OwnerSeatId = "seat-0", Garrison = 500 },
                new ScenarioCity { Id = "city-shu", Name = "Chengdu", X = 20, Z = 8, OwnerSeatId = "seat-1", Garrison = 500 },
                new ScenarioCity { Id = "city-neutral-wei", Name = "Xuchang", X = 5, Z = 8, Garrison = 300 },
                new ScenarioCity { Id = "city-neutral-shu", Name = "Jiangzhou", X = 21, Z = 8, Garrison = 300 },
                new ScenarioCity { Id = "city-neutral-west", Name = "Central West", X = 12, Z = 8, Garrison = 300 },
                new ScenarioCity { Id = "city-neutral-east", Name = "Wancheng", X = 13, Z = 8, Garrison = 300 },
            },
            new List<ScenarioArmy>
            {
                new ScenarioArmy { Id = "army-wei-1", Name = "Wei Vanguard", OwnerSeatId = "seat-0", X = 8, Z = 8, Troops = 2000 },
                new ScenarioArmy { Id = "army-wei-2", Name = "Wei Main Host", OwnerSeatId = "seat-0", X = 6, Z = 9, Troops = 2000 },
                new ScenarioArmy { Id = "army-shu-1", Name = "Shu Vanguard", OwnerSeatId = "seat-1", X = 18, Z = 8, Troops = 2000 },
                new ScenarioArmy { Id = "army-shu-2", Name = "Shu Main Host", OwnerSeatId = "seat-1", X = 20, Z = 9, Troops = 2000 },
            },
            new List<ScenarioTower>());
    }
}
