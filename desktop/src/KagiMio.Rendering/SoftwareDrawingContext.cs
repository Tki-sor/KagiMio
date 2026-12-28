using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;

namespace KagiMio.Rendering;

// Used only for direct CPU frames. Leave clipping, opacity and transforms on the
// original Skia canvas so the shadow still follows its control during motion.
internal sealed class SoftwareDrawingContext(IDrawingContextImpl target, ShadowCache shadows,
    BackdropCache backgrounds, PixelSize size, WindowsFramebuffer? framebuffer)
    : IDrawingContextImpl, IDrawingContextImplWithEffects, IDrawingContextWithAcrylicLikeSupport
{
    private readonly IDrawingContextImpl _target = target;
    private IDrawingContextImpl _drawing = target;
    // The compositor clears the damage, then the window paints its fallback
    // and background. Collapse only leading, fully opaque, edge-to-edge fills.
    // Any clip, effect, opacity or other drawing that can expose a lower layer
    // commits the pending color before applying that operation.
    private Color? _pendingClear;
    private bool _started;

    private IDrawingContextImpl Canvas
    {
        get
        {
            if (_pendingClear is { } color)
            {
                _pendingClear = null;
                _drawing.Clear(color);
            }
            return _drawing;
        }
    }

    private bool CoversSurface(Rect rect)
    {
        var transform = _drawing.Transform;
        return transform.M12 == 0 && transform.M21 == 0 && transform.M11 > 0 && transform.M22 > 0
            && rect.X * transform.M11 + transform.M31 <= 0 && rect.Y * transform.M22 + transform.M32 <= 0
            && rect.Right * transform.M11 + transform.M31 >= size.Width
            && rect.Bottom * transform.M22 + transform.M32 >= size.Height;
    }

    public void DrawRectangle(IBrush? brush, IPen? pen, RoundedRect rect, BoxShadows boxShadows = default)
    {
        if (_pendingClear.HasValue && !rect.IsRounded && pen is null && boxShadows.Count == 0
            && brush is ISolidColorBrush { Color.A: 255, Opacity: 1 } solid && CoversSurface(rect.Rect))
        {
            _pendingClear = solid.Color;
            return;
        }

        if (boxShadows.Count != 0 && shadows.TryDraw(Canvas, rect, boxShadows))
            boxShadows = default;

        if (pen is null && boxShadows.Count == 0 && brush is ILinearGradientBrush gradient
            && backgrounds.TryDraw(Canvas, gradient, rect))
            return;

        Canvas.DrawRectangle(brush, pen, rect, boxShadows);
    }

    public void DrawRectangle(IExperimentalAcrylicMaterial material, RoundedRect rect)
        => ((IDrawingContextWithAcrylicLikeSupport)Canvas).DrawRectangle(material, rect);
    public void PushEffect(IEffect effect) => ((IDrawingContextImplWithEffects)Canvas).PushEffect(effect);
    public void PopEffect() => ((IDrawingContextImplWithEffects)Canvas).PopEffect();
    public Matrix Transform { get => _drawing.Transform; set => _drawing.Transform = value; }
    public void Clear(Color color)
    {
        if (_started) Canvas.Clear(color);
        else _pendingClear = color;
        _started = true;
    }
    public void DrawBitmap(IBitmapImpl source, double opacity, Rect sourceRect, Rect destRect) => Canvas.DrawBitmap(source, opacity, sourceRect, destRect);
    public void DrawBitmap(IBitmapImpl source, IBrush opacityMask, Rect opacityMaskRect, Rect destRect) => Canvas.DrawBitmap(source, opacityMask, opacityMaskRect, destRect);
    public void DrawLine(IPen? pen, Point p1, Point p2) => Canvas.DrawLine(pen, p1, p2);
    public void DrawGeometry(IBrush? brush, IPen? pen, IGeometryImpl geometry) => Canvas.DrawGeometry(brush, pen, geometry);
    public void DrawRegion(IBrush? brush, IPen? pen, IPlatformRenderInterfaceRegion region) => Canvas.DrawRegion(brush, pen, region);
    public void DrawEllipse(IBrush? brush, IPen? pen, Rect rect) => Canvas.DrawEllipse(brush, pen, rect);
    public void DrawGlyphRun(IBrush? foreground, IGlyphRunImpl glyphRun) => Canvas.DrawGlyphRun(foreground, glyphRun);
    public IDrawingContextLayerImpl CreateLayer(PixelSize size) => Canvas.CreateLayer(size);
    public void PushClip(Rect clip)
    {
        if (_pendingClear.HasValue && CoversSurface(clip)) _drawing.PushClip(clip);
        else Canvas.PushClip(clip);
    }
    public void PushClip(RoundedRect clip) => Canvas.PushClip(clip);
    public void PushClip(IPlatformRenderInterfaceRegion region)
    {
        if (!_started && framebuffer is not null && _drawing == _target)
        {
            framebuffer.SetDamage(region);
            _drawing = framebuffer.TryRecord(size) ?? _target;
        }
        Canvas.PushClip(region);
    }
    public void PopClip() => Canvas.PopClip();
    public void PushLayer(Rect bounds) => Canvas.PushLayer(bounds);
    public void PopLayer() => Canvas.PopLayer();
    public void PushOpacity(double opacity, Rect? bounds) => Canvas.PushOpacity(opacity, bounds);
    public void PopOpacity() => Canvas.PopOpacity();
    public void PushOpacityMask(IBrush mask, Rect bounds) => Canvas.PushOpacityMask(mask, bounds);
    public void PopOpacityMask() => Canvas.PopOpacityMask();
    public void PushGeometryClip(IGeometryImpl clip) => Canvas.PushGeometryClip(clip);
    public void PopGeometryClip() => Canvas.PopGeometryClip();
    public void PushRenderOptions(RenderOptions renderOptions) => Canvas.PushRenderOptions(renderOptions);
    public void PopRenderOptions() => Canvas.PopRenderOptions();
    public object? GetFeature(Type t) => Canvas.GetFeature(t);
    public void Dispose()
    {
        try
        {
            if (Canvas != _target)
            {
                _drawing.Dispose();
                framebuffer!.FinishRecording(_target);
            }
        }
        finally
        {
            _target.Dispose();
        }
    }
}
