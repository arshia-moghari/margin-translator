using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Margin.Contracts;

namespace Margin.Desktop.Views;

internal static class ScreenPlacement
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    private delegate bool MonitorCallback(nint handle, nint hdc, ref NativeRect rect, nint data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorCallback callback, nint data);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetStyle(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetStyle(nint hwnd, int index, nint style);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);

    internal static PixelRect? Bounds(Window window) =>
        GetWindowRect(new WindowInteropHelper(window).Handle, out var r)
            ? new PixelRect(r.Left, r.Top, r.Right-r.Left, r.Bottom-r.Top) : null;

    internal static IReadOnlyList<PixelRect> Monitors()
    {
        List<PixelRect> rectangles = [];
        bool Add(nint handle, nint hdc, ref NativeRect rect, nint data)
        {
            rectangles.Add(new(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top));
            return true;
        }
        EnumDisplayMonitors(0, 0, Add, 0);
        return rectangles.OrderBy(r => r.X).ThenBy(r => r.Y).ToArray();
    }

    internal static void Place(Window window, PixelRect rect)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != 0)
            SetWindowPos(hwnd, -1, rect.X, rect.Y, rect.Width, rect.Height, 0x0010); // HWND_TOPMOST, SWP_NOACTIVATE
    }

    internal static void ConfigureOverlay(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        const int extendedStyle = -20;
        const int noActivate = 0x08000000, transparent = 0x20, toolWindow = 0x80;
        SetStyle(hwnd, extendedStyle, (GetStyle(hwnd, extendedStyle) & ~transparent) | noActivate | toolWindow);
    }

    internal static bool SetOverlaySharing(nint hwnd, bool share) => SetWindowDisplayAffinity(hwnd, share ? 0u : 0x11u);

    internal static void ExcludeSetupDuringCapture(Window window, bool capture)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != 0) SetWindowDisplayAffinity(hwnd, capture ? 0x11u : 0u);
    }
}
