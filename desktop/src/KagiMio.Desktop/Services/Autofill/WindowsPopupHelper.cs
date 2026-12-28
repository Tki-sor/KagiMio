using System.Runtime.InteropServices;

namespace KagiMio.Desktop.Services.Autofill;

/// <summary>
/// Deterministic physical-pixel placement outcome for an autofill popup overlay.
/// </summary>
public readonly record struct PopupPlacement(int X, int Y, bool FlippedAbove);

/// <summary>
/// Win32 non-activating overlay style helper and deterministic DPI/multi-monitor popup positioning math.
/// </summary>
public static class WindowsPopupHelper
{
    public const int DefaultVerticalGapPx = 6;

    private const int GwlExStyle = -20;
    private const nint WsExToolWindow = 0x00000080;
    private const nint WsExNoActivate = 0x08000000;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private static readonly nint HwndTopMost = new(-1);

    /// <summary>
    /// Applies <c>WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW</c> to a popup window HWND so showing or
    /// clicking the popup never steals keyboard focus from the target login window.
    /// </summary>
    public static bool ApplyNoActivateStyle(nint hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0)
        {
            return false;
        }

        try
        {
            nint currentExStyle = GetWindowLongPtrSafe(hwnd, GwlExStyle);
            nint updatedExStyle = currentExStyle | WsExNoActivate | WsExToolWindow;

            if (updatedExStyle != currentExStyle)
            {
                _ = SetWindowLongPtrSafe(hwnd, GwlExStyle, updatedExStyle);
            }

            return SetWindowPos(
                hwnd,
                0,
                0,
                0,
                0,
                0,
                SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Positions a topmost popup window in physical screen pixels without activating it.
    /// </summary>
    public static bool MovePopupNoActivate(nint hwnd, int x, int y)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0)
        {
            return false;
        }

        try
        {
            return SetWindowPos(
                hwnd,
                HwndTopMost,
                x,
                y,
                0,
                0,
                SwpNoSize | SwpNoActivate);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Computes physical-pixel top-left coordinates for a popup anchored to <paramref name="anchorRect"/>
    /// inside <paramref name="monitorWorkArea"/>.
    /// Places the popup 6px below the anchor left-aligned, flips 6px above if the bottom overflows
    /// the monitor work area, and clamps horizontally (and vertically on narrow/short screens)
    /// inside the work area. Supports negative coordinates for secondary monitors.
    /// </summary>
    public static PopupPlacement ComputePopupPosition(
        ScreenRect anchorRect,
        int popupWidthPx,
        int popupHeightPx,
        ScreenRect monitorWorkArea)
    {
        int width = Math.Max(0, popupWidthPx);
        int height = Math.Max(0, popupHeightPx);

        int workLeft = monitorWorkArea.Left;
        int workTop = monitorWorkArea.Top;
        int workRight = monitorWorkArea.Right;
        int workBottom = monitorWorkArea.Bottom;

        // 1. Horizontal placement: left-aligned with anchor, clamped strictly inside monitor work area.
        int x;
        int maxX = workRight - width;
        if (maxX < workLeft)
        {
            // Popup is wider than the monitor work area: pin to work-area left edge.
            x = workLeft;
        }
        else
        {
            x = Math.Clamp(anchorRect.Left, workLeft, maxX);
        }

        // 2. Vertical placement: 6px below anchor by default; flip 6px above if bottom overflows.
        int belowY = anchorRect.Bottom + DefaultVerticalGapPx;
        int aboveY = anchorRect.Top - DefaultVerticalGapPx - height;
        int maxY = Math.Max(workTop, workBottom - height);

        bool flippedAbove;
        int y;

        if (belowY + height <= workBottom)
        {
            y = Math.Max(workTop, belowY);
            flippedAbove = false;
        }
        else if (aboveY >= workTop)
        {
            y = aboveY;
            flippedAbove = true;
        }
        else
        {
            // Neither side fits cleanly on a very short display; pick the side with more space and clamp.
            int spaceAbove = anchorRect.Top - workTop;
            int spaceBelow = workBottom - anchorRect.Bottom;
            if (spaceAbove > spaceBelow)
            {
                y = Math.Clamp(aboveY, workTop, maxY);
                flippedAbove = true;
            }
            else
            {
                y = Math.Clamp(belowY, workTop, maxY);
                flippedAbove = false;
            }
        }

        return new PopupPlacement(x, y, flippedAbove);
    }

    private static nint GetWindowLongPtrSafe(nint hwnd, int index)
    {
        return nint.Size == 8
            ? GetWindowLongPtrW(hwnd, index)
            : new nint(GetWindowLongW(hwnd, index));
    }

    private static nint SetWindowLongPtrSafe(nint hwnd, int index, nint newLong)
    {
        return nint.Size == 8
            ? SetWindowLongPtrW(hwnd, index, newLong)
            : new nint(SetWindowLongW(hwnd, index, (int)newLong));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true, SetLastError = true)]
    private static extern int GetWindowLongW(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", ExactSpelling = true, SetLastError = true)]
    private static extern int SetWindowLongW(nint hwnd, int index, int newLong);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", ExactSpelling = true, SetLastError = true)]
    private static extern nint GetWindowLongPtrW(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", ExactSpelling = true, SetLastError = true)]
    private static extern nint SetWindowLongPtrW(nint hwnd, int index, nint newLong);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        nint hwnd,
        nint hwndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint flags);
}
