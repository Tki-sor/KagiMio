#if NATIVE_FOCUS_TEST
using System;
using System.Runtime.InteropServices;

namespace FieldObserver
{
    // Linked only by ControlTest. All handles originate on this test thread.
    internal static class NativeFocusTests
    {
        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowExW(uint extended, string cls, string title, uint style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr SetParent(IntPtr child, IntPtr newParent);
        [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after,
            int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern uint GetWindowLongW(IntPtr window, int index);

        private const uint Child = 0x40000000, Visible = 0x10000000, Protected = 0x20;

        private static void Require(bool condition)
        {
            if (!condition) throw new InvalidOperationException();
        }

        private static IntPtr Create(string cls, IntPtr parent, uint style)
        {
            // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW on top-level windows only.
            IntPtr hwnd = CreateWindowExW((style & Child) == 0 ? 0x08000080u : 0u, cls, null, style,
                0, 0, 8, 8, parent, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            Require(hwnd != IntPtr.Zero);
            return hwnd;
        }

        private static NativeFocus.Snapshot Expect(IntPtr root, IntPtr child, NativeKind kind,
                                                    bool disabled = false, bool readOnly = false,
                                                    NativeIssue issue = NativeIssue.None)
        {
            var first = NativeFocus.Fixture(root, child);
            var second = NativeFocus.Fixture(root, child);
            var result = NativeFocus.Compare(first, second);
            Require(result.Kind == kind && result.Disabled == disabled && result.ReadOnly == readOnly);
            Require(result.Issue == issue && result.AdditionalIssue == NativeIssue.None);
            return first;
        }

        private static void Synthetic(NativeFocus.Snapshot original)
        {
            var changed = original;
            changed.Thread = 0;
            Require(NativeFocus.Compare(original, changed).Kind == NativeKind.Unknown);
            changed = original; changed.Process++;
            Require(NativeFocus.Compare(original, changed).Kind == NativeKind.Changed);
            changed = original; changed.Started++;
            Require(NativeFocus.Compare(original, changed).Kind == NativeKind.Changed);
            changed = original; changed.Thread++;
            Require(NativeFocus.Compare(original, changed).Kind == NativeKind.Changed);
            changed = original; changed.Root = IntPtr.Add(original.Root, 1);
            changed.Active = changed.Root;
            Require(NativeFocus.Compare(original, changed).Kind == NativeKind.Changed);
            changed = original; changed.Focus = IntPtr.Add(original.Focus, 1);
            Require(NativeFocus.Compare(original, changed).Kind == NativeKind.Changed);
            changed = original; changed.Result.Kind = NativeKind.Ordinary;
            Require(NativeFocus.Compare(original, changed).Kind == NativeKind.Changed);
            changed = original; changed.Result.ReadOnly = true;
            Require(NativeFocus.Compare(original, changed).Kind == NativeKind.Changed);
            changed = original; changed.Result.Disabled = true;
            Require(NativeFocus.Compare(original, changed).Kind == NativeKind.Changed);
            changed = original; changed.Focus = IntPtr.Zero;
            Require(NativeFocus.Compare(original, changed).Kind == NativeKind.Unknown);
            changed = original; changed.Focus = changed.Root;
            Require(NativeFocus.Compare(original, changed).Kind == NativeKind.Unknown);
            Require(NativeFocus.Compare(original, new NativeFocus.Snapshot()).Kind == NativeKind.Unknown);
        }

        private static void Denied(NativeFocus.Snapshot a, NativeFocus.Snapshot b, NativeIssue issue)
        {
            var r = NativeFocus.Compare(a, b);
            Require(r.Kind == NativeKind.Unknown && r.ChildHint == NativeKind.Unknown && r.Issue == issue);
            Require(!NativeFocus.Describe(r, true).Contains("password style"));
        }

        private static NativeFocus.Snapshot ActiveCase(IntPtr root, IntPtr active, IntPtr focus,
            NativeIssue issue, NativeKind hint = NativeKind.Unknown)
        {
            var a = NativeFocus.Fixture(root, active, focus);
            var b = NativeFocus.Fixture(root, active, focus);
            var r = NativeFocus.Compare(a, b);
            Require(a.Result.Kind == NativeKind.Unknown && r.Kind == NativeKind.Unknown);
            Require(r.Issue == issue && r.ChildHint == hint && r.AdditionalIssue == NativeIssue.None);
            Require(NativeFocus.Describe(r, true).Contains("unverified") &&
                    NativeFocus.Describe(r, false).Contains("未确认"));
            if (hint == NativeKind.Password)
                Require(NativeFocus.Describe(r, true).Contains("password style 1") &&
                        NativeFocus.Describe(r, false).Contains("仅作线索"));
            return a;
        }

        private static void ChildCases(IntPtr root, IntPtr other, IntPtr ordinary, IntPtr password,
            IntPtr hidden, IntPtr button, IntPtr otherEdit)
        {
            // These are injected fixture handles. No window is brought to the foreground.
            IntPtr nested = Create("EDIT", button, Child | Visible | Protected);
            IntPtr invisible = Create("EDIT", button, Child | Protected);
            const NativeIssue verified = NativeIssue.ForegroundChild;
            var a = ActiveCase(root, button, nested, verified, NativeKind.Password);
            var b = ActiveCase(root, nested, nested, verified, NativeKind.Password);
            ActiveCase(root, ordinary, ordinary, verified, NativeKind.Ordinary);
            ActiveCase(root, button, button, verified, NativeKind.Other);
            ActiveCase(root, button, invisible, verified, NativeKind.Hidden);
            ActiveCase(root, button, IntPtr.Zero, verified, NativeKind.NoFocus);
            ActiveCase(root, button, password, NativeIssue.FocusOutsideChild);
            ActiveCase(root, button, root, NativeIssue.FocusOutsideChild);
            ActiveCase(root, hidden, hidden, NativeIssue.ForegroundHidden);
            ActiveCase(root, other, otherEdit, NativeIssue.ForegroundRoot);
            ActiveCase(root, otherEdit, otherEdit, NativeIssue.ForegroundRoot);
            ActiveCase(root, IntPtr.Zero, password, NativeIssue.ForegroundUnavailable);
            Console.WriteLine("PASS 12 inactive foreground-relation fixtures, including owned popup and sibling");

            int pid = a.Process;
            uint tid = a.Thread;
            Require(NativeFocus.ActiveOwner(a, button, pid, tid) == NativeIssue.None);
            Require(NativeFocus.ActiveOwner(a, button, pid + 1, tid) == NativeIssue.ForegroundProcess);
            Require(NativeFocus.ActiveOwner(a, button, pid, tid + 1) == NativeIssue.ForegroundThread);
            Require(NativeFocus.ActiveOwner(a, button, pid, 0) == NativeIssue.ForegroundUnavailable);
            Require(NativeFocus.ActiveOwner(a, IntPtr.Zero, pid, tid) == NativeIssue.ForegroundUnavailable);
            Require(NativeFocus.ActiveOwner(a, nested, pid, tid) == NativeIssue.ForegroundChanged);
            Denied(a, b, NativeIssue.ForegroundChanged);
            Denied(a, NativeFocus.Fixture(root, nested), NativeIssue.ForegroundChanged);
            Denied(a, NativeFocus.Fixture(root, hidden, hidden), NativeIssue.ForegroundHidden);
            var changed = a; changed.Started++;
            Denied(a, changed, NativeIssue.ChildChanged);
            changed = a; changed.Thread++;
            Denied(a, changed, NativeIssue.ChildChanged);
            changed = a; changed.Focus = button;
            Denied(a, changed, NativeIssue.ChildChanged);
            changed = a; changed.Result.ChildHint = NativeKind.Ordinary;
            Denied(a, changed, NativeIssue.ChildChanged);
            changed = a; changed.Result.ReadOnly = true;
            Denied(a, changed, NativeIssue.ChildChanged);
            changed = a; changed.Result.Disabled = true;
            Denied(a, changed, NativeIssue.ChildChanged);
            changed = a; changed.Result = new NativeResult { Kind = NativeKind.Password };
            Denied(a, changed, NativeIssue.InvalidSnapshot);
            Console.WriteLine("PASS 6 synthetic foreground ownership cases and 10 rejected child pairs");
        }

        private static void FailureReasons(NativeFocus.Snapshot valid)
        {
            // The input pairs are synthetic. Never query a different thread or process.
            int pid = valid.Process;
            uint thread = valid.Thread;
            Require(NativeFocus.Relation(valid, pid, thread, true) == NativeIssue.None);
            Require(NativeFocus.Relation(valid, pid, thread + 1, true) == NativeIssue.OtherThread);
            Require(NativeFocus.Relation(valid, pid + 1, thread + 1, true) == NativeIssue.OtherProcess);
            Require(NativeFocus.Relation(valid, pid + 1, thread + 1, false) == NativeIssue.DifferentRoot);
            Require(NativeFocus.Relation(valid, pid, 0, true) == NativeIssue.FocusHandle);
            Require(NativeFocus.Relation(valid, 0, thread, true) == NativeIssue.FocusHandle);

            int cases = 0;
            foreach (NativeIssue issue in Enum.GetValues(typeof(NativeIssue))) {
                if (issue == NativeIssue.None) continue;
                var failed = new NativeFocus.Snapshot { Result = new NativeResult { Issue = issue } };
                var first = NativeFocus.Compare(failed, valid);
                var last = NativeFocus.Compare(valid, failed);
                var both = NativeFocus.Compare(failed, failed);
                Require(first.Kind == NativeKind.Unknown && first.Issue == issue &&
                    last.Kind == NativeKind.Unknown && last.Issue == issue &&
                    both.Kind == NativeKind.Unknown && both.Issue == issue && both.AdditionalIssue == NativeIssue.None);
                Require(NativeFocus.Describe(first, false).Contains("未确认") &&
                    NativeFocus.Describe(last, true).Contains("unverified"));
                cases++;
            }
            var before = new NativeFocus.Snapshot { Result = new NativeResult { Issue = NativeIssue.ThreadQuery } };
            var after = new NativeFocus.Snapshot { Result = new NativeResult { Issue = NativeIssue.ClassUnavailable } };
            var mixed = NativeFocus.Compare(before, after);
            Require(mixed.Kind == NativeKind.Unknown && mixed.Issue == NativeIssue.ThreadQuery &&
                mixed.AdditionalIssue == NativeIssue.ClassUnavailable);
            Console.WriteLine("PASS 6 synthetic ownership cases, {0} unverified reasons and one mixed failure", cases);
        }

        private static void ProbeTopologyTests()
        {
            IntPtr root = IntPtr.Zero, popup = IntPtr.Zero;
            IntPtr fgBefore = GetForegroundWindow();
            try {
                Require(GetActiveWindow() == IntPtr.Zero);
                root = Create("STATIC", IntPtr.Zero, 0x80000000);
                uint common = Child | Visible;
                Create("EDIT", root, common | Protected);
                Create("EDIT", root, common);
                Create("STATIC", root, common);
                popup = Create("STATIC", IntPtr.Zero, 0x80000000);
                // Reparent a WS_POPUP onto root without adding WS_CHILD:
                // GA_ROOT(popup) == root, yet WS_CHILD is absent (IsWin32Child == false).
                SetParent(popup, root);
                Require(SetWindowPos(root, IntPtr.Zero, 0, 0, 0, 0, 0x57));
                Require(SetWindowPos(popup, IntPtr.Zero, 0, 0, 0, 0, 0x57));

                int pid;
                using (var proc = System.Diagnostics.Process.GetCurrentProcess()) pid = proc.Id;
                uint tid = GetCurrentThreadId();
                IntPtr activeBeforeReads = GetActiveWindow();
                var topo = ProbeReader.ReadNativeTopologyFixture(pid, root, popup, tid, null);
                Require(topo.Evaluated);
                Require(!topo.ActiveEqualsRoot);
                Require(topo.ActiveRootMatches);
                Require(!topo.IsWin32Child);
                Require(topo.ActiveHasWsPopup && !topo.ActiveHasWsChild);
                Require(topo.GaParentMatchesRoot && !topo.GaRootOwnerMatchesRoot);
                Require(topo.GuiThreadInfoOk);
                Require(topo.ChildEnumOk && !topo.ChildEnumTruncated);
                Require(topo.VisibleEditChildHwnds == 2 && topo.VisiblePasswordEditChildHwnds == 1);
                Require(topo.VisibleChildHwnds >= 4 && topo.SamePidChildHwnds >= 4 && topo.OtherPidChildHwnds == 0);

                var cm = new CaretAndMsaaEvidence();
                ProbeReader.ReadMsaa(root, popup, IntPtr.Zero, cm);
                Require(cm.MsaaCaretChecked && cm.MsaaClientChecked);
                var ime = ProbeReader.ReadIme(root);
                Require(ime.Checked);
                Require(GetActiveWindow() == activeBeforeReads);
                Require(GetForegroundWindow() == fgBefore);
                Console.WriteLine(
                    "PASS P0.9 reparented WS_POPUP topology (ActiveRootMatches=1, IsWin32Child=0, GuiThreadInfo=1, visEdit={0}, visPwEdit={1}) + MSAA(caretPresent={2}, caretVis={3}, focusPresent={4}) + IME(wnd={5}, open={6}, mode={7})",
                    topo.VisibleEditChildHwnds, topo.VisiblePasswordEditChildHwnds,
                    cm.MsaaCaretPresent ? 1 : 0, cm.MsaaCaretVisible.HasValue ? (cm.MsaaCaretVisible.Value ? "1" : "0") : "?",
                    cm.MsaaFocusPresent ? 1 : 0, ime.ImeWndPresent ? 1 : 0,
                    ime.OpenStatus.HasValue ? (ime.OpenStatus.Value ? "1" : "0") : "?", ime.ConversionMode);
            } finally {
                if (popup != IntPtr.Zero) DestroyWindow(popup);
                if (root != IntPtr.Zero) DestroyWindow(root);
            }
            Require(GetActiveWindow() == IntPtr.Zero);
            Require(GetForegroundWindow() == fgBefore);
        }

        internal static bool Run()
        {
            IntPtr root = IntPtr.Zero, other = IntPtr.Zero;
            try {
                Require(GetActiveWindow() == IntPtr.Zero);
                root = Create("STATIC", IntPtr.Zero, 0x80000000);
                other = Create("STATIC", root, 0x80000000);
                uint common = Child | Visible;
                IntPtr ordinary = Create("EDIT", root, common);
                IntPtr password = Create("EDIT", root, common | Protected);
                IntPtr disabled = Create("EDIT", root, common | Protected | 0x08000000);
                IntPtr readOnly = Create("EDIT", root, common | Protected | 0x800);
                IntPtr multiline = Create("EDIT", root, common | 4 | Protected);
                IntPtr hidden = Create("EDIT", root, Child | Protected);
                IntPtr button = Create("BUTTON", root, common | Protected);
                IntPtr foreignRoot = Create("EDIT", other, common | Protected);
                Require((GetWindowLongW(button, -16) & Protected) != 0);
                // SWP_SHOWWINDOW | SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOMOVE | SWP_NOSIZE.
                Require(SetWindowPos(root, IntPtr.Zero, 0, 0, 0, 0, 0x57));
                Require(SetWindowPos(other, IntPtr.Zero, 0, 0, 0, 0, 0x57));
                Expect(root, ordinary, NativeKind.Ordinary);
                var sample = Expect(root, password, NativeKind.Password);
                Expect(root, disabled, NativeKind.Password, true);
                Expect(root, readOnly, NativeKind.Password, false, true);
                Expect(root, multiline, NativeKind.Multiline);
                Expect(root, hidden, NativeKind.Hidden);
                Expect(root, button, NativeKind.Other);
                Expect(root, root, NativeKind.Root);
                Expect(root, foreignRoot, NativeKind.Unknown, issue: NativeIssue.DifferentRoot);
                Expect(root, IntPtr.Zero, NativeKind.NoFocus);
                Require(GetActiveWindow() == IntPtr.Zero);
                Console.WriteLine("PASS 10 native fixture checks on inactive blank windows, no live focus sampling");
                Synthetic(sample);
                Console.WriteLine("PASS 12 synthetic focus and identity checks");
                FailureReasons(sample);
                ChildCases(root, other, ordinary, password, hidden, button, foreignRoot);
                Require(GetActiveWindow() == IntPtr.Zero);
                ProbeTopologyTests();
                return true;
            }
            catch (Exception) {
                Console.Error.WriteLine("FAIL native metadata control");
                return false;
            }
            finally {
                if (other != IntPtr.Zero) DestroyWindow(other);
                if (root != IntPtr.Zero) DestroyWindow(root);
            }
        }
    }
}
#endif
