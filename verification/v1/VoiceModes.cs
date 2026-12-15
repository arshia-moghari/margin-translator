using System.Diagnostics;
using System.IO;
using System.Media;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Margin.Contracts;
using Margin.Desktop.Session;
using Margin.Desktop.Views;
using Margin.Voice;

namespace Verification;

internal static partial class Program
{
    static int PlaybackFixture(string path)
    {
        using var player = new SoundPlayer(path);
        player.Load();
        var application = new Application();
        var window = new Window { Title="Margin synthetic Swedish audio",Width=250,Height=90,ShowActivated=false };
        window.Loaded += async (_,_) =>
        {
            while (await Task.Run(Console.ReadLine) is { } cmd)
            {
                if (cmd=="exit") break;
                if (cmd=="play") player.Play();
            }
            player.Stop(); window.Close();
        };
        return application.Run(window);
    }

    static async Task VoiceModes(string wav, bool online)
    {
        Check(File.Exists(wav),"Synthetic fixture WAV is required.");
        var info = new ProcessStartInfo(Environment.ProcessPath!) {UseShellExecute=false,RedirectStandardInput=true,CreateNoWindow=true};
        if (Path.GetFileNameWithoutExtension(info.FileName)=="dotnet") info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        info.ArgumentList.Add("--voice-player"); info.ArgumentList.Add(Path.GetFullPath(wav));
        using var player = Process.Start(info)!;
        using var otherPlayer = online ? null : Process.Start(info);
        var setup = new MainWindow([new("sv","Swedish")],true);
        var fixture = new Window { Content=new Image(),Width=400,Height=140,ShowActivated=false };
        fixture.Show(); await Presented();
        var reader = new HistorySource((Image)fixture.Content); reader.Show(Wire.A);
        using var session = new SessionController(setup,reader,new HttpClient(new Wire("en")),_=>"synthetic-screen-key",(_,_)=>{});
        var panel = setup.Voice;
        var tabs = (TabControl)setup.Content;
        void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var clock = new Stopwatch();
        int connections=0;
        Action<CaptionUpdate>? emit=null;
        CancellationToken captureToken=default;
        try
        {
            await Until(()=>{player.Refresh(); return player.MainWindowHandle!=0;},"fixture process window");
            if (!online)
            {
                panel.ReadKey = _ => "fixture";
                panel.Translate = async (options,key,stream,show,token) =>
                {
                    int generation=Interlocked.Increment(ref connections);
                    emit=show; captureToken=token;
                    show(new(CaptionChange.Listening));
                    bool heard=false;
                    await foreach (var packet in stream.WithCancellation(token))
                    {
                        if (generation==1 && !heard && HasSignal(packet))
                        {
                            heard=true;
                            show(new(CaptionChange.Partial,"Partial caption"));
                            await Task.Delay(150,token);
                            show(new(CaptionChange.Final,"Final caption."));
                        }
                    }
                };
            }
            setup.Show(); tabs.SelectedIndex=1; await Presented();
            var app = panel.SourceApp.Items.Cast<AudioApp>().Single(a=>a.Id==player.Id);
            panel.SourceApp.SelectedItem=app;
            Click(panel.Toggle);
            var subtitles = Application.Current.Windows.OfType<CaptionWindow>().Single();
            async Task WaitVoice(Func<bool> satisfied, string operation, int seconds=15)
            {
                var elapsed=Stopwatch.StartNew();
                while (!satisfied())
                {
                    if (elapsed.Elapsed.TotalSeconds>seconds || panel.Options.IsEnabled)
                        throw new Exception(operation + ": " + panel.Status.Text + " Caption: " + subtitles.CaptionText);
                    await Task.Delay(25);
                }
            }
            await WaitVoice(()=>panel.Status.Text.StartsWith("Listening"),"connecting to caption service",22);
            Check(!Application.Current.Windows.OfType<OverlayWindow>().Any(),"voice only");
            if (otherPlayer is not null)
            {
                await Until(()=>{otherPlayer.Refresh(); return otherPlayer.MainWindowHandle!=0;},"second fixture process");
                await otherPlayer.StandardInput.WriteLineAsync("play");
                await Task.Delay(1500);
                Check(subtitles.CaptionText.Length==0,"another app's audio leaked into captions");
                Console.WriteLine("PASS separate playback process excluded.");
            }
            tabs.SelectedIndex=0;
            Click(setup.StartButton);
            var screen=Application.Current.Windows.OfType<OverlayWindow>().Single();
            await Until(()=>screen.Lines.Children.Count==1,"screen translation during captions");
            clock.Start();
            await player.StandardInput.WriteLineAsync("play");
            await WaitVoice(()=>subtitles.CaptionText.Length>0,"first visible subtitle");
            Console.WriteLine($"First caption {clock.ElapsedMilliseconds} ms from playback command: {subtitles.CaptionText}");
            if (online)
            {
                await WaitVoice(()=>subtitles.CaptionText.Contains("train",StringComparison.OrdinalIgnoreCase) &&
                    subtitles.CaptionText.Contains("Stockholm",StringComparison.OrdinalIgnoreCase),"Swedish train sentence in English");
                Console.WriteLine("Translated synthetic audio: "+subtitles.CaptionText);
            }
            else
            {
                await WaitVoice(()=>subtitles.CaptionText=="Final caption.","interim replaced by final");
                var editor=setup.CaptionAppearance;
                var surface=(Border)subtitles.Content;
                Check(editor.SurfaceTransparency.SelectedValue is 15 && setup.Appearance.SurfaceTransparency.SelectedValue is 15 &&
                    (SystemParameters.HighContrast || ((SolidColorBrush)surface.Background).Color.A==217),"15% transparency");
                emit!(new(CaptionChange.Final,"Next caption."));
                await WaitVoice(()=>subtitles.CaptionText=="Final caption.\nNext caption.","default continuous transcript");
                editor.CaptionMode.SelectedIndex=1;
                Check(subtitles.CaptionText=="Next caption.","switch to current subtitle");
                emit(new(CaptionChange.Partial,string.Join(" ",Enumerable.Repeat("Here is a longer caption that needs more room.",6))+
                    " The last words remain visible."));
                await WaitVoice(()=>subtitles.CaptionText.EndsWith("remain visible."),"long cue");
                await Presented();
                var viewer=subtitles.Reader;
                var captionText=(TextBlock)viewer.Content;
                Check(viewer.ScrollableHeight>0 && Math.Abs(viewer.VerticalOffset-viewer.ScrollableHeight)<1 &&
                    viewer.ViewportHeight<=captionText.LineHeight*2+1 && viewer.ComputedVerticalScrollBarVisibility!=Visibility.Visible,
                    "long subtitles follow the latest two lines");
                Picture(surface,"captions-wrapped-1.9.7.png");
                emit(new(CaptionChange.Partial,"The next"));
                await WaitVoice(()=>subtitles.CaptionText=="The next","interim replaces previous cue");
                emit(new(CaptionChange.Final,"The next train leaves in ten minutes."));
                await WaitVoice(()=>subtitles.CaptionText=="The next train leaves in ten minutes.","final replaces interim");
                editor.SurfaceTransparency.SelectedValue=35;
                Check(setup.Appearance.SurfaceTransparency.SelectedValue is 15 && (SystemParameters.HighContrast ||
                    ((SolidColorBrush)surface.Background).Color.A==166),"independent live caption transparency");
                editor.SurfaceTransparency.SelectedValue=15;
                await Presented();
                Picture(surface,"captions-playing-1.9.7.png");
                using var mouse=new DesktopInput(Environment.ProcessId);
                var handle=DesktopInput.Handle(subtitles);
                async Task Press(Button control)
                {
                    Check(control.IsEnabled && control.IsVisible,"visible caption toolbar control");
                    await mouse.FocusFixture(Center(control),handle);
                }
                var oldEmit=emit;
                var oldToken=captureToken;
                await Press(subtitles.ToggleCaptions);
                await WaitVoice(()=>AutomationProperties.GetName(subtitles.ToggleCaptions)=="Start voice captions","overlay stop");
                Check(oldToken.IsCancellationRequested && screen.IsVisible && subtitles.IsVisible && connections==1,"capture stopped independently");
                oldEmit(new(CaptionChange.Final,"Stale result"));
                await Presented();
                Check(subtitles.CaptionText=="The next train leaves in ten minutes.","stop retained last subtitle");
                Picture(surface,"captions-paused-1.9.7.png");
                await Press(subtitles.ClearCaptions);
                Check(subtitles.CaptionText=="" && connections==1,"clear while stopped does not reconnect");
                await Press(subtitles.ToggleCaptions);
                await WaitVoice(()=>connections==2 && panel.Status.Text.StartsWith("Listening"),"overlay start");
                emit!(new(CaptionChange.Append,"The price is 3."));
                emit(new(CaptionChange.Append,"50 euros."));
                await WaitVoice(()=>subtitles.CaptionText=="The price is 3.50 euros.","streamed decimal");
                emit(new(CaptionChange.Append," "));
                emit(new(CaptionChange.Append,"Next"));
                emit(new(CaptionChange.Append," stop."));
                await WaitVoice(()=>subtitles.CaptionText=="Next stop.","replace streamed sentence");
                await WaitVoice(()=>subtitles.CaptionText.Length==0,"idle subtitle cleared",8);
                editor.CaptionMode.SelectedIndex=0;
                Check(subtitles.CaptionText=="The price is 3.50 euros. Next stop.","restore transcript after subtitles");
                oldEmit=emit;
                oldToken=captureToken;
                await Press(subtitles.ClearCaptions);
                await WaitVoice(()=>connections==3 && panel.Status.Text.StartsWith("Listening"),"refresh live capture");
                oldEmit(new(CaptionChange.Final,"Stale result"));
                emit!(new(CaptionChange.Final,"Fresh audio."));
                await WaitVoice(()=>subtitles.CaptionText=="Fresh audio.","clear isolates late provider events");
                Check(oldToken.IsCancellationRequested && screen.IsVisible,"clear restarts voice only");
                Console.WriteLine("PASS mouse Clear, Stop, Start, capture cancellation, reconnect, late events, both caption formats, idle expiry and transparency.");
            }
            Click(setup.StopButton);
            Check(subtitles.IsVisible && !screen.IsVisible,"stopping screen keeps voice running");
            Click(setup.StartButton);
            var second=Application.Current.Windows.OfType<OverlayWindow>().Single();
            await Until(()=>second.Lines.Children.Count==1,"restart screen while voice runs");
            Click(panel.Toggle);
            await Until(()=>panel.Options.IsEnabled && !subtitles.IsVisible,"voice stopped");
            Check(second.IsVisible,"stopping voice keeps screen translation running");
            Console.WriteLine("PASS voice only, screen only, simultaneous screens, independent stops.");
        }
        finally
        {
            panel.Shutdown(); session.Dispose(); setup.Close(); fixture.Close();
            if (otherPlayer is not null)
            {
                await otherPlayer.StandardInput.WriteLineAsync("exit");
                await otherPlayer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            await player.StandardInput.WriteLineAsync("exit");
            await player.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    static bool HasSignal(byte[] data)
    {
        for (int i=0;i+1<data.Length;i+=2)
            if (Math.Abs((int)BitConverter.ToInt16(data,i))>180) return true;
        return false;
    }
}
