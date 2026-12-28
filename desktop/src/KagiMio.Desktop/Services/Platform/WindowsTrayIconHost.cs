using System.Runtime.InteropServices;

namespace KagiMio.Desktop.Services.Platform;

/// <summary>
/// Lightweight Win32 Shell_NotifyIconW host that supports custom themed Avalonia context menus
/// instead of Windows' plain gray TrackPopupMenu. Handles left-click restore, right-click menu
/// positioning, and Explorer restarts (TaskbarCreated).
/// </summary>
public sealed class WindowsTrayIconHost : IDisposable
{
    private const int WmUser = 0x0400;
    private const int WmTrayCallback = WmUser + 0x521;
    private const int WmClose = 0x0010;
    private const int WmDestroy = 0x0002;
    private const int WmLButtonUp = 0x0202;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;

    private const uint NimAdd = 0x00000000;
    private const uint NimDelete = 0x00000002;
    private const uint NimSetVersion = 0x00000004;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NotifyIconVersion4 = 4;

    private const int NinSelect = WmUser + 0;
    private const int NinKeySelect = WmUser + 1;

    private const uint IconSmall = 1;
    private const int SmCxSmIcon = 49;
    private const int SmCySmIcon = 50;
    private const uint ImageIcon = 1;
    private const uint LrDefaultSize = 0x0040;

    private readonly string _tooltip;
    private readonly Action _onOpen;
    private readonly Action<int, int> _onContextMenu;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly string _windowClassName;

    private Thread? _thread;
    private nint _hwnd;
    private nint _hIcon;
    private uint _taskbarCreatedMsg;
    private WndProcDelegate? _wndProcRef;
    private bool _iconAdded;
    private bool _started;
    private bool _disposed;
    private long _lastMenuTick;

    public WindowsTrayIconHost(string tooltip, Action onOpen, Action<int, int> onContextMenu)
    {
        _tooltip = string.IsNullOrWhiteSpace(tooltip) ? "KagiMio" : tooltip;
        _onOpen = onOpen;
        _onContextMenu = onContextMenu;
        _windowClassName = $"KagiMioTrayHost_{Guid.NewGuid():N}";
    }

    public bool Start()
    {
        if (!OperatingSystem.IsWindows() || _started || _disposed)
        {
            return false;
        }

        _started = true;
        _thread = new Thread(MessageLoop)
        {
            IsBackground = true,
            Name = "KagiMio.TrayHost"
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(2));
        return _iconAdded;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        nint hwnd = Interlocked.Exchange(ref _hwnd, 0);
        if (hwnd != 0)
        {
            PostMessageW(hwnd, WmClose, 0, 0);
        }

        _thread?.Join(TimeSpan.FromSeconds(1));
        _thread = null;
        _ready.Dispose();
    }

    private void MessageLoop()
    {
        try
        {
            _wndProcRef = WndProc;
            _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");

            nint hModule = GetModuleHandleW(null);
            var wc = new WndClassExW
            {
                cbSize = (uint)Marshal.SizeOf<WndClassExW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcRef),
                hInstance = hModule,
                lpszClassName = _windowClassName
            };

            if (RegisterClassExW(ref wc) == 0)
            {
                return;
            }

            _hwnd = CreateWindowExW(
                0,
                _windowClassName,
                "KagiMioTrayHost",
                0,
                0, 0, 0, 0,
                0, 0, hModule, 0);

            if (_hwnd == 0)
            {
                UnregisterClassW(_windowClassName, hModule);
                return;
            }

            _hIcon = LoadAppSmallIcon();
            _iconAdded = AddNotifyIcon();
            _ready.Set();

            while (GetMessageW(out Msg msg, 0, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        catch
        {
            // Keep app functional even if Explorer tray APIs are temporarily unavailable.
        }
        finally
        {
            RemoveNotifyIcon();
            if (_hIcon != 0)
            {
                DestroyIcon(_hIcon);
                _hIcon = 0;
            }

            UnregisterClassW(_windowClassName, GetModuleHandleW(null));
            _ready.Set();
        }
    }

    private nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WmTrayCallback)
        {
            int eventCode = unchecked((int)((long)lParam & 0xFFFF));
            if (eventCode is WmLButtonUp or WmLButtonDblClk or NinSelect or NinKeySelect)
            {
                _onOpen();
                return 0;
            }

            if (eventCode is WmRButtonUp or WmContextMenu)
            {
                long now = Environment.TickCount64;
                if (now - _lastMenuTick > 120)
                {
                    _lastMenuTick = now;
                    GetCursorPos(out Point pt);
                    _onContextMenu(pt.X, pt.Y);
                }

                return 0;
            }
        }
        else if (_taskbarCreatedMsg != 0 && msg == _taskbarCreatedMsg)
        {
            _iconAdded = AddNotifyIcon();
            return 0;
        }
        else if (msg == WmClose)
        {
            DestroyWindow(hwnd);
            return 0;
        }
        else if (msg == WmDestroy)
        {
            PostQuitMessage(0);
            return 0;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private bool AddNotifyIcon()
    {
        if (_hwnd == 0)
        {
            return false;
        }

        var data = new NotifyIconDataW
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconDataW>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = WmTrayCallback,
            hIcon = _hIcon,
            szTip = _tooltip.Length > 127 ? _tooltip[..127] : _tooltip
        };

        bool ok = Shell_NotifyIconW(NimAdd, ref data);
        if (ok)
        {
            data.uTimeoutOrVersion = NotifyIconVersion4;
            Shell_NotifyIconW(NimSetVersion, ref data);
        }

        return ok;
    }

    private void RemoveNotifyIcon()
    {
        if (!_iconAdded || _hwnd == 0)
        {
            return;
        }

        var data = new NotifyIconDataW
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconDataW>(),
            hWnd = _hwnd,
            uID = 1
        };
        Shell_NotifyIconW(NimDelete, ref data);
        _iconAdded = false;
    }

    private static nint LoadAppSmallIcon()
    {
        string? exePath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            nint[] small = new nint[1];
            uint count = ExtractIconExW(exePath, 0, null, small, 1);
            if (count > 0 && small[0] != 0)
            {
                return small[0];
            }
        }

        // Fallback to KagiMio.ico beside executable if present.
        string icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "kagimio.ico");
        if (File.Exists(icoPath))
        {
            int cx = GetSystemMetrics(SmCxSmIcon);
            int cy = GetSystemMetrics(SmCySmIcon);
            nint loaded = LoadImageW(0, icoPath, ImageIcon, cx, cy, LrDefaultSize | 0x0010);
            if (loaded != 0)
            {
                return loaded;
            }
        }

        _ = IconSmall;
        return 0;
    }

    private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);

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
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint hwnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public Point pt;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconDataW
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WndClassExW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClassW(string lpClassName, nint hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProcW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out Msg lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point lpPoint);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint hIcon);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadImageW(nint hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? lpModuleName);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NotifyIconDataW lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string lpszFile, int nIconIndex, nint[]? phiconLarge, nint[]? phiconSmall, uint nIcons);
}
