using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace KagiMio.Compatibility
{
    // Electron can have invisible or auxiliary top-level windows. A process's
    // first enumerated HWND is not evidence that it is the active browser.
    internal static class ElectronWindow
    {
        private delegate bool Visit(IntPtr hwnd, IntPtr state);
        [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, Visit proc, IntPtr state);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
        [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int GetStyle(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out Box box);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint processId);
        [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left,Top,Right,Bottom; }
#if VERIFY
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

#endif

        public static bool Eligible(Process sample, IntPtr hwnd)
        {
            Box box;
            return Signals.OwnedWindow(sample,hwnd) && IsWindowEnabled(hwnd) &&
                GetWindow(hwnd,4)==IntPtr.Zero && (GetStyle(hwnd,-20) & 0x08000080)==0 &&
                GetClientRect(hwnd,out box) && box.Right>box.Left && box.Bottom>box.Top;
        }

        public static IntPtr Discover(Process sample)
        {
#if VERIFY
            var initialFront = GetForegroundWindow();
            bool mayAsk = true, requested = false, accepted = false;
            int maxVisible = 0, maxEligible = 0, activeSamples = 0;
            var elapsed = Stopwatch.StartNew();
            bool granted =
#endif
            // Only transfer a launch privilege Windows already gave the parent.
            AllowSetForegroundWindow((uint)sample.Id);
            IntPtr previous = IntPtr.Zero;
            int frontCount = 0;
            while (!sample.HasExited)
            {
#if VERIFY
                if (elapsed.ElapsedMilliseconds>=12000) break;
                if (GetForegroundWindow()!=initialFront) mayAsk = false;
#endif
                int visible = 0, eligible = 0;
                IntPtr current = IntPtr.Zero;
                sample.Refresh();
                foreach (ProcessThread thread in sample.Threads)
                {
                    EnumThreadWindows((uint)thread.Id, delegate(IntPtr hwnd, IntPtr state) {
                        if (Signals.OwnedWindow(sample,hwnd)) visible++;
                        if (Eligible(sample,hwnd)) { current=hwnd; eligible++; }
                        return true;
                    }, IntPtr.Zero);
                }
                if (eligible!=1) current=IntPtr.Zero;
                if (current!=previous) frontCount=0;
                bool front = current!=IntPtr.Zero && Signals.ForegroundOf(sample,current)!=IntPtr.Zero;
#if VERIFY
                maxVisible = Math.Max(visible,maxVisible);
                maxEligible = Math.Max(eligible,maxEligible);
                if (front) { activeSamples++; mayAsk=false; }
                // Single ordinary launch request, only if no other foreground
                // transition has been seen. Never retry after loss or refusal.
                if (granted && mayAsk && current!=IntPtr.Zero && current==previous &&
                    GetForegroundWindow()==initialFront && Eligible(sample,current))
                {
                    mayAsk=false;
                    requested=true;
                    accepted=SetForegroundWindow(current);
                }
#endif
                previous=current;
                frontCount = front ? frontCount+1 : 0;
                if (frontCount>=3) break;
                Thread.Sleep(80);
            }
#if VERIFY
            Console.WriteLine("Electron window ms={0} visibleMax={1} eligibleMax={2} grant={3} requested={4} accepted={5} foregroundSamples={6} stable={7} exited={8}",
                elapsed.ElapsedMilliseconds,maxVisible,maxEligible,granted,requested,accepted,activeSamples,frontCount>=3,sample.HasExited);
#endif
            return frontCount>=3 ? previous : IntPtr.Zero;
        }

        // Always require a unique visible Document owned by the browser process.
        // The same routine is used on each revalidation, not just at startup.
        public static AutomationElement Document(AutomationElement root, int pid)
        {
            var documents = root.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document));
            AutomationElement result=null;
            foreach (AutomationElement node in documents)
            {
                if (node.Current.ProcessId!=pid) return null;
                if (node.Current.IsOffscreen) continue;
                if (result!=null) return null;
                node.GetCurrentPropertyValue(AutomationElement.IsKeyboardFocusableProperty);
                result=node;
            }
            return result;
        }
    }
}
