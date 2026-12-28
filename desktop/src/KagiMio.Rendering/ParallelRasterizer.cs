using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Platform;
using Avalonia.Skia;
using SkiaSharp;

namespace KagiMio.Rendering;

/// <summary>
/// Records one frame at native resolution. Each canvas has a disjoint device
/// clip over the same pinned BGRA buffer. Join all writes before GDI presents.
/// </summary>
internal sealed class ParallelRasterizer : IDisposable
{
    private readonly object _gate = new();
    private readonly Thread[] _workers;
    private readonly SKPictureRecorder _recorder = new();
    private readonly SKSurface[] _surfaces;
    private readonly PixelSize _size;
    private readonly byte[] _pixels;
    private SKPicture? _picture;
    private Exception? _failure;
    private int _next;
    private int _remaining;
    private bool _stopping;

    internal static int BandCount(PixelSize size, int processors)
    {
        long area = (long)size.Width * size.Height;
        if (processors < 4 || area < 600_000 || size.Height < 320) return 1;
        return Math.Min(Math.Min(processors / 2, 6), (int)(area / 300_000));
    }

    // The public WrapSkiaCanvas helper disables LCD text. Use the same context
    // constructor as the framebuffer to retain subpixel AA. If a later Skia
    // backend changes these contracts the caller stays on the direct path.
    private static readonly Type? ContextType = typeof(SkiaPlatform).Assembly.GetType("Avalonia.Skia.DrawingContextImpl");
    private static readonly Type? InfoType = ContextType?.GetNestedType("CreateInfo");
    private static readonly System.Reflection.FieldInfo? CanvasField = InfoType?.GetField("Canvas");
    private static readonly System.Reflection.FieldInfo? DpiField = InfoType?.GetField("Dpi");
    private static readonly System.Reflection.ConstructorInfo? Create = InfoType is null
        ? null : ContextType?.GetConstructor([InfoType, typeof(IDisposable[])]);

    internal static bool Supported => Create != null && CanvasField?.FieldType == typeof(SKCanvas)
        && DpiField?.FieldType == typeof(Vector);

    public ParallelRasterizer(byte[] pixels, PixelSize size, int count)
    {
        _pixels = pixels;
        _size = size;
        _next = count;
        _workers = new Thread[count - 1];
        _surfaces = new SKSurface[count];
        try
        {
            var address = Marshal.UnsafeAddrOfPinnedArrayElement(pixels, 0);
            var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var properties = new SKSurfaceProperties(SKPixelGeometry.RgbHorizontal);
            for (int i = 0; i < count; i++)
            {
                var surface = SKSurface.Create(info, address, size.Width * 4, properties)
                    ?? throw new InvalidOperationException("Skia could not map the window framebuffer.");
                _surfaces[i] = surface;
                var (top, bottom) = BandBounds(size.Height, count, i);
                surface.Canvas.ClipRect(new SKRect(0, top, size.Width, bottom));
            }

            // The compositor draws too. If a helper wakes late, other threads
            // can take its unclaimed work instead of waiting for that thread.
            for (int i = 0; i < _workers.Length; i++)
            {
                var worker = new Thread(WorkerLoop)
                {
                    Name = "KagiMio CPU raster",
                    IsBackground = true,
                    Priority = ThreadPriority.AboveNormal
                };
                worker.Start();
                _workers[i] = worker;
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal static (int Top, int Bottom) BandBounds(int height, int count, int index)
        => (height * index / count, height * (index + 1) / count);

    public IDrawingContextImpl Begin(Vector dpi)
    {
        var canvas = _recorder.BeginRecording(new SKRect(0, 0, _size.Width, _size.Height));
        var info = Activator.CreateInstance(InfoType!)!;
        CanvasField!.SetValue(info, canvas);
        DpiField!.SetValue(info, dpi);
        return (IDrawingContextImpl)Create!.Invoke([info, Array.Empty<IDisposable>()]);
    }

    public bool Finish(IDrawingContextImpl target)
    {
        using var picture = _recorder.EndRecording();
        lock (_gate)
        {
            _picture = picture;
            _failure = null;
            _remaining = _surfaces.Length;
            _next = 0;
            Monitor.PulseAll(_gate);
        }

        DrawAvailable();
        lock (_gate)
        {
            while (_remaining > 0) Monitor.Wait(_gate);
            _picture = null;
        }
        if (_failure is null) return true;
        Trace.TraceWarning("Using the direct renderer after a raster error: {0}", _failure.Message);
        // The recording includes the original damage clip and clear. Replaying
        // it once on the original target also replaces any incomplete bands.
        if (target.GetFeature(typeof(ISkiaSharpApiLeaseFeature)) is ISkiaSharpApiLeaseFeature feature)
        {
            using var lease = feature.Lease();
            lease.SkCanvas.DrawPicture(picture);
            return false;
        }
        throw new InvalidOperationException("Unable to draw the recorded frame.", _failure);
    }

    private void WorkerLoop()
    {
        while (true)
        {
            lock (_gate)
            {
                while (!_stopping && _next == _surfaces.Length) Monitor.Wait(_gate);
                if (_stopping) return;
            }
            DrawAvailable();
        }
    }

    private void DrawAvailable()
    {
        while (true)
        {
            int index;
            lock (_gate)
            {
                if (_next == _surfaces.Length) return;
                index = _next++;
            }
            try
            {
                _surfaces[index].Canvas.DrawPicture(_picture!);
            }
            catch (Exception error)
            {
                Interlocked.CompareExchange(ref _failure, error, null);
            }
            finally
            {
                lock (_gate)
                {
                    if (--_remaining == 0) Monitor.PulseAll(_gate);
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _stopping = true;
            Monitor.PulseAll(_gate);
        }
        foreach (var worker in _workers) worker?.Join();
        foreach (var surface in _surfaces) surface?.Dispose();
        _recorder.Dispose();
        GC.KeepAlive(_pixels);
    }
}
