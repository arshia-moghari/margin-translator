using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Margin.Desktop.Themes;
using Margin.Desktop.ViewModels;
using Margin.Contracts;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using Margin.Voice;

namespace Margin.Desktop.Views;

internal sealed record CaptionPlacement(PixelRect Bounds);

internal sealed class CaptionWindow : Window
{
    private readonly TextBlock text = new() { TextWrapping = TextWrapping.Wrap, FontSize = 22 };
    private readonly TextBlock status = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ScrollViewer reader = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Border surface = new() { CornerRadius = new(9), BorderThickness = new(1) };
    private OverlayAppearance appearance = new();
    internal readonly Button ToggleCaptions = new();
    internal readonly Button ClearCaptions = new() { Content = "Clear" };
    private readonly CaptionBuffer buffer = new();
    private readonly DispatcherTimer silence = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly string appName;
    private bool closeOnly;
    internal event Action? ToggleRequested;
    internal event Action? ClearRequested;

    internal CaptionWindow(string app, string target)
    {
        appName = app;
        Title = "Margin voice captions";
        Width = Math.Min(700, SystemParameters.WorkArea.Width);
        Height = 146;
        MinWidth = 250; MinHeight = 100;
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Bottom - Height - 18;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; ResizeMode = ResizeMode.CanResize;
        Topmost = true; ShowActivated = false; ShowInTaskbar = false;
        _ = new Palette(this);
        Background = Brushes.Transparent;
        SetResourceReference(ForegroundProperty,"Ink");
        var panel = new DockPanel();
        var header = new DockPanel { Cursor = Cursors.SizeAll };
        var bar = new Border { Child = header, Padding = new(12,5,8,5), CornerRadius = new(8,8,0,0) };
        bar.SetResourceReference(Border.BackgroundProperty,"Card");
        status.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
        foreach (var button in new[] { ToggleCaptions, ClearCaptions })
        {
            button.SetResourceReference(StyleProperty,"MarginButton");
            button.FontSize = 12; button.MinHeight = 24;
            button.Padding = new(7,2,7,2); button.Margin = new(5,0,0,0);
            button.Cursor = Cursors.Hand;
            DockPanel.SetDock(button,Dock.Right);
            header.Children.Add(button);
        }
        AutomationProperties.SetAutomationId(ToggleCaptions,"ToggleCaptionStream");
        AutomationProperties.SetAutomationId(ClearCaptions,"ClearCaptions");
        AutomationProperties.SetName(ClearCaptions,"Clear voice captions");
        ToggleCaptions.Click += (_, _) => { if (closeOnly) Close(); else ToggleRequested?.Invoke(); };
        ClearCaptions.Click += (_, _) => ClearRequested?.Invoke();
        var grip = new TextBlock { Text = "⠿", Margin = new(0,0,9,0), VerticalAlignment = VerticalAlignment.Center };
        grip.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        header.Children.Add(grip); header.Children.Add(status);
        header.ToolTip = "Drag to move captions";
        header.MouseLeftButtonDown += (_, e) => { if (!e.Handled && !ToggleCaptions.IsMouseOver && !ClearCaptions.IsMouseOver) DragMove(); };
        DockPanel.SetDock(bar,Dock.Top); panel.Children.Add(bar);
        text.FlowDirection = target is "ar" or "fa" or "he" or "ur" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        AutomationProperties.SetName(text,"Translated captions");
        AutomationProperties.SetLiveSetting(text,AutomationLiveSetting.Polite);
        reader.SetResourceReference(StyleProperty,"MarginVerticalReader");
        reader.Margin = new(14,5,14,10);
        reader.Content = text; panel.Children.Add(reader);
        var grid = new Grid();
        grid.Children.Add(panel);
        var resize = new Thumb { Width = 17, Height = 17, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.SizeNWSE, ToolTip = "Drag to resize captions", Focusable = false };
        resize.SetResourceReference(StyleProperty,"CaptionResizeGrip");
        resize.DragDelta += (_, e) => { Width = Math.Max(MinWidth, ActualWidth + e.HorizontalChange); Height = Math.Max(MinHeight, ActualHeight + e.VerticalChange); };
        grid.Children.Add(resize);
        surface.SetResourceReference(Border.BorderBrushProperty,"Line");
        surface.Child = grid; Content = surface;
        SourceInitialized += (_, _) => ApplyAppearance(appearance);
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        silence.Tick += (_,_) =>
        {
            silence.Stop();
            buffer.Expire();
            if (appearance.SubtitleMode) RenderText();
        };
        Closed += (_,_) => silence.Stop();
        reader.SizeChanged += (_,_) => { if (appearance.SubtitleMode) reader.ScrollToEnd(); };
        SetPaused(false);
    }

    internal void RestorePlacement(CaptionPlacement? saved)
    {
        if (saved?.Bounds is not { Width: >= 180, Height: >= 80 } bounds ||
            !ScreenPlacement.Monitors().Any(m => SelectionGeometry.Fits(bounds,m))) return;
        SourceInitialized += (_, _) => ScreenPlacement.Place(this,bounds);
    }

    internal CaptionPlacement? ReadPlacement() => ScreenPlacement.Bounds(this) is { } bounds ? new(bounds) : null;

    internal bool ApplyAppearance(OverlayAppearance value)
    {
        bool modeChanged = appearance.SubtitleMode != value.SubtitleMode;
        appearance = value;
        text.FontFamily = new FontFamily(value.Font);
        text.FontSize = value.FontSizePoints * 96d/72;
        text.Foreground = value.TextBrush;
        surface.Background = value.SurfaceBrush;
        var ink = ((SolidColorBrush)value.TextBrush).Color;
        text.Effect = value.BackgroundOpacity < 60 && !SystemParameters.HighContrast
            ? new DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Color = ink.R+ink.G+ink.B < 300 ? Colors.White : Colors.Black }
            : null;
        text.LineHeight = Math.Ceiling(text.FontFamily.LineSpacing * text.FontSize);
        text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        reader.MaxHeight = value.SubtitleMode ? text.LineHeight * 2 : double.PositiveInfinity;
        reader.VerticalAlignment = value.SubtitleMode ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        reader.VerticalScrollBarVisibility = value.SubtitleMode ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;
        if (modeChanged && !closeOnly) RenderText();
        bool rtl = text.FlowDirection == FlowDirection.RightToLeft;
        text.TextAlignment = value.Alignment switch {
            "Center" => TextAlignment.Center, "Left" when rtl => TextAlignment.Right,
            "Right" when !rtl => TextAlignment.Right, _ => TextAlignment.Left
        };
        var handle = new WindowInteropHelper(this).Handle;
        return handle == 0 || ScreenPlacement.SetOverlaySharing(handle,value.ShareOverlay);
    }

    internal void ShowPreview()
    {
        status.Text = "Caption preview";
        SetCloseOnly();
        text.Text = "The next train to Stockholm leaves in ten minutes.";
    }
    internal string CaptionText => text.Text;
    internal ScrollViewer Reader => reader;

    internal void SetPaused(bool paused)
    {
        silence.Stop();
        status.Text = appName + (paused ? " · Paused" : " · Connecting…");
        ToggleCaptions.IsEnabled = ClearCaptions.IsEnabled = true;
        ToggleCaptions.SetResourceReference(StyleProperty, paused ? "MarginPrimary" : "MarginButton");
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        var glyph = new System.Windows.Shapes.Path { Data = Geometry.Parse(paused ? "M0,0 L8,5 L0,10 Z" : "M0,0 H8 V8 H0 Z"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new(0,0,5,0) };
        glyph.SetBinding(System.Windows.Shapes.Shape.FillProperty, new System.Windows.Data.Binding("Foreground") { Source = ToggleCaptions });
        content.Children.Add(glyph);
        content.Children.Add(new TextBlock { Text = paused ? "Start" : "Stop" });
        ToggleCaptions.Content = content;
        ToggleCaptions.ToolTip = paused ? "Resume captions from live audio" : "Stop listening and keep this window open";
        AutomationProperties.SetName(ToggleCaptions, paused ? "Start voice captions" : "Stop voice captions");
        ClearCaptions.ToolTip = paused ? "Clear captions" : "Clear captions and restart from live audio";
    }

    internal void Busy()
    {
        silence.Stop();
        ToggleCaptions.IsEnabled = ClearCaptions.IsEnabled = false;
        status.Text = appName + " · Stopping…";
    }

    internal void ClearText()
    {
        silence.Stop();
        buffer.Clear();
        RenderText();
    }

    internal void StartNewUtterance()
    {
        buffer.Break();
        RenderText();
    }

    internal void Update(CaptionUpdate value, string app)
    {
        status.Text = app + " · Listening";
        if (value.Change == CaptionChange.Listening) return;
        buffer.Update(value);
        RenderText();
        silence.Stop();
        silence.Start();
    }

    private void RenderText()
    {
        text.Text = appearance.SubtitleMode ? buffer.Subtitle.TrimEnd() : buffer.Transcript;
        reader.ScrollToEnd();
    }
    internal void Fail(string message)
    {
        status.Text = "Captions stopped";
        SetCloseOnly();
        reader.MaxHeight = double.PositiveInfinity;
        reader.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        text.Text = message;
        reader.ScrollToTop();
    }
    private void SetCloseOnly()
    {
        silence.Stop();
        closeOnly = true;
        ClearCaptions.Visibility = Visibility.Collapsed;
        ToggleCaptions.IsEnabled = true;
        ToggleCaptions.Content = "Close";
        ToggleCaptions.ToolTip = "Close this window";
        AutomationProperties.SetName(ToggleCaptions,"Close caption window");
    }
}
