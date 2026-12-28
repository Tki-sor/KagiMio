using System.Runtime.InteropServices;

namespace KagiMio.Rendering;

// Avalonia's bundled ANGLE exposes EGL through the same loader used by Win32.
// Call only between BeginDraw (surface current) and the subsequent buffer swap.
internal static class AngleSwapInterval
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint GetCurrentDisplay();

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int SwapInterval(nint display, int interval);

    [DllImport("av_libGLESv2.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern nint EGL_GetProcAddress(string proc);

    private static readonly GetCurrentDisplay? Current;
    private static readonly SwapInterval? Swap;

    static AngleSwapInterval()
    {
        try
        {
            var current = EGL_GetProcAddress("eglGetCurrentDisplay");
            var swap = EGL_GetProcAddress("eglSwapInterval");
            if (current == 0 || swap == 0) return;
            Current = Marshal.GetDelegateForFunctionPointer<GetCurrentDisplay>(current);
            Swap = Marshal.GetDelegateForFunctionPointer<SwapInterval>(swap);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // WGL-only installations can still synchronize with the desktop.
        }
    }

    public static bool TrySet(bool sync)
    {
        nint display = Current?.Invoke() ?? 0;
        return display != 0 && Swap is not null && Swap(display, sync ? 1 : 0) != 0;
    }
}
