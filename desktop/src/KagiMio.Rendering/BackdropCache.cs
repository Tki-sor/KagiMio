using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;

namespace KagiMio.Rendering;

// The window background and the translucent launcher scrim use large, static
// three-stop gradients. Render them at device resolution once per size and theme.
internal sealed class BackdropCache : IDisposable
{
    private readonly List<(Key Key, IDrawingContextLayerImpl Layer)> _items = new(2);

    private readonly record struct Stop(Color Color, double Offset)
    {
        public Stop(IGradientStop stop) : this(stop.Color, stop.Offset) { }
    }

    private readonly record struct Key(Rect Rect, double Scale, RelativePoint Start, RelativePoint End,
        double Opacity, GradientSpreadMethod Spread, Stop First, Stop Middle, Stop Last);

    public bool TryDraw(IDrawingContextImpl drawing, ILinearGradientBrush gradient, RoundedRect shape)
    {
        var rect = shape.Rect;
        var matrix = drawing.Transform;
        var scale = matrix.M11;
        if (shape.IsRounded || rect.Width < 320 || rect.Height < 320 || gradient.Transform is not null
            || gradient.GradientStops.Count != 3 || scale <= 0 || matrix.M22 != scale
            || matrix.M12 != 0 || matrix.M21 != 0)
            return false;

        var size = PixelSize.FromSize(rect.Size, scale);
        if ((long)size.Width * size.Height > 4096L * 2160
            || Math.Abs(size.Width - rect.Width * scale) > 0.001 || Math.Abs(size.Height - rect.Height * scale) > 0.001)
            return false;

        var stops = gradient.GradientStops;
        var key = new Key(rect, scale, gradient.StartPoint, gradient.EndPoint, gradient.Opacity,
            gradient.SpreadMethod, new(stops[0]), new(stops[1]), new(stops[2]));
        foreach (var item in _items)
        {
            if (item.Key == key)
            {
                drawing.DrawBitmap(item.Layer, 1, new Rect(0, 0, size.Width, size.Height), rect);
                return true;
            }
        }

        if (_items.Count == 2)
        {
            _items[0].Layer.Dispose();
            _items.RemoveAt(0);
        }
        var layer = drawing.CreateLayer(size);
        try
        {
            using var canvas = layer.CreateDrawingContext(false);
            canvas.Clear(Colors.Transparent);
            canvas.Transform = Matrix.CreateTranslation(-rect.X, -rect.Y) * Matrix.CreateScale(scale, scale);
            canvas.DrawRectangle(gradient, null, shape);
        }
        catch
        {
            layer.Dispose();
            throw;
        }
        _items.Add((key, layer));
        drawing.DrawBitmap(layer, 1, new Rect(0, 0, size.Width, size.Height), rect);
        return true;
    }

    public void Dispose()
    {
        foreach (var item in _items) item.Layer.Dispose();
        _items.Clear();
    }
}
