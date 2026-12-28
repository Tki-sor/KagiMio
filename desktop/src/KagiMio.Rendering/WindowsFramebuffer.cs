using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls.Platform.Surfaces;
using Avalonia.Platform;

namespace KagiMio.Rendering;

// Skia paints this per-window buffer directly. Win32's default framebuffer
// submits the whole client area to GDI, even when only a single button changed.
internal sealed class WindowsFramebuffer(IPlatformHandle window)
    : IFramebufferPlatformSurface, IFramebufferRenderTarget
{
    private byte[] _pixels = [];
    private PixelSize _size;
    private LtrbPixelRect _damage;
    private bool _full = true;
    private readonly LtrbPixelRect[] _regions = new LtrbPixelRect[8];
    private int _count;
    private ParallelRasterizer? _rasterizer;
    private bool _directOnly;
    private int _dirtyPixels;
    private Vector _dpi;

    public IFramebufferRenderTarget CreateFramebufferRenderTarget() => this;

    public ILockedFramebuffer Lock()
    {
        GetClientRect(window.Handle, out var client);
        var size = new PixelSize(Math.Max(1, client.Right), Math.Max(1, client.Bottom));
        if (size != _size)
        {
            ReleaseRenderer();
            var next = GC.AllocateArray<byte>(checked(size.Width * size.Height * 4), pinned: true);
            Array.Clear(_pixels);
            _pixels = next;
            _size = size;
            _full = true;
        }

        _damage = default;
        _count = 0;
        _dirtyPixels = 0;
        uint dpi = GetDpiForWindow(window.Handle);
        if (dpi == 0) dpi = 96;
        _dpi = new Vector(dpi, dpi);
        return new LockedFramebuffer(Marshal.UnsafeAddrOfPinnedArrayElement(_pixels, 0), size,
            size.Width * 4, _dpi, PixelFormat.Bgra8888, Present);
    }

    public void SetDamage(IPlatformRenderInterfaceRegion region)
    {
        _damage = region.Bounds;
        // Separate distant hover highlights or sparkles can otherwise turn a
        // tiny repaint into a window-sized upload. Bound the number of GDI calls.
        if (_full || !IsValid(_damage) || Area(_damage) < 128 * 1024) return;
        var rects = region.Rects;
        foreach (var rect in rects) _dirtyPixels += Area(rect);
        if (rects.Count < 2 || rects.Count > _regions.Length) return;
        for (int i = 0; i < rects.Count; i++)
        {
            if (!IsValid(rects[i])) return;
            _regions[i] = rects[i];
        }
        if (_dirtyPixels < Area(_damage) / 2) _count = rects.Count;
    }

    public IDrawingContextImpl? TryRecord(PixelSize size)
    {
        // Avoid recording and waking helpers for a cursor, scroll thumb or star.
        // Widely separated dirty pixels may have a screen-sized bounding box.
        if (_directOnly || _dirtyPixels < 550_000 || size != _size) return null;
        int bands = ParallelRasterizer.BandCount(size, Environment.ProcessorCount);
        if (bands < 2 || !ParallelRasterizer.Supported) return null;
        try
        {
            _rasterizer ??= new ParallelRasterizer(_pixels, size, bands);
            return _rasterizer.Begin(_dpi);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            System.Diagnostics.Trace.TraceWarning("Direct raster fallback: {0}", error.Message);
            _directOnly = true;
            ReleaseRenderer();
            return null;
        }
    }

    public void FinishRecording(IDrawingContextImpl target)
    {
        if (_rasterizer!.Finish(target)) return;
        _directOnly = true;
        ReleaseRenderer();
    }

    private void ReleaseRenderer()
    {
        _rasterizer?.Dispose();
        _rasterizer = null;
    }

    private static int Area(LtrbPixelRect d) => (d.Right - d.Left) * (d.Bottom - d.Top);
    private bool IsValid(LtrbPixelRect d) => d.Left >= 0 && d.Top >= 0
        && d.Right <= _size.Width && d.Bottom <= _size.Height && d.Right > d.Left && d.Bottom > d.Top;

    private bool CopyDamage(nint dc)
    {
        if (_count == 0)
            return IsValid(_damage) && Copy(dc, _damage.Left, _damage.Top, _damage.Right - _damage.Left, _damage.Bottom - _damage.Top);

        for (int i = 0; i < _count; i++)
        {
            var d = _regions[i];
            if (!Copy(dc, d.Left, d.Top, d.Right - d.Left, d.Bottom - d.Top)) return false;
        }
        return true;
    }

    private void Present()
    {
        nint hwnd = window.Handle;
        if (hwnd == 0) return;
        nint dc = GetDC(hwnd);
        if (dc == 0)
        {
            _full = true;
            return;
        }

        try
        {
            if (_full || !CopyDamage(dc)) _full = !Copy(dc, 0, 0, _size.Width, _size.Height);
        }
        finally
        {
            ReleaseDC(hwnd, dc);
            GC.KeepAlive(_pixels);
        }
    }

    private bool Copy(nint dc, int x, int y, int width, int height)
    {
        // Start the top-down DIB at the first affected row. Preserve its full
        // row stride and use matching horizontal offsets in source and target.
        var header = new BitmapInfoHeader { Size = 40, Width = _size.Width, Height = -height, Planes = 1, Bits = 32 };
        nint start = Marshal.UnsafeAddrOfPinnedArrayElement(_pixels, y * _size.Width * 4);
        return SetDIBitsToDevice(dc, x, y, width, height, x, 0, 0, height, start, ref header, 0) > 0;
    }

    public void Dispose()
    {
        ReleaseRenderer();
        Array.Clear(_pixels);
        _pixels = [];
        _size = default;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ClientRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public ushort Planes, Bits;
        public int Compression, ImageSize, XPelsPerMeter, YPelsPerMeter, Used, Important;
    }

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint hwnd, out ClientRect bounds);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")]
    private static extern int SetDIBitsToDevice(nint dc, int x, int y, int width, int height, int srcX, int srcY,
        int firstScan, int lines, nint bits, ref BitmapInfoHeader info, uint usage);
}
