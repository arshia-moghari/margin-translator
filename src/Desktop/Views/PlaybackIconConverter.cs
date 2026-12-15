using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Margin.Desktop.Views;

public sealed class PlaybackIconConverter : IValueConverter
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, out nint large, nint small, uint count);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    private static readonly Dictionary<string,BitmapSource> Icons = new(StringComparer.OrdinalIgnoreCase);

    internal static BitmapSource? Load(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        if (Icons.TryGetValue(path, out var cached)) return cached;
        nint icon = 0;
        try
        {
            if (ExtractIconEx(path, 0, out icon, 0, 1) != 1 || icon == 0) return null;
            var bitmap = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            if (Icons.Count >= 128) Icons.Clear();
            return Icons[path] = bitmap;
        }
        catch (Exception ex) when (ex is Win32Exception or COMException or ArgumentException or IOException or NotSupportedException)
        { return null; }
        finally { if (icon != 0) DestroyIcon(icon); }
    }

    public object? Convert(object value, Type type, object parameter, CultureInfo culture) => Load(value as string);
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => Binding.DoNothing;
}
