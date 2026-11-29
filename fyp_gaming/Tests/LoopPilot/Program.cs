using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using LuanShi.Engine;

namespace LuanShi.LoopPilot
{
    /// <summary>
    /// Headless two-seat THINK/ACT/CLOSE pilot. <c>run</c> plays N seasons of four-frontiers-v1 with the
    /// configured provider (needs --allow-live, a key in the environment and finite request caps),
    /// records everything, then replays the recording programmatically. <c>report</c> summarises
    /// recorded runs side by side. Credentials are never printed.
    /// </summary>
    internal static class Program
    {
        private const string Usage =
            "LuanShi loop pilot\n" +
            "  run --config <cfg.json> --out <dir> --seasons <n> --seed <n> --ledger <name> --ledger-file <path> --ledger-allowance <n> --allow-live\n" +
            "      [--balance standard|food-easy] [--label <text>]\n" +
            "  report <run-dir> [<run-dir> ...]\n" +
            "--ledger names the request allowance this run bills to; --ledger-file keeps its running total and\n" +
            "refuses a run whose request cap exceeds what is left of --ledger-allowance.\n";

        private static int Main(string[] args)
        {
            if (args.Length == 0) { Console.WriteLine(Usage); return 2; }
            try
            {
                if (args[0] == "report") return PilotReport.Run(args.Skip(1).ToArray());
                if (args[0] == "run") return Run(args);
                if (args[0] == "validate" && args.Length == 2) return Validate(args[1]);
                if (args[0] == "ledger-selftest") return LedgerSelfTest();
                if (args[0] == "compare-config" && args.Length == 3) return CompareConfig(args[1], args[2]);
            }
            catch (Exception ex)
            {
                // Never print provider bodies, keys or stack traces.
                Console.Error.WriteLine("error: " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
            Console.WriteLine(Usage);
            return 2;
        }

        private static string Opt(string[] args, string name, string fallback = null)
        {
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == name) return args[i + 1];
            return fallback;
        }

        private static int Run(string[] args)
        {
            string configPath = Opt(args, "--config"), outDir = Opt(args, "--out"), ledger = Opt(args, "--ledger");
            int seasons = int.Parse(Opt(args, "--seasons", "0"), CultureInfo.InvariantCulture);
            int seed = int.Parse(Opt(args, "--seed", "0"), CultureInfo.InvariantCulture);
            bool live = Array.IndexOf(args, "--allow-live") >= 0;
            string ledgerFile = Opt(args, "--ledger-file");
            int allowance = int.Parse(Opt(args, "--ledger-allowance", "0"), CultureInfo.InvariantCulture);
            if (configPath == null || outDir == null || string.IsNullOrWhiteSpace(ledger) || seasons < 1 || seed == 0
                || string.IsNullOrWhiteSpace(ledgerFile) || allowance < 1)
            { Console.WriteLine(Usage); return 2; }
            if (!live) { Console.WriteLine("refused: this tool sends real provider requests; pass --allow-live to confirm"); return 2; }

            LlmConfig cfg = LlmConfig.LoadFromFile(configPath);
            if (!cfg.HasApiKey) { Console.WriteLine("refused: no API key in the environment (name only: " + cfg.ApiKeyEnv + ")"); return 2; }
            var problems = new List<string>();
            if (cfg.MaxTotalRequests <= 0) problems.Add("max_total_requests must be a finite positive cap");
            if (cfg.MaxRequestsPerTurn <= 0 || cfg.MaxTurnSeconds <= 0 || cfg.RequestTimeoutMs <= 0) problems.Add("per-turn caps must be set");
            problems.AddRange(cfg.ValidateExperiment());
            problems.AddRange(cfg.ReflectionLoopStartupErrors());
            if (problems.Count > 0) { Console.WriteLine("refused: " + string.Join(", ", problems)); return 2; }

            string ledgerRefusal = RequestLedger.Reserve(ledgerFile, ledger, allowance, cfg.MaxTotalRequests, out string reservationId);
            if (ledgerRefusal != null) { Console.WriteLine("refused: " + ledgerRefusal); return 2; }

            BalanceProfile balance = Opt(args, "--balance", "standard") == "food-easy" ? BalanceProfile.FoodEasy : BalanceProfile.Standard;
            var engine = new GameEngine(seed, "loop-pilot-" + seed, balance);
            engine.State.Map = DemoMap();
            CompactScenario.FourFrontiers.Apply(engine);
            engine.BeginSeason();
            if (cfg.RequireVisibleMarchRoutes) engine.State.RequireVisibleMarchRoutes = true;

            Directory.CreateDirectory(outDir);
            var recorder = new LlmRunRecorder(outDir);
            var transport = new OpenAiChatTransport(cfg);
            var runner = new LlmTurnRunner(transport, cfg, recorder);
            var session = new SpectatorSession(engine, runner, seasons, seed, recorder);
            recorder.WriteReplayBootstrap(engine, seed, cfg, Opt(args, "--label", "loop-pilot"), "spectator", seasons);

            Console.WriteLine("LOOP-PILOT run " + runner.RunId + " bills to ledger '" + ledger + "' (allowance " + allowance
                + "; this run's hard request cap " + cfg.MaxTotalRequests + ")");
            Console.WriteLine("LOOP-PILOT headless engine-harness run (not Unity-verified footage)");
            Console.WriteLine("LOOP-PILOT config: " + cfg.Redacted());
            Console.WriteLine("LOOP-PILOT reflection loop: " + (cfg.ReflectionLoopActive ? "ON (notes are protocol-requested)" : "OFF")
                + "; provider=" + transport.Provider + " model=" + transport.Model + "; seasons=" + seasons + " seed=" + seed);

            session.Start();
            DateTime deadline = DateTime.UtcNow.AddSeconds(Math.Max(300, cfg.MaxSessionSeconds > 0 ? cfg.MaxSessionSeconds + 120 : 3600));
            while (session.State == SpectatorState.Running && DateTime.UtcNow < deadline)
            {
                session.Tick();
                if (session.State == SpectatorState.Running) Thread.Sleep(50);
            }
            if (session.State == SpectatorState.Running) session.Stop();
            SpectatorSummary.Write(outDir, session, cfg, transport, runner);
            Console.WriteLine("LOOP-PILOT ledger '" + ledger + "': " + RequestLedger.Finish(ledgerFile, ledger, reservationId, runner.RunId, runner.TotalRequests, allowance));
            Console.WriteLine("LOOP-PILOT state=" + session.State + " pause_reason=" + (session.PauseReason ?? "") + " seasons_played="
                + session.SeasonsPlayed + " total_requests=" + runner.TotalRequests
                + " input_tokens=" + runner.TotalInputTokens + " output_tokens=" + runner.TotalOutputTokens);

            var opened = ReplayCatalog.Open(runner.RunId, new[] { outDir }, DemoMap());
            if (opened.Ok)
            {
                opened.Session.RunToCompletion();
                Console.WriteLine("LOOP-PILOT replay: completed=" + opened.Session.IsCompleted + " observation_hashes_matched="
                    + opened.Session.ObservationHashesMatched + " mismatches=" + opened.Session.ObservationHashMismatches
                    + " action_outcome_mismatches=" + opened.Session.ActionOutcomeMismatches + " divergence=" + opened.Session.HasDivergence);
            }
            else Console.WriteLine("LOOP-PILOT replay: could not open (" + opened.Status + ": " + opened.Message + ")");
            return PilotReport.Run(new[] { outDir });
        }

        // Offline check of the request-ledger guard (no provider, no key): a 50 + 50 pair fits 100, a third run does not.
        private static int LedgerSelfTest()
        {
            string file = Path.Combine(Path.GetTempPath(), "loop-ledger-selftest-" + Guid.NewGuid().ToString("N") + ".jsonl");
            try
            {
                bool ok = true;
                string r1 = RequestLedger.Reserve(file, "t", 100, 50, out string id1);
                ok &= r1 == null;
                string tooBig = RequestLedger.Reserve(file, "t", 100, 51 + 50, out _);
                ok &= tooBig != null;
                RequestLedger.Finish(file, "t", id1, "run-a", 31, 100);
                string r2 = RequestLedger.Reserve(file, "t", 100, 50, out string id2);
                ok &= r2 == null;
                string r3 = RequestLedger.Reserve(file, "t", 100, 50, out _);
                ok &= r3 != null;
                string other = RequestLedger.Reserve(file, "other-ledger", 100, 50, out _);
                ok &= other == null;
                Console.WriteLine("ledger self-test: " + (ok ? "OK (50 reserved, 31 used, second 50 fits, third refused, other ledger independent)" : "FAILED"));
                return ok ? 0 : 1;
            }
            finally { try { File.Delete(file); } catch (IOException) { } }
        }

        private static int Validate(string path)
        {
            LlmConfig cfg = LlmConfig.LoadFromFile(path);
            var problems = new List<string>();
            problems.AddRange(cfg.ValidateExperiment());
            problems.AddRange(cfg.ReflectionLoopStartupErrors());
            Console.WriteLine("config: " + cfg.Redacted());
            Console.WriteLine("reflection loop: " + (cfg.ReflectionLoopActive ? "ON" : "OFF")
                + "; effective prompt ceiling " + cfg.EffectivePromptCeiling);
            Console.WriteLine(problems.Count == 0 ? "validation: OK" : "validation FAILED: " + string.Join(", ", problems));
            return problems.Count == 0 ? 0 : 1;
        }

        private static int CompareConfig(string a, string b)
        {
            using var da = JsonDocument.Parse(File.ReadAllText(a));
            using var db = JsonDocument.Parse(File.ReadAllText(b));
            var left = da.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetRawText());
            var right = db.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetRawText());
            var same = new List<string>();
            foreach (string key in left.Keys.Union(right.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                left.TryGetValue(key, out string l); right.TryGetValue(key, out string r);
                if (l == r) same.Add(key);
                else Console.WriteLine("DIFFERS  " + key + ": " + (l ?? "(absent)") + "  ->  " + (r ?? "(absent)"));
            }
            Console.WriteLine("IDENTICAL (" + same.Count + "): " + string.Join(", ", same));
            return 0;
        }

        internal static MapData DemoMap()
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "demo-map.json")));
            JsonElement root = doc.RootElement;
            int width = root.GetProperty("width").GetInt32(), height = root.GetProperty("height").GetInt32();
            var map = new MapData
            {
                Width = width, Height = height, Walkable = new bool[width * height],
                Cost = new int[width * height], Neighbors = new int[width * height][],
            };
            for (int i = 0; i < map.Cost.Length; i++) map.Cost[i] = 1;
            foreach (JsonElement node in root.GetProperty("nodes").EnumerateArray())
            {
                int x = node.GetProperty("x").GetInt32(), z = node.GetProperty("z").GetInt32();
                map.Walkable[map.Index(x, z)] = node.GetProperty("walkable").GetBoolean();
                map.Cost[map.Index(x, z)] = node.GetProperty("cost").GetInt32();
            }
            foreach (JsonProperty pair in root.GetProperty("neighbors").EnumerateObject())
            {
                string[] parts = pair.Name.Split(',');
                var list = new List<int>();
                foreach (JsonElement n in pair.Value.EnumerateArray()) list.Add(map.Index(n[0].GetInt32(), n[1].GetInt32()));
                map.Neighbors[map.Index(int.Parse(parts[0]), int.Parse(parts[1]))] = list.ToArray();
            }
            for (int i = 0; i < map.Neighbors.Length; i++)
            {
                if (map.Neighbors[i] == null) map.Neighbors[i] = Array.Empty<int>();
                if (map.Cost[i] < 1) map.Cost[i] = 1;
            }
            return map;
        }
    }
}
