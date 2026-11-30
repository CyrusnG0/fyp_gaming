using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LuanShi.Engine;

// Opt-in streamed provider replies (stream_response): request shape, reassembly, failure handling.
internal static partial class Harness
{
    private static void RunLlmStream()
    {
        Section("LLM transport: opt-in streamed reply (stream_response)");
        if (!LlmHttpProbe(out string why))
        {
            Console.WriteLine("  SKIP  System.Net.HttpListener unavailable: " + why);
            return;
        }

        const string answer = "{\"type\":\"reclaim\",\"target_id\":\"city-a\"}";
        string reasoning = new string('思', 40) + "think";
        string stream = StreamPiece("{\"id\":\"chatcmpl-s1\",\"choices\":[{\"delta\":{\"reasoning_content\":"
                + MiniJson.Str(reasoning) + "},\"finish_reason\":null}]}")
            + ": keep-alive\n\n"
            + StreamPiece("{\"id\":\"chatcmpl-s1\",\"choices\":[{\"delta\":{\"content\":"
                + MiniJson.Str(answer.Substring(0, 10)) + "},\"finish_reason\":null}]}")
            + StreamPiece("{\"id\":\"chatcmpl-s1\",\"choices\":[{\"delta\":{\"content\":"
                + MiniJson.Str(answer.Substring(10)) + "},\"finish_reason\":\"stop\"}]}")
            + StreamPiece("{\"id\":\"chatcmpl-s1\",\"choices\":[],\"usage\":{\"prompt_tokens\":123,"
                + "\"completion_tokens\":456,\"total_tokens\":579,"
                + "\"completion_tokens_details\":{\"reasoning_tokens\":321}}}")
            + "data: [DONE]\n\n";

        StreamStub ok = null;
        try
        {
            ok = new StreamStub(stream);
            LlmResponse r = StreamSend(ok, true);
            Check(r != null && r.Ok && r.Text == answer && r.InputTokens == 123 && r.OutputTokens == 456
                  && r.ReasoningTokens == 321 && r.FinishReason == "stop" && r.ProviderRequestId == "chatcmpl-s1",
                "[STREAM] a streamed reply is reassembled with its content, usage, reasoning count and id");
            Check(r != null && r.ReasoningContentChars == reasoning.Length,
                "[STREAM] streamed reasoning text is counted, not parsed as the answer");
            Check(ok.Body != null && ok.Body.Contains("\"stream\":true")
                  && ok.Body.Contains("\"include_usage\":true"),
                "[STREAM] the request asks for a stream with usage included");
            Check(ok.AcceptEncoding == null || ok.AcceptEncoding.IndexOf("gzip", StringComparison.OrdinalIgnoreCase) < 0,
                "[STREAM] a streamed request is not sent with gzip");
        }
        finally { if (ok != null) ok.Dispose(); }

        StreamStub off = null;
        try
        {
            off = new StreamStub(stream);
            StreamSend(off, false);
            Check(off.Body != null && off.Body.Contains("\"stream\":false") && !off.Body.Contains("stream_options"),
                "[STREAM] with the flag off the request is unchanged (stream:false, no stream_options)");
        }
        finally { if (off != null) off.Dispose(); }

        StreamStub cut = null;
        try
        {
            cut = new StreamStub(StreamPiece("{\"id\":\"c\",\"choices\":[{\"delta\":{\"content\":\"abc\"},\"finish_reason\":null}]}"));
            LlmResponse r = StreamSend(cut, true);
            Check(r != null && !r.Ok && r.Error == LlmErrorKind.Malformed,
                "[STREAM] a stream that ends without a finish reason fails and is never read as a short answer");
        }
        finally { if (cut != null) cut.Dispose(); }

        StreamStub bad = null;
        try
        {
            bad = new StreamStub("data: {not json}\n\n");
            LlmResponse r = StreamSend(bad, true);
            Check(r != null && !r.Ok && r.Error == LlmErrorKind.Malformed,
                "[STREAM] a malformed chunk fails closed");
        }
        finally { if (bad != null) bad.Dispose(); }

        var config = LlmKeyedConfig();
        Check(!config.StreamResponse && !config.Redacted().Contains("stream_response"),
            "[STREAM] the flag is off by default and absent from the redacted config");
        config.StreamResponse = true;
        Check(config.Redacted().Contains("stream_response=true"),
            "[STREAM] the flag is shown in the redacted config when on");
    }

    private static string StreamPiece(string json) => "data: " + json + "\n\n";

    private static LlmResponse StreamSend(StreamStub stub, bool stream)
    {
        var config = LlmKeyedConfig();
        config.BaseUrl = stub.BaseUrl;
        config.StreamResponse = stream;
        var transport = new OpenAiChatTransport(config);
        LlmResponse response = transport.SendAsync(new LlmRequest("SYSTEM", "USER", 123, 5000),
            CancellationToken.None).GetAwaiter().GetResult();
        stub.WaitServed(5000);
        return response;
    }

    private sealed class StreamStub : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly byte[] _payload;
        private readonly Task _serve;

        public string BaseUrl { get; }
        public string Body { get; private set; }
        public string AcceptEncoding { get; private set; }

        public StreamStub(string sse)
        {
            _payload = Encoding.UTF8.GetBytes(sse);
            int port = LlmFreePort();
            BaseUrl = "http://127.0.0.1:" + port;
            _listener = new HttpListener();
            _listener.Prefixes.Add(BaseUrl + "/");
            _listener.Start();
            _serve = Task.Run(HandleAsync);
        }

        private async Task HandleAsync()
        {
            try
            {
                HttpListenerContext context = await _listener.GetContextAsync();
                using (var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8))
                    Body = await reader.ReadToEndAsync();
                AcceptEncoding = context.Request.Headers["Accept-Encoding"];
                HttpListenerResponse response = context.Response;
                response.StatusCode = 200;
                response.ContentType = "text/event-stream";
                response.SendChunked = true;
                // Tiny writes so chunk boundaries fall inside multi-byte characters and inside lines.
                for (int offset = 0; offset < _payload.Length; offset += 5)
                {
                    await response.OutputStream.WriteAsync(_payload, offset, Math.Min(5, _payload.Length - offset));
                    await response.OutputStream.FlushAsync();
                }
                response.Close();
            }
            catch (Exception) { }
        }

        public void WaitServed(int milliseconds)
        {
            try { _serve.Wait(milliseconds); } catch (Exception) { }
        }

        public void Dispose()
        {
            try { _listener.Stop(); } catch (Exception) { }
            try { _listener.Close(); } catch (Exception) { }
            WaitServed(1000);
        }
    }
}
