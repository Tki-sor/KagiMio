using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;

namespace KagiMio
{
    // This adapter is scoped to one launched Process and one immutable top-level HWND.
    // It never walks the desktop or examines the focused element in another application.
    internal sealed class WindowsTarget : IFillTarget
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr GetProp(IntPtr hwnd, string name);

        private readonly Process child;
        private readonly IntPtr window;

        public WindowsTarget(Process child, IntPtr window)
        {
            this.child = child;
            this.window = window;
        }

        private bool InFront()
        {
            uint pid;
            return window != IntPtr.Zero && GetForegroundWindow() == window &&
                GetWindowThreadProcessId(window, out pid) != 0 && pid == child.Id &&
                !child.HasExited && IsWindowVisible(window) && !IsIconic(window);
        }

        // The fixture increments this counter on clicks, focus changes and deactivation.
        // It invalidates a previous choice, but cannot establish eligibility for a fill.
        private IntPtr Interaction { get { return GetProp(window, "KagiMio.Click"); } }

        private static bool Usable(Rect r)
        {
            return !r.IsEmpty && r.Width > 0 && r.Height > 0 &&
                !double.IsInfinity(r.Width + r.Height + Math.Abs(r.X) + Math.Abs(r.Y)) &&
                !double.IsNaN(r.X + r.Y);
        }

        private ValuePattern Writable(AutomationElement edit, bool password)
        {
            object raw;
            var info = edit.Current;
            if (info.ProcessId != child.Id || info.ControlType != ControlType.Edit ||
                info.IsPassword != password || info.IsOffscreen || !info.IsEnabled ||
                !info.IsKeyboardFocusable || !Usable(info.BoundingRectangle) ||
                !edit.TryGetCurrentPattern(ValuePattern.Pattern, out raw)) return null;
            var pattern = raw as ValuePattern;
            return pattern != null && !pattern.Current.IsReadOnly ? pattern : null;
        }

        private TargetFrame Capture(out AutomationElement username, out ValuePattern user, out ValuePattern pass)
        {
            username = null;
            user = pass = null;
            if (!InFront()) return null;
            IntPtr serial = Interaction;
            if (serial == IntPtr.Zero) return null;
            var root = AutomationElement.FromHandle(window);
            if (root == null || root.Current.ProcessId != child.Id ||
                root.Current.NativeWindowHandle != window.ToInt32() ||
                root.Current.AutomationId != "MioTestWindow" ||
                root.Current.ControlType != ControlType.Window) return null;

            var edits = root.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
            AutomationElement password = null;
            foreach (AutomationElement edit in edits)
            {
                switch (edit.Current.AutomationId)
                {
                    case "MioUser":
                        if (username != null) return null;
                        username = edit;
                        break;
                    case "MioPass":
                        if (password != null) return null;
                        password = edit;
                        break;
                }
            }
            if (username == null || password == null) return null;
            bool onPassword = password.Current.HasKeyboardFocus;
            if (username.Current.HasKeyboardFocus == onPassword) return null;
            user = Writable(username, false);
            pass = Writable(password, true);
            if (user == null || pass == null) return null;
            var frame = new TargetFrame(username.Current.BoundingRectangle, password.Current.BoundingRectangle,
                onPassword, serial, username.GetRuntimeId(), password.GetRuntimeId());
            return (onPassword ? password : username).Current.HasKeyboardFocus &&
                InFront() && Interaction == serial ? frame : null;
        }

        public TargetFrame Inspect()
        {
            AutomationElement username;
            ValuePattern user, pass;
            try { return Capture(out username, out user, out pass); }
            catch (Exception) { return null; } // Treat a vanished or inaccessible provider as untrusted.
        }

        public bool FocusUser(TargetFrame expected, Func<bool> withinDeadline)
        {
            try
            {
                AutomationElement username;
                ValuePattern user, pass;
                if (!expected.PasswordFocused ||
                    !expected.Matches(Capture(out username, out user, out pass))) return false;
                if (!InFront() || Interaction != expected.Interaction || !withinDeadline()) return false;
                username.SetFocus();
                return true;
            }
            catch (Exception) { return false; }
        }

        public bool Write(TargetFrame expected, bool password, string value, Func<bool> withinDeadline)
        {
            try
            {
                AutomationElement username;
                ValuePattern user, pass;
                if (!expected.Matches(Capture(out username, out user, out pass))) return false;
                if (!InFront() || Interaction != expected.Interaction || !withinDeadline()) return false;
                (password ? pass : user).SetValue(value);
                return true;
            }
            catch (Exception) { return false; } // Never log provider errors or field data.
        }
    }
}
