using System;
using System.Runtime.InteropServices;
using System.Text;

namespace FieldObserver
{
    internal enum NativeKind { Unknown, Changed, NoFocus, Hidden, Root, Other, Multiline, Ordinary, Password }
    internal enum NativeIssue
    {
        None, Owner, ForegroundUnavailable, ForegroundChanged, ForegroundProcess, ForegroundThread,
        ForegroundRoot, ForegroundHidden, ForegroundChild, FocusOutsideChild, ChildChanged,
        RootHandle, RootRelation, RootHidden, RootVisibility,
        ThreadQuery, FocusHandle, DifferentRoot, OtherProcess, OtherThread,
        ClassUnavailable, StyleUnavailable, InvalidSnapshot, ReadFailed
    }

    // Only this classification leaves the sampling code. No UIA association or write permission.
    internal struct NativeResult
    {
        public NativeKind Kind;
        // Reported only as a diagnostic under Unknown, never accepted as Kind.
        public NativeKind ChildHint;
        public bool Disabled, ReadOnly;
        // A failed capture carries one reason. A pair can fail in two different ways.
        public NativeIssue Issue, AdditionalIssue;
    }

    internal static class NativeFocus
    {
        private const uint GaRoot = 2, Child = 0x40000000, Visible = 0x10000000, Disabled = 0x08000000;
        private const uint Multiline = 4, Password = 0x20, ReadOnly = 0x800;
        private const int Style = -16;

        // GUITHREADINFO is a fixed ABI. Only hwndFocus is consumed.
        [StructLayout(LayoutKind.Sequential)]
        private struct ThreadInfo
        {
            public uint Size, Flags;
            public IntPtr Active, Focus, Capture, Menu, Move, Caret;
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref ThreadInfo info);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint mode);
        [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr child);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(IntPtr hwnd, StringBuilder name, int capacity);
        // GWL_STYLE is a 32-bit style word on both x86 and x64.
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern uint GetWindowLongW(IntPtr hwnd, int index);

        internal struct Snapshot
        {
            internal int Process;
            internal long Started;
            internal uint Thread;
            internal IntPtr Root, Active, Focus;
            internal NativeResult Result;
        }

        private static NativeResult Unverified(NativeIssue issue)
        {
            return new NativeResult { Kind = NativeKind.Unknown, Issue = issue };
        }

        private static Snapshot Failed(NativeIssue issue)
        {
            return new Snapshot { Result = Unverified(issue) };
        }

        private static NativeIssue CheckRoot(Snapshot s)
        {
            int pid, cloaked;
            if (s.Root == IntPtr.Zero) return NativeIssue.RootHandle;
            uint thread = GetWindowThreadProcessId(s.Root, out pid);
            if (thread == 0 || pid <= 0) return NativeIssue.RootHandle;
            if (thread != s.Thread || pid != s.Process || GetAncestor(s.Root, GaRoot) != s.Root)
                return NativeIssue.RootRelation;
            if (!IsWindowVisible(s.Root) || IsIconic(s.Root)) return NativeIssue.RootHidden;
            if (DwmGetWindowAttribute(s.Root, 14, out cloaked, sizeof(int)) != 0)
                return NativeIssue.RootVisibility;
            return cloaked == 0 ? NativeIssue.None : NativeIssue.RootHidden;
        }

        // Check membership against the known root. Never follow a foreign root or
        // inspect a peer's thread, even if its focus handle belongs to this subtree.
        internal static NativeIssue Relation(Snapshot s, int pid, uint thread, bool belongs)
        {
            if (s.Process <= 0 || s.Thread == 0 || s.Root == IntPtr.Zero) return NativeIssue.InvalidSnapshot;
            if (pid <= 0 || thread == 0) return NativeIssue.FocusHandle;
            if (!belongs) return NativeIssue.DifferentRoot;
            if (pid != s.Process) return NativeIssue.OtherProcess;
            return thread == s.Thread ? NativeIssue.None : NativeIssue.OtherThread;
        }

        private static NativeIssue CheckFocus(Snapshot s)
        {
            int pid;
            uint thread = GetWindowThreadProcessId(s.Focus, out pid);
            if (thread == 0 || pid <= 0) return NativeIssue.FocusHandle;
            if (s.Active != s.Root && s.Focus == s.Root) return NativeIssue.FocusOutsideChild;
            if (s.Focus == s.Root)
                return pid == s.Process && thread == s.Thread ? NativeIssue.None : NativeIssue.RootRelation;
            if (s.Active != s.Root && pid != s.Process) return NativeIssue.FocusOutsideChild;
            var issue = Relation(s, pid, thread, IsChild(s.Root, s.Focus));
            if (issue != NativeIssue.None) return issue;
            // Keep the original exact GA_ROOT check for the approved thread.
            IntPtr root = GetAncestor(s.Focus, GaRoot);
            if (root == IntPtr.Zero) return NativeIssue.FocusHandle;
            if (root != s.Root) return NativeIssue.DifferentRoot;
            if (s.Active != s.Root && s.Focus != s.Active && !IsChild(s.Active, s.Focus))
                return NativeIssue.FocusOutsideChild;
            return NativeIssue.None;
        }

        internal static NativeIssue ActiveOwner(Snapshot s, IntPtr current, int pid, uint thread)
        {
            if (s.Active == IntPtr.Zero || current == IntPtr.Zero) return NativeIssue.ForegroundUnavailable;
            if (current != s.Active) return NativeIssue.ForegroundChanged;
            if (pid <= 0 || thread == 0) return NativeIssue.ForegroundUnavailable;
            if (pid != s.Process) return NativeIssue.ForegroundProcess;
            return thread == s.Thread ? NativeIssue.None : NativeIssue.ForegroundThread;
        }

        // Check only the exact handle pinned at the ownership gate. Do not follow
        // a new foreground window, a peer process, or an owner/popup relationship.
        private static NativeIssue CheckActive(Snapshot s, IntPtr current)
        {
            if (s.Active == IntPtr.Zero || current == IntPtr.Zero) return NativeIssue.ForegroundUnavailable;
            if (current != s.Active) return NativeIssue.ForegroundChanged;
            NativeIssue issue = CheckRoot(s);
            if (issue != NativeIssue.None || s.Active == s.Root) return issue;
            int pid;
            uint thread = GetWindowThreadProcessId(s.Active, out pid);
            issue = ActiveOwner(s, current, pid, thread);
            if (issue != NativeIssue.None) return issue;
            IntPtr root = GetAncestor(s.Active, GaRoot);
            if (root == IntPtr.Zero) return NativeIssue.ForegroundUnavailable;
            if (root != s.Root || !IsChild(s.Root, s.Active)) return NativeIssue.ForegroundRoot;
            if (!IsWindowVisible(s.Active) || IsIconic(s.Active)) return NativeIssue.ForegroundHidden;
            uint style = GetWindowLongW(s.Active, Style);
            return (style & (Child | Visible)) == (Child | Visible) ?
                NativeIssue.None : NativeIssue.ForegroundUnavailable;
        }

        private static NativeIssue CheckTarget(Identity owner, Snapshot s)
        {
            if (s.Thread == 0 || !owner.Live || owner.Process.Id != s.Process) return NativeIssue.Owner;
            NativeIssue issue = CheckActive(s, GetForegroundWindow());
            if (issue != NativeIssue.None) return issue;
            if (!owner.Live) return NativeIssue.Owner;
            return GetForegroundWindow() == s.Active ? NativeIssue.None : NativeIssue.ForegroundChanged;
        }

        private static NativeIssue TryFocus(Identity owner, Snapshot s, out IntPtr focus)
        {
            focus = IntPtr.Zero;
            NativeIssue issue = CheckTarget(owner, s);
            if (issue != NativeIssue.None) return issue;
            var info = new ThreadInfo { Size = (uint)Marshal.SizeOf(typeof(ThreadInfo)) };
            if (!GetGUIThreadInfo(s.Thread, ref info)) return NativeIssue.ThreadQuery;
            focus = info.Focus;
            return CheckTarget(owner, s);
        }

        private static NativeResult Classify(Snapshot s)
        {
            if (s.Focus == IntPtr.Zero) return new NativeResult { Kind = NativeKind.NoFocus };
            NativeIssue issue = CheckFocus(s);
            if (issue != NativeIssue.None) return Unverified(issue);
            if (s.Focus == s.Root) return new NativeResult { Kind = NativeKind.Root };
            if (!IsWindowVisible(s.Focus)) return new NativeResult { Kind = NativeKind.Hidden };

            // Six characters distinguish EDIT from every longer prefix, even on truncation.
            var name = new StringBuilder(6);
            int length = GetClassNameW(s.Focus, name, name.Capacity);
            if (length == 0) return Unverified(NativeIssue.ClassUnavailable);
            if (length != 4 || !String.Equals(name.ToString(), "Edit", StringComparison.OrdinalIgnoreCase))
                return new NativeResult { Kind = NativeKind.Other };
            issue = CheckFocus(s);
            if (issue != NativeIssue.None) return Unverified(issue);
            if (!IsWindowVisible(s.Focus)) return new NativeResult { Kind = NativeKind.Changed };
            uint style = GetWindowLongW(s.Focus, Style);
            if ((style & (Child | Visible)) != (Child | Visible)) return Unverified(NativeIssue.StyleUnavailable);
            if ((style & Multiline) != 0) return new NativeResult { Kind = NativeKind.Multiline };
            return new NativeResult {
                Kind = (style & Password) == 0 ? NativeKind.Ordinary : NativeKind.Password,
                Disabled = (style & Disabled) != 0 || !IsWindowEnabled(s.Focus) || !IsWindowEnabled(s.Root),
                ReadOnly = (style & ReadOnly) != 0
            };
        }

        internal static Snapshot Capture(Identity owner, IntPtr root, IntPtr active, uint expectedThread = 0)
        {
            try {
                int pid;
                if (owner == null || !owner.Live) return Failed(NativeIssue.Owner);
                if (root == IntPtr.Zero) return Failed(NativeIssue.RootHandle);
                if (active == IntPtr.Zero) return Failed(NativeIssue.ForegroundUnavailable);
                uint thread = GetWindowThreadProcessId(root, out pid);
                if (thread == 0 || pid <= 0) return Failed(NativeIssue.RootHandle);
                if (pid != owner.Process.Id || (expectedThread != 0 && thread != expectedThread))
                    return Failed(NativeIssue.RootRelation);
                var s = new Snapshot { Process = pid, Thread = thread, Root = root, Active = active,
                    Started = owner.Process.StartTime.ToFileTimeUtc() };
                IntPtr first, last;
                NativeIssue issue = TryFocus(owner, s, out first);
                if (issue != NativeIssue.None) return Failed(issue);
                s.Focus = first;
                s.Result = Classify(s);
                if (s.Result.Kind == NativeKind.Unknown) return Failed(s.Result.Issue);
                issue = TryFocus(owner, s, out last);
                if (issue != NativeIssue.None) return Failed(issue);
                if (last != first) s.Result = new NativeResult { Kind = NativeKind.Changed };
                else if (last != IntPtr.Zero) {
                    issue = CheckFocus(s);
                    if (issue != NativeIssue.None) return Failed(issue);
                    bool expectedVisible = s.Result.Kind != NativeKind.Hidden;
                    if (IsWindowVisible(last) != expectedVisible)
                        s.Result = new NativeResult { Kind = NativeKind.Changed };
                }
                issue = CheckTarget(owner, s);
                return issue == NativeIssue.None ? Finish(s) : Failed(issue);
            }
            catch (Exception) { return Failed(NativeIssue.ReadFailed); }
        }

        // Even a verified child is never a direct foreground/root match.
        private static Snapshot Finish(Snapshot s)
        {
            if (s.Active == s.Root || s.Result.Kind == NativeKind.Unknown) return s;
            if (s.Result.Kind == NativeKind.Changed) return Failed(NativeIssue.ChildChanged);
            s.Result.ChildHint = s.Result.Kind;
            s.Result.Kind = NativeKind.Unknown;
            s.Result.Issue = NativeIssue.ForegroundChild;
            return s;
        }

        internal static NativeResult Compare(Snapshot first, Snapshot last)
        {
            if (!Valid(first) || !Valid(last)) {
                var a = Failure(first);
                var b = Failure(last);
                var result = Unverified(a == NativeIssue.None ? b : a);
                if (a != NativeIssue.None && b != a) result.AdditionalIssue = b;
                return result;
            }
            if (first.Active != last.Active && (first.Active != first.Root || last.Active != last.Root))
                return Unverified(NativeIssue.ForegroundChanged);
            if (first.Process != last.Process || first.Started != last.Started || first.Thread != last.Thread ||
                first.Root != last.Root || first.Focus != last.Focus || first.Result.Kind != last.Result.Kind ||
                first.Result.ChildHint != last.Result.ChildHint ||
                first.Result.ReadOnly != last.Result.ReadOnly || first.Result.Disabled != last.Result.Disabled)
                return first.Active != first.Root || last.Active != last.Root ?
                    Unverified(NativeIssue.ChildChanged) : new NativeResult { Kind = NativeKind.Changed };
            return first.Result;
        }

        private static NativeIssue Failure(Snapshot s)
        {
            if (Valid(s)) return NativeIssue.None;
            return s.Result.Issue == NativeIssue.None ? NativeIssue.InvalidSnapshot : s.Result.Issue;
        }

        private static bool Valid(Snapshot s)
        {
            if (s.Process <= 0 || s.Started <= 0 || s.Thread == 0 || s.Root == IntPtr.Zero ||
                s.Active == IntPtr.Zero || s.Result.AdditionalIssue != NativeIssue.None) return false;
            NativeKind kind = s.Result.Kind;
            if (s.Active != s.Root) {
                if (kind != NativeKind.Unknown || s.Result.Issue != NativeIssue.ForegroundChild ||
                    s.Focus == s.Root || s.Result.ChildHint == NativeKind.Changed) return false;
                kind = s.Result.ChildHint;
            } else if (s.Result.Issue != NativeIssue.None || s.Result.ChildHint != NativeKind.Unknown) return false;
            return kind != NativeKind.Unknown && (kind == NativeKind.Changed ||
                ((s.Focus == IntPtr.Zero) == (kind == NativeKind.NoFocus) &&
                 (s.Focus == s.Root) == (kind == NativeKind.Root)));
        }

        private static string Reason(NativeIssue issue, bool english)
        {
            switch (issue) {
                case NativeIssue.Owner: return english ? "process identity unavailable" : "进程身份未确认";
                case NativeIssue.ForegroundUnavailable: return english ? "foreground unavailable" : "前台句柄无效或状态未确认";
                case NativeIssue.ForegroundChanged: return english ? "foreground changed" : "前台句柄变化";
                case NativeIssue.ForegroundProcess: return english ? "foreground process mismatch" : "前台进程不一致";
                case NativeIssue.ForegroundThread: return english ? "foreground thread mismatch" : "前台与根窗口线程不同";
                case NativeIssue.ForegroundRoot: return english ? "foreground outside verified root" : "前台不属于已核验根";
                case NativeIssue.ForegroundHidden: return english ? "foreground child not visible" : "前台子窗口不可见";
                case NativeIssue.ForegroundChild: return english ? "verified foreground child, diagnostic only" : "已核验前台子窗口，仅作线索";
                case NativeIssue.FocusOutsideChild: return english ? "focus not verified within foreground child" : "未确认焦点位于前台子窗口内";
                case NativeIssue.ChildChanged: return english ? "foreground child or focus changed" : "前台子窗口或焦点状态变化";
                case NativeIssue.RootHandle: return english ? "root handle unavailable" : "根窗口句柄不可用";
                case NativeIssue.RootRelation: return english ? "root ownership mismatch" : "根窗口归属不一致";
                case NativeIssue.RootHidden: return english ? "root not visible" : "根窗口不可见";
                case NativeIssue.RootVisibility: return english ? "root visibility unknown" : "根窗口可见性未知";
                case NativeIssue.ThreadQuery: return english ? "GUI thread query failed" : "图形线程焦点查询失败";
                case NativeIssue.FocusHandle: return english ? "focus handle unavailable" : "焦点句柄不可用";
                case NativeIssue.DifferentRoot: return english ? "outside target root" : "不属于目标根窗口";
                case NativeIssue.OtherProcess: return english ? "same root, different process" : "同根不同进程";
                case NativeIssue.OtherThread: return english ? "same root and process, different thread" : "同根同进程不同线程";
                case NativeIssue.ClassUnavailable: return english ? "control type unknown" : "控件类型未确认";
                case NativeIssue.StyleUnavailable: return english ? "edit style unknown" : "编辑样式未确认";
                case NativeIssue.ReadFailed: return english ? "metadata unavailable" : "元数据访问失败";
                default: return english ? "incomplete snapshot" : "快照不完整";
            }
        }

        internal static string Describe(NativeResult result, bool english)
        {
            string label = english ? "  Native keyboard focus · " : "  原生键盘焦点 · ";
            NativeKind kind = result.Kind;
            if (kind == NativeKind.Unknown && result.Issue == NativeIssue.ForegroundChild &&
                result.ChildHint != NativeKind.Unknown && result.AdditionalIssue == NativeIssue.None) {
                label += (english ? "unverified · " : "未确认 · ") + Reason(result.Issue, english) + " · ";
                kind = result.ChildHint;
            }
            switch (kind) {
                case NativeKind.Changed: return label + (english ? "changed, discarded" : "状态变化，已丢弃");
                case NativeKind.NoFocus: return label + (english ? "no focus reported" : "未报告焦点");
                case NativeKind.Hidden: return label + (english ? "hidden" : "隐藏");
                case NativeKind.Root: return label + (english ? "root window" : "根窗口");
                case NativeKind.Other: return label + (english ? "other control" : "其他控件");
                case NativeKind.Multiline: return label + (english ? "multiline edit, excluded" : "多行编辑控件，已排除");
                case NativeKind.Ordinary:
                case NativeKind.Password:
                    return label + String.Format(english ? "single-line edit, password style {0}, disabled {1}, read-only {2}"
                        : "单行编辑控件，密码样式 {0}，禁用 {1}，只读 {2}",
                        kind == NativeKind.Password ? 1 : 0, result.Disabled ? 1 : 0, result.ReadOnly ? 1 : 0);
                default:
                    return label + (english ? "unverified · " : "未确认 · ") + Reason(result.Issue, english) +
                        (result.AdditionalIssue == NativeIssue.None ? "" : " / " + Reason(result.AdditionalIssue, english));
            }
        }

#if NATIVE_FOCUS_TEST
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

        // Only the offline build can exercise metadata on an inactive fixture.
        internal static Snapshot Fixture(IntPtr root, IntPtr child)
        {
            return Fixture(root, root, child);
        }

        internal static Snapshot Fixture(IntPtr root, IntPtr active, IntPtr child)
        {
            using (var process = System.Diagnostics.Process.GetCurrentProcess()) {
                var s = new Snapshot { Process = process.Id, Started = process.StartTime.ToFileTimeUtc(),
                    Thread = GetCurrentThreadId(), Root = root, Active = active, Focus = child };
                var issue = CheckActive(s, active);
                s.Result = issue == NativeIssue.None ? Classify(s) : Unverified(issue);
                return Finish(s);
            }
        }
#endif
    }
}
