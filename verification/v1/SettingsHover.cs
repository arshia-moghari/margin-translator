using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Margin.Contracts;
using Margin.Desktop.Session;
using Margin.Desktop.Views;
using Margin.Translation;
using Margin.Voice;

namespace Verification;

internal static partial class Program
{
    static async Task SettingsNavigation()
    {
        var setup=new MainWindow([new("sv","Swedish")],false) { Topmost=true };
        using var mouse=new DesktopInput(Environment.ProcessId);
        setup.Show();
        try
        {
            await Presented();
            var hwnd=DesktopInput.Handle(setup);
            await mouse.FocusFixture(setup.PointToScreen(new(26,26)),hwnd);
            await mouse.Click(Center(setup.SettingsTab),hwnd);
            Console.WriteLine($"Opening: settings={setup.SettingsTab.IsSelected}, screen={setup.ScreenSettings.IsSelected}, form={setup.InputCard.IsVisible}");
            await Until(()=>setup.ScreenSettings.IsSelected && setup.InputCard.IsVisible,"initial screen settings");
            async Task Click(TabItem tab)
            {
                var point=Center(tab);
                await mouse.Move(point,hwnd);
                Check(DesktopInput.CursorIs(32649),"settings tab hand cursor");
                await mouse.Click(point,hwnd);
                await Until(()=>tab.IsSelected,"mouse selects "+tab.Header);
            }
            await Click(setup.CaptionSettings);
            Check(setup.VoiceSettingsHost.IsVisible && !setup.InputCard.IsVisible,"caption form shown alone");
            void LogFocus(string gesture)
            {
                var focus=System.Windows.Input.Keyboard.FocusedElement as FrameworkElement;
                Console.WriteLine($"{gesture}: focus={focus?.GetType().Name}/{focus?.Name}, settings={setup.SettingsTab.IsSelected}, screen={setup.ScreenSettings.IsSelected}, voice={setup.CaptionSettings.IsSelected}");
            }
            LogFocus("click");
            await mouse.Key(0x25,hwnd);
            LogFocus("left");
            await Until(()=>setup.ScreenSettings.IsSelected,"keyboard left to screen form");
            await mouse.Move(setup.PointToScreen(new(15,80)),hwnd);
            await OwnedSnapshot.Save(hwnd,0,Environment.ProcessId,Path.Combine(Evidence,"settings-screen-1.9.2.png"));
            await mouse.Key(0x27,hwnd);
            await Until(()=>setup.CaptionSettings.IsSelected,"keyboard right to caption form");
            await OwnedSnapshot.Save(hwnd,0,Environment.ProcessId,Path.Combine(Evidence,"settings-voice-1.9.2.png"));
            setup.Width=setup.MinWidth;
            await Presented();
            await Click(setup.ScreenSettings);
            await Click(setup.CaptionSettings);
            Console.WriteLine("PASS both categories with native mouse and hand cursor; left/right keys; both headers reachable at minimum width.");
        }
        finally {setup.Close();}
    }

    static async Task SettingsHover()
    {
        var folder = Directory.CreateTempSubdirectory("margin-settings-ui-");
        MainWindow Open() => new([new("sv","Swedish")],false,settingsDirectory:folder.FullName);
        var setup = Open();
        try
        {
            setup.Topmost=true;
            setup.WindowStartupLocation=WindowStartupLocation.CenterScreen;
            setup.Show(); await Presented();
            Check(!setup.KeyBox.IsVisible && !setup.Appearance.IsVisible,"no persistent controls on session tab");
            setup.SettingsTab.IsSelected=true; await Presented();
            Check(setup.KeyBox.IsVisible && setup.InputCard.IsVisible && setup.Appearance.IsVisible,"screen settings are reachable");
            foreach (var toggle in new[]{setup.Appearance.ShareOverlay,setup.Appearance.ReplacePage})
            {
                var tip = (ToolTip)toggle.ToolTip;
                tip.PlacementTarget=toggle; tip.IsOpen=true;
                await Presented();
                var border=(Border)VisualTreeHelper.GetChild(tip,0);
                static double Luminance(Brush value)
                {
                    var c=((SolidColorBrush)value).Color;
                    double Linear(byte b) { double v=b/255d; return v<=.04045?v/12.92:Math.Pow((v+.055)/1.055,2.4); }
                    return .2126*Linear(c.R)+.7152*Linear(c.G)+.0722*Linear(c.B);
                }
                double ink=Luminance(tip.Foreground), surface=Luminance(border.Background);
                Check(tip.Content is string { Length: >15 } && (Math.Max(ink,surface)+.05)/(Math.Min(ink,surface)+.05)>=4.5,"tooltip text and surface contrast");
                tip.IsOpen=false;
            }
            setup.Appearance.HoverMode.SelectedIndex=1;
            Check(setup.Appearance.SurfaceTransparency.SelectedValue is 15 && setup.CaptionAppearance.SurfaceTransparency.SelectedValue is 15 &&
                setup.CaptionAppearance.CaptionMode.SelectedIndex==0,"default transparency and continuous captions");
            setup.CaptionSettings.IsSelected=true;
            await Presented();
            var picker = setup.Voice.SourceApp;
            var zoom = new AudioApp(2301, 100, "zoom") { DisplayName="Zoom", Executable=@"C:\Test\Zoom.exe" };
            var child = zoom with { Id=3210, Started=200 };
            var separate = zoom with { Id=3555, Started=300 };
            var music = new AudioApp(4789, 90, "spotify") { DisplayName="Spotify", Executable=@"C:\Test\Spotify.exe" };
            var choices = AudioApp.BuildChoices([(zoom,true),(child,false),(music,false),(separate,true)],
                new Dictionary<int,int> { [3210]=3100, [3100]=2301, [4789]=2301 });
            Check(choices.Select(a=>a.Id).SequenceEqual([4789,2301,3555]) && choices[1].Label!=choices[2].Label
                && choices.All(a=>!a.ToString().Contains(a.Id.ToString())), "group only audio children, distinguish independent sources without PIDs");
            Check(AudioApp.BuildChoices([(child,false),(zoom with { Started=500 },true)],
                new Dictionary<int,int> { [3210]=2301 }).Length==2,"recycled parent id does not suppress audio");
            Check(PlaybackIconConverter.Load(null)==null && PlaybackIconConverter.Load(Path.Combine(Environment.SystemDirectory,"notepad.exe")) is { IsFrozen:true },
                "playback app name search, native icon and missing icon fallback");
            var source = picker.Items.Cast<AudioApp>().FirstOrDefault();
            if (source != null)
            {
                picker.SelectedItem = source;
                setup.Voice.ServiceSettings.RefreshApps.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(picker.SelectedItem is AudioApp refreshed && refreshed.Id==source.Id && refreshed.Started==source.Started &&
                    setup.Voice.PlaybackSummary.Text==refreshed.Label,"refresh keeps exact source and readable name");
            }
            using (var input=new DesktopInput(Environment.ProcessId))
            {
                var sessions = picker.ItemsSource;
                var hwnd = DesktopInput.Handle(setup);
                setup.WindowState=WindowState.Normal;
                setup.Activate();
                picker.BringIntoView();
                await Presented();
                if (DesktopInput.GetForegroundWindow()!=hwnd)
                    await input.FocusFixture(setup.PointToScreen(new(26,26)),hwnd);
                if (picker.Items.Count>0)
                {
                    await input.Click(Center(picker),hwnd);
                    await Until(()=>picker.IsDropDownOpen,"playback app popup");
                    var index=Math.Min(1,picker.Items.Count-1);
                    var entry=(ComboBoxItem)picker.ItemContainerGenerator.ContainerFromIndex(index);
                    var popup=((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(entry)).Handle;
                    await OwnedSnapshot.Save(hwnd,popup,Environment.ProcessId,Path.Combine(Evidence,"playback-apps.png"));
                    await input.Click(Center(entry),popup);
                    Check(!picker.IsDropDownOpen && picker.SelectedIndex==index,"mouse picks source");
                }
                picker.ItemsSource = new[] { music with { DisplayName="Slack" }, music, zoom };
                picker.SelectedIndex=2;
                await input.Click(Center(picker),hwnd);
                await Until(()=>picker.IsDropDownOpen,"playback keyboard popup");
                await input.Key(0x53,hwnd);
                Check(picker.Items.Count==2,$"S filters to Slack and Spotify ({picker.Items.Count}, {setup.Voice.ServiceSettings.Query.Text})");
                await input.Key(0x50,hwnd);
                Check(picker.Items.Count==1 && ReferenceEquals(picker.Items[0],music),$"SP filters to Spotify ({picker.Items.Count}, {setup.Voice.ServiceSettings.Query.Text})");
                await input.Key(0x0D,hwnd);
                Check(ReferenceEquals(picker.SelectedItem,music) && !picker.IsDropDownOpen,"typing SP then Enter selects Spotify");
                await input.Click(Center(picker),hwnd);
                await input.Key(0x5A,hwnd);
                await input.Key(0x58,hwnd);
                Check(picker.Items.Count==0 && picker.IsDropDownOpen,"unmatched prefix");
                await input.Key(0x08,hwnd);
                Check(picker.Items.Count==1,"Backspace recovers from empty filter");
                await input.Key(0x1B,hwnd);
                Check(picker.Items.Count==3 && ReferenceEquals(picker.SelectedItem,music),"Escape restores source and full list");
                await input.Click(Center(picker),hwnd);
                await input.Key(0x53,hwnd);
                var match=(ComboBoxItem)picker.ItemContainerGenerator.ContainerFromIndex(0);
                var results=((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(match)).Handle;
                await input.Click(Center(match),results);
                Check(picker.Items.Count==3 && picker.SelectedIndex==0 && setup.Voice.PlaybackSummary.Text=="Slack",
                    "clicking a filtered result commits the selected app and resets the search");
                picker.ItemsSource = sessions;
                setup.Topmost=false;
            }
            Console.WriteLine("PASS playback app groups, names, icons, mouse selection and SP keyboard search.");
            setup.CaptionAppearance.CaptionMode.SelectedIndex=1;
            setup.CaptionAppearance.AppearanceGroup.IsExpanded=true;
            setup.CaptionAppearance.Typeface.SelectedItem="Georgia";
            setup.CaptionAppearance.TextSize.SelectedItem="24 pt";
            setup.CaptionAppearance.SurfaceTransparency.SelectedValue=40;
            setup.CaptionAppearance.PreviewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Presented();
            var preview=Application.Current.Windows.OfType<CaptionWindow>().Single();
            preview.Left=40; preview.Top=52; preview.Width=390; preview.Height=180;
            await Presented();
            var bounds=preview.ReadPlacement();
            Check(preview.IsVisible && preview.CaptionText.Contains("Stockholm") && bounds!=null,"caption preview and window bounds");
            setup.Close();
            setup=Open(); setup.Show();
            Check(setup.Appearance.Value.WordHover && setup.Appearance.Value.Font!="Georgia" &&
                setup.Appearance.SurfaceTransparency.SelectedValue is 15 && setup.CaptionAppearance.CaptionMode.SelectedIndex==1 &&
                setup.CaptionAppearance.Value is { Font:"Georgia", FontSizePoints:24, BackgroundOpacity:60, SubtitleMode:true },"independent styles survive restart");
            setup.CaptionAppearance.PreviewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Presented();
            Check(Application.Current.Windows.OfType<CaptionWindow>().Single().ReadPlacement()==bounds,"caption placement survives restart");
            Console.WriteLine("PASS Settings, real tooltip contrast, independent appearance, caption preview, size and placement across restart.");
            var row=new DisplaySegment("r",[new("Mötet",new(0,0,50,12)),new("börjar",new(55,0,50,12))],"Now the meeting begins.",[new(0,1,4,11)]);
            Check(HoverSelection.ForMode((row,0),false)==new HoverMark("r",0,row.Translation.Length,true),"whole sentence with alignment");
            Check(HoverSelection.ForMode((row,0),true)==new HoverMark("r",4,11,false),"reordered one-to-many alignment");
            using var wire=new Wire("en");
            using var http=new HttpClient(wire);
            using var translator=new LiveTranslation(http,"fixture","sv","en");
            var single=await translator.LookupWordAsync(row,1,default);
            var repeated=await translator.LookupWordAsync(row with {Translation="It begins and begins."},1,default);
            Check(single==("begins",16) && repeated==("begins",-1),"unique word match, ambiguous occurrence stays unmarked");
            Console.WriteLine("PASS whole sentence, reordered equivalent and contextual lookup with repeated target using fixture provider.");
            setup.Close();
            await PointerWordLookup();
        }
        finally { setup.Close(); folder.Delete(true); }
    }

    static async Task PointerWordLookup()
    {
        var image=new Image { Source=Raster(Wire.A),Stretch=Stretch.Fill };
        var paper=new Window { Content=image, Title="Margin hover test", WindowStyle=WindowStyle.None,
            ResizeMode=ResizeMode.NoResize,Width=Width,Height=Height,Left=30,Top=50,Topmost=true };
        paper.Show(); await Presented();
        var reader=new HistorySource(image);
        reader.Show(Wire.A);
        var window=new MainWindow(reader.GetSourceLanguages(),true);
        using var wire=new Wire("en");
        (int X,int Y)? pointer=null;
        using var controller=new SessionController(window,reader,new HttpClient(wire),_=>"fixture",(_,_)=>{},()=>pointer);
        try
        {
            var monitor=ScreenPlacement.Monitors().First(m=>m.Contains(0,0));
            window.UpdateOutputArea(new(monitor.Right-430,monitor.Bottom-220,400,170));
            window.Show();
            window.StartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var overlay=Application.Current.Windows.OfType<OverlayWindow>().Single();
            await Until(()=>overlay.Lines.Children.Count==1,"fixture translation");
            var origin=image.PointToScreen(new(15,4));
            var first=((int)origin.X+8,(int)origin.Y+8);
            var second=(first.Item1+90,first.Item2);
            pointer=first;
            await Until(()=>Bold(overlay)==wire.Translate(Wire.A),"pointer selects entire sentence");
            window.Appearance.HoverMode.SelectedIndex=1;
            await Until(()=>Bold(overlay)=="the meeting","direct word alignment");
            pointer=second;
            await Until(()=>Bold(overlay)=="begins" && overlay.WordHint.Text.Contains("börjar"),"contextual lookup");
            pointer=first;
            await Until(()=>Bold(overlay)=="the meeting","back to aligned word");
            pointer=second;
            await Until(()=>Bold(overlay)=="begins","cached contextual lookup");
            Check(wire.Requests.Count==2,"lookup sends once and reuses result");
            Console.WriteLine("PASS controlled pointer selects whole sentence, moves to direct and looked-up words, and reuses lookup.");
        }
        finally { controller.Dispose(); window.Close(); paper.Close(); }
    }
}
