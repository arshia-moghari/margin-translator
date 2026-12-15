using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Margin.Contracts;
using Margin.Capture;
using Margin.Desktop.Credentials;
using Margin.Desktop.Views;
using Margin.Translation;

namespace Margin.Desktop.Session;

internal sealed class SessionController : IDisposable
{
    private static readonly Viewport Empty = new([]);
    private readonly MainWindow _window;
    private readonly IScreenReader _reader;
    private readonly HttpClient _http;
    private readonly Func<ApiProvider, string?> _readKey;
    private readonly Action<ApiProvider, string> _saveKey;
    private readonly Func<(int X,int Y)?> _readPointer;
    private readonly DispatcherTimer _pointer;
    private LiveTranslation? _translation;
    private OverlayWindow? _overlay;
    private CancellationTokenSource? _capture;
    private SessionOptions? _options;
    private string? _sessionKey;
    private sealed record CaptureMask(PixelRect Area);
    private volatile CaptureMask? _mask;
    private Viewport _view = Empty;
    private HoverMark? _hover;
    private sealed record WordKey(string Tokens, int Index, string Translation);
    private WordKey? _wordKey;
    private (DisplaySegment Row, int Index)? _lookupHit;
    private CancellationTokenSource? _lookup;
    private (string Meaning, int Offset)? _wordResult;
    private readonly Dictionary<WordKey, (string Meaning, int Offset)> _wordCache = [];
    private string _wordStatus = "";
    private (string SegmentId, int Word)? _candidate;
    private long _candidateSince;
    private (int X, int Y)? _cursor;
    private bool _pointed;
    private long _readingGesture;
    private uint _inputTick;
    private bool _paused;
    private bool _disposed;

    public SessionController(MainWindow window, IScreenReader reader)
        : this(window, reader, new HttpClient { Timeout = TimeSpan.FromSeconds(80) },
            ProviderCredential.Read, ProviderCredential.Save) { }

    internal SessionController(MainWindow window, IScreenReader reader, HttpClient http,
        Func<ApiProvider, string?> readKey, Action<ApiProvider, string> saveKey, Func<(int X,int Y)?>? readPointer = null)
    {
        _window = window;
        _reader = reader;
        _http = http;
        _readKey = readKey;
        _saveKey = saveKey;
        _readPointer = readPointer ?? ReadPointer;
        _pointer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Input,
            (_, _) => RenderPointer(false), window.Dispatcher);
        _pointer.Stop();
        window.StartRequested += Start;
        window.PauseRequested += TogglePause;
        window.StopRequested += Stop;
        window.MoveOutputRequested += MoveOutput;
        window.Appearance.Changed += ApplyAppearance;
        window.CaptureLanguageChanged += PrepareCapture;
        PrepareCapture();
    }

    private void PrepareCapture()
    {
        if (_reader is ScreenReader screen) screen.Prepare(_window.CaptureLanguage);
    }
    private void ApplyAppearance(ViewModels.OverlayAppearance value)
    {
        if (_overlay is not { } overlay) return;
        if (value.ShareOverlay) _mask = new(overlay.BoundsInPixels);
        overlay.ApplyAppearance(value);
        CheckSharing(overlay);
    }

    private bool CheckSharing(OverlayWindow overlay)
    {
        if (!overlay.SharingApplied)
        {
            EndSession();
            _window.SetSessionState(false,false,"Windows could not apply the screen-sharing setting. Check the setting and restart translation.");
            _window.WindowState = WindowState.Normal;
            return false;
        }
        _mask = overlay.ExcludedFromCapture ? null : new(overlay.BoundsInPixels);
        return true;
    }

    private void MoveOutput()
    {
        if (_overlay is not { } overlay || _options is null) return;
        CancelCapture();
        _pointer.Stop();
        overlay.Hide();
        try
        {
            if (_window.ChooseArea(true) is { } area)
            {
                _options = _options with { Output = area };
                overlay.Place(area);
                if (!overlay.ExcludedFromCapture) _mask = new(area);
            }
        }
        finally
        {
            if (_overlay == overlay)
            {
                overlay.Show();
                if (!_paused)
                {
                    _window.WindowState = WindowState.Minimized;
                    _pointer.Start();
                    BeginCapture();
                }
            }
        }
    }

    private void Start(SessionOptions options, string enteredKey)
    {
        if (_disposed || _translation is not null) return;
        try
        {
            var key = enteredKey.Trim();
            bool needsKey = options.Model.Provider != ApiProvider.Ollama;
            if (needsKey && key.Length == 0) key = _readKey(options.Model.Provider) ?? "";
            if (needsKey && key.Length == 0) { _window.PromptForMissingKey(options.Model.Provider); return; }
            if (needsKey && enteredKey.Trim().Length != 0)
            {
                try { _saveKey(options.Model.Provider, key); }
                catch
                {
                    _window.SetSessionState(false, false, "Windows could not save this key. Check Credential Manager and try again.");
                    return;
                }
            }
            _options = options;
            _sessionKey = key;
            ConnectTranslator();
            _overlay = new OverlayWindow(options.Output, options.Target);
            _overlay.ClearRequested += ClearHistory;
            _overlay.ToggleTranslationRequested += TogglePause;
            _overlay.SetTranslationPaused(false);
            _overlay.SetModel(_translation!.ModelName);
            _overlay.ApplyAppearance(_window.Appearance.Value);
            _overlay.Show();
            if (!CheckSharing(_overlay)) return;
            _overlay.AreaEdited += area =>
            {
                if (_options is null) return;
                _options = _options with { Output = area };
                if (!_overlay.ExcludedFromCapture) _mask = new(area);
                _window.UpdateOutputArea(area);
            };
            _overlay.SetStatus("Waiting for readable text");
            _window.SetSessionState(true, false, "Live translation is running.");
            _pointer.Start();
            BeginCapture();
        }
        catch
        {
            EndSession();
            _window.SetSessionState(false, false, "Could not start the session. Check the key and reselect both areas.");
        }
    }

    private void ConnectTranslator()
    {
        var options = _options!;
        var translator = new LiveTranslation(_http, _sessionKey!, options.Source.Tag, options.Target.Tag, TimeProvider.System, options.Model, options.AzureRegion);
        _translation = translator;
        translator.Changed += viewport => Post(translator, () =>
        {
            _view = viewport;
            if (_paused) return;
            _overlay?.SetStatus(viewport.Status);
            _window.SetSessionState(true, false, viewport.Status.Length > 0 ? viewport.Status : "Live translation is running.");
            RenderPointer(true);
        });
    }

    private void ClearHistory()
    {
        if (_overlay is null || _translation is null) return;
        ResetLookup();
        CancelCapture();
        _translation.Dispose();
        _view = Empty;
        _hover = null;
        _candidate = null;
        _pointed = false;
        _overlay.ResetHistory();
        _overlay.SetStatus(_paused ? "Paused" : "Reading current screen…");
        ConnectTranslator();
        if (!_paused) BeginCapture();
    }

    private void BeginCapture()
    {
        var cts = new CancellationTokenSource();
        _capture = cts;
        var options = _options!;
        var translator = _translation!;
        _ = Task.Run(async () =>
        {
            try
            {
                var frames = _reader is ScreenReader screen
                    ? screen.ReadAsync(options.Input, options.Source.Tag, cts.Token, options.Model.Provider == ApiProvider.Ollama, () => _mask?.Area)
                    : _reader.ReadAsync(options.Input, options.Source.Tag, cts.Token);
                await foreach (var frame in frames)
                {
                    if (cts.IsCancellationRequested) break;
                    translator.Submit(frame, cts.Token);
                }
                if (!cts.IsCancellationRequested) CaptureFailed("The selected screen is no longer available. Select its area again.");
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
            catch (Exception ex) when (!cts.IsCancellationRequested)
            {
                CaptureFailed(ex is InvalidOperationException or NotSupportedException ? ex.Message :
                    "Screen capture stopped. Check the OCR language and select the source area again.");
            }
            catch (Exception) when (cts.IsCancellationRequested) { }
            finally { cts.Dispose(); }

            void CaptureFailed(string message) => Post(translator, () =>
            {
                if (!ReferenceEquals(_capture, cts)) return;
                _capture = null;
                EndSession();
                _window.WindowState = WindowState.Normal;
                _window.SetSessionState(false, false, message);
            });
        });
    }

    private void Post(ILiveTranslation sender, Action action)
    {
        if (_window.Dispatcher.HasShutdownStarted) return;
        _window.Dispatcher.BeginInvoke(() => { if (ReferenceEquals(_translation, sender)) action(); });
    }

    private void TogglePause()
    {
        if (_translation is null) return;
        _paused = !_paused;
        _overlay?.SetTranslationPaused(_paused);
        if (_paused)
        {
            CancelCapture();
            _translation.CancelPending();
            _pointer.Stop();
            ResetLookup();
            _overlay?.SetStatus("Paused");
        }
        else
        {
            _overlay?.SetStatus(_view.Status);
            RenderPointer(true);
            _pointer.Start();
            BeginCapture();
            _window.WindowState = WindowState.Minimized;
        }
        _window.SetSessionState(true, _paused, _paused ? "Session paused." : "Live translation is running.");
    }

    private void RenderPointer(bool force)
    {
        if (_paused || _overlay is null) return;
        if (_translation is not null) _overlay.SetModel(_translation.ModelName);
        var position = _readPointer();
        var word = position is { } point && !_overlay.BoundsInPixels.Contains(point.X, point.Y) && !_overlay.IsMouseCaptured
            ? HoverSelection.WordAt(_view, point.X, point.Y) : null;
        (string, int)? candidate = word is { } w ? (w.Segment.Id, w.Index) : null;
        bool moved = position != _cursor;
        bool manual = _readingGesture != _overlay.ReadingGesture;
        // A wheel turn over the PDF changes the content beneath a stationary cursor.
        // Disarm a pending dwell immediately, before the next OCR frame arrives.
        var input = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        bool newInput = GetLastInputInfo(ref input) && input.Tick != _inputTick;
        _inputTick = input.Tick;
        _readingGesture = _overlay.ReadingGesture;
        _cursor = position;
        if (manual || (!moved && (newInput || (candidate != _candidate && _candidate is not null))))
            _pointed = false;
        if (moved && !manual) _pointed = true;
        bool wordMode = _window.Appearance.Value.WordHover;
        var hit = HoverSelection.ForMode(word, wordMode);
        if ((candidate != _candidate && (wordMode || _hover is null || hit != _hover)) || manual || (moved && _overlay.IsReading && _hover is null))
            _candidateSince = Environment.TickCount64;
        _candidate = candidate;
        bool followingWord = candidate is not null && (!_overlay.IsReading || _pointed);
        // A whole-sentence hit in word mode still needs alignment. Wait for the
        // lookup dwell instead of revealing a provisional destination.
        int dwellMs = wordMode && hit is { WholeSentence: true } ? 550 : 170;
        var mark = followingWord && Environment.TickCount64 - _candidateSince >= dwellMs ? hit : null;
        if (wordMode && word is { } pointed && mark is not null)
        {
            if (mark.WholeSentence)
            {
                UpdateLookup(pointed.Segment, pointed.Index);
                if (_wordResult is { Offset: >= 0 } match)
                    mark = new(pointed.Segment.Id, match.Offset, match.Meaning.Length, false);
                else if (_lookup is not null)
                    mark = null;
                _overlay.SetWordHint(_wordStatus);
            }
            else
            {
                if (_wordKey is not null) ResetLookup();
                _overlay.SetWordHint($"{pointed.Segment.Words[pointed.Index].Text}  ·  {pointed.Segment.Translation.Substring(mark.TargetStart, mark.TargetLength)}");
            }
        }
        else ResetLookup();
        if (force || mark != _hover) _overlay.Render(_view, mark, pendingHover: followingWord && mark is null);
        _hover = mark;
    }

    private void ResetLookup()
    {
        _lookup?.Cancel();
        _lookup = null;
        _lookupHit = null;
        _wordKey = null;
        _wordResult = null;
        _wordStatus = "";
        _overlay?.SetWordHint("");
    }

    private void UpdateLookup(DisplaySegment row, int index)
    {
        if (_translation is not { } translator) return;
        if (_lookupHit is { } previous && ReferenceEquals(previous.Row,row) && previous.Index == index) return;
        var key = new WordKey(string.Join('\u001f',row.Words.Select(w => w.Text)),index,row.Translation);
        _lookupHit = (row,index);
        if (_wordKey == key) return;
        ResetLookup();
        _wordKey = key;
        _lookupHit = (row,index);
        string label = row.Words[index].Text;
        if (_wordCache.TryGetValue(key,out var saved))
        {
            _wordResult = saved;
            _wordStatus = $"{label}  ·  {saved.Meaning}";
            return;
        }
        var request = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        _lookup = request;
        _wordStatus = $"{label}  ·  Looking up…";
        _ = Resolve();

        async Task Resolve()
        {
            try
            {
                var value = await translator.LookupWordAsync(row,index,request.Token);
                if (_lookup != request) return;
                _wordResult = value;
                if (value is { } result)
                {
                    if (_wordCache.Count >= 256) _wordCache.Remove(_wordCache.Keys.First());
                    _wordCache[key] = result;
                    _wordStatus = $"{label}  ·  {result.Meaning}";
                }
                else _wordStatus = $"{label}  ·  Meaning unavailable";
            }
            catch (Exception) when (_lookup != request) { }
            catch (Exception) { _wordStatus = $"{label}  ·  Lookup unavailable"; }
            finally
            {
                if (_lookup == request) _lookup = null;
                request.Dispose();
            }
        }
    }

    private void CancelCapture()
    {
        var capture = _capture;
        _capture = null;
        try { capture?.Cancel(); } catch (ObjectDisposedException) { }
    }

    private void EndSession()
    {
        ResetLookup();
        _wordCache.Clear();
        CancelCapture();
        _pointer.Stop();
        var translation = _translation;
        _translation = null;
        translation?.Dispose();
        _overlay?.Close();
        _overlay = null;
        _options = null;
        _sessionKey = null;
        _mask = null;
        _view = Empty;
        _hover = null;
        _candidate = null;
        _cursor = null;
        _pointed = false;
        _readingGesture = 0;
        _paused = false;
    }

    private void Stop()
    {
        EndSession();
        _window.SetSessionState(false, false, "Session stopped.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _window.Appearance.Changed -= ApplyAppearance;
        _window.MoveOutputRequested -= MoveOutput;
        _window.CaptureLanguageChanged -= PrepareCapture;
        EndSession();
        if (_reader is ScreenReader screen) screen.Dispose();
        _http.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);
    private static (int X,int Y)? ReadPointer() => GetCursorPos(out var point) ? (point.X,point.Y) : null;
    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Tick; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput input);
}
