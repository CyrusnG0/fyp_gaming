using System;
using System.Collections.Generic;

namespace LuanShi.Engine
{
    public static class FourFrontiersScoreRules
    {
        public const string CitiesPopulationFoodGoldPrestigeV1 = "four-frontiers-score-v1";
        public const string CitiesPrestigePopulationGoldV2 = "four-frontiers-score-v2";
        public const string Current = CitiesPrestigePopulationGoldV2;

        public static bool IsValid(string rule)
            => string.Equals(rule, CitiesPopulationFoodGoldPrestigeV1, StringComparison.Ordinal)
               || string.Equals(rule, CitiesPrestigePopulationGoldV2, StringComparison.Ordinal);

        public static bool IsHistoricalV1(string rule)
            => string.Equals(rule, CitiesPopulationFoodGoldPrestigeV1, StringComparison.Ordinal);

        public static string Normalize(string rule)
            => IsValid(rule) ? rule : Current;
    }

    public sealed partial class GameEngine
    {
        public bool HasEndedInDraw => State.IsDraw;
        /// <summary>
        /// Scenario-specific season-30 adjudication. Unification can already finish earlier.
        /// Current rule ranks lexicographically by owned cities, prestige, population and gold.
        /// Historical v1 replays preserve owned cities, population, food, gold and prestige.
        /// A complete tie is a draw; no seat wins merely by being first in a list.
        /// </summary>
        private void ResolveFourFrontiersScore()
        {
            if (!CompactScenario.UsesFrontierScore(State.ScenarioId) || State.Season != 30
                || State.WinnerSeatId != null || HasEndedInDraw) return;

            bool historicalV1 = FourFrontiersScoreRules.IsHistoricalV1(State.FourFrontiersScoreRule);
            FactionState leader = null;
            long[] best = null;
            bool tie = false;
            foreach (FactionState faction in State.Factions)
            {
                if (faction == null || string.IsNullOrEmpty(faction.SeatId)) continue;
                long[] score = ComputeFourFrontiersScoreTuple(faction, historicalV1);
                int comparison = best == null ? 1 : CompareScores(score, best);
                if (comparison > 0) { leader = faction; best = score; tie = false; }
                else if (comparison == 0) tie = true;
            }

            if (leader == null) return;
            if (tie)
            {
                State.IsDraw = true;
                Emit(null, null, "game_draw", "public", P("reason", "season_30_score_tie"), null);
                return;
            }
            State.WinnerSeatId = leader.SeatId;
            Emit(leader.SeatId, leader.Controller, "game_over", "public",
                P("winner_seat_id", leader.SeatId, "reason", "season_30_score"), null);
        }

        private long[] ComputeFourFrontiersScoreTuple(FactionState faction, bool historicalV1)
        {
            long cities = 0;
            long population = 0;
            long food = 0;
            long gold = 0;
            foreach (CityState city in State.Cities)
            {
                if (!string.Equals(city.OwnerSeatId, faction.SeatId, StringComparison.Ordinal)) continue;
                cities++;
                population += city.Population;
                food += city.Food;
                gold += city.Gold;
            }
            return historicalV1
                ? new long[] { cities, population, food, gold, faction.Prestige }
                : new long[] { cities, faction.Prestige, population, gold };
        }

        private static int CompareScores(IReadOnlyList<long> left, IReadOnlyList<long> right)
        {
            for (int i = 0; i < left.Count; i++)
            {
                int result = left[i].CompareTo(right[i]);
                if (result != 0) return result;
            }
            return 0;
        }
    }
}
