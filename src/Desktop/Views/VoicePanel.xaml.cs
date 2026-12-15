using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net.WebSockets;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Margin.Contracts;
using Margin.Desktop.Credentials;
using Margin.Desktop.ViewModels;
using Margin.Voice;

namespace Margin.Desktop.Views;

public partial class VoicePanel : UserControl
{
    private const string SettingsFile = "voice-settings-openai.json";
    private sealed record Preferences(string Target = "en", string? App = null);
    // Read each field independently so an invalid tag does not discard a valid playback app.
    private sealed record StoredPreferences(JsonElement Service = default, JsonElement Target = default, JsonElement App = default);
    private static readonly string[] OpenAiTargets = ["en","es","pt","fr","ja","ru","zh","de","ko","hi","id","vi","it"];
    private string? directory;
    private Preferences prefs = new();
    private bool initializing, editing, needsMigration, targetFallback;
    private string serviceNotice = "";
    private CaptionWindow? captions;
    private CancellationTokenSource? active;
    internal event Action<ApiProvider>? KeySaved;
    internal Func<ApiProvider,string?> ReadKey { get; set; } = ProviderCredential.Read;
    internal Func<VoiceOptions,string,IAsyncEnumerable<byte[]>,Action<CaptionUpdate>,CancellationToken,Task> Translate { get; set; }
        = VoiceTranslation.RunAsync;

    internal LanguageComboBox SourceApp => ServiceSettings.SourceApp;
    internal CaptionServiceEditor ServiceSettings { get; } = new();
    internal event Action? SettingsRequested;

    public VoicePanel()
    {
        InitializeComponent();
        ServiceSettings.RefreshApps.Click += RefreshClicked;
        ServiceSettings.EditKey.Click += EditKeyClicked;
        ServiceSettings.SaveKey.Click += SaveKeyClicked;
        ServiceSettings.Loaded += (_, _) => { if (active == null) RefreshApps(); UpdateKey(); };
        Target.SelectionChanged += (_,_) =>
        {
            if (initializing || Target.SelectedItem == null) return;
            targetFallback = false;
            UpdateNotice();
            Save();
        };
        SourceApp.SelectionChanged += (_,_) => { if (!SourceApp.IsDropDownOpen && !ServiceSettings.Searching) { UpdatePlaybackSummary(); Save(); } };
        SourceApp.DropDownClosed += (_,_) => { UpdatePlaybackSummary(); Save(); };
        Loaded += (_,_) => { if (active == null) { RefreshApps(); UpdateKey(); } };
    }

    internal void Configure(string? settingsDirectory, OverlayAppearanceEditor appearanceEditor)
    {
        directory = settingsDirectory;
        editor = appearanceEditor;
        var defaults = new OverlayAppearance(FontSizePoints: 16);
        editor.Restore(directory is null ? defaults : OverlayAppearance.Load(directory, "caption-appearance.json", defaults));
        if (directory != null)
            placement = SessionPreferences.Read<CaptionPlacement>(Path.Combine(directory, "caption-placement.json"));
        editor.Changed += value =>
        {
            preview?.ApplyAppearance(value);
            if (captions != null && !captions.ApplyAppearance(value))
            {
                Status.Text = "Windows could not apply the sharing setting. Captions stopped.";
                captions.Close();
            }
            Persist("caption-appearance.json", value);
        };
        editor.PreviewButton.Click += (_, _) => TogglePreview();
        initializing = true;
        var targets = Languages(OpenAiTargets);
        prefs = ReadPreferences();
        Target.ItemsSource = targets;
        Target.SelectedItem = targets.First(l => l.Tag == prefs.Target);
        UpdateNotice();
        initializing = false;
    }
    private static LanguageOption[] Languages(string[] tags) => tags.Select(tag =>
        new LanguageOption(tag,CultureInfo.GetCultureInfo(tag).EnglishName)).OrderBy(l=>l.Name).ToArray();

    private Preferences ReadPreferences()
    {
        if (directory == null) return new();
        // Keep the previous version's file intact for rollback. Never import credentials.
        var path = Path.Combine(directory, SettingsFile);
        bool legacy = !File.Exists(path);
        if (legacy) path = Path.Combine(directory, "voice-settings.json");
        if (!File.Exists(path)) return new();
        var stored = SessionPreferences.Read<StoredPreferences>(path);
        if (stored == null)
        {
            serviceNotice = "Margin could not read your voice settings. Check the playback app and OpenAI key before starting.";
            targetFallback = needsMigration = true;
            return new();
        }

        static string? Value(JsonElement field)
        {
            if (field.ValueKind != JsonValueKind.String) return null;
            try { return field.GetString(); }
            catch (InvalidOperationException) { return null; } // Invalid escaped Unicode.
        }
        var service = Value(stored.Service);
        if (legacy && !string.Equals(service, "OpenAI", StringComparison.OrdinalIgnoreCase))
            serviceNotice = string.Equals(service, "AzureSpeech", StringComparison.OrdinalIgnoreCase)
                ? "Voice captions now use OpenAI. Your Azure Speech key was not transferred."
                : "Your previous caption service is unavailable. Check your OpenAI key before starting.";
        var tag = Value(stored.Target)?.Trim();
        var target = OpenAiTargets.FirstOrDefault(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase));
        targetFallback = target == null;
        needsMigration = legacy || targetFallback;
        return new(target ?? "en", Value(stored.App));
    }

    private void UpdateNotice()
    {
        var message = serviceNotice;
        if (targetFallback) message += " The saved caption language is unavailable. English is selected.";
        MigrationNotice.Text = ServiceSettings.MigrationNotice.Text = message.Trim();
        MigrationNotice.Visibility = ServiceSettings.MigrationNotice.Visibility =
            message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetHelpText(Toggle, (message + " " + Disclosure.Text).Trim());
    }

    private void Save(bool starting = false)
    {
        if (initializing || Target.SelectedItem is not LanguageOption target) return;
        var current = new Preferences(target.Tag, (SourceApp.SelectedItem as AudioApp)?.Name ?? prefs.App);
        if (prefs == current && !(starting && needsMigration)) return;
        try
        {
            if (directory != null) SessionPreferences.Write(directory, SettingsFile, current);
            prefs = current;
            needsMigration = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { ServiceSettings.Notice.Text = Status.Text = "Windows could not save caption preferences."; }
    }
    private void OpenSettings(object sender,RoutedEventArgs e) => SettingsRequested?.Invoke();
    private void UpdatePlaybackSummary()
    {
        var app = SourceApp.SelectedItem as AudioApp;
        PlaybackSummary.Text = app?.Label ?? "Choose a playback app in Settings.";
        PlaybackIcon.Source = PlaybackIconConverter.Load(app?.Executable);
        PlaybackIcon.Visibility = PlaybackIcon.Source == null ? Visibility.Collapsed : Visibility.Visible;
    }
    private void RefreshClicked(object sender, RoutedEventArgs e) => RefreshApps();
    private void RefreshApps()
    {
        var selected = SourceApp.SelectedItem as AudioApp;
        initializing = true;
        try
        {
            var apps = AudioApp.List();
            SourceApp.ItemsSource = apps;
            var named = apps.Where(a=>a.Name==prefs.App).ToArray();
            SourceApp.SelectedItem = apps.FirstOrDefault(a=>a.Id==selected?.Id && a.Started==selected.Started)
                ?? (named.Length==1 ? named[0] : null);
        }
        catch (Exception) { Status.Text = "Windows could not list playback apps. Open the source app and refresh."; }
        finally { initializing = false; UpdatePlaybackSummary(); }
    }
    private void UpdateKey()
    {
        bool saved = false;
        try { saved = !string.IsNullOrWhiteSpace(ReadKey(ApiProvider.OpenAI)); }
        catch (Win32Exception) { ServiceSettings.Notice.Text = Status.Text = "Windows Credential Manager is unavailable."; }
        // A key may have been saved from screen settings while a voice edit was pending.
        editing = saved && (editing || ServiceSettings.VoiceKey.Password.Length != 0);
        ServiceSettings.KeyState.Text = saved && !editing ? "OpenAI API key saved" : "OpenAI API key";
        ServiceSettings.EditKey.Content = editing ? "Cancel" : "Change key";
        ServiceSettings.EditKey.Visibility = saved ? Visibility.Visible : Visibility.Collapsed;
        ServiceSettings.VoiceKey.Visibility = ServiceSettings.SaveKey.Visibility = saved && !editing ? Visibility.Collapsed : Visibility.Visible;
    }
    private void EditKeyClicked(object sender,RoutedEventArgs e)
    {
        editing = !editing;
        ServiceSettings.Notice.Text = "";
        ServiceSettings.VoiceKey.Clear(); UpdateKey();
        if (editing) ServiceSettings.VoiceKey.Focus();
    }
    private void SaveKeyClicked(object sender,RoutedEventArgs e)
    {
        var key = ServiceSettings.VoiceKey.Password.Trim();
        if (key.Length == 0) { ServiceSettings.Report("Enter an OpenAI API key.", ServiceSettings.VoiceKey); return; }
        try
        {
            ProviderCredential.Save(ApiProvider.OpenAI, key);
            ServiceSettings.VoiceKey.Clear();
            editing = false;
            UpdateKey();
            KeySaved?.Invoke(ApiProvider.OpenAI);
            ServiceSettings.Report("OpenAI API key saved.", ServiceSettings.EditKey);
        }
        catch (Win32Exception) { ServiceSettings.Report("Windows could not save the API key.", ServiceSettings.VoiceKey); }
    }
    private void PromptForSettings(string message, Control focus)
    {
        Status.Text = message;
        SettingsRequested?.Invoke();
        ServiceSettings.Report(message, focus);
    }
    private async void ToggleClicked(object sender,RoutedEventArgs e)
    {
        if (active != null) { Stop(); return; }
        if (SourceApp.SelectedItem is not AudioApp app) { PromptForSettings("Choose the app that is playing speech.", SourceApp); return; }
        if (Target.SelectedItem is not LanguageOption target) { Status.Text = "Choose a caption language."; Target.Focus(); return; }
        var options = new VoiceOptions(target.Tag);
        if (editing || ServiceSettings.VoiceKey.Password.Length != 0)
        {
            PromptForSettings(editing ? "Save or cancel your OpenAI key change before starting captions."
                                      : "Save your OpenAI key before starting captions.", ServiceSettings.VoiceKey);
            return;
        }
        string? key;
        try { key = ReadKey(ApiProvider.OpenAI); }
        catch (Win32Exception) { Status.Text="Check Windows Credential Manager and try again."; return; }
        if (string.IsNullOrWhiteSpace(key))
        {
            UpdateKey();
            PromptForSettings("Enter and save an OpenAI API key to start captions.", ServiceSettings.VoiceKey);
            return;
        }
        Save(starting: true);
        serviceNotice = "";
        targetFallback = false;
        UpdateNotice();
        captions?.Close();
        using var session = new CancellationTokenSource();
        active = session;
        ServiceSettings.IsEnabled = Options.IsEnabled = false; Toggle.Content = "Stop captions";
        AutomationProperties.SetHelpText(Toggle, "Stop audio capture and close captions.");
        Status.Text = $"Connecting to {ServiceSettings.Service.Text}…";
        preview?.Close();
        var window = CreateWindow(app.Label, options.Target);
        captions = window;
        editor.PreviewButton.Content = "Show captions";
        window.Closed += (_,_) => { if (captions == window) { captions=null; editor.PreviewButton.Content = "Preview captions"; Stop(); } };
        bool failed = false;
        try
        {
            window.Show();
            if (!window.ApplyAppearance(editor.Value)) throw new InvalidOperationException("Windows could not exclude the captions from screen capture.");
            await RunStreams(window,app,options,key,session.Token);
        }
        catch (OperationCanceledException) when (session.IsCancellationRequested) { }
        catch (Exception ex) when (!session.IsCancellationRequested)
        {
            failed=true;
            Status.Text = ex switch {
                InvalidOperationException => ex.Message,
                WebSocketException => "OpenAI could not connect. Check the network, API key and Realtime Translation access.",
                ArgumentException or Win32Exception => "The selected app is unavailable. Refresh the playback apps.",
                IOException => ex.Message,
                TimeoutException or OperationCanceledException => "The caption service timed out. Check the connection and restart captions.",
                _ => "Voice captions stopped. Check audio playback, your service configuration and the network."
            };
            window.Fail(Status.Text);
        }
        catch (Exception) when (session.IsCancellationRequested) { }
        finally
        {
            active = null;
            ServiceSettings.IsEnabled = Toggle.IsEnabled = Options.IsEnabled = true; Toggle.Content="Start captions";
            UpdateNotice();
            if (!failed) { Status.Text="Captions stopped."; if (captions == window) window.Close(); }
        }
    }

    // The main panel owns the window. Each listening interval owns its own
    // capture and provider connection, including after a Clear or a pause.
    private async Task RunStreams(CaptionWindow window, AudioApp app, VoiceOptions options, string key, CancellationToken lifetime)
    {
        CancellationTokenSource? listening = null;
        TaskCompletionSource? resume = null;
        void Interrupt(bool pause)
        {
            if (listening is null || listening.IsCancellationRequested) return;
            if (pause) resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Busy();
            Status.Text = pause ? "Stopping audio capture…" : "Refreshing captions…";
            listening.Cancel();
        }
        void ToggleStream()
        {
            if (resume is null) Interrupt(true);
            else { window.Busy(); resume.TrySetResult(); }
        }
        void Clear()
        {
            window.ClearText();
            if (resume is null) Interrupt(false);
        }
        window.ToggleRequested += ToggleStream;
        window.ClearRequested += Clear;
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                if (resume is not null)
                {
                    window.SetPaused(true);
                    Status.Text = "Captions paused. Select Start in the caption window to resume.";
                    await resume.Task.WaitAsync(lifetime);
                    lifetime.ThrowIfCancellationRequested();
                    resume = null;
                    window.StartNewUtterance();
                }
                window.SetPaused(false);
                Status.Text = $"Connecting to {ServiceSettings.Service.Text}…";
                using var stream = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
                listening = stream;
                var token = stream.Token;
                var audio = app.CaptureAsync(24000,token);
                void Show(CaptionUpdate value)
                {
                    if (Dispatcher.HasShutdownStarted || token.IsCancellationRequested) return;
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (token.IsCancellationRequested || listening != stream || captions != window) return;
                        Status.Text = $"Listening to {app.Label}.";
                        window.Update(value,app.Label);
                    });
                }
                try { await Task.Run(()=>Translate(options,key,audio,Show,token),token); }
                catch (Exception) when (token.IsCancellationRequested) { }
                finally { listening = null; }
                // A provider ending on its own must not start a billable reconnect loop.
                if (!token.IsCancellationRequested) break;
            }
        }
        finally
        {
            window.ToggleRequested -= ToggleStream;
            window.ClearRequested -= Clear;
        }
    }

    private void Stop()
    {
        if (active == null) return;
        Toggle.IsEnabled=false; Status.Text="Stopping captions…";
        active.Cancel();
    }
    private OverlayAppearanceEditor editor = null!;
    private CaptionPlacement? placement;
    private CaptionWindow? preview;

    private void Persist<T>(string name, T value)
    {
        if (directory == null) return;
        try { SessionPreferences.Write(directory, name, value); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { ServiceSettings.Notice.Text = Status.Text = "Windows could not save caption preferences."; }
    }

    private CaptionWindow CreateWindow(string app, string target)
    {
        var window = new CaptionWindow(app, target);
        window.RestorePlacement(placement);
        window.ApplyAppearance(editor.Value);
        window.Closing += (_, _) =>
        {
            if (window.ReadPlacement() is not { } current || current == placement) return;
            placement = current;
            Persist("caption-placement.json", current);
        };
        return window;
    }

    private void TogglePreview()
    {
        if (preview != null) { preview.Close(); return; }
        if (captions != null) { captions.Activate(); return; }
        preview = CreateWindow("Preview", (Target.SelectedItem as LanguageOption)?.Tag ?? "en");
        preview.ShowPreview();
        preview.Closed += (_, _) => { preview = null; editor.PreviewButton.Content = "Preview captions"; };
        preview.Show();
        editor.PreviewButton.Content = "Close preview";
    }

    internal void Shutdown() { Save(); Stop(); preview?.Close(); captions?.Close(); }
}
