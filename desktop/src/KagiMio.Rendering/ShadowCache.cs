using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;

namespace KagiMio.Rendering;

/// <summary>Per-window cache of blurred edges only. No page content or user data.</summary>
internal sealed class ShadowCache : IDisposable
{
    private const long MaxPixels = 12 * 1024 * 1024;
    private readonly Dictionary<Key, Entry> _entries = new();
    private long _pixels;
    private long _sequence;

    private readonly record struct Key(RoundedRect Shape, BoxShadows Shadows, double Scale);

    private sealed class Entry(IDrawingContextLayerImpl bitmap, Rect destination, double inset)
    {
        public readonly IDrawingContextLayerImpl Bitmap = bitmap;
        public readonly Rect Destination = destination;
        public readonly double Inset = inset;
        public long LastUse;
        public long Pixels => (long)Bitmap.PixelSize.Width * Bitmap.PixelSize.Height;
    }

    public bool TryDraw(IDrawingContextImpl context, RoundedRect shape, BoxShadows shadows)
    {
        var transform = context.Transform;
        var scale = transform.M11;
        if (scale <= 0 || scale != transform.M22 || transform.M12 != 0 || transform.M21 != 0
            || shadows.HasInsetShadows || !shape.IsUniform || shape.Rect.Width < 32 || shape.Rect.Height < 16)
            return false;

        var key = new Key(shape, shadows, scale);
        if (!_entries.TryGetValue(key, out var entry))
        {
            double reach = 0;
            foreach (var shadow in shadows)
            {
                // Include the entire Gaussian tail, spread and translation.
                var offset = Math.Max(Math.Abs(shadow.OffsetX), Math.Abs(shadow.OffsetY));
                reach = Math.Max(reach, offset + Math.Abs(shadow.Spread) + shadow.Blur * 2 + 3);
            }
            var bounds = shape.Rect.Inflate(reach);
            var x = Math.Floor(bounds.X * scale);
            var y = Math.Floor(bounds.Y * scale);
            var size = new PixelSize((int)(Math.Ceiling(bounds.Right * scale) - x),
                (int)(Math.Ceiling(bounds.Bottom * scale) - y));
            long pixels = (long)size.Width * size.Height;
            if (pixels <= 0 || pixels > MaxPixels / 2) return false;

            while (_pixels + pixels > MaxPixels || _entries.Count >= 64)
            {
                var oldest = _entries.MinBy(item => item.Value.LastUse);
                oldest.Value.Bitmap.Dispose();
                _pixels -= oldest.Value.Pixels;
                _entries.Remove(oldest.Key);
            }

            var bitmap = context.CreateLayer(size);
            try
            {
                using var drawing = bitmap.CreateDrawingContext(false);
                drawing.Clear(Colors.Transparent);
                drawing.Transform = Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(-x, -y);
                drawing.DrawRectangle(null, null, shape, shadows);
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
            var destination = new Rect(x / scale, y / scale, size.Width / scale, size.Height / scale);
            var radius = Math.Max(shape.RadiiTopLeft.X, shape.RadiiTopLeft.Y);
            entry = new Entry(bitmap, destination, Math.Ceiling((reach + radius) * scale) + 3);
            _entries.Add(key, entry);
            _pixels += pixels;
        }

        entry.LastUse = ++_sequence;
        var inset = entry.Inset;
        var width = entry.Bitmap.PixelSize.Width;
        var height = entry.Bitmap.PixelSize.Height;
        if (inset * 2 >= Math.Min(width, height))
        {
            DrawStrip(new Rect(0, 0, width, height));
        }
        else
        {
            // The center is transparent for every outer shadow.
            DrawStrip(new Rect(0, 0, width, inset));
            DrawStrip(new Rect(0, height - inset, width, inset));
            DrawStrip(new Rect(0, inset, inset, height - inset * 2));
            DrawStrip(new Rect(width - inset, inset, inset, height - inset * 2));
        }
        return true;

        void DrawStrip(Rect source)
        {
            var dest = new Rect(entry.Destination.X + source.X / scale, entry.Destination.Y + source.Y / scale,
                source.Width / scale, source.Height / scale);
            context.DrawBitmap(entry.Bitmap, 1, source, dest);
        }
    }

    public void Dispose()
    {
        foreach (var item in _entries.Values) item.Bitmap.Dispose();
        _entries.Clear();
        _pixels = 0;
    }
}
