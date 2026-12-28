using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Diagnostics;

namespace KagiMio.Desktop.Controls;

/// <summary>
/// Preserves Image layout and cropping while avoiding a full wallpaper resample on
/// every software-rendered frame. The original remains available to the crossfade.
/// </summary>
public class WallpaperImage : Image
{
    private TopLevel? _host;
    private FrameSpec? _requested;
    private CancellationTokenSource? _pending;
    private RenderTargetBitmap? _frame;

    internal RecentFrames? History { get; set; }

    protected override Type StyleKeyOverride => typeof(Image);

    public Bitmap? OriginalSource
    {
        get => Source is Wallpaper wallpaper ? wallpaper.Bitmap : Source as Bitmap;
        set
        {
            if (OriginalSource == value)
            {
                return;
            }

            ClearFrame(reuse: true);
            Source = value is not null
                ? new Wallpaper(this, value)
                : value;
        }
    }

    // Move finished surfaces with their originals, including a mid-fade reversal.
    // In-flight work is tied to a particular control and gets cancelled by the setters.
    internal void SwapWith(WallpaperImage other)
    {
        var mine = TakeFrame();
        var theirs = other.TakeFrame();
        (OriginalSource, other.OriginalSource) = (other.OriginalSource, OriginalSource);
        (_frame, _requested) = theirs;
        (other._frame, other._requested) = mine;
    }

    private (RenderTargetBitmap?, FrameSpec?) TakeFrame()
    {
        var frame = _frame;
        _frame = null;
        return (frame, frame is not null ? _requested : null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _host = TopLevel.GetTopLevel(this);
        if (Application.Current is App app) app.RenderModeChanged += OnRenderModeChanged;
        if (_host is not null)
        {
            _host.ScalingChanged += OnScalingChanged;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (Application.Current is App app) app.RenderModeChanged -= OnRenderModeChanged;
        if (_host is not null)
        {
            _host.ScalingChanged -= OnScalingChanged;
            _host = null;
        }

        ClearFrame();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnScalingChanged(object? sender, EventArgs e)
        => OnRenderModeChanged();

    private void OnRenderModeChanged()
    {
        ClearFrame();
        History?.Clear();
        InvalidateVisual();
    }

    // Image.Render computes the exact UniformToFill crop and destination for us.
    private sealed class Wallpaper(WallpaperImage owner, Bitmap bitmap) : IImage
    {
        public Bitmap Bitmap { get; } = bitmap;
        public Size Size => Bitmap.Size;

        public void Draw(DrawingContext context, Rect sourceRect, Rect destRect)
            => owner.DrawWallpaper(context, Bitmap, sourceRect, destRect);
    }

    internal readonly record struct FrameSpec(Rect Crop, PixelSize Pixels, BitmapInterpolationMode Quality, double Scale);

    // The two buffers of one scene share only inactive surfaces. A hit transfers
    // ownership to the displaying control, so eviction can never dispose a live frame.
    internal sealed class RecentFrames
    {
        private const int MaxPixels = 8 * 1024 * 1024; // 32 MiB of 32-bit pixels
        private readonly List<(Bitmap Source, RenderTargetBitmap Frame)> _items = new(4);
        private FrameSpec? _spec;

        public static int Capacity(FrameSpec spec)
            => Math.Min(4, MaxPixels / (spec.Pixels.Width * spec.Pixels.Height));

        public bool Contains(Bitmap source, FrameSpec spec)
            => spec == _spec && _items.Exists(item => item.Source == source);

        public RenderTargetBitmap? Take(Bitmap source, FrameSpec spec)
        {
            if (spec != _spec)
            {
                Clear();
                return null;
            }

            int index = _items.FindIndex(item => item.Source == source);
            if (index < 0) return null;

            var frame = _items[index].Frame;
            _items.RemoveAt(index);
            return frame;
        }

        public void Store(Bitmap source, FrameSpec spec, RenderTargetBitmap frame)
        {
            if (spec != _spec)
            {
                Clear();
                _spec = spec;
            }

            int capacity = Capacity(spec);
            if (capacity == 0 || Contains(source, spec))
            {
                frame.Dispose();
                return;
            }

            if (_items.Count == capacity)
            {
                _items[0].Frame.Dispose();
                _items.RemoveAt(0);
            }
            _items.Add((source, frame));
        }

        public void Clear()
        {
            foreach (var item in _items) item.Frame.Dispose();
            _items.Clear();
            _spec = null;
        }
    }

    // Scene assets have the same dimensions. When layout is stable, reuse the
    // previous Image.Render crop and finish its replacement before starting the fade.
    internal async Task PrepareNextAsync(Bitmap next)
    {
        if (History is not { } history || _requested is not { } spec || OriginalSource?.Size != next.Size
            || RecentFrames.Capacity(spec) == 0 || history.Contains(next, spec))
        {
            return;
        }

        try
        {
            var frame = await Task.Run(() => RenderFrame(next, spec));
            if (_requested == spec && IsEffectivelyVisible)
                history.Store(next, spec, frame);
            else
                frame.Dispose();
        }
        catch (Exception error)
        {
            Debug.WriteLine($"Unable to prepare wallpaper: {error.Message}");
        }
    }

    private void DrawWallpaper(DrawingContext context, Bitmap bitmap, Rect crop, Rect destination)
    {
        double scale = _host?.RenderScaling ?? 1;
        var pixels = new PixelSize((int)Math.Round(destination.Width * scale), (int)Math.Round(destination.Height * scale));

        // Keep surfaces above 4K on the original path.
        if (_host is null || Application.Current is not App { IsCpuRendering: true }
            || Stretch != Stretch.UniformToFill || pixels.Width < 1 || pixels.Height < 1
            || (long)pixels.Width * pixels.Height > 4096L * 2160)
        {
            ClearFrame();
            context.DrawImage(bitmap, crop, destination);
            return;
        }

        var spec = new FrameSpec(crop, pixels, RenderOptions.GetBitmapInterpolationMode(this), scale);
        if (_requested != spec)
        {
            ClearFrame();
            _requested = spec;
            _frame = History?.Take(bitmap, spec);
            if (_frame is null)
            {
                _pending = new CancellationTokenSource();
                _ = PrepareFrameAsync(bitmap, spec, _pending.Token);
            }
        }

        if (_frame is null)
        {
            context.DrawImage(bitmap, crop, destination);
            return;
        }

        // Sampling at the configured quality already happened at physical resolution.
        using var options = context.PushRenderOptions(new RenderOptions
        {
            BitmapInterpolationMode = destination.Height < 320 ? spec.Quality : BitmapInterpolationMode.None
        });
        context.DrawImage(_frame, destination);
    }

    private async Task PrepareFrameAsync(Bitmap bitmap, FrameSpec spec, CancellationToken token)
    {
        try
        {
            // A resize or monitor change should produce just one new frame once stable.
            await Task.Delay(120, token);
            var frame = await Task.Run(() => RenderFrame(bitmap, spec), token);
            if (token.IsCancellationRequested)
            {
                frame.Dispose();
                return;
            }

            _frame = frame;
            InvalidateVisual();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            // Leave the unmodified source in use if an offscreen surface is unavailable.
            Debug.WriteLine($"Unable to cache wallpaper: {error.Message}");
        }
    }

    private static RenderTargetBitmap RenderFrame(Bitmap bitmap, FrameSpec spec)
    {
        var result = new RenderTargetBitmap(spec.Pixels);
        try
        {
            using var context = result.CreateDrawingContext();
            using var options = context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = spec.Quality });
            // Reproduce the display transform so Skia samples at the same subpixel positions.
            using var transform = context.PushTransform(Matrix.CreateScale(spec.Scale, spec.Scale));
            context.DrawImage(bitmap, spec.Crop, new Rect(result.Size / spec.Scale));
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    private void ClearFrame(bool reuse = false)
    {
        _pending?.Cancel();
        _pending?.Dispose();
        _pending = null;
        if (reuse && History is { } history && _frame is not null && _requested is { } spec && OriginalSource is { } bitmap)
            history.Store(bitmap, spec, _frame);
        else
            _frame?.Dispose();
        _requested = null;
        _frame = null;
    }
}
