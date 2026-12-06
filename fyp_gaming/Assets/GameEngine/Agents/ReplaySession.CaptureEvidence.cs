using System;
using System.Collections.Generic;

namespace LuanShi.Engine
{
    public sealed partial class ReplaySession
    {
        /// <summary>
        /// Where a capturing army must stand, from the recording. A logged observation is taken before the
        /// seat acts, so after a successful assault the last observation still shows the army on its approach
        /// hex while the engine, correctly, has moved it onto the city it took. The expected hex is the city
        /// tile only when the recording itself shows a capture ended the game:
        /// <list type="bullet">
        /// <item>the run's recorded summary says it completed with stop reason <c>game_over</c>;</item>
        /// <item>the final request of the run is an accepted <c>attack_city</c> by this army, aimed at the hex of a city; and</item>
        /// <item>in the army owner's last observation that city belonged to another seat, or to nobody.</item>
        /// </list>
        /// A run that stopped for any other reason, an assault that was not the last order, or an order aimed at
        /// no city leaves the caller's ordinary comparison with the last observation, so a wrong position is still reported.
        /// </summary>
        private bool TryRecordedCaptureHex(string armyId, string ownerSeatId, int observedAtRequest,
            out int x, out int z, out string actionId, out string basis)
        {
            x = z = -1; actionId = null; basis = null;
            if (string.IsNullOrEmpty(armyId) || string.IsNullOrEmpty(ownerSeatId) || _bundle?.Requests == null || _bundle.Requests.Count == 0) return false;
            if (!string.Equals(_bundle.Summary?.State, "Completed", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(_bundle.Summary?.StopReason, "game_over", StringComparison.OrdinalIgnoreCase)) return false;

            int last = _bundle.Requests.Count - 1;
            if (observedAtRequest < 0 || observedAtRequest > last) return false;
            ReplayRequestRecord req = _bundle.Requests[last];
            if (!req.ResultOk || string.IsNullOrEmpty(req.CommandJson)) return false;
            if (!StrictJson.TryParseLenientNumbers(req.CommandJson, out JsonNode node, out _) || !(node is JsonObject cmd)) return false;
            if (Str(cmd, "type") != "attack_city" || Str(cmd, "target_id") != armyId) return false;

            int px = Int(cmd, "param_a"), pz = Int(cmd, "param_b");
            if (_engine?.State?.CityAt(px, pz) == null) return false;
            string ownerBefore = CityOwnerInObservation(_bundle.Requests[observedAtRequest], px, pz, out bool listed);
            if (!listed || string.Equals(ownerBefore, ownerSeatId, StringComparison.Ordinal)) return false;

            x = px; z = pz; actionId = Str(cmd, "action_id");
            basis = $"the run's last order, accepted attack_city {actionId} on the city tile ({px},{pz}), ended the game (recorded stop reason game_over); that city was not the army owner's when last observed";
            return true;
        }

        private static string CityOwnerInObservation(ReplayRequestRecord request, int cx, int cz, out bool listed)
        {
            listed = false;
            if (request == null || string.IsNullOrEmpty(request.ObservationJson)) return null;
            if (!StrictJson.TryParseLenientNumbers(request.ObservationJson, out JsonNode node, out _) || !(node is JsonObject obs)) return null;
            if (!obs.TryGet("cities", out JsonNode arr) || !(arr is JsonArray cities)) return null;
            foreach (JsonNode item in cities.Items)
            {
                if (!(item is JsonObject city) || Int(city, "x") != cx || Int(city, "z") != cz) continue;
                listed = true;
                string owner = Str(city, "owner_seat_id");
                return string.IsNullOrEmpty(owner) ? null : owner;
            }
            return null;
        }

        private static string Str(JsonObject o, string key)
            => o.TryGet(key, out JsonNode n) && n is JsonString s ? s.Value : "";

        private static int Int(JsonObject o, string key)
            => o.TryGet(key, out JsonNode n) && n is JsonInt i ? (int)i.Value : -1;
    }
}
