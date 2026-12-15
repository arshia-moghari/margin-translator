using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Margin.Contracts;
using Margin.Desktop.Session;
using Margin.Desktop.ViewModels;
using Margin.Desktop.Views;

namespace Verification;

internal static partial class Program
{
    sealed class RejectNext(Wire inner) : DelegatingHandler(inner)
    {
        internal bool Reject;
        internal readonly TaskCompletionSource Continue = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (Reject) return new(HttpStatusCode.Unauthorized);
            await Continue.Task.WaitAsync(token);
            return await base.SendAsync(request, token);
        }
    }

    static async Task PreferencesAndStatus()
    {
        var folder = Directory.CreateTempSubdirectory("margin-settings-");
        var languages = new LanguageOption[] { new("sv","Swedish"), new("en","English") };
        var keys = new Dictionary<ApiProvider,string>();
        MainWindow Open() => new(languages,keys.ContainsKey(ApiProvider.Gemini),
            settingsDirectory:folder.FullName, saveReplacementKey:(provider,key)=>keys[provider]=key);
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var monitor = ScreenPlacement.Monitors().First(m=>m.Contains(0,0));
        var output = new PixelRect(monitor.X+50,monitor.Y+80,300,160);
        var input = SelectionGeometry.Initial(monitor);
        var before = new SessionPreferences(Input:input);
        before.SaveChanges(folder.FullName,new());
        var first = Open();
        first.Show();
        first.SettingsTab.IsSelected = true;
        await Presented();
        first.KeyBox.Password="fixture-only";
        Click((Button)first.KeyActions.Children[0]);
        Check(first.SavedKeyRow.IsVisible && keys[ApiProvider.Gemini]=="fixture-only","first key saved before Start");
        first.Target.SelectedItem=first.Target.Items.Cast<LanguageOption>().Single(l=>l.Tag=="fa");
        first.Source.SelectedItem=languages[1];
        first.ModelPicker.SelectedItem=TranslationModel.Azure;
        first.RegionBox.Text="westeurope";
        first.UpdateOutputArea(output);
        first.Appearance.Typeface.SelectedItem="Tahoma";
        first.Appearance.TextSize.SelectedItem="24 pt";
        first.Appearance.ReplacePage.IsChecked=false;
        first.Appearance.ShareOverlay.IsChecked=true;
        await Until(()=>SessionPreferences.Load(folder.FullName).Output==output,"autosave during setup");
        first.Appearance.SurfaceTransparency.SelectedValue=35;
        first.Close();
        var reopened = Open();
        reopened.Show();
        Check(reopened.Appearance.Value is { Font:"Tahoma",FontSizePoints:24,BackgroundOpacity:65,ShareOverlay:true,KeepHistory:true } &&
            reopened.Source.SelectedItem is LanguageOption { Tag:"en" } && reopened.Target.SelectedItem is LanguageOption {Tag:"fa"} &&
            Equals(reopened.ModelPicker.SelectedItem,TranslationModel.Azure) && reopened.RegionBox.Text=="westeurope","settings restored");
        reopened.ModelPicker.SelectedItem=TranslationModel.Hydrogen;
        reopened.SettingsTab.IsSelected=true;
        await Presented();
        bool restoredKey = reopened.SavedKeyRow.IsVisible;
        ((TabControl)reopened.Content).SelectedIndex=0;
        SessionOptions? options=null;
        reopened.StartRequested+=(o,_)=>options=o;
        Click(reopened.StartButton);
        Check(restoredKey && options?.Input==input && options.Output==output,"restored areas reach Start");
        reopened.Close();
        Check(!File.ReadAllText(Path.Combine(folder.FullName,"session-settings.json")).Contains("fixture-only"),"settings do not contain the key");
        var stored=SessionPreferences.Load(folder.FullName);
        (stored with { Output=new(int.MaxValue,0,500,500), Source="missing" }).SaveChanges(folder.FullName,stored);
        var fallback=Open();
        fallback.StartRequested+=(o,_)=>options=o;
        Click(fallback.StartButton);
        Check(options?.Source.Tag=="sv" && options.Input==input && options.Output==SelectionGeometry.Defaults(monitor).Output,"invalid monitor and language fallbacks");
        fallback.Close();
        File.Delete(Path.Combine(folder.FullName,"session-settings.json"));
        File.Delete(Path.Combine(folder.FullName,"overlay-appearance.json"));
        folder.Delete();
        Console.WriteLine("PASS autosave, close/reopen, first key, layout, appearance and display fallback.");

        var paper = new Image();
        var fixture = new Window { Content=paper, Width=560, Height=220 };
        fixture.Show(); await Presented();
        var reader = new HistorySource(paper);
        var setup = new MainWindow(reader.GetSourceLanguages(),true);
        using var wire = new Wire("en");
        var replies = new RejectNext(wire);
        using var session = new SessionController(setup,reader,new HttpClient(replies),_=>"fixture-only",(_,_)=>{});
        setup.Appearance.ReplacePage.IsChecked=false;
        setup.UpdateOutputArea(output);
        setup.Show();
        Click(setup.StartButton);
        try
        {
            var overlay=Application.Current.Windows.OfType<OverlayWindow>().Single();
            await Until(()=>overlay.EmptyMessage.IsVisible && overlay.EmptyMessage.Text.Contains("Waiting"),"waiting for text");
            reader.Show(Wire.A);
            await Until(()=>overlay.EmptyMessage.Text.Contains("Translating"),"pending request");
            replies.Continue.SetResult();
            await Until(()=>overlay.Lines.Children.Count==1 && !overlay.SessionNotice.IsVisible,"completed translation");
            replies.Reject=true;
            reader.Show(Wire.A,Wire.B);
            await Until(()=>overlay.SessionNotice.IsVisible && overlay.SessionNotice.Text.Contains("API key"),"provider error visible alongside previous translation");
            Check(overlay.Lines.Children.Count==1,"provider failure keeps earlier translation");
            Click(setup.PauseButton);
            Check(overlay.SessionNotice.Text=="Paused","pause visible");
            Console.WriteLine("PASS waiting, in-flight request, success, HTTP 401 with retained translation, pause.");
        }
        finally { session.Dispose(); setup.Close(); fixture.Close(); }
    }
}
