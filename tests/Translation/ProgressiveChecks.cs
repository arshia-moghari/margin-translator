using System.Net;
using System.Text;
using System.Text.Json;
using Margin.Contracts;
using Margin.Translation;

static class ProgressiveChecks
{
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(6);

    public static async Task Run()
    {
        foreach (var model in new[] { TranslationModel.FlashLite, TranslationModel.Ranked.Single(m => m.Id == "gpt-5.5"), TranslationModel.Terra })
        {
            using var app = new Harness(model: model);
            app.Stable("Första.", "Andra.");
            var call = await app.Next();
            string Row(int i, string text, params object[] links) => JsonSerializer.Serialize(Call.Row(call.Items[i], text, links));
            string Event(string text, string? finish = null)
            {
                object packet = model.UsesResponses ? new { type = "response.output_text.delta", item_id = "answer", delta = text }
                    : model.Provider == ApiProvider.Gemini
                    ? new { candidates = new[] { new { finishReason = finish, content = new { parts = new[] { new { text } } } } } }
                    : new { choices = new[] { new { finish_reason = finish, delta = new { content = text } } } };
                return "data: " + JsonSerializer.Serialize(packet) + "\n\n";
            }
            string row = Row(0, "One {complete} sentence.", Call.Link(0, 1, "Första.", "One"));
            int split = row.IndexOf("\"links\"", StringComparison.Ordinal);
            string prefix = "{\"segments\":[" + row;
            string tail = "," + Row(1, "The next sentence.") + "]}";
            string first = Event("{\"segments\":[" + row[..12]) + Event(row[12..split]);
            string last = Event(row[split..] + tail, model.Provider == ApiProvider.Gemini ? "STOP" : "stop");
            if (model.UsesResponses) last += "data: " + JsonSerializer.Serialize(new { type = "response.completed",
                response = Call.ResponsesEnvelope(prefix + tail) }) + "\n\n";
            using var stream = new PausedStream(first, last);
            var content = new StreamContent(stream);
            content.Headers.ContentType = new("text/event-stream");
            call.Completion.SetResult(new(HttpStatusCode.OK) { Content = content });
            var partial = await app.View(v => v.Segments.Count == 2 && v.Segments[0].Translation == "One {complete} sentence.");
            Replay.Check(partial.Segments[0].Links.Count == 0 && partial.Segments[1].Translation == "",
                "render first complete translation string before phrase links or the second row arrive");
            stream.Release.TrySetResult();
            await app.View(v => v.Status == "" && v.Segments[0].Links.Count == 1 && v.Segments[1].Translation == "The next sentence.");
            app.Stable("Andra.");
            Replay.Check(app.Latest.Segments[0].Translation == "The next sentence." && app.Wire.Count == 1, "streamed rows survive scroll");
        }
        await RejectInvalidResponses();
        await CompactRows();
        foreach (var model in new[] { TranslationModel.Azure, TranslationModel.DeepL })
        {
            using var handler = new DedicatedWire(model);
            using var http = new HttpClient(handler);
            using var live = new LiveTranslation(http, "fixture:fx", "sv-SE", "en", TimeProvider.System, model, "westeurope");
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var partial = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            live.Changed += view =>
            {
                int count = view.Segments.Count(s => s.Translation.Length > 0);
                if (count == 2) partial.TrySetResult();
                if (count == 3 && view.Status == "") done.TrySetResult();
            };
            live.Error += error => done.TrySetException(new Exception(error));
            var frame = new ScreenFrame(new[] {"Första.", "Andra.", "Tredje."}.Select((t,i) =>
                new SourceLine(t, [new(t, new(5,i*30,50,18))])).ToArray());
            live.Submit(frame); live.Submit(frame);
            await partial.Task.WaitAsync(Limit);
            handler.Release.TrySetResult();
            await done.Task.WaitAsync(Limit);
            Replay.Check(handler.Calls == 2, "dedicated translator advances in small batches");
        }
        Console.WriteLine("PASS incremental Gemini and OpenAI SSE, Azure and DeepL request contracts and incremental rendering.");
    }

    static async Task CompactRows()
    {
        using var app = new Harness(model: TranslationModel.Terra);
        app.Settled("Min faster sjunger.", "Hej Sami.");
        var call = await app.Next();
        var rows = new[] { new[] {call.Items[0].Id, "My paternal aunt sings.", "faster", "paternal aunt"},
            new[] {call.Items[1].Id,"Hello Sami."} };
        string body = JsonSerializer.Serialize(new { segments = rows });
        int cut = body.IndexOf(",\"faster\"",StringComparison.Ordinal);
        Replay.Check(cut > 0,"valid compact test stream");
        string Delta(string s) => "data: " + JsonSerializer.Serialize(new {type="response.output_text.delta",delta=s}) + "\n\n";
        string completion = "data: " + JsonSerializer.Serialize(new { type = "response.completed",
            response = Call.ResponsesEnvelope(body) }) + "\n\n";
        using var stream = new PausedStream(Delta(body[..(cut+1)]), Delta(body[(cut+1)..]) + completion);
        var content = new StreamContent(stream);
        content.Headers.ContentType = new("text/event-stream");
        call.Completion.SetResult(new(HttpStatusCode.OK) { Content = content });
        await app.View(v => v.Segments[0].Translation == rows[0][1] && v.Segments[1].Translation == "");
        stream.Release.TrySetResult();
        var finished = await app.View(v => v.Status == "" && v.Segments.Last().Translation=="Hello Sami.");
        Replay.Check(finished.Segments[0].Links.Single() == new PhraseLink(1,1,3,"paternal aunt".Length),"exact compact phrase indices");
        Replay.Check(finished.Segments[1].Links.Single() == new PhraseLink(1,1,6,4),"unique preserved name without an API alignment");
    }

    static async Task RejectInvalidResponses()
    {
        string[] endings = [
            "data: [DONE]\n\n",
            "data: {\"type\":\"response.incomplete\"}\n\n",
            "data: {\"type\":\"response.refusal.delta\",\"delta\":\"refused\"}\n\n",
            "data: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"refusal\"}]}]}}\n\n"
        ];
        foreach (string ending in endings)
        {
            using var app = new Harness(model: TranslationModel.Terra);
            app.Stable("Första.");
            var call = await app.Next();
            string json = JsonSerializer.Serialize(new { segments = new[] { Call.Row(call.Items[0], "One.") } });
            string first = "data: " + JsonSerializer.Serialize(new { type = "response.output_text.delta", delta = json }) + "\n\n";
            using var stream = new PausedStream(first, ending);
            var content = new StreamContent(stream);
            content.Headers.ContentType = new("text/event-stream");
            call.Completion.SetResult(new(HttpStatusCode.OK) { Content = content });
            await app.View(v => v.Segments[0].Translation == "One.");
            stream.Release.TrySetResult();
            await app.Error();
            Replay.Check(app.Latest.Segments[0].Translation.Length == 0, "discard provisional text after failed or missing Responses completion");
        }
    }

    sealed class PausedStream(string first, string last) : MemoryStream(Encoding.UTF8.GetBytes(first + last))
    {
        readonly int split = Encoding.UTF8.GetByteCount(first);
        public TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            if (Position >= split) await Release.Task.WaitAsync(token);
            else buffer = buffer[..Math.Min(buffer.Length, split - (int)Position)];
            return await base.ReadAsync(buffer, token);
        }
    }

    sealed class DedicatedWire(TranslationModel model) : HttpMessageHandler
    {
        public int Calls;
        public TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            if (++Calls == 2) await Release.Task.WaitAsync(token);
            using var json = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(token));
            var root = json.RootElement;
            string body;
            if (model.Provider == ApiProvider.Azure)
            {
                Replay.Check(req.RequestUri!.Host == "api.cognitive.microsofttranslator.com" && req.RequestUri.Query.Contains("from=sv&to=en")
                    && req.Headers.GetValues("Ocp-Apim-Subscription-Region").Single() == "westeurope"
                    && req.Headers.GetValues("Ocp-Apim-Subscription-Key").Single() == "fixture:fx" && req.Headers.Authorization is null, "Azure routing");
                body = JsonSerializer.Serialize(root.EnumerateArray().Select(e => new { translations = new[] { new { text = "EN " + e.GetProperty("Text").GetString() } } }));
            }
            else
            {
                Replay.Check(req.RequestUri!.Host == "api-free.deepl.com" && req.Headers.Authorization?.Scheme == "DeepL-Auth-Key"
                    && root.GetProperty("context").GetString()!.Contains("Andra.") && root.GetProperty("source_lang").GetString()=="SV"
                    && root.GetProperty("target_lang").GetString()=="EN-US", "DeepL Free routing and context");
                body = JsonSerializer.Serialize(new { translations = root.GetProperty("text").EnumerateArray().Select(e => new { text = "EN "+e.GetString() }) });
            }
            return new(HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }
}
