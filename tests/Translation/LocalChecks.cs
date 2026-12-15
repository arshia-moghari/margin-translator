using System.Text.Json;
using Margin.Contracts;
using Margin.Translation;

internal sealed class LocalChecks : IProgress<ModelProgress>
{
    public static void Progress()
    {
        using var manifest = JsonDocument.Parse("""{"layers":[{"digest":"a","size":70},{"digest":"b","size":20}],"config":{"digest":"c","size":10}}""");
        var tracker = new LocalModels.LayerProgress(manifest.RootElement);
        void Apply(string digest, int completed, int expected)
        {
            tracker.Apply(JsonSerializer.SerializeToElement(new { status = "pulling", digest, completed }));
            if (tracker.Current.Percent != expected || tracker.Current.Ready) throw new Exception("Invalid download progress");
        }
        Apply("a", 60, 60);
        Apply("a", 50, 60);
        Apply("b", 20, 80);
        Apply("a", 70, 90);
        Apply("c", 10, 99);
        tracker.Apply(JsonSerializer.SerializeToElement(new { status = "verifying sha256 digest" }));
        if (!tracker.Current.Verifying || (tracker.Current with { Ready = true }).Percent != 100) throw new Exception();
    }

    private int last = -1;
    public void Report(ModelProgress p)
    {
        if (p.Percent < last || (p.Percent == 100) != p.Ready) throw new Exception("Invalid percentage");
        if (last == -1 || p.Percent >= last + 10 || p.Ready)
        {
            Console.WriteLine($"{p.Percent}% {p.Bytes}/{p.Total}");
            last = p.Percent;
        }
    }

    public static async Task DownloadSmoke()
    {
        if (!BundledOllama.Managed) throw new Exception("Stage the engine next to the test first.");
        BundledOllama.ModelDirectory = Path.Combine(AppContext.BaseDirectory, "test-models");
        var model = TranslationModel.Compact;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(12));
        try
        {
            if (!LocalModels.Installed(model))
            {
                var progress = new LocalChecks();
                await LocalModels.DownloadAsync(model, progress, timeout.Token);
                if (progress.last != 100 || !LocalModels.Installed(model)) throw new Exception("Download incomplete");
            }
            foreach (var installed in TranslationModel.Ranked.Where(m =>
                         m.Provider == ApiProvider.Ollama && LocalModels.Installed(m)))
            {
                await OllamaTranslation.PrepareAsync(installed, timeout.Token);
                const string text = "Anna bor i Stockholm.";
                string translation = await OllamaTranslation.Translate(installed, "sv", "en",
                    new("1", new(text, [], text), new(text, text, "", "")), timeout.Token);
                Console.WriteLine($"{installed.Name}: {translation}");
                if (!translation.Contains("Stockholm")) throw new Exception("Missing city name");
            }
        }
        finally { BundledOllama.Shutdown(); }
    }
}
