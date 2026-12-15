using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Margin.Contracts;
using Margin.Desktop.ViewModels;
using Margin.Desktop.Views;
using Margin.Voice;

// Load the extracted WPF assemblies directly. Never run production startup,
// request a Windows credential, send audio, or save a real key.
internal static class PortableSmoke
{
    [STAThread]
    static int Main()
    {
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Resources = new ResourceDictionary
        {
            Source = new("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.xaml")
        };
        application.Startup += async (_, _) =>
        {
            int result = 1;
            try
            {
                var profiles = Directory.CreateTempSubdirectory("margin-smoke-");
                await Exercise(profiles.FullName, "fresh", null, "en", "");
                await Exercise(profiles.FullName, "supported", """{"Service":"AzureSpeech","Target":"fr","App":"fixture-only","Region":"old","Source":"sv-SE"}""", "fr", "not transferred", true);
                await Exercise(profiles.FullName, "unsupported", """{"Service":"AzureSpeech","Target":"fa","App":"fixture-only"}""", "en", "not transferred");
                await Exercise(profiles.FullName, "openai", """{"Service":"OpenAI","Target":"ja","App":"fixture-only"}""", "ja", "");
                await Exercise(profiles.FullName, "invalid", "{", "en", "could not read");
                await Exercise(profiles.FullName, "invalid-fields", """{"Service":77,"Target":{},"App":"fixture-only"}""", "en", "unavailable");
                Console.WriteLine("PASS all six isolated profiles, no automatic sessions or cross-provider key requests.");
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { application.Shutdown(result); }
        };
        return application.Run();
    }

    static void Check(bool success, string reason)
    {
        if (!success) throw new InvalidOperationException(reason);
    }

    static double Luminance(Brush brush)
    {
        var c = ((SolidColorBrush)brush).Color;
        double Linear(double v) => v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
        return .2126 * Linear(c.R / 255d) + .7152 * Linear(c.G / 255d) + .0722 * Linear(c.B / 255d);
    }

    static async Task Exercise(string baseDir, string name, string? legacy, string expected, string notice, bool saved = false)
    {
        string folder = Directory.CreateDirectory(Path.Combine(baseDir, name)).FullName;
        string previous = Path.Combine(folder, "voice-settings.json");
        string current = Path.Combine(folder, "voice-settings-openai.json");
        if (legacy != null)
        {
            File.WriteAllText(previous, legacy);
            SessionPreferences.Write(folder, "session-settings.json", new SessionPreferences("sv", "fa", TranslationModel.Azure.Id, "westeurope"));
            SessionPreferences.Write(folder, "caption-appearance.json", new OverlayAppearance(Font:"Georgia", FontSizePoints:24));
        }
        var original = Directory.GetFiles(folder).ToDictionary(path => path, File.ReadAllBytes);
        void Unchanged()
        {
            foreach (var (file, bytes) in original)
                Check(bytes.SequenceEqual(File.ReadAllBytes(file)), "Modified " + Path.GetFileName(file));
        }
        int connections = 0, writes = 0;
        var readers = new List<ApiProvider>();
        MainWindow Open()
        {
            var window = new MainWindow([new("sv","Swedish")], false, hasOpenAIKey:saved,
                additionalKeys: legacy == null ? [] : [ApiProvider.Azure], settingsDirectory:folder,
                saveReplacementKey: (_, _) => writes++) { ShowInTaskbar=false };
            window.Voice.ReadKey = provider =>
            {
                readers.Add(provider);
                return saved && provider == ApiProvider.OpenAI ? "synthetic-only" : null;
            };
            window.Voice.Translate = (_, _, _, _, _) =>
            {
                Interlocked.Increment(ref connections);
                return Task.CompletedTask;
            };
            window.StartRequested += (_, _) => connections++;
            window.Show();
            ((TabControl)window.Content).SelectedIndex = 1;
            return window;
        }
        static void Click(Button b)
        {
            Check(b.Focus(), "Expected an enabled, visible button");
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        var w = Open();
        await Task.Delay(180);
        var p = w.Voice;
        var editor = p.ServiceSettings;
        if (legacy != null)
        {
            Check((int)ApiProvider.Azure == 2 && Equals(w.ModelPicker.SelectedItem, TranslationModel.Azure) &&
                w.Target.SelectedItem is LanguageOption {Tag:"fa"} && w.RegionBox.Text == "westeurope" &&
                w.KeyBox.Password.Length == 0 && w.RegionFields.Visibility == Visibility.Visible, "Azure Translator retention");
            Check(w.CaptionAppearance.Value is { Font:"Georgia", FontSizePoints:24 }, "Caption appearance");
        }
        else Check(w.KeyBox.Password.Length == 0 && w.RegionBox.Text == "" && w.Appearance.Value == new OverlayAppearance()
            && w.CaptionAppearance.Value == new OverlayAppearance(FontSizePoints:16), "Fresh profile defaults");
        Check(p.Target.SelectedItem is LanguageOption lang && lang.Tag == expected &&
            p.Target.Items.Count == 13 && !p.Target.Items.Cast<LanguageOption>().Any(l => l.Tag == "fa"), "Voice target");
        Check(p.Spoken.Text == "Detected automatically" && editor.Service.Text == "OpenAI Realtime Translation", "Fixed provider and detection");
        Check(p.MigrationNotice.IsVisible == (notice != "") && p.MigrationNotice.Text.Contains(notice)
            && p.MigrationNotice.Text == editor.MigrationNotice.Text, "Migration notice");
        Check(p.MigrationNotice.Text.Contains("English is selected") == (legacy != null && expected == "en"), "Fallback explanation");
        Check(AutomationProperties.GetName(p.Target) == "Caption language" && AutomationProperties.GetName(editor.SourceApp) == "Playback app"
            && AutomationProperties.GetName(editor.VoiceKey) == "OpenAI API key" && AutomationProperties.GetHelpText(p.Toggle).Contains("billed")
            && AutomationProperties.GetHelpText(p.Toggle).Contains(notice), "Accessible names and billing disclosure");
        var paper = Luminance(w.Background);
        var ink = Luminance(p.Disclosure.Foreground);
        double contrast = (Math.Max(ink, paper) + .05) / (Math.Min(ink, paper) + .05);
        Check(contrast >= 4.5, "Disclosure contrast");
        Check(p.Target.Focus() && p.Target.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) && p.Toggle.IsKeyboardFocused, "Target to Start keyboard order");
        Check(editor.SourceApp.SelectedItem == null && !File.Exists(current), "Unexpected selection or write");
        w.Close();
        Unchanged();
        Check(Directory.GetFiles(folder).Length == original.Count, "Passive close wrote preferences");

        w = Open();
        await Task.Delay(150);
        p = w.Voice;
        editor = p.ServiceSettings;
        Click(p.Toggle);
        await Task.Delay(420);
        Check(w.CaptionSettings.IsSelected && editor.SourceApp.IsKeyboardFocusWithin && editor.Notice.Text.Contains("Choose the app"),
            $"Missing app prompt selected={w.CaptionSettings.IsSelected} visible={editor.SourceApp.IsVisible} active={w.IsActive} focus={Keyboard.FocusedElement?.GetType().Name}/{(Keyboard.FocusedElement as FrameworkElement)?.Name} notice={editor.Notice.Text.Contains("Choose the app")}");
        Check(editor.VoiceKey.Password.Length == 0 && editor.EditKey.IsVisible == saved && editor.VoiceKey.IsVisible != saved
            && editor.KeyUsage.Text.Contains("screen translation"), "Stored key remains hidden");
        if (saved)
        {
            Click(editor.EditKey);
            editor.VoiceKey.Password = "discard-only";
            Click(editor.EditKey);
            Check(editor.VoiceKey.Password.Length == 0 && editor.EditKey.IsVisible, "Cancel pending key");
        }
        else
        {
            ((TabControl)w.Content).SelectedIndex = 1;
            await Task.Delay(130);
            p.SourceApp.ItemsSource = new[] {new AudioApp(2147483646, 1, "fixture-only")};
            p.SourceApp.SelectedIndex = 0;
            Click(p.Toggle);
            await Task.Delay(170);
            Check(editor.VoiceKey.IsKeyboardFocused && editor.Notice.Text.Contains("Enter and save an OpenAI API key"), "Missing key prompt and focus");
            Click(editor.SaveKey);
            Check(editor.Notice.Text.Contains("Enter an OpenAI API key"), "Empty key rejected");
        }
        p.Target.SelectedItem = p.Target.Items.Cast<LanguageOption>().Single(l => l.Tag == "de");
        w.Close();
        Unchanged();
        using var updated = JsonDocument.Parse(File.ReadAllText(current));
        var root = updated.RootElement;
        Check(root.EnumerateObject().Count() == 2 && root.GetProperty("Target").GetString() == "de" &&
            root.GetProperty("App").GetString() == "fixture-only", "Persist only target and app");
        w = Open();
        await Task.Delay(140);
        Check(w.Voice.Target.SelectedItem is LanguageOption {Tag:"de"} && !w.Voice.MigrationNotice.IsVisible, "New preferences take precedence");
        w.Close();
        Unchanged();
        Check(connections == 0 && writes == 0 && readers.Count > 0 && readers.All(k => k == ApiProvider.OpenAI), "Credential or session isolation");
        Console.WriteLine($"PASS {name} target {expected}, disclosure {contrast:F2}:1, keyboard, key state, migration and restart.");
    }
}
