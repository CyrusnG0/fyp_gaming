using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LuanShi.Engine;

// Flag-off fidelity probe: runs a deterministic two-seat spectator game and dumps hashes of every
// prompt plus the normalised run records, so the same file can be produced by the base commit and by
// the pilot branch and compared byte for byte. It references no loop API.
internal static class Probe
{
    private sealed class ScriptTransport : ILlmTransport
    {
        public string Provider => "fake";
        public string Model => "fake-model";
        public readonly List<LlmRequest> Seen = new List<LlmRequest>();
        private readonly Dictionary<string, int> _count = new Dictionary<string, int>();
        private readonly bool _deliberation;
        public ScriptTransport(bool deliberation) { _deliberation = deliberation; }

        public Task<LlmResponse> SendAsync(LlmRequest request, CancellationToken ct)
        {
            Seen.Add(request);
            Match sm = Regex.Match(request.User, "\"game_id\":\"[^\"]*\",\"seat_id\":\"(seat-\\d)\"");
            Match ss = Regex.Match(request.User, "\"season\":(\\d+)");
            string key = sm.Groups[1].Value + "/" + ss.Groups[1].Value;
            _count.TryGetValue(key, out int n);
            _count[key] = n + 1;
            string seat = sm.Groups[1].Value;
            string text;
            if (_deliberation && seat == "seat-0" && n == 0) text = "{\"note\":\"plan A: grow then expand\"}";
            else if (_deliberation && seat == "seat-0" && n == 1) text = "{\"tool\":\"search_history\",\"query\":\"x\",\"limit\":3}";
            else if (n == (_deliberation && seat == "seat-0" ? 2 : 0))
                text = "{\"type\":\"train\",\"target_id\":\"" + (seat == "seat-0" ? "city-wei" : "city-shu") + "\",\"summary\":\"probe order\"}";
            else text = "{\"type\":\"end_turn\",\"summary\":\"probe done\"}";
            return Task.FromResult(LlmResponse.Success(text, 1, 100, 20, "fake", "stop", 10));
        }
    }

    private static string Sha(string text)
    {
        using (SHA256 sha = SHA256.Create())
            return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? "")).Select(b => b.ToString("x2")));
    }

    private static string Normalise(string line)
    {
        line = Regex.Replace(line, "run-\\d{17}-[0-9a-f]{8}", "RUN");
        line = Regex.Replace(line, "\"captured_utc\":\"[^\"]*\"", "\"captured_utc\":\"T\"");
        line = Regex.Replace(line, "\"latency_ms\":\\d+", "\"latency_ms\":N");
        line = Regex.Replace(line, "\"elapsed_ms\":\\d+", "\"elapsed_ms\":N");
        line = Regex.Replace(line, "\"exec_ms\":\\d+", "\"exec_ms\":N");
        line = Regex.Replace(line, "\"(measured_elapsed_ms|wall_clock_ms)\":\\d+", "\"$1\":N");
        return line;
    }

    private static MapData DemoMap()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "demo-map.json")));
        var root = doc.RootElement;
        int width = root.GetProperty("width").GetInt32();
        int height = root.GetProperty("height").GetInt32();
        var map = new MapData
        {
            Width = width, Height = height, Walkable = new bool[width * height],
            Cost = new int[width * height], Neighbors = new int[width * height][],
        };
        for (int i = 0; i < map.Cost.Length; i++) map.Cost[i] = 1;
        foreach (var node in root.GetProperty("nodes").EnumerateArray())
        {
            int x = node.GetProperty("x").GetInt32(), z = node.GetProperty("z").GetInt32();
            map.Walkable[map.Index(x, z)] = node.GetProperty("walkable").GetBoolean();
            map.Cost[map.Index(x, z)] = node.GetProperty("cost").GetInt32();
        }
        foreach (var pair in root.GetProperty("neighbors").EnumerateObject())
        {
            string[] parts = pair.Name.Split(',');
            var list = new List<int>();
            foreach (var n in pair.Value.EnumerateArray()) list.Add(map.Index(n[0].GetInt32(), n[1].GetInt32()));
            map.Neighbors[map.Index(int.Parse(parts[0]), int.Parse(parts[1]))] = list.ToArray();
        }
        for (int i = 0; i < map.Neighbors.Length; i++)
        {
            if (map.Neighbors[i] == null) map.Neighbors[i] = Array.Empty<int>();
            if (map.Cost[i] < 1) map.Cost[i] = 1;
        }
        return map;
    }

    private static void RunOne(string label, LlmConfig cfg, bool deliberation, StringBuilder output)
    {
        string dir = Path.Combine(Path.GetTempPath(), "offprobe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var engine = new GameEngine(5151, "off-probe", BalanceProfile.Standard);
            engine.State.Map = DemoMap();
            CompactScenario.FourFrontiers.Apply(engine);
            engine.BeginSeason();
            var transport = new ScriptTransport(deliberation);
            var recorder = new LlmRunRecorder(dir);
            var runner = new LlmTurnRunner(transport, cfg, recorder);
            var spectator = new SpectatorSession(engine, runner, 2, 5151, recorder);
            recorder.WriteReplayBootstrap(engine, 5151, cfg, "off-probe", "spectator", 2);
            spectator.Start();
            for (int n = 0; spectator.State == SpectatorState.Running && n < 20000; n++)
            { spectator.Tick(); Thread.Sleep(1); }
            output.AppendLine("== " + label + " state=" + spectator.State + " requests=" + transport.Seen.Count
                + " in=" + runner.ReportedInputTokens + " out=" + runner.ReportedOutputTokens);
            for (int i = 0; i < transport.Seen.Count; i++)
                output.AppendLine("REQ " + i + " sys=" + Sha(transport.Seen[i].System) + " user=" + Sha(transport.Seen[i].User)
                    + " maxout=" + transport.Seen[i].MaxOutputTokens);
            foreach (string file in Directory.GetFiles(dir).Where(f => f.EndsWith(".jsonl") || f.EndsWith(".ndjson")
                || f.EndsWith("-bootstrap.json")).OrderBy(f => Path.GetExtension(f)))
                foreach (string line in File.ReadAllLines(file))
                    output.AppendLine(Path.GetExtension(file) + " " + Normalise(line));
        }
        finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
    }

    private static int Main(string[] args)
    {
        var output = new StringBuilder();
        LlmConfig rich = LlmConfig.RichDeliberation();
        rich.Provider = "fake";
        rich.MaxOutputTokens = 1000;
        rich.MaxActionsPerTurn = 2;
        rich.MaxRequestsPerTurn = 8;
        RunOne("rich-deliberation", rich, true, output);
        var plain = new LlmConfig { Provider = "fake", MaxRequestsPerTurn = 6, MaxActionsPerTurn = 2, MaxTotalRequests = 50,
            MaxOutputTokens = 1000, MaxTurnSeconds = 120 };
        RunOne("plain-default", plain, false, output);
        File.WriteAllText(args[0], output.ToString());
        Console.WriteLine("wrote " + args[0] + " (" + output.Length + " chars)");
        return 0;
    }
}
