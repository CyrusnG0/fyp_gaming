using System;
using System.Collections.Generic;

namespace LuanShi.Engine
{
    public sealed partial class GameEngine
    {
        public bool HasEndedInDraw => State.IsDraw;
        /// <summary>
        /// Scenario-specific season-30 adjudication. Unification can already finish earlier.
        /// Rank lexicographically by owned cities, population, food, gold and prestige.
        /// A complete tie is a draw; no seat wins merely by being first in a list.
        /// </summary>
        private void ResolveFourFrontiersScore()
        {
            if (State.ScenarioId != CompactScenario.FourFrontiersId || State.Season != 30
                || State.WinnerSeatId != null || HasEndedInDraw) return;

            FactionState leader = null;
            long[] best = null;
            bool tie = false;
            foreach (FactionState faction in State.Factions)
            {
                if (faction == null || string.IsNullOrEmpty(faction.SeatId)) continue;
                var score = new long[5];
                foreach (CityState city in State.Cities)
                {
                    if (!string.Equals(city.OwnerSeatId, faction.SeatId, StringComparison.Ordinal)) continue;
                    score[0]++;
                    score[1] += city.Population;
                    score[2] += city.Food;
                    score[3] += city.Gold;
                }
                score[4] = faction.Prestige;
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
