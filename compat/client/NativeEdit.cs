using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace KagiMio.Compatibility
{
    // Only the standalone Win32 EDIT sample uses this adapter. ValuePattern on
    // Win32 can activate child windows while writing and break the target lease.
    internal static class NativeEdit
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct GuiThread
        {
            public int Size, Flags;
            public IntPtr Active, Focus, Capture, Menu, MoveSize, Caret;
            public int Left, Top, Right, Bottom;
        }
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiThread info);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, int flag);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)]
        static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, string text,
            uint flags, uint timeout, out IntPtr result);

        private static IntPtr Check(AutomationElement edit, IntPtr root, uint process, uint thread, bool password)
        {
            IntPtr hwnd = new IntPtr(edit.Current.NativeWindowHandle);
            var name = new StringBuilder(64);
            uint owner;
            if (hwnd == IntPtr.Zero || GetWindowThreadProcessId(hwnd, out owner)!=thread || owner!=process ||
                GetAncestor(hwnd,2)!=root || !IsWindowVisible(hwnd) || !IsWindowEnabled(hwnd) ||
                GetClassName(hwnd,name,name.Capacity)==0 ||
                !String.Equals(name.ToString(),"Edit",StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero;
            int style = GetWindowLong(hwnd,-16);
            return (style & 0x40000000)!=0 && (style & 0x804)==0 && ((style & 0x20)!=0)==password
                ? hwnd : IntPtr.Zero; // WS_CHILD, neither read-only nor multiline, correct ES_PASSWORD.
        }

        public static bool Write(Inspector inspector, Fields frame, bool password, string value, Func<bool> timely)
        {
            if (!inspector.Win32 || !inspector.Current(frame)) return false;
            var root = inspector.Events.Window;
            uint pid;
            uint thread = GetWindowThreadProcessId(root, out pid);
            if (thread==0 || frame.User.Current.ProcessId!=pid || frame.Pass.Current.ProcessId!=pid) return false;
            var user = Check(frame.User,root,pid,thread,false);
            var pass = Check(frame.Pass,root,pid,thread,true);
            if (user==IntPtr.Zero || pass==IntPtr.Zero || user==pass) return false;
            var info = new GuiThread { Size=Marshal.SizeOf(typeof(GuiThread)) };
            if (!inspector.Current(frame) || !GetGUIThreadInfo(thread,ref info) || info.Active!=frame.Foreground ||
                (frame.Foreground!=root && frame.Foreground!=info.Focus) ||
                info.Focus!=(frame.PasswordFocused?pass:user) || !timely())
                return false;
            IntPtr result;
            return SendMessageTimeout(password?pass:user,0x000C,IntPtr.Zero,value,0x23,500,out result)
                != IntPtr.Zero && result!=IntPtr.Zero;
        }
    }
}
