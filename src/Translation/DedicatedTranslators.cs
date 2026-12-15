using System.Text.Json;
using Margin.Contracts;

namespace Margin.Translation;

internal sealed partial class TranslationTextClient
{
    HttpRequestMessage CreateTranslatorRequest(ApiProvider provider, TranslationTask[] batch)
    {
        var sentences = batch.Select(t => t.Sentence.Text).ToArray();
        if (provider == ApiProvider.Azure)
        {
            string from = Uri.EscapeDataString(LanguageCode(sourceTag));
            string to = Uri.EscapeDataString(LanguageCode(targetTag));
            var request = new HttpRequestMessage(HttpMethod.Post,
                $"https://api.cognitive.microsofttranslator.com/translate?api-version=3.0&from={from}&to={to}");
            request.Headers.Add("Ocp-Apim-Subscription-Key", key);
            if (!string.IsNullOrWhiteSpace(azureRegion) && azureRegion != "global")
                request.Headers.Add("Ocp-Apim-Subscription-Region", azureRegion);
            request.Content = JsonContent(sentences.Select(text => new { Text = text }));
            return request;
        }
        bool free = key.EndsWith(":fx", StringComparison.Ordinal);
        var deepl = new HttpRequestMessage(HttpMethod.Post, free ? "https://api-free.deepl.com/v2/translate" : "https://api.deepl.com/v2/translate");
        deepl.Headers.Authorization = new("DeepL-Auth-Key", key);
        string target = LanguageCode(targetTag).ToUpperInvariant();
        var context = new List<string>();
        if (batch[0].Context.Before.Length > 0) context.Add(batch[0].Context.Before);
        context.AddRange(sentences);
        if (batch[^1].Context.After.Length > 0) context.Add(batch[^1].Context.After);
        deepl.Content = JsonContent(new {
            text = sentences, source_lang = sourceTag.Split('-')[0].ToUpperInvariant(),
            target_lang = target switch { "EN" => "EN-US", "PT" => "PT-PT", _ => target },
            context = string.Join(" ", context)
        });
        return deepl;
    }

    static string LanguageCode(string tag) => tag.StartsWith("zh-", StringComparison.OrdinalIgnoreCase)
        ? (tag is "zh-TW" or "zh-HK" or "zh-Hant" ? "zh-Hant" : "zh-Hans") : tag.Split('-')[0];

    Dictionary<string, Translated> ReadTranslatorResponse(ApiProvider provider, string body, TranslationTask[] batch)
    {
        using var json = JsonDocument.Parse(body);
        var rows = json.RootElement;
        if (provider == ApiProvider.DeepL && !ArrayValue(rows, "translations", out rows)) throw InvalidReply();
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() != batch.Length) throw InvalidReply();
        var results = new Dictionary<string, Translated>();
        for (int i = 0; i < batch.Length; i++)
        {
            var row = rows[i];
            if (provider == ApiProvider.Azure)
            {
                if (!ArrayValue(row, "translations", out var targets) || targets.GetArrayLength() != 1) throw InvalidReply();
                row = targets[0];
            }
            if (String(row, "text") is { Length: > 0 and <= 16384 } text && !string.IsNullOrWhiteSpace(text))
                results.Add(batch[i].Id, new(text, []));
        }
        return results;
    }
}
