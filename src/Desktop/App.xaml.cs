using System.Windows;
using Margin.Capture;
using Margin.Contracts;
using Margin.Desktop.Credentials;
using Margin.Desktop.Session;
using Margin.Desktop.Views;
using Margin.Translation;

namespace Margin.Desktop;

public partial class App : Application
{
    private SessionController? _session;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var reader = new ScreenReader();
        IReadOnlyList<LanguageOption> sources;
        string? warning = null;
        try { sources = reader.GetSourceLanguages(); }
        catch { sources = []; warning = "OCR could not start. Check the installed OCR models and reopen Margin."; }
        bool HasKey(ApiProvider provider)
        {
            try { return !string.IsNullOrEmpty(ProviderCredential.Read(provider)); }
            catch { warning = "Windows Credential Manager is unavailable. Check access before starting a session."; return false; }
        }
        const string preferences = @"HKEY_CURRENT_USER\Software\Margin.LiveTranslator";
        string? preferred = null;
        string? region = null;
        try {
            preferred = Microsoft.Win32.Registry.GetValue(preferences, "TranslationModel", null) as string;
            region = Microsoft.Win32.Registry.GetValue(preferences, "AzureRegion", null) as string;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { }
        var window = new Views.MainWindow(sources, HasKey(ApiProvider.Gemini), HasKey(ApiProvider.OpenAI), BundledOllama.Included ? TranslationModel.Local.Id : preferred,
            Enum.GetValues<ApiProvider>().Where(p => p is ApiProvider.Azure or ApiProvider.DeepL && HasKey(p)).ToArray(), region,
            settingsDirectory: ViewModels.SessionPreferences.DirectoryPath);
        MainWindow = window;
        _session = new SessionController(window, reader);
        if (warning is not null) window.SetSessionState(false, false, warning);
        window.Show();
    }
    protected override void OnExit(ExitEventArgs e)
    {
        _session?.Dispose();
        BundledOllama.Shutdown();
        base.OnExit(e);
    }
}
