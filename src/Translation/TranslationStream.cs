using System.Net.ServerSentEvents;
using System.Text;
using System.Text.Json;
using Margin.Contracts;

namespace Margin.Translation;

internal sealed partial class TranslationTextClient
{
    async Task<Dictionary<string, Translated>> ReadStream(HttpContent content, TranslationTask[] batch,
        Action<string, Translated?> progress, Action<string, Translated?>? previewText, CancellationToken token)
    {
        var tasks = batch.ToDictionary(t => t.Id);
        var seen = new HashSet<string>();
        var results = new Dictionary<string, Translated>();
        var parser = new SegmentReader((id, text) =>
        {
            if (tasks.ContainsKey(id) && !seen.Contains(id) && text.Length <= 16384 && !string.IsNullOrWhiteSpace(text))
                previewText?.Invoke(id, new(text, []));
        });
        void Accept(JsonElement segment)
        {
            string? id = RowId(segment);
            if (id is null || !tasks.TryGetValue(id, out var task)) return;
            var value = seen.Add(id) ? ReadSegment(segment, task) : null;
            if (value is null) results.Remove(id); else results[id] = value;
            progress(id, value);
        }
        bool openAI = sessionModel.Provider == ApiProvider.OpenAI;
        var commentary = new HashSet<string>();
        using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        int size = 0;
        await foreach (var item in SseParser.Create(stream).EnumerateAsync(token).ConfigureAwait(false))
        {
            size += item.Data.Length;
            if (size > 2_000_000) throw InvalidReply();
            if (item.Data == "[DONE]") break;
            using var json = JsonDocument.Parse(item.Data);
            var root = json.RootElement;
            if (root.TryGetProperty("error", out _)) throw InvalidReply();
            if (UsesResponses)
            {
                switch (String(root, "type"))
                {
                    case "response.output_item.added":
                        if (root.TryGetProperty("item", out var output) && String(output, "phase") == "commentary" &&
                            String(output, "id") is { } itemId) commentary.Add(itemId);
                        break;
                    case "response.output_text.delta":
                        if (String(root, "item_id") is { } id && commentary.Contains(id)) break;
                        parser.Append(String(root, "delta") ?? throw InvalidReply(), false, Accept);
                        break;
                    case "response.completed":
                        if (!root.TryGetProperty("response", out var response)) throw InvalidReply();
                        // The final message is authoritative, including refusals and duplicate IDs.
                        return ReadSegments(ReadOpenAIResponse(response), batch);
                    case "response.refusal.delta":
                    case "response.refusal.done":
                    case "response.incomplete":
                    case "response.failed":
                    case "error":
                        throw InvalidReply();
                }
                continue;
            }
            string? finish;
            if (openAI)
            {
                if (!ArrayValue(root, "choices", out var choices) || choices.GetArrayLength() == 0) continue;
                var choice = choices[0];
                if (choice.TryGetProperty("delta", out var delta) && String(delta, "content") is { } text)
                    parser.Append(text, false, Accept);
                finish = String(choice, "finish_reason");
            }
            else
            {
                if (!ArrayValue(root, "candidates", out var candidates) || candidates.GetArrayLength() == 0)
                {
                    if (root.TryGetProperty("promptFeedback", out var feedback) && String(feedback, "blockReason") is not null) throw InvalidReply();
                    continue;
                }
                var candidate = candidates[0];
                if (candidate.TryGetProperty("content", out var message) && ArrayValue(message, "parts", out var parts))
                    foreach (var part in parts.EnumerateArray())
                        if (!(part.TryGetProperty("thought", out var thought) && thought.ValueKind == JsonValueKind.True)
                            && String(part, "text") is { } text) parser.Append(text, false, Accept);
                finish = String(candidate, "finishReason");
            }
            if (finish is null) continue;
            if (finish != (openAI ? "stop" : "STOP")) throw InvalidReply();
            parser.Append("", true, Accept);
            return results;
        }
        if (UsesResponses) throw InvalidReply();
        throw new EndOfStreamException("Translation stream closed early.");
    }

    // Keep only the unfinished JSON value between events. Quotes, escapes, nested phrase
    // links and split tokens are parsed by the JSON reader, not by delimiter matching.
    sealed class SegmentReader(Action<string, string> preview)
    {
        JsonReaderState state;
        byte[] remainder = [];
        bool expectArray, inSegments, sawSegments, closed;
        bool previewed;

        void PreviewText(Utf8JsonReader reader)
        {
            if (reader.TokenType == JsonTokenType.StartArray)
            {
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return;
                string compactId = reader.GetString()!;
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return;
                preview(compactId, reader.GetString()!);
                previewed = true;
                return;
            }
            string? id = null, text = null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                bool isId = reader.ValueTextEquals("id");
                bool isText = reader.ValueTextEquals("translation");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) return;
                if (isId) id = reader.GetString();
                if (isText) text = reader.GetString();
                if (id is null || text is null) continue;
                preview(id, text);
                previewed = true;
                return;
            }
        }

        public void Append(string text, bool final, Action<JsonElement> accept)
        {
            byte[] data = new byte[remainder.Length + Encoding.UTF8.GetByteCount(text)];
            remainder.CopyTo(data, 0);
            Encoding.UTF8.GetBytes(text, data.AsSpan(remainder.Length));
            var reader = new Utf8JsonReader(data, final, state);
            while (true)
            {
                var before = reader;
                if (!reader.Read()) break;
                if (inSegments && reader.CurrentDepth == 2 && reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                {
                    var start = reader;
                    if (!JsonDocument.TryParseValue(ref reader, out var item))
                    {
                        if (!previewed) PreviewText(start);
                        reader = before;
                        break;
                    }
                    using (item) accept(item.RootElement);
                    previewed = false;
                }
                else if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1)
                    expectArray = reader.ValueTextEquals("segments");
                else if (reader.CurrentDepth == 1 && reader.TokenType == JsonTokenType.StartArray && expectArray)
                {
                    if (sawSegments) throw new JsonException();
                    inSegments = sawSegments = true;
                    expectArray = false;
                }
                else if (reader.TokenType == JsonTokenType.EndArray && reader.CurrentDepth == 1) inSegments = false;
                else if (reader.TokenType == JsonTokenType.EndObject && reader.CurrentDepth == 0) closed = true;
            }
            remainder = data[(int)reader.BytesConsumed..];
            state = reader.CurrentState;
            if (final && (!closed || !sawSegments || remainder.Length != 0)) throw new JsonException();
        }
    }
}
