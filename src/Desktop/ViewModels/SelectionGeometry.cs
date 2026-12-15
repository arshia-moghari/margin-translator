using Margin.Contracts;

namespace Margin.Desktop.ViewModels;

public static class SelectionGeometry
{
    internal const int MinimumOutputWidth = 144, MinimumOutputHeight = 88;
    public static bool Fits(PixelRect rect, PixelRect monitor) =>
        rect.Width > 0 && rect.Height > 0 && rect.X >= monitor.X && rect.Y >= monitor.Y &&
        (long)rect.X + rect.Width <= monitor.Right && (long)rect.Y + rect.Height <= monitor.Bottom;

    public static PixelRect Initial(PixelRect monitor)
    {
        int width = Math.Max(1, monitor.Width / 2);
        int height = Math.Max(1, monitor.Height / 3);
        return new(monitor.X + (monitor.Width - width) / 2, monitor.Y + (monitor.Height - height) / 2, width, height);
    }

    public static PixelRect Drag(PixelRect monitor, int x1, int y1, int x2, int y2)
    {
        x1 = Math.Clamp(x1, monitor.X, monitor.Right);
        x2 = Math.Clamp(x2, monitor.X, monitor.Right);
        y1 = Math.Clamp(y1, monitor.Y, monitor.Bottom);
        y2 = Math.Clamp(y2, monitor.Y, monitor.Bottom);
        return new(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
    }

    public static (PixelRect Input, PixelRect Output) Defaults(PixelRect monitor)
    {
        int split = monitor.Width * 2 / 3;
        int height = Math.Max(1, monitor.Height / 2);
        int y = monitor.Y + (monitor.Height - height) / 2;
        return (new(monitor.X, y, split, height), new(monitor.X + split, y, monitor.Width - split, height));
    }

    public static PixelRect Move(PixelRect rect, PixelRect monitor, int dx, int dy) =>
        rect with { X = Math.Clamp(rect.X + dx, monitor.X, monitor.Right - rect.Width),
                    Y = Math.Clamp(rect.Y + dy, monitor.Y, monitor.Bottom - rect.Height) };

    public static PixelRect Resize(PixelRect rect, PixelRect monitor, int dx, int dy) =>
        rect with { Width = Math.Clamp(rect.Width + dx, 1, monitor.Right - rect.X),
                    Height = Math.Clamp(rect.Height + dy, 1, monitor.Bottom - rect.Y) };

    public static string? Error(PixelRect rect, bool output, PixelRect? other)
    {
        if (rect.Width < (output ? MinimumOutputWidth : 12) || rect.Height < (output ? MinimumOutputHeight : 12))
            return output ? "Make the translation area at least 144 × 88 pixels." : "Make the source area at least 12 × 12 pixels.";
        return null;
    }
}
