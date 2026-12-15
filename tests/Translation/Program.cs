using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Margin.Contracts;
using Margin.Translation;

if (args.Contains("--download-smoke"))
{
    await LocalChecks.DownloadSmoke();
    return;
}
LocalChecks.Progress();
await Replay.ScrollAndHover();
await Replay.CroppedScroll();
await Replay.BottomSentence();
await Replay.PartialsAndJitter();
await Replay.CheckedMappings();
await Replay.RepeatedText();
await Replay.ErrorsAndCancellation();
await Replay.PartlySharedPage();
await Replay.FreeModelFallback();
await Replay.SelectedModels();
await ProgressiveChecks.Run();
await Replay.BusyPageRecovers();
await Replay.BusyRemainderSplits();
await Replay.SlowPageRecovers();
await Replay.Timings();
Console.WriteLine("Translation checks passed.");

record Item(string Id, string Text, string[] Words, string Before, string After);
record Call(string Model, Item[] Items, CancellationToken Token, TaskCompletionSource<HttpResponseMessage> Completion)
{
    public void Reply(params object[] segments)
    {
        var json = JsonSerializer.Serialize(new { segments });
        var payload = Model.StartsWith("gpt-6", StringComparison.Ordinal) ? JsonSerializer.Serialize(ResponsesEnvelope(json)) :
            Model == "gpt-5.5" ? JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = "stop", message = new { content = json } } } }) : JsonSerializer.Serialize(new
        {
            candidates = new[] { new { finishReason = "STOP", content = new { parts = new object[]
                { new { thought = true, text = "synthetic thought" }, new { text = json } } } } }
        });
        Send(HttpStatusCode.OK, payload);
    }

    public void Echo() => Reply(Items.Select(it => Row(it, "T " + it.Text)).ToArray());
    public static object Row(Item it, string target, params object[] links) => new { id = it.Id, translation = target, links };
    public static object Link(int firstWord, int wordCount, string sourceQuote, string targetQuote) =>
        new { firstWord, wordCount, sourceQuote, targetQuote };
    public static object ResponsesEnvelope(string json) => new { status = "completed", output = new object[] {
        new { type = "reasoning", summary = Array.Empty<object>() },
        new { type = "message", phase = "final_answer", content = new[] { new { type = "output_text", text = json } } }
    } };
    public void Send(HttpStatusCode status, string body) => Completion.SetResult(new(status) { Content = new StringContent(body) });
}

sealed class Wire : HttpMessageHandler
{
    public const string FixtureKey = "fixture-only";
    public readonly Channel<Call> Calls = Channel.CreateUnbounded<Call>();
    public int Count;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var uri = request.RequestUri!;
        var body = await request.Content!.ReadAsStringAsync(token);
        using var root = JsonDocument.Parse(body);
        var req = root.RootElement;
        string model, inputText;
        Replay.Check(request.Method == HttpMethod.Post, "POST");
        if (uri.AbsoluteUri is "https://api.openai.com/v1/responses" or "https://api.openai.com/v1/chat/completions")
        {
            model = req.GetProperty("model").GetString()!;
            Replay.Check(request.Headers.Authorization?.ToString() == "Bearer " + FixtureKey &&
                !request.Headers.Contains("x-goog-api-key"), "OpenAI credential isolation");
            bool responses = uri.AbsolutePath == "/v1/responses";
            Replay.Check(responses == (model != "gpt-5.5") && req.GetProperty("stream").GetBoolean(), "selected OpenAI protocol");
            var schema = responses ? req.GetProperty("text").GetProperty("format") : req.GetProperty("response_format").GetProperty("json_schema");
            Replay.Check(schema.GetProperty("strict").GetBoolean() && !schema.GetProperty("schema").GetProperty("additionalProperties").GetBoolean() &&
                !req.GetProperty("store").GetBoolean(), "OpenAI structured response");
            var messages = req.GetProperty(responses ? "input" : "messages");
            Replay.Check(messages[0].GetProperty("role").GetString() == "developer" && messages[1].GetProperty("role").GetString() == "user", "stable instruction prefix");
            if (responses) Replay.Check(req.GetProperty("reasoning").GetProperty("effort").GetString() ==
                (model is "gpt-6-luna" or "gpt-6.1-terra" ? "none" : "low") && schema.GetProperty("type").GetString() == "json_schema", "model-specific fast reasoning");
            inputText = messages[1].GetProperty("content").GetString()!;
        }
        else
        {
            model = uri.Segments.Last().Split(':')[0];
            Replay.Check(uri.AbsoluteUri == $"https://generativelanguage.googleapis.com/v1beta/models/{model}:streamGenerateContent?alt=sse", "Gemini endpoint");
            Replay.Check(request.Headers.GetValues("x-goog-api-key").Single() == FixtureKey && request.Headers.Authorization == null, "Gemini credential isolation");
            var output = req.GetProperty("generationConfig");
            Replay.Check(!output.TryGetProperty("thinkingConfig", out _) &&
                output.GetProperty("responseMimeType").GetString() == "application/json" &&
                output.GetProperty("responseJsonSchema").GetProperty("properties").TryGetProperty("segments", out _), "structured output");
            inputText = req.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()!;
        }
        using var input = JsonDocument.Parse(inputText);
        var data = input.RootElement;
        Replay.Check(!body.Contains(FixtureKey) && !body.Contains("Bounds") && !body.Contains("base64") &&
            data.GetProperty("sourceLanguage").GetString() == "sv-SE" && data.GetProperty("targetLanguage").GetString() == "en", "text-only request");
        var items = data.GetProperty("segments").EnumerateArray().Select(s => new Item(s.GetProperty("id").GetString()!,
            s.GetProperty("text").GetString()!, s.TryGetProperty("words",out var words) ? words.EnumerateArray().Select(w => w.GetString()!).ToArray() : s.GetProperty("text").GetString()!.Split(' '),
            s.GetProperty("context").GetProperty("before").GetString()!, s.GetProperty("context").GetProperty("after").GetString()!)).ToArray();
        var done = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Increment(ref Count);
        await Calls.Writer.WriteAsync(new(model, items, token, done), token);
        // A provider can finish after cancellation. Complete deliberately ignores cancellation.
        return await done.Task;
    }
}

sealed class Harness : IDisposable
{
    public Wire Wire { get; } = new();
    public LiveTranslation Live { get; }
    readonly HttpClient http;
    public Viewport Latest = new([]);
    readonly Channel<Viewport> views = Channel.CreateUnbounded<Viewport>();
    readonly Channel<string> errors = Channel.CreateUnbounded<string>();
    public Harness(TimeProvider? clock = null, TranslationModel? model = null)
    {
        http = new(Wire);
        Live = new(http, Wire.FixtureKey, "sv-SE", "en", clock ?? TimeProvider.System, model);
        Live.Changed += v => { Volatile.Write(ref Latest, v); views.Writer.TryWrite(v); };
        Live.Error += s => errors.Writer.TryWrite(s);
    }
    public Task<Call> Next() => Wire.Calls.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(4));
    public Task<string> Error() => errors.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(4));
    public async Task<Viewport> View(Func<Viewport, bool> condition)
    {
        using var limit = new CancellationTokenSource(4000);
        while (true)
        {
            var view = await views.Reader.ReadAsync(limit.Token);
            if (condition(view)) return view;
        }
    }
    static ScreenFrame Screen(string[] lines) => new(lines.Select((text, i) => new SourceLine(text,
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select((w, j) => new WordBox(w, new(-350 + 65 * j, 20 * i, 60, 16))).ToArray())).ToArray());
    public void Frame(params string[] lines) => Live.Submit(Screen(lines));
    public void Settled(params string[] lines) => Live.Submit(Screen(lines) with { IsSettled = true });
    public void Stable(params string[] lines) { Frame(lines); Frame(lines); }
    public void Dispose() { Live.Dispose(); http.Dispose(); }
}

static class Replay
{
    public static async Task BottomSentence()
    {
        using var app = new Harness();
        SourceLine Line(int y, string text) => new(text, text.Split(' ').Select((s,i) =>
            new WordBox(s,new(5+64*i,y,60,20))).ToArray());
        void Show(params SourceLine[] lines) =>
            app.Live.Submit(new ScreenFrame(lines) { CaptureBounds=new(0,0,500,130), IsSettled=true });
        var partial = Line(91,"Jag trodde att han skulle bli orolig");
        Show(Line(28,"Rubrik"),Line(60,"Vi pratade."),partial);
        var start=await app.Next();
        Check(start.Items.Select(s=>s.Text).SequenceEqual(["Rubrik","Vi pratade."]) &&
            start.Items[^1].After=="", "bottom fragment not sent as a target or context");
        start.Echo();
        await app.View(v=>v.Segments.Count==2 && v.Status=="");
        Show(Line(5,"Vi pratade."),Line(36,partial.Text),Line(67,"för mitt nya jobb."));
        var full=await app.Next();
        Check(full.Items.Single().Text==partial.Text+" för mitt nya jobb.","translate completed thought once");
        full.Echo();
        await app.View(v=>v.Status=="" && v.Segments.Any(s=>s.Translation.EndsWith("jobb.")));
        Show(Line(28,"Rubrik"),Line(60,"Vi pratade."),partial);
        Check(app.Latest.Segments.Count==2 && app.Wire.Count==2,"no partial on scroll back");
        Show(Line(90,"Klart. Sedan gick vi till en annan"));
        var final=await app.Next();
        Check(final.Items.Single().Text=="Klart.","keep complete sentence on same line");
        final.Echo();
        await app.View(v=>v.Status=="" && v.Segments.Any(s=>s.Translation=="T Klart."));
        Show(Line(92,"En kort rubrik"));
        var label=await app.Next();
        Check(label.Items.Single().Text=="En kort rubrik","preserve standalone heading");
        label.Echo();
        await app.View(v=>v.Status=="" && v.Segments.Any(s=>s.Translation=="T En kort rubrik"));
        Show(Line(28,"Hon skrev: ”Jag är väldigt glad”"),Line(56,"Jag bad om hjälp."));
        var quote=await app.Next();
        Check(quote.Items.Select(i=>i.Text).SequenceEqual(["Hon skrev: ”Jag är väldigt glad”","Jag bad om hjälp."]),
            "an OCR-dropped period inside a closing quote must not swallow the next sentence");
        quote.Echo();
        await app.View(v=>v.Status=="" && v.Segments.Count==2);
        Show(Line(7,"Jag bad om hjälp."),Line(36,"Maya svarade."));
        var after=await app.Next();
        Check(after.Items.Single().Text=="Maya svarade.","reuse text following a quote on scroll");
        after.Echo();
    }

    public static async Task PartlySharedPage()
    {
        using var app = new Harness(model: TranslationModel.Terra);
        app.Settled("Heading.", "Section.", "Old one.", "Old two.", "Old three.", "Old four.");
        var old = await app.Next();
        app.Settled("Heading.", "Section.", "New one.", "New two.");
        var fresh = await app.Next();
        Check(old.Token.IsCancellationRequested, "shared heading blocked replacement page");
        old.Echo();
        fresh.Echo();
        var done = await app.View(v => v.Status == "" && v.Segments.Any(s => s.Translation == "T New two."));
        Check(done.Segments.Select(s => s.Translation).SequenceEqual(new[] { "T Heading.", "T Section.", "T New one.", "T New two." }),
            "late previous page response changed visible translations");
        app.Stable("Heading.", "Section.", "New one.", "New two.");
        Check(app.Wire.Count == 2, "repeat request after settled replacement");
    }

    public static async Task CroppedScroll()
    {
        using var app = new Harness();
        SourceLine Line(int top, int height, params string[] tokens) => new(string.Join(' ', tokens),
            tokens.Select((s,i) => new WordBox(s,new(4+60*i,top,55,height))).ToArray());
        void Submit(params SourceLine[] lines)
        {
            var frame = new ScreenFrame(lines) { CaptureBounds = new(0,0,500,100) };
            app.Live.Submit(frame);
            app.Live.Submit(frame);
        }
        Submit(Line(4,18,"En"),Line(28,18,"bok.","Båten","syns."),Line(55,18,"Liv","läser."));
        var first = await app.Next();
        Check(first.Items.Select(s=>s.Text).SequenceEqual(["En bok.","Båten syns.","Liv läser."]), "wrapped sentences on first page");
        first.Echo();
        await app.View(v=>v.Segments.All(s=>s.Translation.Length>0));
        Submit(Line(8,18,"bok.","Båten","syns."),Line(35,18,"Liv","läser."));
        Check(app.Latest.Segments.Count == 2 && app.Wire.Count == 1, "a fully legible suffix at the top is still part of the old sentence");
        Submit(Line(0,9,"OCRJUNK"),Line(14,18,"bok.","Båten","syns."),Line(41,18,"Liv","läser."),Line(93,7,"OCRJUNK."));
        Check(app.Latest.Segments.Count==2 && app.Latest.Segments.All(s=>s.Translation.Length>0), "skip cropped rows and orphaned continuation");
        var newLine = new SourceLine("Hon ler. tex", [new("Hon",new(4,56,40,18)),new("ler.",new(50,56,40,18)),new("tex",new(460,56,39,18))]);
        Submit(Line(10,18,"Liv","läser."), newLine,Line(80,18,"vidare.","Sedan"));
        var fresh=await app.Next();
        Check(fresh.Items.Select(i=>i.Text).SequenceEqual(["Hon ler."]) && app.Wire.Count==2, "one fresh sentence and no repeated or clipped requests");
        fresh.Echo();
        await app.View(v=>v.Segments.All(s=>s.Translation.Length>0));
    }

    sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public static async Task SlowPageRecovers()
    {
        using var app = new Harness(model: TranslationModel.Flash);
        string[] lines = Enumerable.Range(1, 9).Select(i => $"Line {i}.").ToArray();
        app.Stable(lines);
        var lead = await app.Next();
        Check(lead.Items.Length == 1 && lead.Items[0].After == lines[1], "prioritize first sentence in its original context");
        lead.Echo();
        var fullPage = await app.Next();
        Check(fullPage.Items.Length == 8, "batch the remaining page");
        fullPage.Completion.SetException(new TaskCanceledException());
        var sent = new List<string> { lines[0] };
        while (sent.Count < lines.Length)
        {
            var smaller = await app.Next();
            Check(smaller.Items.Length is > 0 and <= 4, "smaller batch after timeout");
            sent.AddRange(smaller.Items.Select(row => row.Text));
            smaller.Echo();
        }
        await app.View(v => v.Status == "" && v.Segments.Count == 9);
        Check(sent.SequenceEqual(lines), "all smaller batches complete in order without repeating a completed row");
    }

    public static async Task BusyPageRecovers()
    {
        var clock = new TestClock();
        using var app = new Harness(clock);
        string[] lines = Enumerable.Range(1, 18).Select(i => $"Sentence {i}.").ToArray();
        app.Stable(lines);
        var first = await app.Next();
        Check(first.Items.Select(i => i.Text).SequenceEqual(lines[..1]), "send the opening sentence first");
        first.Echo();
        await app.View(v => v.Status.Contains("1 of 18 ready"));
        var body = await app.Next();
        Check(body.Items.Select(i => i.Text).SequenceEqual(lines[1..17]), "remaining short passages share one request");
        body.Echo();
        await app.View(v => v.Status.Contains("17 of 18 ready"));
        (await app.Next()).Send(HttpStatusCode.ServiceUnavailable, "");
        (await app.Next()).Send(HttpStatusCode.ServiceUnavailable, "");
        await app.View(v => v.Status.Contains("Next attempt"));
        app.Stable(lines);
        Check(app.Wire.Count == 4, "stable OCR waits during cooldown");
        clock.Now += TimeSpan.FromSeconds(6);
        app.Stable(lines);
        var retry = await app.Next();
        Check(retry.Items.Select(i => i.Text).SequenceEqual(lines[17..]), "retry only pending rows");
        retry.Echo();
        await app.View(v => v.Status == "" && v.Segments.All(s => s.Translation.Length > 0));
    }

    public static async Task BusyRemainderSplits()
    {
        var clock = new TestClock();
        using var app = new Harness(clock, TranslationModel.FlashLite);
        var lines = Enumerable.Range(1, 9).Select(i => $"Line {i}.").ToArray();
        app.Stable(lines);
        (await app.Next()).Echo();
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var busy = await app.Next();
            Check(busy.Items.Select(i => i.Text).SequenceEqual(lines[1..]), "retain the translated lead during overload");
            busy.Send(HttpStatusCode.ServiceUnavailable, "");
            await app.Error();
            clock.Now += TimeSpan.FromMinutes(1);
            app.Stable(lines);
        }
        foreach (var group in lines.Skip(1).Chunk(4))
        {
            var smaller = await app.Next();
            Check(smaller.Items.Select(i => i.Text).SequenceEqual(group), "split only unfinished text after repeated overload");
            smaller.Echo();
        }
        await app.View(v => v.Status == "" && v.Segments.Count == 9);
    }

    public static async Task SelectedModels()
    {
        foreach (var model in TranslationModel.Ranked.Where(m => m.Provider is ApiProvider.Gemini or ApiProvider.OpenAI))
        {
            using var app = new Harness(model: model);
            app.Stable("Hej.");
            var call = await app.Next();
            Check(call.Model == model.Id && app.Live.ModelName == model.Name, "selected model identity");
            call.Reply(Call.Row(call.Items.Single(), "Hello.", Call.Link(0, 1, "Hej.", "Hello.")));
            await app.View(v => v.Segments.Any(s => s.Translation == "Hello." && s.Links.Count == 1));
        }
        var clock = new TestClock();
        using var pinned = new Harness(clock, TranslationModel.Hydrogen);
        pinned.Stable("Hej.");
        (await pinned.Next()).Send(HttpStatusCode.ServiceUnavailable, "");
        await pinned.Error();
        clock.Now += TimeSpan.FromSeconds(6);
        pinned.Stable("Hej.");
        var retry = await pinned.Next();
        Check(retry.Model == TranslationModel.Hydrogen.Id && pinned.Wire.Count == 2, "manual selection survives overload");
        retry.Send(HttpStatusCode.TooManyRequests, "");
        await pinned.Error();
        pinned.Stable("Next.");
        Check(pinned.Wire.Count == 2, "manual quota failure never switches providers or models");
    }

    public static void Check(bool success, string condition)
    {
        if (!success) throw new InvalidOperationException("Failed " + condition);
    }

    public static async Task ScrollAndHover()
    {
        using var app = new Harness();
        app.Stable("A.", "B.", "C.");
        var first = await app.Next();
        Check(first.Items.Select(s => s.Text).SequenceEqual(["A.", "B.", "C."]), "initial batch");
        first.Echo();
        var page = await app.View(v => v.Segments.Count == 3 && v.Segments.All(s => s.Translation.Length > 0));
        app.Stable("B.", "C.", "D.");
        var scroll = await app.Next();
        Check(scroll.Items is [{ Text: "D.", Before: "C.", After: "" }], "scroll sends one new sentence with context");
        Check(app.Latest.Segments[0].Id == page.Segments[1].Id && app.Latest.Segments[0].Words[0].Bounds.Y == 0 &&
            app.Latest.Segments[1].Translation == "T C.", "geometry and retained translations");
        scroll.Echo();
        await app.View(v => v.Segments.LastOrDefault()?.Translation == "T D.");
        app.Stable("A.", "B.", "C.");
        Check(app.Latest.Segments.Select(s => s.Translation).SequenceEqual(["T A.", "T B.", "T C."]), "cached revisit");
        for (int i = 0; i < 100; i++) _ = app.Latest.Segments[0].Links;
        Check(app.Wire.Count == 2, "hover and revisit cause zero requests");
        app.Frame();
        app.Stable("B.", "C.", "D.");
        Check(app.Latest.Segments.Select(s => s.Translation).SequenceEqual(["T B.", "T C.", "T D."]) && app.Wire.Count == 2,
            "scrolled context cached after leaving viewport");
    }

    public static async Task PartialsAndJitter()
    {
        using var app = new Harness();
        app.Frame("Kapitel.", "Antal 2");
        app.Frame("Kapitel.", "Antal 7");
        app.Stable("Kapitel.", "Antal 2");
        // A stable heading can be translated even during a transient adjoining OCR error.
        var first = await app.Next();
        Check(!first.Items.Any(s => s.Text == "Antal 7"), "one-frame jitter");
        first.Echo();
        if (!first.Items.Any(s => s.Text == "Antal 2")) (await app.Next()).Echo();
        await app.View(v => v.Segments.LastOrDefault()?.Translation == "T Antal 2");
        app.Stable("Kapitel.", "Antal 2", "är inte 3.");
        var complete = await app.Next();
        Check(complete.Items is [{ Text: "Antal 2 är inte 3." }], "expanded wrapped sentence");
        complete.Echo();
        await app.View(v => v.Segments.LastOrDefault()?.Translation == "T Antal 2 är inte 3.");
        app.Stable("Kapitel.", "Antal 2 är 4.");
        var corrected = await app.Next();
        Check(corrected.Items is [{ Text: "Antal 2 är 4." }], "material digit and negation edit");
        corrected.Echo();
        await app.View(v => v.Segments.LastOrDefault()?.Translation == "T Antal 2 är 4.");
    }

    public static async Task CheckedMappings()
    {
        using var app = new Harness();
        app.Stable("Årsredovisning för oss.");
        var call = await app.Next();
        call.Reply(Call.Row(call.Items.Single(), "📘 Our annual report.", Call.Link(0, 1, "Årsredovisning", "annual report"),
            Call.Link(1, 2, "för oss.", "Our"), Call.Link(1, 1, "fel", "Our"), Call.Link(0, int.MaxValue, "bad", "Our")));
        var row = (await app.View(v => v.Segments.SingleOrDefault()?.Links.Count == 2)).Segments.Single();
        Check(row.Links[0] == new PhraseLink(0, 1, 7, 13) && row.Links[1] == new PhraseLink(1, 2, 3, 3), "UTF-16, reordering and multiword");
        app.Stable("Dubbel två tre.");
        var ambiguous = await app.Next();
        ambiguous.Reply(Call.Row(ambiguous.Items.Single(), "go go test word.", Call.Link(0, 1, "Dubbel", "go"),
            Call.Link(1, 1, "två", "test"), Call.Link(1, 2, "två tre.", "word"), Call.Link(2, 1, "tre.", "ord")));
        var noLinks = await app.View(v => v.Segments.SingleOrDefault()?.Translation == "go go test word.");
        Check(noLinks.Segments.Single().Links.Count == 0, "ambiguous and partial words fall back to sentence");
    }

    public static async Task RepeatedText()
    {
        using var app = new Harness();
        app.Stable("Bank.", "Pengar.", "Bank.", "Flod.");
        var call = await app.Next();
        Check(call.Items.Length == 4 && call.Items.Select(it => it.Id).Distinct().Count() == 4, "distinct repeated headings");
        call.Reply(call.Items.Reverse().Select(it => Call.Row(it, it.After == "Flod." ? "River bank" : it.Text)).ToArray());
        var result = await app.View(v => v.Segments.Count == 4 && v.Segments.All(s => s.Translation.Length > 0));
        Check(result.Segments[2].Translation == "River bank" && result.Segments[0].Translation == "Bank.", "IDs resolve reordered response");
        app.Stable("Bank.", "Flod.");
        Check(app.Latest.Segments.First().Translation == "River bank" && app.Latest.Segments[0].Id == result.Segments[2].Id,
            "repeated heading matched by adjacent context");
        app.Frame();
        Check(app.Latest.Segments.Count == 0, "empty viewport");
    }

    public static async Task ErrorsAndCancellation()
    {
        using var app = new Harness();
        app.Stable("Gammal.");
        var stale = await app.Next();
        app.Stable("Ny.");
        var current = await app.Next();
        Check(stale.Token.IsCancellationRequested, "offscreen cancellation");
        current.Echo();
        await app.View(v => v.Segments.SingleOrDefault()?.Translation == "T Ny.");
        stale.Echo();
        app.Stable("En.", "Två.", "Tre.");
        var partial = await app.Next();
        var duplicate = Call.Row(partial.Items[0], "invalid");
        partial.Reply(duplicate, duplicate, Call.Row(partial.Items[1], "two"), new { id = "foreign", translation = "invalid" });
        var missing = await app.Next();
        Check(missing.Items.Select(i => i.Text).SequenceEqual(["En.", "Tre."]), "recover only omitted or duplicate segments");
        missing.Reply();
        await app.Error();
        Check(app.Latest.Segments.Select(s => s.Translation).SequenceEqual(["", "two", ""]), "missing, duplicate, extra IDs");
        Check(app.Latest.Status.StartsWith("1 of 3 ready"), "partial final result stays visible");
        app.Stable("Nät.");
        (await app.Next()).Send(HttpStatusCode.ServiceUnavailable, "sensitive server details");
        (await app.Next()).Send(HttpStatusCode.Forbidden, "sensitive server details");
        Check((await app.Error()).Contains("project access") && app.Wire.Count == 6, "bounded retry and safe actionable error");
        app.Stable("Nytt.");
        Check(!app.Wire.Calls.Reader.TryRead(out _), "authentication stops requests");
        using var stop = new Harness();
        stop.Stable("Slut.");
        var last = await stop.Next();
        stop.Live.Dispose();
        Check(last.Token.IsCancellationRequested, "dispose cancels");
        last.Echo();
    }

    public static async Task FreeModelFallback()
    {
        const string modelQuota = """
            {"error":{"details":[{"violations":[{"quotaMetric":"generativelanguage.googleapis.com/generate_content_free_tier_requests","quotaDimensions":{"model":"gemini-4-hydrogen"}}]}]}}
            """;
        foreach (var response in new[] { (HttpStatusCode.TooManyRequests, modelQuota), (HttpStatusCode.ServiceUnavailable, "") })
        {
            using var app = new Harness();
            app.Stable("På måndag.");
            var primary = await app.Next();
            Check(primary.Model == "gemini-4-hydrogen", "start with Hydrogen");
            primary.Send(response.Item1, response.Item2);
            var backup = await app.Next();
            Check(backup.Model == "gemini-3.6-flash" && backup.Items[0].Id == primary.Items[0].Id &&
                backup.Items[0].Text == primary.Items[0].Text, "same pending segment on free fallback");
            backup.Echo();
            await app.View(v => v.Segments.SingleOrDefault()?.Translation == "T På måndag.");
            app.Stable("På tisdag.");
            var next = await app.Next();
            Check(next.Model == backup.Model, "keep fallback for this session");
            next.Echo();
        }
        using var limited = new Harness();
        limited.Stable("Limit.");
        (await limited.Next()).Send(HttpStatusCode.TooManyRequests, """{"error":{"message":"Project-wide limit"}}""");
        Check((await limited.Error()).Contains("quota") && limited.Wire.Count == 1, "stop on unscoped quota");
    }

    public static async Task Timings()
    {
        using var app = new Harness();
        var uncached = new List<double>();
        var cached = new List<double>();
        for (int i = 0; i < 24; i++)
        {
            string source = $"Prov {i}.";
            app.Frame(source);
            var clock = Stopwatch.StartNew();
            app.Frame(source);
            (await app.Next()).Echo();
            await app.View(v => v.Segments.SingleOrDefault()?.Translation == "T " + source);
            uncached.Add(clock.Elapsed.TotalMilliseconds);
        }
        for (int i = 0; i < 24; i++)
        {
            string source = $"Prov {i}.";
            var clock = Stopwatch.StartNew();
            app.Frame(source);
            Check(app.Latest.Segments.Single().Translation == "T " + source, "immediate revisit");
            cached.Add(clock.Elapsed.TotalMilliseconds);
        }
        Check(app.Wire.Count == 24, "benchmark request count");
        static double Quantile(List<double> samples, double q) => samples.Order().ElementAt((int)Math.Ceiling(q * samples.Count) - 1);
        Console.WriteLine($"In-process HTTP replay, 24 samples each, stable Submit to Changed (excludes OCR/UI/network): " +
            $"uncached median {Quantile(uncached,.5):F3} ms p95 {Quantile(uncached,.95):F3} ms; " +
            $"cached median {Quantile(cached,.5):F3} ms p95 {Quantile(cached,.95):F3} ms.");
    }
}
