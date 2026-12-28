using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace KagiMio.Compatibility
{
    // Compiled only into Checks.exe. Each case uses a fresh process and an
    // unmodified, locally launched sample. The test UI asks for one real click.
    internal static class Suite
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint processId);
        static readonly string[] All = { "win32", "winui", "electron", "qt" };

        private static Process Start(string stack, bool english)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            return Process.Start(new ProcessStartInfo {
                FileName=Path.Combine(dir,"Checks.exe"), WorkingDirectory=dir, UseShellExecute=false,
                Arguments=stack + (english ? " --en" : "")
            });
        }

        public static int Run(string mode, bool english)
        {
            bool success=true;
            if (mode=="all")
            {
                foreach (string stack in All)
                using (var child=Start(stack,english))
                {
                    child.WaitForExit();
                    Console.WriteLine("END {0} exit={1}",stack,child.ExitCode);
                    if (child.ExitCode!=0) success=false;
                }
                return success ? 0 : 1;
            }

            bool win32Only=mode=="guided-win32";
            bool allOnly=mode=="guided-all";
            var cases=win32Only ? new[] { "win32" } : allOnly ? All : Enumerable.Repeat("electron",3).Concat(All).ToArray();
            int index=0, result=1;
            bool running=false;
            var panel=new StackPanel { Margin=new Thickness(22,16,22,16) };
            var text=new TextBlock { FontSize=15, TextWrapping=TextWrapping.Wrap, Height=78,
                Text=english ? "Three fresh Electron sessions, then four local samples. Only fictional accounts are used. Leave the test windows in front."
                    : "先独立验证 3 次 Electron，再依次验证 4 个本地样本。\n全程只用虚构账号。开始后请让测试窗口保持在前台。" };
            if (win32Only) text.Text=english
                ? "One local Win32 sample. Only fictional accounts are used. Leave the test window in front."
                : "本次只验证一个 Win32 本地样本。\n全程只用虚构账号。开始后请让测试窗口保持在前台。";
            if (allOnly) text.Text=english
                ? "Four local samples. Only fictional accounts are used. Leave the test windows in front."
                : "本次依次验证 Win32、WinUI、Electron 和 Qt。\n全程只用虚构账号。开始后请让测试窗口保持在前台。";
            var button=new Button { Content=english ? "Start checks" : "开始验证",
                Height=36, FontSize=15, IsDefault=false };
            panel.Children.Add(text);
            panel.Children.Add(button);
            var window=new Window { Content=panel, Title=win32Only ? "KagiMio · Win32" :
                allOnly ? "KagiMio · 兼容性 / Compatibility" : "KagiMio · Electron",
                WindowStartupLocation=WindowStartupLocation.CenterScreen,
                Width=460, Height=200, ResizeMode=ResizeMode.NoResize };
            var clock=Stopwatch.StartNew();
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(100) };
            Process current=null;
            Func<bool> inFront=delegate {
                return window.IsVisible && new WindowInteropHelper(window).Handle==GetForegroundWindow();
            };
            button.Click+=delegate {
                if (running || !inFront()) return;
                running=true;
                button.IsEnabled=false;
                button.Content=english ? "Checking…" : "验证中…";
                clock.Restart();
            };
            timer.Tick+=delegate {
                if (current!=null)
                {
                    if (!current.HasExited) return;
                    int code=current.ExitCode;
                    Console.WriteLine("END {0}/{1} {2} exit={3}",index+1,cases.Length,cases[index],code);
                    if (code!=0) success=false;
                    current.Dispose();
                    current=null;
                    clock.Restart();
                    if (++index==cases.Length)
                    {
                        result=success ? 0 : 1;
                        window.Close();
                        return;
                    }
                }
                if (clock.ElapsedMilliseconds>(running ? 6000 : 120000))
                {
                    Console.Error.WriteLine(running ? "STOP launcher did not regain foreground naturally" :
                        "STOP no start confirmation within 120s");
                    window.Close();
                    return;
                }
                // Never activate our own launcher. Wait for the normal return of
                // foreground after the previously active sample has closed.
                if (!running || !inFront() || clock.ElapsedMilliseconds<220) return;
                if (index==cases.Length-All.Length) Console.WriteLine("== all ==");
                text.Text=String.Format(english ? "Checking {0}/{1} · {2}" : "正在验证 {0}/{1} · {2}",
                    index+1,cases.Length,cases[index]);
                current=Start(cases[index],english);
                bool granted=inFront() && !current.HasExited && AllowSetForegroundWindow((uint)current.Id);
                Console.WriteLine("START {0}/{1} {2} grantToChecker={3}",index+1,cases.Length,cases[index],granted);
            };
            timer.Start();
            try { window.ShowDialog(); }
            finally
            {
                timer.Stop();
                if (current!=null) current.Dispose();
            }
            return result;
        }
    }
}
