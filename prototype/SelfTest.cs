using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace KagiMio
{
    // Linked only into MioTests.exe. We focus controls in our own fixture process
    // and invoke WPF buttons through UIA. No input is sent to the global desktop.
    internal sealed class SelfTest
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l);
        public static int CompletedFills;
        private readonly Process child;
        private readonly IntPtr window;
        private readonly PickerWindow picker;
        private readonly IFillTarget target;
        private readonly bool english;
        private string stage;
        public volatile bool Passed;

        public SelfTest(Process child, PickerWindow picker, IFillTarget target, bool english)
        {
            this.child = child;
            this.picker = picker;
            this.target = target;
            this.english = english;
            window = child.MainWindowHandle;
        }

        private static void Require(bool condition)
        {
            if (!condition) throw new InvalidOperationException();
        }

        private static void Await(Func<bool> ready)
        {
            var timer = Stopwatch.StartNew();
            while (!ready())
            {
                if (timer.ElapsedMilliseconds > 6000) throw new TimeoutException();
                Thread.Sleep(50);
            }
        }

        private static AutomationElement Find(IntPtr handle, string id)
        {
            if (handle == IntPtr.Zero) return null;
            return AutomationElement.FromHandle(handle).FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, id));
        }

        private IntPtr PickerHandle()
        {
            return picker.Dispatcher.Invoke(new Func<IntPtr>(delegate {
                return picker.IsVisible ? new WindowInteropHelper(picker).Handle : IntPtr.Zero;
            }));
        }

        private void Focus(string id)
        {
            stage = "focus " + id;
            var field = Find(window, id);
            field.SetFocus();
            Await(delegate { return GetForegroundWindow() == window && field.Current.HasKeyboardFocus; });
        }

        private static Button FindPickerButton(System.Windows.DependencyObject root, string id)
        {
            var button = root as Button;
            if (button != null && AutomationProperties.GetAutomationId(button) == id) return button;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var found = FindPickerButton(VisualTreeHelper.GetChild(root, i), id);
                if (found != null) return found;
            }
            return null;
        }

        private void Invoke(bool inPicker, string id)
        {
            stage = "invoke " + id;
            AutomationElement button = null;
            Await(delegate {
                button = Find(inPicker ? PickerHandle() : window, id);
                return button != null && !button.Current.IsOffscreen;
            });
            Require(GetForegroundWindow() == window);
            if (inPicker)
            {
                // The UIA client InvokePattern activates top-level windows on some
                // Windows versions. Invoke the same WPF provider directly in our own UI.
                picker.Dispatcher.Invoke(new Action(delegate {
                    var hwnd = new WindowInteropHelper(picker).Handle;
                    // Query only our own window's non-activation policy. No mouse event.
                    Require((GetWindowLong(hwnd, -20) & 0x08000000) != 0);
                    Require(SendMessage(hwnd, 0x21, hwnd, new IntPtr(0x02010001)).ToInt32() == 3);
                    var peer = UIElementAutomationPeer.CreatePeerForElement(FindPickerButton(picker, id));
                    ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
                }));
            }
            else ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            Await(delegate { return PickerHandle() == IntPtr.Zero; });
        }

        private string Status() { return Find(window, "MioResult").Current.Name; }

        private TargetFrame Eligible(string field)
        {
            Focus(field);
            stage = "inspect " + field;
            TargetFrame frame = null;
            Await(delegate { frame = target.Inspect(); return frame != null; });
            Require(frame.PasswordFocused == (field == "MioPass"));
            stage = "show picker " + field;
            Await(delegate { return PickerHandle() != IntPtr.Zero; });
            return frame;
        }

        private void Fill(string field, int index)
        {
            var origin = Eligible(field);
            Require(origin.Matches(target.Inspect()));
            Invoke(true, "MioPick" + index);
            stage = "check both fields " + index;
            Await(delegate {
                string status = Status();
                return status.StartsWith("✓") && status.Contains(DemoVault.Names(english)[index]);
            });
            stage = "post-fill focus " + field;
            Thread.Sleep(250);
            Require(GetForegroundWindow() == window && target.Inspect() != null && PickerHandle() == IntPtr.Zero);
            Console.WriteLine("PASS paired fill via {0}, choice {1}, no immediate reopening", field, index);
            Focus("MioOther");
        }

        // Interpose a real focus change after the first provider call. The second
        // call must go through the same WindowsTarget implementation as the demo.
        private sealed class InterruptedTarget : IFillTarget
        {
            private readonly SelfTest test;
            private readonly bool interruptTransfer;
            public InterruptedTarget(SelfTest test, bool interruptTransfer)
            {
                this.test = test;
                this.interruptTransfer = interruptTransfer;
            }
            public TargetFrame Inspect() { return test.target.Inspect(); }
            public bool FocusUser(TargetFrame frame, Func<bool> withinDeadline)
            {
                bool moved = test.target.FocusUser(frame, withinDeadline);
                if (moved && interruptTransfer)
                {
                    test.Focus("MioOther");
                    test.Focus("MioUser");
                }
                return moved;
            }
            public bool Write(TargetFrame frame, bool password, string value, Func<bool> withinDeadline)
            {
                bool ok = test.target.Write(frame, password, value, withinDeadline);
                if (ok && !password) test.Focus("MioOther");
                return ok;
            }
        }

        public void Run()
        {
            try
            {
                Console.WriteLine("KagiMio UI Automation / " + (english ? "en" : "zh-CN"));
                stage = "fixture startup";
                Await(delegate { return Find(window, "MioOther") != null; });
                SetForegroundWindow(window);
                string empty = Status();
                Focus("MioOther");
                Thread.Sleep(350);
                Require(target.Inspect() == null && PickerHandle() == IntPtr.Zero);
                Console.WriteLine("PASS ordinary field ignored");

                Fill("MioPass", 0);
                Fill("MioUser", 1);
                Fill("MioPass", 2);
                Invoke(false, "MioReset");
                Await(delegate { return Status() == empty; });

                Eligible("MioPass");
                Invoke(true, "MioDismiss");
                Thread.Sleep(300);
                Require(PickerHandle() == IntPtr.Zero && Status() == empty);
                Console.WriteLine("PASS dismiss without fill or immediate reopening");

                var old = new FillRequest(target, Eligible("MioUser"));
                Focus("MioOther");
                Await(delegate { return PickerHandle() == IntPtr.Zero; });
                Require(!old.Choose(0) && !old.Fresh && Status() == empty);
                Console.WriteLine("PASS focus lost and stale selection rejected");

                var prior = new FillRequest(target, Eligible("MioPass"));
                Focus("MioOther");
                var current = Eligible("MioPass");
                stage = "stale interaction after returning to same field";
                Require(!prior.Choose(2) && Status() == empty);
                Console.WriteLine("PASS leave and return to same field invalidates selection");

                stage = "expiry and process identity";
                var expired = new FillRequest(target, current, 20);
                Thread.Sleep(60);
                Require(!expired.Choose(0) && Status() == empty);
                using (var self = Process.GetCurrentProcess())
                    Require(new WindowsTarget(self, window).Inspect() == null);
                Require(new WindowsTarget(child, PickerHandle()).Inspect() == null);
                Console.WriteLine("PASS timeout, wrong PID and wrong window rejected");

                stage = "extra events during focus transfer";
                var interruptedMove = new FillRequest(new InterruptedTarget(this, true), current);
                Require(!interruptedMove.Choose(2) && Status() == empty);
                Console.WriteLine("PASS extra focus events prevent any write, even if focus returns");

                stage = "focus change during fill";
                var interrupted = new FillRequest(new InterruptedTarget(this, false), Eligible("MioPass"));
                Require(!interrupted.Choose(0));
                stage = "only first field written";
                Await(delegate { return Status() == (english ? "One field filled" : "已填入一项"); });
                Require(!interrupted.Choose(1));
                Console.WriteLine("PASS focus changed after username, no password written, no retry");
                Passed = true;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FAIL {0} ({1})", stage, ex.GetType().Name);
            }
            finally { if (!child.HasExited) child.CloseMainWindow(); }
        }
    }
}
