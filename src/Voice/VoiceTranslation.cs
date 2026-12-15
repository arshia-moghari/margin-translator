using System.Net.WebSockets;
using System.Text.Json;

namespace Margin.Voice;

public enum CaptionChange { Listening, Append, Partial, Final }
public sealed record CaptionUpdate(CaptionChange Change, string Text = "");
public sealed record VoiceOptions(string Target);

public static class VoiceTranslation
{
    public static async Task RunAsync(VoiceOptions options, string key, IAsyncEnumerable<byte[]> audio,
        Action<CaptionUpdate> update, CancellationToken token)
    {
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", "Bearer " + key);
        using var setup = CancellationTokenSource.CreateLinkedTokenSource(token);
        setup.CancelAfter(TimeSpan.FromSeconds(20));
        await socket.ConnectAsync(new("wss://api.openai.com/v1/realtime/translations?model=gpt-realtime-translate"), setup.Token).ConfigureAwait(false);
        async Task Send(object value, CancellationToken ct) => await socket.SendAsync(
            JsonSerializer.SerializeToUtf8Bytes(value).AsMemory(), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
        await Send(new { type = "session.update", session = new { audio = new { output = new { language = options.Target } } } }, setup.Token);
        var buffer = new byte[32768];
        async Task<JsonDocument> Read(CancellationToken ct)
        {
            using var message = new MemoryStream();
            ValueWebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close) throw new IOException("The caption service closed the connection.");
                if (message.Length + result.Count > 4_000_000) throw new IOException("Unexpected caption service response.");
                message.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);
            var json = JsonDocument.Parse(message.ToArray());
            if (json.RootElement.GetProperty("type").GetString() is "error" or "session.error")
            {
                string? code = null;
                if (json.RootElement.TryGetProperty("error", out var error) && error.TryGetProperty("code", out var field))
                    code = field.GetString();
                json.Dispose();
                throw new InvalidOperationException($"OpenAI rejected this caption session ({code ?? "service error"}). Check key, model access and quota.");
            }
            return json;
        }
        while (true)
        {
            using var reply = await Read(setup.Token);
            if (reply.RootElement.GetProperty("type").GetString() == "session.updated") break;
        }
        update(new(CaptionChange.Listening));
        using var run = CancellationTokenSource.CreateLinkedTokenSource(token);
        async Task Upload()
        {
            // Group short WASAPI packets into about 50 ms per WebSocket message.
            using var chunk = new MemoryStream(4800);
            await foreach (var packet in audio.WithCancellation(run.Token).ConfigureAwait(false))
            {
                chunk.Write(packet);
                if (chunk.Length < 2400) continue;
                await Send(new { type = "session.input_audio_buffer.append", audio = Convert.ToBase64String(chunk.GetBuffer(), 0, (int)chunk.Length) }, run.Token);
                chunk.SetLength(0);
            }
        }
        async Task Receive()
        {
            while (true)
            {
                using var msg = await Read(run.Token);
                var root = msg.RootElement;
                if (root.GetProperty("type").GetString() == "session.output_transcript.delta")
                    update(new(CaptionChange.Append, root.GetProperty("delta").GetString() ?? ""));
            }
        }
        var upload = Upload();
        var receive = Receive();
        var first = await Task.WhenAny(upload, receive);
        run.Cancel();
        socket.Abort();
        try { await Task.WhenAll(upload, receive); } catch { await first; }
    }
}
