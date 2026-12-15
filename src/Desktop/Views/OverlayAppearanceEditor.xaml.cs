using System.Windows.Controls;
using Margin.Desktop.ViewModels;

namespace Margin.Desktop.Views;

public partial class OverlayAppearanceEditor : UserControl
{
    internal OverlayAppearance Value { get; private set; } = new();
    internal event Action<OverlayAppearance>? Changed;
    private bool restoring;
    private sealed record TransparencyOption(int Percent)
    {
        public override string ToString() => Percent switch
        {
            0 => "0% · Solid",
            OverlayAppearance.DefaultTransparency => $"{Percent}% · Default",
            100 => "100% · Clear",
            _ => $"{Percent}%"
        };
    }

    public OverlayAppearanceEditor()
    {
        InitializeComponent();
        Typeface.ItemsSource = OverlayAppearance.Fonts;
        TextSize.ItemsSource = OverlayAppearance.TextSizes.Select(pt => $"{pt} pt").ToArray();
        Alignment.ItemsSource = OverlayAppearance.Alignments;
        TextColor.ItemsSource = BackColor.ItemsSource = OverlayAppearance.Colors;
        HoverMode.ItemsSource = new[] { "Whole sentence", "Word in context" };
        CaptionMode.ItemsSource = new[] { "Continuous transcript", "Subtitles" };
        Restore(Value);
        foreach (var box in new[] { Typeface, TextSize, Alignment, TextColor, BackColor, SurfaceTransparency })
            box.SelectionChanged += (_, _) => UpdateValue();
        HoverMode.SelectionChanged += (_, _) => UpdateValue();
        CaptionMode.SelectionChanged += (_, _) => UpdateValue();
        foreach (var toggle in new[] { ShareOverlay, ReplacePage })
        {
            toggle.Checked += (_, _) => UpdateValue();
            toggle.Unchecked += (_, _) => UpdateValue();
        }
    }

    internal void Restore(OverlayAppearance value)
    {
        restoring = true;
        Value = value;
        TextSize.SelectedIndex = Array.IndexOf(OverlayAppearance.TextSizes, Value.FontSizePoints);
        Typeface.SelectedItem = Value.Font;
        Alignment.SelectedItem = Value.Alignment;
        TextColor.SelectedItem = Value.TextColor;
        BackColor.SelectedItem = Value.BackColor;
        HoverMode.SelectedIndex = Value.WordHover ? 1 : 0;
        CaptionMode.SelectedIndex = Value.SubtitleMode ? 1 : 0;
        // Include non-standard percentages saved by earlier versions without rounding them.
        SurfaceTransparency.ItemsSource = Enumerable.Range(0, 101)
            .Where(n => n % 5 == 0 || n == value.BackgroundTransparency)
            .Select(n => new TransparencyOption(n)).ToArray();
        SurfaceTransparency.SelectedValue = value.BackgroundTransparency;
        ShareOverlay.IsChecked = Value.ShareOverlay;
        ReplacePage.IsChecked = !Value.KeepHistory;
        UpdateHints();
        restoring = false;
    }

    private void UpdateValue()
    {
        if (restoring || SurfaceTransparency.SelectedValue is not int transparency) return;
        Value = new((string)Typeface.SelectedItem, (string)Alignment.SelectedItem,
            (string)TextColor.SelectedItem, (string)BackColor.SelectedItem, 100 - transparency,
            OverlayAppearance.TextSizes[TextSize.SelectedIndex], ShareOverlay.IsChecked == true, ReplacePage.IsChecked == false,
            HoverMode.SelectedIndex == 1, CaptionMode.SelectedIndex == 1);
        UpdateHints();
        Changed?.Invoke(Value);
    }

    internal void UseForCaptions()
    {
        HoverFields.Visibility = ReplacePage.Visibility = System.Windows.Visibility.Collapsed;
        CaptionFields.Visibility = System.Windows.Visibility.Visible;
        System.Windows.Automation.AutomationProperties.SetAutomationId(SurfaceTransparency,"CaptionTransparency");
        ShareOverlay.Content = "Show captions when sharing the entire screen";
        System.Windows.Automation.AutomationProperties.SetHelpText(ShareOverlay, "Include the caption window when you share a display.");
        AppearanceGroup.Header = "Caption appearance";
        PreviewButton.Content = "Preview captions";
    }

    private void UpdateHints()
    {
        HoverHelp.Text = Value.WordHover
            ? "Highlights a matched equivalent. Unmapped words use a separate lookup with the selected provider and may incur usage."
            : "Shows the complete translated sentence when you point at any of its words.";
        CaptionHelp.Text = Value.SubtitleMode
            ? "Show up to two lines at a time. Subtitles clear after five seconds without new text."
            : "Keep recent captions in a scrollable transcript as new speech arrives.";
        System.Windows.Automation.AutomationProperties.SetHelpText(CaptionMode, CaptionHelp.Text);
    }
}
