using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;

namespace KagiMio.Rendering;

// Keep Avalonia's Skia resources, fonts, bitmap decoding and geometry unchanged.
// Only the backend context needs to know about window target selection.
internal sealed class RenderInterface(IPlatformRenderInterface skia, RenderMode mode) : IPlatformRenderInterface
{
    public bool SupportsIndividualRoundRects => skia.SupportsIndividualRoundRects;
    public AlphaFormat DefaultAlphaFormat => skia.DefaultAlphaFormat;
    public PixelFormat DefaultPixelFormat => skia.DefaultPixelFormat;
    public bool SupportsRegions => skia.SupportsRegions;
    public IGeometryImpl CreateEllipseGeometry(Rect rect)
        => skia.CreateEllipseGeometry(rect);
    public IGeometryImpl CreateLineGeometry(Point p1, Point p2)
        => skia.CreateLineGeometry(p1, p2);
    public IGeometryImpl CreateRectangleGeometry(Rect rect)
        => skia.CreateRectangleGeometry(rect);
    public IStreamGeometryImpl CreateStreamGeometry()
        => skia.CreateStreamGeometry();
    public IGeometryImpl CreateGeometryGroup(FillRule fillRule, IReadOnlyList<IGeometryImpl> children)
        => skia.CreateGeometryGroup(fillRule, children);
    public IGeometryImpl CreateCombinedGeometry(GeometryCombineMode combineMode, IGeometryImpl g1, IGeometryImpl g2)
        => skia.CreateCombinedGeometry(combineMode, g1, g2);
    public IGeometryImpl BuildGlyphRunGeometry(GlyphRun glyphRun)
        => skia.BuildGlyphRunGeometry(glyphRun);
    public IRenderTargetBitmapImpl CreateRenderTargetBitmap(PixelSize size, Vector dpi)
        => skia.CreateRenderTargetBitmap(size, dpi);
    public IWriteableBitmapImpl CreateWriteableBitmap(PixelSize size, Vector dpi, PixelFormat format, AlphaFormat alphaFormat)
        => skia.CreateWriteableBitmap(size, dpi, format, alphaFormat);
    public IBitmapImpl LoadBitmap(string fileName)
        => skia.LoadBitmap(fileName);
    public IBitmapImpl LoadBitmap(Stream stream)
        => skia.LoadBitmap(stream);
    public IWriteableBitmapImpl LoadWriteableBitmapToWidth(Stream stream, int width, BitmapInterpolationMode interpolationMode = BitmapInterpolationMode.HighQuality)
        => skia.LoadWriteableBitmapToWidth(stream, width, interpolationMode);
    public IWriteableBitmapImpl LoadWriteableBitmapToHeight(Stream stream, int height, BitmapInterpolationMode interpolationMode = BitmapInterpolationMode.HighQuality)
        => skia.LoadWriteableBitmapToHeight(stream, height, interpolationMode);
    public IWriteableBitmapImpl LoadWriteableBitmap(string fileName)
        => skia.LoadWriteableBitmap(fileName);
    public IWriteableBitmapImpl LoadWriteableBitmap(Stream stream)
        => skia.LoadWriteableBitmap(stream);
    public IBitmapImpl LoadBitmapToWidth(Stream stream, int width, BitmapInterpolationMode interpolationMode = BitmapInterpolationMode.HighQuality)
        => skia.LoadBitmapToWidth(stream, width, interpolationMode);
    public IBitmapImpl LoadBitmapToHeight(Stream stream, int height, BitmapInterpolationMode interpolationMode = BitmapInterpolationMode.HighQuality)
        => skia.LoadBitmapToHeight(stream, height, interpolationMode);
    public IBitmapImpl ResizeBitmap(IBitmapImpl bitmapImpl, PixelSize destinationSize, BitmapInterpolationMode interpolationMode = BitmapInterpolationMode.HighQuality)
        => skia.ResizeBitmap(bitmapImpl, destinationSize, interpolationMode);
    public IBitmapImpl LoadBitmap(PixelFormat format, AlphaFormat alphaFormat, nint data, PixelSize size, Vector dpi, int stride)
        => skia.LoadBitmap(format, alphaFormat, data, size, dpi, stride);
    public IGlyphRunImpl CreateGlyphRun(IGlyphTypeface glyphTypeface, double fontRenderingEmSize, IReadOnlyList<GlyphInfo> glyphInfos, Point baselineOrigin)
        => skia.CreateGlyphRun(glyphTypeface, fontRenderingEmSize, glyphInfos, baselineOrigin);
    public IPlatformRenderInterfaceContext CreateBackendContext(IPlatformGraphicsContext? graphicsApiContext)
        => new RenderMode.Context(skia, graphicsApiContext, mode);
    public bool IsSupportedBitmapPixelFormat(PixelFormat format)
        => skia.IsSupportedBitmapPixelFormat(format);
    public IPlatformRenderInterfaceRegion CreateRegion()
        => skia.CreateRegion();
}
