using System.Runtime.InteropServices;
using Margin.Contracts;

namespace Margin.Capture;

internal readonly record struct MonitorArea(nint Handle, PixelRect Bounds)
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }

    [DllImport("user32.dll")] private static extern nint MonitorFromRect(in Rect rect, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    public static MonitorArea From(PixelRect input)
    {
        if (input.Width <= 0 || input.Height <= 0) throw new ArgumentException("Choose a source region with a positive width and height.");
        var rect = new Rect { Left = input.X, Top = input.Y, Right = checked(input.X + input.Width), Bottom = checked(input.Y + input.Height) };
        var handle = MonitorFromRect(in rect, 0);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (handle == 0 || !GetMonitorInfo(handle, ref info) || rect.Left < info.Monitor.Left ||
            rect.Top < info.Monitor.Top || rect.Right > info.Monitor.Right || rect.Bottom > info.Monitor.Bottom)
            throw new InvalidOperationException("Choose a source region entirely inside one connected monitor.");
        return new(handle, new(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right - info.Monitor.Left, info.Monitor.Bottom - info.Monitor.Top));
    }
}
