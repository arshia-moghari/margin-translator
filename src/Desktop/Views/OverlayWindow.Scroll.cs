using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Margin.Desktop.Views;

public partial class OverlayWindow
{
    private bool rendering, measureTarget;
    private Run? movingTo;
    private TimeSpan? motionStart;
    private double startOffset, endOffset, durationMs;

    private void ScheduleReveal()
    {
        if (lastHover is null || !IsVisible || IsMouseCaptured) return;
        measureTarget = true;
        if (rendering) return;
        rendering = true;
        CompositionTarget.Rendering += RevealFrame;
    }

    private void CancelReveal()
    {
        if (rendering) CompositionTarget.Rendering -= RevealFrame;
        rendering = measureTarget = false;
        movingTo = null;
        motionStart = null;
    }

    private void RevealFrame(object? sender, EventArgs args)
    {
        if (lastHover is null || !rows.TryGetValue(lastHover.SegmentId, out var row) ||
            row.Highlight is not { } run || !IsVisible)
        {
            CancelReveal();
            return;
        }
        var now = ((RenderingEventArgs)args).RenderingTime;
        if (measureTarget)
        {
            if (!row.Block.IsArrangeValid || !Reader.IsArrangeValid) return;
            var first = run.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            var last = run.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            if (first.IsEmpty || last.IsEmpty || Reader.ViewportHeight <= 0) { CancelReveal(); return; }
            double view = Reader.ViewportHeight, current = Reader.VerticalOffset;
            // A phrase may already be visible while the beginning of its sentence
            // is clipped. Measure the actual wrapped row after applying emphasis.
            double top = row.Block.TranslatePoint(new Point(), Lines).Y;
            double bottom = top + row.Block.ActualHeight;
            if (bottom - top > view)
            {
                top += first.Top;
                bottom = top + last.Bottom - first.Top;
                if (bottom - top > view) bottom = top + Math.Min(first.Height, view);
            }
            double padding = Math.Min(12, Math.Max(0, (view - (bottom - top)) / 2));
            double desired = top < current ? top - padding
                : bottom > current + view ? bottom + padding - view : current;
            desired = Math.Clamp(desired, 0, Reader.ScrollableHeight);
            measureTarget = false;
            if (movingTo != run || Math.Abs(desired - endOffset) > .5 || motionStart is null)
            {
                if ((top >= current && bottom <= current + view) || Math.Abs(desired - current) <= 1)
                {
                    CancelReveal();
                    return;
                }
                movingTo = run;
                startOffset = current;
                endOffset = desired;
                durationMs = Math.Clamp(160 + Math.Abs(desired - current) * .1, 180, 340);
                motionStart = now;
            }
        }
        double progress = SystemParameters.ClientAreaAnimation
            ? Math.Clamp((now - motionStart!.Value).TotalMilliseconds / durationMs, 0, 1) : 1;
        // Ease out from the actual scroll position. A new match replaces this motion.
        Reader.ScrollToVerticalOffset(endOffset + (startOffset - endOffset) * Math.Pow(1 - progress, 3));
        if (progress >= 1) CancelReveal();
    }
}
