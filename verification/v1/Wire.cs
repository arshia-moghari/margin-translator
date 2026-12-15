using System.Net;
using System.Net.Http;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Verification;

internal sealed class Wire(string target) : HttpMessageHandler
{
    public const string A = "Mötet börjar nu.", B = "Priset blir 42 kronor.", C = "Tiden räcker inte.", D = "Planen är klar.";
    public readonly List<string[]> Requests = [];
    public string Translate(string text) => (text, target) switch
    {
        (A, "en") => "Now the meeting begins.", (B, "en") => "It costs 42 kronor.",
        (C, "en") => "There is not enough time.", (D, "en") => "The plan is ready.",
        (A, "fa") => "اکنون جلسه آغاز می‌شود.", (B, "fa") => "قیمت ۴۲ کرون است.",
        (C, "fa") => "زمان کافی نیست.", (D, "fa") => "برنامه آماده است.",
        ("börjar","en") => "begins",
        _ when text.StartsWith("Koden är ") => text.Replace("Koden är ", "The code is "),
        _ => throw new InvalidDataException("Unexpected synthetic OCR text: " + text)
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        using var root = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        var body = root.RootElement;
        Program.Check(request.RequestUri!.AbsoluteUri == "https://generativelanguage.googleapis.com/v1beta/models/gemini-4-hydrogen:streamGenerateContent?alt=sse", "transport");
        using var document = JsonDocument.Parse(body.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()!);
        var input = document.RootElement;
        Program.Check(Keys(input, "segments", "sourceLanguage", "targetLanguage") &&
            input.GetProperty("sourceLanguage").GetString() == "sv" && input.GetProperty("targetLanguage").GetString() == target, "language and payload fields");
        var texts = new List<string>();
        var rows = new List<object>();
        foreach (var segment in input.GetProperty("segments").EnumerateArray())
        {
            Program.Check(Keys(segment, "context", "id", "text", "words"), "no coordinates or images");
            var ctx = segment.GetProperty("context");
            Program.Check(Keys(ctx, "before", "after") && ctx.EnumerateObject().All(p => p.Value.GetString()!.Length <= 240), "bounded separate context");
            string text = segment.GetProperty("text").GetString()!;
            var words = segment.GetProperty("words").EnumerateArray().Select(e => e.GetString()).ToArray();
            Program.Check(string.Join(" ", words) == text && !text.Contains("Outside"), "OCR word order and crop");
            texts.Add(text);
            object[] links = text switch
            {
                A => [new { firstWord=0, wordCount=1, sourceQuote="Mötet", targetQuote=target == "en" ? "the meeting" : "جلسه" }],
                B => [new { firstWord=0, wordCount=2, sourceQuote="Priset blir", targetQuote=target == "en" ? "It costs" : "قیمت" }],
                C => [new { firstWord=0, wordCount=1, sourceQuote="incorrect anchor", targetQuote="time" }],
                _ => []
            };
            rows.Add(new { id = segment.GetProperty("id").GetString(), translation = Translate(text), links });
        }
        lock (Requests) Requests.Add(texts.ToArray());
        rows.Reverse();
        var result = JsonSerializer.Serialize(new { segments = rows });
        var json = JsonSerializer.Serialize(new { candidates = new[] { new { finishReason = "STOP", content = new { parts = new[] { new { text = result } } } } } });
        return new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    static bool Keys(JsonElement value, params string[] expected) =>
        value.EnumerateObject().Select(p => p.Name).Order().SequenceEqual(expected.Order());
}
