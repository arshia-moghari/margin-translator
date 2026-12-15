using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Margin.Translation;

public static class BundledOllama
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Offline");
    private static readonly Uri Installed = new("http://127.0.0.1:11434/");
    private static readonly SemaphoreSlim Startup = new(1, 1);
    private static readonly object Lifetime = new();
    private static Process? server;
    private static Uri? address;
    private static bool closing;
    public static bool Included => Directory.Exists(Root);
    private static readonly string Engine = Path.Combine(AppContext.BaseDirectory, "LocalEngine");
    public static bool Managed => Directory.Exists(Engine);
    internal static string ModelDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Margin", "LocalModels");

    internal static async Task<Uri> Endpoint(HttpClient client, bool useBundled, CancellationToken token)
    {
        if (!Managed && !useBundled) return Installed;
        await Startup.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Process child;
            Uri endpoint;
            lock (Lifetime)
            {
                if (closing) throw new OperationCanceledException();
                if (server is { HasExited: false } && address is not null) return address;
                StopServer();
                string runtime = Managed ? Engine : Path.Combine(Root, "runtime");
                string models = Managed ? ModelDirectory : Path.Combine(Root, "models");
                string exe = Path.Combine(runtime, "ollama.exe");
                if (Managed && !File.Exists(exe))
                    throw new InvalidOperationException("The local engine is missing. Reinstall Margin to repair it.");
                if (!Managed && (!File.Exists(exe) || !File.Exists(Path.Combine(models, "manifests", "registry.ollama.ai", "library", "translategemma", "4b"))))
                    throw new InvalidOperationException("The offline package is incomplete. Extract the entire ZIP and reopen Margin.");
                Directory.CreateDirectory(models);
                int port;
                using (var socket = new TcpListener(IPAddress.Loopback, 0))
                {
                    socket.Start();
                    port = ((IPEndPoint)socket.LocalEndpoint).Port;
                }
                endpoint = new Uri($"http://127.0.0.1:{port}/");
                var start = new ProcessStartInfo(exe, "serve") { WorkingDirectory = runtime, UseShellExecute = false, CreateNoWindow = true };
                start.Environment["OLLAMA_HOST"] = endpoint.Authority;
                start.Environment["OLLAMA_MODELS"] = models;
                start.Environment["OLLAMA_NO_CLOUD"] = "1";
                start.Environment["OLLAMA_NOPRUNE"] = "1";
                string profile = Managed ? Path.Combine(models, "profile") :
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Margin", "OfflineRuntime");
                Directory.CreateDirectory(profile);
                start.Environment["USERPROFILE"] = profile;
                start.Environment["HOME"] = profile;
                child = server = Process.Start(start) ?? throw new InvalidOperationException("Could not start the bundled translation engine.");
            }
            var elapsed = Stopwatch.StartNew();
            while (elapsed.Elapsed < TimeSpan.FromSeconds(30))
            {
                token.ThrowIfCancellationRequested();
                lock (Lifetime)
                {
                    if (closing) throw new OperationCanceledException();
                    if (child.HasExited) throw new InvalidOperationException("The local engine exited. Check the Margin installation and reopen the app.");
                }
                try
                {
                    using var response = await client.GetAsync(new Uri(endpoint, "api/version"), token).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                    {
                        lock (Lifetime)
                        {
                            if (closing) throw new OperationCanceledException();
                            if (!child.HasExited) return address = endpoint;
                        }
                    }
                }
                catch (HttpRequestException) { }
                await Task.Delay(150, token).ConfigureAwait(false);
            }
            throw new InvalidOperationException("The bundled translation engine did not start in time. Reopen Margin to retry.");
        }
        finally { Startup.Release(); }
    }

    public static void Shutdown()
    {
        lock (Lifetime) { closing = true; StopServer(); }
    }

    private static void StopServer()
    {
        if (server is null) return;
        try { if (!server.HasExited) server.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { } // Already exited.
        finally { server.Dispose(); server = null; address = null; }
    }
}
