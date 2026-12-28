using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace KagiMio.Desktop.Services.Autofill;

internal enum WinClassCategory
{
    Unknown,
    Edit,
    ChromeWidgetWin,
    ChromeRenderWidgetHost,
    IntermediateD3D,
    Static,
    Button,
    Other
}

internal enum UiaNodeRole
{
    Unknown,
    Root,
    Button,
    Edit,
    Custom,
    Group,
    Document,
    Window,
    Pane,
    Other
}

internal enum MsaaRoleCategory
{
    Unknown,
    Text,
    Grouping,
    Client,
    Document,
    Window,
    Pane,
    PushButton,
    Other
}

internal enum FocusHwndRelation
{
    Unknown,
    None,
    EqualsRoot,
    EqualsActive,
    ChildOfRoot,
    SamePidOther,
    ForeignPid
}

internal sealed class NativeTopologyEvidence
{
    public bool Evaluated { get; set; }
    public bool ActiveEqualsRoot { get; set; }
    public bool ActiveRootMatches { get; set; }
    public bool IsWin32Child { get; set; }
    public bool ActiveHasWsChild { get; set; }
    public bool ActiveHasWsPopup { get; set; }
    public bool ActiveHasOwner { get; set; }
    public bool GaParentMatchesRoot { get; set; }
    public bool GaRootOwnerMatchesRoot { get; set; }

    public bool GuiThreadInfoOk { get; set; }
    public FocusHwndRelation FocusRelation { get; set; }
    public WinClassCategory FocusClass { get; set; }
    public bool FocusSingleLinePasswordEdit { get; set; }
    public bool FocusReparentedSingleLinePasswordEdit { get; set; }
    public bool FocusEnumeratedAsChildOfRoot { get; set; }
    public bool FocusVisible { get; set; }
    public bool FocusEnabled { get; set; }
    public bool FocusReadOnly { get; set; }

    public bool HasCaret { get; set; }
    public bool CaretBlinking { get; set; }
    public bool CaretMatchesFocusHwnd { get; set; }
    public bool CaretRectNonEmpty { get; set; }

    public bool ChildEnumOk { get; set; }
    public int VisibleChildHwnds { get; set; }
    public int SamePidChildHwnds { get; set; }
    public int SamePublisherForeignPidHwnds { get; set; }
    public int OtherPidChildHwnds { get; set; }
    public int VisibleEditChildHwnds { get; set; }
    public int VisiblePasswordEditChildHwnds { get; set; }
    public int ChromeRenderChildHwnds { get; set; }
    public int CustomChildHwnds { get; set; }
    public bool ChildEnumTruncated { get; set; }
}

internal sealed class DeepUiaEvidence
{
    public bool Evaluated { get; set; }
    public int DocumentCount { get; set; }
    public int ControlViewEditCount { get; set; }
    public int ControlViewPasswordCount { get; set; }
    public int RawViewEditCount { get; set; }
    public int RawViewPasswordCount { get; set; }
    public int ForeignPidCount { get; set; }
    public int SamePublisherForeignPidCount { get; set; }
    public int OtherForeignPidCount { get; set; }

    public int FocusedCount { get; set; }
    public bool RootAlsoFocused { get; set; }
    public int NonRootFocusedCount { get; set; }
    public UiaNodeRole FocusedRole { get; set; }
    public bool FocusedVisible { get; set; }
    public bool FocusedEnabled { get; set; }
    public bool FocusedFocusable { get; set; }
    public bool? FocusedUiaIsPassword { get; set; }
    public bool HasFocusConflict { get; set; }
    public bool TreeQueryTruncated { get; set; }
}

internal sealed class CaretAndMsaaEvidence
{
    public bool? FocusedTextPattern2Available { get; set; }
    public bool? FocusedTextCaretActive { get; set; }
    public bool? DocumentTextPattern2Available { get; set; }
    public bool? DocumentTextCaretActive { get; set; }

    public bool MsaaCaretChecked { get; set; }
    public bool MsaaCaretPresent { get; set; }
    public bool? MsaaCaretVisible { get; set; }

    public bool MsaaClientChecked { get; set; }
    public bool MsaaFocusPresent { get; set; }
    public MsaaRoleCategory MsaaFocusRole { get; set; }
    public bool? MsaaFocusProtected { get; set; }
    public bool? MsaaFocusFocused { get; set; }
    public bool? MsaaFocusReadOnly { get; set; }
}

internal sealed class StandardUiaLoginSnapshot
{
    public bool Evaluated { get; set; }
    public bool HasFocusConflict { get; set; }
    public bool TreeQueryTruncated { get; set; }
    public bool HasFocusedEdit { get; set; }
    public bool FocusedEnabled { get; set; }
    public bool FocusedOffscreen { get; set; }
    public bool FocusedFocusable { get; set; }
    public bool FocusedReadOnly { get; set; }
    public bool FocusedIsPassword { get; set; }
    public int VisiblePasswordEditCount { get; set; }
    public int VisibleOrdinaryEditCount { get; set; }
    public nint FocusHwnd { get; set; }
    public ScreenRect AnchorRect { get; set; }
    public string ControlRuntimeSignature { get; set; } = string.Empty;
}

internal sealed record ForegroundWindowSnapshot(
    int ProcessId,
    string ProcessName,
    string ImagePath,
    string FileVersion,
    string? AuthenticodePublisher,
    string? ProductName,
    string? OriginalFilename,
    nint ActiveHwnd,
    nint RootHwnd,
    uint RootThreadId,
    string WindowTitleInMemoryOnly);

/// <summary>
/// Lightweight Win32 + COM UIA3 + MSAA + Authenticode + DWM native bridge.
/// Never loads WPF's System.Windows.Automation and never logs titles, control names, or coordinates.
/// </summary>
internal static class WindowsNativeBridge
{
    internal const int TreeScopeSubtree = 7;

    internal const int PropBoundingRectangle = 30001;
    internal const int PropProcessId = 30002;
    internal const int PropControlType = 30003;
    internal const int PropHasKeyboardFocus = 30008;
    internal const int PropIsKeyboardFocusable = 30009;
    internal const int PropIsEnabled = 30010;
    internal const int PropIsControlElement = 30016;
    internal const int PropIsPassword = 30019;
    internal const int PropNativeWindowHandle = 30020;
    internal const int PropIsOffscreen = 30022;
    internal const int PropIsValuePatternAvailable = 30043;
    internal const int PropValueIsReadOnly = 30046;
    internal const int PropIsLegacyAvailable = 30090;
    internal const int PropLegacyState = 30096;
    internal const int PropIsTextPattern2Available = 30119;

    internal const int ControlTypeButton = 50000;
    internal const int ControlTypeEdit = 50004;
    internal const int ControlTypeCustom = 50025;
    internal const int ControlTypeGroup = 50026;
    internal const int ControlTypeDocument = 50030;
    internal const int ControlTypeWindow = 50032;
    internal const int ControlTypePane = 50033;

    internal const int PatternValue = 10002;
    internal const int PatternTextPattern2 = 10024;

    private const uint StateReadOnly = 0x00000040u;
    private const uint StateInvisible = 0x00008000u;
    private const uint StateOffscreen = 0x00010000u;
    private const uint StateFocused = 0x00000004u;
    private const uint StateProtected = 0x20000000u;

    private const uint GaParent = 1;
    private const uint GaRoot = 2;
    private const uint GaRootOwner = 3;
    private const uint GwOwner = 4;
    private const int GwlStyle = -16;
    private const uint WsChild = 0x40000000u;
    private const uint WsPopup = 0x80000000u;
    private const uint EsMultiline = 0x0004u;
    private const uint EsPassword = 0x0020u;
    private const uint EsReadOnly = 0x0800u;
    private const uint GuiCaretBlinking = 0x00000001u;

    private const uint ObjIdCaret = 0xFFFFFFF8u;
    private const uint ObjIdClient = 0xFFFFFFFCu;

    private const uint WmSetText = 0x000Cu;
    private const uint SmtoAbortIfHung = 0x0002u;

    private const uint ProcessQueryLimitedInformation = 0x1000u;
    private const uint Synchronize = 0x00100000u;

    private const int DwmwaCloaked = 14;
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaUseImmersiveDarkMode = 20;

    private const uint MonitorDefaultToNearest = 2;
    private const uint ClsctxInprocServer = 1;

    private const int MaxChildEnum = 64;
    private const int MaxFindAll = 2048;

    private static readonly Guid ClsidCuiAutomation8 = new("E22AD333-B25F-460C-83D0-0581107395C9");
    private static readonly Guid ClsidCuiAutomation = new("FF48DBA4-60EF-4201-AA87-54103EEF594E");
    private static readonly Guid IidIuiAutomation = new("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE");
    private static readonly Guid IidIAccessible = new("618736E0-3C3D-11CF-810C-00AA00389B71");

    private static readonly nint HkeyCurrentUser = unchecked((nint)0x80000001);
    private const uint RrfRtRegDword = 0x00000010u;

    private static readonly object MetadataCacheLock = new();
    private static readonly Dictionary<string, CachedBinaryMetadata> BinaryMetadataCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly object SamePublisherCacheLock = new();
    private static readonly Dictionary<(int Pid, string Publisher), CachedSamePublisherEntry> SamePublisherPidCache =
        new();
    private const long SamePublisherCacheTtlMs = 5_000;
    private const int SamePublisherCacheMaxEntries = 128;

    private readonly record struct CachedSamePublisherEntry(bool Matched, long ExpiresTickMs);

    private sealed record CachedBinaryMetadata(
        string FileVersion,
        string? Publisher,
        string? ProductName,
        string? OriginalFilename,
        long LastWriteUtcTicks);

    // Narrow COM UIA3 interface subset retaining exact vtable order from UIAutomationClient.h.
    // Never exposes GetFocusedElement, Name, AutomationId, HelpText, or Value.CurrentValue.
    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUiaClient
    {
        [return: MarshalAs(UnmanagedType.Bool)]
        bool CompareElements(IUiaElement first, IUiaElement second);
        void Reserved1();
        void Reserved2();
        IUiaElement? ElementFromHandle(nint handle);
        void Reserved4();
        void Reserved5();
        void Reserved6();
        void Reserved7();
        void Reserved8();
        void Reserved9();
        void Reserved10();
        void Reserved11();
        void Reserved12();
        IUiaTreeWalker RawViewWalker();
        IUiaCondition RawViewCondition();
        IUiaCondition ControlViewCondition();
        void Reserved16();
        IUiaCacheRequest CreateCacheRequest();
        IUiaCondition CreateTrueCondition();
        void Reserved19();
        IUiaCondition CreatePropertyCondition(int property, [MarshalAs(UnmanagedType.Struct)] object expected);
        void Reserved21();
        IUiaCondition CreateAndCondition(IUiaCondition left, IUiaCondition right);
        void Reserved23();
        void Reserved24();
        IUiaCondition CreateOrCondition(IUiaCondition left, IUiaCondition right);
    }

    [ComImport, Guid("4042C624-389C-4AFC-A630-9DF854A541FC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUiaTreeWalker
    {
        IUiaElement? GetParentElement(IUiaElement child);
        IUiaElement? GetFirstChildElement(IUiaElement parent);
        void Reserved2();
        IUiaElement? GetNextSiblingElement(IUiaElement element);
    }

    [ComImport, Guid("352FFBA8-0973-437C-A61F-F64CAFD81DF9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUiaCondition
    {
    }

    [ComImport, Guid("B32A92B5-BC25-4078-9C08-D7EE95C48E03"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUiaCacheRequest
    {
        void AddProperty(int property);
        void Reserved1();
        void Reserved2();
        void Reserved3();
        void Reserved4();
        void Reserved5();
        void SetTreeFilter(IUiaCondition filter);
    }

    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUiaElement
    {
        [PreserveSig]
        int SetFocus();
        [return: MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_I4)]
        int[]? GetRuntimeId();
        IUiaElement? FindFirst(int scope, IUiaCondition filter);
        void Reserved3();
        void Reserved4();
        IUiaElementArray? FindAllBuildCache(int scope, IUiaCondition filter, IUiaCacheRequest cache);
        void Reserved6();
        void Reserved7();
        [return: MarshalAs(UnmanagedType.Struct)]
        object? GetCurrentPropertyValueEx(int property, [MarshalAs(UnmanagedType.Bool)] bool ignoreDefaults);
        void Reserved9();
        [return: MarshalAs(UnmanagedType.Struct)]
        object? GetCachedPropertyValueEx(int property, [MarshalAs(UnmanagedType.Bool)] bool ignoreDefaults);
        void Reserved11();
        void Reserved12();
        [PreserveSig]
        int GetCurrentPattern(int patternId, [MarshalAs(UnmanagedType.IUnknown)] out object? pattern);
    }

    [ComImport, Guid("14314595-B4BC-4055-95F2-58F2E42C9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUiaElementArray
    {
        int Length();
        IUiaElement GetElement(int index);
    }

    [ComImport, Guid("A94CD8B1-0844-4CD6-9D2D-640537AB39E9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUiaValuePattern
    {
        [PreserveSig]
        int SetValue(nint bstrValue);
        void Reserved1(); // get_CurrentValue - never call
        [PreserveSig]
        int get_CurrentIsReadOnly([MarshalAs(UnmanagedType.Bool)] out bool isReadOnly);
        void Reserved3();
        void Reserved4();
    }

    [ComImport, Guid("506A921A-FCC9-409F-B23B-37EB74106872"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IUiaTextPattern2
    {
        void Reserved0();
        void Reserved1();
        void Reserved2();
        void Reserved3();
        void Reserved4();
        void Reserved5();
        void Reserved6();
        [PreserveSig]
        int GetCaretRange(out int isActive, out nint textRange);
    }

    [ComImport, Guid("618736E0-3C3D-11CF-810C-00AA00389B71"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMsaaAccessible
    {
        void Disp0();
        void Disp1();
        void Disp2();
        void Disp3();
        void Reserved0();
        void Reserved1();
        [PreserveSig]
        int get_accChild(
            [MarshalAs(UnmanagedType.Struct)] object varChild,
            [MarshalAs(UnmanagedType.IUnknown)] out object? child);
        void Reserved3(); // get_accName - never call
        void Reserved4(); // get_accValue - never call
        void Reserved5(); // get_accDescription - never call
        [PreserveSig]
        int get_accRole(
            [MarshalAs(UnmanagedType.Struct)] object varChild,
            [MarshalAs(UnmanagedType.Struct)] out object? role);
        [PreserveSig]
        int get_accState(
            [MarshalAs(UnmanagedType.Struct)] object varChild,
            [MarshalAs(UnmanagedType.Struct)] out object? state);
        void Reserved8();
        void Reserved9();
        void Reserved10();
        [PreserveSig]
        int get_accFocus([MarshalAs(UnmanagedType.Struct)] out object? child);
    }

    internal static IUiaClient? CreateUiaClient()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        Guid clsid8 = ClsidCuiAutomation8;
        Guid iid = IidIuiAutomation;
        int hr = CoCreateInstance(ref clsid8, 0, ClsctxInprocServer, ref iid, out object? obj);
        if (hr == 0 && obj is IUiaClient client8)
        {
            return client8;
        }

        Guid clsid = ClsidCuiAutomation;
        hr = CoCreateInstance(ref clsid, 0, ClsctxInprocServer, ref iid, out obj);
        if (hr == 0 && obj is IUiaClient client)
        {
            return client;
        }

        return null;
    }

    internal static void ReleaseComObjectSafe(object? comObj)
    {
        if (!OperatingSystem.IsWindows() || comObj is null)
        {
            return;
        }

        try
        {
            if (Marshal.IsComObject(comObj))
            {
                Marshal.ReleaseComObject(comObj);
            }
        }
        catch
        {
            // Ignore COM teardown races.
        }
    }

    internal static bool TryGetForegroundHwndPair(int ownPid, out nint active, out nint root)
    {
        active = 0;
        root = 0;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            nint fg = GetForegroundWindow();
            if (fg == 0)
            {
                return false;
            }

            _ = GetWindowThreadProcessId(fg, out int activePid);
            if (activePid <= 0 || activePid == ownPid)
            {
                return false;
            }

            nint gaRoot = GetAncestor(fg, GaRoot);
            nint resolvedRoot = gaRoot != 0 ? gaRoot : fg;
            _ = GetWindowThreadProcessId(resolvedRoot, out int rootPid);
            if (rootPid <= 0 || rootPid == ownPid)
            {
                return false;
            }

            active = fg;
            root = resolvedRoot;
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static ForegroundWindowSnapshot? TryGetForegroundWindowSnapshot(int ownPid)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            nint active = GetForegroundWindow();
            if (active == 0)
            {
                return null;
            }

            _ = GetWindowThreadProcessId(active, out int activePid);
            if (activePid <= 0 || activePid == ownPid)
            {
                return null;
            }

            nint gaRoot = GetAncestor(active, GaRoot);
            nint root = gaRoot != 0 ? gaRoot : active;

            uint rootThread = GetWindowThreadProcessId(root, out int rootPid);
            if (rootThread == 0 || rootPid <= 0 || rootPid == ownPid)
            {
                return null;
            }

            if (!IsVisibleTopLevelWindow(root, rootPid))
            {
                return null;
            }

            if (!TryQueryProcessImagePath(rootPid, out string imagePath))
            {
                return null;
            }

            string processName = Path.GetFileName(imagePath);
            if (string.IsNullOrWhiteSpace(processName))
            {
                return null;
            }

            CachedBinaryMetadata meta = GetCachedBinaryMetadata(imagePath);

            // Allow same-publisher cross-PID reparented focus (e.g. QQ 9.9.37.54395 Win32 Edit(ES_PASSWORD)
            // hosted by a same-publisher Tencent process while GA_ROOT(active) == root).
            if (rootPid != activePid)
            {
                if (gaRoot == 0 || gaRoot != root || string.IsNullOrWhiteSpace(meta.Publisher))
                {
                    return null;
                }

                if (!TryQueryProcessImagePath(activePid, out string activeImagePath))
                {
                    return null;
                }

                CachedBinaryMetadata activeMeta = GetCachedBinaryMetadata(activeImagePath);
                if (string.IsNullOrWhiteSpace(activeMeta.Publisher) ||
                    !string.Equals(activeMeta.Publisher, meta.Publisher, StringComparison.Ordinal))
                {
                    return null;
                }
            }

            string titleInMemory = ReadWindowTitleInMemoryOnly(root);

            return new ForegroundWindowSnapshot(
                ProcessId: rootPid,
                ProcessName: processName,
                ImagePath: imagePath,
                FileVersion: meta.FileVersion,
                AuthenticodePublisher: meta.Publisher,
                ProductName: meta.ProductName,
                OriginalFilename: meta.OriginalFilename,
                ActiveHwnd: active,
                RootHwnd: root,
                RootThreadId: rootThread,
                WindowTitleInMemoryOnly: titleInMemory);
        }
        catch
        {
            return null;
        }
    }

    internal static bool IsForegroundRootStable(nint expectedRoot, int expectedPid, string? expectedProcessName = null)
    {
        if (!OperatingSystem.IsWindows() || expectedRoot == 0 || expectedPid <= 0)
        {
            return false;
        }

        try
        {
            nint active = GetForegroundWindow();
            if (active == 0)
            {
                return false;
            }

            nint root = GetAncestor(active, GaRoot);
            if (root == 0)
            {
                root = active;
            }

            if (root != expectedRoot)
            {
                return false;
            }

            if (!IsVisibleTopLevelWindow(root, expectedPid))
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(expectedProcessName))
            {
                if (!TryQueryProcessImagePath(expectedPid, out string imagePath))
                {
                    return false;
                }

                string actualName = Path.GetFileName(imagePath);
                if (!string.Equals(actualName, expectedProcessName, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsVisibleTopLevelWindow(nint rootHwnd, int expectedPid)
    {
        if (!OperatingSystem.IsWindows() || rootHwnd == 0 || expectedPid <= 0)
        {
            return false;
        }

        if (!IsWindow(rootHwnd) || !IsWindowVisible(rootHwnd) || IsIconic(rootHwnd))
        {
            return false;
        }

        if (GetWindowThreadProcessId(rootHwnd, out int pid) == 0 || pid != expectedPid)
        {
            return false;
        }

        if (DwmGetWindowAttribute(rootHwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return false;
        }

        return true;
    }

    internal static bool DetectDarkThemeHint(nint rootHwnd)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            if (rootHwnd != 0)
            {
                if (DwmGetWindowAttribute(rootHwnd, DwmwaUseImmersiveDarkMode, out int darkAttr, sizeof(int)) == 0 &&
                    darkAttr != 0)
                {
                    return true;
                }

                if (DwmGetWindowAttribute(rootHwnd, DwmwaUseImmersiveDarkModeBefore20H1, out int darkLegacy, sizeof(int)) == 0 &&
                    darkLegacy != 0)
                {
                    return true;
                }
            }

            uint size = sizeof(uint);
            int status = RegGetValueW(
                HkeyCurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme",
                RrfRtRegDword,
                out _,
                out uint appsUseLightTheme,
                ref size);

            if (status == 0)
            {
                return appsUseLightTheme == 0;
            }
        }
        catch
        {
            // Fall back to light hint on error.
        }

        return false;
    }

    internal static ScreenRect GetMonitorWorkAreaForRect(ScreenRect anchorRect)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new ScreenRect(0, 0, 1920, 1040);
        }

        try
        {
            var nativeRect = new WinRect
            {
                Left = anchorRect.Left,
                Top = anchorRect.Top,
                Right = anchorRect.Right,
                Bottom = anchorRect.Bottom
            };

            nint monitor = MonitorFromRect(ref nativeRect, MonitorDefaultToNearest);
            if (monitor != 0)
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfoW(monitor, ref info))
                {
                    ScreenRect work = ScreenRect.FromLtrb(
                        info.Work.Left,
                        info.Work.Top,
                        info.Work.Right,
                        info.Work.Bottom);
                    if (work.IsValid)
                    {
                        return work;
                    }
                }
            }
        }
        catch
        {
            // Fallback below.
        }

        return new ScreenRect(0, 0, 1920, 1040);
    }

    internal static ScreenRect ReadWindowRect(nint hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0 || !IsWindow(hwnd) || !IsWindowVisible(hwnd))
        {
            return default;
        }

        return GetWindowRect(hwnd, out WinRect wr)
            ? ScreenRect.FromLtrb(wr.Left, wr.Top, wr.Right, wr.Bottom)
            : default;
    }

    internal static Func<int, bool> CreateSamePublisherChecker(int ownerPid, string? expectedPublisher)
    {
        if (string.IsNullOrWhiteSpace(expectedPublisher))
        {
            return pid => pid == ownerPid && ownerPid > 0;
        }

        return pid =>
        {
            if (pid <= 0)
            {
                return false;
            }

            if (pid == ownerPid)
            {
                return true;
            }

            long nowTicks = Environment.TickCount64;
            var key = (pid, expectedPublisher);
            lock (SamePublisherCacheLock)
            {
                if (SamePublisherPidCache.TryGetValue(key, out CachedSamePublisherEntry entry) &&
                    nowTicks < entry.ExpiresTickMs)
                {
                    return entry.Matched;
                }
            }

            bool matched = false;
            try
            {
                if (TryQueryProcessImagePath(pid, out string path) && IsFixedDrivePath(path))
                {
                    CachedBinaryMetadata meta = GetCachedBinaryMetadata(path);
                    matched = !string.IsNullOrWhiteSpace(meta.Publisher) &&
                              string.Equals(meta.Publisher, expectedPublisher, StringComparison.Ordinal);
                }
            }
            catch
            {
                matched = false;
            }

            lock (SamePublisherCacheLock)
            {
                if (SamePublisherPidCache.Count >= SamePublisherCacheMaxEntries)
                {
                    SamePublisherPidCache.Clear();
                }

                SamePublisherPidCache[key] = new CachedSamePublisherEntry(matched, nowTicks + SamePublisherCacheTtlMs);
            }

            return matched;
        };
    }

    internal static NativeTopologyEvidence ReadNativeTopology(
        int ownerPid,
        nint root,
        nint active,
        uint thread,
        Func<int, bool> isSamePublisher,
        out nint nativeFocusHwnd,
        out ScreenRect focusAnchorRect)
    {
        nativeFocusHwnd = 0;
        focusAnchorRect = default;
        var ev = new NativeTopologyEvidence();

        if (!OperatingSystem.IsWindows() || ownerPid <= 0 || root == 0 || active == 0)
        {
            return ev;
        }

        try
        {
            uint rootThread = GetWindowThreadProcessId(root, out int rootPid);
            if (rootThread == 0 || rootPid != ownerPid)
            {
                return ev;
            }

            if (thread == 0)
            {
                thread = rootThread;
            }

            if (thread != rootThread)
            {
                return ev;
            }

            ev.Evaluated = true;
            ev.ActiveEqualsRoot = active == root;
            nint activeGaRoot = GetAncestor(active, GaRoot);
            ev.ActiveRootMatches = ev.ActiveEqualsRoot || activeGaRoot == root;
            uint activeStyle = GetWindowLongW(active, GwlStyle);
            ev.ActiveHasWsChild = (activeStyle & WsChild) != 0;
            ev.ActiveHasWsPopup = (activeStyle & WsPopup) != 0;
            ev.ActiveHasOwner = GetWindow(active, GwOwner) != 0;
            ev.IsWin32Child = !ev.ActiveEqualsRoot && IsChild(root, active) && ev.ActiveHasWsChild;
            ev.GaParentMatchesRoot = !ev.ActiveEqualsRoot && GetAncestor(active, GaParent) == root;
            ev.GaRootOwnerMatchesRoot = GetAncestor(active, GaRootOwner) == root;

            uint activeThread = GetWindowThreadProcessId(active, out int activePid);
            bool activeTrusted = activePid == ownerPid || (activePid > 0 && isSamePublisher(activePid));
            uint guiThreadToQuery = 0;
            if (ev.ActiveRootMatches && activeTrusted && activeThread != 0)
            {
                if (activePid == ownerPid && activeThread == thread)
                {
                    guiThreadToQuery = thread;
                }
                else if (!ev.ActiveEqualsRoot)
                {
                    guiThreadToQuery = activeThread;
                }
            }

            if (guiThreadToQuery != 0)
            {
                var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
                bool gtiOk = GetGUIThreadInfo(guiThreadToQuery, ref info);
                if ((!gtiOk || info.Focus == 0) && guiThreadToQuery != thread)
                {
                    var rootInfo = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
                    if (GetGUIThreadInfo(thread, ref rootInfo) && (!gtiOk || rootInfo.Focus != 0))
                    {
                        info = rootInfo;
                        gtiOk = true;
                    }
                }

                if (gtiOk)
                {
                    ev.GuiThreadInfoOk = true;
                    nint focus = info.Focus;

                    ev.HasCaret = info.Caret != 0;
                    ev.CaretBlinking = (info.Flags & GuiCaretBlinking) != 0;
                    ev.CaretMatchesFocusHwnd = info.Caret != 0 && info.Caret == focus;
                    ev.CaretRectNonEmpty = info.Right > info.Left || info.Bottom > info.Top;

                    if (focus == 0)
                    {
                        ev.FocusRelation = FocusHwndRelation.None;
                    }
                    else
                    {
                        uint focusThread = GetWindowThreadProcessId(focus, out int focusPid);
                        if (focusThread == 0 || focusPid <= 0)
                        {
                            ev.FocusRelation = FocusHwndRelation.Unknown;
                        }
                        else if (focus == root)
                        {
                            ev.FocusRelation = FocusHwndRelation.EqualsRoot;
                        }
                        else if (focus == active)
                        {
                            ev.FocusRelation = FocusHwndRelation.EqualsActive;
                        }
                        else if (focusPid != ownerPid)
                        {
                            ev.FocusRelation = FocusHwndRelation.ForeignPid;
                        }
                        else if (IsChild(root, focus) || GetAncestor(focus, GaRoot) == root)
                        {
                            ev.FocusRelation = FocusHwndRelation.ChildOfRoot;
                        }
                        else
                        {
                            ev.FocusRelation = FocusHwndRelation.SamePidOther;
                        }

                        bool trustedFocus = focusPid == ownerPid || (focusPid > 0 && isSamePublisher(focusPid));
                        if (trustedFocus)
                        {
                            nativeFocusHwnd = focus;
                            ev.FocusClass = ReadClassCategory(focus);
                            ev.FocusVisible = IsWindowVisible(focus);
                            ev.FocusEnabled = IsWindowEnabled(focus) && IsWindowEnabled(root);
                            uint fStyle = GetWindowLongW(focus, GwlStyle);
                            ev.FocusReadOnly = ev.FocusClass == WinClassCategory.Edit && (fStyle & EsReadOnly) != 0;
                            ev.FocusSingleLinePasswordEdit =
                                ev.FocusClass == WinClassCategory.Edit &&
                                (fStyle & WsChild) != 0 &&
                                (fStyle & EsMultiline) == 0 &&
                                (fStyle & EsPassword) != 0;
                            ev.FocusReparentedSingleLinePasswordEdit =
                                ev.FocusClass == WinClassCategory.Edit &&
                                (fStyle & EsMultiline) == 0 &&
                                (fStyle & EsPassword) != 0 &&
                                !ev.ActiveEqualsRoot &&
                                ev.ActiveRootMatches &&
                                ev.GaParentMatchesRoot &&
                                !ev.ActiveHasWsChild &&
                                !ev.ActiveHasWsPopup &&
                                ev.FocusRelation == FocusHwndRelation.EqualsActive;

                            if (ev.FocusVisible &&
                                (ev.FocusReparentedSingleLinePasswordEdit || ev.FocusSingleLinePasswordEdit))
                            {
                                ScreenRect rect = ReadWindowRect(focus);
                                if (rect.IsValid)
                                {
                                    focusAnchorRect = rect;
                                }
                            }
                        }
                    }
                }
            }

            nint capturedFocus = nativeFocusHwnd;
            int seen = 0;
            ChildWindowCallback callback = (child, _) =>
            {
                if (seen >= MaxChildEnum)
                {
                    ev.ChildEnumTruncated = true;
                    return false;
                }

                seen++;
                if (GetWindowThreadProcessId(child, out int cpid) == 0 || cpid <= 0)
                {
                    return true;
                }

                bool vis = IsWindowVisible(child);
                if (vis)
                {
                    ev.VisibleChildHwnds++;
                }

                bool samePid = cpid == ownerPid;
                bool samePub = !samePid && isSamePublisher(cpid);
                if (samePid)
                {
                    ev.SamePidChildHwnds++;
                }
                else if (samePub)
                {
                    ev.SamePublisherForeignPidHwnds++;
                }
                else
                {
                    ev.OtherPidChildHwnds++;
                }

                if (samePid || samePub)
                {
                    if (capturedFocus != 0 && child == capturedFocus)
                    {
                        ev.FocusEnumeratedAsChildOfRoot = true;
                    }

                    WinClassCategory cls = ReadClassCategory(child);
                    if (cls == WinClassCategory.Edit && vis)
                    {
                        ev.VisibleEditChildHwnds++;
                        uint cStyle = GetWindowLongW(child, GwlStyle);
                        if ((cStyle & EsMultiline) == 0 && (cStyle & EsPassword) != 0)
                        {
                            ev.VisiblePasswordEditChildHwnds++;
                        }
                    }
                    else if (cls == WinClassCategory.ChromeRenderWidgetHost)
                    {
                        ev.ChromeRenderChildHwnds++;
                    }
                    else if (cls == WinClassCategory.Other)
                    {
                        ev.CustomChildHwnds++;
                    }
                }

                return true;
            };

            bool enumRes = EnumChildWindows(root, callback, 0);
            ev.ChildEnumOk = (enumRes || ev.ChildEnumTruncated) && IsWindow(root);
        }
        catch
        {
            // Never leak Win32 provider details.
        }

        return ev;
    }

    internal static DeepUiaEvidence ReadDeepUiaForQq(
        IUiaClient uia,
        int ownerPid,
        nint root,
        Func<int, bool> isSamePublisher,
        out CaretAndMsaaEvidence textCaretInfo,
        out ScreenRect focusedAnchorRect,
        out string controlSignature,
        bool nativeHasCaret = false)
    {
        textCaretInfo = new CaretAndMsaaEvidence();
        focusedAnchorRect = default;
        controlSignature = string.Empty;
        var ev = new DeepUiaEvidence();

        if (!OperatingSystem.IsWindows() || root == 0 || ownerPid <= 0)
        {
            return ev;
        }

        IUiaElement? rootNode = null;
        IUiaElementArray? rawNodes = null;
        try
        {
            rootNode = uia.ElementFromHandle(root);
            if (rootNode is null)
            {
                return ev;
            }

            if (!TryToInt(rootNode.GetCurrentPropertyValueEx(PropProcessId, true), out int rootPid) || rootPid != ownerPid)
            {
                return ev;
            }

            if (!TryToInt(rootNode.GetCurrentPropertyValueEx(PropNativeWindowHandle, true), out int rootHwndVal) ||
                rootHwndVal != unchecked((int)root))
            {
                return ev;
            }

            ev.Evaluated = true;

            IUiaCondition scope = uia.CreateOrCondition(
                uia.CreatePropertyCondition(PropControlType, ControlTypeEdit),
                uia.CreatePropertyCondition(PropControlType, ControlTypeDocument));
            scope = uia.CreateOrCondition(scope, uia.CreatePropertyCondition(PropIsPassword, true));
            scope = uia.CreateOrCondition(scope, uia.CreatePropertyCondition(PropHasKeyboardFocus, true));

            // Single RawView pass populates BOTH RawView counts and ControlView counts (via PropIsControlElement).
            IUiaCondition rawCond = uia.RawViewCondition();
            IUiaCacheRequest rawCache = BuildStandardCache(uia, rawCond);
            rawNodes = rootNode.FindAllBuildCache(
                TreeScopeSubtree,
                uia.CreateAndCondition(rawCond, scope),
                rawCache);

            int rawCount = rawNodes?.Length() ?? 0;
            if (rawCount > MaxFindAll)
            {
                ev.TreeQueryTruncated = true;
                rawCount = MaxFindAll;
            }

            var focusedNonRoot = new List<IUiaElement>(4);
            IUiaElement? focusedRoot = null;
            IUiaElement? docNode = null;

            for (int i = 0; i < rawCount; i++)
            {
                IUiaElement node = rawNodes!.GetElement(i);
                if (!TryToInt(node.GetCachedPropertyValueEx(PropProcessId, true), out int pid) || pid <= 0)
                {
                    continue;
                }

                if (pid != ownerPid && !isSamePublisher(pid))
                {
                    ev.ForeignPidCount++;
                    ev.OtherForeignPidCount++;
                    continue;
                }

                int? ct = node.GetCachedPropertyValueEx(PropControlType, true) as int?;
                bool? isPw = node.GetCachedPropertyValueEx(PropIsPassword, true) as bool?;
                bool? hasFocus = node.GetCachedPropertyValueEx(PropHasKeyboardFocus, true) as bool?;
                bool? offscreen = node.GetCachedPropertyValueEx(PropIsOffscreen, true) as bool?;
                bool isControlElement = node.GetCachedPropertyValueEx(PropIsControlElement, false) as bool? == true;

                if (isControlElement)
                {
                    if (ct == ControlTypeEdit)
                    {
                        ev.ControlViewEditCount++;
                    }

                    if (isPw == true)
                    {
                        ev.ControlViewPasswordCount++;
                    }

                    if (ct == ControlTypeDocument && offscreen == false)
                    {
                        ev.DocumentCount++;
                    }
                }

                if (ct == ControlTypeEdit)
                {
                    ev.RawViewEditCount++;
                }

                if (isPw == true)
                {
                    ev.RawViewPasswordCount++;
                }

                if (docNode is null && ct == ControlTypeDocument && offscreen == false)
                {
                    docNode = node;
                }

                if (hasFocus == true)
                {
                    if (uia.CompareElements(rootNode, node))
                    {
                        focusedRoot = node;
                    }
                    else
                    {
                        bool duplicate = false;
                        for (int j = 0; j < focusedNonRoot.Count; j++)
                        {
                            if (uia.CompareElements(focusedNonRoot[j], node))
                            {
                                duplicate = true;
                                break;
                            }
                        }

                        if (!duplicate && focusedNonRoot.Count < 16)
                        {
                            focusedNonRoot.Add(node);
                        }
                    }
                }
            }

            ev.RootAlsoFocused = focusedRoot is not null;
            ev.NonRootFocusedCount = focusedNonRoot.Count;

            IUiaElement? focusedTarget = null;
            bool targetIsRoot = false;
            if (focusedNonRoot.Count > 1)
            {
                ev.FocusedCount = focusedNonRoot.Count;
                ev.HasFocusConflict = true;
            }
            else if (focusedNonRoot.Count == 1)
            {
                ev.FocusedCount = 1;
                focusedTarget = focusedNonRoot[0];
            }
            else if (focusedRoot is not null)
            {
                ev.FocusedCount = 1;
                focusedTarget = focusedRoot;
                targetIsRoot = true;
            }

            if (focusedTarget is not null)
            {
                int? fCt = ReadCachedOrCurrentInt(focusedTarget, PropControlType);
                ev.FocusedRole = MapControlTypeRole(fCt, targetIsRoot);
                bool? fOff = ReadCachedOrCurrentBool(focusedTarget, PropIsOffscreen);
                bool? fEn = ReadCachedOrCurrentBool(focusedTarget, PropIsEnabled);
                bool? fFoc = ReadCachedOrCurrentBool(focusedTarget, PropIsKeyboardFocusable);
                ev.FocusedVisible = fOff == false;
                ev.FocusedEnabled = fEn == true;
                ev.FocusedFocusable = fFoc == true;
                ev.FocusedUiaIsPassword = ReadCachedOrCurrentBool(focusedTarget, PropIsPassword);

                if (!nativeHasCaret)
                {
                    TryReadTextPattern2Caret(focusedTarget, out bool? fAvail, out bool? fActive);
                    textCaretInfo.FocusedTextPattern2Available = fAvail;
                    textCaretInfo.FocusedTextCaretActive = fActive;
                }

                if (ev.NonRootFocusedCount == 1 &&
                    (ev.FocusedRole == UiaNodeRole.Edit || ev.FocusedRole == UiaNodeRole.Group) &&
                    ev.FocusedVisible)
                {
                    focusedAnchorRect = ReadBoundingRectCachedOrCurrent(focusedTarget);
                }

                int[]? runtimeId = null;
                try
                {
                    runtimeId = focusedTarget.GetRuntimeId();
                }
                catch
                {
                    // Ignore provider runtime-id failure.
                }

                controlSignature = ComputeRuntimeSignature(ownerPid, root, 0, fCt ?? 0, runtimeId);
            }

            // Skip expensive DocumentTextPattern2 query when native caret or focused TextPattern2 already proved caret activity.
            if (!nativeHasCaret && textCaretInfo.FocusedTextCaretActive != true && docNode is not null)
            {
                TryReadTextPattern2Caret(docNode, out bool? docAvail, out bool? docActive);
                textCaretInfo.DocumentTextPattern2Available = docAvail;
                textCaretInfo.DocumentTextCaretActive = docActive;
            }
        }
        catch
        {
            // Swallow COM/UIA provider errors.
        }
        finally
        {
            ReleaseComObjectSafe(rawNodes);
            ReleaseComObjectSafe(rootNode);
        }

        return ev;
    }

    internal static void ReadMsaa(nint root, nint active, nint nativeFocus, CaretAndMsaaEvidence target)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var candidates = new List<nint>(3);
        if (nativeFocus != 0)
        {
            candidates.Add(nativeFocus);
        }

        if (active != 0 && !candidates.Contains(active))
        {
            candidates.Add(active);
        }

        if (root != 0 && !candidates.Contains(root))
        {
            candidates.Add(root);
        }

        // 1) OBJID_CARET (-8)
        target.MsaaCaretChecked = true;
        foreach (nint candidate in candidates)
        {
            object? accObj = null;
            try
            {
                Guid iid = IidIAccessible;
                int hr = AccessibleObjectFromWindow(candidate, ObjIdCaret, ref iid, out accObj);
                if (hr == 0 && accObj is IMsaaAccessible acc)
                {
                    target.MsaaCaretPresent = true;
                    if (acc.get_accState(0, out object? stateObj) >= 0 && TryToUInt(stateObj, out uint st))
                    {
                        bool vis = (st & StateInvisible) == 0 && (st & StateOffscreen) == 0;
                        if (vis || !target.MsaaCaretVisible.HasValue)
                        {
                            target.MsaaCaretVisible = vis;
                        }

                        if (vis)
                        {
                            break;
                        }
                    }
                }
            }
            catch
            {
                // Ignore MSAA provider exceptions.
            }
            finally
            {
                ReleaseComObjectSafe(accObj);
            }
        }

        // 2) OBJID_CLIENT (-4) -> get_accFocus -> role & state ONLY (never accName/accValue/accDescription).
        target.MsaaClientChecked = true;
        foreach (nint candidate in candidates)
        {
            object? rootAccObj = null;
            try
            {
                Guid iid = IidIAccessible;
                int hr = AccessibleObjectFromWindow(candidate, ObjIdClient, ref iid, out rootAccObj);
                if (hr != 0 || rootAccObj is not IMsaaAccessible curAcc)
                {
                    continue;
                }

                object? ownedToRelease = null;
                try
                {
                    for (int hop = 0; hop < 8; hop++)
                    {
                        if (curAcc.get_accFocus(out object? focusVar) < 0 || focusVar is null)
                        {
                            break;
                        }

                        if (TryToInt(focusVar, out int childId))
                        {
                            target.MsaaFocusPresent = true;
                            if (curAcc.get_accRole(childId, out object? roleVar) >= 0)
                            {
                                target.MsaaFocusRole = TryToInt(roleVar, out int roleNum)
                                    ? MapMsaaRole(roleNum)
                                    : MsaaRoleCategory.Unknown;
                            }

                            if (curAcc.get_accState(childId, out object? stateVar) >= 0 &&
                                TryToUInt(stateVar, out uint st))
                            {
                                target.MsaaFocusProtected = (st & StateProtected) != 0;
                                target.MsaaFocusFocused = (st & StateFocused) != 0;
                                target.MsaaFocusReadOnly = (st & StateReadOnly) != 0;
                            }

                            break;
                        }

                        if (Marshal.IsComObject(focusVar))
                        {
                            if (focusVar is not IMsaaAccessible nextAcc)
                            {
                                ReleaseComObjectSafe(focusVar);
                                break;
                            }

                            ReleaseComObjectSafe(ownedToRelease);
                            ownedToRelease = focusVar;
                            curAcc = nextAcc;
                            continue;
                        }

                        break;
                    }
                }
                finally
                {
                    ReleaseComObjectSafe(ownedToRelease);
                }

                if (target.MsaaFocusPresent)
                {
                    break;
                }
            }
            catch
            {
                // Ignore MSAA provider exceptions.
            }
            finally
            {
                ReleaseComObjectSafe(rootAccObj);
            }
        }
    }

    internal static StandardUiaLoginSnapshot ReadStandardUiaLoginSnapshot(
        IUiaClient uia,
        int ownerPid,
        nint rootHwnd,
        Func<int, bool>? isSamePublisher = null)
    {
        var snap = new StandardUiaLoginSnapshot();
        if (!OperatingSystem.IsWindows() || rootHwnd == 0 || ownerPid <= 0)
        {
            return snap;
        }

        IUiaElement? rootNode = null;
        IUiaElementArray? nodes = null;
        try
        {
            rootNode = uia.ElementFromHandle(rootHwnd);
            if (rootNode is null)
            {
                return snap;
            }

            if (!TryToInt(rootNode.GetCurrentPropertyValueEx(PropProcessId, true), out int rootPid) || rootPid != ownerPid)
            {
                return snap;
            }

            snap.Evaluated = true;

            IUiaCondition ctrlCond = uia.ControlViewCondition();
            IUiaCondition scope = uia.CreateOrCondition(
                uia.CreatePropertyCondition(PropControlType, ControlTypeEdit),
                uia.CreatePropertyCondition(PropIsPassword, true));
            scope = uia.CreateOrCondition(scope, uia.CreatePropertyCondition(PropHasKeyboardFocus, true));

            IUiaCacheRequest cache = BuildStandardCache(uia, ctrlCond);
            nodes = rootNode.FindAllBuildCache(
                TreeScopeSubtree,
                uia.CreateAndCondition(ctrlCond, scope),
                cache);

            int count = nodes?.Length() ?? 0;
            if (count > MaxFindAll)
            {
                snap.TreeQueryTruncated = true;
                count = MaxFindAll;
            }

            var focusedNonRootEdits = new List<IUiaElement>(2);
            for (int i = 0; i < count; i++)
            {
                IUiaElement node = nodes!.GetElement(i);
                if (!TryToInt(node.GetCachedPropertyValueEx(PropProcessId, true), out int pid) || pid <= 0)
                {
                    continue;
                }

                if (pid != ownerPid && (isSamePublisher is null || !isSamePublisher(pid)))
                {
                    continue;
                }

                int? ct = node.GetCachedPropertyValueEx(PropControlType, true) as int?;
                bool? isPw = node.GetCachedPropertyValueEx(PropIsPassword, true) as bool?;
                bool? offscreen = node.GetCachedPropertyValueEx(PropIsOffscreen, true) as bool?;
                bool? enabled = node.GetCachedPropertyValueEx(PropIsEnabled, true) as bool?;
                bool? hasFocus = node.GetCachedPropertyValueEx(PropHasKeyboardFocus, true) as bool?;

                bool isVisibleEdit = ct == ControlTypeEdit && offscreen == false && enabled == true;
                if (isVisibleEdit)
                {
                    if (isPw == true)
                    {
                        snap.VisiblePasswordEditCount++;
                    }
                    else
                    {
                        snap.VisibleOrdinaryEditCount++;
                    }
                }

                if (hasFocus == true && ct == ControlTypeEdit && !uia.CompareElements(rootNode, node))
                {
                    bool duplicate = false;
                    for (int j = 0; j < focusedNonRootEdits.Count; j++)
                    {
                        if (uia.CompareElements(focusedNonRootEdits[j], node))
                        {
                            duplicate = true;
                            break;
                        }
                    }

                    if (!duplicate)
                    {
                        focusedNonRootEdits.Add(node);
                    }
                }
            }

            if (focusedNonRootEdits.Count > 1)
            {
                snap.HasFocusConflict = true;
                return snap;
            }

            if (focusedNonRootEdits.Count == 1)
            {
                IUiaElement focused = focusedNonRootEdits[0];
                snap.HasFocusedEdit = true;
                snap.FocusedEnabled = ReadCachedOrCurrentBool(focused, PropIsEnabled) == true;
                snap.FocusedOffscreen = ReadCachedOrCurrentBool(focused, PropIsOffscreen) != false;
                snap.FocusedFocusable = ReadCachedOrCurrentBool(focused, PropIsKeyboardFocusable) == true;
                snap.FocusedIsPassword = ReadCachedOrCurrentBool(focused, PropIsPassword) == true;
                snap.FocusedReadOnly = IsElementReadOnlyCachedOrCurrent(focused);
                snap.AnchorRect = ReadBoundingRectCachedOrCurrent(focused);

                int? nativeHwnd = ReadCachedOrCurrentInt(focused, PropNativeWindowHandle);
                if (nativeHwnd is > 0 || nativeHwnd is < 0)
                {
                    snap.FocusHwnd = new nint(nativeHwnd.Value);
                }

                int[]? runtimeId = null;
                try
                {
                    runtimeId = focused.GetRuntimeId();
                }
                catch
                {
                    // Ignore runtime id retrieval errors.
                }

                snap.ControlRuntimeSignature = ComputeRuntimeSignature(
                    ownerPid,
                    rootHwnd,
                    snap.FocusHwnd,
                    ControlTypeEdit,
                    runtimeId);
            }
        }
        catch
        {
            // Swallow COM/UIA exceptions.
        }
        finally
        {
            ReleaseComObjectSafe(nodes);
            ReleaseComObjectSafe(rootNode);
        }

        return snap;
    }

    internal static bool IsElementReadOnlyCachedOrCurrent(IUiaElement element)
    {
        try
        {
            object? valueAvailObj = element.GetCachedPropertyValueEx(PropIsValuePatternAvailable, true);
            if (valueAvailObj is null)
            {
                return IsElementReadOnly(element);
            }

            if (valueAvailObj is true)
            {
                object? roObj = element.GetCachedPropertyValueEx(PropValueIsReadOnly, true);
                if (roObj is bool ro)
                {
                    return ro;
                }

                if (element.GetCurrentPropertyValueEx(PropValueIsReadOnly, true) is bool curRo)
                {
                    return curRo;
                }

                if (element.GetCurrentPattern(PatternValue, out object? patObj) == 0 && patObj is IUiaValuePattern vp)
                {
                    try
                    {
                        if (vp.get_CurrentIsReadOnly(out bool patRo) == 0)
                        {
                            return patRo;
                        }
                    }
                    finally
                    {
                        ReleaseComObjectSafe(patObj);
                    }
                }
            }

            object? legacyAvailObj = element.GetCachedPropertyValueEx(PropIsLegacyAvailable, true);
            if (legacyAvailObj is null)
            {
                legacyAvailObj = element.GetCurrentPropertyValueEx(PropIsLegacyAvailable, true);
            }

            if (legacyAvailObj is true)
            {
                object? legacyStateObj = element.GetCachedPropertyValueEx(PropLegacyState, true);
                if (legacyStateObj is null)
                {
                    legacyStateObj = element.GetCurrentPropertyValueEx(PropLegacyState, true);
                }

                if (TryToUInt(legacyStateObj, out uint legacyState))
                {
                    return (legacyState & StateReadOnly) != 0;
                }
            }
        }
        catch
        {
            // Fail safe: if we cannot read state, treat as not writable only when writer checks pattern explicitly.
        }

        return false;
    }

    internal static bool IsElementReadOnly(IUiaElement element)
    {
        try
        {
            bool? valueAvail = element.GetCurrentPropertyValueEx(PropIsValuePatternAvailable, true) as bool?;
            if (valueAvail == true)
            {
                if (element.GetCurrentPropertyValueEx(PropValueIsReadOnly, true) is bool ro)
                {
                    return ro;
                }

                if (element.GetCurrentPattern(PatternValue, out object? patObj) == 0 && patObj is IUiaValuePattern vp)
                {
                    try
                    {
                        if (vp.get_CurrentIsReadOnly(out bool patRo) == 0)
                        {
                            return patRo;
                        }
                    }
                    finally
                    {
                        ReleaseComObjectSafe(patObj);
                    }
                }
            }

            bool? legacyAvail = element.GetCurrentPropertyValueEx(PropIsLegacyAvailable, true) as bool?;
            if (legacyAvail == true &&
                TryToUInt(element.GetCurrentPropertyValueEx(PropLegacyState, true), out uint legacyState))
            {
                return (legacyState & StateReadOnly) != 0;
            }
        }
        catch
        {
            // Fail safe: if we cannot read state, treat as not writable only when writer checks pattern explicitly.
        }

        return false;
    }

    internal static bool TrySetUiaValueZeroized(IUiaElement element, char[] secret)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        object? patObj = null;
        nint bstr = 0;
        try
        {
            int hr = element.GetCurrentPattern(PatternValue, out patObj);
            if (hr != 0 || patObj is not IUiaValuePattern vp)
            {
                return false;
            }

            if (vp.get_CurrentIsReadOnly(out bool isReadOnly) != 0 || isReadOnly)
            {
                return false;
            }

            bstr = SysAllocStringLen(secret, (uint)secret.Length);
            if (bstr == 0)
            {
                return false;
            }

            return vp.SetValue(bstr) == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (bstr != 0)
            {
                ZeroizeBstrAndFree(bstr, secret.Length);
            }

            ReleaseComObjectSafe(patObj);
        }
    }

    internal static bool TrySetWin32EditTextZeroized(nint editHwnd, int expectedPid, bool expectPassword, char[] secret)
    {
        if (!OperatingSystem.IsWindows() || editHwnd == 0 || expectedPid <= 0)
        {
            return false;
        }

        if (!IsWindow(editHwnd) || !IsWindowVisible(editHwnd) || !IsWindowEnabled(editHwnd))
        {
            return false;
        }

        if (GetWindowThreadProcessId(editHwnd, out int pid) == 0 || pid != expectedPid)
        {
            return false;
        }

        if (ReadClassCategory(editHwnd) != WinClassCategory.Edit)
        {
            return false;
        }

        uint style = GetWindowLongW(editHwnd, GwlStyle);
        if ((style & EsReadOnly) != 0)
        {
            return false;
        }

        bool isPasswordEdit = (style & EsPassword) != 0;
        if (expectPassword && !isPasswordEdit)
        {
            return false;
        }

        char[] terminated = new char[secret.Length + 1];
        GCHandle pinned = default;
        try
        {
            secret.CopyTo(terminated, 0);
            terminated[secret.Length] = '\0';
            pinned = GCHandle.Alloc(terminated, GCHandleType.Pinned);
            nint sent = SendMessageTimeoutW(
                editHwnd,
                WmSetText,
                0,
                pinned.AddrOfPinnedObject(),
                SmtoAbortIfHung,
                500,
                out nint result);
            return sent != 0 && result != 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (pinned.IsAllocated)
            {
                pinned.Free();
            }

            NullDesktopAutofillService.ZeroizeChars(terminated);
        }
    }

    internal static string ComputeRuntimeSignature(
        int pid,
        nint rootHwnd,
        nint focusHwnd,
        int controlType,
        int[]? runtimeId)
    {
        var sb = new StringBuilder(128);
        sb.Append(pid.ToString(CultureInfo.InvariantCulture));
        sb.Append('|');
        sb.Append(((long)rootHwnd).ToString(CultureInfo.InvariantCulture));
        sb.Append('|');
        sb.Append(((long)focusHwnd).ToString(CultureInfo.InvariantCulture));
        sb.Append('|');
        sb.Append(controlType.ToString(CultureInfo.InvariantCulture));
        sb.Append('|');
        if (runtimeId is { Length: > 0 })
        {
            for (int i = 0; i < runtimeId.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append('.');
                }

                sb.Append(runtimeId[i].ToString(CultureInfo.InvariantCulture));
            }
        }

        byte[] bytes = Encoding.UTF8.GetBytes(sb.ToString());
        byte[] hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    internal static ScreenRect ReadBoundingRectCachedOrCurrent(IUiaElement element)
    {
        try
        {
            if (TryParseBoundingRect(element.GetCachedPropertyValueEx(PropBoundingRectangle, true), out ScreenRect cached))
            {
                return cached;
            }
        }
        catch
        {
            // Fall through to current property query.
        }

        return ReadBoundingRect(element);
    }

    internal static ScreenRect ReadBoundingRect(IUiaElement element)
    {
        try
        {
            if (TryParseBoundingRect(element.GetCurrentPropertyValueEx(PropBoundingRectangle, true), out ScreenRect rect))
            {
                return rect;
            }
        }
        catch
        {
            // Ignore bounding rect failures.
        }

        return default;
    }

    private static bool TryParseBoundingRect(object? rawValue, out ScreenRect rect)
    {
        if (rawValue is double[] box &&
            box.Length == 4 &&
            !double.IsNaN(box[0]) && !double.IsInfinity(box[0]) &&
            !double.IsNaN(box[1]) && !double.IsInfinity(box[1]) &&
            !double.IsNaN(box[2]) && !double.IsInfinity(box[2]) &&
            !double.IsNaN(box[3]) && !double.IsInfinity(box[3]) &&
            box[0] >= -32768.0 && box[0] <= 32768.0 &&
            box[1] >= -32768.0 && box[1] <= 32768.0 &&
            box[2] > 0.0 && box[2] <= 10000.0 &&
            box[3] > 0.0 && box[3] <= 10000.0)
        {
            var candidate = new ScreenRect(
                (int)Math.Round(box[0]),
                (int)Math.Round(box[1]),
                (int)Math.Round(box[2]),
                (int)Math.Round(box[3]));
            if (candidate.IsValid)
            {
                rect = candidate;
                return true;
            }
        }

        rect = default;
        return false;
    }

    private static bool? ReadCachedOrCurrentBool(IUiaElement element, int propertyId)
    {
        object? cached = element.GetCachedPropertyValueEx(propertyId, true);
        if (cached is bool b)
        {
            return b;
        }

        // Only fall back to a cross-process COM call when the cached value is missing (null).
        // Non-null non-bool values represent cached NotSupported sentinels.
        if (cached is null)
        {
            return element.GetCurrentPropertyValueEx(propertyId, true) as bool?;
        }

        return null;
    }

    private static int? ReadCachedOrCurrentInt(IUiaElement element, int propertyId)
    {
        object? cached = element.GetCachedPropertyValueEx(propertyId, true);
        if (TryToInt(cached, out int i))
        {
            return i;
        }

        if (cached is null && TryToInt(element.GetCurrentPropertyValueEx(propertyId, true), out int cur))
        {
            return cur;
        }

        return null;
    }

    internal static IUiaCacheRequest BuildStandardCache(IUiaClient uia, IUiaCondition? treeFilter)
    {
        IUiaCacheRequest cache = uia.CreateCacheRequest();
        ReadOnlySpan<int> props =
        [
            PropBoundingRectangle,
            PropProcessId,
            PropControlType,
            PropHasKeyboardFocus,
            PropIsKeyboardFocusable,
            PropIsEnabled,
            PropIsControlElement,
            PropIsPassword,
            PropNativeWindowHandle,
            PropIsOffscreen,
            PropIsValuePatternAvailable,
            PropValueIsReadOnly,
            PropIsLegacyAvailable,
            PropLegacyState
        ];

        foreach (int prop in props)
        {
            cache.AddProperty(prop);
        }

        if (treeFilter is not null)
        {
            cache.SetTreeFilter(treeFilter);
        }

        return cache;
    }

    internal static WinClassCategory ReadClassCategory(nint hwnd)
    {
        var sb = new StringBuilder(64);
        int len = GetClassNameW(hwnd, sb, sb.Capacity);
        if (len <= 0)
        {
            return WinClassCategory.Unknown;
        }

        string s = sb.ToString().Trim();
        if (s.Length == 0)
        {
            return WinClassCategory.Unknown;
        }

        if (string.Equals(s, "Edit", StringComparison.OrdinalIgnoreCase))
        {
            return WinClassCategory.Edit;
        }

        if (s.StartsWith("Chrome_WidgetWin_", StringComparison.OrdinalIgnoreCase))
        {
            return WinClassCategory.ChromeWidgetWin;
        }

        if (string.Equals(s, "Chrome_RenderWidgetHostHWND", StringComparison.OrdinalIgnoreCase))
        {
            return WinClassCategory.ChromeRenderWidgetHost;
        }

        if (string.Equals(s, "Intermediate D3D Window", StringComparison.OrdinalIgnoreCase))
        {
            return WinClassCategory.IntermediateD3D;
        }

        if (string.Equals(s, "Static", StringComparison.OrdinalIgnoreCase))
        {
            return WinClassCategory.Static;
        }

        if (string.Equals(s, "Button", StringComparison.OrdinalIgnoreCase))
        {
            return WinClassCategory.Button;
        }

        return WinClassCategory.Other;
    }

    internal static bool TryToInt(object? value, out int number)
    {
        if (value is int i)
        {
            number = i;
            return true;
        }

        if (value is uint u && u <= int.MaxValue)
        {
            number = (int)u;
            return true;
        }

        number = 0;
        return false;
    }

    internal static bool TryToUInt(object? value, out uint bits)
    {
        if (value is int i)
        {
            bits = unchecked((uint)i);
            return true;
        }

        if (value is uint u)
        {
            bits = u;
            return true;
        }

        bits = 0;
        return false;
    }

    private static UiaNodeRole MapControlTypeRole(int? kind, bool isRoot)
    {
        if (isRoot)
        {
            return UiaNodeRole.Root;
        }

        return kind switch
        {
            ControlTypeButton => UiaNodeRole.Button,
            ControlTypeEdit => UiaNodeRole.Edit,
            ControlTypeCustom => UiaNodeRole.Custom,
            ControlTypeGroup => UiaNodeRole.Group,
            ControlTypeDocument => UiaNodeRole.Document,
            ControlTypeWindow => UiaNodeRole.Window,
            ControlTypePane => UiaNodeRole.Pane,
            null => UiaNodeRole.Unknown,
            _ => UiaNodeRole.Other
        };
    }

    private static MsaaRoleCategory MapMsaaRole(int roleId)
    {
        return roleId switch
        {
            42 => MsaaRoleCategory.Text,
            20 => MsaaRoleCategory.Grouping,
            10 => MsaaRoleCategory.Client,
            15 => MsaaRoleCategory.Document,
            9 => MsaaRoleCategory.Window,
            16 => MsaaRoleCategory.Pane,
            43 => MsaaRoleCategory.PushButton,
            <= 0 => MsaaRoleCategory.Unknown,
            _ => MsaaRoleCategory.Other
        };
    }

    private static void TryReadTextPattern2Caret(IUiaElement node, out bool? available, out bool? isActive)
    {
        available = null;
        isActive = null;
        object? patObj = null;
        nint rangePtr = 0;
        try
        {
            bool? avail = node.GetCurrentPropertyValueEx(PropIsTextPattern2Available, false) as bool?;
            available = avail;
            if (avail != true)
            {
                return;
            }

            int hr = node.GetCurrentPattern(PatternTextPattern2, out patObj);
            if (hr != 0 || patObj is not IUiaTextPattern2 tp2)
            {
                return;
            }

            if (tp2.GetCaretRange(out int activeFlag, out rangePtr) == 0)
            {
                isActive = activeFlag != 0;
            }
        }
        catch
        {
            // Ignore TextPattern2 unavailability.
        }
        finally
        {
            if (rangePtr != 0)
            {
                Marshal.Release(rangePtr);
            }

            ReleaseComObjectSafe(patObj);
        }
    }

    private static bool TryQueryProcessImagePath(int pid, out string path)
    {
        path = string.Empty;
        using SafeWaitHandle handle = OpenProcess(ProcessQueryLimitedInformation | Synchronize, false, pid);
        if (handle.IsInvalid)
        {
            return false;
        }

        int size = 4096;
        var sb = new StringBuilder(size);
        if (!QueryFullProcessImageNameW(handle, 0, sb, ref size) || size <= 0)
        {
            return false;
        }

        path = sb.ToString(0, size);
        return !string.IsNullOrWhiteSpace(path);
    }

    private static bool IsFixedDrivePath(string path)
    {
        if (path.Length < 4 || path[1] != ':' || path[2] != '\\')
        {
            return false;
        }

        try
        {
            return new DriveInfo(path[..3]).DriveType == DriveType.Fixed;
        }
        catch
        {
            return false;
        }
    }

    private static string ReadWindowTitleInMemoryOnly(nint hwnd)
    {
        int len = GetWindowTextLengthW(hwnd);
        if (len <= 0 || len > 512)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(len + 1);
        int copied = GetWindowTextW(hwnd, sb, sb.Capacity);
        return copied > 0 ? sb.ToString(0, copied) : string.Empty;
    }

    private static CachedBinaryMetadata GetCachedBinaryMetadata(string imagePath)
    {
        long writeTicks = 0;
        try
        {
            writeTicks = File.GetLastWriteTimeUtc(imagePath).Ticks;
        }
        catch
        {
            // Ignore metadata timestamp failure.
        }

        lock (MetadataCacheLock)
        {
            if (BinaryMetadataCache.TryGetValue(imagePath, out CachedBinaryMetadata? cached) &&
                cached.LastWriteUtcTicks == writeTicks)
            {
                return cached;
            }
        }

        string version = "0.0.0.0";
        string? productName = null;
        string? originalFilename = null;
        string? publisher = null;

        try
        {
            FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(imagePath);
            version = $"{fvi.FileMajorPart}.{fvi.FileMinorPart}.{fvi.FileBuildPart}.{fvi.FilePrivatePart}";
            productName = fvi.ProductName;
            originalFilename = fvi.OriginalFilename;
        }
        catch
        {
            // Ignore version info failure.
        }

        try
        {
            if (IsFixedDrivePath(imagePath))
            {
                publisher = ReadAuthenticodePublisher(imagePath);
            }
        }
        catch
        {
            publisher = null;
        }

        var fresh = new CachedBinaryMetadata(version, publisher, productName, originalFilename, writeTicks);
        lock (MetadataCacheLock)
        {
            if (BinaryMetadataCache.Count > 128)
            {
                BinaryMetadataCache.Clear();
            }

            BinaryMetadataCache[imagePath] = fresh;
        }

        return fresh;
    }

    private static string? ReadAuthenticodePublisher(string path)
    {
        var policy = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        const uint noUi = 2;
        const uint useFile = 1;
        const uint verify = 1;
        const uint close = 2;
        const uint cacheOnlyUrlRetrieval = 0x1000;
        const uint noOnlineRevocation = 0x10;

        var file = new WinTrustFileInfo { Size = (uint)Marshal.SizeOf<WinTrustFileInfo>() };
        var trust = new WinTrustData
        {
            Size = (uint)Marshal.SizeOf<WinTrustData>(),
            Ui = noUi,
            Choice = useFile,
            Action = verify,
            Flags = cacheOnlyUrlRetrieval | noOnlineRevocation
        };

        try
        {
            file.Path = Marshal.StringToCoTaskMemUni(path);
            trust.File = Marshal.AllocCoTaskMem((int)file.Size);
            Marshal.StructureToPtr(file, trust.File, false);

            if (WinVerifyTrust(new nint(-1), ref policy, ref trust) != 0)
            {
                return null;
            }

            nint provider = WTHelperProvDataFromStateData(trust.State);
            if (provider == 0)
            {
                return null;
            }

            nint signer = WTHelperGetProvSignerFromChain(provider, 0, false, 0);
            if (signer == 0)
            {
                return null;
            }

            nint cert = WTHelperGetProvCertFromChain(signer, 0);
            if (cert == 0)
            {
                return null;
            }

            nint context = Marshal.ReadIntPtr(cert, nint.Size);
            if (context == 0)
            {
                return null;
            }

            using var certificate = new X509Certificate2(context);
            return certificate.GetNameInfo(X509NameType.SimpleName, false);
        }
        finally
        {
            if (trust.State != 0)
            {
                trust.Action = close;
                _ = WinVerifyTrust(new nint(-1), ref policy, ref trust);
            }

            if (trust.File != 0)
            {
                Marshal.FreeCoTaskMem(trust.File);
            }

            if (file.Path != 0)
            {
                Marshal.FreeCoTaskMem(file.Path);
            }
        }
    }

    private static void ZeroizeBstrAndFree(nint bstr, int charLength)
    {
        try
        {
            for (int i = 0; i < charLength; i++)
            {
                Marshal.WriteInt16(bstr, i * sizeof(char), 0);
            }
        }
        finally
        {
            SysFreeString(bstr);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size;
        public uint Flags;
        public nint Active;
        public nint Focus;
        public nint Capture;
        public nint Menu;
        public nint Move;
        public nint Caret;
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public WinRect Bounds;
        public WinRect Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFileInfo
    {
        public uint Size;
        public nint Path;
        public nint Handle;
        public nint KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint Size;
        public nint CallbackData;
        public nint ClientData;
        public uint Ui;
        public uint Revocation;
        public uint Choice;
        public nint File;
        public uint Action;
        public nint State;
        public nint UrlReference;
        public uint Flags;
        public uint Context;
        public nint SignatureSettings;
    }

    private delegate bool ChildWindowCallback(nint hwnd, nint lParam);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(
        ref Guid rclsid,
        nint pUnkOuter,
        uint dwClsContext,
        ref Guid riid,
        [MarshalAs(UnmanagedType.IUnknown)] out object? ppv);

    [DllImport("oleaut32.dll", ExactSpelling = true)]
    private static extern nint SysAllocStringLen(
        [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[] psz,
        uint len);

    [DllImport("oleaut32.dll", ExactSpelling = true)]
    private static extern void SysFreeString(nint bstr);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GuiThreadInfo lpgui);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out WinRect lpRect);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out int lpdwProcessId);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetAncestor(nint hwnd, uint gaFlags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetWindow(nint hwnd, uint uCmd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsChild(nint hWndParent, nint hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(nint hWndParent, ChildWindowCallback lpEnumFunc, nint lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowLongW(nint hwnd, int nIndex);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint hwnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint hwnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeoutW(
        nint hwnd,
        uint msg,
        nint wParam,
        nint lParam,
        uint flags,
        uint timeout,
        out nint result);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint MonitorFromRect(ref WinRect lprc, uint dwFlags);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(nint hMonitor, ref MonitorInfo lpmi);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmGetWindowAttribute(nint hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("oleacc.dll", ExactSpelling = true)]
    private static extern int AccessibleObjectFromWindow(
        nint hwnd,
        uint dwId,
        ref Guid riid,
        [MarshalAs(UnmanagedType.IUnknown)] out object? ppvObject);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern SafeWaitHandle OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(SafeWaitHandle hProcess, uint dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int RegGetValueW(
        nint hkey,
        string lpSubKey,
        string lpValue,
        uint dwFlags,
        out uint pdwType,
        out uint pvData,
        ref uint pcbData);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(nint hwnd, ref Guid pgActionID, ref WinTrustData pWVTData);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperProvDataFromStateData(nint hStateData);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvSignerFromChain(
        nint pProvData,
        uint idxSigner,
        [MarshalAs(UnmanagedType.Bool)] bool fCounterSigner,
        uint idxCounterSigner);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvCertFromChain(nint pSgnr, uint idxCert);
}
