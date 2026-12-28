using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;

namespace KagiMio.Compatibility
{
    internal static class Launcher
    {
        private static readonly string Bin = AppDomain.CurrentDomain.BaseDirectory;
        private static readonly string Sources = Path.GetFullPath(Path.Combine(Bin, @"..\..\compat"));
        private static bool english;
        private static string stack;
        private static bool Electron { get { return stack=="electron" || stack=="electron-accessible"; } }
        private const int NoForeground=3, TreeUnavailable=4;

        public static Process Start()
        {
            string exe, arg = "", script = null;
            switch (stack)
            {
                case "win32":
                case "win32-plain":
                    exe = Path.Combine(Bin, @"win32\Login.exe");
                    if (stack=="win32-plain") arg = "--plain ";
                    break;
                case "winui":
                    exe = Path.Combine(Bin, @"winui\Login.exe");
                    if (!File.Exists(exe))
                    {
                        script = Path.Combine(Bin, @"winui\Login.dll");
                        exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                            @"dotnet\dotnet.exe");
                    }
                    break;
                case "electron":
                case "electron-accessible":
                    exe = Path.Combine(Bin, @"electron\dist\electron.exe");
                    script = Path.Combine(Sources, @"electron\main.js");
                    if (stack=="electron-accessible") arg = "--force-renderer-accessibility ";
                    break;
                case "qt":
                    string runtime = Path.Combine(Bin, @"qt\pythonw.txt");
                    if (!File.Exists(runtime)) return null;
                    exe = File.ReadAllText(runtime).Trim();
                    if (exe.Length < 4 || exe[1]!=':' || exe[2]!='\\' || !Char.IsLetter(exe[0]) ||
                        !String.Equals(Path.GetFileName(exe),"pythonw.exe",StringComparison.OrdinalIgnoreCase) ||
                        !String.Equals(Path.GetFullPath(exe),exe,StringComparison.OrdinalIgnoreCase) ||
                        new DriveInfo(exe.Substring(0,3)).DriveType != DriveType.Fixed) return null;
                    script = Path.Combine(Sources, @"qt\main.py");
                    if (!Directory.Exists(Path.Combine(Bin, @"qt\packages\PySide6"))) return null;
                    arg = "-I -B ";
                    break;
                default: return null;
            }
            if (!File.Exists(exe) || (script != null && !File.Exists(script))) return null;
            if (script != null) arg += "\"" + script + "\" ";
            var info = new ProcessStartInfo {
                FileName = exe, WorkingDirectory = Path.GetDirectoryName(exe),
                Arguments = arg + (english ? "--en" : ""), UseShellExecute = false
            };
            if (stack == "electron" || stack == "electron-accessible")
            {
                info.EnvironmentVariables.Remove("ELECTRON_RUN_AS_NODE");
                info.EnvironmentVariables.Remove("NODE_OPTIONS");
                info.EnvironmentVariables.Remove("NODE_PATH");
            }
            return Process.Start(info);
        }

        public static IntPtr MainHandle(Process sample)
        {
            if (Electron) return ElectronWindow.Discover(sample);
            var time = Stopwatch.StartNew();
            while (!sample.HasExited && time.ElapsedMilliseconds < 20000)
            {
                sample.Refresh();
                IntPtr current = sample.MainWindowHandle;
                if (current!=IntPtr.Zero) return current;
                Thread.Sleep(80);
            }
            throw new InvalidOperationException("window not ready");
        }

#if VERIFY
        // The automated driver has a bounded wait. The interactive watcher
        // simply suspends discovery on loss and resumes with a new request.
        private static int WaitForDocument(Process sample, Signals events)
        {
            var wait = Stopwatch.StartNew();
            int maxEdits = 0, documents = 0;
            while (!sample.HasExited && wait.ElapsedMilliseconds < 6500)
            {
                if (!events.InFront || !ElectronWindow.Eligible(sample,events.Window)) return NoForeground;
                try
                {
                    var root = AutomationElement.FromHandle(events.Window);
                    if (root.Current.ProcessId!=sample.Id ||
                        root.Current.NativeWindowHandle!=events.Window.ToInt32()) return NoForeground;
                    var doc=ElectronWindow.Document(root,sample.Id);
                    if (doc!=null && events.InFront)
                    {
                        documents++;
                        int visible=0;
                        foreach (AutomationElement edit in doc.FindAll(TreeScope.Descendants,
                            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit)))
                            if (edit.Current.ProcessId==sample.Id && !edit.Current.IsOffscreen) visible++;
                        maxEdits=Math.Max(maxEdits,visible);
                        if (visible==3 && wait.ElapsedMilliseconds<6500)
                        {
                            Console.WriteLine("Electron document ms={0} edits={1}",wait.ElapsedMilliseconds,visible);
                            return events.InFront && ElectronWindow.Eligible(sample,events.Window) ? 0 : NoForeground;
                        }
                    }
                }
                catch (ElementNotAvailableException) {} // The initial blank document can be replaced.
                catch (COMException) {}
                Thread.Sleep(90);
            }
            Console.WriteLine("Electron tree ms={0} documents={1} editsMax={2}",wait.ElapsedMilliseconds,documents,maxEdits);
            return events.InFront ? TreeUnavailable : NoForeground;
        }
#endif

        private static int Report(int code)
        {
            string message = code == 2
                ? (english ? "Sample unavailable. Check the platform and prepare its dependencies."
                           : "样本未就绪。请检查平台名称和对应的依赖准备步骤。")
                : (english ? "The sample could not run. Close previous samples and try again."
                           : "本地样本无法运行，请关闭上一次演示后重试。");
            if (code==NoForeground)
                message = english ? "Electron: stable foreground window not confirmed or lost."
                                  : "未确认稳定的 Electron 前台窗口，或该窗口已失焦。";
            if (code==TreeUnavailable)
                message = english ? "Electron: document or three visible fields unavailable after 6.5 seconds."
                                  : "Electron 前台已确认，但 6.5 秒内未获得完整的文档与三个可见输入框。";
#if VERIFY
            Console.Error.WriteLine((code == 2 ? "UNAVAILABLE " : "FAIL ") + message);
#else
            MessageBox.Show(message, "KagiMio", MessageBoxButton.OK, MessageBoxImage.Warning);
#endif
            return code==2 ? 2 : 1;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            stack = "win32";
            foreach (var arg in args)
                if (arg == "--en") english = true; else stack = arg.ToLowerInvariant();
#if VERIFY
            Console.WriteLine("== {0} | {1} ==", stack, english ? "English" : "zh-CN");
#endif
            try
            {
#if VERIFY
                if (stack=="guided" || stack=="guided-win32" || stack=="guided-all" || stack=="all")
                    return Suite.Run(stack,english);
#endif
                using (var sample = Start())
                {
                    if (sample == null) return Report(2);
                    try
                    {
                        var main = MainHandle(sample);
                        return Run(sample, main);
                    }
                    finally
                    {
                        if (!sample.HasExited) { sample.CloseMainWindow(); sample.WaitForExit(2500); }
                    }
                }
            }
            catch (Exception) { return Report(1); }
        }

        private static int Run(Process child, IntPtr window)
        {
            if (window==IntPtr.Zero)
            {
#if !VERIFY
                if (child.HasExited) return 0;
#endif
                return Report(NoForeground);
            }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var view = new PickerWindow(english);
            var session = new Session(view, english);
            using (var events = new Signals(child, window))
            {
                var inspector = new Inspector(child.Id, events, stack=="win32" || stack=="win32-plain",
                    stack=="winui", Electron);
                app.Startup += delegate
                {
                    var worker = new Thread(delegate() {
                        int code = 0;
                        try
                        {
#if VERIFY
                            if (Electron)
                            {
                                code=WaitForDocument(child,events);
                                if (code!=0)
                                {
                                    app.Dispatcher.BeginInvoke(new Action(delegate { app.Shutdown(code); }));
                                    return;
                                }
                            }
                            var test = new Checks(stack, child, inspector, session, view);
                            var testWorker = new Thread(test.Run) { IsBackground=true };
                            testWorker.SetApartmentState(ApartmentState.MTA);
                            testWorker.Start();
#endif
                            session.Watch(child, inspector);
#if VERIFY
                            code = test.Passed ? 0 : 1;
#endif
                        }
                        catch (Exception) { code = 1; }
                        finally { events.WatchFocus(false); }
                        app.Dispatcher.BeginInvoke(new Action(delegate { app.Shutdown(code); }));
                    }) { IsBackground = true };
                    worker.SetApartmentState(ApartmentState.MTA);
                    worker.Start();
                };
                int result=app.Run();
                return result==NoForeground || result==TreeUnavailable ? Report(result) : result;
            }
        }
    }
}
