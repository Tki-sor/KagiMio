using System.Runtime.InteropServices;

namespace KagiMio.Desktop.Services.Platform;

public sealed class WindowsSessionGuardService : ISessionGuardService
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    private const int HotkeyId = 0x4B4D; // 'KM'
    private const int PopupEscapeHotkeyId = 0x4B45; // 'KE'
    private const uint VkEscape = 0x1B;
    private const uint NotifyForThisSession = 0;

    private const uint WmClose = 0x0010;
    private const uint WmDestroy = 0x0002;
    private const uint WmPowerBroadcast = 0x0218;
    private const uint WmWtsSessionChange = 0x02B1;
    private const uint WmHotkey = 0x0312;
    private const uint WmApp = 0x8000;
    private const uint WmAppUpdateHotkey = WmApp + 1;
    private const uint WmAppShutdown = WmApp + 2;
    private const uint WmAppSetPopupEscape = WmApp + 3;

    private const nuint WtsConsoleDisconnect = 0x2;
    private const nuint WtsSessionLock = 0x7;
    private const nuint PbtApmSuspend = 0x0004;

    private static readonly nint HwndMessage = new(-3);

    private readonly object _lifecycleLock = new();
    private readonly object _hotkeyCommandLock = new();
    private readonly object _popupEscapeCommandLock = new();

    private Thread? _pumpThread;
    private int _pumpThreadId;
    private ManualResetEventSlim? _readySignal;
    private ManualResetEventSlim? _hotkeyReplySignal;
    private ManualResetEventSlim? _popupEscapeReplySignal;
    private WndProcDelegate? _wndProcDelegate;
    private string? _windowClassName;
    private nint _hwnd;
    private bool _wtsRegistered;
    private bool _hotkeyRegistered;
    private bool _popupEscapeRegistered;
    private string? _registeredHotkey;
    private volatile bool _isRunning;
    private bool _disposed;

    // Pending hotkey request marshaled to the message-pump thread.
    private bool _pendingClearHotkey;
    private uint _pendingModifiers;
    private uint _pendingVirtualKey;
    private string? _pendingShortcutLabel;
    private bool _pendingHotkeyResult;
    private bool _pendingPopupEscapeResult;

    public bool IsRunning => _isRunning;

    public string? RegisteredHotkey
    {
        get
        {
            lock (_hotkeyCommandLock)
            {
                return _registeredHotkey;
            }
        }
    }

    public event EventHandler<SessionLockDetectedEventArgs>? SystemLockOrSleepDetected;

    public event EventHandler? GlobalLockHotkeyPressed;

    public event EventHandler? PopupEscapePressed;

    /// <summary>
    /// Parses a human-readable shortcut such as "Ctrl + Shift + L" or "Alt + F12" into
    /// Win32 RegisterHotKey modifier flags and virtual key code.
    /// Requires at least one modifier key and exactly one primary key.
    /// </summary>
    public static bool TryParseShortcut(string? shortcut, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;

        if (string.IsNullOrWhiteSpace(shortcut))
        {
            return false;
        }

        string trimmed = shortcut.Trim();
        if (trimmed.StartsWith('+') || trimmed.EndsWith('+'))
        {
            return false;
        }

        string[] parts = trimmed.Split('+');
        if (parts.Length < 2)
        {
            return false;
        }

        uint parsedModifiers = 0;
        uint parsedKey = 0;

        foreach (string rawPart in parts)
        {
            string token = rawPart.Trim();
            if (token.Length == 0)
            {
                return false;
            }

            if (TryParseModifier(token, out uint modFlag))
            {
                parsedModifiers |= modFlag;
                continue;
            }

            if (parsedKey != 0)
            {
                // More than one non-modifier key is invalid for RegisterHotKey.
                return false;
            }

            if (!TryParseVirtualKey(token, out parsedKey))
            {
                return false;
            }
        }

        if (parsedModifiers == 0 || parsedKey == 0)
        {
            return false;
        }

        modifiers = parsedModifiers;
        virtualKey = parsedKey;
        return true;
    }

    public void Start(string? initialHotkey = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        ManualResetEventSlim readySignal;
        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(WindowsSessionGuardService));
            }

            if (_isRunning)
            {
                return;
            }

            _readySignal?.Dispose();
            _readySignal = new ManualResetEventSlim(false);
            readySignal = _readySignal;

            lock (_hotkeyCommandLock)
            {
                _hotkeyReplySignal?.Dispose();
                _hotkeyReplySignal = new ManualResetEventSlim(false);
            }

            lock (_popupEscapeCommandLock)
            {
                _popupEscapeReplySignal?.Dispose();
                _popupEscapeReplySignal = new ManualResetEventSlim(false);
            }

            _pumpThread = new Thread(MessagePumpThreadProc)
            {
                IsBackground = true,
                Name = "KagiMio-SessionGuard"
            };
            _pumpThread.Start();
        }

        readySignal.Wait(TimeSpan.FromSeconds(5));

        if (!string.IsNullOrWhiteSpace(initialHotkey))
        {
            UpdateHotkey(initialHotkey);
        }
    }

    public bool UpdateHotkey(string? shortcut)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        lock (_hotkeyCommandLock)
        {
            if (!_isRunning || _hwnd == 0 || _hotkeyReplySignal is null)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(shortcut))
            {
                _pendingClearHotkey = true;
                _pendingModifiers = 0;
                _pendingVirtualKey = 0;
                _pendingShortcutLabel = null;
            }
            else
            {
                if (!TryParseShortcut(shortcut, out uint modifiers, out uint vk))
                {
                    return false;
                }

                _pendingClearHotkey = false;
                _pendingModifiers = modifiers;
                _pendingVirtualKey = vk;
                _pendingShortcutLabel = shortcut.Trim();
            }

            _pendingHotkeyResult = false;
            _hotkeyReplySignal.Reset();

            if (!PostMessageW(_hwnd, WmAppUpdateHotkey, 0, 0))
            {
                return false;
            }

            if (!_hotkeyReplySignal.Wait(TimeSpan.FromSeconds(2)))
            {
                return false;
            }

            return _pendingHotkeyResult;
        }
    }

    public bool SetPopupEscapeCapture(bool enabled)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        if (Environment.CurrentManagedThreadId == Volatile.Read(ref _pumpThreadId))
        {
            nint localHwnd = _hwnd;
            if (!_isRunning || localHwnd == 0)
            {
                return false;
            }

            return ApplyPopupEscapeCaptureOnPumpThread(localHwnd, enabled);
        }

        lock (_popupEscapeCommandLock)
        {
            if (!_isRunning || _hwnd == 0 || _popupEscapeReplySignal is null)
            {
                return false;
            }

            _pendingPopupEscapeResult = false;
            _popupEscapeReplySignal.Reset();

            if (!PostMessageW(_hwnd, WmAppSetPopupEscape, enabled ? (nuint)1 : 0, 0))
            {
                return false;
            }

            if (!_popupEscapeReplySignal.Wait(TimeSpan.FromSeconds(2)))
            {
                return false;
            }

            return _pendingPopupEscapeResult;
        }
    }

    public void Stop()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Thread? threadToJoin;
        nint hwndToStop;

        lock (_lifecycleLock)
        {
            threadToJoin = _pumpThread;
            hwndToStop = _hwnd;
            _pumpThread = null;
        }

        if (hwndToStop != 0)
        {
            _ = PostMessageW(hwndToStop, WmAppShutdown, 0, 0);
        }

        if (threadToJoin is not null && threadToJoin != Thread.CurrentThread)
        {
            threadToJoin.Join(TimeSpan.FromSeconds(2));
        }

        lock (_lifecycleLock)
        {
            _isRunning = false;
            _hwnd = 0;
            _readySignal?.Dispose();
            _readySignal = null;

            lock (_hotkeyCommandLock)
            {
                _registeredHotkey = null;
                _hotkeyReplySignal?.Dispose();
                _hotkeyReplySignal = null;
            }

            lock (_popupEscapeCommandLock)
            {
                _popupEscapeReplySignal?.Dispose();
                _popupEscapeReplySignal = null;
            }
        }
    }

    public void Dispose()
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Stop();
    }

    private void MessagePumpThreadProc()
    {
        Volatile.Write(ref _pumpThreadId, Environment.CurrentManagedThreadId);
        nint hInstance = GetModuleHandleW(null);
        string className = "KagiMioSessionGuard_" + Guid.NewGuid().ToString("N");
        _windowClassName = className;
        _wndProcDelegate = WindowProc;

        var wndClass = new WndClassExW
        {
            cbSize = (uint)Marshal.SizeOf<WndClassExW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            hInstance = hInstance,
            lpszClassName = className
        };

        ushort atom = RegisterClassExW(ref wndClass);
        if (atom == 0)
        {
            _readySignal?.Set();
            return;
        }

        nint hwnd = CreateWindowExW(
            dwExStyle: 0,
            lpClassName: className,
            lpWindowName: "KagiMioSessionGuardWindow",
            dwStyle: 0,
            x: 0,
            y: 0,
            nWidth: 0,
            nHeight: 0,
            hWndParent: HwndMessage,
            hMenu: 0,
            hInstance: hInstance,
            lpParam: 0);

        if (hwnd == 0)
        {
            _ = UnregisterClassW(className, hInstance);
            _readySignal?.Set();
            return;
        }

        _hwnd = hwnd;
        _wtsRegistered = WTSRegisterSessionNotification(hwnd, NotifyForThisSession);
        _isRunning = true;
        _readySignal?.Set();

        try
        {
            while (GetMessageW(out Win32Msg msg, 0, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        finally
        {
            CleanupOnPumpThread(hwnd, hInstance, className);
            _isRunning = false;
            _hwnd = 0;
            Volatile.Write(ref _pumpThreadId, 0);
            _wndProcDelegate = null;
            _windowClassName = null;
            _hotkeyReplySignal?.Set();
            _popupEscapeReplySignal?.Set();
        }
    }

    private void CleanupOnPumpThread(nint hwnd, nint hInstance, string className)
    {
        if (_popupEscapeRegistered && hwnd != 0)
        {
            _ = UnregisterHotKey(hwnd, PopupEscapeHotkeyId);
            _popupEscapeRegistered = false;
        }

        if (_hotkeyRegistered && hwnd != 0)
        {
            _ = UnregisterHotKey(hwnd, HotkeyId);
            _hotkeyRegistered = false;
        }

        if (_wtsRegistered && hwnd != 0)
        {
            _ = WTSUnRegisterSessionNotification(hwnd);
            _wtsRegistered = false;
        }

        if (hwnd != 0 && IsWindow(hwnd))
        {
            _ = DestroyWindow(hwnd);
        }

        if (!string.IsNullOrEmpty(className))
        {
            _ = UnregisterClassW(className, hInstance);
        }
    }

    private nint WindowProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WmWtsSessionChange:
                if (wParam == WtsSessionLock)
                {
                    RaiseSystemLockOrSleep(SessionLockEventKind.SessionLock);
                }
                else if (wParam == WtsConsoleDisconnect)
                {
                    RaiseSystemLockOrSleep(SessionLockEventKind.ConsoleDisconnect);
                }

                return 0;

            case WmPowerBroadcast:
                if (wParam == PbtApmSuspend)
                {
                    RaiseSystemLockOrSleep(SessionLockEventKind.PowerSuspend);
                }

                return 0;

            case WmHotkey:
                if (wParam == (nuint)HotkeyId)
                {
                    RaiseGlobalLockHotkey();
                }
                else if (wParam == (nuint)PopupEscapeHotkeyId)
                {
                    if (_popupEscapeRegistered)
                    {
                        _ = UnregisterHotKey(hwnd, PopupEscapeHotkeyId);
                        _popupEscapeRegistered = false;
                    }

                    RaisePopupEscapePressed();
                }

                return 0;

            case WmAppUpdateHotkey:
                HandleUpdateHotkeyOnPumpThread(hwnd);
                return 0;

            case WmAppSetPopupEscape:
                HandleSetPopupEscapeOnPumpThread(hwnd, wParam != 0);
                return 0;

            case WmAppShutdown:
            case WmClose:
                if (_popupEscapeRegistered)
                {
                    _ = UnregisterHotKey(hwnd, PopupEscapeHotkeyId);
                    _popupEscapeRegistered = false;
                }

                if (_hotkeyRegistered)
                {
                    _ = UnregisterHotKey(hwnd, HotkeyId);
                    _hotkeyRegistered = false;
                }

                if (_wtsRegistered)
                {
                    _ = WTSUnRegisterSessionNotification(hwnd);
                    _wtsRegistered = false;
                }

                _ = DestroyWindow(hwnd);
                return 0;

            case WmDestroy:
                if (_popupEscapeRegistered)
                {
                    _ = UnregisterHotKey(hwnd, PopupEscapeHotkeyId);
                    _popupEscapeRegistered = false;
                }

                if (_hotkeyRegistered)
                {
                    _ = UnregisterHotKey(hwnd, HotkeyId);
                    _hotkeyRegistered = false;
                }

                PostQuitMessage(0);
                return 0;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void HandleUpdateHotkeyOnPumpThread(nint hwnd)
    {
        try
        {
            if (_hotkeyRegistered)
            {
                _ = UnregisterHotKey(hwnd, HotkeyId);
                _hotkeyRegistered = false;
                _registeredHotkey = null;
            }

            if (_pendingClearHotkey)
            {
                _pendingHotkeyResult = true;
                return;
            }

            bool ok = RegisterHotKey(hwnd, HotkeyId, _pendingModifiers | ModNoRepeat, _pendingVirtualKey);
            _hotkeyRegistered = ok;
            _registeredHotkey = ok ? _pendingShortcutLabel : null;
            _pendingHotkeyResult = ok;
        }
        finally
        {
            _hotkeyReplySignal?.Set();
        }
    }

    private void HandleSetPopupEscapeOnPumpThread(nint hwnd, bool enabled)
    {
        try
        {
            _pendingPopupEscapeResult = ApplyPopupEscapeCaptureOnPumpThread(hwnd, enabled);
        }
        finally
        {
            _popupEscapeReplySignal?.Set();
        }
    }

    private bool ApplyPopupEscapeCaptureOnPumpThread(nint hwnd, bool enabled)
    {
        if (enabled)
        {
            if (_popupEscapeRegistered)
            {
                return true;
            }

            bool ok = RegisterHotKey(hwnd, PopupEscapeHotkeyId, ModNoRepeat, VkEscape);
            _popupEscapeRegistered = ok;
            return ok;
        }

        if (_popupEscapeRegistered)
        {
            _ = UnregisterHotKey(hwnd, PopupEscapeHotkeyId);
            _popupEscapeRegistered = false;
        }

        return true;
    }

    private void RaiseSystemLockOrSleep(SessionLockEventKind kind)
    {
        EventHandler<SessionLockDetectedEventArgs>? handler = SystemLockOrSleepDetected;
        if (handler is null)
        {
            return;
        }

        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                handler.Invoke(this, new SessionLockDetectedEventArgs(kind));
            }
            catch
            {
                // Isolate listener exceptions from the Win32 message pump.
            }
        });
    }

    private void RaiseGlobalLockHotkey()
    {
        EventHandler? handler = GlobalLockHotkeyPressed;
        if (handler is null)
        {
            return;
        }

        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                handler.Invoke(this, EventArgs.Empty);
            }
            catch
            {
                // Isolate listener exceptions from the Win32 message pump.
            }
        });
    }

    private void RaisePopupEscapePressed()
    {
        EventHandler? handler = PopupEscapePressed;
        if (handler is null)
        {
            return;
        }

        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                handler.Invoke(this, EventArgs.Empty);
            }
            catch
            {
                // Isolate listener exceptions from the Win32 message pump.
            }
        });
    }

    private static bool TryParseModifier(string token, out uint modifierFlag)
    {
        modifierFlag = token.ToUpperInvariant() switch
        {
            "CTRL" or "CONTROL" => ModControl,
            "ALT" => ModAlt,
            "SHIFT" => ModShift,
            "WIN" or "WINDOWS" or "META" or "SUPER" => ModWin,
            _ => 0
        };

        return modifierFlag != 0;
    }

    private static bool TryParseVirtualKey(string token, out uint virtualKey)
    {
        virtualKey = 0;

        if (token.Length == 1)
        {
            char ch = char.ToUpperInvariant(token[0]);
            if (ch is >= 'A' and <= 'Z')
            {
                virtualKey = ch;
                return true;
            }

            if (ch is >= '0' and <= '9')
            {
                virtualKey = ch;
                return true;
            }

            return false;
        }

        string upper = token.ToUpperInvariant();
        if (upper.Length is >= 2 and <= 3 &&
            upper[0] == 'F' &&
            int.TryParse(upper.AsSpan(1), out int fn) &&
            fn is >= 1 and <= 24)
        {
            virtualKey = (uint)(0x70 + (fn - 1)); // VK_F1..VK_F24
            return true;
        }

        virtualKey = upper switch
        {
            "SPACE" => 0x20,
            "ENTER" or "RETURN" => 0x0D,
            "TAB" => 0x09,
            "ESC" or "ESCAPE" => 0x1B,
            "BACKSPACE" or "BACK" => 0x08,
            "DELETE" or "DEL" => 0x2E,
            "INSERT" or "INS" => 0x2D,
            "HOME" => 0x24,
            "END" => 0x23,
            "PAGEUP" or "PGUP" => 0x21,
            "PAGEDOWN" or "PGDN" => 0x22,
            "LEFT" => 0x25,
            "UP" => 0x26,
            "RIGHT" => 0x27,
            "DOWN" => 0x28,
            "PAUSE" => 0x13,
            _ => 0
        };

        return virtualKey != 0;
    }

    private delegate nint WndProcDelegate(nint hwnd, uint msg, nuint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassExW
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Msg
    {
        public nint hwnd;
        public uint message;
        public nuint wParam;
        public nint lParam;
        public uint time;
        public int ptX;
        public int ptY;
        public uint lPrivate;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WndClassExW lpwcx);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterClassW(string lpClassName, nint hInstance);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        nint hWndParent,
        nint hMenu,
        nint hInstance,
        nint lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint hWnd);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int GetMessageW(out Win32Msg lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref Win32Msg lpMsg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DispatchMessageW(ref Win32Msg lpMsg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DefWindowProcW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint hWnd, int id);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSRegisterSessionNotification(nint hWnd, uint dwFlags);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSUnRegisterSessionNotification(nint hWnd);
}
