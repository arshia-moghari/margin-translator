using Margin.Contracts;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace Margin.Capture;

// The frame pool owns full-size GPU surfaces. Only the selected box enters a
// CPU-readable texture, where it is immediately converted to luminance for OCR.
internal sealed class RegionCapture : IDisposable
{
    private readonly GraphicsCaptureItem item;
    private readonly PixelRect crop;
    private readonly Windows.Graphics.SizeInt32 size;
    private ID3D11Device? device;
    private ID3D11DeviceContext? context;
    private IDirect3DDevice? wrapped;
    private ID3D11Texture2D? staging;
    private Direct3D11CaptureFramePool? pool;
    private GraphicsCaptureSession? session;
    private volatile bool closed;

    internal RegionCapture(GraphicsCaptureItem item, PixelRect crop)
    {
        this.item = item;
        this.crop = crop;
        size = item.Size;
        if (crop.Width <= 0 || crop.Height <= 0 || crop.X < 0 || crop.Y < 0 ||
            crop.Right > size.Width || crop.Bottom > size.Height)
            throw new InvalidOperationException("The selected source has changed size. Select the region again.");
        try
        {
            var levels = new[] { FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 };
            if (D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, levels, out device, out context).Failure)
                D3D11.D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport, levels, out device, out context).CheckError();
            using (var threadGuard = context.QueryInterface<ID3D11Multithread>())
                threadGuard.SetMultithreadProtected(true);
            wrapped = CaptureInterop.WrapDevice(device);
            staging = device.CreateTexture2D(new Texture2DDescription
            {
                Format = Format.B8G8R8A8_UNorm, Width = (uint)crop.Width, Height = (uint)crop.Height,
                ArraySize = 1, MipLevels = 1, SampleDescription = new(1, 0),
                Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read
            });
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(wrapped, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
            session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = false;
            item.Closed += OnClosed;
            session.StartCapture();
        }
        catch { Dispose(); throw; }
    }

    private void OnClosed(GraphicsCaptureItem sender, object args) => closed = true;

    internal unsafe bool TryRead(byte[] grayscale)
    {
        if (grayscale.Length != checked(crop.Width * crop.Height)) throw new ArgumentException("Incorrect raster size.");
        if (closed) throw new InvalidOperationException("The source display disconnected. Select it again.");
        using var first = pool!.TryGetNextFrame();
        if (first is null) return false;
        using var second = pool.TryGetNextFrame();
        var latest = second ?? first;
        if (latest.ContentSize.Width != size.Width || latest.ContentSize.Height != size.Height)
            throw new InvalidOperationException("The source display changed size. Select the region again.");
        using var surface = latest.Surface;
        using var texture = CaptureInterop.GetTexture(surface);
        var box = new Box(crop.X, crop.Y, 0, crop.Right, crop.Bottom, 1);
        context!.CopySubresourceRegion(staging!, 0, 0, 0, 0, texture, 0, box);
        var mapped = context.Map(staging!, 0, MapMode.Read);
        try
        {
            for (int y = 0; y < crop.Height; y++)
            {
                byte* row = (byte*)mapped.DataPointer + y * mapped.RowPitch;
                for (int x = 0; x < crop.Width; x++, row += 4)
                    grayscale[y * crop.Width + x] = (byte)((29 * row[0] + 150 * row[1] + 77 * row[2]) >> 8);
            }
        }
        finally { context.Unmap(staging!, 0); }
        return true;
    }

    public void Dispose()
    {
        item.Closed -= OnClosed;
        session?.Dispose();
        pool?.Dispose();
        staging?.Dispose();
        wrapped?.Dispose();
        context?.Dispose();
        device?.Dispose();
    }
}
