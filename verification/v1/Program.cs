using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Margin.Capture;
using Margin.Contracts;
using Margin.Desktop.Session;
using Margin.Desktop.Views;
using Margin.Translation;

namespace Verification;

internal static partial class Program
{
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    // Packaged fixture activation has no workspace working directory.
    static readonly string Evidence = SourceDirectory();
    static string SourceDirectory([System.Runtime.CompilerServices.CallerFilePath] string file="") => Path.GetDirectoryName(file)!;
    const int Width = 560, Height = 210;
    internal static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    // Sample-specific scenarios are available only in the local workspace.
    static partial void SelectLocalScenario(string[] args, ref Task? task);

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--voice-player") return PlaybackFixture(args[1]);
        using var log=TextWriter.Synchronized(File.CreateText(Path.Combine(Evidence,"run-"+(args.FirstOrDefault()?.Trim('-') ?? "capture")+".log")));
        Console.SetOut(log); Console.SetError(log);
        AppDomain.CurrentDomain.UnhandledException+=(_,e)=>{log.WriteLine(e.ExceptionObject);log.Flush();};
        if (args.Contains("--replay")) { SemanticChecks.Run().GetAwaiter().GetResult(); return 0; }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = new ResourceDictionary { Source = new("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.xaml") };
        int code = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                if (args.Contains("--suite")) { await SemanticChecks.Run(); await CaptureRun(); await Desktop(); }
                else if (args.Length==2 && args[0]=="--release") await ReleaseShell(args[1]);
                else if (args.Contains("--desktop")) await Desktop();
                else if (args.Contains("--history-sharing")) await HistorySharing();
                else if (args.Contains("--overlay-controls")) await OverlayControls();
                else if (args.Contains("--session-preferences")) await PreferencesAndStatus();
                else if (args.Contains("--settings-hover")) await SettingsHover();
                else if (args.Contains("--settings-navigation")) await SettingsNavigation();
                else if (args.Length == 2 && args[0] is "--voice-modes" or "--voice-online")
                    await VoiceModes(args[1], args[0] == "--voice-online");
                else if (args.Length == 0 || args.Contains("--capture")) await CaptureRun();
                else
                {
                    Task? scenario = null;
                    SelectLocalScenario(args, ref scenario);
                    await (scenario ?? throw new ArgumentException("Unknown or unavailable verification scenario."));
                }
                code = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { app.Shutdown(code); }
        };
        return app.Run();
    }

    static RenderTargetBitmap Raster(params string[] lines)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, Width, Height));
            void Draw(string value, int y) => dc.DrawText(new FormattedText(value, CultureInfo.GetCultureInfo("sv-SE"),
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), 26, Brushes.Black, 1), new Point(15, y));
            for (int i = 0; i < lines.Length; i++) Draw(lines[i], 4 + 39 * i);
            Draw("Outside source area.", 166);
        }
        var image = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        return image;
    }

    static async Task Presented()
    {
        // Two distinct rendering passes plus a DWM synchronization point after updating a connected window.
        TimeSpan? previous = null;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Tick(object? sender, EventArgs e)
        {
            var time = ((RenderingEventArgs)e).RenderingTime;
            if (previous != null && previous != time) done.TrySetResult();
            previous = time;
        }
        CompositionTarget.Rendering += Tick;
        try { await done.Task.WaitAsync(TimeSpan.FromSeconds(4)); }
        finally { CompositionTarget.Rendering -= Tick; }
        Check(DwmFlush() == 0, "DWM flush");
    }

    static void Picture(FrameworkElement element, string name)
    {
        element.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(element);
        int w = (int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX), h = (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY);
        var image = new RenderTargetBitmap(w, h, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        image.Render(element);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(Path.Combine(Evidence, name)); png.Save(output);
    }

    static string? Bold(OverlayWindow overlay)
    {
        var panel = (StackPanel)overlay.FindName("Lines");
        var run = panel.Children.OfType<TextBlock>().SelectMany(b => b.Inlines.OfType<Run>()).SingleOrDefault(r => r.FontWeight == FontWeights.Bold);
        if (run != null) Check(run.TextDecorations.Count > 0, "noncolor emphasis");
        return run?.Text;
    }

    static async Task CaptureRun()
    {
        var image = new Image { Source = Raster(), Stretch = Stretch.Fill };
        var fixture = new Window { Width = Width, Height = Height, Content = image, ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false, Left = 25, Top = 25, Title = "Margin verification source" };
        var overlay = new OverlayWindow(new(1050, 110, 620, 280), new("en","English"));
        var reader = new ScreenReader();
        Check(reader.GetSourceLanguages().Any(l => l.Tag.StartsWith("sv")), "Swedish discovery");
        using var ocr = new LocalOcr("sv", true);
        using var wire = new Wire("en");
        using var http = new HttpClient(wire);
        using var live = new LiveTranslation(http, "synthetic-only", "sv", "en");
        fixture.Show(); overlay.Show();
        try
        {
            await Presented();
            var item = CaptureInterop.CreateItem(new WindowInteropHelper(fixture).Handle, window: true);
            var region = new PixelRect(0, 0, item.Size.Width, 135 * item.Size.Height / Height);
            var origin = image.PointToScreen(new(0, 0));
            var physical = region with { X = (int)origin.X, Y = (int)origin.Y };
            using var capture = new RegionCapture(item, region);
            using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var dispatcher = overlay.Dispatcher;
            int x = -30000, y = -30000;
            Viewport view = new([]);
            string? error = null;
            live.Error += s => dispatcher.BeginInvoke(() => error = s);
            live.Changed += v => dispatcher.BeginInvoke(() =>
            {
                view = v;
                overlay.Render(v, HoverSelection.Find(v, x, y));
            });
            var pump = Task.Run(async () => {
                await foreach (var frame in ScreenReader.ReadFramesAsync(capture, ocr, physical, () => {}, stop.Token))
                    live.Submit(frame);
            });
            async Task Wait(Func<bool> test)
            {
                var elapsed = Stopwatch.StartNew();
                while (!test())
                {
                    if (pump.IsFaulted) await pump;
                    if (error != null) throw new Exception(error);
                    if (elapsed.Elapsed.TotalSeconds > 7)
                        throw new Exception("Timed out. Synthetic viewport: " + string.Join(" / ", view.Segments.Select(s => string.Join(" ", s.Words.Select(w => w.Text)))));
                    await Task.Delay(5);
                }
            }
            async Task<double> Scene(params string[] lines)
            {
                var pixels = Raster(lines);
                var watch = Stopwatch.StartNew();
                image.Source = pixels;
                var expected = lines.Select(wire.Translate).ToArray();
                await Wait(() => view.Segments.Select(s => s.Translation).SequenceEqual(expected));
                await Presented();
                var actual = ((StackPanel)overlay.FindName("Lines")).Children.OfType<TextBlock>().Select(b => string.Concat(b.Inlines.OfType<Run>().Select(r => r.Text)));
                Check(actual.SequenceEqual(expected), "connected WPF overlay order");
                return watch.Elapsed.TotalMilliseconds;
            }
            void Hover(int left, int top)
            {
                x = left; y = top;
                overlay.Render(view, HoverSelection.Find(view, x, y));
            }
            try
            {
                await Scene(Wire.A, Wire.B, Wire.C);
                Check(wire.Requests.Count == 1 && wire.Requests[0].SequenceEqual([Wire.A, Wire.B, Wire.C]), "initial request order");
                var anchored = view.Segments[0].Words[0].Bounds;
                Hover(anchored.X + 5, anchored.Y + anchored.Height / 2);
                Check(Bold(overlay) == "the meeting", "reordered source to target");
                var ids = view.Segments.Select(s => s.Id).ToArray();
                await Scene(Wire.B, Wire.C, Wire.D);
                Check(wire.Requests.Count == 2 && wire.Requests[1].SequenceEqual([Wire.D]) && view.Segments[0].Id == ids[1] && view.Segments[1].Id == ids[2], "scroll submits only D");
                Check(Bold(overlay) == "It costs", "stationary pointer follows B");
                Picture((FrameworkElement)overlay.Content, "overlay-en.png");
                for (int i = 0; i < 50; i++)
                {
                    var box = view.Segments[i % 3].Words[0].Bounds;
                    Hover(box.X + 2, box.Y + 2);
                }
                var c = view.Segments[1].Words[0].Bounds;
                Hover(c.X + 2, c.Y + 2);
                Check(Bold(overlay) == wire.Translate(Wire.C), "invalid anchor falls back to sentence");
                Hover(-30000, -30000);
                Check(Bold(overlay) == null && wire.Requests.Count == 2, "50 hovers and exit produce no calls");
                await Scene(Wire.A, Wire.B, Wire.C);
                Check(wire.Requests.Count == 2, "cached revisit");
                await Scene();
                Check(view.Segments.Count == 0, "blank crop clears output");
                var fresh = new List<double>(); var cached = new List<double>();
                string[] samples = Enumerable.Range(20, 20).Select(i => $"Koden är {i}.").ToArray();
                foreach (var text in samples) fresh.Add(await Scene(text));
                int callsAfterFresh = wire.Requests.Count;
                foreach (var text in samples) cached.Add(await Scene(text));
                Check(callsAfterFresh == 22 && wire.Requests.Count == 22, "20 fresh calls and zero cached calls");
                var info = new { os = Environment.OSVersion.VersionString, monitors = GetSystemMetrics(80), captureScale = item.Size.Width / (double)Width,
                    crop = region, fresh, cached, calls = wire.Requests, hovering = 0, revisit = 0, engine = "bundled Swedish Tesseract", injectedTransport = true };
                File.WriteAllText(Path.Combine(Evidence, "latency.json"), JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine($"PASS raster capture, Swedish OCR, segments and hover. {samples.Length} fresh and cached samples each.");
            }
            finally
            {
                stop.Cancel();
                try { await pump; } catch (OperationCanceledException) { }
            }
        }
        finally { overlay.Close(); fixture.Close(); }
    }
}
