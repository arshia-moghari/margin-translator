using System.Windows;
using System.Windows.Controls;
using Margin.Contracts;
using Margin.Translation;

namespace Margin.Desktop.Views;

public partial class LocalModelCard : UserControl
{
    internal event Action<bool>? BusyChanged;
    internal event Action? Installed;
    private TranslationModel? model;
    private CancellationTokenSource? active;
    internal bool Busy => active != null;

    public LocalModelCard() => InitializeComponent();

    internal void Select(TranslationModel selected)
    {
        if (selected == model) return;
        model = selected;
        Visibility = Visibility.Collapsed;
        if (!BundledOllama.Managed || selected.Provider != ApiProvider.Ollama) return;
        Visibility = Visibility.Visible;
        if (LocalModels.Installed(selected))
            ShowStatus("Downloaded", "Loading on this PC…");
        else
            ShowStatus($"On this PC · {selected.DownloadSize}", "Download once to translate offline. No API key needed.", "_Download");
    }

    internal void ShowStatus(string title, string details, string? action = null)
    {
        Title.Text = title;
        Details.Text = details;
        Action.Visibility = action == null ? Visibility.Collapsed : Visibility.Visible;
        Action.Content = action;
        Bar.Visibility = Visibility.Collapsed;
    }

    internal void Stop() => active?.Cancel();

    private async void ActionClicked(object sender, RoutedEventArgs args)
    {
        if (Busy)
        {
            Action.IsEnabled = false;
            Stop();
            return;
        }
        if (model == null) return;
        using var request = new CancellationTokenSource();
        active = request;
        BusyChanged?.Invoke(true);
        ShowStatus("Connecting…", model.Name, "_Cancel");
        Bar.Visibility = Visibility.Visible;
        Bar.Value = 0;
        Bar.IsIndeterminate = true;
        bool success = false;
        try
        {
            var progress = new Progress<ModelProgress>(p =>
            {
                if (active != request || request.IsCancellationRequested) return;
                Bar.IsIndeterminate = false;
                Bar.Value = p.Percent;
                Title.Text = p.Verifying && !p.Ready ? $"Verifying · {p.Percent}%" : $"Downloading · {p.Percent}%";
                Details.Text = $"{ModelProgress.Size(p.Bytes)} of {ModelProgress.Size(p.Total)}";
            });
            await LocalModels.DownloadAsync(model, progress, request.Token);
            success = true;
            ShowStatus("Downloaded · 100%", "Loading on this PC…");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            ShowStatus("Download stopped", "Resume when you’re ready.", "_Resume");
        }
        catch (Exception ex)
        {
            ShowStatus("Download interrupted", ex is InvalidOperationException ? ex.Message :
                "Check your internet connection and available disk space.", "_Retry");
        }
        finally
        {
            active = null;
            Action.IsEnabled = true;
            BusyChanged?.Invoke(false);
        }
        if (success) Installed?.Invoke();
    }
}
