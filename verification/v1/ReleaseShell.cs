using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;

namespace Verification;

internal static partial class Program
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
    static async Task ReleaseShell(string file)
    {
        string path=Path.GetFullPath(file);
        using var release=Process.Start(new ProcessStartInfo(path) { WorkingDirectory=Path.GetDirectoryName(path)!, UseShellExecute=false })!;
        try
        {
            nint hwnd=0;
            await Until(()=>{release.Refresh(); hwnd=release.MainWindowHandle; return hwnd!=0;},"release did not create its own window");
            SetForegroundWindow(hwnd);
            await Until(()=>DesktopInput.GetForegroundWindow()==hwnd,"release is not foreground");
            var app=AutomationElement.FromHandle(hwnd);
            using var input=new DesktopInput(release.Id);
            AutomationElement Find(string id) => app.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,id))
                ?? throw new Exception("Release control missing: "+id);
            static Point Middle(AutomationElement e)
            {
                var b=e.Current.BoundingRectangle; Check(!b.IsEmpty && b.Width>0,"control offscreen");
                return new(b.X+b.Width/2,b.Y+b.Height/2);
            }
            await OwnedSnapshot.Save(hwnd,0,release.Id,Path.Combine(Evidence,"release-setup.png"));
            foreach (var (id,wanted) in new[]{("SourceLanguage","Swedish"),("TargetLanguage","English")})
            {
                var combo=Find(id); var point=Middle(combo);
                await input.Move(point,hwnd); Check(DesktopInput.CursorIs(32649),id+" on release lacks hand cursor");
                await input.Click(point,hwnd);
                var option=combo.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,wanted))
                    ?? throw new Exception("Release menu item missing: "+wanted);
                if (option.TryGetCurrentPattern(ScrollItemPattern.Pattern,out object scroll)) ((ScrollItemPattern)scroll).ScrollIntoView();
                await Task.Delay(150);
                var choice=Middle(option);
                var popup=DesktopInput.RootAt(choice); Check(popup!=hwnd,"release menu lacked separate visual window");
                await OwnedSnapshot.Save(hwnd,popup,release.Id,Path.Combine(Evidence,"release-"+id+".png"));
                await input.Click(choice,popup);
                var selection=((SelectionPattern)combo.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection();
                Check(selection.Any(s=>s.Current.Name==wanted),"release failed mouse selection for "+id);
            }
            var key=Find("GeminiKey");
            if (key.TryGetCurrentPattern(ScrollItemPattern.Pattern,out object keyScroll)) ((ScrollItemPattern)keyScroll).ScrollIntoView();
            await input.Move(Middle(key),hwnd); Check(DesktopInput.CursorIs(32513),"release API key did not show I-beam");
            Console.WriteLine("PASS separately launched release "+FileVersionInfo.GetVersionInfo(path).ProductVersion+
                " normal entry, both popup windows, native hand/I-beam, physical selection, no API key or session action.");
        }
        finally
        {
            if (!release.HasExited) { release.CloseMainWindow(); await release.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
        }
    }
}
