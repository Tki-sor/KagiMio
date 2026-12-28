using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace FieldObserver
{
    // ControlTest.exe only. This type cannot be constructed from an existing process.
    // It replaces the entire product discovery layer, never the shared UIA reader.
    internal sealed class Identity : IDisposable
    {
        public readonly Process Process;
        public bool Live { get { return !Process.HasExited; } }
        public bool SameFamily(Identity peer) { return ReferenceEquals(this, peer); }

        public Identity(bool split)
            : this(split ? "--split-form" : "--empty-form")
        {
        }

        public Identity(string arg)
        {
            Process = System.Diagnostics.Process.Start(new ProcessStartInfo {
                FileName = Assembly.GetExecutingAssembly().Location,
                Arguments = arg,
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }

        public void Dispose() { Process.Dispose(); }
    }

    internal static class ControlTest
    {
        // Both the HWND and its controls belong to this throwaway child only.
        // Do not allow a click on a temporary test window to activate it.
        private static IntPtr IgnoreClick(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam,
                                          ref bool handled)
        {
            if (message != 0x0021) return IntPtr.Zero; // WM_MOUSEACTIVATE
            handled = true;
            return new IntPtr(4); // MA_NOACTIVATEANDEAT
        }

        private static Window Form(int position, params Control[] controls)
        {
            // A real UIA group, not just several immediate children of the root.
            var stack = new StackPanel { Margin = new Thickness(4) };
            foreach (var control in controls) {
                control.Height = 26;
                control.Margin = new Thickness(2);
                stack.Children.Add(control);
            }
            var area = SystemParameters.WorkArea;
            var window = new Window {
                Title = "UI Automation", Width = 206, Height = 116,
                Content = new GroupBox { Header = "离线对照 / Offline control", Content = stack },
                ShowActivated = false, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
                WindowStyle = WindowStyle.None, WindowStartupLocation = WindowStartupLocation.Manual,
                Left = area.Right - 216, Top = area.Bottom - 126 * (1 + position)
            };
            window.SourceInitialized += delegate {
                HwndSource.FromHwnd(new WindowInteropHelper(window).Handle).AddHook(IgnoreClick);
            };
            return window;
        }

        private static int EmptyForm(bool split)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var windows = split
                ? new[] { Form(0, new TextBox(), new Button()), Form(1, new PasswordBox()),
                          Form(2, new Button()) }
                : new[] { Form(0, new TextBox(), new PasswordBox()) };
            bool activated = false;
            foreach (var window in windows) {
                window.Activated += delegate { activated = true; };
                window.Show();
            }
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += delegate { timer.Stop(); app.Shutdown(activated ? 1 : 0); };
            timer.Start();
            return app.Run();
        }

        private static bool Match(Report report, bool split)
        {
            if (report.Partial || report.Windows.Count != (split ? 3 : 1)) return false;
            int ordinary = 0, password = 0, empty = 0;
            foreach (var counts in report.Windows) {
                if (counts == null || counts.Foreground || counts.Focused != 0 ||
                    counts.Uncertain != 0 || counts.Fields != counts.Edits) return false;
                if (!split) return counts.Edits == 2 && counts.Passwords == 1 &&
                    counts.Result == Finding.PossiblePair;
                // Never merge counts across top-level windows, even in one PID.
                if (counts.Result == Finding.Ordinary && counts.Edits == 1 && counts.Passwords == 0)
                    ordinary++;
                else if (counts.Result == Finding.PasswordOnly && counts.Edits == 1 && counts.Passwords == 1)
                    password++;
                else if (counts.Result == Finding.Empty && counts.Fields == 0)
                    empty++;
                else return false;
            }
            return ordinary == 1 && password == 1 && empty == 1;
        }

        private static bool RunControl(bool split)
        {
            using (var child = new Identity(split)) {
                var timer = Stopwatch.StartNew();
                while (timer.ElapsedMilliseconds < 5000 && child.Live) {
                    child.Process.Refresh();
                    var report = new Report();
                    WindowReader.InspectWindows(child, new[] { child }, report);
                    if (Match(report, split)) {
                        if (split) {
                            // An ownership comparison is the only operation on
                            // foreground not belonging to the control process.
                            var bound = new Report();
                            var policy = new FocusPolicy();
                            WindowReader.InspectBound(new[] { child }, bound, policy, timer);
                            if (!child.Live || policy.Bound || policy.Confirmed || bound.Sample != null ||
                                (bound.Before != FrontState.Outside && bound.Before != FrontState.None &&
                                 bound.Before != FrontState.Switching) ||
                                bound.After != FrontState.NotRead || bound.Focus != FocusEvidence.Unknown ||
                                bound.Partial || bound.Windows.Count != 0) {
                                Console.Error.WriteLine("FAIL unexpected foreground binding or sample");
                                return false;
                            }
                            Console.WriteLine("PASS inactive roots excluded from foreground sampling");
                            var pair = new FocusPolicy(true);
                            var passive = new Report();
                            WindowReader.InspectBound(new[] { child }, passive, pair, timer);
                            if (pair.Bound || passive.After != FrontState.NotRead || passive.Pair != null ||
                                passive.Gap != PairGap.None ||
                                (passive.Before != FrontState.Outside && passive.Before != FrontState.None &&
                                 passive.Before != FrontState.Switching)) return false;
                            Console.WriteLine("PASS pair mode skips inactive controls");
                        }
                        if (!child.Process.WaitForExit(4500) || child.Process.ExitCode != 0) {
                            Console.Error.WriteLine("FAIL control activated or did not close");
                            return false;
                        }
                        if (!split) {
                            var counts = report.Windows[0];
                            Console.WriteLine("UIA control: edits={0}, password={1}, focusable={2}, advertised write={3}, incomplete={4}",
                                counts.Edits, counts.Passwords, counts.Focusable, counts.Writable, counts.Uncertain);
                        }
                        Console.WriteLine(split
                            ? "PASS nested WPF controls in three inactive roots: ordinary, password-only, button-only; no cross-window pair"
                            : "PASS empty WPF form, metadata only");
                        return true;
                    }
                    Thread.Sleep(100);
                }
                Console.Error.WriteLine(split ? "FAIL separate-window control" :
                    "FAIL expected two visible edits including one password");
                return false;
            }
        }

        private static GroupBox NestGroup(int levels, UIElement leaf)
        {
            UIElement inner = leaf;
            for (int i = 0; i < levels; i++) {
                inner = new GroupBox { Header = "L" + (levels - i), Content = inner };
            }
            return (GroupBox)inner;
        }

        private static int DeepGroupForm()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var rootPanel = new StackPanel { Margin = new Thickness(4) };
            rootPanel.Children.Add(NestGroup(4, new PasswordBox { Height = 24 }));
            rootPanel.Children.Add(NestGroup(4, new StackPanel()));
            var area = SystemParameters.WorkArea;
            var window = new Window {
                Title = "UI Automation Deep", Width = 240, Height = 200,
                Content = rootPanel,
                ShowActivated = false, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
                WindowStyle = WindowStyle.None, WindowStartupLocation = WindowStartupLocation.Manual,
                Left = area.Right - 250, Top = area.Bottom - 210
            };
            window.SourceInitialized += delegate {
                HwndSource.FromHwnd(new WindowInteropHelper(window).Handle).AddHook(IgnoreClick);
            };
            bool activated = false;
            window.Activated += delegate { activated = true; };
            window.Show();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += delegate { timer.Stop(); app.Shutdown(activated ? 1 : 0); };
            timer.Start();
            return app.Run();
        }

        private delegate bool ThreadWinVisitor(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumThreadWindows(int threadId, ThreadWinVisitor cb, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);

        private static IntPtr FindVisibleHwnd(Identity child)
        {
            IntPtr found = IntPtr.Zero;
            ThreadWinVisitor visitor = delegate(IntPtr h, IntPtr unused) {
                int pid;
                if (found == IntPtr.Zero && IsWindowVisible(h) &&
                    GetWindowThreadProcessId(h, out pid) != 0 && pid == child.Process.Id) {
                    found = h;
                    return false;
                }
                return true;
            };
            foreach (ProcessThread t in child.Process.Threads) {
                if (!child.Live) break;
                EnumThreadWindows(t.Id, visitor, IntPtr.Zero);
                if (found != IntPtr.Zero) break;
            }
            return found;
        }

        private static bool RunDeepProbeControl()
        {
            using (var child = new Identity("--deep-group-form")) {
                var timer = Stopwatch.StartNew();
                while (timer.ElapsedMilliseconds < 5000 && child.Live) {
                    child.Process.Refresh();
                    IntPtr hwnd = FindVisibleHwnd(child);
                    if (hwnd != IntPtr.Zero) {
                        DeepUiaEvidence summary;
                        CaretAndMsaaEvidence caretMsaa;
                        List<DeepUiaEvidence> walks;
                        ProbeReader.ReadDeepUiaFixture(child, hwnd, out summary, out caretMsaa, out walks);
                        var ime = ProbeReader.ReadIme(hwnd);

                        bool ok = summary != null && summary.Evaluated &&
                            summary.ControlViewEditCount == 1 && summary.ControlViewPasswordCount == 1 &&
                            summary.RawViewEditCount == 1 && summary.RawViewPasswordCount == 1 &&
                            walks != null && walks.Count == 2 &&
                            caretMsaa != null && caretMsaa.MsaaCaretChecked && caretMsaa.MsaaClientChecked &&
                            ime != null && ime.Checked;
                        if (ok) {
                            int withPw = 0, emptyGrp = 0;
                            int maxDepthPw = 0, maxDepthEmpty = 0;
                            foreach (var w in walks) {
                                bool wpf = (w.DescendantFrameworks & FrameworkFlags.WPF) != 0;
                                if (w.ProtectedEditCount == 1 && w.EditCount == 1 && w.MaxDepthReached >= 4 &&
                                    w.ReachedLeafOnly && !w.HitDepthLimit && !w.HitNodeLimit && wpf) {
                                    withPw++;
                                    maxDepthPw = w.MaxDepthReached;
                                } else if (w.ProtectedEditCount == 0 && w.EditCount == 0 && w.MaxDepthReached >= 3 &&
                                           w.ReachedLeafOnly && !w.HitDepthLimit && !w.HitNodeLimit && wpf) {
                                    emptyGrp++;
                                    maxDepthEmpty = w.MaxDepthReached;
                                }
                            }
                            if (withPw == 1 && emptyGrp == 1) {
                                if (!child.Process.WaitForExit(4500) || child.Process.ExitCode != 0) {
                                    Console.Error.WriteLine("FAIL deep-group WPF control activated or did not close");
                                    return false;
                                }
                                Console.WriteLine(
                                    "PASS P0.9 deep WPF fixture: CV(edit={0},pw={1}) RV(edit={2},pw={3}), pwGroup(maxDepth={4},leaf=1), emptyGroup(maxDepth={5},leaf=1), TP2(avail={6},active={7}), MSAA(caret={8},vis={9},focus={10}), IME(wnd={11},open={12},mode={13})",
                                    summary.ControlViewEditCount, summary.ControlViewPasswordCount,
                                    summary.RawViewEditCount, summary.RawViewPasswordCount,
                                    maxDepthPw, maxDepthEmpty,
                                    caretMsaa.FocusedTextPattern2Available.HasValue ? (caretMsaa.FocusedTextPattern2Available.Value ? "1" : "0") : "?",
                                    caretMsaa.FocusedTextCaretActive.HasValue ? (caretMsaa.FocusedTextCaretActive.Value ? "1" : "0") : "?",
                                    caretMsaa.MsaaCaretPresent ? 1 : 0,
                                    caretMsaa.MsaaCaretVisible.HasValue ? (caretMsaa.MsaaCaretVisible.Value ? "1" : "0") : "?",
                                    caretMsaa.MsaaFocusPresent ? 1 : 0,
                                    ime.ImeWndPresent ? 1 : 0,
                                    ime.OpenStatus.HasValue ? (ime.OpenStatus.Value ? "1" : "0") : "?",
                                    ime.ConversionMode);
                                return true;
                            }
                        }
                    }
                    Thread.Sleep(100);
                }
                Console.Error.WriteLine("FAIL P0.9 deep WPF group fixture");
                return false;
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--empty-form") return EmptyForm(false);
            if (args.Length == 1 && args[0] == "--split-form") return EmptyForm(true);
            if (args.Length == 1 && args[0] == "--deep-group-form") return DeepGroupForm();
            if (args.Length != 0) return 2;
            var status = new Report();
            if (status.Availability != PairAvailability.NotRunning) return 1;
            status.Partial = true;
            if (status.Availability != PairAvailability.Unverified) return 1;
            status.Partial = false;
            status.Running = true;
            status.Before = FrontState.Outside;
            status.Versions.Add("1.0.0.0");
            if (status.Availability != PairAvailability.Background) return 1;
            status.Before = FrontState.Target;
            status.Gap = PairGap.Provider;
            if (status.Availability != PairAvailability.Foreground || status.Pair != null) return 1;
            Console.WriteLine("PASS synthetic status separation (absent, unknown, verified background, foreground gap)");
            if (!NativeFocusTests.Run()) return 1;
            int code = 1;
            var reader = new Thread(delegate() {
                try { code = RunControl(true) && RunControl(false) && RunDeepProbeControl() ? 0 : 1; }
                catch (Exception) { Console.Error.WriteLine("FAIL control unavailable"); }
            }) { IsBackground = true };
            reader.SetApartmentState(ApartmentState.MTA);
            reader.Start();
            return reader.Join(18000) ? code : 1;
        }
    }
}
