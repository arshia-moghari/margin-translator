using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Margin.Contracts;
using Margin.Desktop.Credentials;
using Margin.Desktop.Themes;
using Margin.Desktop.ViewModels;
using Margin.Translation;

namespace Margin.Desktop.Views;

public partial class MainWindow : Window
{
    public event Action<SessionOptions, string>? StartRequested;
    public event Action? PauseRequested;
    public event Action? StopRequested;
    internal event Action? MoveOutputRequested;
    internal event Action? CaptureLanguageChanged;
    internal string? CaptureLanguage => (Source.SelectedItem as LanguageOption)?.Tag;
    private OverlayWindow? preview;
    private CancellationTokenSource? preparation;
    private string localStatus = "";
    private bool live;
    private readonly HashSet<ApiProvider> savedProviders = [];
    private readonly Action<ApiProvider, string> saveReplacementKey;
    private bool editingSavedKey;
    private readonly string? settingsDirectory;
    private readonly DispatcherTimer settingsTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private SessionPreferences savedSetup = new();
    private OverlayAppearance savedAppearance = new();
    private TranslationModel SelectedModel => (TranslationModel)ModelPicker.SelectedItem;
    private PixelRect? input, output;
    private static readonly string[] TargetTags =
        ["ar", "bn", "zh-Hans", "zh-Hant", "cs", "da", "nl", "en", "fi", "fr", "de", "el", "he", "hi", "hu", "id",
         "it", "ja", "ko", "ms", "nb", "fa", "pl", "pt", "ro", "ru", "es", "sv", "ta", "th", "tr", "uk", "ur", "vi"];

    public MainWindow(IReadOnlyList<LanguageOption> sources, bool hasSavedKey, bool hasOpenAIKey = false, string? preferredModel = null,
        IEnumerable<ApiProvider>? additionalKeys = null, string? azureRegion = null, Action<ApiProvider, string>? saveReplacementKey = null,
        string? settingsDirectory = null)
    {
        this.settingsDirectory = settingsDirectory;
        var stored = settingsDirectory is null ? new SessionPreferences() : SessionPreferences.Load(settingsDirectory);
        this.saveReplacementKey = saveReplacementKey ?? ProviderCredential.Save;
        InitializeComponent();
        ScreenSettings.PreviewMouseLeftButtonDown += SelectSettingsHeader;
        CaptionSettings.PreviewMouseLeftButtonDown += SelectSettingsHeader;
        _ = new Palette(this);
        VoiceSettingsHost.Content = Voice.ServiceSettings;
        Voice.SettingsRequested += () => OpenSettings(true);
        CaptionAppearance.UseForCaptions();
        Voice.Configure(settingsDirectory, CaptionAppearance);
        SizeChanged += (_, _) => SettingsTab.Header = ActualWidth < 555 ? "" : "Settings";
        Voice.KeySaved += provider => { savedProviders.Add(provider); if (SelectedModel.Provider == provider) UpdateKeyHint(); };
        if (settingsDirectory is not null) Appearance.Restore(OverlayAppearance.Load(settingsDirectory));
        Closed += (_, _) => { Voice.Shutdown(); LocalCard.Stop(); preparation?.Cancel(); preview?.Close(); SaveSettings(); };
        Appearance.Changed += value => preview?.ApplyAppearance(value);
        Appearance.PreviewButton.Click += (_, _) =>
        {
            if (live) MoveOutputRequested?.Invoke();
            else TogglePreview();
        };
        Height = Math.Min(Height, Math.Max(MinHeight, SystemParameters.WorkArea.Height - 12));
        Width = Math.Min(Width, Math.Max(MinWidth, SystemParameters.WorkArea.Width - 12));
        if (hasSavedKey) savedProviders.Add(ApiProvider.Gemini);
        if (hasOpenAIKey) savedProviders.Add(ApiProvider.OpenAI);
        if (additionalKeys is not null) savedProviders.UnionWith(additionalKeys);
        RegionBox.Text = stored.AzureRegion ?? azureRegion ?? "";
        LocalCard.BusyChanged += busy => ModelPicker.IsEnabled = !busy;
        LocalCard.Installed += PrepareLocalModel;
        ModelPicker.ItemsSource = TranslationModel.Ranked;
        ModelPicker.SelectionChanged += (_, e) =>
        {
            if (e.RemovedItems.Count > 0 && ((TranslationModel)e.RemovedItems[0]!).Provider != SelectedModel.Provider)
            {
                KeyBox.Clear();
                editingSavedKey = false;
            }
            UpdateKeyHint();
            PrepareLocalModel();
            CaptureLanguageChanged?.Invoke();
        };
        ModelPicker.SelectedItem = TranslationModel.Ranked.FirstOrDefault(m => m.Id == (stored.Model ?? preferredModel)) ?? TranslationModel.Hydrogen;
        Source.ItemsSource = sources;
        Source.SelectionChanged += (_, _) => CaptureLanguageChanged?.Invoke();
        Source.SelectedItem = sources.FirstOrDefault(s => s.Tag.Equals(stored.Source, StringComparison.OrdinalIgnoreCase))
            ?? sources.FirstOrDefault(s => s.Tag.Split('-')[0].Equals("sv", StringComparison.OrdinalIgnoreCase))
            ?? sources.FirstOrDefault(s => !s.Tag.Split('-')[0].Equals("en", StringComparison.OrdinalIgnoreCase))
            ?? sources.FirstOrDefault();
        var targets = TargetTags.Select(tag => new LanguageOption(tag, CultureInfo.GetCultureInfo(tag).EnglishName))
            .OrderBy(item => item.Name).ToArray();
        Target.ItemsSource = targets;
        Target.SelectedItem = targets.FirstOrDefault(t => t.Tag == stored.Target) ?? targets.First(t => t.Tag == "en");
        var monitors = ScreenPlacement.Monitors();
        var primary = monitors.FirstOrDefault(m => m.Contains(0, 0));
        if (primary.Width > 0) (input, output) = SelectionGeometry.Defaults(primary);
        bool Fits(PixelRect area, bool isOutput) => SelectionGeometry.Error(area, isOutput, null) is null &&
            monitors.Any(m => SelectionGeometry.Fits(area, m));
        if (stored.Input is { } read && Fits(read, false)) input = read;
        if (stored.Output is { } write && Fits(write, true)) output = write;
        InputCard.Update(false, input);
        OutputCard.Update(true, output);
        InputCard.Choose.Click += (_, _) => ChooseArea(false);
        OutputCard.Choose.Click += (_, _) => ChooseArea(true);
        UpdateAreaSummary();
        savedSetup = CurrentSetup();
        savedAppearance = Appearance.Value;
        settingsTimer.Tick += (_, _) => SaveSettings();
        Source.SelectionChanged += (_, _) => ScheduleSave();
        Target.SelectionChanged += (_, _) => ScheduleSave();
        ModelPicker.SelectionChanged += (_, _) => ScheduleSave();
        RegionBox.TextChanged += (_, _) => ScheduleSave();
        Appearance.Changed += _ => ScheduleSave();
        SetSessionState(false, false, sources.Count > 0 ? "Use the selected screen areas or adjust them."
            : "Add a language with OCR in Windows settings, then reopen Margin.");
    }

    private SessionPreferences CurrentSetup() => new(CaptureLanguage, (Target.SelectedItem as LanguageOption)?.Tag,
        SelectedModel.Id, RegionBox.Text.Trim(), input, output);

    private void ScheduleSave()
    {
        if (settingsDirectory is null) return;
        settingsTimer.Stop();
        settingsTimer.Start();
    }

    private void SaveSettings()
    {
        settingsTimer.Stop();
        if (settingsDirectory is null) return;
        try
        {
            var current = CurrentSetup();
            if (current != savedSetup)
            {
                current.SaveChanges(settingsDirectory, savedSetup);
                savedSetup = current;
            }
            if (savedAppearance != Appearance.Value)
            {
                SessionPreferences.Write(settingsDirectory, "overlay-appearance.json", Appearance.Value);
                savedAppearance = Appearance.Value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report("Windows could not save your settings. Check write access to your Margin settings folder.");
        }
    }

    private async void PrepareLocalModel()
    {
        preparation?.Cancel();
        preparation = null;
        if (SelectedModel.Provider != ApiProvider.Ollama) return;
        if (BundledOllama.Managed && !LocalModels.Installed(SelectedModel)) return;
        using var request = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        preparation = request;
        bool ready = false;
        localStatus = "Loading the model on this PC…";
        UpdateKeyHint();
        try
        {
            await OllamaTranslation.PrepareAsync(SelectedModel, request.Token);
            request.Token.ThrowIfCancellationRequested();
            ready = true;
            localStatus = "Ready on this PC. No API key required.";
            if (BundledOllama.Managed) LocalCard.ShowStatus("Ready on this PC", "Works offline. No API key needed.");
        }
        catch (OperationCanceledException) { if (preparation == request) localStatus = "Local model loading was interrupted."; }
        catch (Exception ex) { if (preparation == request) localStatus = ex.Message; }
        finally
        {
            if (preparation == request)
            {
                if (BundledOllama.Managed && !ready)
                    LocalCard.ShowStatus("Could not load model", localStatus, "_Redownload");
                preparation = null;
                UpdateKeyHint();
            }
        }
    }

    private void UpdateKeyHint()
    {
        var model = SelectedModel;
        RegionFields.Visibility = model.Provider == ApiProvider.Azure ? Visibility.Visible : Visibility.Collapsed;
        bool local = model.Provider == ApiProvider.Ollama;
        LocalCard.Select(model);
        bool saved = !local && savedProviders.Contains(model.Provider);
        bool showSaved = saved && !editingSavedKey;
        SavedKeyRow.Visibility = showSaved ? Visibility.Visible : Visibility.Collapsed;
        SavedKeyText.Text = showSaved ? $"{model.Provider} API key saved" : "";
        KeyLabel.Visibility = KeyBox.Visibility = local || showSaved ? Visibility.Collapsed : Visibility.Visible;
        KeyActions.Visibility = KeyBox.Visibility;
        CancelKey.Visibility = editingSavedKey ? Visibility.Visible : Visibility.Collapsed;
        KeyHint.Visibility = showSaved || local && BundledOllama.Managed ? Visibility.Collapsed : Visibility.Visible;
        if (local)
        {
            ModelHint.Text = model.Description + (BundledOllama.Managed || BundledOllama.Included && model == TranslationModel.Local
                ? "" : $" In the portable edition, run ollama pull {model.Id} in Ollama first.");
            KeyHint.Text = localStatus;
            return;
        }
        KeyLabel.Content = editingSavedKey ? $"New {model.Provider} API _key" : $"{model.Provider} API _key";
        AutomationProperties.SetName(KeyBox, $"{model.Provider} API key");
        ModelHint.Text = model.Description + (model.FreeTier
            ? " Free quota depends on your project. Billed projects use paid rates."
            : " Your provider bills API usage.");
        KeyHint.Text = editingSavedKey
            ? "Save the new key or start translation to apply it."
            : "Choose Save key or start translation to save it in Windows Credential Manager.";
    }

    private void ChangeKeyClicked(object sender, RoutedEventArgs args)
    {
        editingSavedKey = true;
        UpdateKeyHint();
        KeyBox.BringIntoView();
        KeyBox.Focus();
    }

    private void CancelKeyClicked(object sender, RoutedEventArgs args)
    {
        CloseKeyEditor();
        ChangeKey.Focus();
    }

    private void SaveKeyClicked(object sender, RoutedEventArgs args)
    {
        string key = KeyBox.Password.Trim();
        if (key.Length == 0) { Invalid(KeyBox, "Enter a new API key or choose Cancel."); return; }
        try { saveReplacementKey(SelectedModel.Provider, key); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ArgumentException)
        {
            Invalid(KeyBox, "Windows could not save the new key. Check Credential Manager and try again.");
            return;
        }
        savedProviders.Add(SelectedModel.Provider);
        CloseKeyEditor();
        SettingsNotice.Text = $"{SelectedModel.Provider} API key saved.";
        ChangeKey.Focus();
        Report($"{SelectedModel.Provider} API key saved.");
    }

    private void CloseKeyEditor()
    {
        KeyBox.Clear();
        editingSavedKey = false;
        UpdateKeyHint();
    }

    private void TogglePreview()
    {
        if (preview is not null) { preview.Close(); return; }
        if (output is not { } area) return;
        preview = new OverlayWindow(area, new("en", "English"));
        preview.AreaEdited += UpdateOutputArea;
        preview.Closed += (_, _) => { preview = null; Appearance.PreviewButton.Content = "Preview overlay"; };
        preview.ApplyAppearance(Appearance.Value);
        preview.SetModel("Preview");
        preview.SetStatus("");
        preview.Render(new([
            new("sample1", [], "On Monday morning, Liv found a postcard between the pages of a bird book.", []),
            new("sample2", [], "She turned it over. Someone had written a message in pencil.", [])
        ]), null);
        preview.Show();
        Appearance.PreviewButton.Content = "Hide preview";
    }

    internal void UpdateOutputArea(PixelRect area)
    {
        output = area;
        OutputCard.Update(true, area);
        UpdateAreaSummary();
        ScheduleSave();
    }

    internal PixelRect? ChooseArea(bool isOutput)
    {
        var picker = new RegionPicker(isOutput, isOutput ? output : input, isOutput ? input : output);
        var trigger = isOutput ? OutputCard.Choose : InputCard.Choose;
        try
        {
            preview?.Hide();
            var selection = picker.Pick(Hide);
            if (selection is { } area)
            {
                if (isOutput) output = area; else input = area;
                if (isOutput) preview?.Place(area);
                (isOutput ? OutputCard : InputCard).Update(isOutput, area);
                UpdateAreaSummary();
                ScheduleSave();
                Report(input.HasValue && output.HasValue ? "Ready. During translation, open Margin from the taskbar to pause or stop." : "Choose the other screen area.");
                return area;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Report("The display changed. Open the picker and choose the area again.");
        }
        finally
        {
            Show();
            Activate();
            if (preview is not null) preview.Show();
            (live ? Appearance.PreviewButton : trigger).Focus();
        }
        return null;
    }

    private void StartClicked(object sender, RoutedEventArgs args)
    {
        if (BundledOllama.Managed && SelectedModel.Provider == ApiProvider.Ollama &&
            (LocalCard.Busy || !LocalModels.Installed(SelectedModel)))
        {
            OpenSettings(false);
            Invalid(LocalCard.Action, LocalCard.Busy ? "Wait for the model download to finish." : $"Download {SelectedModel.Name} to start.");
            return;
        }
        if (Source.SelectedItem is not LanguageOption from) { Invalid(Source, "Choose an installed OCR language, or add one in Windows settings and reopen Margin."); return; }
        if (Target.SelectedItem is not LanguageOption to) { Invalid(Target, "Choose a translation language."); return; }
        var monitors = ScreenPlacement.Monitors();
        if (input is not { } read || !monitors.Any(m => SelectionGeometry.Fits(read, m))) { Invalid(InputCard.Choose, "Choose a source area on a connected display."); return; }
        if (output is not { } write || !monitors.Any(m => SelectionGeometry.Fits(write, m))) { Invalid(OutputCard.Choose, "Choose a translation area on a connected display."); return; }
        if (SelectionGeometry.Error(write, true, read) is { } problem) { Invalid(OutputCard.Choose, problem); return; }
        string key = KeyBox.Password.Trim();
        if (SelectedModel.Provider != ApiProvider.Ollama && !savedProviders.Contains(SelectedModel.Provider) && key.Length == 0) { Invalid(KeyBox, $"Enter your {SelectedModel.Provider} API key to start translation."); return; }
        preview?.Close();
        string region = SelectedModel.Provider == ApiProvider.Azure ? RegionBox.Text.Trim().ToLowerInvariant() : "";
        if (region.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) { Invalid(RegionBox, "Enter the Azure region identifier, for example westeurope."); return; }
        StartRequested?.Invoke(new(from, to, read, write) { Model = SelectedModel, AzureRegion = region }, key);
    }

    private void OpenScreenSettings(object sender, RoutedEventArgs args) => OpenSettings(false);
    // Keep focus on the category the user clicked so arrow keys stay on the tab strip.
    private static void SelectSettingsHeader(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var tab = (TabItem)sender;
        if (!new Rect(tab.RenderSize).Contains(e.GetPosition(tab))) return;
        tab.IsSelected = true;
        tab.Focus();
        e.Handled = true;
    }
    private void UpdateAreaSummary() => AreaSummary.Text = input is { } a && output is { } b
        ? $"Source {a.Width} × {a.Height}   ·   Overlay {b.Width} × {b.Height}" : "Choose the screen areas in Settings.";

    private void OpenSettings(bool voice)
    {
        SettingsTab.IsSelected = true;
        (voice ? CaptionSettings : ScreenSettings).IsSelected = true;
    }

    private void Invalid(Control control, string message)
    {
        if (control == KeyBox || control == RegionBox || control == InputCard.Choose || control == OutputCard.Choose) { OpenSettings(false); SettingsNotice.Text = message; }
        control.BringIntoView();
        control.Focus();
        Report(message);
    }

    internal void PromptForMissingKey(ApiProvider provider)
    {
        savedProviders.Remove(provider);
        CloseKeyEditor();
        Invalid(KeyBox, $"Enter your {provider} API key to start translation.");
    }

    private void PauseClicked(object sender, RoutedEventArgs args) => PauseRequested?.Invoke();
    private void StopClicked(object sender, RoutedEventArgs args) => StopRequested?.Invoke();

    private void OpenLanguages(object sender, RoutedEventArgs args)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true });
            Report("Add OCR under the language's options, then reopen Margin.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        { Report("In Windows Settings, open Time & language, then Language & region. Add OCR and reopen Margin."); }
    }

    public void SetSessionState(bool running, bool paused, string status)
    {
        bool starting = !live && running;
        if (running != live) ScreenPlacement.ExcludeSetupDuringCapture(this, running);
        live = running;
        Appearance.PreviewButton.Content = running ? "Move overlay" : preview is null ? "Preview overlay" : "Hide preview";
        ScreenServiceFields.IsEnabled = Fields.IsEnabled = !running;
        StateTitle.Text = running ? paused ? "Paused" : "Translating" : "Setup";
        PauseButton.Content = new AccessText { Text = paused ? "_Resume" : "_Pause" };
        AutomationProperties.SetName(PauseButton, paused ? "Resume" : "Pause");
        StartButton.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        StopButton.Visibility = PauseButton.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        Report(status);
        if (starting)
        {
            if (SelectedModel.Provider != ApiProvider.Ollama) savedProviders.Add(SelectedModel.Provider);
            CloseKeyEditor();
            // Withdraw setup immediately. An animated minimize can mix its labels with the PDF.
            Hide();
            WindowState = WindowState.Minimized;
            Show();
        }
    }

    private void Report(string message)
    {
        if (message == StatusLine.Text) return;
        StatusLine.Text = message;
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(StatusLine)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
