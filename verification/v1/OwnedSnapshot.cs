using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Margin.Capture;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace Verification;

internal static class OwnedSnapshot
{
    [StructLayout(LayoutKind.Sequential)] internal struct Bounds { public int Left,Top,Right,Bottom; }
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint hwnd, uint what, out Bounds value, int bytes);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint hwnd, out Bounds rect);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);

    public static async Task<(BitmapSource Image, Bounds Bounds)> Read(nint hwnd, int owner)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        Program.Check(hwnd != 0 && pid == owner, "Window-only screenshot requires expected owner.");
        var item = CaptureInterop.CreateItem(hwnd, window: true);
        var size = item.Size;
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
            [FeatureLevel.Level_11_0, FeatureLevel.Level_10_1], out ID3D11Device device, out ID3D11DeviceContext context).CheckError();
        using (device)
        using (context)
        using (var wrapped = CaptureInterop.WrapDevice(device))
        using (var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(wrapped, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size))
        using (var session = pool.CreateCaptureSession(item))
        using (var staging = device.CreateTexture2D(new Texture2DDescription { Format = Format.B8G8R8A8_UNorm,
            Width = (uint)size.Width, Height = (uint)size.Height, ArraySize = 1, MipLevels = 1,
            SampleDescription = new(1,0), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read }))
        {
            session.IsCursorCaptureEnabled = false;
            session.StartCapture();
            using var timeout = new CancellationTokenSource(3500);
            while (true)
            {
                await Task.Delay(20, timeout.Token);
                using var frame = pool.TryGetNextFrame();
                if (frame == null) continue;
                using var surface = frame.Surface;
                using var texture = CaptureInterop.GetTexture(surface);
                context.CopyResource(staging, texture);
                var mapped = context.Map(staging, 0, MapMode.Read);
                int stride = size.Width * 4;
                var bytes = new byte[stride * size.Height];
                try
                {
                    for (int y=0;y<size.Height;y++) Marshal.Copy(mapped.DataPointer + (int)mapped.RowPitch*y, bytes, stride*y, stride);
                }
                finally { context.Unmap(staging, 0); }
                var image = BitmapSource.Create(size.Width, size.Height, 96, 96, PixelFormats.Pbgra32, null, bytes, stride);
                image.Freeze();
                Program.Check(GetWindowRect(hwnd, out var b), "window bounds");
                if (DwmGetWindowAttribute(hwnd,9,out var frameBounds,Marshal.SizeOf<Bounds>()) == 0 &&
                    frameBounds.Right-frameBounds.Left == size.Width && frameBounds.Bottom-frameBounds.Top == size.Height) b=frameBounds;
                return (image,b);
            }
        }
    }

    public static async Task Save(nint owner, nint popup, int pid, string path)
    {
        var background = await Read(owner,pid);
        BitmapSource output = background.Image;
        if (popup != 0)
        {
            var menu = await Read(popup,pid);
            var image = menu.Image;
            // Text is sparse. A transparent popup without a panel fails this interior alpha check.
            int margin = Math.Min(8, Math.Min(image.PixelWidth,image.PixelHeight)/4);
            var area = new Int32Rect(margin,margin,image.PixelWidth-2*margin,image.PixelHeight-2*margin);
            var pixels = new byte[area.Width*area.Height*4];
            image.CopyPixels(area,pixels,area.Width*4,0);
            int opaque = 0;
            for (int i=3;i<pixels.Length;i+=4) if (pixels[i]>=250) opaque++;
            double coverage = (double)opaque / (area.Width*area.Height);
            int x = menu.Bounds.Left-background.Bounds.Left, y = menu.Bounds.Top-background.Bounds.Top;
            int left=Math.Min(x,0), top=Math.Min(y,0);
            var visual=new DrawingVisual();
            using (var dc=visual.RenderOpen())
            {
                dc.DrawImage(background.Image,new Rect(-left,-top,output.PixelWidth,output.PixelHeight));
                dc.DrawImage(image,new Rect(x-left,y-top,image.PixelWidth,image.PixelHeight));
            }
            var composite = new RenderTargetBitmap(Math.Max(output.PixelWidth,x+image.PixelWidth)-left,
                Math.Max(output.PixelHeight,y+image.PixelHeight)-top,96,96,PixelFormats.Pbgra32);
            composite.Render(visual);
            output=composite;
            Console.WriteLine($"Popup {Path.GetFileName(path)} {area.Width}x{area.Height} interior opaque pixels {coverage:P2}");
            SavePng(output,path);
            Program.Check(coverage>=0.985,"native popup has a transparent interior");
        }
        else SavePng(output,path);
    }

    static void SavePng(BitmapSource image,string path)
    {
        var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
        using var stream=File.Create(path); png.Save(stream);
    }
}
