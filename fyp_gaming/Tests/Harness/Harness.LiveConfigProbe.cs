using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using LuanShi.Engine;

internal static partial class Harness
{
    // The proposed live configuration, secret-free. The key itself comes from api_key_env at run time.
    private const string ProposedLiveConfigJson = @"{
  ""provider"": ""deepseek"", ""base_url"": ""https://api.deepseek.com"", ""model"": ""deepseek-flash"",
  ""api_key_env"": ""LUANSHI_LLM_API_KEY"", ""json_mode"": true,
  ""reasoning_effort"": ""low"", ""max_output_tokens"": 16000, ""retry_empty_length_once_per_turn"": true,
  ""request_timeout_ms"": 240000,
  ""max_total_requests"": 300, ""max_requests_per_turn"": 5, ""max_actions_per_turn"": 5, ""max_invalid_per_turn"": 3,
  ""max_turn_seconds"": 900, ""max_session_seconds"": 10800,
  ""enable_personas"": false, ""enable_attack"": true, ""enable_research"": true, ""enable_garrison_conversion"": true,
  ""enable_action_reference"": true, ""enable_unit_types"": true, ""enable_diplomacy"": true,
  ""require_visible_march_routes"": true,
  ""spatial_level"": ""rich"", ""spatial_provider_char_limit"": 80000,
  ""enable_deliberation"": true, ""experiment_profile"": ""rich-deliberation-v1"",
  ""max_inquiries_per_turn"": 4, ""max_inquiries_per_session"": 60, ""max_accepted_actions_per_session"": 300,
  ""max_retained_inquiry_results"": 4, ""max_prompt_chars"": 80000,
  ""max_session_input_tokens"": 8000000, ""max_session_output_tokens"": 4800000,
  ""max_unknown_transport_requests"": 2
}";

    private static void RunLiveConfigProbe()
    {
        Section("[LIVE-CONFIG] proposed 30-season configuration validates and reaches the model as intended");
        string dir = LlmTempDir("live-config");
        try
        {
            string path = Path.Combine(dir, "live.json");
            File.WriteAllText(path, ProposedLiveConfigJson);
            LlmConfig cfg = LlmConfig.LoadFromFile(path);
            Check(cfg.ValidateExperiment().Count == 0 && cfg.ReasoningEffortError == null
                  && cfg.EffectiveReasoningEffort == "low" && cfg.ExperimentActive,
                "the proposed file passes experiment validation and DeepSeek low effort is accepted");
            Check(cfg.EffectivePromptCeiling == 80000 && cfg.MaxTotalRequests == 300
                  && cfg.MaxOutputTokens == 16000 && cfg.RetryEmptyLengthOncePerTurn && cfg.NoteCharsUnlimited,
                "effective prompt ceiling, request total, output cap, retry and unlimited notes are as written");
            Check(cfg.MaxRequestsPerTurn * 60 <= cfg.MaxTotalRequests
                  && cfg.MaxSessionOutputTokens >= cfg.MaxTotalRequests * cfg.MaxOutputTokens,
                "60 turns at the per-turn request cap fit the shared total and the output ceiling cannot bind first");

            var engine = new GameEngine(5151, "live-config-probe", BalanceProfile.Standard);
            engine.State.Map = DemoMapWithAllNeighborArrays();
            CompactScenario.FourFrontiers.Apply(engine);
            engine.BeginSeason();
            var transport = new FakeLlmTransport();
            transport.EnqueueSuccess(NoteReply("PROBE-NOTE: Xuchang is next to Luoyang."), 0, 100, 10);
            transport.EnqueueSuccess("{\"type\":\"train\",\"target_id\":\"city-wei\",\"reason\":\"probe\"}", 0, 100, 10);
            transport.EnqueueSuccess("{\"type\":\"end_turn\"}", 0, 100, 10);
            transport.EnqueueSuccess("{\"type\":\"end_turn\"}", 0, 100, 10);
            var recorder = new LlmRunRecorder(dir);
            var runner = new LlmTurnRunner(transport, cfg, recorder, null, new MemoryLlmStrategicNoteStore());
            var spectator = new SpectatorSession(engine, runner, 1, 5151, recorder);
            spectator.Start();
            for (int i = 0; spectator.State == SpectatorState.Running && i < 10000; i++)
            { spectator.Tick(); Thread.Sleep(1); }
            var requests = transport.Requests;
            Check(spectator.State == SpectatorState.Completed && requests.Count == 4
                  && requests.All(r => r.MaxOutputTokens == 16000 && r.TimeoutMs == 240000),
                "every request carries the 16000 output cap and the 240000 ms timeout");
            string first = requests[0].System + "\n" + requests[0].User;
            Check(first.Contains("FOUR FRONTIERS VICTORY RULE") && first.Contains("Luoyang") && first.Contains("Xuchang"),
                "the first prompt states the actual victory rule and the starting cities");
            string after = requests.Count > 2 ? requests[2].User : "";
            Check(after.Contains("PROBE-NOTE"), "the saved note is carried into the same seat's next request");
            string outDir = Environment.GetEnvironmentVariable("LUANSHI_PROBE_OUT");
            if (!string.IsNullOrEmpty(outDir))
            {
                Directory.CreateDirectory(outDir);
                for (int i = 0; i < requests.Count; i++)
                    File.WriteAllText(Path.Combine(outDir, "request-" + (i + 1) + ".txt"),
                        "=== SYSTEM ===\n" + requests[i].System + "\n=== USER ===\n" + requests[i].User, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(outDir, "config-redacted.txt"), cfg.Redacted());
            }
        }
        finally { LlmDelete(dir); }
    }
}
