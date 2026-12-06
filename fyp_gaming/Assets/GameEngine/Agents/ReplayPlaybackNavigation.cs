using System;
using System.Collections.Generic;

namespace LuanShi.Engine
{
    /// <summary>
    /// Pure helpers behind the replay transport controls: where "Previous season" lands, and which hexes the
    /// presentation camera must keep in view for the assault that is about to be played. Nothing here touches
    /// Unity or the scene; the scene decides how to move the camera and how to draw.
    /// </summary>
    public static class ReplayPlaybackNavigation
    {
        /// <summary>The season the presenter would jump back to, or 0 when there is none (season one, or no run).</summary>
        public static int PreviousSeason(ReplaySession session)
            => session != null && session.CurrentSeason > 1 ? session.CurrentSeason - 1 : 0;

        public static bool CanGoToPreviousSeason(ReplaySession session) => PreviousSeason(session) > 0;

        /// <summary>
        /// Rebuilds the match from its opening state and applies recorded requests until the session reports the
        /// start of <paramref name="season"/>, then leaves it paused. This is the same boundary "Next season" stops
        /// at, so Previous followed by Next lands back where the presenter started. Returns the applied request count.
        /// </summary>
        public static int JumpToSeasonStart(ReplaySession session, int season)
        {
            if (session == null) return 0;
            session.Reset();
            session.Pause();
            int guard = session.TotalRequests + 1;
            while (!session.IsCompleted && session.CurrentSeason < season && guard-- > 0)
            {
                if (!session.StepRequest()) break;   // a paused divergence or the end of the recording
            }
            session.Pause();
            return session.CurrentRequestIndex;
        }

        /// <summary>
        /// The hexes of the assault in the next few recorded orders: each attacking army where it stands now and
        /// each hex it is ordered to strike. Only what the viewing seat can see is returned, so framing the camera
        /// never points at an army or a city that seat's fog hides. Order is attacker first, then target.
        /// </summary>
        public static List<KeyValuePair<int, int>> UpcomingAssaultHexes(ReplaySession session, Observation view, int lookahead = 6)
        {
            var hexes = new List<KeyValuePair<int, int>>();
            if (session?.Bundle?.Requests == null || view == null || session.Engine == null) return hexes;

            var seen = new HashSet<long>();
            void Add(int x, int z)
            {
                if (seen.Add(((long)x << 32) | (uint)z)) hexes.Add(new KeyValuePair<int, int>(x, z));
            }

            int end = Math.Min(session.Bundle.Requests.Count, session.CurrentRequestIndex + Math.Max(1, lookahead));
            for (int i = session.CurrentRequestIndex; i < end; i++)
            {
                ReplayRequestRecord req = session.Bundle.Requests[i];
                if (!req.ResultOk || string.IsNullOrEmpty(req.CommandJson)) continue;
                if (!StrictJson.TryParseLenientNumbers(req.CommandJson, out JsonNode node, out _) || !(node is JsonObject cmd)) continue;
                string type = Text(cmd, "type");
                bool field = type == ActionType.AttackArmy, city = type == ActionType.AttackCity;
                if (!field && !city) continue;

                ArmyView attacker = view.FindArmy(Text(cmd, "target_id"));
                int tx = Number(cmd, "param_a"), tz = Number(cmd, "param_b");
                bool targetVisible = false;
                if (city)
                {
                    foreach (CityView c in view.Cities) if (c.X == tx && c.Z == tz) { targetVisible = true; break; }
                }
                else
                {
                    foreach (ArmyView a in view.Armies) if (a.X == tx && a.Z == tz) { targetVisible = true; break; }
                }
                if (attacker != null) Add(attacker.X, attacker.Z);
                if (targetVisible) Add(tx, tz);
            }
            return hexes;
        }

        private static string Text(JsonObject o, string key)
            => o.TryGet(key, out JsonNode n) && n is JsonString s ? s.Value : "";

        private static int Number(JsonObject o, string key)
            => o.TryGet(key, out JsonNode n) && n is JsonInt i ? (int)i.Value : -1;
    }
}
