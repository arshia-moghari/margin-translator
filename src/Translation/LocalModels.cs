using System.Net.Http.Json;
using System.Text.Json;
using Margin.Contracts;

namespace Margin.Translation;

public readonly record struct ModelProgress(long Bytes, long Total, bool Verifying, bool Ready)
{
    public int Percent => Ready ? 100 : Total == 0 ? 0 : (int)Math.Min(99, Bytes * 100d / Total);
    public static string Size(long bytes) => bytes >= 1_000_000_000
        ? $"{bytes / 1e9:0.00} GB" : $"{bytes / 1e6:0.#} MB";
}

public static class LocalModels
{
    private static readonly HttpClient Registry = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly HttpClient Engine = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        { Timeout = Timeout.InfiniteTimeSpan };

    static (string Name, string Tag) Parts(TranslationModel model)
    {
        if (!BundledOllama.Managed || model.Provider != ApiProvider.Ollama || !TranslationModel.Ranked.Contains(model))
            throw new InvalidOperationException("Choose an on-device model in the installed app.");
        var parts = model.Id.Split(':');
        return (parts[0], parts[1]);
    }

    public static bool Installed(TranslationModel model)
    {
        var (name, tag) = Parts(model);
        return File.Exists(Path.Combine(BundledOllama.ModelDirectory, "manifests", "registry.ollama.ai", "library", name, tag));
    }

    public static async Task DownloadAsync(TranslationModel model, IProgress<ModelProgress> progress, CancellationToken token)
    {
        var (name, tag) = Parts(model);
        using var manifest = await Registry.GetFromJsonAsync<JsonDocument>(
            $"https://registry.ollama.ai/v2/library/{name}/manifests/{tag}", token).ConfigureAwait(false)
            ?? throw new InvalidDataException();
        var tracker = new LayerProgress(manifest.RootElement);
        progress.Report(tracker.Current);
        var endpoint = await BundledOllama.Endpoint(Engine, true, token).ConfigureAwait(false);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint, "api/pull"))
            { Content = JsonContent.Create(new { model = model.Id, stream = true }) };
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
        var timeout = TimeSpan.FromMinutes(3);
        idle.CancelAfter(timeout);
        using var response = await Engine.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false));
        while (await reader.ReadLineAsync(idle.Token).ConfigureAwait(false) is { } line)
        {
            idle.CancelAfter(timeout);
            using var json = JsonDocument.Parse(line);
            var update = json.RootElement;
            if (update.TryGetProperty("error", out var error))
                throw new InvalidOperationException(error.ToString().Contains("space", StringComparison.OrdinalIgnoreCase)
                    ? "Not enough disk space. Free up space and retry." : "Download failed. Check your connection and free disk space.");
            if (update.GetProperty("status").GetString() == "success")
            {
                if (!Installed(model)) throw new InvalidDataException("Model files were not saved.");
                progress.Report(tracker.Current with { Ready = true, Bytes = tracker.Current.Total });
                return;
            }
            tracker.Apply(update);
            progress.Report(tracker.Current);
        }
        throw new EndOfStreamException("Download interrupted.");
    }

    // Pull emits cumulative counts per layer, including cached blobs and retries.
    internal sealed class LayerProgress
    {
        private readonly Dictionary<string, long> sizes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> received = new(StringComparer.Ordinal);
        private bool verifying;
        public ModelProgress Current => new(received.Values.Sum(), sizes.Values.Sum(), verifying, false);

        public LayerProgress(JsonElement manifest)
        {
            foreach (var part in manifest.GetProperty("layers").EnumerateArray().Append(manifest.GetProperty("config")))
            {
                var size = part.GetProperty("size").GetInt64();
                if (size < 0) throw new InvalidDataException();
                sizes[part.GetProperty("digest").GetString()!] = size;
            }
            if (sizes.Values.Sum() <= 0) throw new InvalidDataException();
        }

        public void Apply(JsonElement update)
        {
            var status = update.GetProperty("status").GetString();
            if (status is "verifying sha256 digest" or "writing manifest") verifying = true;
            if (!update.TryGetProperty("digest", out var field) || field.GetString() is not { } digest ||
                !update.TryGetProperty("completed", out var count)) return;
            if (!sizes.TryGetValue(digest, out long size))
                throw new InvalidOperationException("The model changed during download. Retry to get the latest version.");
            received[digest] = Math.Clamp(count.GetInt64(), received.GetValueOrDefault(digest), size);
        }
    }
}
