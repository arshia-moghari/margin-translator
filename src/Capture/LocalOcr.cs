using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using Margin.Contracts;
using TesseractOCR;
using TesseractOCR.Enums;
using Language = Windows.Globalization.Language;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Margin.Capture;

internal sealed class LocalOcr : IDisposable
{
    private sealed record Model(string Tag, string Name, string Code, string Hash);
    private static readonly Model[] Models =
    [
        new("en", "English", "eng", "7D4322BD2A7749724879683FC3912CB542F19906C83BCC1A52132556427170B2"),
        new("sv", "Swedish", "swe", "F7304988D41F833EFEBCC2D529DF54B1903ECEBBC3DA1FAABD19A0FDDD4FE586")
    ];
    private static readonly string ModelDirectory = Path.Combine(AppContext.BaseDirectory, "Models");
    private readonly Model? fallback;
    private OcrEngine? windows;
    private Engine? tess;

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetCurrentPackageFullName(ref uint length, nint name);

    private static IReadOnlyList<Language> WindowsLanguages()
    {
        uint length = 0;
        if (GetCurrentPackageFullName(ref length, 0) != 122) return [];
        try { return OcrEngine.AvailableRecognizerLanguages; }
        catch (Exception e) when (IsWindowsUnavailable(e)) { return []; }
    }

    private static bool IsWindowsUnavailable(Exception e) => e is COMException or UnauthorizedAccessException or TypeLoadException;
    private static string ModelPath(Model model) => Path.Combine(ModelDirectory, model.Code + ".traineddata");

    public static IReadOnlyList<LanguageOption> Languages()
    {
        var choices = WindowsLanguages().Select(l => new LanguageOption(l.LanguageTag, l.DisplayName)).ToList();
        foreach (var model in Models)
            if (File.Exists(ModelPath(model)) && !choices.Any(l => PrimaryTag(l.Tag) == model.Tag))
                choices.Add(new(model.Tag, model.Name));
        return choices.OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static string PrimaryTag(string tag) => tag.Split('-')[0].ToLowerInvariant();

    internal LocalOcr(string tag, bool fallbackOnly = false)
    {
        fallback = Models.FirstOrDefault(m => m.Tag == PrimaryTag(tag) && File.Exists(ModelPath(m)));
        if (!fallbackOnly)
        {
            var installed = WindowsLanguages();
            var lang = installed.FirstOrDefault(l => l.LanguageTag.Equals(tag, StringComparison.OrdinalIgnoreCase)) ??
                       installed.FirstOrDefault(l => PrimaryTag(l.LanguageTag) == PrimaryTag(tag));
            if (lang is not null)
                try { windows = OcrEngine.TryCreateFromLanguage(lang); }
                catch (Exception e) when (IsWindowsUnavailable(e)) { }
        }
        if (windows is null) OpenFallback();
    }

    private void OpenFallback()
    {
        if (fallback is null)
            throw new InvalidOperationException("Install the source language’s OCR feature in Windows Settings → Time & language → Language & region, then reopen the packaged app.");
        using var modelFile = File.OpenRead(ModelPath(fallback));
        if (!Convert.ToHexString(SHA256.HashData(modelFile)).Equals(fallback.Hash, StringComparison.Ordinal))
            throw new InvalidOperationException("The bundled OCR model failed its integrity check. Reinstall Margin to restore the model.");
        try
        {
            tess = new Engine(ModelDirectory, fallback.Code, EngineMode.LstmOnly);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidOperationException("The local OCR engine could not start. Install Microsoft Visual C++ Redistributable x64 and reopen Margin.", ex);
        }
    }

    internal async Task<ScreenFrame> RecognizeAsync(byte[] gray, PixelRect area, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (gray.Length != checked(area.Width * area.Height)) throw new ArgumentException("Incorrect OCR raster size.");
        if (gray.AsSpan().IndexOfAnyExcept(gray[0]) < 0) return new([]);
        if (windows is not null)
        {
            try { return await RecognizeWindowsAsync(gray, area, token).ConfigureAwait(false); }
            catch (Exception e) when (IsWindowsUnavailable(e) && fallback is not null)
            {
                windows = null;
                OpenFallback();
            }
        }
        // A cancellation waits for the current native OCR call before releasing its engine.
        return await Task.Run(() => RecognizeTesseract(gray, area, token), token).ConfigureAwait(false);
    }

    private async Task<ScreenFrame> RecognizeWindowsAsync(byte[] gray, PixelRect area, CancellationToken token)
    {
        double scale = Math.Min(1, (double)OcrEngine.MaxImageDimension / Math.Max(area.Width, area.Height));
        int width = Math.Max(1, (int)(area.Width * scale)), height = Math.Max(1, (int)(area.Height * scale));
        if (width != area.Width || height != area.Height)
        {
            var reduced = new byte[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    reduced[y * width + x] = gray[(int)((long)y * area.Height / height) * area.Width + (int)((long)x * area.Width / width)];
            gray = reduced;
        }
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(gray.AsBuffer(), BitmapPixelFormat.Gray8, width, height, BitmapAlphaMode.Ignore);
        var result = await windows!.RecognizeAsync(bitmap).AsTask(token).ConfigureAwait(false);
        var lines = new List<SourceLine>();
        foreach (var line in result.Lines)
        {
            var words = new List<WordBox>();
            foreach (var word in line.Words)
            {
                var b = word.BoundingRect;
                var rect = ToDesktop(area, width, height, b.Left, b.Top, b.Right, b.Bottom, result.TextAngle ?? 0);
                if (rect.Width > 0 && rect.Height > 0) words.Add(new(word.Text, rect));
            }
            if (words.Count > 0) lines.Add(new(line.Text, words.ToArray()));
        }
        return PageLayout.Frame(lines, area);
    }

    private ScreenFrame RecognizeTesseract(byte[] gray, PixelRect area, CancellationToken token)
    {
        // Fill a native Pix directly. Encoded memory streams can spill to a
        // temporary file in Leptonica's Windows decoder.
        using var image = TesseractOCR.Pix.Image.Create(area.Width, area.Height, 8);
        var data = image.GetData();
        int stride = checked(data.WordsPerLine * sizeof(uint));
        for (int y = 0; y < area.Height; y++)
            Marshal.Copy(gray, y * area.Width, data.PixData + y * stride, area.Width);
        data.EndianByteSwap();
        // A short selection may contain only one line. Larger regions often contain
        // photos and independent text blocks that SingleBlock reads as one paragraph.
        using var page = tess!.Process(image, area.Height < 200 ? PageSegMode.SingleBlock : PageSegMode.Auto);
        var lines = new List<SourceLine>();
        foreach (var block in page.Layout)
        foreach (var paragraph in block.Paragraphs)
        foreach (var line in paragraph.TextLines)
        {
            token.ThrowIfCancellationRequested();
            var words = new List<WordBox>();
            foreach (var word in line.Words)
            {
                if (word.BoundingBox is not { } box || string.IsNullOrWhiteSpace(word.Text)) continue;
                var rect = ToDesktop(area, area.Width, area.Height, box.X1, box.Y1, box.X2, box.Y2, 0);
                if (rect.Width > 0 && rect.Height > 0) words.Add(new(word.Text.Trim(), rect));
            }
            if (words.Count > 0) lines.Add(new(string.Join(" ", words.Select(w => w.Text)), words.ToArray()));
        }
        token.ThrowIfCancellationRequested();
        return PageLayout.Frame(lines, area);
    }

    internal static PixelRect ToDesktop(PixelRect area, int width, int height, double left, double top,
        double right, double bottom, double angle)
    {
        if (angle != 0)
        {
            var (sin, cos) = Math.SinCos(angle * Math.PI / 180);
            double cx = width / 2.0, cy = height / 2.0;
            double dx = (left + right) / 2 - cx, dy = (top + bottom) / 2 - cy;
            double halfWidth = (right - left) / 2, halfHeight = (bottom - top) / 2;
            double rotatedX = cx + dx * cos - dy * sin, rotatedY = cy + dx * sin + dy * cos;
            double radiusX = halfWidth * Math.Abs(cos) + halfHeight * Math.Abs(sin);
            double radiusY = halfWidth * Math.Abs(sin) + halfHeight * Math.Abs(cos);
            (left, top, right, bottom) = (rotatedX - radiusX, rotatedY - radiusY, rotatedX + radiusX, rotatedY + radiusY);
        }
        int x = Math.Clamp((int)Math.Floor(left * area.Width / width), 0, area.Width);
        int y = Math.Clamp((int)Math.Floor(top * area.Height / height), 0, area.Height);
        int endX = Math.Clamp((int)Math.Ceiling(right * area.Width / width), x, area.Width);
        int endY = Math.Clamp((int)Math.Ceiling(bottom * area.Height / height), y, area.Height);
        return new(area.X + x, area.Y + y, endX - x, endY - y);
    }

    public void Dispose() => tess?.Dispose();
}
