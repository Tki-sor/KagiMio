using System;
using System.Drawing;
using System.Runtime.InteropServices;

// Ordinary Win32 form. All labels, EDITs and buttons are Windows native controls.
// This application has no dependencies on a password manager or a list of accounts.
internal static class SignIn
{
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    private struct WindowClass
    {
        public uint style;
        public WindowProcedure callback;
        public int extraClass, extraWindow;
        public IntPtr module, icon, cursor, brush;
        public string menu, className;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public IntPtr window;
        public uint id;
        public IntPtr w, l;
        public uint time;
        public int x, y;
        public uint reserved;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Box { public int left, top, right, bottom; }
    private delegate IntPtr WindowProcedure(IntPtr window, uint id, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern ushort RegisterClass(ref WindowClass cls);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex, string cls, string caption, uint flags, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr module, IntPtr param);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr win, uint id, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetMessage(out Message msg, IntPtr win, uint low, uint high);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr DispatchMessage(ref Message msg);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref Message msg);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern bool IsDialogMessage(IntPtr win, ref Message msg);
    [DllImport("user32.dll")] static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr module, IntPtr id);
    [DllImport("user32.dll")] static extern bool AdjustWindowRect(ref Box rect, uint style, bool menu);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr win, int mode);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr win);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr win, uint id, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern bool SetWindowText(IntPtr win, string text);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr win);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    [DllImport("gdi32.dll")] static extern uint SetTextColor(IntPtr dc, uint color);
    [DllImport("gdi32.dll")] static extern int SetBkMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] static extern IntPtr CreateSolidBrush(uint color);

    private const uint Standard = 0x50000000; // WS_VISIBLE | WS_CHILD
    private static readonly WindowProcedure Callback = Handle;
    private static IntPtr module, top, editFont, heading, paper, count, password, reset, extra, register;
    private static readonly System.Collections.Generic.List<IntPtr> controls =
        new System.Collections.Generic.List<IntPtr>();
    private static bool english, confirm, create, plain;
    private static double scale;

    private static int Pixels(int n) { return (int)Math.Round(n * scale); }
    private static string Label(string zh, string en) { return english ? en : zh; }

    private static IntPtr Control(string cls, string text, int x, int y, int width, int height,
                                  uint flags, bool large = false)
    {
        IntPtr w = CreateWindowEx(cls == "EDIT" ? 0x200u : 0u, cls, text, Standard | flags,
            Pixels(x), Pixels(y), Pixels(width), Pixels(height), top, IntPtr.Zero, module, IntPtr.Zero);
        if (w == IntPtr.Zero) throw new InvalidOperationException();
        SendMessage(w, 0x30, large ? heading : editFont, new IntPtr(1));
        controls.Add(w);
        return w;
    }

    private static IntPtr Row(string text, int y, bool secret = false)
    {
        Control("STATIC", text, 28, y, 360, 25, 0);
        // WS_TABSTOP | ES_AUTOHSCROLL, plus ES_PASSWORD for password fields.
        return Control("EDIT", "", 28, y+27, 376, 33, secret ? 0x100A0u : 0x10080u);
    }

    private static void ShowCount()
    {
        if (!plain)
            SetWindowText(count, Label("密码长度 ", "Password length ") + GetWindowTextLength(password));
    }

    private static void BuildForm()
    {
        password = IntPtr.Zero;
        foreach (var w in controls) DestroyWindow(w);
        controls.Clear();
        Control("STATIC", create ? Label("注册","Sign up") : Label("登录", "Sign in"), 28, 19, 380, 32, 0, true);
        Control("STATIC", Label("Win32 本地示例  ·  请勿输入真实密码", "Local Win32 sample. Use dummy data only."), 28, 58, 380, 26, 0);
        Row(Label("搜索", "Search"), 98);
        Row(Label("用户名", "Username"), 179);
        password = Row(create ? Label("新密码","New password") : Label("密码", "Password"), 260, true);
        if (!plain) count = Control("STATIC", "", 28, 327, 360, 23, 0);
        ShowCount();
        if (confirm) Row(Label("确认密码", "Confirm password"), 365, true);
        reset = Control("BUTTON", Label("重置表单", "Reset form"), 28, 448, 110, 38, 0x10000);
        extra = Control("BUTTON", confirm ? Label("返回登录", "Back to sign in") :
            Label("设置新密码", "Change password"), 146, 448, 158, 38, 0x10000);
        register = Control("BUTTON", create ? Label("登录","Sign in") : Label("注册","Sign up"),
            312, 448, 92, 38, 0x10000);
    }

    private static IntPtr Handle(IntPtr win, uint id, IntPtr w, IntPtr l)
    {
        switch (id)
        {
            case 2: PostQuitMessage(0); return IntPtr.Zero;
            case 0x111: // WM_COMMAND
                int notification = (int)(w.ToInt64() >> 16) & 0xffff;
                if (l == IntPtr.Zero) break;
                if (notification == 0x300 && l == password) ShowCount();
                if (notification == 0 && (l == reset || l == extra || l == register))
                {
                    if (l == extra) { confirm = !confirm; create = false; }
                    if (l == register) { create = !create; confirm = false; }
                    BuildForm();
                }
                return IntPtr.Zero;
            case 0x138: // WM_CTLCOLORSTATIC
                SetBkMode(w, 1);
                SetTextColor(w, 0x564125);
                return paper;
        }
        return DefWindowProc(win, id, w, l);
    }

    [STAThread]
    public static int Main(string[] args)
    {
        english = Array.IndexOf(args, "--en") >= 0;
        plain = Array.IndexOf(args, "--plain") >= 0;
        module = GetModuleHandle(null);
        scale = GetDpiForSystem() / 96.0;
        using (var body = new Font("Microsoft YaHei UI", 10))
        using (var title = new Font("Microsoft YaHei UI", 15, FontStyle.Bold))
        {
            editFont = body.ToHfont();
            heading = title.ToHfont();
        }
        paper = CreateSolidBrush(0xFFF9F4);
        var cls = new WindowClass { callback=Callback, module=module, className="LocalSignIn",
            cursor=LoadCursor(IntPtr.Zero, new IntPtr(32512)), brush=paper };
        if (RegisterClass(ref cls) == 0) return 1;
        const uint style = 0x00CA0000;
        var size = new Box { right=Pixels(432), bottom=Pixels(510) };
        AdjustWindowRect(ref size, style, false);
        int width = size.right-size.left, height = size.bottom-size.top;
        top = CreateWindowEx(0, cls.className, Label("登录 · Win32", "Sign in · Win32"), style,
            (GetSystemMetrics(0)-width)/2, (GetSystemMetrics(1)-height)/2, width, height,
            IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero);
        if (top == IntPtr.Zero) return 1;
        BuildForm();
        ShowWindow(top, 5);
        Message msg;
        while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (!IsDialogMessage(top, ref msg))
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        DeleteObject(editFont);
        DeleteObject(heading);
        DeleteObject(paper);
        return 0;
    }
}
