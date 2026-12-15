using System.IO;
using System.Windows;
using System.Windows.Media;

namespace Margin.Desktop.ViewModels;

public sealed record OverlayAppearance(string Font = "Segoe UI", string Alignment = "Automatic",
    string TextColor = "White", string BackColor = "Graphite", int BackgroundOpacity = 100 - OverlayAppearance.DefaultTransparency, int FontSizePoints = OverlayAppearance.DefaultSize,
    bool ShareOverlay = false, bool KeepHistory = false, bool WordHover = false, bool SubtitleMode = false)
{
    internal const int DefaultSize = 15;
    internal const int DefaultTransparency = 15;
    // Keep the stored unit unchanged so upgrading doesn't invert an existing user's background.
    internal int BackgroundTransparency => 100 - BackgroundOpacity;
    internal static readonly int[] TextSizes = [10, 12, 14, 15, 16, 18, 20, 24, 28, 32, 36];
    internal static readonly string[] Fonts = ["Segoe UI", "Tahoma", "Arial", "Georgia", "Times New Roman", "Consolas"];
    internal static readonly string[] Alignments = ["Automatic", "Left", "Center", "Right"];
    internal static readonly string[] Colors = ["White", "Graphite", "Black", "Ivory", "Gold", "SkyBlue", "Silver", "MidnightBlue", "DarkSlateGray"];

    internal Brush TextBrush => SystemParameters.HighContrast ? SystemColors.WindowTextBrush : BrushFor(TextColor, 100);
    internal Brush SurfaceBrush => SystemParameters.HighContrast ? SystemColors.WindowBrush : BrushFor(BackColor, BackgroundOpacity);
    private static Brush BrushFor(string name, int percent)
    {
        var color = name == "Graphite" ? Color.FromRgb(25, 34, 36) : (Color)ColorConverter.ConvertFromString(name);
        color.A = (byte)Math.Round(255 * percent / 100d);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    internal static OverlayAppearance Load(string directory, string file = "overlay-appearance.json", OverlayAppearance? defaults = null)
    {
        var value = SessionPreferences.Read<OverlayAppearance>(Path.Combine(directory, file));
        if (value is not null && Fonts.Contains(value.Font) && Alignments.Contains(value.Alignment)
            && Colors.Contains(value.TextColor) && Colors.Contains(value.BackColor) && value.BackgroundOpacity is >= 0 and <= 100)
            return TextSizes.Contains(value.FontSizePoints) ? value : value with { FontSizePoints = DefaultSize };
        return defaults ?? new();
    }
}
