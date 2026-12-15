using System.Windows;
using System.Windows.Input;
using Margin.Contracts;
using Margin.Desktop.ViewModels;

namespace Margin.Desktop.Views;

public partial class OverlayWindow
{
    [Flags]
    private enum Handle { None = 0, Move = 1, Left = 2, Right = 4, Top = 8, Bottom = 16 }
    private Handle drag;
    private Point origin;
    private PixelRect initial;
    private IReadOnlyList<PixelRect> displays = [];

    private Handle Hit(Point p)
    {
        const double edge = 6, corner = 15;
        bool nearCorner = (p.X < corner || p.X >= ActualWidth - corner) &&
                          (p.Y < corner || p.Y >= ActualHeight - corner);
        double band = nearCorner ? corner : edge;
        var horizontal = p.X < band ? Handle.Left : p.X >= ActualWidth - band ? Handle.Right : Handle.None;
        var vertical = p.Y < band ? Handle.Top : p.Y >= ActualHeight - band ? Handle.Bottom : Handle.None;
        if ((horizontal | vertical) != Handle.None) return horizontal | vertical;
        if (FollowSource.IsMouseOver || ClearHistory.IsMouseOver || TranslationToggle.IsMouseOver) return Handle.None;
        return p.Y < Header.ActualHeight + Surface.BorderThickness.Top ? Handle.Move : Handle.None;
    }

    private void EnablePointerEditing()
    {
        AddHandler(Mouse.QueryCursorEvent, new QueryCursorEventHandler((_, e) =>
        {
            var handle = drag == Handle.None ? Hit(e.GetPosition(this)) : drag;
            if (handle == Handle.None) return;
            e.Cursor = handle switch
            {
                Handle.Move => Cursors.SizeAll,
                Handle.Top or Handle.Bottom => Cursors.SizeNS,
                Handle.Right or Handle.Left => Cursors.SizeWE,
                (Handle.Left | Handle.Top) or (Handle.Right | Handle.Bottom) => Cursors.SizeNWSE,
                _ => Cursors.SizeNESW
            };
            e.Handled = true;
        }), handledEventsToo: true);
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            var point = e.GetPosition(this);
            var handle = Hit(point);
            if (handle == Handle.None || !CaptureMouse()) return;
            drag = handle;
            origin = PointToScreen(point);
            initial = output;
            displays = ScreenPlacement.Monitors();
            e.Handled = true;
        };
        PreviewMouseMove += (_, e) =>
        {
            if (drag == Handle.None) return;
            UpdateDrag(PointToScreen(e.GetPosition(this)));
            e.Handled = true;
        };
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (drag == Handle.None) return;
            UpdateDrag(PointToScreen(e.GetPosition(this)));
            ReleaseMouseCapture();
            e.Handled = true;
        };
        LostMouseCapture += (_, _) => drag = Handle.None;
    }

    private void UpdateDrag(Point point)
    {
        int dx = (int)Math.Round(point.X - origin.X), dy = (int)Math.Round(point.Y - origin.Y);
        PixelRect next;
        if (drag == Handle.Move)
        {
            var monitor = displays.FirstOrDefault(m => m.Contains((int)point.X, (int)point.Y));
            if (monitor.Width == 0) return;
            var fitted = initial with { Width = Math.Min(initial.Width, monitor.Width), Height = Math.Min(initial.Height, monitor.Height) };
            next = SelectionGeometry.Move(fitted, monitor, dx, dy);
        }
        else
        {
            var monitor = displays.FirstOrDefault(m => SelectionGeometry.Fits(initial, m));
            if (monitor.Width == 0) return;
            int left = initial.X, top = initial.Y, right = initial.Right, bottom = initial.Bottom;
            if (drag.HasFlag(Handle.Left)) left = Math.Clamp(left + dx, monitor.X, right - SelectionGeometry.MinimumOutputWidth);
            if (drag.HasFlag(Handle.Right)) right = Math.Clamp(right + dx, left + SelectionGeometry.MinimumOutputWidth, monitor.Right);
            if (drag.HasFlag(Handle.Top)) top = Math.Clamp(top + dy, monitor.Y, bottom - SelectionGeometry.MinimumOutputHeight);
            if (drag.HasFlag(Handle.Bottom)) bottom = Math.Clamp(bottom + dy, top + SelectionGeometry.MinimumOutputHeight, monitor.Bottom);
            next = new(left, top, right - left, bottom - top);
        }
        if (next == output) return;
        Place(next);
        AreaEdited?.Invoke(next);
    }
}
