using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace LuanShi.LoopPilot
{
    /// <summary>
    /// A small append-only file that keeps one named request allowance honest across runs. A run reserves
    /// its whole hard cap before the first provider call (a run that crashes keeps the full cap counted)
    /// and replaces that with the real request count when it ends. It holds names and counts only.
    /// </summary>
    internal static class RequestLedger
    {
        /// <summary>Returns a refusal message, or null after recording the reservation.</summary>
        public static string Reserve(string path, string ledger, int allowance, int cap, out string reservationId)
        {
            reservationId = Guid.NewGuid().ToString("N");
            if (cap < 1) return "this run has no finite request cap";
            int used = Used(path, ledger);
            if (cap > allowance - used)
                return "ledger '" + ledger + "' has " + (allowance - used) + " of " + allowance + " requests left; this run's cap is " + cap;
            Append(path, "{\"ledger\":" + JsonSerializer.Serialize(ledger) + ",\"id\":\"" + reservationId + "\",\"state\":\"reserved\",\"requests\":" + cap
                + ",\"at\":\"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\"}");
            return null;
        }

        /// <summary>Records the real count and returns a one-line summary of the ledger.</summary>
        public static string Finish(string path, string ledger, string reservationId, string runId, long requests, int allowance)
        {
            Append(path, "{\"ledger\":" + JsonSerializer.Serialize(ledger) + ",\"id\":\"" + reservationId + "\",\"state\":\"finished\",\"run_id\":"
                + JsonSerializer.Serialize(runId) + ",\"requests\":" + requests.ToString(CultureInfo.InvariantCulture) + "}");
            int used = Used(path, ledger);
            return used + " of " + allowance + " requests used, " + (allowance - used) + " left";
        }

        private static int Used(string path, string ledger)
        {
            if (!File.Exists(path)) return 0;
            var byId = new Dictionary<string, int>();
            foreach (string line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                using JsonDocument doc = JsonDocument.Parse(line);
                JsonElement e = doc.RootElement;
                if (e.GetProperty("ledger").GetString() != ledger) continue;
                byId[e.GetProperty("id").GetString()] = e.GetProperty("requests").GetInt32();
            }
            return byId.Values.Sum();
        }

        private static void Append(string path, string line)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.AppendAllText(path, line + "\n");
        }
    }
}
