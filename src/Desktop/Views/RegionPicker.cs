using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Margin.Contracts;
using Margin.Desktop.Themes;
using Margin.Desktop.ViewModels;

namespace Margin.Desktop.Views;

internal sealed class RegionPicker(bool isOutput, PixelRect? existing, PixelRect? other)
{
    private readonly bool output = isOutput;
    private readonly PixelRect? reserved = other;
    private readonly List<Pane> panes = [];
    private readonly DispatcherFrame frame = new();
    private PixelRect? result;
    private Pane? active;

    public PixelRect? Pick(Action? onShown = null)
    {
        try
        {
            foreach (var monitor in ScreenPlacement.Monitors())
            {
                var pane = new Pane(this, monitor, existing is { } rect && SelectionGeometry.Fits(rect, monitor) ? rect : null);
                panes.Add(pane);
                pane.Show();
            }
            if (panes.Count == 0) throw new InvalidOperationException("No connected display.");
            Select(panes.Find(pane => existing is { } rect && SelectionGeometry.Fits(rect, pane.Monitor)) ?? panes[0]);
            onShown?.Invoke();
            Dispatcher.PushFrame(frame);
            return result;
        }
        finally
        {
            foreach (var pane in panes.Where(pane => pane.IsLoaded)) pane.Close();
        }
    }

    private void Select(Pane pane)
    {
        active = pane;
        pane.Activate();
        pane.Focus();
        foreach (var candidate in panes) candidate.Refresh();
    }
    private void Next(Pane current, bool reverse)
    {
        int next = (panes.IndexOf(current) + (reverse ? -1 : 1) + panes.Count) % panes.Count;
        Select(panes[next]);
    }
    private void Accept(Pane pane)
    {
        if (SelectionGeometry.Error(pane.Selection, output, reserved) is { } error)
        {
            pane.Detail(error);
            return;
        }
        result = pane.Selection;
        frame.Continue = false;
    }

    private sealed class Pane : Window
    {
        private readonly RegionPicker picker;
        private readonly Drawing drawing;
        private readonly TextBlock detail, instructions;
        private readonly Border help;
        private bool hasSelection, dragging, moving, changed;
        private int downX, downY;
        private Point dragStart;
        private PixelRect before;
        public PixelRect Monitor { get; }
        public PixelRect Selection { get; private set; }

        internal Pane(RegionPicker picker, PixelRect monitor, PixelRect? previous)
        {
            this.picker = picker;
            Monitor = monitor;
            Selection = previous ?? SelectionGeometry.Initial(monitor);
            hasSelection = previous.HasValue;
            Title = picker.output ? "Select translation area" : "Select source area";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Left = Top = -32000;
            Width = Height = 4;
            _ = new Palette(this);
            // A zero-alpha pixel in a layered HWND passes the click to the app below.
            var root = new Grid { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), Cursor = Cursors.Cross };
            drawing = new(this);
            root.Children.Add(drawing);
            var rows = new StackPanel();
            rows.Children.Add(new TextBlock { Text = Title, FontSize = 17, FontWeight = FontWeights.SemiBold });
            instructions = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new(0, 3, 0, 0) };
            rows.Children.Add(instructions);
            detail = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 5, 0, 0), FontWeight = FontWeights.SemiBold };
            AutomationProperties.SetLiveSetting(detail, System.Windows.Automation.AutomationLiveSetting.Polite);
            rows.Children.Add(detail);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 7, 0, 0) };
            var use = new Button { Content = "Use area", Padding = new(10, 4, 10, 4) };
            use.Click += (_, _) => { picker.Select(this); picker.Accept(this); };
            var cancel = new Button { Content = "Cancel", Padding = new(10, 4, 10, 4), Margin = new(6, 0, 0, 0) };
            cancel.Click += (_, _) => picker.frame.Continue = false;
            actions.Children.Add(use);
            actions.Children.Add(cancel);
            var movePanel = new Button { Content = "Move panel", Padding = new(10, 4, 10, 4), Margin = new(6, 0, 0, 0) };
            foreach (var button in new[] { use, cancel, movePanel })
                button.SetResourceReference(StyleProperty, "MarginButton");
            movePanel.Click += (_, _) => MovePanel();
            actions.Children.Add(movePanel);
            rows.Children.Add(actions);
            help = new()
            {
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                MaxWidth = 440, Margin = new(10), Padding = new(13, 9, 13, 10), CornerRadius = new(6), BorderThickness = new(1),
                Cursor = Cursors.Arrow, Child = rows
            };
            help.SetResourceReference(Border.BackgroundProperty, "Card");
            help.SetResourceReference(Border.BorderBrushProperty, "Line");
            SetResourceReference(ForegroundProperty, "Ink");
            root.Children.Add(help);
            Content = root;
            SourceInitialized += (_, _) => ScreenPlacement.Place(this, Monitor);
            Loaded += (_, _) => ScreenPlacement.Place(this, Monitor);
            DpiChanged += (_, _) => Dispatcher.InvokeAsync(() => ScreenPlacement.Place(this, Monitor));
            root.MouseLeftButtonDown += StartDrag;
            root.MouseMove += ContinueDrag;
            root.MouseLeftButtonUp += EndDrag;
            PreviewKeyDown += OnPickerKey;
            Closed += (_, _) => picker.frame.Continue = false;
        }

        private (int X, int Y) Physical(MouseEventArgs e)
        {
            var point = PointToScreen(e.GetPosition(this));
            return ((int)Math.Round(point.X), (int)Math.Round(point.Y));
        }

        private void StartDrag(object sender, MouseButtonEventArgs e)
        {
            if (help.IsMouseOver) return;
            var (x, y) = Physical(e);
            picker.Select(this);
            if (e.ClickCount == 2 && Selection.Contains(x, y)) { picker.Accept(this); return; }
            before = Selection;
            dragStart = e.GetPosition(this);
            moving = hasSelection && Selection.Contains(x, y) && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
            changed = false;
            downX = x;
            downY = y;
            if (hasSelection && !moving)
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                bool left = Math.Abs(x - before.X) <= 7 * dpi.DpiScaleX;
                bool right = Math.Abs(x - before.Right) <= 7 * dpi.DpiScaleX;
                bool top = Math.Abs(y - before.Y) <= 7 * dpi.DpiScaleY;
                bool bottom = Math.Abs(y - before.Bottom) <= 7 * dpi.DpiScaleY;
                if ((left || right) && (top || bottom))
                {
                    downX = left ? before.Right : before.X;
                    downY = top ? before.Bottom : before.Y;
                    moving = false;
                }
            }
            dragging = true;
            Mouse.Capture((IInputElement)sender);
            Refresh();
            e.Handled = true;
        }
        private void ContinueDrag(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            var (x, y) = Physical(e);
            var delta = e.GetPosition(this) - dragStart;
            if (!changed && Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            changed = true;
            Selection = moving ? SelectionGeometry.Move(before, Monitor, x - downX, y - downY)
                : SelectionGeometry.Drag(Monitor, downX, downY, x, y);
            Refresh();
        }
        private void EndDrag(object sender, MouseButtonEventArgs e)
        {
            if (!dragging) return;
            ContinueDrag(sender, e);
            dragging = false;
            hasSelection = Selection.Width > 0 && Selection.Height > 0;
            Mouse.Capture(null);
            Refresh();
        }
        private void OnPickerKey(object sender, KeyEventArgs e)
        {
            int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? 10 : 1;
            int dx = e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0;
            int dy = e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0;
            if (dx != 0 || dy != 0)
            {
                Selection = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? SelectionGeometry.Resize(Selection, Monitor, dx, dy)
                    : SelectionGeometry.Move(Selection, Monitor, dx, dy);
                hasSelection = true;
                Refresh();
                Detail(detail.Text, true);
            }
            else if (e.Key == Key.Escape) picker.frame.Continue = false;
            else if (e.Key == Key.Enter && Keyboard.FocusedElement is not Button) picker.Accept(this);
            else if (e.Key == Key.F6) picker.Next(this, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            else if (e.Key == Key.F2) MovePanel();
            else return;
            e.Handled = true;
        }
        private void MovePanel() => help.VerticalAlignment = help.VerticalAlignment == VerticalAlignment.Top ? VerticalAlignment.Bottom : VerticalAlignment.Top;

        internal void Refresh()
        {
            bool selected = picker.active == this;
            help.Visibility = dragging ? Visibility.Hidden : Visibility.Visible;
            instructions.Text = selected
                ? "Drag anywhere to redraw. Alt + drag to move. Drag a corner to resize. Arrows move · Shift + arrows resize. Enter accepts · Esc cancels · F2 moves this panel."
                    + (picker.panes.Count > 1 ? " F6 changes display." : "")
                : "Drag on this display to select an area.";
            Detail(selected ? $"{Selection.Width} × {Selection.Height} px   ·   X {Selection.X}   Y {Selection.Y}" : "");
            drawing.InvalidateVisual();
        }
        internal void Detail(string text, bool forceAnnouncement = false)
        {
            detail.Text = text;
            if ((forceAnnouncement || SelectionGeometry.Error(Selection, picker.output, picker.reserved) == text)
                && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                UIElementAutomationPeer.CreatePeerForElement(detail)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        private sealed class Drawing(Pane pane) : FrameworkElement
        {
            protected override void OnRender(DrawingContext dc)
            {
                var screen = new Rect(RenderSize);
                var backdrop = new SolidColorBrush(Color.FromArgb(95, 10, 20, 17));
                if (pane.picker.active != pane) { dc.DrawRectangle(backdrop, null, screen); return; }
                var rect = pane.Selection;
                var scale = VisualTreeHelper.GetDpi(this);
                Rect box = new((rect.X - pane.Monitor.X) / scale.DpiScaleX, (rect.Y - pane.Monitor.Y) / scale.DpiScaleY,
                    rect.Width / scale.DpiScaleX, rect.Height / scale.DpiScaleY);
                dc.DrawGeometry(backdrop, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(screen), new RectangleGeometry(box)));
                if (pane.picker.reserved is { } other && other.Intersects(pane.Monitor))
                {
                    var guide = new Pen(Brushes.LightSkyBlue, 2) { DashStyle = DashStyles.Dash };
                    dc.DrawRectangle(null, guide, new Rect((other.X - pane.Monitor.X) / scale.DpiScaleX,
                        (other.Y - pane.Monitor.Y) / scale.DpiScaleY, other.Width / scale.DpiScaleX, other.Height / scale.DpiScaleY));
                }
                var black = new Pen(Brushes.Black, 4);
                var white = new Pen(Brushes.White, 2);
                dc.DrawRectangle(null, black, box);
                dc.DrawRectangle(null, white, box);
                foreach (var corner in new[] { box.TopLeft, box.TopRight, box.BottomLeft, box.BottomRight })
                    dc.DrawRectangle(Brushes.White, new Pen(Brushes.Black, 1), new Rect(corner.X - 3, corner.Y - 3, 6, 6));
            }
        }
    }
}
