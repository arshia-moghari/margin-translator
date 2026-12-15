using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Margin.Capture;
using Margin.Contracts;
using Margin.Desktop.Session;
using Margin.Desktop.Views;

namespace Verification;

internal static partial class Program
{
    sealed class DelayedReply(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public int HoldNext;
        public CancellationToken HeldToken { get; private set; }
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var response = await base.SendAsync(request,token);
            if (Interlocked.Exchange(ref HoldNext,0) != 0)
            {
                HeldToken = token;
                Started.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(15));
            }
            return response;
        }
    }

    sealed class HistorySource(Image image) : IScreenReader
    {
        private volatile ScreenFrame frame = new([]);
        public IReadOnlyList<LanguageOption> GetSourceLanguages() => [new("sv","Swedish")];
        public void Show(params string[] texts)
        {
            image.Source = Raster(texts);
            var lines = texts.Select((s,i) =>
            {
                var start = image.PointToScreen(new(15,4+39*i));
                var end = image.PointToScreen(new(65,40+39*i));
                var words = s.Split(' ').Select((w,j) => new WordBox(w, new((int)start.X+j*90,(int)start.Y,
                    (int)(end.X-start.X),(int)(end.Y-start.Y)))).ToArray();
                return new SourceLine(s,words);
            }).ToArray();
            frame = new(lines) { IsSettled=true };
        }
        public async IAsyncEnumerable<ScreenFrame> ReadAsync(PixelRect input,string language,[EnumeratorCancellation] CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                yield return frame;
                await Task.Delay(60,token);
            }
        }
    }

    static async Task OverlayControls()
    {
        var image = new Image { Source = Raster(Wire.A), Stretch = Stretch.Fill };
        var paper = new Window { Content=image, Width=Width, Height=Height, Left=40, Top=80,
            WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize, Title="Screen translation test" };
        paper.Show();
        await Presented();
        var reader = new HistorySource(image);
        reader.Show(Wire.A);
        var setup = new MainWindow(reader.GetSourceLanguages(),true,preferredModel:TranslationModel.Hydrogen.Id);
        var wire = new Wire("en");
        var delayed = new DelayedReply(wire);
        using var session = new SessionController(setup,reader,new HttpClient(delayed),_=>"fixture-only",(_,_)=>throw new InvalidOperationException());
        using var mouse = new DesktopInput(Environment.ProcessId);
        try
        {
            setup.Appearance.ReplacePage.IsChecked = false;
            var monitor = ScreenPlacement.Monitors().First(m=>m.Contains(0,0));
            var output = new PixelRect(monitor.Right-720,250,680,290);
            setup.UpdateOutputArea(output);
            setup.Show();
            setup.StartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var overlay = Application.Current.Windows.OfType<OverlayWindow>().Single();
            var hwnd = DesktopInput.Handle(overlay);
            bool Shows(params string[] lines) => overlay.Lines.Children.OfType<TextBlock>()
                .Select(AutomationProperties.GetName).SequenceEqual(lines.Select(wire.Translate));
            async Task Toggle(bool pause)
            {
                var button = overlay.TranslationToggle;
                var before = overlay.BoundsInPixels;
                var point=Center(button);
                await mouse.Move(point,hwnd);
                await Until(()=>button.IsMouseOver && DesktopInput.CursorIs(32649),"toggle uses hand cursor at "+point);
                await mouse.FocusFixture(point,hwnd);
                Check(overlay.IsVisible && overlay.BoundsInPixels == before,"toggle must not move or close overlay");
                Check(overlay.ToggleLabel.Text == (pause ? "Start" : "Stop") &&
                    AutomationProperties.GetName(setup.PauseButton) == (pause ? "Resume" : "Pause"),"synchronized controls");
            }
            await Until(()=>Shows(Wire.A),"initial row");
            paper.Topmost=true;
            await Presented();
            await mouse.FocusFixture(image.PointToScreen(new(25,25)),DesktopInput.Handle(paper));
            paper.Topmost=false;
            Check(overlay.ClearHistory.IsVisible,"clear available beside toggle");
            Picture((FrameworkElement)overlay.Content,"overlay-running-1.9.3.png");
            delayed.HoldNext=1;
            reader.Show(Wire.B);
            await delayed.Started.Task.WaitAsync(TimeSpan.FromSeconds(7));
            await Toggle(true);
            Check(delayed.HeldToken.IsCancellationRequested,"stop cancels in-flight request");
            delayed.Release.TrySetResult();
            int calls=wire.Requests.Count;
            reader.Show(Wire.C);
            await Task.Delay(400);
            Check(Shows(Wire.A) && wire.Requests.Count==calls,"frozen history and no paused requests");
            Picture((FrameworkElement)overlay.Content,"overlay-stopped-1.9.3.png");
            await Toggle(false);
            await Until(()=>Shows(Wire.A,Wire.C),"resume reads fresh screen and keeps previous history");
            Check(wire.Requests.Count==calls+1 && wire.Requests.Last().SequenceEqual([Wire.C]),"only new text requested");
            await Toggle(true);
            await mouse.FocusFixture(Center(overlay.ClearHistory),hwnd);
            Check(Shows() && wire.Requests.Count==calls+1,"clear while stopped");
            await Toggle(false);
            await Until(()=>Shows(Wire.C),"fresh start after clear");
            overlay.Place(output with { Width=144 });
            await Presented();
            await Toggle(true);
            Check(overlay.ClearHistory.IsVisible && overlay.ClearHistory.ActualWidth>0,"clear remains reachable at narrow width");
            await Toggle(false);
            overlay.Place(output);
            await Presented();
            setup.Appearance.ReplacePage.IsChecked=true;
            await Presented();
            Check(!overlay.ClearHistory.IsVisible && overlay.TranslationToggle.IsVisible,"toggle without clear");
            await Toggle(true);
            reader.Show(Wire.D);
            await Toggle(false);
            await Until(()=>Shows(Wire.D),"replace mode resumed");
            setup.PauseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(overlay.ToggleLabel.Text=="Start","main pause updates overlay");
            await Toggle(false);
            setup.StopButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!overlay.IsVisible && setup.StartButton.IsVisible,"main stop ends session");
            Console.WriteLine("PASS native mouse Stop/Start, cancellation, stale reply, fresh capture, Clear, replace mode, main controls and stable bounds.");
        }
        finally {session.Dispose(); setup.Close(); paper.Close();}
    }

    static async Task HistorySharing()
    {
        var image = new Image { Source = Raster(Wire.A,Wire.B), Stretch = Stretch.Fill };
        var paper = new Window { Content=image, Width=Width,Height=Height, Left=40,Top=80,
            WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Title="Owned test source" };
        var backdrop = new Window { Content=new Border { Background=Brushes.Black }, Background=Brushes.Black, Topmost=true,
            ShowActivated=false, WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize };
        var output = new PixelRect(1100,260,480,134);
        paper.Show(); backdrop.Show(); await Presented(); ScreenPlacement.Place(backdrop,output); await Presented();
        var hwnd = DesktopInput.Handle(paper);
        var origin = image.PointToScreen(new(0,0));
        var end = image.PointToScreen(new(Width,133));
        var area = new PixelRect((int)origin.X+3,(int)origin.Y+2,(int)(end.X-origin.X)-6,(int)(end.Y-origin.Y)-4);
        var reader = new HistorySource(image);
        reader.Show(Wire.A,Wire.B);
        var setup = new MainWindow(reader.GetSourceLanguages(),true,preferredModel:TranslationModel.Hydrogen.Id);
        var editor = setup.Appearance;
        using var wire = new Wire("en");
        var delayed = new DelayedReply(wire);
        using var session = new SessionController(setup,reader,new HttpClient(delayed),_=>"fixture-only",(_,_)=>throw new InvalidOperationException());
        using var mouse = new DesktopInput(Environment.ProcessId);
        try
        {
            editor.ReplacePage.IsChecked = false;
            editor.ShareOverlay.IsChecked = false;
            editor.BackColor.SelectedItem = "White";
            editor.TextColor.SelectedItem = "Black";
            editor.TextSize.SelectedItem = "24 pt";
            editor.SurfaceTransparency.SelectedValue = 0;
            typeof(MainWindow).GetField("input",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(setup,area);
            setup.UpdateOutputArea(output);
            setup.Show();
            ((Button)setup.FindName("StartButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var overlay = Application.Current.Windows.OfType<OverlayWindow>().Single();
            string[] Rows() => overlay.Lines.Children.OfType<TextBlock>().Select(AutomationProperties.GetName).ToArray();
            async Task Expect(params string[] original)
            {
                var translated = original.Select(wire.Translate).ToArray();
                try { await Until(()=>Rows().SequenceEqual(translated),"Expected ordered rows: "+string.Join(" / ",translated)); }
                catch { Console.WriteLine($"Actual: {string.Join(" / ",Rows())}; status: {setup.StatusLine.Text}; model: {overlay.Indicator.Text}; requests: {wire.Requests.Count}"); throw; }
            }
            await Expect(Wire.A,Wire.B);
            Check(overlay.ExcludedFromCapture && overlay.ClearHistory.IsVisible,"hidden overlay and clear button");
            async Task CheckSharedPixels(bool black)
            {
                var patch = new PixelRect(output.X+6,output.Bottom-20,5,5);
                var monitor = MonitorArea.From(patch);
                var item = CaptureInterop.CreateItem(monitor.Handle);
                using var capture = new RegionCapture(item, patch with { X=patch.X-monitor.Bounds.X,Y=patch.Y-monitor.Bounds.Y });
                var values = new byte[25];
                int reads=0;
                try
                {
                    await Until(()=>
                    {
                        if (!capture.TryRead(values)) return false;
                        reads++;
                        return black ? values.Average(x=>(int)x)<30 : values.Average(x=>(int)x)>225;
                    },black ? "Private overlay visible in screen capture" : "Shared screen omitted overlay");
                }
                catch
                {
                    OwnedSnapshot.GetWindowRect(DesktopInput.Handle(backdrop),out var back);
                    OwnedSnapshot.GetWindowRect(DesktopInput.Handle(overlay),out var front);
                    Console.WriteLine($"reads={reads} sample={values.Average(x=>(int)x)} patch={patch} backdrop={back.Left},{back.Top},{back.Right},{back.Bottom} front={front.Left},{front.Top},{front.Right},{front.Bottom}");
                    throw;
                }
            }
            await CheckSharedPixels(true);
            editor.ShareOverlay.IsChecked=true; await Presented();
            Check(overlay.SharingApplied && !overlay.ExcludedFromCapture,"share enabled during session");
            await CheckSharedPixels(false);
            using (var screenReader = new ScreenReader())
            using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
            {
                await foreach (var frame in screenReader.ReadAsync(output,"en",deadline.Token,false,()=>output))
                {
                    Check(frame.Lines.Count==0,"shared overlay text was fed back into OCR");
                    break;
                }
            }
            editor.ShareOverlay.IsChecked=false; await Presented(); await CheckSharedPixels(true);
            Console.WriteLine("PASS native monitor pixels: hidden, visible, hidden.");
            reader.Show(Wire.B,Wire.C); await Expect(Wire.A,Wire.B,Wire.C);
            reader.Show(Wire.C,Wire.D); await Expect(Wire.A,Wire.B,Wire.C,Wire.D);
            Check(wire.Requests.Skip(1).SelectMany(r=>r).SequenceEqual(new[]{Wire.C,Wire.D}),"only new sentences requested");
            await mouse.FocusFixture(image.PointToScreen(new(Width-25,100)),hwnd);
            await mouse.Move(image.PointToScreen(new(28,62)),hwnd);
            await Until(()=>Bold(overlay)==wire.Translate(Wire.D) && overlay.Reader.VerticalOffset>0,"source hover reveals appended row");
            reader.Show(Wire.A,Wire.B);
            await mouse.Move(image.PointToScreen(new(26,24)),hwnd);
            await Until(()=>Bold(overlay)=="the meeting","revisited source highlights original entry");
            await Expect(Wire.A,Wire.B,Wire.C,Wire.D);
            int calls=wire.Requests.Count;
            await mouse.Click(Center(overlay.ClearHistory),DesktopInput.Handle(overlay));
            await Expect(Wire.A,Wire.B);
            Check(wire.Requests.Count==calls+1 && wire.Requests.Last().SequenceEqual(new[]{Wire.A,Wire.B}),"clear forces fresh request for current screen");
            delayed.HoldNext=1;
            reader.Show(Wire.C,Wire.D);
            await delayed.Started.Task.WaitAsync(TimeSpan.FromSeconds(7));
            reader.Show(Wire.A,Wire.B);
            await mouse.Click(Center(overlay.ClearHistory),DesktopInput.Handle(overlay));
            await Expect(Wire.A,Wire.B);
            delayed.Release.TrySetResult();
            await Task.Delay(250);
            await Expect(Wire.A,Wire.B);
            editor.ReplacePage.IsChecked=true;
            reader.Show(Wire.B,Wire.C);
            await Expect(Wire.B,Wire.C);
            Check(!overlay.ClearHistory.IsVisible,"clear hidden in replace mode");
            Console.WriteLine("PASS append, scroll deduplication, hover reveal, cached revisit, mouse clear with fresh translation, stale reply after clear, switch to replace.");
        }
        finally
        {
            session.Dispose(); setup.Close(); backdrop.Close(); paper.Close();
        }
    }
}
