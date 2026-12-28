using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;

namespace KagiMio.Compatibility
{
    // Counts ordinary OS events only for our own sample process. Never install a
    // keyboard hook, inject a DLL, or subscribe to unrelated applications' UIA trees.
    internal sealed class Signals : IDisposable
    {
        private delegate void EventProc(IntPtr hook, uint type, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module,
            EventProc callback, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool IsChild(IntPtr root, IntPtr hwnd);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int metric);
        [DllImport("user32.dll")] static extern bool GetPhysicalCursorPos(out XY point);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(XY point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, int flag);
        [StructLayout(LayoutKind.Sequential)] private struct XY { public int x, y; }

        private readonly List<IntPtr> handles = new List<IntPtr>();
        private readonly EventProc callback;
        private readonly DispatcherTimer timer;
        private readonly int primary = GetSystemMetrics(23) == 0 ? 1 : 2;
        private readonly Process process;
        private readonly uint rootThread;
        public readonly IntPtr Window;
        private bool wasFront, wasDown;
        private volatile bool rootDestroyed;
        private int focus, invalidations;
        private int accessibleFocus;
        private AutomationFocusChangedEventHandler focusHandler;
        public bool Watching { get { return Volatile.Read(ref focusHandler) != null; } }
        public int AccessibleFocus { get { return Volatile.Read(ref accessibleFocus); } }
        public int Focus { get { return Volatile.Read(ref focus); } }
        public int Other { get { return Volatile.Read(ref invalidations); } }
        private readonly object gate = new object();
        private Point? lastClick;
        private int clickVersion;

        public Signals(Process process, IntPtr window)
        {
            this.process = process;
            Window = window;
            uint owner;
            rootThread=GetWindowThreadProcessId(window,out owner);
            if (rootThread==0 || owner!=process.Id || GetAncestor(window,2)!=window)
                throw new InvalidOperationException("Expected sample window unavailable");
            callback = OnEvent;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            try
            {
                Listen(0x8005); // EVENT_OBJECT_FOCUS
                Listen(0x8001); // EVENT_OBJECT_DESTROY
                Listen(3);      // EVENT_SYSTEM_FOREGROUND
                timer.Tick += Tick;
                timer.Start();
            }
            catch { Dispose(); throw; }
        }

        public static bool OwnedWindow(Process child, IntPtr window)
        {
            uint pid;
            return window!=IntPtr.Zero && !child.HasExited &&
                GetWindowThreadProcessId(window,out pid)!=0 && pid==child.Id &&
                GetAncestor(window,2)==window && IsWindowVisible(window) && !IsIconic(window);
        }

        public static IntPtr ForegroundOf(Process child, IntPtr window)
        {
            IntPtr front = GetForegroundWindow();
            if (window == IntPtr.Zero || front == IntPtr.Zero || child.HasExited) return IntPtr.Zero;
            if (front != window && (!IsChild(window,front) || GetAncestor(front,2)!=window))
                return IntPtr.Zero;
            uint owner, target;
            uint thread = GetWindowThreadProcessId(window, out owner);
            if (thread==0 || owner!=child.Id || GetWindowThreadProcessId(front,out target)!=thread ||
                target!=owner || IsIconic(window) || !IsWindowVisible(front) || !IsWindowVisible(window))
                return IntPtr.Zero;
            return front;
        }

        public bool RootAlive
        {
            get
            {
                uint owner;
                if (!rootDestroyed && (GetWindowThreadProcessId(Window,out owner)!=rootThread ||
                    owner!=process.Id || GetAncestor(Window,2)!=Window)) rootDestroyed=true;
                return !rootDestroyed;
            }
        }
        public IntPtr Foreground { get { return RootAlive ? ForegroundOf(process, Window) : IntPtr.Zero; } }
        public bool BrowserRoot { get { return !rootDestroyed && ElectronWindow.Eligible(process,Window); } }
        public bool InFront { get { return Foreground != IntPtr.Zero; } }

        // UIA's dedicated FocusChanged event is not root-scoped. Listen only
        // during an active target observation. Never examine the sender or event
        // arguments. Any change makes a previous candidate ineligible.
        public void WatchFocus(bool eligible)
        {
            if (eligible && InFront)
            {
                if (focusHandler != null) return;
                focusHandler = delegate { Interlocked.Increment(ref accessibleFocus); };
                Automation.AddAutomationFocusChangedEventHandler(focusHandler);
            }
            else if (focusHandler != null)
            {
                Automation.RemoveAutomationFocusChangedEventHandler(focusHandler);
                focusHandler = null;
            }
        }

        private void Listen(uint type)
        {
            var h = SetWinEventHook(type, type, IntPtr.Zero, callback, (uint)process.Id, 0, 0);
            if (h == IntPtr.Zero) throw new InvalidOperationException();
            handles.Add(h);
        }

        private void OnEvent(IntPtr hook, uint type, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (type == 0x8005)
            {
                Interlocked.Increment(ref focus);
            }
            else if (type == 3 || (type == 0x8001 && obj == 0))
            {
                // A child destruction revokes outstanding choices. Only the
                // actual top-level HWND's own lifetime ends the session.
                if (type==0x8001 && hwnd==Window && child==0) rootDestroyed=true;
                Interlocked.Increment(ref invalidations);
            }
        }

        private void Tick(object sender, EventArgs args)
        {
            bool front = InFront;
            if (front != wasFront)
            {
                wasFront = front;
                Interlocked.Increment(ref invalidations);
            }
            if (!front) { wasDown = false; return; }
            bool down = GetAsyncKeyState(primary) < 0;
            if (down && !wasDown)
            {
                XY p;
                if (GetPhysicalCursorPos(out p) && GetAncestor(WindowFromPoint(p), 2) == Window)
                {
                    lock (gate)
                    {
                        lastClick = new Point(p.x, p.y);
                        clickVersion = Interlocked.Increment(ref invalidations);
                    }
                }
            }
            wasDown = down;
        }

        public Point? TakeClick(int observed)
        {
            lock (gate)
            {
                if (clickVersion > observed) return null;
                var result = clickVersion == observed ? lastClick : null;
                lastClick = null;
                return result;
            }
        }

        public void Dispose()
        {
            timer.Stop();
            foreach (var h in handles) UnhookWinEvent(h);
            handles.Clear();
            GC.KeepAlive(callback);
        }
    }
}
