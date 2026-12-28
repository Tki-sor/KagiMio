using Avalonia;
using Avalonia.Rendering.Composition;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;
using KagiMio.Desktop.Services.Platform;
using KagiMio.Rendering;

namespace KagiMio.Desktop;

public static class Program
{
    public static StartupWindowMode ParsedStartupMode { get; private set; } = StartupWindowMode.Auth;

    [STAThread]
    public static void Main(string[] args)
    {
        ParsedStartupMode = ParseStartupMode(args);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static StartupWindowMode ParseStartupMode(string[]? args)
    {
        if (args is null || args.Length == 0)
        {
            return StartupWindowMode.Auth;
        }

        foreach (var arg in args)
        {
            if (string.Equals(arg, "--preview-popup-dark", StringComparison.OrdinalIgnoreCase))
            {
                return StartupWindowMode.PreviewPopupDark;
            }

            if (string.Equals(arg, "--preview-popup", StringComparison.OrdinalIgnoreCase))
            {
                return StartupWindowMode.PreviewPopupLight;
            }

            if (string.Equals(arg, "--main", StringComparison.OrdinalIgnoreCase))
            {
                return StartupWindowMode.Main;
            }

            if (string.Equals(arg, "--background", StringComparison.OrdinalIgnoreCase))
            {
                return StartupWindowMode.Background;
            }
        }

        return StartupWindowMode.Auth;
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        // Avalonia chooses the renderer before creating windows. Pass the same normalized
        // configuration to the session so startup does not read and parse it twice.
        var store = new LocalConfigStore(NativeCoreBridge.ResolveDefaultDataDirectory());
        var config = store.Load();
        var renderer = new RenderMode(config.Settings.UseCpuRendering);
        var builder = AppBuilder.Configure(() => new App
            { StartupMode = ParsedStartupMode, StartupConfig = (store, config), Renderer = renderer })
            .UsePlatformDetect()
            .With(CreateWin32Options())
            .With(new CompositionOptions { UseRegionDirtyRectClipping = true });
        renderer.Install(builder);

#if DEBUG
        builder.LogToTrace();
#endif
        return builder;
    }

    internal static Win32PlatformOptions CreateWin32Options() => new()
    {
        ShouldRenderOnUIThread = false,
        // ANGLE and the CPU framebuffer can present to the same HWND only with
        // a redirection surface. RenderMode selects the actual drawing target.
        RenderingMode = [Win32RenderingMode.AngleEgl, Win32RenderingMode.Wgl, Win32RenderingMode.Software],
        CompositionMode = [Win32CompositionMode.RedirectionSurface]
    };
}
