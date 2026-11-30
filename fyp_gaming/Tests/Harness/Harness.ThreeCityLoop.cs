using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LuanShi.Engine;

// THINK -> ACT -> CLOSE on the three-city scenario, over the real streaming transport:
// scenario identity, scoring rule, prompt-version suffixes, seat feedback, recording and replay.
internal static partial class Harness
{
    private static void RunThreeCityLoop()
    {
        Section("[THREE-LOOP] three-cities-v1 + reflection loop + streaming");
        if (!LlmHttpProbe(out string why))
        {
            Console.WriteLine("  SKIP  System.Net.HttpListener unavailable: " + why);
            return;
        }

        // Fog probe on the real scenario: a Shu army walks into Wei sight and out again.
        var fogEngine = new GameEngine(5151, "three-loop-fog", BalanceProfile.Standard);
        fogEngine.State.Map = DemoMapWithAllNeighborArrays();
        CompactScenario.ThreeCities.Apply(fogEngine);
        fogEngine.BeginSeason();
        ArmyState scout = fogEngine.State.FindArmy("army-shu-1");
        scout.X = 9; scout.Z = 8;
        Observation near = fogEngine.Observe("seat-0");
        scout.X = 18; scout.Z = 8;
        Observation far = fogEngine.Observe("seat-0");
        LoopDiffResult fog = LoopObservationDiff.Render(near, far, "end_turn", true, null);
        Check(near.FindArmy("army-shu-1") != null && far.FindArmy("army-shu-1") == null
              && fogEngine.State.FindArmy("army-shu-1") != null
              && fog.Text.Contains("army-shu-1") && fog.Text.Contains("no longer visible")
              && !fog.Text.ToLowerInvariant().Contains("destroy") && !fog.Text.ToLowerInvariant().Contains("defeat"),
            "three-city FOG PROBE: an army leaving Wei sight is only 'no longer visible', and still exists");

        string dir = LlmTempDir("three-loop");
        ScriptedStream stub = null;
        try
        {
            stub = new ScriptedStream();
            var engine = new GameEngine(12345, "three-loop", BalanceProfile.Standard);
            engine.State.Map = DemoMapWithAllNeighborArrays();
            CompactScenario.ThreeCities.Apply(engine);
            engine.BeginSeason();
            // The same keys as the live three-city config, plus the loop flag; only the endpoint is the stub.
            string cfgPath = Path.Combine(dir, "llm.test.json");
            File.WriteAllText(cfgPath, "{\"provider\":\"deepseek\",\"base_url\":\"" + stub.BaseUrl + "\",\"model\":\"deepseek-flash\","
                + "\"api_key\":\"" + LlmFakeKey + "\",\"json_mode\":true,\"reasoning_effort\":\"low\",\"max_output_tokens\":16000,"
                + "\"retry_empty_length_once_per_turn\":true,\"request_timeout_ms\":240000,\"max_total_requests\":60,"
                + "\"max_requests_per_turn\":8,\"max_actions_per_turn\":5,\"max_invalid_per_turn\":3,\"max_turn_seconds\":900,"
                + "\"max_session_seconds\":10800,\"enable_personas\":false,\"enable_attack\":true,\"enable_research\":true,"
                + "\"enable_garrison_conversion\":true,\"enable_action_reference\":true,\"enable_unit_types\":true,"
                + "\"enable_diplomacy\":true,\"require_visible_march_routes\":true,\"spatial_level\":\"rich\","
                + "\"spatial_provider_char_limit\":80000,\"enable_deliberation\":true,\"experiment_profile\":\"rich-deliberation-v1\","
                + "\"max_inquiries_per_turn\":4,\"max_inquiries_per_session\":60,\"max_accepted_actions_per_session\":300,"
                + "\"max_retained_inquiry_results\":4,\"max_prompt_chars\":80000,\"max_session_input_tokens\":8000000,"
                + "\"max_session_output_tokens\":4800000,\"max_unknown_transport_requests\":3,\"stream_response\":true,"
                + "\"enable_reflection_loop\":true}");
            LlmConfig cfg = LlmConfig.LoadFromFile(cfgPath);
            Check(cfg.StreamResponse && cfg.EnableReflectionLoop && cfg.ReflectionLoopActive
                  && cfg.ReflectionLoopStartupErrors().Count == 0,
                "the live three-city settings plus the loop flag load and pass the loop startup assertion");
            var transport = new OpenAiChatTransport(cfg);
            var recorder = new LlmRunRecorder(dir);
            var runner = new LlmTurnRunner(transport, cfg, recorder);
            var spectator = new SpectatorSession(engine, runner, 2, 12345, recorder);
            recorder.WriteReplayBootstrap(engine, 12345, cfg, "three-loop-check", "spectator", 2);
            spectator.Start();
            for (int n = 0; spectator.State == SpectatorState.Running && n < 60000; n++)
            { spectator.Tick(); Thread.Sleep(1); }
            string summaryPath = SpectatorSummary.Write(dir, spectator, cfg, transport, runner);
            string summary = File.ReadAllText(summaryPath);
            string records = LoopReadAll(dir);
            string bootstrap = File.ReadAllText(Directory.GetFiles(dir, "*bootstrap.json").First());
            List<string> bodies;
            lock (stub.Bodies) bodies = stub.Bodies.ToList();

            var stages = bodies.Select(b => b.Contains("TURN STAGE: THINK") ? "think"
                : b.Contains("TURN STAGE: CLOSE") ? "close" : b.Contains("TURN STAGE: ACT") ? "act" : "off").ToList();
            Check(spectator.State == SpectatorState.Completed && bodies.Count == 14
                  && string.Join(",", stages) == "think,act,act,close,think,act,close,think,act,act,close,think,act,close"
                  && bodies.All(b => b.Contains("\"stream\":true")),
                "over the streaming transport both seats run THINK, ACT, CLOSE for two seasons (14 streamed requests)");

            string version = Regex.Match(records, "\"prompt_version\":\"([^\"]+)\"").Groups[1].Value;
            Check(version.Contains(PromptBuilder.FourFrontiersVersionSuffix) && version.EndsWith("+loop-1")
                  && version.IndexOf(PromptBuilder.FourFrontiersVersionSuffix, StringComparison.Ordinal)
                     < version.IndexOf("+loop-1", StringComparison.Ordinal)
                  && summary.Contains(version) && runner.LastPromptVersion == version,
                "prompt-version suffixes combine: scenario scoring suffix first, then +loop-1; summary and runner agree");
            string rule = "\"scoring_rule_version\":\"" + FourFrontiersScoreRules.CitiesPrestigePopulationGoldV2 + "\"";
            Check(summary.Contains("three-cities-v1") && bootstrap.Contains("three-cities-v1")
                  && bootstrap.Contains("\"reflection_loop\":true") && bootstrap.Contains(rule) && summary.Contains(rule),
                "scenario identity, scoring rule version and loop flag are in the bootstrap and the summary");
            Check(bodies.All(b => b.Contains("FOUR FRONTIERS VICTORY RULE") && b.Contains("REFLECTION LOOP")),
                "every request carries the scoring rule and the loop addendum");

            bool resultSeen = bodies.Any(b => b.Contains("LAST ACTION RESULT"));
            bool noLeak = bodies.All(b =>
            {
                string seat = Regex.Match(b, "seat_id\\\\\":\\\\\"(seat-\\d)").Groups[1].Value;
                string other = seat == "seat-0" ? "seat-1" : "seat-0";
                return seat == "" || !b.Contains("N-" + other + "-");
            });
            Check(resultSeen && noLeak,
                "seat-filtered feedback: the account follows an order, and no seat sees the other seat note");

            var opened = ReplayCatalog.Open(runner.RunId, new[] { dir }, DemoMapWithAllNeighborArrays());
            if (opened.Ok) opened.Session.RunToCompletion();
            Check(opened.Ok && opened.Session.IsCompleted && !opened.Session.HasDivergence
                  && opened.Session.ObservationHashesMatched == 14 && opened.Session.ActionOutcomeMismatches == 0
                  && records.Contains("reassembled_from_stream"),
                "streamed recording replays offline: 14/14 observations match, no outcome mismatch, stream flag recorded");
        }
        finally { if (stub != null) stub.Dispose(); LlmDelete(dir); }
    }

    // Serves each POST as an SSE stream whose content depends on the stage named in the prompt.
    private sealed class ScriptedStream : IDisposable
    {
        private readonly HttpListener _listener = new HttpListener();
        private readonly Task _serve;
        private volatile bool _stop;
        public readonly List<string> Bodies = new List<string>();
        public string BaseUrl { get; }

        public ScriptedStream()
        {
            BaseUrl = "http://127.0.0.1:" + LlmFreePort();
            _listener.Prefixes.Add(BaseUrl + "/");
            _listener.Start();
            _serve = Task.Run(ServeLoop);
        }

        private async Task ServeLoop()
        {
            while (!_stop)
            {
                try
                {
                    HttpListenerContext ctx = await _listener.GetContextAsync();
                    string body;
                    using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) body = await reader.ReadToEndAsync();
                    string seat = Regex.Match(body, "seat_id\\\\\":\\\\\"(seat-\\d)").Groups[1].Value;
                    string season = Regex.Match(body, "\\\\\"season\\\\\":(\\d+)").Groups[1].Value;
                    lock (Bodies) Bodies.Add(body);
                    string content;
                    if (body.Contains("TURN STAGE: THINK")) content = "{\"note\":\"TN-" + seat + "-" + season + "\"}";
                    else if (body.Contains("TURN STAGE: CLOSE")) content = "{\"note\":\"CN-" + seat + "-" + season + "\"}";
                    else content = seat == "seat-0" && !body.Contains("LAST ACTION RESULT")
                        ? "{\"type\":\"train\",\"target_id\":\"city-wei\"}" : "{\"type\":\"end_turn\"}";
                    string sse = "data: {\"id\":\"c1\",\"choices\":[{\"delta\":{\"reasoning_content\":\"hm\"},\"finish_reason\":null}]}\n\n"
                        + "data: {\"id\":\"c1\",\"choices\":[{\"delta\":{\"content\":" + MiniJson.Str(content) + "},\"finish_reason\":\"stop\"}]}\n\n"
                        + "data: {\"id\":\"c1\",\"choices\":[],\"usage\":{\"prompt_tokens\":100,\"completion_tokens\":20,\"total_tokens\":120}}\n\n"
                        + "data: [DONE]\n\n";
                    byte[] payload = Encoding.UTF8.GetBytes(sse);
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "text/event-stream";
                    ctx.Response.SendChunked = true;
                    await ctx.Response.OutputStream.WriteAsync(payload, 0, payload.Length);
                    ctx.Response.Close();
                }
                catch (Exception) { if (_stop) return; }
            }
        }

        public void Dispose()
        {
            _stop = true;
            try { _listener.Stop(); } catch (Exception) { }
            try { _listener.Close(); } catch (Exception) { }
            try { _serve.Wait(1000); } catch (Exception) { }
        }
    }
}
