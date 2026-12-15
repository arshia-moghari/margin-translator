using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Margin.Voice;

public sealed record AudioApp(int Id, long Started, string Name)
{
    public string? Executable { get; init; }
    public string DisplayName { get; init; } = Name;
    public string? Detail { get; init; }
    public string Label => Detail == null ? DisplayName : $"{DisplayName} · {Detail}";
    public override string ToString() => Label;

    public static IReadOnlyList<AudioApp> List()
    {
        var playback = new HashSet<uint>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            foreach (var endpoint in devices)
            using (endpoint)
            {
                var sessions = endpoint.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    using var session = sessions[i];
                    playback.Add(session.GetProcessID);
                }
            }
        }
        catch (COMException) { /* Windowed apps can still be selected before they play audio. */ }
        var result = new List<(AudioApp App, bool Windowed)>();
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        using (process)
        {
            try
            {
                bool windowed = process.MainWindowHandle != 0;
                if (process.Id == Environment.ProcessId || process.SessionId != CurrentSession ||
                    (!windowed && !playback.Contains((uint)process.Id))) continue;
                var app = new AudioApp(process.Id, process.StartTime.ToUniversalTime().Ticks, process.ProcessName);
                string? path = null;
                try { path = process.MainModule?.FileName; }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { }
                var name = app.Name;
                if (path != null)
                {
                    if (!names.TryGetValue(path, out var description))
                        names[path] = description = FriendlyName(path, name);
                    name = description;
                }
                result.Add((app with { Executable = path, DisplayName = name }, windowed));
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { }
        }
        return BuildChoices(result, ProcessParents.Read());
    }

    private static string FriendlyName(string path, string fallback)
    {
        try
        {
            var description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            return description switch
            {
                "Google Chrome" => "Chrome",
                "Microsoft Edge" => "Edge",
                "Microsoft Teams" => "Teams",
                { Length: > 0 and <= 64 } => description,
                _ => fallback
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException)
        { return fallback; }
    }

    internal static AudioApp[] BuildChoices(IReadOnlyList<(AudioApp App, bool Windowed)> sources,
        IReadOnlyDictionary<int,int> parents)
    {
        var byId = sources.ToDictionary(x => x.App.Id, x => x.App);
        // Loopback already captures descendants. Only hide a background audio
        // process when its own executable has a verified ancestor in the list.
        bool Covered(AudioApp app)
        {
            if (app.Executable == null) return false;
            var id = app.Id;
            for (int i = 0; i < 64 && parents.TryGetValue(id, out id); i++)
                if (byId.TryGetValue(id, out var parent) && parent.Started < app.Started &&
                    app.Executable.Equals(parent.Executable, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        var choices = new List<AudioApp>();
        foreach (var group in sources.Where(x => x.Windowed || !Covered(x.App))
                     .OrderBy(x => x.App.Started).ThenBy(x => x.App.Id)
                     .GroupBy(x => x.App.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                     .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            if (group.Count() == 1) { choices.Add(group.First().App); continue; }
            int windows = 0, background = 0;
            string Qualifier(bool windowed, int index) => group.Count(x => x.Windowed == windowed) == 1
                ? "" : index < 26 ? $" {(char)('A' + index)}" : $" {index + 1}";
            foreach (var (app, windowed) in group)
            {
                var detail = windowed ? "Window" + Qualifier(true, windows++) : "Background" + Qualifier(false, background++);
                choices.Add(app with { Detail = detail });
            }
        }
        return choices.ToArray();
    }

    private static readonly int CurrentSession = GetCurrentSession();
    private static int GetCurrentSession() { using var self = Process.GetCurrentProcess(); return self.SessionId; }

    public async IAsyncEnumerable<byte[]> CaptureAsync(int rate, [EnumeratorCancellation] CancellationToken token)
    {
        using var process = Process.GetProcessById(Id);
        if (process.StartTime.ToUniversalTime().Ticks != Started || process.HasExited)
            throw new InvalidOperationException("The selected app closed. Refresh the app list.");
        var audio = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(120) { SingleReader = true });
        process.Exited += (_, _) => audio.Writer.TryComplete(new InvalidOperationException("The selected app closed."));
        process.EnableRaisingEvents = true;
        await using var recorder = await new WasapiRecorderBuilder()
            .WithProcessLoopback((uint)Id, ProcessLoopbackMode.IncludeTargetProcessTree)
            .WithFormat(new WaveFormat(rate, 16, 1)).BuildAsync().ConfigureAwait(false);
        recorder.DataAvailable += (bytes, flags, _, _) =>
        {
            if (bytes.IsEmpty) return;
            var packet = flags.HasFlag(AudioClientBufferFlags.Silent) ? new byte[bytes.Length] : bytes.ToArray();
            if (!audio.Writer.TryWrite(packet))
                audio.Writer.TryComplete(new IOException("Audio delivery fell behind. Restart captions."));
        };
        recorder.RecordingStopped += (_, e) => audio.Writer.TryComplete(e.Exception);
        token.ThrowIfCancellationRequested();
        recorder.StartRecording();
        await foreach (var packet in audio.Reader.ReadAllAsync(token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            yield return packet;
        }
    }
}
