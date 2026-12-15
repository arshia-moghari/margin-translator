using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Margin.Translation;

internal static partial class SwedishGlossary
{
    private sealed record Entry(bool DefiniteNoun, string Sense);
    private static readonly Lazy<Dictionary<string, Entry>> Glosses = new(Load);
    internal static void Prepare() => _ = Glosses.Value;

    private static Dictionary<string, Entry> Load()
    {
        using var resource = typeof(SwedishGlossary).Assembly.GetManifestResourceStream("Margin.SwedishGlossary")!;
        using var gzip = new GZipStream(resource, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        var index = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            int split = line.IndexOf('\t');
            index.Add(line[..split], new(line[split + 1] == '1', line[(split + 3)..]));
        }
        return index;
    }

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Words();

    // The dictionary stores a single sense per spelling. In running text this
    // routinely mistakes common auxiliaries for nouns. Prefer precise terms and
    // idioms, leaving ordinary single words to the model's sentence context.
    private static readonly Dictionary<string,string> Terms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["timanställd"] = "paid by the hour, hourly employee",
        ["timanställda"] = "hourly employees",
        ["timanställning"] = "employment paid by the hour",
        ["timlön"] = "hourly wage",
        ["deltidsanställd"] = "part-time employee",
        ["heltidsanställd"] = "full-time employee",
        ["fast anställning"] = "permanent employment",
        ["tillsvidareanställning"] = "permanent employment",
        ["visstidsanställning"] = "fixed-term employment",
        ["extrajobb"] = "side job, extra work",
        ["brist på"] = "shortage of",
        ["trivas"] = "to feel comfortable, to be happy",
        ["ont i"] = "pain in"
    };

    private static bool UsefulInProse(string form, int length, string sense)
    {
        if (length==1)
            return sense.Contains("paternal ",StringComparison.Ordinal) || sense.Contains("maternal ",StringComparison.Ordinal);
        // Avoid generic fragments that also match across unrelated word boundaries.
        return sense.Length <= 60 && form.ToLowerInvariant() is not ("det är" or "jag med" or "kom till" or "för att");
    }

    internal static string Hints(string source, bool prose)
    {
        var words = Words().Matches(source);
        var hints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Prefer complete expressions. Case helps distinguish names from common nouns.
        for (int length = Math.Min(4, words.Count); length > 0 && hints.Count < 4; length--)
        {
            for (int i = 0; i + length <= words.Count && hints.Count < 4; i++)
            {
                var end = words[i + length - 1];
                var form = source[words[i].Index..(end.Index + end.Length)];
                if (Terms.TryGetValue(form, out var term))
                {
                    hints.TryAdd(form.ToLowerInvariant(), term);
                    continue;
                }
                if (!Glosses.Value.TryGetValue(form, out var entry)) continue;
                if (prose && !UsefulInProse(form,length,entry.Sense)) continue;
                if (length == 1 && char.IsUpper(form[0]) && !(i == 0 && entry.DefiniteNoun)) continue;
                hints.TryAdd(form.ToLowerInvariant(), entry.Sense);
            }
        }
        return string.Join('\n', hints.Select(h => $"{h.Key}: {h.Value}"));
    }
}
