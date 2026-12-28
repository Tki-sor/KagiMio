using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;

namespace KagiMio.Desktop.Services.Platform;

internal static class DisplayRefreshRate
{
    private const int DefaultRate = 60;
    private const uint ActivePaths = 2; // QDC_ONLY_ACTIVE_PATHS
    private const int InsufficientBuffer = 122;

    public static int Read(Window window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return DefaultRate;
        }

        try
        {
            // Win32 DisplayName can be a friendly name shared by multiple monitors.
            // Both the screen bounds and the source mode use desktop pixel coordinates.
            return window.Screens.ScreenFromWindow(window) is { } screen
                ? ReadActiveMode(screen.Bounds)
                : DefaultRate;
        }
        catch (Exception error) when (error is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        {
            return DefaultRate;
        }
    }

    private static int ReadActiveMode(PixelRect bounds)
    {
        // Hot-plugging a display can change the required buffer sizes between calls.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (GetDisplayConfigBufferSizes(ActivePaths, out uint pathCount, out uint modeCount) != 0
                || pathCount == 0 || modeCount == 0)
            {
                break;
            }

            var paths = new DisplayPath[pathCount];
            var modes = new DisplayMode[modeCount];
            int result = QueryDisplayConfig(ActivePaths, ref pathCount, paths, ref modeCount, modes, 0);
            if (result == InsufficientBuffer)
            {
                continue;
            }

            if (result == 0)
            {
                for (int i = 0; i < pathCount; i++)
                {
                    ref readonly var path = ref paths[i];
                    if (path.SourceIndex >= modeCount || !modes[path.SourceIndex].Matches(bounds))
                    {
                        continue;
                    }

                    // A path may leave the rate unspecified and use its target signal timing.
                    var rate = path.RefreshRate;
                    if (!rate.IsValid && path.TargetIndex < modeCount && modes[path.TargetIndex].Type == 2)
                    {
                        rate = modes[path.TargetIndex].VerticalSync;
                    }

                    if (rate.IsValid)
                    {
                        return (int)Math.Round((double)rate.Numerator / rate.Denominator, MidpointRounding.AwayFromZero);
                    }
                }
            }

            break;
        }

        return DefaultRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rate
    {
        public uint Numerator;
        public uint Denominator;
        public readonly bool IsValid => Denominator > 0 && Numerator > Denominator;
    }

    // Fixed-width fields from the Windows SDK DISPLAYCONFIG_PATH_INFO and
    // DISPLAYCONFIG_MODE_INFO. The latter overlays source and target data in a union.
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct DisplayPath
    {
        [FieldOffset(12)] public uint SourceIndex;
        [FieldOffset(32)] public uint TargetIndex;
        [FieldOffset(48)] public Rate RefreshRate;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct DisplayMode
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(16)] public uint Width;
        [FieldOffset(20)] public uint Height;
        [FieldOffset(28)] public int X;
        [FieldOffset(32)] public int Y;
        [FieldOffset(32)] public Rate VerticalSync;

        public readonly bool Matches(PixelRect rect) =>
            Type == 1 && X == rect.X && Y == rect.Y && Width == rect.Width && Height == rect.Height;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] DisplayPath[] paths,
        ref uint modeCount, [Out] DisplayMode[] modes, nint topology);
}
