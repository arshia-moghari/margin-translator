using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Margin.Capture;
using Margin.Contracts;
using Margin.Desktop.Session;
using Margin.Desktop.Views;

namespace Verification;

internal static partial class Program
{
    sealed class OwnedReader(nint hwnd, Point origin) : IScreenReader
    {
        public IReadOnlyList<LanguageOption> GetSourceLanguages() => new ScreenReader().GetSourceLanguages();
        public async IAsyncEnumerable<ScreenFrame> ReadAsync(PixelRect input, string language,
            [EnumeratorCancellation] CancellationToken token)
        {
            var item = CaptureInterop.CreateItem(hwnd,window:true);
            var crop = input with { X=input.X-(int)origin.X, Y=input.Y-(int)origin.Y };
            using var capture = new RegionCapture(item,crop);
            using var ocr = new LocalOcr(language);
            await foreach (var frame in ScreenReader.ReadFramesAsync(capture,ocr,input,()=>{},token)) yield return frame;
        }
    }

    static Point Center(FrameworkElement element)
    {
        element.BringIntoView(); element.UpdateLayout();
        return element.PointToScreen(new(element.ActualWidth/2,element.ActualHeight/2));
    }
    static async Task Until(Func<bool> test, string condition)
    {
        var watch=Stopwatch.StartNew();
        while (!test()) { if (watch.Elapsed.TotalSeconds>7) throw new Exception(condition); await Task.Delay(20); }
    }
    static Window Picker() => Application.Current.Windows.OfType<Window>().Single(w => w.IsActive && w.GetType().Name=="Pane");

    static async Task Desktop()
    {
        using var input = new DesktopInput(Environment.ProcessId);
        var image = new Image { Source = Raster(Wire.A,Wire.B,Wire.C), Stretch=Stretch.Fill };
        var fixture = new Window { Width=Width,Height=Height,Content=image,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,
            Left=15,Top=SystemParameters.WorkArea.Height*.48,ShowInTaskbar=false,ShowActivated=false,Title="Owned Swedish synthetic presentation" };
        fixture.Show(); await Presented();
        var root = DesktopInput.Handle(fixture);
        var reader = new OwnedReader(root,image.PointToScreen(new(0,0)));
        var setup = new MainWindow(reader.GetSourceLanguages(),false);
        using var wire = new Wire("fa");
        string? stored = null;
        using var controller = new SessionController(setup,reader,new HttpClient(wire),_=>stored,(_,key)=>stored=key);
        T Field<T>(string name) where T:FrameworkElement => (T)setup.FindName(name);
        setup.Show(); setup.Activate();
        var window = DesktopInput.Handle(setup);
        try
        {
            if (DesktopInput.GetForegroundWindow()!=window)
            {
                setup.Topmost=true;
                await Presented();
                await input.FocusFixture(setup.PointToScreen(new(25,25)),window);
                setup.Topmost=false;
            }
            await Until(()=>DesktopInput.GetForegroundWindow()==window,"setup could not take foreground");
            async Task Click(FrameworkElement elem) => await input.Click(Center(elem),window);
            async Task Select(string name,string tag,string filename)
            {
                var box=Field<ComboBox>(name);
                await input.Move(Center(box),window);
                Check(DesktopInput.CursorIs(32649),name+" lacks native hand cursor");
                await Click(box);
                await Until(()=>box.IsDropDownOpen,name+" did not open by mouse");
                var option=box.Items.Cast<LanguageOption>().Single(l=>l.Tag==tag);
                var entry=(ComboBoxItem)box.ItemContainerGenerator.ContainerFromItem(option);
                entry.BringIntoView(); await Presented();
                var popup=((HwndSource)PresentationSource.FromVisual(entry)).Handle;
                await OwnedSnapshot.Save(window,popup,Environment.ProcessId,Path.Combine(Evidence,filename));
                await input.Click(Center(entry),popup);
                Check(!box.IsDropDownOpen && Equals(box.SelectedItem,option),name+" mouse selection");
                Console.WriteLine("PASS opened, inspected and selected "+name);
            }
            await Select("Source","sv","source-popup.png");
            await Select("Target","fa","target-popup.png");
            setup.SettingsTab.IsSelected=true; await Presented();
            var keyBox=Field<PasswordBox>("KeyBox");
            await input.Move(Center(keyBox),window); Check(DesktopInput.CursorIs(32513),"API key lacks I-beam");
            await Click(keyBox); Check(keyBox.IsKeyboardFocusWithin,"keyboard focus did not reach key field");
            // Only our controller's in-memory store receives this deliberately noncredential string.
            keyBox.Password="fixture-only";
            await OwnedSnapshot.Save(window,0,Environment.ProcessId,Path.Combine(Evidence,"setup.png"));
            Button Choose(string card) => (Button)Field<AreaCard>(card).FindName("Choose");
            await Click(Choose("InputCard"));
            await input.Key(0x1b,DesktopInput.Handle(Picker()));
            Check(AutomationProperties.GetName(Choose("InputCard")).Contains("Adjust",StringComparison.OrdinalIgnoreCase),"cancel retains default area");
            async Task Draw(string card,Point a,Point b)
            {
                await Click(Choose(card)); var pane=Picker(); var picker=DesktopInput.Handle(pane);
                await input.Move(a,picker); input.MouseButton(true,picker); await Task.Delay(60);
                await input.Move(new((a.X+b.X)/2,(a.Y+b.Y)/2),picker);
                await input.Move(b,picker); input.MouseButton(false,picker); await Task.Delay(60);
                await input.Key(0x27,picker); await input.Key(0x25,picker);
                await input.Key(0x27,picker,0x10); await input.Key(0x25,picker,0x10);
                await input.Key(0x0d,picker);
                await Until(()=>!pane.IsVisible,"picker did not accept drag");
            }
            var a=image.PointToScreen(new(2,1));var b=image.PointToScreen(new(Width-2,133));
            await Draw("InputCard",a,b);
            await Draw("OutputCard",a,b);
            // Source is left of output. Both fit on the primary display at its current physical scaling.
            var outX=b.X+24; double outWidth=Math.Min(570,GetSystemMetrics(0)-outX-22);
            Check(outWidth>=144,"source and output cannot fit side by side");
            await Draw("OutputCard",new(outX,a.Y),new(outX+outWidth,a.Y+210));
            var sourceName=AutomationProperties.GetName(Choose("InputCard"));
            Check(sourceName.Contains("Adjust",StringComparison.OrdinalIgnoreCase),"source area not committed");
            var start=Field<Button>("StartButton");
            ((TabControl)setup.Content).SelectedIndex=0; await Presented();
            await input.Move(Center(start),window); Check(DesktopInput.CursorIs(32649),"Start lacks hand cursor");
            await Click(start); 
            OverlayWindow? overlay=null;
            await Until(()=> (overlay=Application.Current.Windows.OfType<OverlayWindow>().FirstOrDefault())!=null,"overlay was not created");
            var active=overlay!;
            var lines=(StackPanel)active.FindName("Lines");
            var indicator=(TextBlock)active.FindName("Indicator");
            await Until(()=>lines.Children.Count==3,"first translation not visible");
            Check(lines.FlowDirection==FlowDirection.RightToLeft && stored=="fixture-only","RTL or isolated credentials");
            fixture.Activate(); await Until(()=>DesktopInput.GetForegroundWindow()==root,"fixture foreground");
            // Position inside the first word of the raster, and leave the physical pointer stationary during the scroll.
            var first=image.PointToScreen(new(25,23));
            await input.Move(first,root); await Until(()=>Bold(active)==wire.Translate(Wire.A),"real pointer did not select full Persian sentence");
            setup.Appearance.HoverMode.SelectedIndex=1;
            await Until(()=>Bold(active)=="جلسه","word mode did not select the aligned Persian equivalent");
            setup.Appearance.HoverMode.SelectedIndex=0;
            Check(wire.Requests.Count==1,"hover issued an extra request");
            image.Source=Raster(Wire.B,Wire.C,Wire.D);
            await Until(()=>Bold(active)==wire.Translate(Wire.B) && lines.Children.Count==3,"stationary pointer missed scrolled sentence");
            Check(wire.Requests.Count==2 && wire.Requests[1].SequenceEqual([Wire.D]),"real scroll did not request exactly D");
            Picture((FrameworkElement)active.Content,"overlay-fa.png");
            var ambiguous=image.PointToScreen(new(26,63)); await input.Move(ambiguous,root);
            await Until(()=>Bold(active)==wire.Translate(Wire.C),"physical pointer sentence fallback");
            await input.Move(image.PointToScreen(new(Width-10,120)),root); await Until(()=>Bold(active)==null,"physical pointer exit");
            Check(DesktopInput.GetForegroundWindow()==root && wire.Requests.Count==2,"source focus lost or hover sent request");
            setup.WindowState=WindowState.Normal; setup.Activate(); await Presented();
            await Click(Field<Button>("PauseButton"));
            Check(indicator.Text.Contains("Paused",StringComparison.OrdinalIgnoreCase),"pause status");
            image.Source=Raster(Wire.A); await Task.Delay(450);
            Check(wire.Requests.Count==2,"requests while paused");
            await Click(Field<Button>("PauseButton")); await Until(()=>lines.Children.Count==1,"resume did not refresh source");
            setup.WindowState=WindowState.Normal; setup.Activate(); await Presented();
            await Click(Field<Button>("StopButton"));
            Check(!active.IsVisible && start.IsVisible,"stop left an overlay or disabled start");
            Console.WriteLine("PASS real mouse and keyboard ROI cancel/draw/adjust/overlap, source and output, start, live Swedish-to-Persian, RTL, scroll, stationary pointer, phrase, fallback, exit, pause/resume/stop.");
        }
        finally { controller.Dispose(); setup.Close(); fixture.Close(); }
    }
}
