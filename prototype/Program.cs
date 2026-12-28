using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;

namespace KagiMio
{
    internal sealed class Program
    {
        private readonly bool english;
        private readonly PickerWindow picker;
        private readonly BlockingCollection<Tuple<long, int>> actions =
            new BlockingCollection<Tuple<long, int>>();

        private Program(bool english)
        {
            this.english = english;
            picker = new PickerWindow(english);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            bool english = Array.IndexOf(args, "--en") >= 0;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var session = new Program(english);
            try
            {
                using (Process child = Process.Start(new ProcessStartInfo {
                    FileName = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MioFixture.exe"),
                    WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                    Arguments = english ? "--en" : "",
                    UseShellExecute = false
                }))
                {
                    app.Startup += delegate {
                        var worker = new Thread(delegate() { session.Run(child); }) { IsBackground = true };
                        worker.SetApartmentState(ApartmentState.MTA);
                        worker.Start();
                    };
                    int code = app.Run();
                    if (!child.HasExited)
                    {
                        child.CloseMainWindow();
                        child.WaitForExit(2000);
                    }
                    return code;
                }
            }
            catch (Exception)
            {
                return Fail(english);
            }
        }

        private static int Fail(bool english)
        {
            string message = english ? "Could not start the local demo. Rebuild both programs and try again."
                                     : "本地演示无法启动。请重新编译两个程序后重试。";
#if SELF_TEST
            Console.Error.WriteLine(message);
#else
            MessageBox.Show(message, "KagiMio", MessageBoxButton.OK, MessageBoxImage.Warning);
#endif
            return 1;
        }

        private void Run(Process child)
        {
            int code = 0;
            try
            {
                var timer = Stopwatch.StartNew();
                while (!child.HasExited && child.MainWindowHandle == IntPtr.Zero &&
                       timer.ElapsedMilliseconds < 15000)
                {
                    Thread.Sleep(50);
                    child.Refresh();
                }
                if (child.HasExited || child.MainWindowHandle == IntPtr.Zero)
                    throw new InvalidOperationException();
                var target = new WindowsTarget(child, child.MainWindowHandle);
#if SELF_TEST
                var tests = new SelfTest(child, picker, target, english);
                var verifier = new Thread(tests.Run) { IsBackground = true };
                verifier.SetApartmentState(ApartmentState.MTA);
                verifier.Start();
#endif
                Watch(child, target);
#if SELF_TEST
                code = tests.Passed && SelfTest.CompletedFills == 3 ? 0 : 1;
                if (code == 0) Console.WriteLine("PASS all three post-write verifications succeeded");
#endif
            }
            catch (Exception)
            {
                code = Fail(english);
            }
            picker.Dispatcher.BeginInvoke(new Action(delegate { Application.Current.Shutdown(code); }));
        }

        // Only opaque presentation numbers and indices cross the dispatcher boundary.
        private void Present(Rect anchor, long number)
        {
            picker.Dispatcher.BeginInvoke(new Action(delegate {
                picker.Present(anchor, DemoVault.Names(english), DemoVault.Logins(),
                    delegate(int index) { actions.Add(Tuple.Create(number, index)); },
                    delegate { actions.Add(Tuple.Create(number, -1)); });
            }));
        }

        private void Watch(Process child, IFillTarget target)
        {
            FillRequest active = null;
            IntPtr suppressed = IntPtr.Zero;
            long number = 0;
            while (!child.HasExited)
            {
                Tuple<long, int> action;
                bool clicked = actions.TryTake(out action, 90);
                if (active != null && (!active.Fresh || (clicked && action.Item1 == number)))
                {
                    picker.Dispatcher.BeginInvoke(new Action(picker.Hide));
                    if (clicked && action.Item1 == number && action.Item2 >= 0)
                    {
#if SELF_TEST
                        if (active.Choose(action.Item2)) SelfTest.CompletedFills++;
#else
                        active.Choose(action.Item2);
#endif
                    }
                    suppressed = active.LastInteraction;
                    active = null;
                }

                TargetFrame frame = target.Inspect();
                if (active != null && !active.Frame.Matches(frame))
                {
                    picker.Dispatcher.BeginInvoke(new Action(picker.Hide));
                    active = null;
                }
                if (active == null && frame != null && frame.Interaction != suppressed)
                {
                    active = new FillRequest(target, frame);
                    Present(frame.Anchor, ++number);
                }
            }
        }
    }
}
