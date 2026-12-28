using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace KagiMio.Compatibility
{
    // Only compiled into Checks.exe. Read the ordinary visible count and the
    // fictional username here. Never read the text of any password control.
    internal sealed class Checks
    {
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool IsChild(IntPtr root, IntPtr node);
        private readonly string stack;
        private bool Electron { get { return stack=="electron" || stack=="electron-accessible"; } }
        private readonly Process child;
        private readonly Inspector inspector;
        private readonly Session session;
        private readonly PickerWindow view;
        private readonly IntPtr hwnd;
        private string stage;
        public volatile bool Passed;

        public Checks(string stack, Process child, Inspector inspector, Session session, PickerWindow view)
        {
            this.stack=stack;
            this.child=child;
            this.inspector=inspector;
            this.session=session;
            this.view=view;
            hwnd=inspector.Events.Window;
        }

        private static void Require(bool ok)
        {
            if (!ok) throw new InvalidOperationException();
        }

        private void Until(string task, Func<bool> ready)
        {
            stage = task;
            var clock = Stopwatch.StartNew();
            while (!ready())
            {
                if (clock.ElapsedMilliseconds > 6500) throw new TimeoutException();
                Thread.Sleep(50);
            }
        }

        private static AutomationElement[] All(IntPtr window, ControlType type)
        {
            return AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, type))
                .Cast<AutomationElement>().ToArray();
        }

        // Ordered fields are used only to drive the test, never to identify
        // a target in the autofill client. Order is search, username, password.
        private static AutomationElement[] Edits(IntPtr window)
        {
            return All(window, ControlType.Edit).OrderBy(e => e.Current.BoundingRectangle.Top).ToArray();
        }

        private void Describe()
        {
            var inputs = Edits(hwnd);
            Console.WriteLine("UIA edits={0}", inputs.Length);
            foreach (var e in inputs)
            {
                var info = e.Current;
                string role = Inspector.Label(info.Name, "用户名", "Username") ? "user" :
                    Inspector.Label(info.Name, "搜索", "Search") ? "search" :
                    Inspector.Label(info.Name, "密码", "Password") ? "password" : "other";
                object value;
                Console.WriteLine("  {0} pidMatch={1} password={2} visible={3} focusable={4} valuePattern={5}",
                    role, info.ProcessId==child.Id, info.IsPassword,!info.IsOffscreen,info.IsKeyboardFocusable,
                    e.TryGetCurrentPattern(ValuePattern.Pattern, out value));
            }
        }

        private bool Showing()
        {
            return view.Dispatcher.Invoke(new Func<bool>(delegate { return view.IsVisible; }));
        }

        private void Focus(int index)
        {
            stage = "focus " + index;
            if (Electron && !inspector.Events.InFront)
            {
                stage="Electron lost foreground before focus";
                throw new InvalidOperationException();
            }
            var edit = Edits(hwnd)[index];
            Require(edit.Current.ProcessId == child.Id);
            Require(inspector.Events.InFront);
            edit.SetFocus();
            Thread.Sleep(60);
            Until("confirm focus " + index, delegate {
                return inspector.Events.InFront && Edits(hwnd)[index].Current.HasKeyboardFocus;
            });
        }

        private Fields Open(int index)
        {
            Focus(index);
            Fields result = null;
            Until("detect " + index, delegate {
                result = inspector.Inspect();
                return result != null && result.PasswordFocused == (index==2);
            });
            Until("show picker", Showing);
            Thread.Sleep(90);
            Require(result.Matches(inspector.Inspect()));
            return result;
        }

        private static Button Find(DependencyObject node, string id)
        {
            var button = node as Button;
            if (button != null && AutomationProperties.GetAutomationId(button)==id) return button;
            for (int i=0; i<VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var match = Find(VisualTreeHelper.GetChild(node,i), id);
                if (match!=null) return match;
            }
            return null;
        }

        private void Choose(string id)
        {
            stage = "invoke picker button";
            view.Dispatcher.Invoke(new Action(delegate {
                Require(view.IsVisible && !view.IsActive && inspector.Events.InFront);
                var button = Find(view, id);
                Require(button!=null && button.IsVisible);
                var peer = UIElementAutomationPeer.CreatePeerForElement(button);
                ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            }));
            Until("dismiss picker", delegate { return !Showing(); });
        }

        private bool UserIs(string expected)
        {
            var edit = Edits(hwnd)[1];
            if (edit.Current.ProcessId != child.Id || edit.Current.IsPassword ||
                !Inspector.Label(edit.Current.Name, "用户名", "Username")) return false;
            var value = (ValuePattern)edit.GetCurrentPattern(ValuePattern.Pattern);
            return value.Current.Value == expected;
        }

        private bool LengthIs(int n)
        {
            return All(hwnd, ControlType.Text).Any(e => e.Current.ProcessId == child.Id &&
                (e.Current.Name == "密码长度 " + n || e.Current.Name == "Password length " + n));
        }

        private void Search()
        {
            Focus(0);
            Thread.Sleep(180);
            Require(inspector.Inspect()==null && !Showing());
        }

        private void Fill(int field, int index)
        {
            int completed = session.Completed;
            Open(field);
            Choose("MioPick"+index);
            Until("write receipt", delegate { return session.Completed == completed+1; });
            Until("username", delegate { return UserIs(DemoVault.Logins()[index]); });
            if (stack!="win32-plain")
                Until("password length", delegate { return LengthIs(DemoVault.Password(index).Length); });
            Thread.Sleep(180);
            Require(!Showing() && inspector.Events.InFront);
            Console.WriteLine("PASS fill from {0}, choice {1}, username and {2}, no immediate reopening",
                field==1?"username":"password",index+1,stack=="win32-plain"?"writer return only":"length");
            Search();
        }

        private void ButtonCommand(string zh, string en)
        {
            stage = "sample command " + en;
            var button = All(hwnd, ControlType.Button).Single(b => Inspector.Label(b.Current.Name,zh,en));
            Require(inspector.Events.InFront && button.Current.ProcessId==child.Id);
            ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            Thread.Sleep(160);
            int stable=0;
            Console.WriteLine("Win32 rebuild {0} rootAlive={1} foreground={2} noForeground={3}",
                en,inspector.Events.RootAlive,inspector.Events.InFront,GetForegroundWindow()==IntPtr.Zero);
            Until("stable rebuild " + en, delegate {
                Require(inspector.Events.RootAlive);
                stable=inspector.Events.InFront ? stable+1 : 0;
                return stable>=3;
            });
        }

        private void Win32Challenges()
        {
            var stale = new Request(inspector, Open(1));
            ButtonCommand("重置表单","Reset form");
            var rebuilt=Open(1);
            Require(!stale.Last.SameForm(rebuilt) && !stale.Fill(0) && UserIs("") && LengthIs(0));
            Console.WriteLine("PASS destroyed and recreated controls rejected");

            ButtonCommand("设置新密码","Change password");
            Focus(1);
            Thread.Sleep(200);
            Require(Edits(hwnd).Length==4 && inspector.Inspect()==null && !Showing());
            Console.WriteLine("PASS multiple password fields rejected");
            ButtonCommand("返回登录","Back to sign in");
            ButtonCommand("注册","Sign up");
            Focus(2);
            Thread.Sleep(210);
            Require(Edits(hwnd).Length==3 && inspector.Inspect()==null && !Showing());
            Console.WriteLine("PASS single new password field rejected");
            ButtonCommand("登录","Sign in");

            var original = new Request(inspector, Open(1));
            using (var copy = Launcher.Start())
            {
                try
                {
                    var copyWindow = Launcher.MainHandle(copy);
                    Edits(copyWindow)[1].SetFocus();
                    Until("same-title foreground", delegate { return Signals.ForegroundOf(copy,copyWindow)!=IntPtr.Zero; });
                    Require(inspector.Inspect()==null && !original.Fill(0));
                    Console.WriteLine("PASS separate same-title process rejected");
                }
                finally { if (!copy.HasExited) { copy.CloseMainWindow(); copy.WaitForExit(2000); } }
            }
        }

        public void Run()
        {
            try
            {
                if (Electron)
                {
                    stage="Electron lost foreground after document detection";
                    Require(inspector.Events.InFront);
                    Console.WriteLine("PASS stable foreground Electron window and visible document fields");
                }
                else
                {
                    stage = "activate sample";
                    Thread.Sleep(450);
                    bool active=inspector.Events.InFront || SetForegroundWindow(hwnd);
                    Console.WriteLine("activation={0} foreground={1}",active,inspector.Events.InFront);
                    Until("initial foreground", delegate { return inspector.Events.InFront; });
                    if (stack=="winui")
                    {
                        var root = AutomationElement.FromHandle(hwnd);
                        try { root.SetFocus(); } catch (InvalidOperationException) {}
                        foreach (AutomationElement element in root.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition))
                            if (element.Current.ControlType == ControlType.Document)
                                Console.WriteLine("web document focusable={0}",element.Current.IsKeyboardFocusable);
                        Thread.Sleep(500);
                    }
                    Until("find three fields", delegate { return Edits(hwnd).Length>=3; });
                }
                Describe();
                Search();
                Console.WriteLine("PASS search ignored");
                if (Electron)
                {
                    stage="simulated stale document ID";
                    var prior=Open(1);
                    Require(prior.DocumentId!=null && prior.DocumentId.Length>0);
                    prior.DocumentId=(int[])prior.DocumentId.Clone();
                    prior.DocumentId[0]^=1;
                    Require(!new Request(inspector,prior).Fill(0) && UserIs("") && LengthIs(0));
                    Console.WriteLine("PASS simulated document ID mismatch rejected");
                    Search();
                }
                var early = new Request(inspector, Open(1));
                int before = inspector.Events.Focus;
                int beforeAccessible = inspector.Events.AccessibleFocus;
                Focus(0); Focus(1);
                Thread.Sleep(140);
                stage = "transient focus loss";
                Console.WriteLine("Observed focus changes: WinEvent {0}, UIA {1}",
                    inspector.Events.Focus-before, inspector.Events.AccessibleFocus-beforeAccessible);
                Require(inspector.Events.Focus!=before || inspector.Events.AccessibleFocus!=beforeAccessible);
                Require(!early.Fill(0));
                Console.WriteLine("PASS transient focus change rejected, OS events={0}", inspector.Events.Focus-before);
                Search();
                Fill(1,0);
                Fill(2,1);
                Fill(1,2);
                if (stack=="win32-plain") { Passed=true; return; }

                var frame = Open(2);
                Require(Fields.Hit(frame.Anchor, new Point(frame.Anchor.Left+2,frame.Anchor.Top+2)) &&
                    !Fields.Hit(frame.Anchor,new Point(frame.Anchor.Left-2,frame.Anchor.Top-2)));
                Choose("MioDismiss");
                Thread.Sleep(220);
                Require(!Showing());
                Console.WriteLine("PASS same-field hit logic and dismiss");

                Search();
                var outdated = new Request(inspector, Open(1));
                Search();
                Require(!outdated.Fill(0) && UserIs(DemoVault.Logins()[2]));
                Console.WriteLine("PASS lost focus rejected");

                var expired = new Request(inspector, Open(2), 25);
                Thread.Sleep(40);
                Require(!expired.Fill(0));
                Console.WriteLine("PASS expired choice rejected");

                var interrupted = new Request(inspector, Open(1));
                interrupted.AfterUser = delegate { Focus(0); };
                Require(!interrupted.Fill(1) && UserIs(DemoVault.Logins()[1]) &&
                    LengthIs(DemoVault.Password(2).Length) && !interrupted.Fill(0));
                Console.WriteLine("PASS focus change after username prevented password write");

                if (stack=="win32") Win32Challenges();
                Passed=true;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("FAIL {0} ({1})",stage,error.GetType().Name);
                Console.Error.WriteLine("foreground={0}",inspector.Events.InFront);
                Console.Error.WriteLine("childActive={0}",IsChild(hwnd,GetForegroundWindow()));
                try { if (!Electron || inspector.Events.InFront) Describe(); } catch (Exception) {}
            }
            finally { if (!child.HasExited) child.CloseMainWindow(); }
        }
    }
}
