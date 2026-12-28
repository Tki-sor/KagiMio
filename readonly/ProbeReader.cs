using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using Microsoft.Win32.SafeHandles;

namespace FieldObserver
{
    // Strictly read-only COM UIA3 subset for P0.9 diagnostics.
    // Reserved slots retain exact vtable order from UIAutomationCore.dll.
    // NEVER exposes SetFocus, GetFocusedElement, Value.Value, Name, AutomationId, HelpText, or TextRange.GetText.
    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IProbeUia
    {
        [return: MarshalAs(UnmanagedType.Bool)]
        bool CompareElements(IProbeNode first, IProbeNode second);
        void Reserved1();
        void Reserved2();
        IProbeNode ElementFromHandle(IntPtr handle);
        void Reserved4(); void Reserved5(); void Reserved6(); void Reserved7();
        void Reserved8(); void Reserved9(); void Reserved10(); void Reserved11();
        void Reserved12();
        IProbeWalker RawViewWalker();
        IProbeFilter RawViewCondition();
        IProbeFilter ControlViewCondition();
        void Reserved16();
        IProbeCacheRequest CreateCacheRequest();
        IProbeFilter CreateTrueCondition();
        void Reserved19();
        IProbeFilter CreatePropertyCondition(int property, [MarshalAs(UnmanagedType.Struct)] object expected);
        void Reserved21();
        IProbeFilter CreateAndCondition(IProbeFilter left, IProbeFilter right);
        void Reserved23();
        void Reserved24();
        IProbeFilter CreateOrCondition(IProbeFilter left, IProbeFilter right);
    }

    [ComImport, Guid("4042C624-389C-4AFC-A630-9DF854A541FC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IProbeWalker
    {
        IProbeNode GetParentElement(IProbeNode child);
        IProbeNode GetFirstChildElement(IProbeNode parent);
        void Reserved2();
        IProbeNode GetNextSiblingElement(IProbeNode element);
    }

    [ComImport, Guid("352FFBA8-0973-437C-A61F-F64CAFD81DF9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IProbeFilter { }

    [ComImport, Guid("B32A92B5-BC25-4078-9C08-D7EE95C48E03"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IProbeCacheRequest
    {
        void AddProperty(int property);
        void Reserved1();
        void Reserved2();
        void Reserved3();
        void Reserved4();
        void Reserved5();
        void SetTreeFilter(IProbeFilter filter);
    }

    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IProbeNode
    {
        void Reserved0(); // SetFocus - never call
        [return: MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_I4)]
        int[] GetRuntimeId();
        IProbeNode FindFirst(int scope, IProbeFilter filter);
        void Reserved3();
        void Reserved4();
        IProbeResults FindAllBuildCache(int scope, IProbeFilter filter, IProbeCacheRequest cache);
        void Reserved6();
        void Reserved7();
        [return: MarshalAs(UnmanagedType.Struct)]
        object GetCurrentPropertyValueEx(int property, [MarshalAs(UnmanagedType.Bool)] bool ignoreDefaults);
        void Reserved9();
        [return: MarshalAs(UnmanagedType.Struct)]
        object GetCachedPropertyValueEx(int property, [MarshalAs(UnmanagedType.Bool)] bool ignoreDefaults);
        void Reserved11();
        void Reserved12();
        [PreserveSig]
        int GetCurrentPattern(int patternId, [MarshalAs(UnmanagedType.IUnknown)] out object pattern);
    }

    [ComImport, Guid("14314595-B4BC-4055-95F2-58F2E42C9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IProbeResults
    {
        int Length();
        IProbeNode GetElement(int index);
    }

    // IUIAutomationTextPattern2 inherits from IUIAutomationTextPattern (6 methods) + RangeFromAnnotation + GetCaretRange.
    // Range IntPtr is released immediately via Marshal.Release without ever reading text.
    [ComImport, Guid("506A921A-FCC9-409F-B23B-37EB74106872"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IProbeTextPattern2
    {
        void Reserved0(); void Reserved1(); void Reserved2();
        void Reserved3(); void Reserved4(); void Reserved5();
        void Reserved6(); // RangeFromAnnotation
        [PreserveSig]
        int GetCaretRange(out int isActive, out IntPtr textRange);
    }

    // Narrow vtable-direct IAccessible subset. Inherits IDispatch (4 slots) before get_accParent.
    // NEVER exposes accName, accValue, accDescription, accLocation, or mutating methods.
    [ComImport, Guid("618736E0-3C3D-11CF-810C-00AA00389B71"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IProbeAccessible
    {
        void Disp0(); void Disp1(); void Disp2(); void Disp3();
        void Reserved0(); // get_accParent
        void Reserved1(); // get_accChildCount
        [PreserveSig]
        int get_accChild([MarshalAs(UnmanagedType.Struct)] object varChild,
                         [MarshalAs(UnmanagedType.IUnknown)] out object child);
        void Reserved3(); // get_accName - NEVER CALL
        void Reserved4(); // get_accValue - NEVER CALL
        void Reserved5(); // get_accDescription - NEVER CALL
        [PreserveSig]
        int get_accRole([MarshalAs(UnmanagedType.Struct)] object varChild,
                        [MarshalAs(UnmanagedType.Struct)] out object role);
        [PreserveSig]
        int get_accState([MarshalAs(UnmanagedType.Struct)] object varChild,
                         [MarshalAs(UnmanagedType.Struct)] out object state);
        void Reserved8();  // get_accHelp
        void Reserved9();  // get_accHelpTopic
        void Reserved10(); // get_accKeyboardShortcut
        [PreserveSig]
        int get_accFocus([MarshalAs(UnmanagedType.Struct)] out object child);
    }

    internal static class ProbeReader
    {
        private const int PropBoundingRectangle = 30001;
        private const int PropProcessId = 30002;
        private const int PropControlType = 30003;
        private const int PropHasKeyboardFocus = 30008;
        private const int PropIsKeyboardFocusable = 30009;
        private const int PropIsEnabled = 30010;
        private const int PropIsControlElement = 30016;
        private const int PropIsPassword = 30019;
        private const int PropNativeWindowHandle = 30020;
        private const int PropIsOffscreen = 30022;
        private const int PropFrameworkId = 30024;
        private const int PropIsLegacyAvailable = 30090;
        private const int PropLegacyState = 30096;
        private const int PropAriaRole = 30101;
        private const int PropIsTextPattern2Available = 30119;
        private const int PatternTextPattern2 = 10024;

        private const uint StateUnavailable = 0x00000001u;
        private const uint StateFocused = 0x00000004u;
        private const uint StateReadOnly = 0x00000040u;
        private const uint StateInvisible = 0x00008000u;
        private const uint StateOffscreen = 0x00010000u;
        private const uint StateFocusable = 0x00100000u;
        private const uint StateProtected = 0x20000000u;

        private const uint GaParent = 1, GaRoot = 2, GaRootOwner = 3;
        private const uint GwOwner = 4;
        private const int GwlStyle = -16;
        private const uint WsChild = 0x40000000u;
        private const uint WsPopup = 0x80000000u;
        private const uint EsMultiline = 0x0004u;
        private const uint EsPassword = 0x0020u;
        private const uint EsReadOnly = 0x0800u;
        private const uint GuiCaretBlinking = 0x00000001u;

        private const uint ObjIdCaret = 0xFFFFFFF8u;  // (uint)-8
        private const uint ObjIdClient = 0xFFFFFFFCu; // (uint)-4

        private const uint WmImeControl = 0x0283u;
        private const int ImcGetConversionMode = 0x0001;
        private const int ImcGetOpenStatus = 0x0005;
        private const uint SmtoAbortIfHung = 0x0002u;
        private const long ImeCmodeNative = 0x0001L;

        private const int MaxChildEnum = 64;
        private const int MaxFindAll = 2048;
        private const int MaxWalkDepth = 8;
        private const int MaxWalkNodes = 64;
        private const int MaxAncestorSteps = 32;

        private static readonly Guid IidIAccessible = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");

        [StructLayout(LayoutKind.Sequential)]
        private struct GuiThreadInfo
        {
            public uint Size, Flags;
            public IntPtr Active, Focus, Capture, Menu, Move, Caret;
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinRect
        {
            public int Left, Top, Right, Bottom;
        }

        private delegate bool ChildWindowCallback(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out WinRect rect);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint mode);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
        [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr child);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, ChildWindowCallback cb, IntPtr lParam);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern uint GetWindowLongW(IntPtr hwnd, int index);
        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(IntPtr hwnd, StringBuilder buffer, int maxCount);
        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam,
                                                         uint flags, uint timeout, out IntPtr result);
        [DllImport("oleacc.dll", ExactSpelling = true)]
        private static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint dwId, ref Guid riid,
            [MarshalAs(UnmanagedType.IUnknown)] out object accObj);
        [DllImport("imm32.dll", ExactSpelling = true)]
        private static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hwnd);

#if !NATIVE_FOCUS_TEST && !QQLAB_PROBE
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern SafeWaitHandle OpenProcess(uint rights, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(SafeWaitHandle handle, uint flags,
                                                             StringBuilder path, ref int size);

        // Checks whether a foreign PID belongs to a fixed-drive binary signed by owner.Signer.
        // Cached in memory per probe; never prints paths, names, or PIDs.
        internal static Func<int, bool> CreateSamePublisherChecker(Identity owner)
        {
            var cache = new Dictionary<int, bool>();
            if (owner == null || String.IsNullOrEmpty(owner.Signer)) return delegate(int pid) { return false; };
            string expectedSigner = owner.Signer;
            int ownerPid = owner.Process.Id;
            return delegate(int pid) {
                if (pid <= 0) return false;
                if (pid == ownerPid) return true;
                bool known;
                if (cache.TryGetValue(pid, out known)) return known;
                bool matched = false;
                SafeWaitHandle handle = null;
                try {
                    const uint queryLimited = 0x1000u, synchronize = 0x100000u;
                    handle = OpenProcess(queryLimited | synchronize, false, pid);
                    if (handle != null && !handle.IsInvalid) {
                        int size = 32768;
                        var sb = new StringBuilder(size);
                        if (QueryFullProcessImageName(handle, 0, sb, ref size)) {
                            string path = sb.ToString();
                            if (path.Length >= 4 && path[1] == ':' && path[2] == '\\' &&
                                new DriveInfo(path.Substring(0, 3)).DriveType == DriveType.Fixed) {
                                string signer = Authenticode.Publisher(path);
                                matched = !String.IsNullOrEmpty(signer) &&
                                          String.Equals(signer, expectedSigner, StringComparison.Ordinal);
                            }
                        }
                    }
                } catch (Exception) { matched = false; }
                finally { if (handle != null) handle.Dispose(); }
                cache[pid] = matched;
                return matched;
            };
        }
#endif

        private static WinClassCategory ReadClassCategory(IntPtr hwnd)
        {
            var sb = new StringBuilder(64);
            int len = GetClassNameW(hwnd, sb, sb.Capacity);
            if (len <= 0) return WinClassCategory.Unknown;
            return ProbeMappers.MapClass(sb.ToString());
        }

        private static bool TryToUInt(object value, out uint bits)
        {
            if (value is int) { bits = unchecked((uint)(int)value); return true; }
            if (value is uint) { bits = (uint)value; return true; }
            bits = 0;
            return false;
        }

        private static bool TryToInt(object value, out int number)
        {
            if (value is int) { number = (int)value; return true; }
            if (value is uint && (uint)value <= Int32.MaxValue) { number = (int)(uint)value; return true; }
            number = 0;
            return false;
        }

        internal static AnchorRect ReadWindowAnchorRect(IntPtr hwnd)
        {
            var rect = new AnchorRect();
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || !IsWindowVisible(hwnd)) return rect;
            WinRect wr;
            if (!GetWindowRect(hwnd, out wr)) return rect;
            rect.Left = wr.Left;
            rect.Top = wr.Top;
            rect.Right = wr.Right;
            rect.Bottom = wr.Bottom;
            return rect.IsValid ? rect : new AnchorRect();
        }

        internal static NativeTopologyEvidence ReadNativeTopology(
            Identity owner, IntPtr root, IntPtr active, uint thread, Func<int, bool> isSamePublisher)
        {
            IntPtr ignoredFocus;
            AnchorRect ignoredRect;
            return ReadNativeTopology(owner, root, active, thread, isSamePublisher, out ignoredFocus, out ignoredRect);
        }

        internal static NativeTopologyEvidence ReadNativeTopology(
            Identity owner, IntPtr root, IntPtr active, uint thread, Func<int, bool> isSamePublisher,
            out IntPtr nativeFocusHwnd)
        {
            AnchorRect ignoredRect;
            return ReadNativeTopology(owner, root, active, thread, isSamePublisher, out nativeFocusHwnd, out ignoredRect);
        }

        internal static NativeTopologyEvidence ReadNativeTopology(
            Identity owner, IntPtr root, IntPtr active, uint thread, Func<int, bool> isSamePublisher,
            out IntPtr nativeFocusHwnd, out AnchorRect focusAnchorRect)
        {
            nativeFocusHwnd = IntPtr.Zero;
            focusAnchorRect = new AnchorRect();
            if (owner == null || !owner.Live) return new NativeTopologyEvidence();
            return ReadNativeTopologyCore(owner.Process.Id, delegate { return owner.Live; },
                root, active, thread, isSamePublisher, out nativeFocusHwnd, out focusAnchorRect
#if NATIVE_FOCUS_TEST || QQLAB_PROBE
                , IntPtr.Zero
#endif
            );
        }

        private static NativeTopologyEvidence ReadNativeTopologyCore(
            int ownerPid, Func<bool> isAlive, IntPtr root, IntPtr active, uint thread,
            Func<int, bool> isSamePublisher, out IntPtr nativeFocusHwnd, out AnchorRect focusAnchorRect
#if NATIVE_FOCUS_TEST || QQLAB_PROBE
            , IntPtr fixtureFocusHwnd
#endif
            )
        {
            nativeFocusHwnd = IntPtr.Zero;
            focusAnchorRect = new AnchorRect();
            var ev = new NativeTopologyEvidence();
            try {
                if (ownerPid <= 0 || !isAlive() || root == IntPtr.Zero || active == IntPtr.Zero) return ev;
                int rootPid;
                uint rootThread = GetWindowThreadProcessId(root, out rootPid);
                if (rootThread == 0 || rootPid != ownerPid) return ev;
                if (thread == 0) thread = rootThread;
                if (thread != rootThread) return ev;

                ev.Evaluated = true;
                ev.ActiveEqualsRoot = (active == root);
                IntPtr activeGaRoot = GetAncestor(active, GaRoot);
                ev.ActiveRootMatches = ev.ActiveEqualsRoot || (activeGaRoot == root);
                uint activeStyle = GetWindowLongW(active, GwlStyle);
                ev.ActiveHasWsChild = (activeStyle & WsChild) != 0;
                ev.ActiveHasWsPopup = (activeStyle & WsPopup) != 0;
                ev.ActiveHasOwner = GetWindow(active, GwOwner) != IntPtr.Zero;
                ev.IsWin32Child = !ev.ActiveEqualsRoot && IsChild(root, active) && ev.ActiveHasWsChild;
                ev.GaParentMatchesRoot = !ev.ActiveEqualsRoot && (GetAncestor(active, GaParent) == root);
                ev.GaRootOwnerMatchesRoot = (GetAncestor(active, GaRootOwner) == root);

                // Diagnostic GetGUIThreadInfo runs whenever owner is live, ActiveRootMatches, and PID/thread match,
                // even if Active != Root or !IsWin32Child (e.g. reparented WS_POPUP).
                int activePid;
                uint activeThread = GetWindowThreadProcessId(active, out activePid);
                if (isAlive() && ev.ActiveRootMatches && activePid == ownerPid && activeThread == thread) {
                    var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf(typeof(GuiThreadInfo)) };
                    if (GetGUIThreadInfo(thread, ref info)) {
                        ev.GuiThreadInfoOk = true;
                        IntPtr focus = info.Focus;
#if NATIVE_FOCUS_TEST || QQLAB_PROBE
                        if (fixtureFocusHwnd != IntPtr.Zero) focus = fixtureFocusHwnd;
#endif

                        // Extract ONLY booleans from caret state and rect — never coordinates.
                        ev.HasCaret = (info.Caret != IntPtr.Zero);
                        ev.CaretBlinking = (info.Flags & GuiCaretBlinking) != 0;
                        ev.CaretMatchesFocusHwnd = (info.Caret != IntPtr.Zero && info.Caret == focus);
                        ev.CaretRectNonEmpty = (info.Right > info.Left) || (info.Bottom > info.Top);

                        if (focus == IntPtr.Zero) {
                            ev.FocusRelation = FocusHwndRelation.None;
                        } else {
                            int focusPid;
                            uint focusThread = GetWindowThreadProcessId(focus, out focusPid);
                            if (focusThread == 0 || focusPid <= 0) {
                                ev.FocusRelation = FocusHwndRelation.Unknown;
                            } else if (focus == root) {
                                ev.FocusRelation = FocusHwndRelation.EqualsRoot;
                            } else if (focus == active) {
                                ev.FocusRelation = FocusHwndRelation.EqualsActive;
                            } else if (focusPid != ownerPid) {
                                ev.FocusRelation = FocusHwndRelation.ForeignPid;
                            } else if (IsChild(root, focus) || GetAncestor(focus, GaRoot) == root) {
                                ev.FocusRelation = FocusHwndRelation.ChildOfRoot;
                            } else {
                                ev.FocusRelation = FocusHwndRelation.SamePidOther;
                            }

                            bool trustedFocus = (focusPid == ownerPid) ||
                                (focusPid > 0 && isSamePublisher != null && isSamePublisher(focusPid));
                            if (trustedFocus && isAlive()) {
                                nativeFocusHwnd = focus;
                                ev.FocusClass = ReadClassCategory(focus);
                                ev.FocusVisible = IsWindowVisible(focus);
                                ev.FocusEnabled = IsWindowEnabled(focus) && IsWindowEnabled(root);
                                uint fStyle = GetWindowLongW(focus, GwlStyle);
                                ev.FocusReadOnly = (ev.FocusClass == WinClassCategory.Edit) && ((fStyle & EsReadOnly) != 0);
                                ev.FocusSingleLinePasswordEdit =
                                    (ev.FocusClass == WinClassCategory.Edit) &&
                                    ((fStyle & WsChild) != 0) &&
                                    ((fStyle & EsMultiline) == 0) &&
                                    ((fStyle & EsPassword) != 0);
                                ev.FocusReparentedSingleLinePasswordEdit =
                                    (ev.FocusClass == WinClassCategory.Edit) &&
                                    ((fStyle & EsMultiline) == 0) &&
                                    ((fStyle & EsPassword) != 0) &&
                                    !ev.ActiveEqualsRoot &&
                                    ev.ActiveRootMatches &&
                                    ev.GaParentMatchesRoot &&
                                    !ev.ActiveHasWsChild &&
                                    !ev.ActiveHasWsPopup &&
                                    ev.FocusRelation == FocusHwndRelation.EqualsActive;
                                if (ev.FocusVisible &&
                                    (ev.FocusReparentedSingleLinePasswordEdit || ev.FocusSingleLinePasswordEdit)) {
                                    WinRect wr;
                                    if (GetWindowRect(focus, out wr)) {
                                        var candidate = new AnchorRect {
                                            Left = wr.Left, Top = wr.Top, Right = wr.Right, Bottom = wr.Bottom
                                        };
                                        if (candidate.IsValid) focusAnchorRect = candidate;
                                    }
                                }
                            }
                        }
                    }
                }

                // Bounded EnumChildWindows(root) (max 64) with strict allowlist class mapping.
                IntPtr capturedFocus = nativeFocusHwnd;
                int seen = 0;
                ChildWindowCallback callback = delegate(IntPtr child, IntPtr ignored) {
                    if (!isAlive()) return false;
                    if (seen >= MaxChildEnum) {
                        ev.ChildEnumTruncated = true;
                        return false;
                    }
                    seen++;
                    int cpid;
                    if (GetWindowThreadProcessId(child, out cpid) == 0 || cpid <= 0) return true;
                    bool vis = IsWindowVisible(child);
                    if (vis) ev.VisibleChildHwnds++;
                    bool samePid = (cpid == ownerPid);
                    bool samePub = !samePid && isSamePublisher != null && isSamePublisher(cpid);
                    if (samePid) ev.SamePidChildHwnds++;
                    else if (samePub) ev.SamePublisherForeignPidHwnds++;
                    else ev.OtherPidChildHwnds++;

                    if (samePid || samePub) {
                        if (capturedFocus != IntPtr.Zero && child == capturedFocus) {
                            ev.FocusEnumeratedAsChildOfRoot = true;
                        }
                        WinClassCategory cls = ReadClassCategory(child);
                        if (cls == WinClassCategory.Edit && vis) {
                            ev.VisibleEditChildHwnds++;
                            uint cStyle = GetWindowLongW(child, GwlStyle);
                            if ((cStyle & EsMultiline) == 0 && (cStyle & EsPassword) != 0)
                                ev.VisiblePasswordEditChildHwnds++;
                        } else if (cls == WinClassCategory.ChromeRenderWidgetHost) {
                            ev.ChromeRenderChildHwnds++;
                        } else if (cls == WinClassCategory.Other) {
                            ev.CustomChildHwnds++;
                        }
                    }
                    return true;
                };
                bool enumRes = EnumChildWindows(root, callback, IntPtr.Zero);
                ev.ChildEnumOk = (enumRes || ev.ChildEnumTruncated) && isAlive() && IsWindow(root);
            } catch (Exception) {
                // Swallow provider/Win32 exceptions to prevent leaking paths or details.
            }
            return ev;
        }

        private static IProbeUia CreateUiaClient()
        {
            try {
                return (IProbeUia)Activator.CreateInstance(Type.GetTypeFromCLSID(
                    new Guid("E22AD333-B25F-460C-83D0-0581107395C9"), true));
            } catch (Exception) {
                return (IProbeUia)Activator.CreateInstance(Type.GetTypeFromCLSID(
                    new Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E"), true));
            }
        }

        private static bool SameRuntimeId(int[] a, int[] b)
        {
            if (a == null || b == null || a.Length != b.Length || a.Length == 0) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static bool ContainsRuntimeId(List<int[]> list, int[] id)
        {
            if (id == null || id.Length == 0) return false;
            for (int i = 0; i < list.Count; i++) if (SameRuntimeId(list[i], id)) return true;
            return false;
        }

        private static NodeRole RoleFromControlType(int? kind, bool isRoot)
        {
            if (isRoot) return NodeRole.Root;
            switch (kind) {
                case 50000: return NodeRole.Button;
                case 50004: return NodeRole.Edit;
                case 50025: return NodeRole.Custom;
                case 50026: return NodeRole.Group;
                case 50030: return NodeRole.Document;
                case 50032: return NodeRole.Window;
                case 50033: return NodeRole.Pane;
                case null: return NodeRole.Unknown;
                default: return NodeRole.Other;
            }
        }

        private static void TryReadTextPattern2Caret(IProbeNode node, out bool? available, out bool? isActive)
        {
            available = null;
            isActive = null;
            if (node == null) return;
            try {
                bool? avail = node.GetCurrentPropertyValueEx(PropIsTextPattern2Available, false) as bool?;
                available = avail;
                if (avail != true) return;
                object patObj = null;
                IntPtr rangePtr = IntPtr.Zero;
                try {
                    int hr = node.GetCurrentPattern(PatternTextPattern2, out patObj);
                    if (hr != 0 || patObj == null) return;
                    var tp2 = patObj as IProbeTextPattern2;
                    if (tp2 == null) return;
                    int activeFlag = 0;
                    int hrCaret = tp2.GetCaretRange(out activeFlag, out rangePtr);
                    if (hrCaret == 0) isActive = (activeFlag != 0);
                } finally {
                    // Release immediately without ever wrapping or calling GetText.
                    if (rangePtr != IntPtr.Zero) Marshal.Release(rangePtr);
                    if (patObj != null && Marshal.IsComObject(patObj)) Marshal.ReleaseComObject(patObj);
                }
            } catch (Exception) {
                // Provider unavailable.
            }
        }

        private static void CheckParentVisibilityMissing(
            IProbeUia uia, IProbeWalker walker, IProbeNode rootNode, IProbeNode target,
            Identity owner, DeepUiaEvidence ev)
        {
            try {
                IProbeNode cur = target;
                for (int i = 0; i < MaxAncestorSteps; i++) {
                    if (!owner.Live || cur == null) return;
                    if (uia.CompareElements(cur, rootNode)) return;
                    IProbeNode parent = walker.GetParentElement(cur);
                    if (parent == null) return;
                    bool isRoot = uia.CompareElements(parent, rootNode);
                    if (!isRoot) {
                        bool? off = parent.GetCurrentPropertyValueEx(PropIsOffscreen, true) as bool?;
                        if (!off.HasValue) ev.ParentVisibilityMissing = true;
                    } else {
                        return;
                    }
                    cur = parent;
                }
            } catch (Exception) { }
        }

        private static void RecordForeignPid(
            int pid, int[] rid, List<int[]> seenForeignRids,
            Func<int, bool> isSamePublisher, DeepUiaEvidence ev)
        {
            if (rid != null && rid.Length > 0) {
                if (ContainsRuntimeId(seenForeignRids, rid)) return;
                if (seenForeignRids.Count < MaxFindAll) seenForeignRids.Add(rid);
            }
            ev.ForeignPidCount++;
            if (isSamePublisher != null && isSamePublisher(pid)) ev.SamePublisherForeignPidCount++;
            else ev.OtherForeignPidCount++;
        }

        private static void WalkDescendants(
            IProbeWalker walker, Identity owner, IntPtr rootHwnd, HashSet<int> familyPids,
            Func<int, bool> isSamePublisher, IProbeNode parent, int depth,
            List<int[]> visitedRids, List<int[]> seenForeignRids, HashSet<int> distinctHwnds,
            DeepUiaEvidence ev, bool countDocuments)
        {
            if (!owner.Live || parent == null) return;
            IProbeNode child = null;
            try { child = walker.GetFirstChildElement(parent); }
            catch (Exception) { return; }

            while (child != null) {
                if (!owner.Live) return;
                if (depth > MaxWalkDepth) {
                    ev.HitDepthLimit = true;
                    return;
                }
                if (ev.NodesVisited >= MaxWalkNodes) {
                    ev.HitNodeLimit = true;
                    return;
                }

                int[] rid = null;
                try { rid = child.GetRuntimeId(); } catch (Exception) { }
                if (rid != null && rid.Length > 0 && ContainsRuntimeId(visitedRids, rid)) {
                    try { child = walker.GetNextSiblingElement(child); } catch (Exception) { return; }
                    continue;
                }
                if (rid != null && rid.Length > 0) visitedRids.Add(rid);

                ev.NodesVisited++;
                if (depth > ev.MaxDepthReached) ev.MaxDepthReached = depth;

                int cpid = 0;
                try { TryToInt(child.GetCurrentPropertyValueEx(PropProcessId, true), out cpid); }
                catch (Exception) { cpid = 0; }

                if (cpid > 0 && !familyPids.Contains(cpid)) {
                    RecordForeignPid(cpid, rid, seenForeignRids, isSamePublisher, ev);
                    try { child = walker.GetNextSiblingElement(child); } catch (Exception) { return; }
                    continue;
                }

                try {
                    int? ct = child.GetCurrentPropertyValueEx(PropControlType, true) as int?;
                    if (ct == 50004) ev.EditCount++;
                    else if (ct == 50026) ev.GroupCount++;
                    else if (ct == 50033) ev.PaneCount++;
                    else if (ct == 50025) ev.CustomCount++;
                    else if (ct == 50030) { if (countDocuments) ev.DocumentCount++; }
                    else if (ct == 50020) ev.TextCount++;
                    else if (ct == 50000) ev.ButtonCount++;
                    else ev.OtherCount++;

                    bool? isPw = child.GetCurrentPropertyValueEx(PropIsPassword, true) as bool?;
                    if (ct == 50004 && isPw == true) ev.ProtectedEditCount++;

                    bool? legAvail = child.GetCurrentPropertyValueEx(PropIsLegacyAvailable, true) as bool?;
                    if (legAvail == true) {
                        uint st;
                        if (TryToUInt(child.GetCurrentPropertyValueEx(PropLegacyState, true), out st) &&
                            (st & StateProtected) != 0)
                            ev.LegacyProtectedCount++;
                    }

                    bool? isCtrl = child.GetCurrentPropertyValueEx(PropIsControlElement, true) as bool?;
                    if (isCtrl == false) ev.NonControlElementCount++;

                    int nh;
                    if (TryToInt(child.GetCurrentPropertyValueEx(PropNativeWindowHandle, true), out nh) &&
                        nh != 0 && nh != rootHwnd.ToInt32())
                        distinctHwnds.Add(nh);

                    string fwRaw = child.GetCurrentPropertyValueEx(PropFrameworkId, true) as string;
                    ev.DescendantFrameworks |= ProbeMappers.ToFrameworkFlag(ProbeMappers.MapFramework(fwRaw));

                    object ariaRaw = child.GetCurrentPropertyValueEx(PropAriaRole, true);
                    AriaRoleCategory ariaCat = ProbeMappers.MapAriaRoleObject(ariaRaw);
                    if (ariaCat != AriaRoleCategory.None && ariaCat != AriaRoleCategory.Unknown)
                        ev.DescendantAriaRoles |= ProbeMappers.ToAriaRoleFlag(ariaCat);
                } catch (Exception) { }

                WalkDescendants(walker, owner, rootHwnd, familyPids, isSamePublisher, child, depth + 1,
                    visitedRids, seenForeignRids, distinctHwnds, ev, countDocuments);
                if (ev.HitNodeLimit) return;

                try { child = walker.GetNextSiblingElement(child); }
                catch (Exception) { return; }
            }
        }

        private static IProbeCacheRequest BuildProbeCache(IProbeUia uia, IProbeFilter treeFilter)
        {
            var cache = uia.CreateCacheRequest();
            foreach (int prop in new[] {
                PropProcessId, PropControlType, PropHasKeyboardFocus, PropIsKeyboardFocusable,
                PropIsEnabled, PropIsControlElement, PropIsPassword, PropNativeWindowHandle,
                PropIsOffscreen, PropIsLegacyAvailable
            }) {
                cache.AddProperty(prop);
            }
            if (treeFilter != null) cache.SetTreeFilter(treeFilter);
            return cache;
        }

        internal static DeepUiaEvidence ReadDeepUia(
            Identity owner, IList<Identity> family, IntPtr root, IntPtr active,
            Func<int, bool> isSamePublisher, out CaretAndMsaaEvidence textCaretInfo)
        {
            AnchorRect ignoredAnchor;
            return ReadDeepUia(owner, family, root, active, isSamePublisher, out textCaretInfo, out ignoredAnchor);
        }

        internal static DeepUiaEvidence ReadDeepUia(
            Identity owner, IList<Identity> family, IntPtr root, IntPtr active,
            Func<int, bool> isSamePublisher, out CaretAndMsaaEvidence textCaretInfo,
            out AnchorRect focusedAnchorRect)
        {
            textCaretInfo = new CaretAndMsaaEvidence();
            focusedAnchorRect = new AnchorRect();
            var ev = new DeepUiaEvidence();
            try {
                if (owner == null || !owner.Live || root == IntPtr.Zero) return ev;
                var uia = CreateUiaClient();
                IProbeNode rootNode = uia.ElementFromHandle(root);
                if (rootNode == null || !owner.Live) return ev;

                int rootPid;
                if (!TryToInt(rootNode.GetCurrentPropertyValueEx(PropProcessId, true), out rootPid) ||
                    rootPid != owner.Process.Id) return ev;
                int rootHwndVal;
                if (!TryToInt(rootNode.GetCurrentPropertyValueEx(PropNativeWindowHandle, true), out rootHwndVal) ||
                    rootHwndVal != root.ToInt32()) return ev;

                var familyPids = new HashSet<int>();
                familyPids.Add(owner.Process.Id);
                if (family != null) {
                    foreach (var peer in family) {
                        if (peer != null && owner.SameFamily(peer)) familyPids.Add(peer.Process.Id);
                    }
                }

                ev.Evaluated = true;

                // Broad non-content scope without filtering by ProcessId so foreign PIDs are observed and counted.
                IProbeFilter scope = uia.CreateOrCondition(
                    uia.CreatePropertyCondition(PropControlType, 50004),
                    uia.CreatePropertyCondition(PropControlType, 50030));
                scope = uia.CreateOrCondition(scope, uia.CreatePropertyCondition(PropIsPassword, true));
                scope = uia.CreateOrCondition(scope, uia.CreatePropertyCondition(PropHasKeyboardFocus, true));

                // 1) ControlView pass
                IProbeFilter ctrlCond = uia.ControlViewCondition();
                IProbeCacheRequest ctrlCache = BuildProbeCache(uia, ctrlCond);
                IProbeResults ctrlNodes = rootNode.FindAllBuildCache(
                    (int)TreeScope.Subtree, uia.CreateAndCondition(ctrlCond, scope), ctrlCache);
                int ctrlCount = ctrlNodes != null ? ctrlNodes.Length() : 0;
                if (ctrlCount > MaxFindAll) { ev.TreeQueryTruncated = true; ctrlCount = MaxFindAll; }
                for (int i = 0; i < ctrlCount; i++) {
                    if (!owner.Live) return ev;
                    IProbeNode node = ctrlNodes.GetElement(i);
                    int pid;
                    if (!TryToInt(node.GetCachedPropertyValueEx(PropProcessId, true), out pid) || pid <= 0) continue;
                    if (!familyPids.Contains(pid)) continue;
                    int? ct = node.GetCachedPropertyValueEx(PropControlType, true) as int?;
                    bool? isPw = node.GetCachedPropertyValueEx(PropIsPassword, true) as bool?;
                    bool? offscreen = node.GetCachedPropertyValueEx(PropIsOffscreen, true) as bool?;
                    if (ct == 50004) ev.ControlViewEditCount++;
                    if (isPw == true) ev.ControlViewPasswordCount++;
                    if (ct == 50030 && offscreen == false) ev.DocumentCount++;
                }

                // 2) RawView pass
                IProbeFilter rawCond = uia.RawViewCondition();
                IProbeCacheRequest rawCache = BuildProbeCache(uia, rawCond);
                IProbeResults rawNodes = rootNode.FindAllBuildCache(
                    (int)TreeScope.Subtree, uia.CreateAndCondition(rawCond, scope), rawCache);
                int rawCount = rawNodes != null ? rawNodes.Length() : 0;
                if (rawCount > MaxFindAll) { ev.TreeQueryTruncated = true; rawCount = MaxFindAll; }

                var focusedNonRoot = new List<IProbeNode>();
                IProbeNode focusedRoot = null;
                IProbeNode docNode = null;
                var seenForeignRids = new List<int[]>();

                for (int i = 0; i < rawCount; i++) {
                    if (!owner.Live) return ev;
                    IProbeNode node = rawNodes.GetElement(i);
                    int pid;
                    if (!TryToInt(node.GetCachedPropertyValueEx(PropProcessId, true), out pid) || pid <= 0) continue;
                    if (!familyPids.Contains(pid)) {
                        ev.RawViewForeignPidCount++;
                        int[] fRid = null;
                        try { fRid = node.GetRuntimeId(); } catch (Exception) { }
                        RecordForeignPid(pid, fRid, seenForeignRids, isSamePublisher, ev);
                        continue;
                    }

                    int? ct = node.GetCachedPropertyValueEx(PropControlType, true) as int?;
                    bool? isPw = node.GetCachedPropertyValueEx(PropIsPassword, true) as bool?;
                    bool? isCtrl = node.GetCachedPropertyValueEx(PropIsControlElement, true) as bool?;
                    bool? hasFocus = node.GetCachedPropertyValueEx(PropHasKeyboardFocus, true) as bool?;
                    bool? offscreen = node.GetCachedPropertyValueEx(PropIsOffscreen, true) as bool?;

                    if (ct == 50004) {
                        ev.RawViewEditCount++;
                        if (isCtrl == false) ev.RawViewNonControlEditCount++;
                    }
                    if (isPw == true) ev.RawViewPasswordCount++;

                    if (docNode == null && ct == 50030 && offscreen == false) docNode = node;

                    if (hasFocus == true) {
                        bool isRoot = uia.CompareElements(rootNode, node);
                        if (isRoot) {
                            focusedRoot = node;
                        } else {
                            bool dup = false;
                            for (int j = 0; j < focusedNonRoot.Count; j++) {
                                if (uia.CompareElements(focusedNonRoot[j], node)) { dup = true; break; }
                            }
                            if (!dup && focusedNonRoot.Count < 16) focusedNonRoot.Add(node);
                        }
                    }
                }

                // Document TextPattern2 check
                if (docNode != null && owner.Live) {
                    bool? docTp2Avail, docCaretActive;
                    TryReadTextPattern2Caret(docNode, out docTp2Avail, out docCaretActive);
                    textCaretInfo.DocumentTextPattern2Available = docTp2Avail;
                    textCaretInfo.DocumentTextCaretActive = docCaretActive;
                }

                // Focused element inspection (distinguish root co-focus from non-root focused elements).
                ev.RootAlsoFocused = (focusedRoot != null);
                ev.NonRootFocusedCount = focusedNonRoot.Count;
                IProbeNode focusedTarget = null;
                bool targetIsRoot = false;
                if (focusedNonRoot.Count > 1) {
                    ev.FocusedCount = focusedNonRoot.Count;
                    ev.HasFocusConflict = true;
                } else if (focusedNonRoot.Count == 1) {
                    ev.FocusedCount = 1;
                    focusedTarget = focusedNonRoot[0];
                } else if (focusedRoot != null) {
                    ev.FocusedCount = 1;
                    focusedTarget = focusedRoot;
                    targetIsRoot = true;
                }

                if (focusedTarget != null && owner.Live) {
                    int? fCt = focusedTarget.GetCurrentPropertyValueEx(PropControlType, true) as int?;
                    ev.FocusedRole = RoleFromControlType(fCt, targetIsRoot);
                    bool? fOff = focusedTarget.GetCurrentPropertyValueEx(PropIsOffscreen, true) as bool?;
                    bool? fEn = focusedTarget.GetCurrentPropertyValueEx(PropIsEnabled, true) as bool?;
                    bool? fFoc = focusedTarget.GetCurrentPropertyValueEx(PropIsKeyboardFocusable, true) as bool?;
                    ev.FocusedVisible = (fOff == false);
                    ev.FocusedEnabled = (fEn == true);
                    ev.FocusedFocusable = (fFoc == true);
                    ev.FocusedUiaIsPassword = focusedTarget.GetCurrentPropertyValueEx(PropIsPassword, true) as bool?;
                    ev.FocusedIsControlElement = focusedTarget.GetCurrentPropertyValueEx(PropIsControlElement, true) as bool?;

                    // Strictly in-memory anchor rect ONLY for the single non-root focused visible Edit or Group.
                    // A focused Group never upgrades Layer 3 or PairedAccountEdit; its rect is only used as a visual
                    // anchor fallback after ConfirmedReparentedNativePasswordEdit passes and nativeAnchor is off-screen.
                    if (ev.NonRootFocusedCount == 1 &&
                        (ev.FocusedRole == NodeRole.Edit || ev.FocusedRole == NodeRole.Group) &&
                        ev.FocusedVisible) {
                        try {
                            double[] box = focusedTarget.GetCurrentPropertyValueEx(PropBoundingRectangle, true) as double[];
                            if (box != null && box.Length == 4 &&
                                !Double.IsNaN(box[0]) && !Double.IsInfinity(box[0]) &&
                                !Double.IsNaN(box[1]) && !Double.IsInfinity(box[1]) &&
                                !Double.IsNaN(box[2]) && !Double.IsInfinity(box[2]) &&
                                !Double.IsNaN(box[3]) && !Double.IsInfinity(box[3]) &&
                                box[0] >= -32768.0 && box[0] <= 32768.0 &&
                                box[1] >= -32768.0 && box[1] <= 32768.0 &&
                                box[2] > 0.0 && box[2] <= 10000.0 &&
                                box[3] > 0.0 && box[3] <= 10000.0) {
                                int left = (int)Math.Round(box[0]);
                                int top = (int)Math.Round(box[1]);
                                int width = (int)Math.Round(box[2]);
                                int height = (int)Math.Round(box[3]);
                                var candidate = new AnchorRect {
                                    Left = left, Top = top, Right = left + width, Bottom = top + height
                                };
                                if (candidate.IsValid) focusedAnchorRect = candidate;
                            }
                        } catch (Exception) { }
                    }

                    string fwRaw = focusedTarget.GetCurrentPropertyValueEx(PropFrameworkId, true) as string;
                    ev.FocusedFramework = ProbeMappers.MapFramework(fwRaw);
                    object ariaRaw = focusedTarget.GetCurrentPropertyValueEx(PropAriaRole, true);
                    ev.FocusedAriaRole = ProbeMappers.MapAriaRoleObject(ariaRaw);

                    int fHwnd;
                    ev.FocusedHasDistinctNativeHwnd =
                        TryToInt(focusedTarget.GetCurrentPropertyValueEx(PropNativeWindowHandle, true), out fHwnd) &&
                        fHwnd != 0 && fHwnd != root.ToInt32();

                    bool? fLegAvail = focusedTarget.GetCurrentPropertyValueEx(PropIsLegacyAvailable, true) as bool?;
                    if (fLegAvail == true) {
                        uint st;
                        if (TryToUInt(focusedTarget.GetCurrentPropertyValueEx(PropLegacyState, true), out st)) {
                            ev.FocusedLegacyStateAvailable = true;
                            ev.FocusedLegacyUnavailable = (st & StateUnavailable) != 0;
                            ev.FocusedLegacyFocused = (st & StateFocused) != 0;
                            ev.FocusedLegacyReadOnly = (st & StateReadOnly) != 0;
                            ev.FocusedLegacyInvisible = (st & StateInvisible) != 0;
                            ev.FocusedLegacyOffscreen = (st & StateOffscreen) != 0;
                            ev.FocusedLegacyFocusable = (st & StateFocusable) != 0;
                            ev.FocusedLegacyProtected = (st & StateProtected) != 0;
                        }
                    }

                    bool? fTp2Avail, fCaretActive;
                    TryReadTextPattern2Caret(focusedTarget, out fTp2Avail, out fCaretActive);
                    textCaretInfo.FocusedTextPattern2Available = fTp2Avail;
                    textCaretInfo.FocusedTextCaretActive = fCaretActive;

                    IProbeWalker walker = uia.RawViewWalker();
                    CheckParentVisibilityMissing(uia, walker, rootNode, focusedTarget, owner, ev);

                    // Deep RawView walk up to depth 8, max 64 nodes for focused Group (even if parent visibility missing!).
                    if (ev.FocusedRole == NodeRole.Group) {
                        var visitedRids = new List<int[]>();
                        var distinctHwnds = new HashSet<int>();
                        int[] hostRid = null;
                        try { hostRid = focusedTarget.GetRuntimeId(); } catch (Exception) { }
                        if (hostRid != null && hostRid.Length > 0) visitedRids.Add(hostRid);
                        WalkDescendants(walker, owner, root, familyPids, isSamePublisher, focusedTarget, 1,
                            visitedRids, seenForeignRids, distinctHwnds, ev, false);
                        ev.DistinctNativeHwndCount = distinctHwnds.Count;
                        ev.ReachedLeafOnly = !ev.HitDepthLimit && !ev.HitNodeLimit;
                    }
                }
            } catch (Exception) {
                // Never leak COM exception details.
            }
            return ev;
        }

        private static List<IntPtr> UniqueHwnds(IntPtr a, IntPtr b, IntPtr c)
        {
            var list = new List<IntPtr>(3);
            if (a != IntPtr.Zero) list.Add(a);
            if (b != IntPtr.Zero && !list.Contains(b)) list.Add(b);
            if (c != IntPtr.Zero && !list.Contains(c)) list.Add(c);
            return list;
        }

        internal static void ReadMsaa(IntPtr root, IntPtr active, IntPtr nativeFocus, CaretAndMsaaEvidence target)
        {
            if (target == null) return;
            var candidates = UniqueHwnds(nativeFocus, active, root);

            // 1) OBJID_CARET (-8)
            target.MsaaCaretChecked = true;
            for (int i = 0; i < candidates.Count; i++) {
                object accObj = null;
                try {
                    Guid iid = IidIAccessible;
                    int hr = AccessibleObjectFromWindow(candidates[i], ObjIdCaret, ref iid, out accObj);
                    if (hr == 0 && accObj != null) {
                        var acc = accObj as IProbeAccessible;
                        if (acc != null) {
                            target.MsaaCaretPresent = true;
                            object stateObj;
                            if (acc.get_accState(0, out stateObj) >= 0) {
                                uint st;
                                if (TryToUInt(stateObj, out st)) {
                                    bool vis = ((st & StateInvisible) == 0 && (st & StateOffscreen) == 0);
                                    if (vis || !target.MsaaCaretVisible.HasValue) target.MsaaCaretVisible = vis;
                                    if (vis) break;
                                }
                            }
                        }
                    }
                } catch (Exception) { }
                finally {
                    if (accObj != null && Marshal.IsComObject(accObj)) Marshal.ReleaseComObject(accObj);
                }
            }

            // 2) OBJID_CLIENT (-4) -> get_accFocus -> get_accRole & get_accState ONLY (never accName/Value/Desc/Location)
            target.MsaaClientChecked = true;
            for (int i = 0; i < candidates.Count; i++) {
                object rootAccObj = null;
                try {
                    Guid iid = IidIAccessible;
                    int hr = AccessibleObjectFromWindow(candidates[i], ObjIdClient, ref iid, out rootAccObj);
                    if (hr != 0 || rootAccObj == null) continue;
                    var curAcc = rootAccObj as IProbeAccessible;
                    if (curAcc == null) continue;

                    object ownedToRelease = null;
                    try {
                        for (int hop = 0; hop < 8; hop++) {
                            object focusVar;
                            int fhr = curAcc.get_accFocus(out focusVar);
                            if (fhr < 0 || focusVar == null) break;

                            int childId;
                            if (TryToInt(focusVar, out childId)) {
                                target.MsaaFocusPresent = true;
                                object roleVar;
                                if (curAcc.get_accRole(childId, out roleVar) >= 0) {
                                    int roleNum;
                                    target.MsaaFocusRole = TryToInt(roleVar, out roleNum)
                                        ? ProbeMappers.MapMsaaRole(roleNum)
                                        : MsaaRoleCategory.Unknown;
                                }
                                object stateVar;
                                if (curAcc.get_accState(childId, out stateVar) >= 0) {
                                    uint st;
                                    if (TryToUInt(stateVar, out st)) {
                                        target.MsaaFocusProtected = (st & StateProtected) != 0;
                                        target.MsaaFocusFocused = (st & StateFocused) != 0;
                                        target.MsaaFocusReadOnly = (st & StateReadOnly) != 0;
                                    }
                                }
                                break;
                            }

                            if (Marshal.IsComObject(focusVar)) {
                                var nextAcc = focusVar as IProbeAccessible;
                                if (nextAcc == null) {
                                    Marshal.ReleaseComObject(focusVar);
                                    break;
                                }
                                if (ownedToRelease != null && Marshal.IsComObject(ownedToRelease))
                                    Marshal.ReleaseComObject(ownedToRelease);
                                ownedToRelease = focusVar;
                                curAcc = nextAcc;
                                continue;
                            }
                            break;
                        }
                    } finally {
                        if (ownedToRelease != null && Marshal.IsComObject(ownedToRelease))
                            Marshal.ReleaseComObject(ownedToRelease);
                    }

                    if (target.MsaaFocusPresent) break;
                } catch (Exception) { }
                finally {
                    if (rootAccObj != null && Marshal.IsComObject(rootAccObj)) Marshal.ReleaseComObject(rootAccObj);
                }
            }
        }

        internal static ImeEvidence ReadIme(IntPtr targetHwnd)
        {
            var ev = new ImeEvidence { Checked = true, ConversionMode = ImeModeCategory.Unknown };
            if (targetHwnd == IntPtr.Zero) return ev;
            try {
                IntPtr imeWnd = ImmGetDefaultIMEWnd(targetHwnd);
                if (imeWnd == IntPtr.Zero) {
                    ev.ImeWndPresent = false;
                    ev.ConversionMode = ImeModeCategory.Unavailable;
                    return ev;
                }
                ev.ImeWndPresent = true;
                IntPtr openRes;
                if (SendMessageTimeoutW(imeWnd, WmImeControl, new IntPtr(ImcGetOpenStatus), IntPtr.Zero,
                    SmtoAbortIfHung, 100, out openRes) != IntPtr.Zero) {
                    ev.OpenStatus = (openRes != IntPtr.Zero);
                }
                IntPtr modeRes;
                if (SendMessageTimeoutW(imeWnd, WmImeControl, new IntPtr(ImcGetConversionMode), IntPtr.Zero,
                    SmtoAbortIfHung, 100, out modeRes) != IntPtr.Zero) {
                    long mode = modeRes.ToInt64();
                    ev.ConversionMode = (mode & ImeCmodeNative) != 0
                        ? ImeModeCategory.Native
                        : ImeModeCategory.Alphanumeric;
                }
            } catch (Exception) { }
            return ev;
        }

#if NATIVE_FOCUS_TEST || QQLAB_PROBE
        internal static NativeTopologyEvidence ReadNativeTopologyFixtureFocus(
            int ownerPid, IntPtr root, IntPtr active, IntPtr fixtureFocusHwnd, uint thread, Func<int, bool> isSamePublisher)
        {
            IntPtr ignored;
            AnchorRect ignoredRect;
            return ReadNativeTopologyCore(ownerPid, delegate { return true; },
                root, active, thread, isSamePublisher, out ignored, out ignoredRect, fixtureFocusHwnd);
        }
#endif

#if NATIVE_FOCUS_TEST
        internal static NativeTopologyEvidence ReadNativeTopologyFixture(
            int ownerPid, IntPtr root, IntPtr active, uint thread, Func<int, bool> isSamePublisher)
        {
            IntPtr ignored;
            AnchorRect ignoredRect;
            return ReadNativeTopologyCore(ownerPid, delegate { return true; },
                root, active, thread, isSamePublisher, out ignored, out ignoredRect, IntPtr.Zero);
        }

        // Offline fixture helper: runs ReadDeepUia plus deep RawView walks on direct Group children
        // of an inactive local WPF window (so zero foreground stealing is needed).
        internal static void ReadDeepUiaFixture(
            Identity owner, IntPtr root, out DeepUiaEvidence summary,
            out CaretAndMsaaEvidence caretMsaa, out List<DeepUiaEvidence> groupWalks)
        {
            groupWalks = new List<DeepUiaEvidence>();
            summary = ReadDeepUia(owner, new[] { owner }, root, root, null, out caretMsaa);
            ReadMsaa(root, root, IntPtr.Zero, caretMsaa);
            try {
                var uia = CreateUiaClient();
                IProbeNode rootNode = uia.ElementFromHandle(root);
                if (rootNode == null || !owner.Live) return;
                IProbeWalker walker = uia.RawViewWalker();
                var familyPids = new HashSet<int> { owner.Process.Id };
                for (var child = walker.GetFirstChildElement(rootNode); child != null;
                     child = walker.GetNextSiblingElement(child)) {
                    int? ct = child.GetCurrentPropertyValueEx(PropControlType, true) as int?;
                    if (ct != 50026) continue;
                    var walkEv = new DeepUiaEvidence { Evaluated = true };
                    var visitedRids = new List<int[]>();
                    var seenForeign = new List<int[]>();
                    var distinctHwnds = new HashSet<int>();
                    int[] hostRid = null;
                    try { hostRid = child.GetRuntimeId(); } catch (Exception) { }
                    if (hostRid != null && hostRid.Length > 0) visitedRids.Add(hostRid);
                    WalkDescendants(walker, owner, root, familyPids, null, child, 1,
                        visitedRids, seenForeign, distinctHwnds, walkEv, true);
                    walkEv.DistinctNativeHwndCount = distinctHwnds.Count;
                    walkEv.ReachedLeafOnly = !walkEv.HitDepthLimit && !walkEv.HitNodeLimit;
                    // Also exercise TextPattern2 on the Group itself without error
                    bool? tp2Avail, tp2Active;
                    TryReadTextPattern2Caret(child, out tp2Avail, out tp2Active);
                    if (!caretMsaa.FocusedTextPattern2Available.HasValue)
                        caretMsaa.FocusedTextPattern2Available = tp2Avail;
                    if (!caretMsaa.FocusedTextCaretActive.HasValue)
                        caretMsaa.FocusedTextCaretActive = tp2Active;
                    groupWalks.Add(walkEv);
                }
            } catch (Exception) { }
        }
#endif
    }
}
