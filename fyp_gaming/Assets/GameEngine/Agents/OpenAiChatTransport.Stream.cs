using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LuanShi.Engine
{
    public sealed partial class OpenAiChatTransport
    {
        /// <summary>Wire cap for a streamed reply; the reassembled text is still bounded by MaxResponseBytes.</summary>
        private const int MaxStreamWireBytes = 16 * 1024 * 1024;

        /// <summary>
        /// Reads a server-sent-events reply to its end and returns it as the same single JSON envelope a
        /// non-streaming call would have produced, so ParseSuccess and every record stay unchanged.
        /// A stream that ends without a finish reason (a connection cut mid-reply) is an error, never a
        /// silently shortened answer. The envelope carries "reassembled_from_stream":true.
        /// </summary>
        private static async Task<BodyRead> ReadStreamedBodyAsync(HttpResponseMessage response,
            CancellationToken ct)
        {
            var state = new StreamState();
            using (Stream stream = await response.Content.ReadAsStreamAsync())
            {
                var decoder = Encoding.UTF8.GetDecoder();
                var buffer = new byte[8192];
                var chars = new char[8192];
                var line = new StringBuilder();
                long wire = 0;
                while (!state.Done)
                {
                    int read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
                    if (read <= 0) break;
                    wire += read;
                    if (wire > MaxStreamWireBytes) return new BodyRead { TooLarge = true };
                    int count = decoder.GetChars(buffer, 0, read, chars, 0);
                    for (int i = 0; i < count && !state.Done; i++)
                    {
                        if (chars[i] != '\n') { line.Append(chars[i]); continue; }
                        state.Apply(line.ToString().TrimEnd('\r'));
                        line.Length = 0;
                        if (state.Error != null) return StreamError(state.Error);
                        if (state.Content.Length + state.Reasoning.Length > MaxResponseBytes)
                            return new BodyRead { TooLarge = true };
                    }
                }
                if (!state.Done && line.Length > 0)
                {
                    state.Apply(line.ToString().TrimEnd('\r'));
                    if (state.Error != null) return StreamError(state.Error);
                }
            }

            if (state.Finish == null) return StreamError("stream ended before a finish reason");
            string text = state.ToEnvelope();
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            return new BodyRead { Bytes = bytes, Text = text, ByteCount = bytes.Length };
        }

        private static BodyRead StreamError(string error)
            => new BodyRead { Text = "", Bytes = new byte[0], ByteCount = 0, DecodeError = error };

        /// <summary>Accumulates one streamed reply, one SSE line at a time.</summary>
        private sealed class StreamState
        {
            public readonly StringBuilder Content = new StringBuilder();
            public readonly StringBuilder Reasoning = new StringBuilder();
            public string Id;
            public string Finish;
            public string Error;
            public bool Done;
            private bool _sawUsage;
            private int? _prompt, _completion, _total, _reasoningTokens;

            /// <summary>Applies one line. Comments (keep-alives) and blanks are skipped; [DONE] ends the stream.</summary>
            public void Apply(string line)
            {
                if (line.Length == 0 || line[0] == ':') return;
                if (!line.StartsWith("data:", StringComparison.Ordinal)) return;
                string data = line.Substring(5).Trim();
                if (data.Length == 0) return;
                if (data == "[DONE]") { Done = true; return; }

                if (!StrictJson.TryParseLenientNumbers(data, out JsonNode root, out _)
                    || !(root is JsonObject obj))
                {
                    Error = "malformed stream chunk";
                    return;
                }
                if (Field(obj, "error") != null) { Error = "provider stream error"; return; }
                if (Id == null && Field(obj, "id") is JsonString idText) Id = idText.Value;

                var choices = Field(obj, "choices") as JsonArray;
                if (choices != null && choices.Count > 0 && choices.Items[0] is JsonObject choice)
                {
                    if (Field(choice, "delta") is JsonObject delta)
                    {
                        if (Field(delta, "content") is JsonString piece) Content.Append(piece.Value);
                        JsonNode r = Field(delta, "reasoning_content") ?? Field(delta, "reasoning");
                        if (r is JsonString reasoningPiece) Reasoning.Append(reasoningPiece.Value);
                    }
                    if (Field(choice, "finish_reason") is JsonString fin && fin.Value.Length > 0)
                        Finish = fin.Value;
                }

                if (Field(obj, "usage") is JsonObject usage)
                {
                    _sawUsage = true;
                    _prompt = ReadToken(usage, "prompt_tokens") ?? _prompt;
                    _completion = ReadToken(usage, "completion_tokens") ?? _completion;
                    _total = ReadToken(usage, "total_tokens") ?? _total;
                    if (Field(usage, "completion_tokens_details") is JsonObject details)
                        _reasoningTokens = ReadToken(details, "reasoning_tokens") ?? _reasoningTokens;
                }
            }

            public string ToEnvelope()
            {
                var sb = new StringBuilder(Content.Length + Reasoning.Length + 512);
                sb.Append("{\"id\":").Append(MiniJson.Str(Id ?? ""));
                sb.Append(",\"object\":\"chat.completion\",\"reassembled_from_stream\":true");
                sb.Append(",\"choices\":[{\"index\":0,\"message\":{\"role\":\"assistant\",\"content\":")
                  .Append(MiniJson.Str(Content.ToString()));
                if (Reasoning.Length > 0)
                    sb.Append(",\"reasoning_content\":").Append(MiniJson.Str(Reasoning.ToString()));
                sb.Append("},\"finish_reason\":").Append(MiniJson.Str(Finish)).Append("}]");
                if (_sawUsage)
                {
                    sb.Append(",\"usage\":{");
                    bool first = true;
                    AppendInt(sb, ref first, "prompt_tokens", _prompt);
                    AppendInt(sb, ref first, "completion_tokens", _completion);
                    AppendInt(sb, ref first, "total_tokens", _total);
                    if (_reasoningTokens.HasValue)
                    {
                        if (!first) sb.Append(',');
                        sb.Append("\"completion_tokens_details\":{\"reasoning_tokens\":")
                          .Append(_reasoningTokens.Value.ToString(CultureInfo.InvariantCulture)).Append('}');
                    }
                    sb.Append('}');
                }
                return sb.Append('}').ToString();
            }

            private static void AppendInt(StringBuilder sb, ref bool first, string key, int? value)
            {
                if (!value.HasValue) return;
                if (!first) sb.Append(',');
                first = false;
                sb.Append('"').Append(key).Append("\":").Append(value.Value.ToString(CultureInfo.InvariantCulture));
            }
        }
    }
}
