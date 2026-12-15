using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Margin.Capture;
using Margin.Contracts;

namespace Margin.CaptureChecks;

internal static class Program
{
    const int Width = 680, Height = 190;
    const string Swedish = "Mötet börjar klockan nio.";
    static readonly PixelRect Origin = new(-1570, 175, Width, Height);

    [STAThread]
    static int Main(string[] args)
    {
        int exitCode = 1;
        var dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var testFrame = Render(Swedish);
                var languages = new ScreenReader().GetSourceLanguages();
                Check(languages.Any(l => l.Tag.StartsWith("sv")) && languages.Any(l => l.Tag.StartsWith("en")), "source discovery");
                try { using var missing = new LocalOcr("zz", fallbackOnly: true); throw new Exception("Unavailable model accepted"); }
                catch (InvalidOperationException e) when (e.Message.Contains("Install the source language")) { }
                Check(LocalOcr.ToDesktop(Origin, Width / 2, Height / 2, 10, 5, 50, 20, 0) ==
                      new PixelRect(Origin.X + 20, Origin.Y + 10, 80, 30), "scaled negative desktop coordinates");
                CheckPageLayout();
                using var ocr = new LocalOcr("sv", fallbackOnly: true);
                var result = await ocr.RecognizeAsync(Gray(testFrame), Origin, default);
                var line = result.Lines.Single(l => l.Text.Contains("börjar"));
                Check(line.Text == Swedish && line.Words[0].Text == "Mötet", "Swedish text and reading order");
                var first = line.Words[0].Bounds;
                Check(Origin.Contains(first.X, first.Y) && first.Width > 40 && first.X - Origin.X < 45 && first.Y - Origin.Y < 58, "absolute word bounds");
                Check((await ocr.RecognizeAsync(new byte[Width * Height], Origin, default)).Lines.Count == 0, "protected black frame");
                using var stopped = new CancellationTokenSource();
                stopped.Cancel();
                try { await ocr.RecognizeAsync(Gray(testFrame), Origin, stopped.Token); throw new Exception("Cancellation ignored"); }
                catch (OperationCanceledException) { }
                Console.WriteLine("PASS Swedish OCR on synthetic raster, word order and bounds, blank input, cancellation, missing language, scaled negative monitor coordinates.");
                if (args.Contains("--window")) await CheckChangingWindow(ocr);
                exitCode = 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); }
            finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
        });
        Dispatcher.Run();
        return exitCode;
    }

    static BitmapSource Render(string text)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(Brushes.White, null, new System.Windows.Rect(0, 0, Width, Height));
            DrawLine(context, text, 20);
            DrawLine(context, "Outside selected region.", 116);
        }
        var target = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    static void CheckPageLayout()
    {
        var area = new PixelRect(-900, 60, 800, 900);
        WordBox Box(string text, int x, int y, int h = 16) =>
            new(text, new(area.X + x, area.Y + y, text.Length * 8, h));
        SourceLine Line(params WordBox[] words) => new(string.Join(" ", words.Select(w => w.Text)), words);
        var first = Box("driftig", 90, 90);
        var right = Box("social", 350, 90);
        var rows = new List<SourceLine>
        {
            Line(Box("Adjektiv", 90, 50)), Line(first, right),
            Line(Box("flexibel", 90, 115), Box("positiv", 350, 115)),
            Line(Box("Kapitel", 90, 180), Box("3", 155, 180)),
            Line(Box("JOBB", 620, 820, 10), Box("42", 680, 820, 10))
        };
        var frame = PageLayout.Frame(rows, area);
        Check(frame.Lines.Select(l => l.Text).SequenceEqual(
            ["Adjektiv", "driftig", "flexibel", "social", "positiv", "Kapitel 3"]), "columns, body numerals and folio");
        Check(frame.Lines[1].Words.Single() == first && frame.Lines[3].Words.Single() == right &&
            frame.Lines.Skip(1).Take(4).All(l => l.StartsParagraph), "list entry boundaries and original coordinates");
        rows[^1] = Line(Box("TOTAL", 600, 820), Box("120", 660, 820));
        Check(PageLayout.Frame(rows, area).Lines[^1].Text == "TOTAL 120", "body-sized numeric total retained");
        rows.Insert(4,Line(Box("10",35,330,11),Box("BOOK",66,330,9),Box("TITLE",112,330,9)));
        rows.Insert(5,Line(Box("Sami",90,480)));
        Check(PageLayout.Frame(rows,area).Lines.All(l => !l.Text.Contains("BOOK")),"folio between scrolled pages");
    }

    static void DrawLine(DrawingContext dc, string text, int y)
    {
        var formatted = new FormattedText(text, CultureInfo.GetCultureInfo("sv-SE"), FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 32, Brushes.Black, 1);
        dc.DrawText(formatted, new Point(24, y));
    }

    static byte[] Gray(BitmapSource image)
    {
        var mono = new FormatConvertedBitmap(image, PixelFormats.Gray8, null, 0);
        var gray = new byte[Width * Height];
        mono.CopyPixels(gray, Width, 0);
        return gray;
    }

    static async Task CheckChangingWindow(LocalOcr ocr)
    {
        var image = new Image { Source = Render(Swedish), Stretch = Stretch.Fill };
        var window = new Window
        {
            Width = Width, Height = Height, Content = image, ShowActivated = false, ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.None, Topmost = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Title = "Margin synthetic meeting fixture"
        };
        window.Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var handle = new WindowInteropHelper(window).Handle;
            // Capture only this synthetic window, including if another application obscures it.
            var item = CaptureInterop.CreateItem(handle, window: true);
            var crop = new PixelRect(0, 0, item.Size.Width, item.Size.Height / 2);
            var absolute = crop with { X = Origin.X, Y = Origin.Y };
            using var capture = new RegionCapture(item, crop);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await using var frames = ScreenReader.ReadFramesAsync(capture, ocr, absolute, () => {}, deadline.Token).GetAsyncEnumerator();
            await WaitForFrame(frames, Swedish);
            await WaitForFrame(frames, Swedish);
            image.Source = Render("Priset blir 42 kronor.");
            await WaitForFrame(frames, "Priset blir 42 kronor.");
            image.Source = Render("");
            await WaitForFrame(frames, "");
            deadline.Cancel();
            try { await frames.MoveNextAsync(); throw new Exception("Frame capture ignored cancellation"); }
            catch (OperationCanceledException) { }
            Console.WriteLine($"PASS Windows Graphics Capture of synthetic HWND, selected crop {crop.Width}x{crop.Height}, Swedish stable repeat, changed raster, blank and cancellation.");
        }
        finally { window.Close(); }
    }

    static async Task WaitForFrame(IAsyncEnumerator<ScreenFrame> frames, string expected)
    {
        while (await frames.MoveNextAsync())
        {
            var text = string.Join(" ", frames.Current.Lines.Select(l => l.Text));
            Check(!text.Contains("Outside", StringComparison.OrdinalIgnoreCase), "pixels outside crop reached OCR");
            if (text == expected) return;
        }
        throw new Exception("Unexpected capture completion");
    }

    static void Check(bool success, string label)
    {
        if (!success) throw new Exception("Failed: " + label);
    }
}
