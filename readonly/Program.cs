using System;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace FieldObserver
{
    internal static class Program
    {
        private static bool english;
        private static string L(string zh, string en) { return english ? en : zh; }
        private static string Label(Product product) {
            return product == Product.WeChat ? L("微信", "WeChat") : product.ToString();
        }

        private static string Describe(Finding result)
        {
            switch (result) {
                case Finding.Empty: return L("未见可见字段", "No visible fields");
                case Finding.Ordinary: return L("仅普通框，未见密码标记", "Ordinary edits only");
                case Finding.PasswordOnly: return L("仅密码框，未确认登录", "Password edit only, login unconfirmed");
                case Finding.PossiblePair: return L("疑似账号密码组合，未确认", "Possible login pair, unconfirmed");
                default: return L("字段组合或属性未决", "Ambiguous fields or unavailable properties");
            }
        }

        private static void Print(Product product, Report report)
        {
            Console.WriteLine();
            Console.WriteLine(Label(product) + " " + (report == null ? "" : String.Join(", ", report.Versions)));
            if (report == null) { Console.WriteLine(L("访问失败", "Inspection failed")); return; }
            if (report.Rejected) Console.WriteLine(L("有进程未通过身份核验，已跳过", "Unverified process skipped"));
            if (report.Partial) Console.WriteLine(L("部分信息无法访问", "Some information inaccessible"));
            if (!report.Running && !report.Partial) {
                Console.WriteLine(L("当前会话未运行", "Not running in this session"));
                return;
            }
            if (report.Versions.Count == 0) return;
            if (report.Windows.Count == 0) {
                Console.WriteLine(report.Partial
                    ? L("未确认可见窗口，部分访问失败", "Visible windows unconfirmed due to partial access")
                    : L("无可见窗口，可能已隐藏或最小化", "No visible window, possibly hidden or minimized"));
                return;
            }
            Console.WriteLine(L("可见顶层窗口 {0}", "Visible top-level windows {0}"), report.Windows.Count);
            for (int i = 0; i < report.Windows.Count; i++) {
                var c = report.Windows[i];
                Console.Write("  #{0}  ", i + 1);
                if (c == null) {
                    Console.WriteLine(L("访问失败或窗口已变化", "Inaccessible or window changed"));
                    continue;
                }
                Console.WriteLine(L("前台 {0}，同源子树 {1}，文档 {2}（另隐藏 {3}，可见性未知 {4}）",
                                    "Foreground {0}, trusted descendants {1}, documents {2} (hidden {3}, visibility unknown {4})"),
                                  c.Foreground ? 1 : 0, c.HasChildren ? 1 : 0, c.Documents, c.DocumentHidden, c.DocumentUnknown);
                Console.WriteLine(L("      可见字段 {0}（标准编辑 {1}，同源跨进程 {2}），普通 {3}，UIA 密码 {4}，仅旧保护 {5}，类型未决 {6}",
                                    "      Visible fields {0} (standard edits {1}, trusted peers {2}), ordinary {3}, UIA password {4}, legacy only {5}, unknown kind {6}"),
                                  c.Fields, c.Edits, c.PeerFields, c.Ordinary, c.Passwords, c.LegacyOnly, c.UnknownKind);
                Console.WriteLine(L("      可聚焦 {0}，声明可写 {1}，焦点 {2}（其中 UIA 密码 {3}），旧保护合计 {4}，属性不全 {5}，另隐藏 {6}，可见性未知 {7}",
                                    "      Focusable {0}, advertised write {1}, focused {2} (UIA password {3}), legacy protected {4}, incomplete {5}, hidden {6}, visibility unknown {7}"),
                                  c.Focusable, c.Writable, c.Focused, c.FocusedPasswords, c.LegacyProtected, c.Uncertain, c.Hidden, c.UnknownVisibility);
                Console.WriteLine("      " + Describe(c.Result));
            }
        }

        private static string FrontName(FrontState state)
        {
            switch (state) {
                case FrontState.Target: return L("目标窗", "target");
                case FrontState.OtherTrusted: return L("另一已核验 QQ 窗口", "different verified QQ window");
                case FrontState.None: return L("系统暂未报告前台", "no foreground reported");
                case FrontState.Outside: return L("未命中已核验 QQ", "outside verified QQ");
                case FrontState.Switching: return L("正在切换", "changing");
                case FrontState.Unavailable: return L("归属未确认", "unverified");
                default: return L("未读取", "not sampled");
            }
        }

        private static string FocusName(FocusEvidence evidence)
        {
            switch (evidence) {
                case FocusEvidence.Document: return L("文档宿主聚焦", "document focused");
                case FocusEvidence.NonField: return L("非编辑控件聚焦", "non-edit host focused");
                case FocusEvidence.MarkedNonEdit: return L("聚焦控件带密码标记，但不是标准编辑框", "marked non-edit focused");
                case FocusEvidence.LegacyOnly: return L("聚焦控件仅见旧保护位", "only a legacy protection flag on focus");
                case FocusEvidence.UnmarkedEdit: return L("未标记的编辑框聚焦", "unmarked edit focused");
                case FocusEvidence.Password: return L("密码标记与字段焦点同时出现", "focused edit with password flag");
                case FocusEvidence.Absent: return L("核验范围内未观测到焦点", "no focus observed in verified scope");
                case FocusEvidence.Changed: return L("窗口、焦点或标记变化，本轮丢弃", "window, focus or flags changed; discarded");
                case FocusEvidence.Ambiguous: return L("多个节点报告聚焦", "multiple focus reports");
                default: return L("证据不足", "unknown");
            }
        }

        private static string ShapeName(ShapeKind kind)
        {
            switch (kind) {
                case ShapeKind.None: return L("未见聚焦节点", "no focus observed");
                case ShapeKind.SingleEdit: return L("单一编辑框，祖先链已核实", "one edit with verified ancestry");
                case ShapeKind.AncestorEdit: return L("唯一编辑框与同源祖先共同聚焦，仍有歧义",
                                                       "one edit and its verified ancestors share focus, ambiguous");
                case ShapeKind.HostOnly: return L("仅非编辑节点", "non-edit nodes only");
                case ShapeKind.Conflict: return L("焦点冲突", "conflicting focus");
                case ShapeKind.Changed: return L("结构变化", "structure changed");
                default: return L("结构或属性未确认", "structure or properties unknown");
            }
        }

        private static void PrintShape(FocusShape s)
        {
            if (s == null || !s.Stable) {
                Console.WriteLine(L("  无法核对三次焦点快照，节点数未知。", "  Focus snapshots unverified. Counts unknown."));
                return;
            }
            string[] roles = { "根", "窗口", "窗格", "组", "文档", "自定义", "按钮", "编辑", "其他", "未知" };
            var counts = new StringBuilder();
            for (int i = 0; i < s.Roles.Length; i++) {
                if (i == (int)NodeRole.Edit || s.Roles[i] == 0) continue;
                counts.AppendFormat("  {0} {1}", english ? ((NodeRole)i).ToString() : roles[i], s.Roles[i]);
            }
            Console.WriteLine(L("  三次快照一致 · 聚焦节点 {0}，标准编辑 {1}{2} · {3}",
                                "  Three matching snapshots · focused {0}, edits {1}{2} · {3}"),
                              s.Total, s.Edits, counts, ShapeName(s.Kind));
            Console.WriteLine(L("  焦点保护 · UIA {0}，仅旧保护 {1}，未见标记 {2}，未知 {3}（旧模式不可用 {4}，旧状态未知 {5}）",
                                "  Focus protection · UIA {0}, legacy only {1}, no flag {2}, unknown {3} (legacy unavailable {4}, legacy unknown {5})"),
                              s.Password, s.Legacy, s.Unmarked, s.Unknown, s.LegacyUnavailable, s.LegacyUnknown);
            Console.WriteLine(L("  焦点隐藏 {0}，可见性未知 {1} · 非编辑节点支持 ValuePattern {2}，声明可写 {3}，能力未知 {4}",
                                "  Focus hidden {0}, visibility unknown {1} · non-edit ValuePattern {2}, advertised write {3}, capability unknown {4}"),
                              s.Hidden, s.UnknownVisibility, s.HostValue, s.HostWritable, s.HostCapabilityUnknown);
        }

        private static string GroupName(GroupKind kind)
        {
            switch (kind) {
                case GroupKind.Empty: return L("未公开子节点", "no children exposed");
                case GroupKind.NoCandidate: return L("未见可见编辑框或保护标记", "no visible edit or protection flag");
                case GroupKind.Unmarked: return L("未标记的编辑框", "unmarked edit");
                case GroupKind.ProtectedEdit: return L("有密码标记的编辑框，未聚焦", "password-marked edit without focus");
                case GroupKind.LegacyOnly: return L("仅旧式保护", "legacy flag only");
                case GroupKind.NonEdit: return L("标记在非编辑节点", "marked non-edit");
                case GroupKind.Multiple: return L("多个候选", "multiple candidates");
                case GroupKind.Incomplete: return L("访问、归属或遍历不完整，计数未知", "incomplete access, ancestry or traversal, counts unknown");
                case GroupKind.Changed: return L("快照变化，计数丢弃", "snapshots changed, counts discarded");
                default: return L("属性或焦点未决", "inconclusive properties or focus");
            }
        }

        private static string StepName(GroupStep step)
        {
            switch (step) {
                case GroupStep.Host: return L("组自身", "group");
                case GroupStep.Ancestry: return L("向上核实父链", "ancestry");
                case GroupStep.Descendants: return L("向下遍历后代", "descendants");
                case GroupStep.Presence: return L("检查有无子项", "child presence");
                default: return L("读后复核", "post-read check");
            }
        }

        private static string IssueName(GroupIssue issue)
        {
            switch (issue) {
                case GroupIssue.InvalidHost: return L("组身份或状态未确认", "group not verified");
                case GroupIssue.OwnerLost: return L("进程实例已失效", "process instance lost");
                case GroupIssue.MissingProcess: return L("进程归属缺失", "process unavailable");
                case GroupIssue.DifferentProcess: return L("进程不同", "different process");
                case GroupIssue.WrongWindow: return L("根窗口不符", "root window mismatch");
                case GroupIssue.MissingParent: return L("缺少父节点", "missing parent");
                case GroupIssue.ParentMismatch: return L("父子关系不符", "parent mismatch");
                case GroupIssue.NestedWindow: return L("遇到另一窗口节点", "nested window");
                case GroupIssue.Hidden: return L("祖先隐藏", "hidden ancestor");
                case GroupIssue.UnknownVisibility: return L("非根祖先可见性未知", "non-root ancestor visibility unknown");
                case GroupIssue.VisibilityConflict: return L("父子可见性冲突", "inconsistent visibility");
                case GroupIssue.UnknownType: return L("祖先类型未知", "ancestor type unknown");
                case GroupIssue.MissingIdentity: return L("节点身份缺失", "node identity unavailable");
                case GroupIssue.Repeated: return L("节点身份重复", "duplicate node identity");
                case GroupIssue.ParentLimit: return L("父链超过上限", "ancestor limit");
                case GroupIssue.DepthLimit: return L("后代层数超过上限", "descendant depth limit");
                case GroupIssue.NodeLimit: return L("后代数量超过上限", "descendant count limit");
                case GroupIssue.HostChanged: return L("组焦点、类型或可见性未保持", "group focus, type or visibility not retained");
                case GroupIssue.ReadError: return L("无障碍接口访问失败", "provider access failed");
                default: return L("快照未完成", "incomplete snapshot");
            }
        }

        private static void PrintLocal(LocalGroup local)
        {
            if (local == null) return;
            if (!local.Valid) {
                Console.WriteLine(L("  局部结构未通过边界、容量或一致性检查，计数丢弃。",
                                    "  Local structure outside limits or inconsistent. Counts discarded."));
                return;
            }
            Console.WriteLine(L("  局部两层，外层可见性未证 · 直接子项 {0}，两层合计 {1}，可见且启用 {2}",
                                "  Two local levels, outer visibility unknown · direct children {0}, total {1}, visible and enabled {2}"),
                              local.Direct, local.Total, local.Eligible);
            Console.WriteLine(L("  跳过 {0} · 隐藏 {1}，可见性未知 {2}，禁用 {3}，启用状态未知 {4}",
                                "  Skipped {0} · hidden {1}, visibility unknown {2}, disabled {3}, enabled unknown {4}"),
                              local.Skipped, local.Hidden, local.VisibilityUnknown, local.Disabled, local.EnabledUnknown);
            if (local.Eligible == 0) return;
            string[] names = { "编辑", "组", "文档", "按钮", "文本类型", "窗格", "自定义", "其他", "未知" };
            var labels = new StringBuilder();
            for (int i = 0; i < local.Roles.Length; i++) {
                if (local.Roles[i] > 0) labels.AppendFormat("  {0} {1}", english ? ((LocalRole)i).ToString() : names[i], local.Roles[i]);
            }
            Console.WriteLine(L("  局部类型", "  Local types") + labels);
            Console.WriteLine(L("  局部保护 · UIA 密码 {0}，仅旧保护 {1}，未见标记 {2}，未知 {3}（旧模式不可用 {4}，旧状态未知 {5}）",
                                "  Local protection · UIA password {0}, legacy only {1}, no flag {2}, unknown {3} (legacy unavailable {4}, legacy unknown {5})"),
                              local.Password, local.Legacy, local.Unmarked, local.Unknown, local.LegacyUnavailable, local.LegacyUnknown);
            if (local.EditDepth > 0)
                Console.WriteLine(L("  同窗唯一可见编辑框与组下第 {0} 层节点相符，未确认焦点或用途。",
                                    "  The window's single visible edit matched at local depth {0}. Focus and purpose unverified."),
                                  local.EditDepth);
        }

        private static void PrintGroup(GroupEvidence group)
        {
            if (group == null) return;
            Console.WriteLine(L("  聚焦组下 · ", "  Under focused group · ") + GroupName(group.Kind));
            if (group.Kind == GroupKind.Incomplete) {
                Console.WriteLine(L("  不完整快照 {0}/3 · 首项 {1} · {2}{3}",
                                    "  Incomplete snapshots {0}/3 · first failure {1} · {2}{3}"),
                                  group.Failed, StepName(group.Step), IssueName(group.Issue),
                                  group.Mixed ? L("，另有不同原因或阶段", ", additional cause or stage") : "");
                if (group.HasChild.HasValue)
                    Console.WriteLine(group.HasChild.Value ?
                        L("  三次独立检查均返回首个子项。该检查未读取子项属性。", "  First child returned three times. This check reads no child properties.") :
                        L("  三次独立检查均未返回首个子项。子树未核实。", "  No first child returned in three checks. Subtree unverified."));
                PrintLocal(group.Local);
                return;
            }
            if (group.Kind == GroupKind.Changed) return;
            Console.WriteLine(L("  后代 {0}，隐藏 {1}，可见性未知 {2} · 可见编辑 {3}，非编辑 {4}，类型未知 {5}，候选 {6}",
                                "  Descendants {0}, hidden {1}, visibility unknown {2} · visible edits {3}, non-edits {4}, type unknown {5}, candidates {6}"),
                              group.Total, group.Hidden, group.VisibilityUnknown, group.Edits, group.NonEdits, group.TypeUnknown, group.Candidates);
            Console.WriteLine(L("  可见后代 · UIA 密码 {0}，仅旧保护 {1}，未见标记 {2}，聚焦 {3}，未聚焦 {4}，焦点未知 {5}",
                                "  Visible descendants · UIA password {0}, legacy only {1}, no flag {2}, focused {3}, unfocused {4}, focus unknown {5}"),
                              group.Password, group.Legacy, group.UnmarkedCount, group.Focused, group.Unfocused, group.FocusUnknown);
            Console.WriteLine(L("  旧模式不可用 {0}，保护位置位 {1}，未置位 {2}，状态未知 {3} · 可见性、类型或保护不全 {4}",
                                "  Legacy unavailable {0}, protected bit set {1}, clear {2}, unknown {3} · incomplete visibility, type or protection {4}"),
                              group.LegacyUnavailable, group.LegacySet, group.LegacyClear, group.LegacyUnknown, group.Unknown);
            Console.WriteLine(L("  组外可见编辑 {0}，UIA 密码 {1}，其中与组同级 {2} · 归属未决 {3}",
                                "  Visible outside group · edits {0}, UIA password {1}, direct siblings {2} · membership unknown {3}"),
                              group.OutsideEdits, group.OutsidePasswords, group.Siblings, group.OutsideUnknown);
        }

        private static int Diagnose()
        {
            Console.WriteLine(L("仅观察已打开的 QQ。请在 30 秒内切到目标 QQ 窗口，点击本轮要检查的账号框或密码框并停留，无需输入。",
                                "QQ only. Within 30 seconds, switch to the intended QQ window and click one account or password field. Do not type."));
            Console.WriteLine(L("命中首个已核验前台窗口后最多观察 15 秒。不会打开应用、切换焦点或填写内容。",
                                "Observation lasts up to 15 seconds after the first verified foreground. No launch, focus change or entry."));
            Console.WriteLine(L("组内控件不会继承组焦点。原生焦点单独判断，无法据此绑定 UIA 控件。",
                                "Children do not inherit group focus. Native focus alone cannot identify a UIA control."));
            var clock = Stopwatch.StartNew();
            var gate = new FocusPolicy();
            int stable = 0;
            string last = null;
            while (gate.Remaining(clock.ElapsedMilliseconds) > 0) {
                Report report = null;
                var worker = new Thread(delegate() {
                    try { report = Observer.Read(Product.QQ, gate, clock); }
                    catch (Exception) { /* Do not expose paths or provider responses. */ }
                }) { IsBackground = true };
                worker.SetApartmentState(ApartmentState.MTA);
                // A match made just before the waiting deadline starts a separate
                // observation period. Match rejects any late initial binding.
                int available = gate.Bound ? gate.Remaining(clock.ElapsedMilliseconds) :
                    (int)(45000 - clock.ElapsedMilliseconds);
                int wait = Math.Min(8000, available);
                if (wait <= 0) break;
                worker.Start();
                bool completed = worker.Join(wait);
                if (!completed && wait == available) {
                    Console.WriteLine(L("观察期限已到，已丢弃未完成的快照。", "Time limit reached. Pending snapshot discarded."));
                    return 0;
                }
                if (!completed || report == null) {
                    Console.WriteLine(L("访问失败或超时，本轮结果未知，已停止。", "Read failed or timed out. Result unknown."));
                    return 1;
                }
                string state;
                if (!report.Running && !report.Partial) state = L("未发现当前会话的 QQ", "QQ not running in this session");
                else if (report.Versions.Count == 0) state = L("无法核验 QQ 进程", "no verified QQ process");
                else state = L("读取前 {0}，读取后 {1}", "before {0}, after {1}");
                state = String.Format(state, FrontName(report.Before), FrontName(report.After));
                if (report.Partial) state += L(" · 部分访问失败", " · partial access");
                if (report.Rejected) state += L(" · 跳过未核验进程", " · unverified process skipped");
                if (state != last || report.Before == FrontState.Target) {
                    Console.WriteLine("[+{0}s] QQ {1}  {2}", clock.ElapsedMilliseconds / 1000,
                                      String.Join(", ", report.Versions), state);
                    if (report.Before == FrontState.Target) Console.WriteLine("  " + FocusName(report.Focus));
                    last = state;
                }
                var sample = report.Sample;
                if (sample != null) {
                    stable++;
                    Console.WriteLine(L("  可见文档 {0}，标准编辑 {1}，UIA 密码 {2}，仅旧保护 {3}，旧保护状态未知 {4}，属性不全 {5}，可见性未知 {6}",
                                        "  Documents {0}, edits {1}, UIA passwords {2}, legacy only {3}, legacy unknown {4}, incomplete {5}, visibility unknown {6}"),
                                      sample.Documents, sample.Edits, sample.Passwords, sample.LegacyOnly,
                                      sample.LegacyUnknown, sample.Uncertain, sample.UnknownVisibility);
                    PrintShape(sample.Shape);
                    PrintGroup(sample.Group);
                }
                if (report.Before == FrontState.Target && report.After == FrontState.Target)
                    Console.WriteLine(NativeFocus.Describe(report.Native, english));
                if (gate.Confirmed) {
                    Console.WriteLine(L("连续两轮在同一窗口、同一 UIA 编辑框观测到密码标记和焦点。未验证账号或写入。",
                                        "Two samples matched the same focused UIA password edit. No account or write verification."));
                    return 0;
                }
                Thread.Sleep(Math.Min(1000, gate.Remaining(clock.ElapsedMilliseconds)));
            }
            if (!gate.Bound) Console.WriteLine(L("等待结束，未确认 QQ 目标窗口在前台。", "Wait expired without a verified foreground QQ window."));
            else Console.WriteLine(L("保留 {0} 轮窗口样本，未取得两轮一致的密码焦点证据。无法据此判断兼容性。",
                                     "Kept {0} window samples. No repeated password focus evidence. Compatibility remains unknown."), stable);
            return 0;
        }

        [MTAThread]
        public static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            if (Array.IndexOf(args, "--qq-pair") >= 0) {
                if (args.Length == 1) return PairConsole.Run(false);
                if (args.Length == 2 && Array.IndexOf(args, "--en") >= 0) return PairConsole.Run(true);
                return 2;
            }
            if (Array.IndexOf(args, "--qq-probe") >= 0) {
                bool probeEn = false, withIme = false;
                foreach (string arg in args) {
                    if (arg == "--qq-probe") continue;
                    else if (arg == "--en") probeEn = true;
                    else if (arg == "--with-ime") withIme = true;
                    else return 2;
                }
                return ProbeConsole.Run(probeEn, withIme);
            }
            bool watch = false, loginCheck = false, qqOnly = false, diagnostic = false;
            foreach (string arg in args) {
                if (arg == "--en") english = true;
                else if (arg == "--watch") watch = true;
                else if (arg == "--login-check") loginCheck = true;
                else if (arg == "--qq-only") qqOnly = true;
                else if (arg == "--qq-diagnose") diagnostic = true;
                else { Console.WriteLine("InspectApps.cmd [--en] [--watch | --login-check] [--qq-only]  /  InspectApps.cmd [--qq-diagnose | --qq-pair | --qq-probe [--with-ime]] [--en]"); return 2; }
            }
            if (diagnostic) return watch || loginCheck || qqOnly ? 2 : Diagnose();
            if (loginCheck && watch) return 2;
            Console.WriteLine(L("只读观察 · 仅统计已打开窗口的控件属性，不验证账号或实际写入。",
                                "Read-only observation of existing windows. No login or write verification."));
            var elapsed = Stopwatch.StartNew();
            if (qqOnly) Console.WriteLine(L("仅观察 QQ。无需输入。", "Observing QQ only. Do not type."));
            else if (loginCheck) Console.WriteLine(L("前 10 秒可点击 QQ 密码框，第 12 至 24 秒可点击 Steam 密码框。无需输入。",
                                                "Optionally click the QQ password field first, then Steam at 12–24 s. Do not type."));
            for (int i = 0; i < (loginCheck ? 9 : watch ? 4 : 1); i++) {
                if (i > 0) {
                    int pause = loginCheck ? i * 3000 - (int)elapsed.ElapsedMilliseconds : 3000;
                    if (elapsed.ElapsedMilliseconds + Math.Max(0, pause) >= 30000) break;
                    if (pause > 0) Thread.Sleep(pause);
                }
                if (watch || loginCheck)
                    Console.WriteLine(L("第 {0} 次观察，已过 {1} 秒", "Observation {0}, {1} seconds elapsed"),
                                      i + 1, elapsed.ElapsedMilliseconds / 1000);
                foreach (Product product in qqOnly ? new[] { Product.QQ } : new[] { Product.QQ, Product.WeChat, Product.Steam }) {
                    Report report = null;
                    Product selected = product;
                    var worker = new Thread(delegate() {
                        try { report = Observer.Read(selected); }
                        catch (Exception) { /* Avoid printing local paths or provider data. */ }
                    }) { IsBackground = true };
                    worker.SetApartmentState(ApartmentState.MTA);
                    int budget = Math.Min(8000, Math.Max(0, 30000 - (int)elapsed.ElapsedMilliseconds));
                    if (budget == 0) return 1;
                    worker.Start();
                    if (!worker.Join(budget)) {
                        Console.WriteLine(L("{0} 观察超时，已停止", "{0} timed out. Inspection stopped."), Label(product));
                        return 1;
                    }
                    Print(product, report);
                }
            }
            return 0;
        }
    }
}
