using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Margin.Contracts;
using Margin.Desktop.Themes;
using Margin.Desktop.ViewModels;

namespace Margin.Desktop.Views;

public partial class OverlayWindow : Window
{
    private PixelRect output;
    private readonly LanguageOption target;
    private readonly Dictionary<string, Row> rows = [];
    private Viewport? lastViewport;
    private HoverMark? lastHover;
    private IReadOnlyList<DisplaySegment> shown = [];
    private List<DisplaySegment>? reading;
    private OverlayHistory history = new();
    private bool browsingHistory;
    internal bool IsReading => reading is not null || browsingHistory;
    internal long ReadingGesture { get; private set; }
    private string status = "Waiting for text…";
    private string? modelName;
    internal PixelRect BoundsInPixels => output;
    internal event Action<PixelRect>? AreaEdited;
    internal event Action? ClearRequested;
    internal event Action? ToggleTranslationRequested;
    private const int PreviousPageKey = 0x4d01, NextPageKey = 0x4d02;
    private HwndSource? source;
    private bool pageKeys;
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
    internal bool ExcludedFromCapture { get; private set; }
    private OverlayAppearance appearance = new();
    private sealed class Row(TextBlock block)
    {
        public readonly TextBlock Block = block;
        public string? Text;
        public HoverMark? Mark;
        public Run? Highlight;
    }

    public OverlayWindow(PixelRect output, LanguageOption target)
    {
        this.output = output;
        this.target = target;
        InitializeComponent();
        _ = new Palette(this);
        Lines.FlowDirection = OverlayText.IsRightToLeft(target.Tag) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Lines.Language = XmlLanguage.GetLanguage(target.Tag);
        Title = $"Margin translation · {target.Name}";
        AutomationProperties.SetName(Lines, $"{target.Name} translation");
        SourceInitialized += (_, _) =>
        {
            ScreenPlacement.ConfigureOverlay(this);
            source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            ApplySharing();
            source?.AddHook(PageMessage);
            ScreenPlacement.Place(this, this.output);
        };
        Reader.ScrollChanged += (_, e) =>
        {
            UpdatePaging();
            if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0 || e.ViewportWidthChange != 0)
                ScheduleReveal();
        };
        Reader.PreviewMouseWheel += (_, _) => BeginReading();
        Reader.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (Reader.Template.FindName("PART_VerticalScrollBar", Reader) is FrameworkElement { IsMouseOver: true })
                BeginReading();
        };
        IsVisibleChanged += (_, _) => { UpdatePaging(); if (!IsVisible) CancelReveal(); };
        Loaded += (_, _) => ScreenPlacement.Place(this, this.output);
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(() => ScreenPlacement.Place(this, this.output));
        SizeChanged += (_, _) =>
        {
            Body.Margin = ActualHeight >= 96 ? new Thickness(14, 9, 12, 12) : new Thickness(5, 2, 6, 8);
            BrandLabel.Visibility = ActualWidth < 265 ? Visibility.Collapsed : Visibility.Visible;
            ToggleLabel.Visibility = ActualWidth < 180 ? Visibility.Collapsed : Visibility.Visible;
            ClearLabel.Visibility = ActualWidth < 120 ? Visibility.Collapsed : Visibility.Visible;
            ClearGlyph.Visibility = ActualWidth < 120 ? Visibility.Visible : Visibility.Collapsed;
            DragGrip.Visibility = ActualWidth < 120 ? Visibility.Collapsed : Visibility.Visible;
            Header.Padding = ActualWidth < 120 ? new Thickness(6,7,6,6) : new Thickness(12,7,12,6);
        };
        EnablePointerEditing();
        Body.SizeChanged += (_, _) => SessionNotice.MaxHeight = Math.Clamp(Body.ActualHeight / 3, 16, 48);
        ApplyAppearance(appearance);
        SystemParameters.StaticPropertyChanged += SystemAppearanceChanged;
        Closed += (_, _) => SystemParameters.StaticPropertyChanged -= SystemAppearanceChanged;
        UpdateStatus();
    }

    internal void Place(PixelRect area)
    {
        output = area;
        ScreenPlacement.Place(this, area);
    }

    private void SystemAppearanceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast)) ApplyAppearance(appearance);
    }

    internal void ApplyAppearance(OverlayAppearance value)
    {
        bool shareChanged = value.ShareOverlay != appearance.ShareOverlay;
        bool historyChanged = value.KeepHistory != appearance.KeepHistory;
        bool hoverModeChanged = value.WordHover != appearance.WordHover;
        appearance = value;
        if (hoverModeChanged) SetWordHint("");
        if (shareChanged && source is not null) ApplySharing();
        if (historyChanged)
        {
            var current = lastViewport;
            ResetHistory();
            if (current is not null) Render(current,null);
        }
        ClearHistory.Visibility = value.KeepHistory && ClearRequested is not null ? Visibility.Visible : Visibility.Collapsed;
        FontFamily = new FontFamily(value.Font);
        Foreground = value.TextBrush;
        Surface.Background = value.SurfaceBrush;
        var rule = ((SolidColorBrush)Foreground).Clone();
        rule.Opacity = SystemParameters.HighContrast ? 1 : 0.22 * value.BackgroundOpacity / 100;
        Surface.BorderBrush = Header.BorderBrush = rule;
        var ink = ((SolidColorBrush)Foreground).Color;
        var shadow = value.BackgroundOpacity < 60 && !SystemParameters.HighContrast
            ? new DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Color = ink.R + ink.G + ink.B < 300 ? Colors.White : Colors.Black }
            : null;
        Body.Effect = Header.Effect = shadow;
        var alignment = value.Alignment switch
        {
            "Left" => TextAlignment.Left,
            "Right" => TextAlignment.Right,
            "Center" => TextAlignment.Center,
            _ => Lines.FlowDirection == FlowDirection.RightToLeft ? TextAlignment.Right : TextAlignment.Left
        };
        // WPF mirrors the text surface in an RTL visual. The two explicit
        // alignment choices refer to the physical edges of the screen.
        var rtl = Lines.FlowDirection == FlowDirection.RightToLeft;
        TextBlock.SetTextAlignment(Lines, rtl && alignment != TextAlignment.Center
            ? alignment == TextAlignment.Right ? TextAlignment.Left : TextAlignment.Right
            : alignment);
        EmptyMessage.TextAlignment = alignment;
        TextElement.SetFontSize(Lines, value.FontSizePoints * (96d / 72));
        ScheduleReveal();
    }

    internal bool SharingApplied { get; private set; }
    private void ApplySharing()
    {
        SharingApplied = ScreenPlacement.SetOverlaySharing(source!.Handle, appearance.ShareOverlay);
        ExcludedFromCapture = SharingApplied && !appearance.ShareOverlay;
    }

    private void ClearClicked(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (appearance.KeepHistory) ClearRequested?.Invoke();
    }

    private void ToggleTranslationClicked(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        ToggleTranslationRequested?.Invoke();
    }

    internal void SetTranslationPaused(bool paused)
    {
        TranslationToggle.Visibility = Visibility.Visible;
        ToggleLabel.Text = paused ? "Start" : "Stop";
        StopGlyph.Visibility = paused ? Visibility.Collapsed : Visibility.Visible;
        StartGlyph.Visibility = paused ? Visibility.Visible : Visibility.Collapsed;
        TranslationToggle.SetResourceReference(StyleProperty, paused ? "MarginPrimary" : "MarginButton");
        TranslationToggle.ToolTip = paused ? "Start translating the current screen" : "Stop translating and keep this window open";
        AutomationProperties.SetName(TranslationToggle, paused ? "Start screen translation" : "Stop screen translation");
        ClearHistory.ToolTip = paused ? "Clear history" : "Clear history and translate the current screen again";
        AutomationProperties.SetName(ClearHistory, paused ? "Clear history" : "Clear history and retranslate the current screen");
    }

    internal void SetWordHint(string message)
    {
        // Keep one line for the lookup in word mode so its arrival does not
        // shorten the reader midway through a reveal.
        var visibility = message.Length > 0 ? Visibility.Visible
            : appearance.WordHover ? Visibility.Hidden : Visibility.Collapsed;
        if (WordHint.Text != message) WordHint.Text = message;
        if (WordHint.Visibility != visibility) WordHint.Visibility = visibility;
    }

    public void SetModel(string name)
    {
        if (modelName == name) return;
        modelName = name;
        UpdateStatus();
    }

    public void SetStatus(string status)
    {
        if (this.status == status) return;
        this.status = status;
        UpdateStatus();
    }
    private void UpdateStatus()
    {
        string language = modelName is null ? target.Name : $"{target.Name} · {modelName}";
        string indicator = lastHover is null ? language : lastHover.WholeSentence ? "Matched sentence" : appearance.WordHover ? "Word match" : "Matched phrase";
        if (lastHover is null && Reader.ScrollableHeight > 1 && status.Length == 0 && Reader.ViewportHeight > 0)
        {
            int pages = (int)Math.Ceiling(Reader.ExtentHeight / Reader.ViewportHeight);
            int current = Math.Min(pages, 1 + (int)Math.Ceiling(Reader.VerticalOffset / Reader.ViewportHeight));
            indicator = pageKeys ? $"{current}/{pages} · Ctrl+Alt+PgUp / PgDn" : $"{current}/{pages} · Scroll to read";
        }
        if (Indicator.Text != indicator)
        {
            Indicator.Text = indicator;
            if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                UIElementAutomationPeer.CreatePeerForElement(Indicator)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
        bool empty = rows.Count == 0;
        Reader.Visibility = empty ? Visibility.Hidden : Visibility.Visible;
        EmptyMessage.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        SessionNotice.Visibility = !empty && status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var notice = empty ? EmptyMessage : SessionNotice;
        string message = empty && status.Length == 0 ? "Waiting for readable text" : status;
        if (notice.Text != message)
        {
            notice.Text = message;
            if (notice.Visibility == Visibility.Visible && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                UIElementAutomationPeer.CreatePeerForElement(notice)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    private void UpdatePaging()
    {
        if (source is null || source.IsDisposed) return;
        bool needsKeys = IsVisible && Reader.ScrollableHeight > 1;
        if (needsKeys && !pageKeys)
        {
            const uint controlAlt = 3;
            if (RegisterHotKey(source.Handle, PreviousPageKey, controlAlt, 0x21))
            {
                pageKeys = RegisterHotKey(source.Handle, NextPageKey, controlAlt, 0x22);
                if (!pageKeys) UnregisterHotKey(source.Handle, PreviousPageKey);
            }
        }
        else if (!needsKeys && pageKeys)
        {
            UnregisterHotKey(source.Handle, PreviousPageKey);
            UnregisterHotKey(source.Handle, NextPageKey);
            pageKeys = false;
        }
        UpdateStatus();
    }

    private nint PageMessage(nint hwnd, int message, nint id, nint data, ref bool handled)
    {
        if (message == 0x0021) // WM_MOUSEACTIVATE: deliver the click and keep the source app active.
        {
            handled = true;
            return 3;
        }
        if (message == 0x0312 && pageKeys && ((int)id == PreviousPageKey || (int)id == NextPageKey))
        {
            BeginReading();
            if ((int)id == NextPageKey) Reader.PageDown(); else Reader.PageUp();
            handled = true;
        }
        return 0;
    }

    private void BeginReading()
    {
        ReadingGesture++;
        CancelReveal();
        if (lastHover is not null && lastViewport is { } current) Render(current, null);
        if (appearance.KeepHistory)
        {
            browsingHistory = Reader.ScrollableHeight > 0;
            return;
        }
        if (IsReading || Reader.ScrollableHeight <= 0 || shown.Count == 0) return;
        reading = [.. shown];
        FollowSource.Visibility = Visibility.Visible;
        Indicator.Visibility = Visibility.Collapsed;
    }

    private void ResumeFollowing(object sender, RoutedEventArgs e)
    {
        reading = null;
        FollowSource.Visibility = Visibility.Collapsed;
        Indicator.Visibility = Visibility.Visible;
        var current = lastViewport;
        lastViewport = null;
        if (current is not null) Render(current, null);
        Reader.ScrollToTop();
        e.Handled = true;
    }

    internal void ResetHistory()
    {
        CancelReveal();
        reading = null;
        history = new();
        browsingHistory = false;
        lastViewport = null;
        lastHover = null;
        shown = [];
        rows.Clear();
        Lines.Children.Clear();
        FollowSource.Visibility = Visibility.Collapsed;
        Indicator.Visibility = Visibility.Visible;
        Reader.ScrollToTop();
        UpdateStatus();
    }

    // Keep what the reader has reached, followed by the latest source viewport. Pages
    // that pass on screen without being read do not accumulate in the overlay.
    private IReadOnlyList<DisplaySegment> ReadingSegments(IReadOnlyList<DisplaySegment> live, ref HoverMark? hover, out double removedHeight)
    {
        removedHeight = 0;
        if (reading is null) return live;
        for (int i = reading.Count; i < shown.Count; i++)
        {
            var block = rows[shown[i].Id].Block;
            if (block.TranslatePoint(new Point(), Reader).Y >= Reader.ViewportHeight) break;
            reading.Add(shown[i]);
        }
        // In a long session discard only old, off-screen history, in whole rows.
        if (reading.Count > 512)
        {
            int count = 0;
            while (count < reading.Count - 256 &&
                   rows[reading[count].Id].Block.TranslatePoint(new Point(), Reader).Y < -2 * Reader.ViewportHeight)
                count++;
            if (count > 0)
            {
                removedHeight = rows[reading[count].Id].Block.TranslatePoint(new Point(), Lines).Y;
                reading.RemoveRange(0, count);
            }
        }
        // A streamed preview may have been pinned while the final translation
        // was in flight. Its offsets must be applied to the actual live text.
        if (hover is not null)
        {
            string id = hover.SegmentId;
            int pinned = reading.FindIndex(s => s.Id == id);
            if (pinned >= 0 && live.FirstOrDefault(s => s.Id == id) is { } updated)
                reading[pinned] = updated;
        }
        var pinnedIds = reading.Select(s => s.Id).ToHashSet();
        // Revisited OCR rows can have new IDs even when their translation came from cache.
        static (string, string) Key(DisplaySegment s) => (string.Join(" ", s.Words.Select(w => w.Text)), s.Translation);
        var liveIds = live.Select(s => s.Id).ToHashSet();
        var previous = reading.Where(s => !liveIds.Contains(s.Id)).GroupBy(Key)
            .ToDictionary(g => g.Key, g => new Queue<string>(g.Select(s => s.Id)));
        var merged = new List<DisplaySegment>(reading);
        foreach (var segment in live)
        {
            if (pinnedIds.Contains(segment.Id)) continue;
            var key = Key(segment);
            if (previous.TryGetValue(key, out var copies) && copies.TryDequeue(out var pinnedId))
            {
                if (hover?.SegmentId == segment.Id) hover = hover with { SegmentId = pinnedId };
            }
            else merged.Add(segment);
        }
        return merged;
    }

    public void Render(Viewport viewport, HoverMark? hover) => Render(viewport, hover, pendingHover: false);

    internal void Render(Viewport viewport, HoverMark? hover, bool pendingHover)
    {
        if (ReferenceEquals(viewport, lastViewport) && hover == lastHover) return;
        bool newPage = lastViewport?.Segments.FirstOrDefault()?.Id != viewport.Segments.FirstOrDefault()?.Id;

        int index = 0;
        var visible = new HashSet<string>();
        Row? focused = null;
        double removedHeight = 0;
        var segments = appearance.KeepHistory ? history.Merge(viewport, ref hover)
            : ReadingSegments(viewport.Segments, ref hover, out removedHeight);
        double offset = Reader.VerticalOffset;
        var displayed = new List<DisplaySegment>(segments.Count);
        foreach (var segment in segments)
        {
            if (string.IsNullOrWhiteSpace(segment.Translation) || !visible.Add(segment.Id)) continue;
            displayed.Add(segment);
            if (!rows.TryGetValue(segment.Id, out var row))
            {
                var block = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 8) };
                AutomationProperties.SetLiveSetting(block, AutomationLiveSetting.Polite);
                rows.Add(segment.Id, row = new(block));
            }
            if (index >= Lines.Children.Count || Lines.Children[index] != row.Block)
            {
                Lines.Children.Remove(row.Block);
                Lines.Children.Insert(index, row.Block);

            }
            index++;
            var mark = OverlayText.Normalize(segment.Id, segment.Translation, hover);
            if (row.Text != segment.Translation || row.Mark != mark)
            {
                bool changed = row.Text != segment.Translation;

                Write(row, segment.Translation, mark);
                if (changed && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                    UIElementAutomationPeer.CreatePeerForElement(row.Block)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
            if (mark is not null) focused = row;
        }
        foreach (var id in rows.Keys.Where(id => !visible.Contains(id)).ToArray())
        {
            Lines.Children.Remove(rows[id].Block);
            rows.Remove(id);

        }
        shown = displayed;
        lastViewport = viewport;
        lastHover = focused?.Mark;
        UpdateStatus();

        if (removedHeight > 0) Reader.ScrollToVerticalOffset(Math.Max(0, offset - removedHeight));
        if (focused?.Highlight is not null)
            ScheduleReveal();
        else
        {
            CancelReveal();
            if (!appearance.KeepHistory && !pendingHover && !IsReading && newPage && !IsMouseOver && !IsMouseCaptured)
                Reader.ScrollToTop();
        }
    }

    private static void Write(Row row, string text, HoverMark? mark)
    {
        row.Text = text;
        row.Mark = mark;
        row.Highlight = null;
        row.Block.Inlines.Clear();
        AutomationProperties.SetName(row.Block, text);
        if (mark is null) { row.Block.Inlines.Add(new Run(text)); return; }
        if (mark.TargetStart > 0) row.Block.Inlines.Add(new Run(text[..mark.TargetStart]));
        var highlight = new Run(text.Substring(mark.TargetStart, mark.TargetLength))
            { FontWeight = FontWeights.Bold, TextDecorations = TextDecorations.Underline };
        highlight.SetResourceReference(TextElement.BackgroundProperty, "Mark");
        highlight.SetResourceReference(TextElement.ForegroundProperty, "OnMark");
        row.Block.Inlines.Add(highlight);
        row.Highlight = highlight;
        int end = mark.TargetStart + mark.TargetLength;
        if (end < text.Length) row.Block.Inlines.Add(new Run(text[end..]));
    }
}
