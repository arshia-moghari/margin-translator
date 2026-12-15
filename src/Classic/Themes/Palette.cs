using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Windows.UI.ViewManagement;

namespace Margin.Desktop.Themes;

internal sealed class Palette : IDisposable
{
    private readonly Window window;
    private readonly UISettings settings = new();
    private readonly ResourceDictionary brushes;
    private static ResourceDictionary? shared;
    private readonly record struct Tone(string Key, string Light, string Dark, ResourceKey Contrast);
    private static readonly Tone[] Tones =
    [
        new("Paper", "#F5F5EF", "#1A201D", SystemColors.WindowBrushKey),
        new("Card", "#FDFDF9", "#222A26", SystemColors.WindowBrushKey),
        new("Ink", "#192C24", "#E8F0E7", SystemColors.WindowTextBrushKey),
        new("Muted", "#506258", "#B6C5BB", SystemColors.WindowTextBrushKey),
        new("Line", "#CBD4CA", "#45564B", SystemColors.ActiveBorderBrushKey),
        new("Edge", "#91A3AE", "#657888", SystemColors.WindowTextBrushKey),
        new("Input", "#F8FAFB", "#263340", SystemColors.WindowBrushKey),
        new("MenuSurface", "#FFFFFF", "#263340", SystemColors.WindowBrushKey),
        new("MenuText", "#192A37", "#EDF4F7", SystemColors.WindowTextBrushKey),
        new("Hover", "#E1EDF0", "#354A57", SystemColors.HighlightBrushKey),
        new("HoverText", "#192A37", "#EDF4F7", SystemColors.HighlightTextBrushKey),
        new("Press", "#CDDEE3", "#405661", SystemColors.HighlightBrushKey),
        new("Accent", "#116A63", "#82DDCB", SystemColors.HighlightBrushKey),
        new("OnAccent", "#FFFFFF", "#0A302B", SystemColors.HighlightTextBrushKey),
        new("AccentHover", "#0C5751", "#A2EDDE", SystemColors.HighlightBrushKey),
        new("AccentPress", "#094B48", "#6CC6B6", SystemColors.HighlightBrushKey),
        new("Focus", "#087970", "#86EFE0", SystemColors.HighlightBrushKey),
        new("Forest", "#163D32", "#153A30", SystemColors.WindowBrushKey),
        new("OnForest", "#FAFFF6", "#FAFFF6", SystemColors.WindowTextBrushKey),
        new("Mint", "#B8E5B9", "#B8E5B9", SystemColors.HighlightBrushKey),
        new("Leaf", "#245641", "#B4DEB5", SystemColors.HighlightBrushKey),
        new("Wash", "#E0EDDF", "#294235", SystemColors.ControlBrushKey),
        new("SelectedText", "#124E48", "#B1F7E5", SystemColors.HighlightTextBrushKey),
        new("Mark", "#CDE9A5", "#466A38", SystemColors.HighlightBrushKey),
        new("OnMark", "#182C14", "#FFFFFF", SystemColors.HighlightTextBrushKey)
    ];

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, uint size);

    public Palette(Window window)
    {
        this.window = window;
        if (shared is null)
        {
            string assembly = typeof(Palette).Assembly.GetName().Name!;
            shared = new ResourceDictionary { Source = new Uri($"/{assembly};component/Themes/Controls.xaml", UriKind.Relative) };
            Application.Current.Resources.MergedDictionaries.Add(shared);
        }
        brushes = shared;
        Update();
        settings.ColorValuesChanged += ColorsChanged;
        SystemParameters.StaticPropertyChanged += ParametersChanged;
        window.SourceInitialized += (_, _) => UpdateCaption();
        window.Closed += (_, _) => Dispose();
    }

    private void ColorsChanged(UISettings sender, object args) => ScheduleUpdate();
    private void ParametersChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) => ScheduleUpdate();
    private void ScheduleUpdate()
    {
        if (!window.Dispatcher.HasShutdownStarted) window.Dispatcher.InvokeAsync(Update);
    }
    private bool Dark()
    {
        var color = settings.GetColorValue(UIColorType.Background);
        return color.R + color.G + color.B < 384;
    }
    private void Update()
    {
        bool dark = Dark();
        foreach (var tone in Tones)
        {
            if (SystemParameters.HighContrast)
                brushes[tone.Key] = (Brush)Application.Current.FindResource(tone.Contrast);
            else
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? tone.Dark : tone.Light));
                brush.Freeze();
                brushes[tone.Key] = brush;
            }
        }
        UpdateCaption();
    }
    private void UpdateCaption()
    {
        if (window.WindowStyle == WindowStyle.None) return;
        nint handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        int dark = Dark() ? 1 : 0;
        int color = -1;
        if (!SystemParameters.HighContrast && brushes["Paper"] is SolidColorBrush paper)
            color = paper.Color.R | (paper.Color.G << 8) | (paper.Color.B << 16);
        DwmSetWindowAttribute(handle, 20, ref dark, 4);
        DwmSetWindowAttribute(handle, 35, ref color, 4);
    }
    public void Dispose()
    {
        settings.ColorValuesChanged -= ColorsChanged;
        SystemParameters.StaticPropertyChanged -= ParametersChanged;
    }
}
