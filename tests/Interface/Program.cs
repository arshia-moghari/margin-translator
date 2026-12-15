using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;
using Margin.Contracts;
using Margin.Desktop.ViewModels;
using Margin.Desktop.Views;

internal static class Program
{
    // Load the shipped App.xaml resources without entering its production capture/credential startup.
    private static int count;
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetStyle(nint window, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint window, out uint value);
    private static void Check(bool value, string condition)
    {
        if (!value) throw new InvalidOperationException(condition);
        count++;
        Console.WriteLine($"PASS {condition}");
    }

    [STAThread]
    private static void Main(string[] args)
    {
        var left = new PixelRect(-2560, -180, 2560, 1440);
        var area = SelectionGeometry.Drag(left, -100, 800, -2200, 210);
        Check(area == new PixelRect(-2200, 210, 2100, 590), "reverse drag preserves negative physical coordinates");
        Check(SelectionGeometry.Drag(left, -3000, 0, 100, 2300) == new PixelRect(-2560, 0, 2560, 1260), "cross-display drag clips to original monitor");
        Check(SelectionGeometry.Move(area, left, -9999, 9999) == area with { X = left.X, Y = left.Bottom - area.Height }, "keyboard move clamps to monitor");
        Check(SelectionGeometry.Resize(area, left, 1, -1) == area with { Width = 2101, Height = 589 }, "keyboard resize adjusts one physical pixel");
        Check(SelectionGeometry.Fits(SelectionGeometry.Initial(left), left), "keyboard-only initial selection fits display");
        Check(SelectionGeometry.Error(area, false, new(area.Right, area.Y, 50, 50)) == null, "adjacent regions allowed");
        Check(SelectionGeometry.Error(area, false, new(area.Right - 1, area.Y, 50, 50)) == null, "one-pixel overlap accepted");
        Check(SelectionGeometry.Error(area, true, area) == null, "fully overlapping output accepted");
        Check(SelectionGeometry.Error(new(0, 0, 144, 88), true, null) == null, "minimum output supports caption");
        Check(SelectionGeometry.Error(new(0, 0, 10, 4), false, null) != null, "empty or tiny OCR source rejected");
        Check(OverlayText.IsRightToLeft("fa") && !OverlayText.IsRightToLeft("sv"), "language direction chosen from target");
        Check(OverlayText.Normalize("a", "🌿 abc", new("a", 1, 2, false)) == new HoverMark("a", 0, 6, true), "split surrogate falls back to sentence");
        Check(OverlayText.Normalize("a", "abc", new("a", int.MaxValue, 1, false))?.WholeSentence == true, "overflowing start falls back safely");
        Check(OverlayText.Normalize("a", "abc", new("b", 0, 3, true)) == null, "unrelated sentence has no highlight");

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Resources = new ResourceDictionary
        {
            Source = new("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.xaml")
        };
        if (args.Contains("--local-model-smoke"))
        {
            LocalModelSmoke.Run();
            return;
        }
        CheckSavedKeyEditor();
        var setup = new MainWindow([new("en", "English"), new("sv", "Swedish")], false) { ShowActivated = false };
        var models = (ComboBox)setup.FindName("ModelPicker");
        var keyBox = (PasswordBox)setup.FindName("KeyBox");
        Check(Equals(models.SelectedItem, TranslationModel.Hydrogen) && models.Items.Cast<TranslationModel>().SequenceEqual(TranslationModel.Ranked),
            "free default and quality-first catalog");
        keyBox.Password = "synthetic-google";
        models.SelectedItem = TranslationModel.Flash;
        Check(keyBox.Password == "synthetic-google", "preserve draft key within one provider");
        models.SelectedItem = TranslationModel.Terra;
        Check(keyBox.Password.Length == 0 && AutomationProperties.GetName(keyBox) == "OpenAI API key", "provider switch clears draft and relabels key");
        var regionFields = (FrameworkElement)setup.FindName("RegionFields");
        models.SelectedItem = TranslationModel.Azure;
        Check(regionFields.Visibility == Visibility.Visible && AutomationProperties.GetName(keyBox) == "Azure API key", "Azure key and region available");
        keyBox.Password = "synthetic-azure";
        models.SelectedItem = TranslationModel.DeepL;
        Check(regionFields.Visibility == Visibility.Collapsed && keyBox.Password.Length == 0 &&
            AutomationProperties.GetName(keyBox) == "DeepL API key", "Azure and DeepL settings are isolated");
        models.SelectedItem = TranslationModel.Hydrogen;
        var source = (ComboBox)setup.FindName("Source");
        var target = (ComboBox)setup.FindName("Target");
        Check(AutomationProperties.GetName(source) == "Source language" && AutomationProperties.GetName(target) == "Target language", "language inputs expose accessible names");
        Check(source.SelectedItem is LanguageOption { Tag: "sv" } && target.SelectedItem is LanguageOption { Tag: "en" }, "Swedish OCR source and English target selected independently");
        CheckPopup(setup, target, args.Length == 2 && args[0] == "--render" ? args[1] : null);
        var persian = target.Items.Cast<LanguageOption>().First(t => t.Tag == "fa");
        target.SelectedItem = persian;
        Check(source.SelectedItem is LanguageOption { Tag: "sv" }, "selecting Persian target preserves Swedish source");
        var sourceCard = (AreaCard)setup.FindName("InputCard");
        var outputCard = (AreaCard)setup.FindName("OutputCard");
        Check(AutomationProperties.GetName((Button)sourceCard.FindName("Choose")) == "Adjust source area" &&
            AutomationProperties.GetName((Button)outputCard.FindName("Choose")) == "Adjust translation area", "both default areas ready to adjust");
        var start = (Button)setup.FindName("StartButton");
        start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(((TextBlock)setup.FindName("StatusLine")).Text.Contains("API key"), "default areas pass start validation");
        setup.SetSessionState(true, true, "Paused");
        var pause = (Button)setup.FindName("PauseButton");
        Check(start.Visibility == Visibility.Collapsed && AutomationProperties.GetName(pause) == "Resume", "pause exposes the resume action");
        setup.SetSessionState(false, false, "Stopped");
        Check(start.Visibility == Visibility.Visible && Equals(target.SelectedItem, persian), "stop retains selected language");
        var overlay = new OverlayWindow(new(0, 0, 400, 200), persian);
        var lines = (StackPanel)overlay.FindName("Lines");
        var viewport = new Viewport([new("a", [], "من امروز اینجا هستم.", []), new("b", [], "بله", [])]);
        var mark = new HoverMark("a", 3, 5, false);
        overlay.Render(viewport, mark);
        var first = (TextBlock)lines.Children[0];
        var highlighted = first.Inlines.OfType<Run>().Single(run => run.FontWeight == FontWeights.Bold);
        Check(lines.FlowDirection == FlowDirection.RightToLeft && highlighted.Text == "امروز", "Persian rendering highlights exact substring");
        Check(highlighted.TextDecorations.Count > 0, "phrase has non-color emphasis");
        overlay.Render(viewport, mark);
        Check(first.Inlines.Contains(highlighted), "unchanged viewport retains inline objects");
        overlay.Render(viewport, null);
        Check(first.Inlines.Count == 1 && first.Inlines.OfType<Run>().Single().Text == viewport.Segments[0].Translation, "pointer exit removes highlight and preserves sentence");
        overlay.Render(new([viewport.Segments[1]]), null);
        Check(lines.Children.Count == 1 && ((TextBlock)lines.Children[0]).Inlines.OfType<Run>().Single().Text == "بله", "scroll removes departed segments");
        Check(!overlay.ShowActivated && !overlay.ShowInTaskbar && !overlay.Focusable, "overlay requests no activation or tab focus");
        var handle = new WindowInteropHelper(overlay).EnsureHandle();
        const int noActivate = 0x08000000, pointerTransparent = 0x20;
        Check((GetStyle(handle, -20) & (noActivate | pointerTransparent)) == noActivate,
            "native overlay accepts scrolling and resizing without activating");
        bool affinity = GetWindowDisplayAffinity(handle, out uint flag) && flag == 0x11;
        Console.WriteLine($"Capture exclusion on this local window: {(affinity ? "supported" : "unavailable")}");
        overlay.Close();
        setup.Close();
        Console.WriteLine($"{count} checks passed");
    }

    private static void CheckSavedKeyEditor()
    {
        var writes = new List<(ApiProvider Provider, string Key)>();
        var window = new MainWindow([new("sv", "Swedish")], true,
            saveReplacementKey: (provider, key) => writes.Add((provider, key)));
        var box = (PasswordBox)window.FindName("KeyBox");
        var models = (ComboBox)window.FindName("ModelPicker");
        var change = (Button)window.FindName("ChangeKey");
        var actions = (StackPanel)window.FindName("KeyActions");
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(box.Visibility == Visibility.Collapsed && ((TextBlock)window.FindName("SavedKeyText")).Text == "Gemini API key saved",
            "saved credential is represented by status instead of an empty field");
        Click(change);
        box.Password = "discard";
        Click((Button)actions.Children[1]);
        Check(box.Password.Length == 0 && writes.Count == 0, "cancel discards the replacement");
        Click(change);
        Click((Button)actions.Children[0]);
        Check(box.Visibility == Visibility.Visible && writes.Count == 0, "empty replacement leaves the stored key intact");
        box.Password = "test-replacement";
        models.SelectedItem = TranslationModel.Flash;
        Click((Button)actions.Children[0]);
        Check(writes.SequenceEqual([(ApiProvider.Gemini, "test-replacement")]) &&
            box.Visibility == Visibility.Collapsed && box.Password.Length == 0, "save replaces only the selected provider key");
        Click(change);
        box.Password = "other-draft";
        models.SelectedItem = TranslationModel.Terra;
        Check(box.Password.Length == 0 && box.Visibility == Visibility.Visible &&
            actions.Visibility == Visibility.Visible && ((Button)actions.Children[1]).Visibility == Visibility.Collapsed,
            "switching to an unsaved provider offers to save its first key");
        window.Close();
    }

    private static void CheckPopup(MainWindow setup, ComboBox target, string? outputDirectory)
    {
        setup.Show();
        Pump();
        var view = (FrameworkElement)setup.Content;
        var start = (Button)setup.FindName("StartButton");
        var password = (PasswordBox)setup.FindName("KeyBox");
        Check(start.Background is SolidColorBrush { Color.A: 255 } && start.Cursor == Cursors.Hand, "primary action has opaque fill and hand cursor");
        Check(target.Cursor == Cursors.Hand && password.Cursor == Cursors.IBeam, "selector and credential field indicate pointer behavior");
        if (outputDirectory is not null) Save(view, outputDirectory, "setup.png");
        target.IsDropDownOpen = true;
        Pump();
        var popup = (Popup)target.Template.FindName("PART_Popup", target);
        var panel = (Border)target.Template.FindName("MenuPanel", target);
        var scroll = (ScrollViewer)target.Template.FindName("MenuScroll", target);
        var popupRoot = (FrameworkElement)popup.Child;
        Check(popup.IsOpen && !popup.AllowsTransparency && PresentationSource.FromVisual(panel) is HwndSource popupSource &&
            popupSource.Handle != new WindowInteropHelper(setup).Handle, "open menu uses its own opaque HWND");
        Check(panel.Background is SolidColorBrush { Color.A: 255 } && popupRoot.ActualWidth >= target.ActualWidth - 1, "popup paints an opaque full-width surface");
        Check(scroll.ScrollableHeight > 0 && popupRoot.ActualHeight <= target.MaxDropDownHeight + 1, "long language list has bounded height and scrolls");
        var selected = (ComboBoxItem)target.ItemContainerGenerator.ContainerFromItem(target.SelectedItem);
        Check(selected.Cursor == Cursors.Hand && selected.Foreground is SolidColorBrush { Color.A: 255 }, "language options have visible text and hand cursor");
        if (outputDirectory is not null) Save(view, outputDirectory, "language-menu.png", popupRoot);
        target.IsDropDownOpen = false;
        setup.Hide();
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Save(FrameworkElement view, string directory, string name, FrameworkElement? popup = null)
    {
        var canvas = new DrawingVisual();
        using (var context = canvas.RenderOpen())
        {
            context.DrawRectangle(new VisualBrush(view), null, new Rect(view.RenderSize));
            if (popup is not null)
            {
                var location = view.PointFromScreen(popup.PointToScreen(new Point()));
                context.DrawRectangle(new VisualBrush(popup), null, new Rect(location, popup.RenderSize));
            }
        }
        var image = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth * 1.5), (int)Math.Ceiling(view.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        image.Render(canvas);
        Directory.CreateDirectory(directory);
        using var file = File.Create(Path.Combine(directory, name));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(file);
    }
}
