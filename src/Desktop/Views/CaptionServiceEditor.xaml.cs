using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Margin.Voice;

namespace Margin.Desktop.Views;

public partial class CaptionServiceEditor : UserControl
{
    private AudioApp? beforeSearch;
    private bool cancelSearch;
    private Key lastKey;
    internal bool Searching => Query.Text.Length != 0;

    internal void Report(string message, Control focus)
    {
        Notice.Text = message;
        // Both tab controls restore keyboard focus after the settings content loads.
        // Run after their input callbacks so the validation target keeps focus.
        Dispatcher.InvokeAsync(() =>
        {
            if (!focus.IsVisible || !focus.IsEnabled || Notice.Text != message) return;
            focus.BringIntoView();
            focus.Focus();
            if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                UIElementAutomationPeer.CreatePeerForElement(Notice)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }, DispatcherPriority.ContextIdle);
    }

    public CaptionServiceEditor()
    {
        InitializeComponent();
        SourceApp.DropDownOpened += (_,_) =>
        {
            beforeSearch = SourceApp.SelectedItem as AudioApp;
            cancelSearch = false;
        };
        SourceApp.PreviewTextInput += (_,e) =>
        {
            if (string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl) || SourceApp.ItemsSource == null) return;
            e.Handled = true;
            if (!SourceApp.IsDropDownOpen) SourceApp.IsDropDownOpen = true;
            if (Query.Text.Length >= 64) return;
            var prefix = Query.Text + e.Text;
            // A non-Latin layout can still search Latin app names by physical key.
            // Always prefer an actual match in the user's input language.
            if (lastKey is >= Key.A and <= Key.Z && e.Text.Length == 1 && e.Text[0] > 127 &&
                SourceApp.ItemsSource is IEnumerable<AudioApp> apps &&
                !apps.Any(app => MatchesPrefix(app,prefix)))
                prefix = Query.Text + (char)('a' + (lastKey - Key.A));
            lastKey = Key.None;
            Filter(prefix);
        };
        SourceApp.PreviewKeyDown += (_,e) =>
        {
            lastKey = e.Key;
            if (!Searching) return;
            switch (e.Key)
            {
                case Key.Back:
                    e.Handled = true;
                    Filter(Query.Text[..^1]);
                    break;
                case Key.Escape:
                    cancelSearch = true;
                    e.Handled = true;
                    SourceApp.IsDropDownOpen = false;
                    break;
                case Key.Enter:
                    e.Handled = true;
                    if (SourceApp.Items.Count == 0) return;
                    var row = SourceApp.Items.Cast<AudioApp>().FirstOrDefault(app =>
                        SourceApp.ItemContainerGenerator.ContainerFromItem(app) is ComboBoxItem { IsHighlighted:true });
                    SourceApp.SelectedItem = row ?? SourceApp.Items[0];
                    SourceApp.IsDropDownOpen = false;
                    break;
            }
        };
        SourceApp.DropDownClosed += (_,_) =>
        {
            if (Searching)
            {
                var choice = cancelSearch ? beforeSearch : SourceApp.SelectedItem ?? beforeSearch;
                SourceApp.Items.Filter = null;
                SourceApp.SelectedItem = choice;
                Query.Text = "";
                SearchDisplay.Visibility = Visibility.Collapsed;
            }
            beforeSearch = null;
        };
    }

    private static bool MatchesPrefix(AudioApp app, string prefix) =>
        app.DisplayName.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase);

    private void Filter(string prefix)
    {
        Query.Text = prefix;
        SearchDisplay.Visibility = Searching ? Visibility.Visible : Visibility.Collapsed;
        SourceApp.Items.Filter = !Searching ? null : item => item is AudioApp app && MatchesPrefix(app,prefix);
        if (!Searching) SourceApp.SelectedItem = beforeSearch;
        Matches.Text = SourceApp.Items.Count switch { 0 => "No matches", 1 => "1 match", var n => $"{n} matches" };
        SourceApp.UpdateLayout();
        if (SourceApp.ItemContainerGenerator.ContainerFromIndex(0) is ComboBoxItem first)
        {
            first.BringIntoView();
            first.Focus();
        }
        else SourceApp.Focus();
    }
}
