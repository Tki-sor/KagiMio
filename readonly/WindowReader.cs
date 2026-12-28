using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FieldObserver
{
    internal enum PairAvailability { NotRunning, Unverified, Background, Foreground }

    internal sealed class Report
    {
        public bool Running { get; set; }
        public bool Rejected { get; set; }
        public bool Partial { get; set; }
        public FrontState Before { get; set; }
        public FrontState After { get; set; }
        public FocusEvidence Focus { get; set; }
        public Counts Sample { get; set; }
        public NativeResult Native { get; set; }
        public PairFrame Pair { get; set; }
        public PairGap Gap { get; set; }
        public readonly List<string> Versions = new List<string>();
        public readonly List<Counts> Windows = new List<Counts>();
        public PairAvailability Availability {
            get {
                if (!Running && !Partial) return PairAvailability.NotRunning;
                if (Versions.Count == 0) return PairAvailability.Unverified;
                return Before == FrontState.Target ? PairAvailability.Foreground : PairAvailability.Background;
            }
        }
    }

    internal static class WindowReader
    {
        private delegate bool WindowVisitor(IntPtr window, IntPtr ignored);
        [DllImport("user32.dll")] private static extern bool EnumThreadWindows(int thread, WindowVisitor visitor, IntPtr arg);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

        private static bool Visible(Identity id, IntPtr window)
        {
            int pid, cloaked;
            if (!id.Live || GetWindowThreadProcessId(window, out pid) == 0 || pid != id.Process.Id ||
                !IsWindowVisible(window) || IsIconic(window)) return false;
            if (DwmGetWindowAttribute(window, 14, out cloaked, sizeof(int)) != 0)
                throw new InvalidOperationException();
            return cloaked == 0;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint mode);

        // A foreground handle outside the allowlist is used only for the ownership check.
        // Never resolve a global focused element or inspect the UI of that process.
        private static FrontState CheckFront(IList<Identity> family, FocusPolicy policy, Stopwatch clock,
                                             bool before, out Identity owner, out IntPtr root, out IntPtr active, out uint thread)
        {
            owner = null;
            root = IntPtr.Zero;
            active = IntPtr.Zero;
            thread = 0;
            try {
                active = GetForegroundWindow();
                if (active == IntPtr.Zero) return FrontState.None;
                int pid;
                if (GetWindowThreadProcessId(active, out pid) == 0) return FrontState.Switching;
                foreach (var id in family)
                    if (id.Process.Id == pid && id.Live) { owner = id; break; }
                if (owner == null) return FrontState.Outside;
                // GA_ROOT follows child windows only. GA_ROOTOWNER would merge separate dialogs.
                root = GetAncestor(active, 2);
                int rootPid;
                thread = GetWindowThreadProcessId(root, out rootPid);
                if (root == IntPtr.Zero || thread == 0 || rootPid != pid || !Visible(owner, root))
                    return FrontState.Unavailable;
                var key = new WindowKey {
                    Pid = pid, Root = root, Thread = thread,
                    Started = owner.Process.StartTime.ToFileTimeUtc()
                };
                if (GetForegroundWindow() != active || !owner.Live) return FrontState.Switching;
                return policy.Match(key, clock.ElapsedMilliseconds, before);
            } catch (Exception) { return FrontState.Unavailable; }
        }

        internal static void InspectBound(IList<Identity> family, Report report, FocusPolicy policy, Stopwatch clock)
        {
            Identity owner;
            IntPtr root, active;
            uint thread;
            report.Before = CheckFront(family, policy, clock, true, out owner, out root, out active, out thread);
            if (policy.PairMode) {
                if (report.Before != FrontState.Target) return;
                var boundOwner = owner;
                var boundRoot = root;
                var boundActive = active;
                uint boundThread = thread;
                Func<bool> verify = delegate {
                    int pid, rootPid;
                    return policy.Remaining(clock.ElapsedMilliseconds) > 0 && boundOwner.Live &&
                        GetForegroundWindow() == boundActive && GetAncestor(boundActive, 2) == boundRoot &&
                        GetWindowThreadProcessId(boundActive, out pid) != 0 && pid == boundOwner.Process.Id &&
                        GetWindowThreadProcessId(boundRoot, out rootPid) == boundThread && rootPid == pid &&
                        Visible(boundOwner, boundRoot);
                };
                PairGap gap;
                var frame = PairReader.Read(owner, root, verify, out gap);
                report.After = CheckFront(family, policy, clock, false, out owner, out root, out active, out thread);
                if (report.After != FrontState.Target || active != boundActive || !verify()) {
                    report.Gap = PairGap.Foreground;
                    return;
                }
                if (frame != null && (frame.Window.Root != boundRoot || frame.Window.Thread != boundThread ||
                    frame.Window.Pid != boundOwner.Process.Id ||
                    frame.Window.Started != boundOwner.Process.StartTime.ToFileTimeUtc())) {
                    report.Gap = PairGap.Window;
                    return;
                }
                if (frame != null && active != root) frame.Limited = true;
                report.Gap = gap;
                report.Pair = frame;
                return;
            }
            Counts sample = null;
            if (report.Before == FrontState.Target) {
                var native = NativeFocus.Capture(owner, root, active, thread);
                try {
                    sample = NativeMetadata.Read(owner, family, root, true);
                    if (sample == null) report.Partial = true;
                } catch (Exception) { report.Partial = true; }
                report.After = CheckFront(family, policy, clock, false, out owner, out root, out active, out thread);
                if (report.After == FrontState.Target)
                    report.Native = NativeFocus.Compare(native, NativeFocus.Capture(owner, root, active, thread));
            }
            bool canFinish = report.Native.Kind != NativeKind.Unknown && report.Native.Kind != NativeKind.Changed &&
                             report.Native.Kind != NativeKind.Hidden && report.Native.Kind != NativeKind.NoFocus;
            report.Sample = policy.Finish(report.Before, report.After, sample, clock.ElapsedMilliseconds, canFinish);
            report.Focus = report.Sample != null ? report.Sample.Focus :
                (report.Before == FrontState.Target && (report.After != FrontState.Target ||
                 (sample != null && sample.Focus == FocusEvidence.Changed))) ? FocusEvidence.Changed : FocusEvidence.Unknown;
        }

        internal static void InspectWindows(Identity id, IEnumerable<Identity> family, Report report)
        {
            var handles = new HashSet<IntPtr>();
            WindowVisitor visitor = delegate(IntPtr hwnd, IntPtr unused) {
                try { if (Visible(id, hwnd)) handles.Add(hwnd); }
                catch (Exception) { report.Partial = true; }
                return true;
            };
            foreach (ProcessThread thread in id.Process.Threads) {
                if (!id.Live) { report.Partial = true; return; }
                EnumThreadWindows(thread.Id, visitor, IntPtr.Zero);
            }
            foreach (IntPtr handle in handles) {
                Counts result = null;
                try {
                    if (Visible(id, handle)) {
                        result = NativeMetadata.Read(id, family, handle);
                        if (!Visible(id, handle)) result = null;
                        if (result != null) result.Foreground = GetForegroundWindow() == handle;
                    }
                }
                catch (Exception) { /* No provider exception text leaves this process. */ }
                report.Windows.Add(result);
            }
        }
    }
}
