using System.Diagnostics;
using System.Runtime.CompilerServices;
using Margin.Contracts;
using Windows.Graphics.Capture;

[assembly: InternalsVisibleTo("Capture.Checks")]

namespace Margin.Capture;

public sealed class ScreenReader : IScreenReader, IDisposable
{
    private readonly object preparationGate = new();
    private string? preparedLanguage;
    private Task<LocalOcr>? prepared;

    public void Prepare(string? language)
    {
        lock (preparationGate)
        {
            if (preparedLanguage == language && prepared?.IsFaulted != true) return;
            ReleasePrepared();
            preparedLanguage = language;
            if (language is not null) prepared = Task.Run(() => new LocalOcr(language));
        }
    }

    private void ReleasePrepared()
    {
        if (prepared is { } unused)
            _ = unused.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); else _ = t.Exception; },
                TaskScheduler.Default);
        prepared = null;
    }

    public void Dispose() => Prepare(null);

    public IReadOnlyList<LanguageOption> GetSourceLanguages() => LocalOcr.Languages();

    public IAsyncEnumerable<ScreenFrame> ReadAsync(PixelRect input, string sourceTag, CancellationToken cancellationToken) =>
        ReadAsync(input, sourceTag, cancellationToken, fast: false);

    public async IAsyncEnumerable<ScreenFrame> ReadAsync(PixelRect input, string sourceTag,
        [EnumeratorCancellation] CancellationToken cancellationToken, bool fast, Func<PixelRect?>? overlayMask = null)
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        cancellationToken.ThrowIfCancellationRequested();
        if (!GraphicsCaptureSession.IsSupported())
            throw new InvalidOperationException("Screen capture is unavailable. Use an interactive Windows desktop with screen capture enabled.");
        var monitor = MonitorArea.From(input);
        var crop = input with { X = input.X - monitor.Bounds.X, Y = input.Y - monitor.Bounds.Y };
        var item = CaptureInterop.CreateItem(monitor.Handle);
        if (item.Size.Width != monitor.Bounds.Width || item.Size.Height != monitor.Bounds.Height)
            throw new InvalidOperationException("The monitor geometry changed. Select the source again.");
        using var capture = new RegionCapture(item, crop);
        Task<LocalOcr>? take = null;
        lock (preparationGate)
        {
            if (preparedLanguage == sourceTag) { take = prepared; prepared = null; }
        }
        var ocr = take is null ? new LocalOcr(sourceTag) : await take.ConfigureAwait(false);
        try
        {
            await foreach (var frame in ReadFramesAsync(capture, ocr, input, CheckMonitor, cancellationToken, fast, overlayMask).ConfigureAwait(false))
                yield return frame;
        }
        finally
        {
            lock (preparationGate)
            {
                if (preparedLanguage == sourceTag && prepared is null) prepared = Task.FromResult(ocr);
                else ocr.Dispose();
            }
        }

        void CheckMonitor()
        {
            if (MonitorArea.From(input) != monitor)
                throw new InvalidOperationException("The display arrangement changed. Select the source region again.");
        }
    }

    internal static async IAsyncEnumerable<ScreenFrame> ReadFramesAsync(RegionCapture capture, LocalOcr ocr,
        PixelRect input, Action validateGeometry, [EnumeratorCancellation] CancellationToken cancellationToken, bool fast = false,
        Func<PixelRect?>? overlayMask = null)
    {
        var current = new byte[checked(input.Width * input.Height)];
        var previous = new byte[current.Length];
        var next = new byte[current.Length];
        ScreenFrame? last = null;
        var startup = Stopwatch.StartNew();
        bool Read(byte[] pixels)
        {
            if (!capture.TryRead(pixels)) return false;
            if (overlayMask?.Invoke() is { } mask && mask.Intersects(input))
            {
                int left = Math.Max(input.X, mask.X) - input.X;
                int width = Math.Min(input.Right,mask.Right) - input.X - left;
                for (int y = Math.Max(input.Y,mask.Y); y < Math.Min(input.Bottom,mask.Bottom); y++)
                    pixels.AsSpan((y-input.Y)*input.Width+left,width).Fill(255);
            }
            return true;
        }
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            validateGeometry();
            if (Read(current) && (last is null || !current.AsSpan().SequenceEqual(previous)))
            {
                // OCR the newest stable crop. A full-size frame keeps photographs and
                // columns in context; only the local sentence pipeline uses a lead band.
                bool stable = false;
                var settling = Stopwatch.StartNew();
                do
                {
                    await Task.Delay(35, cancellationToken).ConfigureAwait(false);
                    if (!Read(next)) { stable = true; break; }
                    stable = !SubstantiallyChanged(current, next);
                    (next, current) = (current, next);
                } while (!stable && settling.ElapsedMilliseconds < 320);
                if (fast && input.Height >= 700 && (last is null || last.Lines.Count == 0 || NewPage(previous, current, input.Width)))
                {
                    // Start translating the first complete thought while OCR finishes the same frame.
                    var band = input with { Height = Math.Min(500, input.Height / 3) };
                    var head = await ocr.RecognizeAsync(current[..(band.Width * band.Height)], band, cancellationToken).ConfigureAwait(false);
                    if (head.Lines.Count > 0) yield return head with { IsLeadingBand = true };
                }
                last = (await ocr.RecognizeAsync(current, input, cancellationToken).ConfigureAwait(false)) with { IsSettled = stable };
                (current, previous) = (previous, current);
            }
            if (last is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return last;
            }
            else if (startup.Elapsed > TimeSpan.FromSeconds(5))
                throw new InvalidOperationException("Windows supplied no capture frames. Unlock the desktop or select a visible source and try again.");
            await Task.Delay(last is null ? 30 : 125, cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool SubstantiallyChanged(byte[] old, byte[] next)
    {
        int changed = 0, sampled = 0;
        for (int i = 0; i < old.Length; i += 83)
        {
            sampled++;
            if (Math.Abs(old[i] - next[i]) > 25) changed++;
        }
        return changed * 200 > sampled;
    }

    // A scroll retains many identical text scanlines at different Y positions.
    // On a replacement page, a small top-band pass can run ahead of full OCR.
    private static bool NewPage(byte[] previous, byte[] current, int width)
    {
        static HashSet<int> Rows(byte[] image, int width)
        {
            var rows = new HashSet<int>();
            for (int start = 0; start < image.Length; start += width)
            {
                var row = image.AsSpan(start, width);
                if (row.IndexOfAnyExcept(row[0]) < 0) continue;
                var hash = new HashCode();
                hash.AddBytes(row);
                rows.Add(hash.ToHashCode());
            }
            return rows;
        }
        var old = Rows(previous, width);
        var next = Rows(current, width);
        int unique = Math.Min(old.Count, next.Count);
        old.IntersectWith(next);
        return unique >= 16 && old.Count * 10 < unique;
    }
}
