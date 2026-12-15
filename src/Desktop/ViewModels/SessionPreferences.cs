using System.IO;
using System.Text.Json;
using Margin.Contracts;

namespace Margin.Desktop.ViewModels;

internal sealed record SessionPreferences(string? Source = null, string? Target = null, string? Model = null,
    string? AzureRegion = null, PixelRect? Input = null, PixelRect? Output = null)
{
    internal static readonly string DirectoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Margin");

    internal static SessionPreferences Load(string directory)
    {
        return Read<SessionPreferences>(Path.Combine(directory, "session-settings.json")) ?? new();
    }

    internal static T? Read<T>(string path) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal static void Write<T>(string directory, string name, T value)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, name);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    internal void SaveChanges(string directory, SessionPreferences previous)
    {
        // Two portable copies can share the same profile. Merge only the fields edited in this window.
        using var mutex = new Mutex(false, @"Local\Margin.LiveTranslator.Settings");
        try { if (!mutex.WaitOne(TimeSpan.FromMilliseconds(300))) throw new IOException("Settings are busy."); }
        catch (AbandonedMutexException) { /* The abandoned mutex is now owned by this thread. */ }
        try
        {
            var stored = Load(directory);
            Write(directory, "session-settings.json", new SessionPreferences(
                Source != previous.Source ? Source : stored.Source,
                Target != previous.Target ? Target : stored.Target,
                Model != previous.Model ? Model : stored.Model,
                AzureRegion != previous.AzureRegion ? AzureRegion : stored.AzureRegion,
                Input != previous.Input ? Input : stored.Input,
                Output != previous.Output ? Output : stored.Output));
        }
        finally { mutex.ReleaseMutex(); }
    }
}
