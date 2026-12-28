using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace FieldObserver
{
    // Read-only P0.9 multi-channel probe console for verified foreground QQ windows.
    // Prints ONLY fixed allowlist enums, counters, and booleans. Zero content, IDs, paths, or coordinates.
    internal static class ProbeConsole
    {
        private static bool english;
        private static string L(string zh, string en) { return english ? en : zh; }
        private static string B(bool v) { return v ? "1" : "0"; }
        private static string B(bool? v) { return !v.HasValue ? "?" : v.Value ? "1" : "0"; }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint mode);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int val, int size);

        private sealed class ProbeSample
        {
            public bool Running;
            public bool Rejected;
            public bool Partial;
            public bool VerifiedForeground;
            public bool StableDuringRead;
            public bool TargetLeftForeground;
            public string Version;
            public WindowKey Window;
            public NativeTopologyEvidence Native;
            public DeepUiaEvidence Deep;
            public CaretAndMsaaEvidence CaretMsaa;
            public ImeEvidence Ime;
            public bool PasswordAnchorValid;
            public bool AccountAnchorValid;

            public bool AllChannelsPopulated(bool withIme)
            {
                return Native != null && Native.Evaluated &&
                    Deep != null && Deep.Evaluated &&
                    CaretMsaa != null && CaretMsaa.MsaaCaretChecked && CaretMsaa.MsaaClientChecked &&
                    (!withIme || (Ime != null && Ime.Checked));
            }

            public bool SameChannels(ProbeSample other, bool withIme)
            {
                if (other == null || !Window.Equals(other.Window) || Version != other.Version) return false;
                if (Native == null || !Native.SameAs(other.Native)) return false;
                if (Deep == null || !Deep.SameAs(other.Deep)) return false;
                if (CaretMsaa == null || !CaretMsaa.SameAs(other.CaretMsaa)) return false;
                if (withIme && (Ime == null || !Ime.SameAs(other.Ime))) return false;
                if (PasswordAnchorValid != other.PasswordAnchorValid || AccountAnchorValid != other.AccountAnchorValid) return false;
                return true;
            }
        }

        private static bool IsVisibleRoot(Identity id, IntPtr root)
        {
            int pid, cloaked;
            if (!id.Live || root == IntPtr.Zero || GetWindowThreadProcessId(root, out pid) == 0 ||
                pid != id.Process.Id || !IsWindowVisible(root) || IsIconic(root)) return false;
            if (DwmGetWindowAttribute(root, 14, out cloaked, sizeof(int)) != 0) return false;
            return cloaked == 0;
        }

        private static ProbeSample CaptureRound(WindowKey? boundWindow, bool withIme)
        {
            var sample = new ProbeSample { Version = "" };
            var verified = new List<Identity>();
            int session;
            using (var self = Process.GetCurrentProcess()) session = self.SessionId;
            try {
                foreach (string image in Policy.Executables(Product.QQ)) {
                    foreach (Process candidate in Process.GetProcessesByName(image)) {
                        Identity id = null;
                        try {
                            if (candidate.SessionId != session) continue;
                            sample.Running = true;
                            id = Identity.Verify(candidate, Product.QQ, image, null);
                            if (id == null) { sample.Rejected = true; continue; }
                            verified.Add(id);
                        } catch (Exception) { sample.Partial = true; }
                        finally { if (id == null) candidate.Dispose(); }
                    }
                }
                if (verified.Count == 0) return sample;

                IntPtr active = GetForegroundWindow();
                if (active == IntPtr.Zero) {
                    if (boundWindow.HasValue) sample.TargetLeftForeground = true;
                    return sample;
                }
                int activePid;
                if (GetWindowThreadProcessId(active, out activePid) == 0 || activePid <= 0) {
                    if (boundWindow.HasValue) sample.TargetLeftForeground = true;
                    return sample;
                }
                Identity owner = null;
                for (int i = 0; i < verified.Count; i++) {
                    if (verified[i].Process.Id == activePid && verified[i].Live) {
                        owner = verified[i];
                        break;
                    }
                }
                if (owner == null) {
                    if (boundWindow.HasValue) sample.TargetLeftForeground = true;
                    return sample;
                }

                IntPtr root = GetAncestor(active, 2);
                int rootPid;
                uint rootThread = GetWindowThreadProcessId(root, out rootPid);
                if (root == IntPtr.Zero || rootThread == 0 || rootPid != activePid || !IsVisibleRoot(owner, root)) {
                    if (boundWindow.HasValue) sample.TargetLeftForeground = true;
                    return sample;
                }

                var key = new WindowKey {
                    Pid = activePid,
                    Root = root,
                    Thread = rootThread,
                    Started = owner.Process.StartTime.ToFileTimeUtc()
                };
                if (boundWindow.HasValue && !boundWindow.Value.Equals(key)) {
                    sample.TargetLeftForeground = true;
                    return sample;
                }
                if (GetForegroundWindow() != active || !owner.Live) {
                    if (boundWindow.HasValue) sample.TargetLeftForeground = true;
                    return sample;
                }

                sample.VerifiedForeground = true;
                sample.Version = owner.Version;
                sample.Window = key;

                Func<int, bool> samePub = ProbeReader.CreateSamePublisherChecker(owner);

                // Channel A: Native Topology (anchor rects stay strictly in memory; only validity bools are kept)
                IntPtr nativeFocusHwnd;
                AnchorRect nativeAnchor;
                sample.Native = ProbeReader.ReadNativeTopology(owner, root, active, rootThread, samePub, out nativeFocusHwnd, out nativeAnchor);

                // Channel B + TextPattern2 part of Channel C: Deep UIA
                CaretAndMsaaEvidence caretMsaa;
                AnchorRect uiaAnchor;
                sample.Deep = ProbeReader.ReadDeepUia(owner, verified, root, active, samePub, out caretMsaa, out uiaAnchor);
                sample.CaretMsaa = caretMsaa;

                AnchorRect rootRect = ProbeReader.ReadWindowAnchorRect(root);
                sample.PasswordAnchorValid = ProbePolicy.SelectVisualAnchor(nativeAnchor, uiaAnchor, rootRect, true).IsValid;
                sample.AccountAnchorValid = ProbePolicy.SelectVisualAnchor(nativeAnchor, uiaAnchor, rootRect, false).IsValid;

                // Channel C (MSAA OBJID_CARET & OBJID_CLIENT)
                ProbeReader.ReadMsaa(root, active, nativeFocusHwnd, sample.CaretMsaa);

                // Channel D (Opt-in IME)
                if (withIme) {
                    IntPtr imeTarget = nativeFocusHwnd != IntPtr.Zero ? nativeFocusHwnd : active;
                    sample.Ime = ProbeReader.ReadIme(imeTarget);
                }

                // Post-read stability check: exact same active/root window and live owner
                bool stillSame = owner.Live &&
                    GetForegroundWindow() == active &&
                    GetAncestor(active, 2) == root &&
                    IsVisibleRoot(owner, root);
                sample.StableDuringRead = stillSame;
                if (!stillSame && boundWindow.HasValue) sample.TargetLeftForeground = true;
                return sample;
            } catch (Exception) {
                sample.Partial = true;
                return sample;
            } finally {
                for (int i = 0; i < verified.Count; i++) verified[i].Dispose();
            }
        }

        private static string DescribeFrameworks(FrameworkFlags flags)
        {
            if (flags == FrameworkFlags.None) return "None";
            var sb = new StringBuilder();
            foreach (FrameworkFlags f in new[] {
                FrameworkFlags.Chrome, FrameworkFlags.Win32, FrameworkFlags.WPF, FrameworkFlags.XAML,
                FrameworkFlags.Qt, FrameworkFlags.DirectUI, FrameworkFlags.Other, FrameworkFlags.Unknown
            }) {
                if ((flags & f) != 0) {
                    if (sb.Length > 0) sb.Append('|');
                    sb.Append(f.ToString());
                }
            }
            return sb.ToString();
        }

        private static string DescribeAriaRoles(AriaRoleFlags flags)
        {
            if (flags == AriaRoleFlags.None) return "None";
            var sb = new StringBuilder();
            foreach (AriaRoleFlags f in new[] {
                AriaRoleFlags.Textbox, AriaRoleFlags.Searchbox, AriaRoleFlags.Group, AriaRoleFlags.Radiogroup,
                AriaRoleFlags.Form, AriaRoleFlags.Dialog, AriaRoleFlags.Region, AriaRoleFlags.Combobox,
                AriaRoleFlags.Other, AriaRoleFlags.Unknown
            }) {
                if ((flags & f) != 0) {
                    if (sb.Length > 0) sb.Append('|');
                    sb.Append(f.ToString());
                }
            }
            return sb.ToString();
        }

        private static void PrintReport(ProbeSample sample, FourLayerAssessment assessment, PairedFormAssessment paired, bool anchorValid, int rounds, int consistent, bool withIme)
        {
            Console.WriteLine();
            Console.WriteLine(L("=== P0.9 多通道只读探针摘要（无内容/无句柄/无坐标） ===",
                                "=== P0.9 Multi-Channel Read-Only Probe Summary (No Content/HWNDs/Coords) ==="));
            Console.WriteLine(L("目标 · QQ {0} · 规则 {1} ({2}) · 采样 {3} 轮，连续一致 {4}/3",
                                "Target · QQ {0} · Rule {1} ({2}) · Samples {3}, consistent {4}/3"),
                              String.IsNullOrEmpty(sample.Version) ? "?" : sample.Version,
                              String.IsNullOrEmpty(assessment.RuleVersion) ? "-" : assessment.RuleVersion,
                              assessment.RuleStatus, rounds, consistent);

            var n = sample.Native;
            if (n != null && n.Evaluated) {
                Console.WriteLine(L("[通道A 原生拓扑] Active==Root {0}，ActiveRoot匹配 {1}，Win32Child {2}，WS_CHILD {3}，WS_POPUP {4}，HasOwner {5}，GAParent==Root {6}，GARootOwner==Root {7}",
                                    "[Ch-A Native] Active==Root {0}, ActiveRootMatches {1}, Win32Child {2}, WS_CHILD {3}, WS_POPUP {4}, HasOwner {5}, GAParent==Root {6}, GARootOwner==Root {7}"),
                                  B(n.ActiveEqualsRoot), B(n.ActiveRootMatches), B(n.IsWin32Child),
                                  B(n.ActiveHasWsChild), B(n.ActiveHasWsPopup), B(n.ActiveHasOwner),
                                  B(n.GaParentMatchesRoot), B(n.GaRootOwnerMatchesRoot));
                Console.WriteLine(L("  GuiThreadInfo {0} · FocusRel {1}，FocusClass {2}，SingleLinePwEdit {3}，ReparentedPwEdit {4}（可见 {5}，启用 {6}，只读 {7}）",
                                    "  GuiThreadInfo {0} · FocusRel {1}, FocusClass {2}, SingleLinePwEdit {3}, ReparentedPwEdit {4} (vis {5}, en {6}, ro {7})"),
                                  B(n.GuiThreadInfoOk), n.FocusRelation, n.FocusClass,
                                  B(n.FocusSingleLinePasswordEdit), B(n.FocusReparentedSingleLinePasswordEdit),
                                  B(n.FocusVisible), B(n.FocusEnabled), B(n.FocusReadOnly));
                Console.WriteLine(L("  Caret · HasCaret {0}，Blinking {1}，MatchesFocus {2}，RectNonEmpty {3}",
                                    "  Caret · HasCaret {0}, Blinking {1}, MatchesFocus {2}, RectNonEmpty {3}"),
                                  B(n.HasCaret), B(n.CaretBlinking), B(n.CaretMatchesFocusHwnd), B(n.CaretRectNonEmpty));
                Console.WriteLine(L("  子窗口枚举 {0}（截断 {1}）· Focus在枚举内 {2}，可见 {3}，同PID {4}，同签跨PID {5}，其他PID {6}，可见Edit {7}（密码 {8}），ChromeRender {9}，Custom {10}",
                                    "  ChildEnum {0} (trunc {1}) · focusEnumerated {2}, vis {3}, samePid {4}, samePubForeignPid {5}, otherPid {6}, visEdit {7} (pw {8}), ChromeRender {9}, Custom {10}"),
                                  B(n.ChildEnumOk), B(n.ChildEnumTruncated), B(n.FocusEnumeratedAsChildOfRoot),
                                  n.VisibleChildHwnds, n.SamePidChildHwnds,
                                  n.SamePublisherForeignPidHwnds, n.OtherPidChildHwnds, n.VisibleEditChildHwnds,
                                  n.VisiblePasswordEditChildHwnds, n.ChromeRenderChildHwnds, n.CustomChildHwnds);
            } else {
                Console.WriteLine(L("[通道A 原生拓扑] 未求值", "[Ch-A Native] not evaluated"));
            }

            var d = sample.Deep;
            if (d != null && d.Evaluated) {
                Console.WriteLine(L("[通道B 深度UIA] ControlView Edit {0} (Pw {1}) · Docs {2} · RawView Edit {3} (Pw {4}，NonCtrlEdit {5}，ForeignPid {6}) · 截断 {7}",
                                    "[Ch-B DeepUIA] ControlView Edit {0} (Pw {1}) · Docs {2} · RawView Edit {3} (Pw {4}, NonCtrlEdit {5}, ForeignPid {6}) · trunc {7}"),
                                  d.ControlViewEditCount, d.ControlViewPasswordCount, d.DocumentCount, d.RawViewEditCount,
                                  d.RawViewPasswordCount, d.RawViewNonControlEditCount, d.RawViewForeignPidCount, B(d.TreeQueryTruncated));
                Console.WriteLine(L("  焦点节点 · 数量 {0}（非根 {1}，根同焦 {2}，冲突 {3}），角色 {4}，可见 {5}，启用 {6}，可聚焦 {7}，UIA密码 {8}，Framework {9}，AriaRole {10}，IsControl {11}，独立HWND {12}",
                                    "  Focused · count {0} (nonRoot {1}, rootCoFocus {2}, conflict {3}), role {4}, vis {5}, en {6}, focusable {7}, UIA pw {8}, Framework {9}, AriaRole {10}, IsControl {11}, distinctHwnd {12}"),
                                  d.FocusedCount, d.NonRootFocusedCount, B(d.RootAlsoFocused), B(d.HasFocusConflict), d.FocusedRole, B(d.FocusedVisible),
                                  B(d.FocusedEnabled), B(d.FocusedFocusable), B(d.FocusedUiaIsPassword),
                                  d.FocusedFramework, d.FocusedAriaRole, B(d.FocusedIsControlElement), B(d.FocusedHasDistinctNativeHwnd));
                Console.WriteLine(L("  焦点旧状态 · 可用 {0}，Focused {1}，Focusable {2}，Protected {3}，ReadOnly {4}，Unavail {5}，Invis {6}，Offscreen {7}",
                                    "  Focused Legacy · avail {0}, Focused {1}, Focusable {2}, Protected {3}, ReadOnly {4}, Unavail {5}, Invis {6}, Offscreen {7}"),
                                  B(d.FocusedLegacyStateAvailable), B(d.FocusedLegacyFocused), B(d.FocusedLegacyFocusable),
                                  B(d.FocusedLegacyProtected), B(d.FocusedLegacyReadOnly), B(d.FocusedLegacyUnavailable),
                                  B(d.FocusedLegacyInvisible), B(d.FocusedLegacyOffscreen));
                Console.WriteLine(L("  深度遍历 · 父可见缺失 {0}，最大深度 {1}，节点 {2}，达深度上限 {3}，达节点上限 {4}，达叶底 {5}",
                                    "  DeepWalk · parentVisMissing {0}, maxDepth {1}, nodes {2}, hitDepthLim {3}, hitNodeLim {4}, leafOnly {5}"),
                                  B(d.ParentVisibilityMissing), d.MaxDepthReached, d.NodesVisited,
                                  B(d.HitDepthLimit), B(d.HitNodeLimit), B(d.ReachedLeafOnly));
                Console.WriteLine(L("  后代统计 · Edit {0} (Pw {1}，LegacyProt {2})，Group {3}，Pane {4}，Custom {5}，Doc {6}，Text {7}，Btn {8}，Other {9}",
                                    "  Descendants · Edit {0} (Pw {1}, LegacyProt {2}), Group {3}, Pane {4}, Custom {5}, Doc {6}, Text {7}, Btn {8}, Other {9}"),
                                  d.EditCount, d.ProtectedEditCount, d.LegacyProtectedCount, d.GroupCount,
                                  d.PaneCount, d.CustomCount, d.DocumentCount, d.TextCount, d.ButtonCount, d.OtherCount);
                Console.WriteLine(L("  后代边界 · NonCtrl {0}，DistinctHwnds {1}，ForeignPid {2}（同签 {3}，其他 {4}）· Frameworks {5} · AriaRoles {6}",
                                    "  DescBounds · NonCtrl {0}, DistinctHwnds {1}, ForeignPid {2} (samePub {3}, other {4}) · Frameworks {5} · AriaRoles {6}"),
                                  d.NonControlElementCount, d.DistinctNativeHwndCount, d.ForeignPidCount,
                                  d.SamePublisherForeignPidCount, d.OtherForeignPidCount,
                                  DescribeFrameworks(d.DescendantFrameworks), DescribeAriaRoles(d.DescendantAriaRoles));
            } else {
                Console.WriteLine(L("[通道B 深度UIA] 未求值", "[Ch-B DeepUIA] not evaluated"));
            }

            var c = sample.CaretMsaa;
            if (c != null) {
                Console.WriteLine(L("[通道C 光标与MSAA] FocusTP2 可用 {0} / 活跃 {1} · DocTP2 可用 {2} / 活跃 {3}",
                                    "[Ch-C Caret/MSAA] FocusTP2 avail {0} / active {1} · DocTP2 avail {2} / active {3}"),
                                  B(c.FocusedTextPattern2Available), B(c.FocusedTextCaretActive),
                                  B(c.DocumentTextPattern2Available), B(c.DocumentTextCaretActive));
                Console.WriteLine(L("  MSAA Caret 检查 {0}（存在 {1}，可见 {2}）· MSAA Client 检查 {3}（焦点存在 {4}，角色 {5}，受保护 {6}，聚焦 {7}，只读 {8}）",
                                    "  MSAA Caret checked {0} (present {1}, vis {2}) · MSAA Client checked {3} (focus {4}, role {5}, prot {6}, foc {7}, ro {8})"),
                                  B(c.MsaaCaretChecked), B(c.MsaaCaretPresent), B(c.MsaaCaretVisible),
                                  B(c.MsaaClientChecked), B(c.MsaaFocusPresent), c.MsaaFocusRole,
                                  B(c.MsaaFocusProtected), B(c.MsaaFocusFocused), B(c.MsaaFocusReadOnly));
            }

            if (withIme) {
                var ime = sample.Ime;
                Console.WriteLine(L("[通道D IME] 已检查 {0}，ImeWnd存在 {1}，OpenStatus {2}，Mode {3}",
                                    "[Ch-D IME] checked {0}, imeWnd {1}, openStatus {2}, mode {3}"),
                                  ime != null ? B(ime.Checked) : "0",
                                  ime != null ? B(ime.ImeWndPresent) : "0",
                                  ime != null ? B(ime.OpenStatus) : "?",
                                  ime != null ? ime.ConversionMode.ToString() : "Unknown");
            } else {
                Console.WriteLine(L("[通道D IME] 默认关闭（需显式 --with-ime 开启）",
                                    "[Ch-D IME] disabled by default (enable with --with-ime)"));
            }

            Console.WriteLine(L("[四层评估] L1={0} · L2={1} · L3={2} · L4={3}（Caret线索 {4}）",
                                "[4-Layer] L1={0} · L2={1} · L3={2} · L4={3} (caretSignal {4})"),
                              assessment.Layer1, assessment.Layer2, assessment.Layer3, assessment.Layer4,
                              B(assessment.HasAnyCaretSignal));
            int docCount = (d != null && d.Evaluated) ? d.DocumentCount : 0;
            bool rootCoFocus = (d != null && d.Evaluated && d.RootAlsoFocused);
            Console.WriteLine(L("[配对评估] Paired={0} · Docs={1} · RootCoFocus={2} · AnchorValid={3} · PreviewPopup={4} · Autofill={5}",
                                "[Paired] Paired={0} · Docs={1} · RootCoFocus={2} · AnchorValid={3} · PreviewPopup={4} · Autofill={5}"),
                              paired.Field, docCount, B(rootCoFocus), B(anchorValid),
                              B(paired.CanShowPreviewPopup), B(paired.CanAllowAutofill));
            Console.WriteLine(L("仅作只读诊断。聚焦 Group 永不升级为密码硬证据；DegradeToL4ProtectedAssist 严禁自动填写。",
                                "Read-only diagnostics. A focused Group never upgrades to hard password proof; DegradeToL4ProtectedAssist forbids autofill."));
        }

        internal static int Run(bool en, bool withIme)
        {
            english = en;
            Console.WriteLine(L("P0.9 QQ 多通道只读探针 · 等待已核验 QQ 前台窗口最多 30 秒，命中后采集最多 10 秒（3 次一致提前结束）。",
                                "P0.9 QQ multi-channel read-only probe · wait up to 30 s for verified foreground QQ, then sample up to 10 s (early stop after 3 consistent snapshots)."));
            Console.WriteLine(L("不会启动应用、切换焦点或写入任何内容。请将焦点停留在待测控件上，无需输入。",
                                "No launch, focus change, or write. Keep focus on the target control without typing."));

            var clock = Stopwatch.StartNew();
            WindowKey? boundWindow = null;
            long boundAtMs = 0;
            ProbeSample lastSample = null;
            int rounds = 0;
            int consistent = 0;

            while (true) {
                long now = clock.ElapsedMilliseconds;
                long deadline = boundWindow.HasValue ? Math.Min(40000L, boundAtMs + 10000L) : 30000L;
                int remaining = (int)Math.Max(0L, deadline - now);
                if (remaining <= 0) break;

                ProbeSample current = null;
                WindowKey? capturedBound = boundWindow;
                var worker = new Thread(delegate() {
                    try { current = CaptureRound(capturedBound, withIme); }
                    catch (Exception) { }
                }) { IsBackground = true };
                worker.SetApartmentState(ApartmentState.MTA);
                worker.Start();
                int wait = Math.Min(8000, remaining);
                bool completed = worker.Join(wait);
                if (!completed && !boundWindow.HasValue && wait == remaining) {
                    break;
                }
                if (!completed || current == null) {
                    Console.WriteLine(L("读取超时或失败，本轮快照已丢弃。", "Read timed out or failed; snapshot discarded."));
                    return 1;
                }

                if (!boundWindow.HasValue) {
                    if (current.VerifiedForeground) {
                        boundWindow = current.Window;
                        boundAtMs = clock.ElapsedMilliseconds;
                        rounds = 1;
                        if (current.StableDuringRead && current.AllChannelsPopulated(withIme)) {
                            consistent = 1;
                        }
                        lastSample = current;
                        Console.WriteLine(L("[+{0}s] 已绑定已核验前台 QQ {1}", "[+{0}s] Bound verified foreground QQ {1}"),
                                          clock.ElapsedMilliseconds / 1000, current.Version);
                    }
                } else {
                    if (current.TargetLeftForeground || !current.VerifiedForeground) {
                        Console.WriteLine(L("[+{0}s] 目标窗口已离开前台，停止采集。", "[+{0}s] Target left foreground; stopping."),
                                          clock.ElapsedMilliseconds / 1000);
                        break;
                    }
                    rounds++;
                    if (current.StableDuringRead && current.AllChannelsPopulated(withIme)) {
                        if (lastSample != null && current.SameChannels(lastSample, withIme)) consistent++;
                        else consistent = 1;
                    } else {
                        consistent = 0;
                    }
                    lastSample = current;
                    if (consistent >= 3) break;
                }

                long after = clock.ElapsedMilliseconds;
                long nextDeadline = boundWindow.HasValue ? Math.Min(40000L, boundAtMs + 10000L) : 30000L;
                int sleep = (int)Math.Min(1000L, Math.Max(0L, nextDeadline - after));
                if (sleep <= 0) break;
                Thread.Sleep(sleep);
            }

            if (lastSample == null || !boundWindow.HasValue) {
                Console.WriteLine(L("等待结束，未捕获已核验的 QQ 前台窗口。", "Wait expired without a verified foreground QQ window."));
                return 0;
            }

            var d = lastSample.Deep;
            bool isSingleEdit = d != null && d.Evaluated && d.FocusedCount == 1 && !d.HasFocusConflict &&
                d.FocusedRole == NodeRole.Edit && d.FocusedVisible && d.FocusedEnabled && d.FocusedFocusable;
            bool isSingleGroup = d != null && d.Evaluated && d.FocusedCount == 1 && !d.HasFocusConflict &&
                d.FocusedRole == NodeRole.Group && d.FocusedVisible;

            var input = new ProbeAssessmentInput {
                Product = Product.QQ,
                AppVerified = true,
                ForegroundTarget = lastSample.VerifiedForeground && !lastSample.TargetLeftForeground,
                ObservedVersion = lastSample.Version,
                SameWindowAndStable = lastSample.StableDuringRead && consistent >= 2,
                HasFocusConflict = d != null && d.HasFocusConflict,
                FocusedIsSingleVisibleEdit = isSingleEdit,
                FocusedUiaIsPassword = d != null ? d.FocusedUiaIsPassword : null,
                FocusedIsSingleVisibleGroup = isSingleGroup,
                Native = lastSample.Native,
                Deep = lastSample.Deep,
                CaretMsaa = lastSample.CaretMsaa,
                Ime = lastSample.Ime
            };
            var assessment = ProbePolicy.Evaluate(input);
            bool anchorValid = assessment.Layer3 == Layer3PasswordProof.ConfirmedReparentedNativePasswordEdit
                ? lastSample.PasswordAnchorValid
                : lastSample.AccountAnchorValid;
            var paired = ProbePolicy.EvaluatePairedQQ(input, anchorValid);
            PrintReport(lastSample, assessment, paired, anchorValid, rounds, consistent, withIme);
            return 0;
        }
    }
}
