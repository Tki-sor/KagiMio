using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace FieldObserver
{
    // Strictly read-only, zero-write native compact popup preview for QQ 9.9.37.54395.
    // Display-only placeholder entries (no secrets). Never reads window titles, control names,
    // or field text, never logs coordinates, and never activates or writes to any external window.
    internal static class QQPickerPreviewApp
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool english = false;
            bool dark = false;
            if (args != null) {
                for (int i = 0; i < args.Length; i++) {
                    string arg = args[i];
                    if (String.Equals(arg, "--en", StringComparison.OrdinalIgnoreCase)) {
                        english = true;
                    } else if (String.Equals(arg, "--dark", StringComparison.OrdinalIgnoreCase)) {
                        dark = true;
                    } else {
                        return 2;
                    }
                }
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            var controller = new PreviewController(english, dark);
            app.Exit += delegate { controller.Dispose(); };
            return app.Run(controller.StatusWindow);
        }
    }

    internal struct DemoRow
    {
        public string AliasZh;
        public string AliasEn;
        public string Account;
    }

    internal enum PreviewStatusKind
    {
        Waiting,
        MatchedPassword,
        MatchedAccount,
        NotLoginOrUnfocused,
        VersionDrift,
        SimulatedPick
    }

    internal sealed class PreviewTheme
    {
        public Brush CardBackground;
        public Brush CardBorder;
        public Brush BadgeBackground;
        public Brush BadgeBorder;
        public Brush DividerBrush;
        public Brush PrimaryText;
        public Brush MutedText;
        public Brush HintText;
        public Brush AccentDot;
        public Brush PasswordDot;
        public Brush AccountDot;
        public Brush IdleDot;
        public Brush WarnDot;
        public Brush SuccessDot;
        public Brush RowHover;
        public Brush RowPressed;
        public Brush AvatarBackground;
        public Brush AvatarText;
        public Brush PillBackground;
        public Brush PillBorder;
        public Brush ButtonBackground;
        public Brush ButtonHover;
        public Brush ButtonPressed;
        public Brush ButtonBorder;
        public Brush CloseHover;
        public Brush CloseText;
        public Color ShadowColor;
        public double ShadowOpacity;

        public static readonly PreviewTheme Light = new PreviewTheme {
            CardBackground = BrushOf("#F8FBFF"),
            CardBorder = BrushOf("#BFD8F2"),
            BadgeBackground = BrushOf("#EEF6FF"),
            BadgeBorder = BrushOf("#D2E4F7"),
            DividerBrush = BrushOf("#DFECF8"),
            PrimaryText = BrushOf("#17273D"),
            MutedText = BrushOf("#556B85"),
            HintText = BrushOf("#6A7F99"),
            AccentDot = BrushOf("#5B7CFA"),
            PasswordDot = BrushOf("#6366F1"),
            AccountDot = BrushOf("#2B86F6"),
            IdleDot = BrushOf("#8FA5BE"),
            WarnDot = BrushOf("#D97706"),
            SuccessDot = BrushOf("#16A34A"),
            RowHover = BrushOf("#E6F2FF"),
            RowPressed = BrushOf("#D4E7FF"),
            AvatarBackground = BrushOf("#E7EFFF"),
            AvatarText = BrushOf("#335599"),
            PillBackground = BrushOf("#F1F6FD"),
            PillBorder = BrushOf("#D4E4F5"),
            ButtonBackground = BrushOf("#FFFFFF"),
            ButtonHover = BrushOf("#EAF3FF"),
            ButtonPressed = BrushOf("#DCEBFF"),
            ButtonBorder = BrushOf("#C6DAF0"),
            CloseHover = BrushOf("#FEECEC"),
            CloseText = BrushOf("#B42318"),
            ShadowColor = Color.FromRgb(41, 64, 116),
            ShadowOpacity = 0.18
        };

        public static readonly PreviewTheme Dark = new PreviewTheme {
            CardBackground = BrushOf("#1D2430"),
            CardBorder = BrushOf("#33445C"),
            BadgeBackground = BrushOf("#242E3E"),
            BadgeBorder = BrushOf("#364A66"),
            DividerBrush = BrushOf("#2C394E"),
            PrimaryText = BrushOf("#EEF4FC"),
            MutedText = BrushOf("#9AB0C9"),
            HintText = BrushOf("#8398B2"),
            AccentDot = BrushOf("#7C9BFF"),
            PasswordDot = BrushOf("#818CF8"),
            AccountDot = BrushOf("#60A5FA"),
            IdleDot = BrushOf("#6C8099"),
            WarnDot = BrushOf("#F59E0B"),
            SuccessDot = BrushOf("#34D399"),
            RowHover = BrushOf("#29374C"),
            RowPressed = BrushOf("#32445E"),
            AvatarBackground = BrushOf("#28364C"),
            AvatarText = BrushOf("#93C5FD"),
            PillBackground = BrushOf("#232C3B"),
            PillBorder = BrushOf("#354761"),
            ButtonBackground = BrushOf("#253042"),
            ButtonHover = BrushOf("#304058"),
            ButtonPressed = BrushOf("#3A4D6A"),
            ButtonBorder = BrushOf("#3B4F6B"),
            CloseHover = BrushOf("#4B252C"),
            CloseText = BrushOf("#FCA5A5"),
            ShadowColor = Color.FromRgb(0, 0, 0),
            ShadowOpacity = 0.42
        };

        private static Brush BrushOf(string hex)
        {
            var brush = (Brush)new BrushConverter().ConvertFromString(hex);
            if (brush != null && brush.CanFreeze) brush.Freeze();
            return brush;
        }
    }

    internal sealed class PreviewController : IDisposable
    {
        private static readonly DemoRow[] DemoRows = new[] {
            new DemoRow { AliasZh = "钥宫澪", AliasEn = "Kagimiya Mio", Account = "demo-mio@example.test" },
            new DemoRow { AliasZh = "星野空", AliasEn = "Hoshino Sora", Account = "demo-sora@example.test" },
            new DemoRow { AliasZh = "白川凛", AliasEn = "Shirakawa Rin", Account = "demo-rin@example.test" }
        };

        private readonly StatusBarWindow statusWindow;
        private readonly PreviewPopupWindow popupWindow;
        private readonly Dispatcher dispatcher;
        private readonly ManualResetEventSlim stopSignal = new ManualResetEventSlim(false);
        private readonly object stateLock = new object();
        private readonly int ownPid;
        private readonly int ownSession;
        private readonly Thread observerThread;

        private volatile bool running = true;
        private bool disposed;
        private bool english;
        private bool dark;

        // Shared suppression and UI state (guarded by stateLock).
        private bool hasSuppressed;
        private WindowKey suppressedWindow;
        private PairedFieldKind suppressedField;
        private int pickedRowIndex = -1;
        private long stateGeneration;

        // Latest UI-visible popup snapshot so theme/language toggles repaint seamlessly.
        private bool popupActive;
        private WindowKey activeWindow;
        private PairedFieldKind activeField;
        private AnchorRect activeAnchor;
        private PreviewStatusKind currentStatus = PreviewStatusKind.Waiting;

        public StatusBarWindow StatusWindow { get { return statusWindow; } }

        public PreviewController(bool englishMode, bool darkMode)
        {
            english = englishMode;
            dark = darkMode;
            using (var self = Process.GetCurrentProcess()) {
                ownPid = self.Id;
                ownSession = self.SessionId;
            }

            statusWindow = new StatusBarWindow(english, dark, ToggleTheme, ToggleLanguage, RequestExit);
            popupWindow = new PreviewPopupWindow(DemoRows, english, dark, HandleRowPicked);
            dispatcher = statusWindow.Dispatcher;
            statusWindow.Closed += delegate { StopObserverAndPopup(); };

            observerThread = new Thread(ObserverLoop) {
                IsBackground = true,
                Name = "KagiMioQQPreviewObserver"
            };
            observerThread.SetApartmentState(ApartmentState.MTA);
            observerThread.Start();
        }

        private void ToggleTheme()
        {
            dark = !dark;
            statusWindow.ApplySettings(english, dark, currentStatus, GetPickedAlias());
            popupWindow.ApplyAppearance(english, dark);
            if (popupActive && activeAnchor.IsValid) {
                popupWindow.Present(activeAnchor, activeField);
            }
        }

        private void ToggleLanguage()
        {
            english = !english;
            statusWindow.ApplySettings(english, dark, currentStatus, GetPickedAlias());
            popupWindow.ApplyAppearance(english, dark);
            if (popupActive && activeAnchor.IsValid) {
                popupWindow.Present(activeAnchor, activeField);
            }
        }

        private string GetPickedAlias()
        {
            int idx;
            lock (stateLock) idx = pickedRowIndex;
            if (idx < 0 || idx >= DemoRows.Length) return "";
            return english ? DemoRows[idx].AliasEn : DemoRows[idx].AliasZh;
        }

        private void RequestExit()
        {
            statusWindow.Close();
        }

        private void HandleRowPicked(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= DemoRows.Length) return;
            lock (stateLock) {
                if (popupActive) {
                    hasSuppressed = true;
                    suppressedWindow = activeWindow;
                    suppressedField = activeField;
                }
                pickedRowIndex = rowIndex;
                stateGeneration++;
            }
            popupActive = false;
            popupWindow.HidePopup();
            currentStatus = PreviewStatusKind.SimulatedPick;
            statusWindow.UpdateStatus(currentStatus, GetPickedAlias());
        }

        private void StopObserverAndPopup()
        {
            running = false;
            try { stopSignal.Set(); } catch (ObjectDisposedException) { }
            try {
                if (popupWindow != null) popupWindow.Close();
            } catch (Exception) { }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            running = false;
            try { stopSignal.Set(); } catch (ObjectDisposedException) { }
            if (observerThread != null && observerThread.IsAlive) {
                try { observerThread.Join(1200); } catch (Exception) { }
            }
            stopSignal.Dispose();
        }

        private void DispatchHide(PreviewStatusKind status, long generation)
        {
            if (!running) return;
            try {
                dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate {
                    if (!running) return;
                    lock (stateLock) {
                        if (generation != stateGeneration) return;
                    }
                    popupActive = false;
                    popupWindow.HidePopup();
                    currentStatus = status;
                    statusWindow.UpdateStatus(status, status == PreviewStatusKind.SimulatedPick ? GetPickedAlias() : "");
                }));
            } catch (Exception) { }
        }

        private void DispatchShow(WindowKey key, PairedFieldKind field, AnchorRect anchor, long generation)
        {
            if (!running) return;
            try {
                dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate {
                    if (!running) return;
                    lock (stateLock) {
                        if (generation != stateGeneration) return;
                        if (hasSuppressed && suppressedWindow.Equals(key) && suppressedField == field) return;
                    }
                    popupActive = true;
                    activeWindow = key;
                    activeField = field;
                    activeAnchor = anchor;
                    popupWindow.Present(anchor, field);
                    currentStatus = field == PairedFieldKind.PairedReparentedPasswordEdit
                        ? PreviewStatusKind.MatchedPassword
                        : PreviewStatusKind.MatchedAccount;
                    statusWindow.UpdateStatus(currentStatus, "");
                }));
            } catch (Exception) { }
        }

        // Dedicated MTA background observer loop.
        private void ObserverLoop()
        {
            var verifiedCache = new Dictionary<int, Identity>();
            var samePubCache = new Dictionary<int, Func<int, bool>>();
            var clock = Stopwatch.StartNew();
            long lastScanMs = -5000;

            bool hasPending = false;
            WindowKey pendingWindow = new WindowKey();
            PairedFieldKind pendingField = PairedFieldKind.None;
            int consecutiveHits = 0;

            try {
                while (running) {
                    try {
                        IntPtr active = GetForegroundWindow();
                        int activePid = 0;
                        if (active != IntPtr.Zero) {
                            GetWindowThreadProcessId(active, out activePid);
                        }

                        // Fast path: no foreground window or our own process is foreground.
                        if (active == IntPtr.Zero || activePid <= 0 || activePid == ownPid) {
                            hasPending = false;
                            consecutiveHits = 0;
                            long gen = ClearSuppressionAndBump();
                            DispatchHide(PreviewStatusKind.Waiting, gen);
                            if (stopSignal.Wait(200)) break;
                            continue;
                        }

                        // Refresh verified QQ.exe identity cache at most every ~2 seconds.
                        long nowMs = clock.ElapsedMilliseconds;
                        if (nowMs - lastScanMs >= 2000) {
                            RefreshVerifiedQQ(verifiedCache, samePubCache);
                            lastScanMs = nowMs;
                        }

                        Identity owner;
                        if (!verifiedCache.TryGetValue(activePid, out owner) || owner == null || !owner.Live) {
                            if (owner != null) {
                                verifiedCache.Remove(activePid);
                                samePubCache.Remove(activePid);
                                owner.Dispose();
                            }
                            hasPending = false;
                            consecutiveHits = 0;
                            long gen = ClearSuppressionAndBump();
                            DispatchHide(PreviewStatusKind.Waiting, gen);
                            if (stopSignal.Wait(200)) break;
                            continue;
                        }

                        IntPtr root = GetAncestor(active, 2);
                        int rootPid = 0;
                        uint rootThread = root != IntPtr.Zero ? GetWindowThreadProcessId(root, out rootPid) : 0;
                        if (root == IntPtr.Zero || rootThread == 0 || rootPid != activePid || !IsVisibleRoot(owner, root)) {
                            hasPending = false;
                            consecutiveHits = 0;
                            long gen = ClearSuppressionAndBump();
                            DispatchHide(PreviewStatusKind.NotLoginOrUnfocused, gen);
                            if (stopSignal.Wait(200)) break;
                            continue;
                        }

                        var key = new WindowKey {
                            Pid = activePid,
                            Root = root,
                            Thread = rootThread,
                            Started = owner.Process.StartTime.ToFileTimeUtc()
                        };

                        if (GetForegroundWindow() != active || !owner.Live) {
                            hasPending = false;
                            consecutiveHits = 0;
                            long gen = ClearSuppressionAndBump();
                            DispatchHide(PreviewStatusKind.Waiting, gen);
                            if (stopSignal.Wait(200)) break;
                            continue;
                        }

                        Func<int, bool> samePub;
                        if (!samePubCache.TryGetValue(activePid, out samePub)) {
                            samePub = ProbeReader.CreateSamePublisherChecker(owner);
                            samePubCache[activePid] = samePub;
                        }

                        var family = new List<Identity>(verifiedCache.Count);
                        foreach (var kv in verifiedCache) {
                            if (kv.Value != null && kv.Value.Live) family.Add(kv.Value);
                        }

                        // Read-only 3-channel capture (Native Topology + Deep UIA + MSAA).
                        IntPtr nativeFocusHwnd;
                        AnchorRect nativeAnchor;
                        NativeTopologyEvidence native = ProbeReader.ReadNativeTopology(
                            owner, root, active, rootThread, samePub, out nativeFocusHwnd, out nativeAnchor);

                        CaretAndMsaaEvidence caretMsaa;
                        AnchorRect uiaAnchor;
                        DeepUiaEvidence deep = ProbeReader.ReadDeepUia(
                            owner, family, root, active, samePub, out caretMsaa, out uiaAnchor);

                        ProbeReader.ReadMsaa(root, active, nativeFocusHwnd, caretMsaa);

                        // Post-read foreground stability check.
                        bool stable = owner.Live &&
                            GetForegroundWindow() == active &&
                            GetAncestor(active, 2) == root &&
                            IsVisibleRoot(owner, root);

                        bool isSingleEdit = deep != null && deep.Evaluated && deep.FocusedCount == 1 &&
                            !deep.HasFocusConflict && deep.FocusedRole == NodeRole.Edit &&
                            deep.FocusedVisible && deep.FocusedEnabled && deep.FocusedFocusable;
                        bool isSingleGroup = deep != null && deep.Evaluated && deep.FocusedCount == 1 &&
                            !deep.HasFocusConflict && deep.FocusedRole == NodeRole.Group && deep.FocusedVisible;

                        var input = new ProbeAssessmentInput {
                            Product = Product.QQ,
                            AppVerified = true,
                            ForegroundTarget = true,
                            ObservedVersion = owner.Version,
                            SameWindowAndStable = stable,
                            HasFocusConflict = deep != null && deep.HasFocusConflict,
                            FocusedIsSingleVisibleEdit = isSingleEdit,
                            FocusedUiaIsPassword = deep != null ? deep.FocusedUiaIsPassword : null,
                            FocusedIsSingleVisibleGroup = isSingleGroup,
                            Native = native,
                            Deep = deep,
                            CaretMsaa = caretMsaa,
                            Ime = null
                        };

                        FourLayerAssessment baseEval = ProbePolicy.Evaluate(input);
                        AnchorRect rootRect = ProbeReader.ReadWindowAnchorRect(root);
                        AnchorRect anchor = ProbePolicy.SelectVisualAnchor(
                            nativeAnchor, uiaAnchor, rootRect,
                            baseEval.Layer3 == Layer3PasswordProof.ConfirmedReparentedNativePasswordEdit);
                        PairedFormAssessment paired = ProbePolicy.EvaluatePairedQQ(input, anchor.IsValid);

                        if (stable && paired.CanShowPreviewPopup && anchor.IsValid) {
                            bool sameField = hasPending && pendingWindow.Equals(key) && pendingField == paired.Field;
                            if (sameField) {
                                consecutiveHits++;
                            } else {
                                // Field switched: immediately hide previous popup and require 2 consecutive hits on new field.
                                hasPending = true;
                                pendingWindow = key;
                                pendingField = paired.Field;
                                consecutiveHits = 1;
                                long switchGen = ClearSuppressionIfDifferent(key, paired.Field);
                                DispatchHide(PreviewStatusKind.NotLoginOrUnfocused, switchGen);
                            }

                            if (consecutiveHits >= 2) {
                                bool suppressed;
                                long gen;
                                lock (stateLock) {
                                    if (hasSuppressed && (!suppressedWindow.Equals(key) || suppressedField != paired.Field)) {
                                        hasSuppressed = false;
                                        pickedRowIndex = -1;
                                    }
                                    suppressed = hasSuppressed && suppressedWindow.Equals(key) && suppressedField == paired.Field;
                                    gen = stateGeneration;
                                }
                                if (suppressed) {
                                    DispatchHide(PreviewStatusKind.SimulatedPick, gen);
                                } else {
                                    DispatchShow(key, paired.Field, anchor, gen);
                                }
                            }
                        } else {
                            // Immediate hide on first non-hit, and clear click-suppression once focus leaves the field.
                            hasPending = false;
                            consecutiveHits = 0;
                            long gen = ClearSuppressionAndBump();
                            PreviewStatusKind status = (baseEval.Layer1 == Layer1Context.VerifiedVersionDrift)
                                ? PreviewStatusKind.VersionDrift
                                : (!stable ? PreviewStatusKind.Waiting : PreviewStatusKind.NotLoginOrUnfocused);
                            DispatchHide(status, gen);
                        }
                    } catch (Exception) {
                        hasPending = false;
                        consecutiveHits = 0;
                        long gen = ClearSuppressionAndBump();
                        DispatchHide(PreviewStatusKind.Waiting, gen);
                    }

                    if (stopSignal.Wait(200)) break;
                }
            } finally {
                foreach (var kv in verifiedCache) {
                    if (kv.Value != null) kv.Value.Dispose();
                }
                verifiedCache.Clear();
                samePubCache.Clear();
            }
        }

        private long ClearSuppressionAndBump()
        {
            lock (stateLock) {
                if (hasSuppressed || pickedRowIndex >= 0) {
                    hasSuppressed = false;
                    pickedRowIndex = -1;
                    stateGeneration++;
                }
                return stateGeneration;
            }
        }

        private long ClearSuppressionIfDifferent(WindowKey key, PairedFieldKind field)
        {
            lock (stateLock) {
                if (hasSuppressed && (!suppressedWindow.Equals(key) || suppressedField != field)) {
                    hasSuppressed = false;
                    pickedRowIndex = -1;
                    stateGeneration++;
                }
                return stateGeneration;
            }
        }

        private void RefreshVerifiedQQ(Dictionary<int, Identity> cache, Dictionary<int, Func<int, bool>> samePubCache)
        {
            var deadPids = new List<int>();
            foreach (var kv in cache) {
                if (kv.Value == null || !kv.Value.Live) deadPids.Add(kv.Key);
            }
            for (int i = 0; i < deadPids.Count; i++) {
                Identity oldId = cache[deadPids[i]];
                cache.Remove(deadPids[i]);
                samePubCache.Remove(deadPids[i]);
                if (oldId != null) oldId.Dispose();
            }

            foreach (string image in Policy.Executables(Product.QQ)) {
                Process[] procs = null;
                try { procs = Process.GetProcessesByName(image); }
                catch (Exception) { continue; }
                for (int i = 0; i < procs.Length; i++) {
                    Process candidate = procs[i];
                    Identity id = null;
                    try {
                        int pid = candidate.Id;
                        Identity existing;
                        if (cache.TryGetValue(pid, out existing) && existing != null && existing.Live) {
                            continue;
                        }
                        if (candidate.SessionId != ownSession) continue;
                        id = Identity.Verify(candidate, Product.QQ, image, null);
                        if (id != null) {
                            cache[pid] = id;
                        }
                    } catch (Exception) { }
                    finally {
                        if (id == null) {
                            try { candidate.Dispose(); } catch (Exception) { }
                        }
                    }
                }
            }
        }

        private static bool IsVisibleRoot(Identity id, IntPtr root)
        {
            int pid, cloaked;
            if (!id.Live || root == IntPtr.Zero || GetWindowThreadProcessId(root, out pid) == 0 ||
                pid != id.Process.Id || !IsWindowVisible(root) || IsIconic(root)) return false;
            if (DwmGetWindowAttribute(root, 14, out cloaked, sizeof(int)) != 0) return false;
            return cloaked == 0;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint mode);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int val, int size);
    }

    // Compact bottom-right Fluent control card. Draggable; Escape or Close exits cleanly.
    internal sealed class StatusBarWindow : Window
    {
        private const double ShadowPad = 10.0;
        private const double EdgeMargin = 16.0;

        private readonly Action onToggleTheme;
        private readonly Action onToggleLang;
        private readonly Action onExit;

        private bool english;
        private bool dark;
        private bool userMoved;
        private PreviewStatusKind currentStatus = PreviewStatusKind.Waiting;
        private string currentAlias = "";

        private Border cardBorder;
        private DropShadowEffect cardShadow;
        private Ellipse brandDot;
        private TextBlock titleText;
        private Border statusPill;
        private Ellipse statusDot;
        private TextBlock statusText;
        private Button themeButton;
        private Button langButton;
        private Button closeButton;

        public StatusBarWindow(bool englishMode, bool darkMode, Action toggleTheme, Action toggleLang, Action exit)
        {
            english = englishMode;
            dark = darkMode;
            onToggleTheme = toggleTheme;
            onToggleLang = toggleLang;
            onExit = exit;

            Title = "KagiMio · QQ Picker Preview";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            SizeToContent = SizeToContent.WidthAndHeight;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = true;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            BuildLayout();
            ApplySettings(english, dark, PreviewStatusKind.Waiting, "");

            Loaded += delegate { PositionBottomRight(); };
            SizeChanged += delegate {
                if (IsLoaded) {
                    if (!userMoved) PositionBottomRight();
                    else ClampInsideWorkArea();
                }
            };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) {
                    e.Handled = true;
                    onExit();
                }
            };
        }

        private void BuildLayout()
        {
            cardShadow = new DropShadowEffect {
                BlurRadius = 14, ShadowDepth = 3, Direction = 270, Opacity = 0.18
            };
            cardBorder = new Border {
                Margin = new Thickness(ShadowPad),
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10),
                MinWidth = 312,
                MaxWidth = 420,
                Effect = cardShadow
            };
            cardBorder.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (e.ChangedButton != MouseButton.Left) return;
                if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
                try {
                    userMoved = true;
                    DragMove();
                } catch (Exception) { }
            };

            var stack = new StackPanel { Orientation = Orientation.Vertical };

            // Top row: Brand dot + Title + Compact buttons
            var headerRow = new DockPanel { LastChildFill = true };
            var actions = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            DockPanel.SetDock(actions, Dock.Right);

            themeButton = CreateActionButton(false, delegate { onToggleTheme(); });
            langButton = CreateActionButton(false, delegate { onToggleLang(); });
            closeButton = CreateActionButton(true, delegate { onExit(); });
            themeButton.Margin = new Thickness(0, 0, 5, 0);
            langButton.Margin = new Thickness(0, 0, 5, 0);
            actions.Children.Add(themeButton);
            actions.Children.Add(langButton);
            actions.Children.Add(closeButton);
            headerRow.Children.Add(actions);

            var titlePanel = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            brandDot = new Ellipse {
                Width = 8, Height = 8,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            titleText = new TextBlock {
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            titlePanel.Children.Add(brandDot);
            titlePanel.Children.Add(titleText);
            headerRow.Children.Add(titlePanel);
            stack.Children.Add(headerRow);

            // Live anonymous status pill
            statusPill = new Border {
                Margin = new Thickness(0, 8, 0, 0),
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 5, 9, 5)
            };
            var pillRow = new DockPanel { LastChildFill = true };
            statusDot = new Ellipse {
                Width = 7, Height = 7,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(statusDot, Dock.Left);
            statusText = new TextBlock {
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            pillRow.Children.Add(statusDot);
            pillRow.Children.Add(statusText);
            statusPill.Child = pillRow;
            stack.Children.Add(statusPill);

            cardBorder.Child = stack;
            Content = cardBorder;
        }

        private static bool IsInsideButton(DependencyObject source)
        {
            DependencyObject cur = source;
            while (cur != null) {
                if (cur is Button) return true;
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        private static Button CreateActionButton(bool isClose, Action onClick)
        {
            var btn = new Button {
                Height = 24,
                Padding = new Thickness(8, 0, 8, 0),
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Cursor = Cursors.Hand,
                Focusable = false,
                Tag = isClose
            };
            btn.Click += delegate { onClick(); };
            return btn;
        }

        private static ControlTemplate BuildSmallButtonTemplate(PreviewTheme theme, bool isClose)
        {
            var border = new FrameworkElementFactory(typeof(Border), "BtnFrame");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            border.SetValue(Border.BackgroundProperty, theme.ButtonBackground);
            border.SetValue(Border.BorderBrushProperty, theme.ButtonBorder);
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, isClose ? theme.CloseHover : theme.ButtonHover, "BtnFrame"));
            template.Triggers.Add(hover);

            var pressed = new Trigger { Property = Button.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Border.BackgroundProperty, isClose ? theme.CloseHover : theme.ButtonPressed, "BtnFrame"));
            template.Triggers.Add(pressed);

            return template;
        }

        public void ApplySettings(bool englishMode, bool darkMode, PreviewStatusKind status, string pickedAlias)
        {
            english = englishMode;
            dark = darkMode;
            PreviewTheme theme = dark ? PreviewTheme.Dark : PreviewTheme.Light;

            cardBorder.Background = theme.CardBackground;
            cardBorder.BorderBrush = theme.CardBorder;
            cardShadow.Color = theme.ShadowColor;
            cardShadow.Opacity = theme.ShadowOpacity;
            brandDot.Fill = theme.AccentDot;
            titleText.Foreground = theme.PrimaryText;
            titleText.Text = english
                ? "KagiMio · QQ Picker Preview (Read-Only)"
                : "KagiMio · QQ 浮窗只读预览";

            statusPill.Background = theme.PillBackground;
            statusPill.BorderBrush = theme.PillBorder;
            statusText.Foreground = theme.MutedText;

            var normalTpl = BuildSmallButtonTemplate(theme, false);
            var closeTpl = BuildSmallButtonTemplate(theme, true);
            themeButton.Template = normalTpl;
            themeButton.Foreground = theme.PrimaryText;
            themeButton.Content = english ? "Theme" : "浅/深";
            langButton.Template = normalTpl;
            langButton.Foreground = theme.PrimaryText;
            langButton.Content = "中/EN";
            closeButton.Template = closeTpl;
            closeButton.Foreground = theme.CloseText;
            closeButton.Content = english ? "Close" : "关闭";

            UpdateStatus(status, pickedAlias);
        }

        public void UpdateStatus(PreviewStatusKind status, string pickedAlias)
        {
            currentStatus = status;
            currentAlias = pickedAlias ?? "";
            PreviewTheme theme = dark ? PreviewTheme.Dark : PreviewTheme.Light;

            switch (status) {
                case PreviewStatusKind.MatchedPassword:
                    statusDot.Fill = theme.PasswordDot;
                    statusText.Foreground = theme.PrimaryText;
                    statusText.Text = english
                        ? "Matched: QQ Password (L2 5-way proof)"
                        : "已命中：QQ 密码框（L2 5维硬证据）";
                    break;
                case PreviewStatusKind.MatchedAccount:
                    statusDot.Fill = theme.AccountDot;
                    statusText.Foreground = theme.PrimaryText;
                    statusText.Text = english
                        ? "Matched: QQ Account (paired form)"
                        : "已命中：QQ 账号框（同窗配对）";
                    break;
                case PreviewStatusKind.NotLoginOrUnfocused:
                    statusDot.Fill = theme.IdleDot;
                    statusText.Foreground = theme.MutedText;
                    statusText.Text = english
                        ? "Not login form or field unfocused (hidden)"
                        : "非登录页或未聚焦登录字段（已隐藏）";
                    break;
                case PreviewStatusKind.VersionDrift:
                    statusDot.Fill = theme.WarnDot;
                    statusText.Foreground = theme.MutedText;
                    statusText.Text = english
                        ? "QQ version drift detected (hidden by policy)"
                        : "检测到 QQ 版本漂移（已按安全策略隐藏）";
                    break;
                case PreviewStatusKind.SimulatedPick:
                    statusDot.Fill = theme.SuccessDot;
                    statusText.Foreground = theme.PrimaryText;
                    statusText.Text = english
                        ? String.Format("✓ Simulated pick \"{0}\" (read-only preview blocked write)", currentAlias)
                        : String.Format("✓ 已模拟选中「{0}」（只读预览已按安全策略拦截写入）", currentAlias);
                    break;
                default:
                    statusDot.Fill = theme.IdleDot;
                    statusText.Foreground = theme.MutedText;
                    statusText.Text = english
                        ? "Waiting for foreground QQ 9.9.37.54395 login…"
                        : "等待 QQ 9.9.37.54395 前台登录页…";
                    break;
            }
        }

        private void PositionBottomRight()
        {
            Rect work = SystemParameters.WorkArea;
            double width = ActualWidth > 0 ? ActualWidth : 360;
            double height = ActualHeight > 0 ? ActualHeight : 96;
            Left = Math.Max(work.Left, work.Right - width - EdgeMargin + ShadowPad);
            Top = Math.Max(work.Top, work.Bottom - height - EdgeMargin + ShadowPad);
        }

        private void ClampInsideWorkArea()
        {
            Rect work = SystemParameters.WorkArea;
            double width = ActualWidth;
            double height = ActualHeight;
            if (width <= 0 || height <= 0) return;
            if (Left + width > work.Right + ShadowPad) Left = Math.Max(work.Left - ShadowPad, work.Right + ShadowPad - width);
            if (Top + height > work.Bottom + ShadowPad) Top = Math.Max(work.Top - ShadowPad, work.Bottom + ShadowPad - height);
        }
    }

    // Non-activating native compact single-row picker popup (A · 原生紧凑).
    // Clicks are delivered without ever activating the popup or taking focus away from QQ.
    internal sealed class PreviewPopupWindow : Window
    {
        private const int GwlExStyle = -20;
        private const int WsExNoActivate = 0x08000000;
        private const int WsExToolWindow = 0x00000080;
        private const int WmMouseActivate = 0x0021;
        private const int MaNoActivate = 3;
        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;

        private const int GapPhysicalPx = 6;
        private const double ShadowDip = 10.0;
        private const double BadgeBarHeightDip = 30.0;
        private const double RowHeightDip = 38.0;
        private const double FooterHeightDip = 26.0;
        private const double CardPadDip = 12.0;

        private readonly DemoRow[] rows;
        private readonly Action<int> onPick;

        private bool english;
        private bool dark;
        private PairedFieldKind builtField = PairedFieldKind.None;
        private bool builtEnglish;
        private bool builtDark;
        private bool hasBuiltContent;
        private bool hasPlacedAnchor;
        private AnchorRect lastPlacedAnchor;
        private int presentationToken;

        public PreviewPopupWindow(DemoRow[] demoRows, bool englishMode, bool darkMode, Action<int> pickCallback)
        {
            rows = demoRows;
            english = englishMode;
            dark = darkMode;
            onPick = pickCallback;

            Title = "KagiMio Preview";
            AutomationProperties.SetAutomationId(this, "KagiMioPreviewPopup");
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            Topmost = true;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            SourceInitialized += delegate {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                HwndSource src = HwndSource.FromHwnd(hwnd);
                if (src != null) src.AddHook(NoActivateWndProc);
                int ex = GetWindowLong(hwnd, GwlExStyle);
                SetWindowLong(hwnd, GwlExStyle, ex | WsExNoActivate | WsExToolWindow);
            };
            IsVisibleChanged += delegate {
                if (!IsVisible) presentationToken++;
            };
        }

        private static IntPtr NoActivateWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmMouseActivate) {
                handled = true;
                return new IntPtr(MaNoActivate);
            }
            return IntPtr.Zero;
        }

        public void ApplyAppearance(bool englishMode, bool darkMode)
        {
            english = englishMode;
            dark = darkMode;
            hasBuiltContent = false;
        }

        public void HidePopup()
        {
            presentationToken++;
            hasPlacedAnchor = false;
            if (IsVisible) Hide();
        }

        public void Present(AnchorRect anchor, PairedFieldKind field)
        {
            if (!anchor.IsValid ||
                (field != PairedFieldKind.PairedReparentedPasswordEdit && field != PairedFieldKind.PairedAccountEdit)) {
                HidePopup();
                return;
            }

            var nativeAnchor = new NativeRect {
                Left = anchor.Left, Top = anchor.Top, Right = anchor.Right, Bottom = anchor.Bottom
            };
            var monitorInfo = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            IntPtr monitor = MonitorFromRect(ref nativeAnchor, 0);
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref monitorInfo)) {
                HidePopup();
                return;
            }

            bool needRebuild = !IsVisible || !hasBuiltContent || builtField != field || builtEnglish != english || builtDark != dark;
            if (needRebuild) {
                int token = ++presentationToken;
                Content = BuildCard(field, token);
                builtField = field;
                builtEnglish = english;
                builtDark = dark;
                hasBuiltContent = true;
                hasPlacedAnchor = false;
            }

            bool anchorChanged = !hasPlacedAnchor ||
                lastPlacedAnchor.Left != anchor.Left || lastPlacedAnchor.Top != anchor.Top ||
                lastPlacedAnchor.Right != anchor.Right || lastPlacedAnchor.Bottom != anchor.Bottom;

            if (!IsVisible || needRebuild || anchorChanged) {
                IntPtr hwnd = new WindowInteropHelper(this).EnsureHandle();
                if (!Place(hwnd, nativeAnchor, monitorInfo.Work)) {
                    HidePopup();
                    return;
                }
                if (!IsVisible) Show();
                // Re-run Place after Show in case moving to another monitor updated WPF's per-monitor DPI transform.
                if (!Place(hwnd, nativeAnchor, monitorInfo.Work)) {
                    HidePopup();
                    return;
                }
                lastPlacedAnchor = anchor;
                hasPlacedAnchor = true;
            }
        }

        private bool Place(IntPtr hwnd, NativeRect fieldPx, NativeRect workPx)
        {
            PresentationSource source = PresentationSource.FromVisual(this);
            if (source == null) source = HwndSource.FromHwnd(hwnd);
            if (source == null || source.CompositionTarget == null) return false;

            Matrix fromDevice = source.CompositionTarget.TransformFromDevice;
            double dipPerPxX = fromDevice.M11 > 0.0 ? fromDevice.M11 : 1.0;
            double dipPerPxY = fromDevice.M22 > 0.0 ? fromDevice.M22 : 1.0;
            double pxPerDipX = 1.0 / dipPerPxX;
            double pxPerDipY = 1.0 / dipPerPxY;

            double workWidthDip = (workPx.Right - workPx.Left) * dipPerPxX;
            double fieldWidthDip = (fieldPx.Right - fieldPx.Left) * dipPerPxX;
            double maxCardWidthDip = Math.Max(220.0, workWidthDip - 2.0 * ShadowDip);
            double cardWidthDip = Math.Min(maxCardWidthDip, Math.Max(312.0, Math.Min(384.0, fieldWidthDip)));
            double cardHeightDip = BadgeBarHeightDip + RowHeightDip * rows.Length + FooterHeightDip + CardPadDip;

            if (cardWidthDip < 220.0 || cardHeightDip <= 0.0) return false;

            Width = cardWidthDip + 2.0 * ShadowDip;
            Height = cardHeightDip + 2.0 * ShadowDip;

            int cardWidthPx = (int)Math.Ceiling(cardWidthDip * pxPerDipX);
            int cardHeightPx = (int)Math.Ceiling(cardHeightDip * pxPerDipY);
            int insetX = (int)Math.Round(ShadowDip * pxPerDipX);
            int insetY = (int)Math.Round(ShadowDip * pxPerDipY);

            int belowSpacePx = workPx.Bottom - fieldPx.Bottom - GapPhysicalPx;
            int aboveSpacePx = fieldPx.Top - workPx.Top - GapPhysicalPx;
            bool flipAbove = (belowSpacePx < cardHeightPx) && (aboveSpacePx > belowSpacePx);

            int cardLeftPx = Math.Max(workPx.Left, Math.Min(fieldPx.Left, workPx.Right - cardWidthPx));
            int cardTopPx = flipAbove
                ? (fieldPx.Top - GapPhysicalPx - cardHeightPx)
                : (fieldPx.Bottom + GapPhysicalPx);
            int maxTopPx = Math.Max(workPx.Top, workPx.Bottom - cardHeightPx);
            if (cardTopPx < workPx.Top) cardTopPx = workPx.Top;
            if (cardTopPx > maxTopPx) cardTopPx = maxTopPx;

            int winX = cardLeftPx - insetX;
            int winY = cardTopPx - insetY;
            return SetWindowPos(hwnd, IntPtr.Zero, winX, winY, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
        }

        private Border BuildCard(PairedFieldKind field, int token)
        {
            PreviewTheme theme = dark ? PreviewTheme.Dark : PreviewTheme.Light;
            ControlTemplate rowTemplate = CreateRowTemplate(theme);

            var rootStack = new StackPanel { Orientation = Orientation.Vertical };

            // Top compact badge bar
            var badgeBar = new Border {
                Height = BadgeBarHeightDip,
                Background = theme.BadgeBackground,
                BorderBrush = theme.BadgeBorder,
                BorderThickness = new Thickness(0, 0, 0, 1),
                CornerRadius = new CornerRadius(9, 9, 0, 0),
                Padding = new Thickness(11, 0, 11, 0)
            };
            var badgeRow = new DockPanel { LastChildFill = true };
            var dot = new Ellipse {
                Width = 7, Height = 7,
                Fill = field == PairedFieldKind.PairedReparentedPasswordEdit ? theme.PasswordDot : theme.AccountDot,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(dot, Dock.Left);
            string badgeLabel = field == PairedFieldKind.PairedReparentedPasswordEdit
                ? (english ? "QQ Password · Read-Only" : "QQ 密码框 · 只读预览")
                : (english ? "QQ Account · Read-Only" : "QQ 账号框 · 只读预览");
            var badgeText = new TextBlock {
                Text = badgeLabel,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = theme.MutedText,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            badgeRow.Children.Add(dot);
            badgeRow.Children.Add(badgeText);
            badgeBar.Child = badgeRow;
            rootStack.Children.Add(badgeBar);

            // Compact single-row candidate buttons
            var listPanel = new StackPanel {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(5, 4, 5, 4)
            };
            for (int i = 0; i < rows.Length; i++) {
                int capturedIndex = i;
                string alias = english ? rows[i].AliasEn : rows[i].AliasZh;
                string account = rows[i].Account;

                var btn = new Button {
                    Height = RowHeightDip,
                    Focusable = false,
                    IsTabStop = false,
                    Cursor = Cursors.Hand,
                    Template = rowTemplate,
                    Content = BuildCandidateRow(alias, account, theme)
                };
                AutomationProperties.SetAutomationId(btn, "PreviewRow" + i);
                AutomationProperties.SetName(btn, alias + " " + account);
                btn.Click += delegate {
                    if (!IsVisible || token != presentationToken) return;
                    presentationToken++;
                    onPick(capturedIndex);
                };
                listPanel.Children.Add(btn);
            }
            rootStack.Children.Add(listPanel);

            // Subtle bottom safety hint
            var footer = new Border {
                Height = FooterHeightDip,
                BorderBrush = theme.DividerBrush,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(11, 0, 11, 0)
            };
            footer.Child = new TextBlock {
                Text = english
                    ? "Read-only preview · never writes to QQ"
                    : "只读预览 · 绝不向真实 QQ 写入凭据",
                FontSize = 10.5,
                Foreground = theme.HintText,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            rootStack.Children.Add(footer);

            return new Border {
                Margin = new Thickness(ShadowDip),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                BorderBrush = theme.CardBorder,
                Background = theme.CardBackground,
                Effect = new DropShadowEffect {
                    BlurRadius = 12,
                    ShadowDepth = 2,
                    Direction = 270,
                    Color = theme.ShadowColor,
                    Opacity = theme.ShadowOpacity
                },
                Child = rootStack
            };
        }

        private static DockPanel BuildCandidateRow(string alias, string account, PreviewTheme theme)
        {
            var row = new DockPanel {
                Margin = new Thickness(8, 0, 9, 0),
                LastChildFill = true
            };

            // Right chevron
            var chevron = new Path {
                Data = Geometry.Parse("M1,1 L5,5 L1,9"),
                Stroke = theme.HintText,
                StrokeThickness = 1.3,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            DockPanel.SetDock(chevron, Dock.Right);
            row.Children.Add(chevron);

            // Subtle initial avatar badge
            string initial = String.IsNullOrEmpty(alias) ? "M" : alias.Substring(0, 1);
            var avatar = new Border {
                Width = 22, Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = theme.AvatarBackground,
                Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock {
                    Text = initial,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = theme.AvatarText,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            DockPanel.SetDock(avatar, Dock.Left);
            row.Children.Add(avatar);

            // Bold alias + muted account on one line
            var aliasText = new TextBlock {
                Text = alias,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = theme.PrimaryText,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 9, 0)
            };
            DockPanel.SetDock(aliasText, Dock.Left);
            row.Children.Add(aliasText);

            var accountText = new TextBlock {
                Text = account,
                FontSize = 12,
                Foreground = theme.MutedText,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            row.Children.Add(accountText);

            return row;
        }

        private static ControlTemplate CreateRowTemplate(PreviewTheme theme)
        {
            var frame = new FrameworkElementFactory(typeof(Border), "RowFrame");
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            frame.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            frame.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));

            var template = new ControlTemplate(typeof(Button)) { VisualTree = frame };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, theme.RowHover, "RowFrame"));
            template.Triggers.Add(hover);

            var down = new Trigger { Property = Button.IsPressedProperty, Value = true };
            down.Setters.Add(new Setter(Border.BackgroundProperty, theme.RowPressed, "RowFrame"));
            template.Triggers.Add(down);

            return template;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo { public int Size; public NativeRect Bounds, Work; public uint Flags; }

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref NativeRect rect, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y,
                                                                         int width, int height, uint flags);
    }
}
