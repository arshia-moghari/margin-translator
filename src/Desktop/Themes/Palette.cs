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
        new("Paper", "#EEF2F4", "#151C24", SystemColors.WindowBrushKey),
        new("Card", "#FFFFFF", "#1D2732", SystemColors.WindowBrushKey),
        new("Ink", "#192A37", "#EDF4F7", SystemColors.WindowTextBrushKey),
        new("Muted", "#506473", "#ADC0CE", SystemColors.WindowTextBrushKey),
        new("Line", "#D3DDE3", "#374450", SystemColors.WindowTextBrushKey),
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
        new("Forest", "#213843", "#213743", SystemColors.WindowBrushKey),
        new("OnForest", "#F3FBFC", "#F3FBFC", SystemColors.WindowTextBrushKey),
        new("Leaf", "#12685F", "#8FE6D3", SystemColors.WindowTextBrushKey),
        new("Wash", "#DDEEEB", "#28433F", SystemColors.HighlightBrushKey),
        new("SelectedText", "#124E48", "#B1F7E5", SystemColors.HighlightTextBrushKey),
        new("Mark", "#B0E8DC", "#34645B", SystemColors.HighlightBrushKey),
        new("OnMark", "#113B34", "#FFFFFF", SystemColors.HighlightTextBrushKey)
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
