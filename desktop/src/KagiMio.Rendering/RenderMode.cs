using Avalonia;
using Avalonia.Controls.Platform.Surfaces;
using Avalonia.Platform;
using Avalonia.Rendering;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KagiMio.Rendering;

/// <summary>Switch a window's Skia drawing target at the next composition frame.</summary>
public sealed class RenderMode(bool useCpu)
{
    private volatile bool _useCpu = useCpu;
    private readonly FrameClock _clock = new();
    public void SetFramePacing(int limit, int displayHz, bool enableVSync)
        => _clock.SetPacing(limit, displayHz, enableVSync);

    public bool UseCpu
    {
        get => _useCpu;
        set => _useCpu = value;
    }

    public event Action? GpuUnavailable;

    public void Install(AppBuilder builder)
    {
        var initialize = builder.RenderingSubsystemInitializer
            ?? throw new InvalidOperationException("Choose a rendering subsystem first.");
        builder.UseRenderingSubsystem(() =>
        {
            initialize();
            var skia = AvaloniaLocator.Current.GetRequiredService<IPlatformRenderInterface>();
            AvaloniaLocator.CurrentMutable.Bind<IPlatformRenderInterface>().ToConstant(new RenderInterface(skia, this));
        }, builder.RenderingSubsystemName ?? "Skia");

        if (OperatingSystem.IsWindows())
        {
            var platform = builder.WindowingSubsystemInitializer!;
            builder.UseWindowingSubsystem(() =>
            {
                // Win32 registers its thread-pool timer immediately before constructing
                // the compositor. Override only that lookup during platform startup.
                var original = AvaloniaLocator.Current;
                var scope = new AvaloniaLocator(original);
                scope.Bind<IRenderTimer>().ToConstant(_clock);
                AvaloniaLocator.Current = scope;
                try { platform(); }
                finally { AvaloniaLocator.Current = original; }
            }, builder.WindowingSubsystemName ?? "Win32");
        }
    }

    internal void FallBack()
    {
        if (!_useCpu)
        {
            _useCpu = true;
            GpuUnavailable?.Invoke();
        }
    }

    internal sealed class Context(IPlatformRenderInterface skia, IPlatformGraphicsContext? device, RenderMode mode)
        : IPlatformRenderInterfaceContext
    {
        private readonly IPlatformRenderInterfaceContext _software = skia.CreateBackendContext(null);
        private IPlatformRenderInterfaceContext? _accelerated;

        public bool IsLost => device?.IsLost == true;
        public IReadOnlyDictionary<Type, object> PublicFeatures => _software.PublicFeatures;
        public object? TryGetFeature(Type featureType) => _software.TryGetFeature(featureType);

        public IRenderTarget CreateRenderTarget(IEnumerable<object> surfaces)
        {
            var available = surfaces as object[] ?? surfaces.ToArray();
            var hasFramebuffer = available.Any(s => s is IFramebufferPlatformSurface);
            bool wantsGpu = !mode.UseCpu;
            if ((wantsGpu || !hasFramebuffer) && device is not null)
            {
                try
                {
                    _accelerated ??= skia.CreateBackendContext(device);
                    // Skia silently chooses software if the surface is unsupported.
                    // Excluding the CPU surface makes fallback explicit to the UI.
                    var gpu = _accelerated.CreateRenderTarget(available.Where(s => s is not IFramebufferPlatformSurface));
                    return new Target(gpu, mode, cpu: false, canSwitch: hasFramebuffer);
                }
                catch (Exception error) when (hasFramebuffer && error is not RenderTargetNotReadyException
                    and not RenderTargetCorruptedException and not OutOfMemoryException)
                {
                    Trace.TraceWarning("GPU target unavailable: {0}", error.Message);
                }
            }

            if (wantsGpu) mode.FallBack();
            var window = available.OfType<IPlatformHandle>().FirstOrDefault(h => h.HandleDescriptor == "HWND");
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393) && window is not null && hasFramebuffer)
            {
                var framebuffer = new WindowsFramebuffer(window);
                return new Target(_software.CreateRenderTarget([framebuffer]), mode, true, true, window, framebuffer);
            }
            return new Target(_software.CreateRenderTarget(available), mode, cpu: true, canSwitch: true, window);
        }

        public IDrawingContextLayerImpl CreateOffscreenRenderTarget(PixelSize size, double scaling)
            => (mode.UseCpu ? _software : _accelerated ?? _software).CreateOffscreenRenderTarget(size, scaling);

        public void Dispose()
        {
            _accelerated?.Dispose();
            _software.Dispose();
        }
    }

    // The compositor checks IsCorrupted on the render thread before drawing.
    // Its normal replacement path releases both the old layer and the target.
    internal sealed class Target(IRenderTarget inner, RenderMode mode, bool cpu, bool canSwitch,
        IPlatformHandle? window = null, WindowsFramebuffer? framebuffer = null) : IRenderTarget2
    {
        private PixelSize _lastSize;
        private ShadowCache? _shadows;
        private BackdropCache? _backgrounds;
        private bool _direct;
        private bool? _lastSync;
        private bool _usesSwapInterval;
        public bool IsCorrupted => (canSwitch && mode.UseCpu != cpu) || inner.IsCorrupted;

        // Both Win32 framebuffer implementations keep the BGRA buffer until
        // resize. The default adapter loses this fact and blits a full extra layer.
        // Prime each new target via that layer to force a complete first repaint.
        public RenderTargetProperties Properties
        {
            get
            {
                // The compositor bypasses this query when it needs its own layer
                // (e.g. diagnostic overlays). In that case preserve native blitting.
                _direct = cpu && OperatingSystem.IsWindows() && _lastSize.Width > 0 && window is not null
                    && GetClientRect(window.Handle, out var bounds)
                    && bounds.Right == _lastSize.Width && bounds.Bottom == _lastSize.Height;
                return _direct ? new() { RetainsPreviousFrameContents = true, IsSuitableForDirectRendering = true }
                    : (inner as IRenderTarget2)?.Properties ?? default;
            }
        }

        public IDrawingContextImpl CreateDrawingContext(PixelSize size, out RenderTargetDrawingContextProperties properties)
        {
            properties = default;
            var drawing = inner is IRenderTarget2 target
                ? target.CreateDrawingContext(size, out properties)
                : inner.CreateDrawingContext(false);
            bool retained = _lastSize == size;
            if (!retained)
            {
                _shadows?.Dispose();
                _backgrounds?.Dispose();
            }
            if (_direct)
            {
                _direct = false;
                properties = new() { PreviousFrameIsRetained = retained };
                if (retained)
                {
                    drawing = new SoftwareDrawingContext(drawing, _shadows ??= new ShadowCache(),
                        _backgrounds ??= new BackdropCache(), size, framebuffer);
                }
            }
            if (!cpu && OperatingSystem.IsWindows() && (!retained || _lastSync != mode._clock.Sync))
            {
                _lastSync = mode._clock.Sync;
                _usesSwapInterval = AngleSwapInterval.TrySet(_lastSync.Value);
            }
            _lastSize = size;
            mode._clock.OnDraw(_usesSwapInterval);
            return drawing;
        }

        public IDrawingContextImpl CreateDrawingContext(bool useScaledDrawing) => inner.CreateDrawingContext(useScaledDrawing);

        [StructLayout(LayoutKind.Sequential)]
        private struct ClientRect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(nint window, out ClientRect bounds);

        public void Dispose()
        {
            _shadows?.Dispose();
            _backgrounds?.Dispose();
            inner.Dispose();
        }
    }
}
