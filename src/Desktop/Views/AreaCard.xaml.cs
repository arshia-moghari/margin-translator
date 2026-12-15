using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Margin.Contracts;

namespace Margin.Desktop.Views;

public partial class AreaCard : UserControl
{
    public AreaCard() => InitializeComponent();

    internal void Update(bool output, PixelRect? value)
    {
        string title = output ? "Translation area" : "Source area";
        Caption.Text = title;
        Dimensions.Text = value is { } area ? $"{area.Width} × {area.Height} px" : "Unselected";
        Choose.Content = value.HasValue ? "Adjust area" : "Choose area";
        AutomationProperties.SetName(Choose, $"{(value.HasValue ? "Adjust" : "Choose")} {title.ToLowerInvariant()}");
        AutomationProperties.SetAutomationId(Choose, output ? "ChooseOutput" : "ChooseInput");
        Rect mini = output ? new(18, 11, 13, 9) : new(4, 4, 18, 12);
        if (value is { } selection)
        {
            var monitor = ScreenPlacement.Monitors().FirstOrDefault(m => ViewModels.SelectionGeometry.Fits(selection, m));
            if (monitor.Width > 0)
                mini = new((selection.X - monitor.X) * 35d / monitor.Width, (selection.Y - monitor.Y) * 24d / monitor.Height,
                    Math.Max(2, selection.Width * 35d / monitor.Width), Math.Max(2, selection.Height * 24d / monitor.Height));
        }
        Canvas.SetLeft(Mini, mini.X);
        Canvas.SetTop(Mini, mini.Y);
        Mini.Width = mini.Width;
        Mini.Height = mini.Height;
        Mini.StrokeDashArray = value.HasValue ? null : new([2, 1.5]);
    }
}
