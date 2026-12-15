using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Margin.Contracts;
using Margin.Desktop.Views;
using Margin.Translation;

internal static class LocalModelSmoke
{
    internal static void Run()
    {
        // This fixture pumps manually instead of entering Application.Run.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        if (!BundledOllama.Managed) throw new Exception("Stage the private engine beside Interface.Checks.");
        string profile = Directory.CreateTempSubdirectory("margin-local-check-").FullName;
        Console.WriteLine($"Test profile: {profile}");
        BundledOllama.ModelDirectory = Path.Combine(profile, "models");
        MainWindow Open() => new([new("sv", "Swedish"), new("en", "English")], false,
            settingsDirectory: profile) { ShowActivated = false };
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void Until(Func<bool> done, Func<string> status)
        {
            var limit = DateTime.UtcNow.AddMinutes(8);
            while (!done())
            {
                if (DateTime.UtcNow > limit || status().Contains("interrupted") || status().Contains("Could not"))
                    throw new Exception(status());
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Thread.Sleep(25);
            }
        }
        try
        {
            var window = Open();
            window.Show();
            var models = (ComboBox)window.FindName("ModelPicker");
            var card = (LocalModelCard)window.FindName("LocalCard");
            var action = (Button)card.FindName("Action");
            var bar = (ProgressBar)card.FindName("Bar");
            string Status() => ((TextBlock)card.FindName("Title")).Text + " " + ((TextBlock)card.FindName("Details")).Text;
            foreach (var option in new[] { TranslationModel.Qwen, TranslationModel.Local, TranslationModel.Compact })
            {
                models.SelectedItem = option;
                if (card.Visibility != Visibility.Visible || !action.IsEnabled || LocalModels.Installed(option))
                    throw new Exception("Expected a download choice on a clean profile");
            }
            Click((Button)window.FindName("StartButton"));
            Until(() => action.IsVisible, Status);
            Click(action);
            Until(() => bar.Value >= 2, Status);
            Console.WriteLine(Status());
            if (models.IsEnabled || !bar.IsVisible) throw new Exception("Missing progress or selection unlocked");
            Click(action);
            Until(() => models.IsEnabled, Status);
            if (LocalModels.Installed(TranslationModel.Compact)) throw new Exception("Premature installation");
            Console.WriteLine(Status());
            Click(action);
            Until(() => Status().StartsWith("Ready"), Status);
            Console.WriteLine(Status());
            window.Close();
            window = Open();
            window.Show();
            if (!Equals(((ComboBox)window.FindName("ModelPicker")).SelectedItem, TranslationModel.Compact))
                throw new Exception("Model selection lost");
            card = (LocalModelCard)window.FindName("LocalCard");
            Until(() => Status().StartsWith("Ready"), Status);
            window.Close();
            Console.WriteLine("PASS model choices, start guard, progress, cancel, resume, warmup and reopen.");
        }
        finally { BundledOllama.Shutdown(); }
    }
}
