using System;
using System.IO;
using System.Threading;
using LuanShi.Engine;

internal static partial class Harness
{
    private const string EffortOkBody =
        "{\"id\":\"chatcmpl-effort\",\"choices\":[{\"message\":{\"role\":\"assistant\","
        + "\"content\":\"{\\\"type\\\":\\\"end_turn\\\"}\"}}]}";

    private static void RunLlmReasoningEffort()
    {
        Section("LLM reasoning effort: provider-scoped, opt-in, recorded [PR7-S1]");
        if (!LlmHttpProbe(out string why))
        {
            Console.WriteLine("  SKIP  System.Net.HttpListener unavailable: " + why);
            return;
        }

        // Unset: the request is byte-identical to the historical shape.
        LlmHttpCapture unset = EffortSend(null, null, out LlmResponse unsetResponse, out _);
        Check(unset != null && unsetResponse.Ok && !unset.Body.Contains("reasoning_effort")
              && unset.Body.EndsWith("\"max_tokens\":123,\"stream\":false,\"response_format\":{\"type\":\"json_object\"}}",
                  StringComparison.Ordinal),
            "unset effort: request body carries no reasoning_effort and keeps its historical tail");
        Check(unset != null && !unset.HeaderNames.ToLowerInvariant().Contains("opencode"),
            "no OpenCode-specific header is ever sent");

        foreach (string effort in new[] { "none", "low", "high", "max" })
        {
            LlmHttpCapture sent = EffortSend(null, effort, out LlmResponse r, out _);
            Check(sent != null && r.Ok
                  && sent.Body.Contains("\"max_tokens\":123,\"reasoning_effort\":\"" + effort + "\",\"stream\":false"),
                "deepseek + " + effort + ": the field is sent once, after max_tokens");
            Check(sent != null && !sent.HeaderNames.ToLowerInvariant().Contains("opencode"),
                "deepseek + " + effort + ": no cross-provider header");
        }

        // Values DeepSeek would silently remap, unknown values and other providers are refused up front.
        foreach (string bad in new[] { "medium", "xhigh", "minimal", "ultra", "turbo" })
        {
            EffortSend(null, bad, out LlmResponse r, out int count);
            Check(!r.Ok && r.Error == LlmErrorKind.Malformed && count == 0
                  && r.ErrorDetail.Contains("reasoning_effort_invalid_value") && !r.ErrorDetail.Contains(bad),
                "value " + bad + " is refused explicitly: nothing sent, not substituted, not echoed");
        }
        EffortSend("opencode", "high", out LlmResponse unsupported, out int unsupportedCount);
        Check(!unsupported.Ok && unsupportedCount == 0
              && unsupported.ErrorDetail.Contains("reasoning_effort_unsupported_provider"),
            "a non-DeepSeek provider with effort set is refused (no documented support), nothing sent");
        LlmHttpCapture other = EffortSend("opencode", null, out LlmResponse otherResponse, out _);
        Check(other != null && otherResponse.Ok && !other.Body.Contains("reasoning_effort")
              && !other.HeaderNames.ToLowerInvariant().Contains("opencode"),
            "a non-DeepSeek provider without effort behaves exactly as before");

        string dir = LlmTempDir("effort");
        try
        {
            string path = Path.Combine(dir, "llm.local.json");
            using (new LlmEnvScope(LlmFakeKey, null, null))
            {
                File.WriteAllText(path, "{\"reasoning_effort\":3}");
                Check(LlmConfig.LoadFromFile(path).ReasoningEffortError == "reasoning_effort_invalid_value",
                    "a non-string reasoning_effort in the file is an explicit error, not dropped");
                File.WriteAllText(path, "{\"reasoning_effort\":\"\"}");
                Check(LlmConfig.LoadFromFile(path).ReasoningEffortError == null
                      && LlmConfig.LoadFromFile(path).EffectiveReasoningEffort == "",
                    "an empty value means unset");
                File.WriteAllText(path, "{\"reasoning_effort\":\" Max \"}");
                var cfg = LlmConfig.LoadFromFile(path);
                Check(cfg.ReasoningEffort == "max" && cfg.Redacted().Contains("reasoning_effort=max")
                      && !cfg.Redacted().Contains(LlmFakeKey),
                    "the effective setting is in the redacted config text, without the key");
                Check(!LlmConfig.LoadFromFile(null).Redacted().Contains("reasoning_effort"),
                    "an unset config keeps its historical redacted text");
            }

            // Real runner + real transport + fake HTTP: a valid action is accepted, absent usage stays null.
            foreach (string effort in new[] { null, "low" })
            {
                string label = effort ?? "unset";
                string runDir = Path.Combine(dir, label);
                Directory.CreateDirectory(runDir);
                using (var stub = new LlmHttpStub(200, EffortOkBody, 0))
                using (new LlmEnvScope(LlmFakeKey, "http-model", stub.BaseUrl))
                {
                    var config = LlmConfig.LoadFromFile(null);
                    config.MaxOutputTokens = 123;
                    if (effort != null) config.ReasoningEffort = effort;
                    var runner = new LlmTurnRunner(new OpenAiChatTransport(config), config, new LlmRunRecorder(runDir));
                    var host = new LlmHarnessHost(LlmEngine(), "seat-a");
                    runner.Begin(host, host.Token, "seat-a", 11);
                    for (int i = 0; i < 400 && (runner.State == RunnerState.Requesting
                                             || runner.State == RunnerState.Executing); i++)
                    {
                        runner.Tick();
                        Thread.Sleep(10);
                    }
                    stub.WaitServed(2000);
                    string line = File.ReadAllLines(Directory.GetFiles(runDir, "*.jsonl")[0])[0];
                    bool parsed = StrictJson.TryParse(line, out JsonNode node, out _);
                    var obj = node as JsonObject;
                    string exchange = File.ReadAllText(Directory.GetFiles(runDir, "*exchanges*")[0]);
                    Check(parsed && LlmNode(obj, "parse_ok") is JsonBool ok && ok.Value && host.EndTurnCalls == 1,
                        "runner + transport (" + label + "): the model's valid end_turn is accepted as before");
                    Check(parsed && LlmNode(obj, "input_tokens") is JsonNull
                          && LlmNode(obj, "output_tokens") is JsonNull
                          && LlmNode(obj, "reasoning_tokens") is JsonNull,
                        "runner + transport (" + label + "): missing provider usage stays null, never zero");
                    Check(parsed && LlmStr(obj, "provider") == "deepseek" && LlmStr(obj, "model") == "http-model",
                        "runner + transport (" + label + "): provider and model are recorded");
                    if (effort == null)
                        Check(!line.Contains("reasoning_effort") && !exchange.Contains("reasoning_effort"),
                            "unset: neither the run record nor the exchange evidence mentions effort");
                    else
                        Check(LlmStr(obj, "reasoning_effort") == "low"
                              && exchange.Contains("\"reasoning_effort\":\"low\"")
                              && !line.Contains(LlmFakeKey) && !exchange.Contains(LlmFakeKey),
                            "set: the effective effort is recorded in both evidence files; the key is not");
                }
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static LlmHttpCapture EffortSend(string provider, string effort,
        out LlmResponse response, out int requestCount)
    {
        var stub = new LlmHttpStub(200, EffortOkBody, 0);
        try
        {
            using (new LlmEnvScope(LlmFakeKey, "http-model", stub.BaseUrl))
            {
                var config = LlmConfig.LoadFromFile(null);
                config.MaxOutputTokens = 123;
                if (provider != null) config.Provider = provider;
                if (effort != null) config.ReasoningEffort = effort;
                response = new OpenAiChatTransport(config)
                    .SendAsync(new LlmRequest("SYSTEM-CONTENT", "USER-CONTENT", 123, 5000), CancellationToken.None)
                    .GetAwaiter().GetResult();
                stub.WaitServed(response.Ok ? 4000 : 150);
                requestCount = stub.RequestCount;
                return stub.Captured;
            }
        }
        finally { stub.Dispose(); }
    }
}
