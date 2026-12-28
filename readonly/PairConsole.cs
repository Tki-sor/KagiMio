using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace FieldObserver
{
    // The console receives only counters and fixed role/availability categories.
    // No sample persistence, access to an input value, or command for an action.
    internal static class PairConsole
    {
        private static bool english;
        private static string L(string zh, string en) { return english ? en : zh; }
        private static string Bit(bool? b) { return !b.HasValue ? "?" : b.Value ? "1" : "0"; }

        private static string Role(int? code)
        {
            switch (code) {
                case 9: return L("窗口", "window");
                case 10: return L("客户区", "client");
                case 15: return L("文档", "document");
                case 16: return L("窗格", "pane");
                case 20: return L("组", "group");
                case 41: return L("静态文本", "static text");
                case 42: return L("文本", "text");
                case 43: return L("按钮", "button");
                case null: return "?";
                default: return L("其他", "other");
            }
        }

        private static string Gap(PairGap gap)
        {
            switch (gap) {
                case PairGap.Foreground: return L("前台变化或观察截止", "foreground changed or time limit");
                case PairGap.Window: return L("窗口或进程归属未核实", "unverified ownership");
                case PairGap.Document: return L("未确定唯一文档", "no unique document");
                case PairGap.Edit: return L("编辑框组合未确认", "edit set unverified");
                case PairGap.Ancestry: return L("同文档归属或可见性未确认", "ancestry or visibility unknown");
                case PairGap.Changed: return L("三次读取有变化", "snapshots changed");
                case PairGap.Limit: return L("节点数量超限", "node limit");
                case PairGap.Provider: return L("属性访问失败", "provider unavailable");
                default: return L("焦点或属性不足", "insufficient focus or properties");
            }
        }

        private static string Profile(PairFrame f, PairState state)
        {
            var k = state == PairState.Edit ? f.Edit : state == PairState.Group ? f.Group : f.PasswordEdit;
            var name = state == PairState.Edit ? L("编辑框", "Edit") :
                       state == PairState.Group ? L("组控件", "Group") : L("带密码标记的编辑框", "Password-marked edit");
            return String.Format(L("{0} · 根焦点 {1}，旧式角色 {2}，可聚焦 {3}，启用 {4}，Text {5}，TextEdit {6}，值模式 {7}，只读 {8}，UIA 密码 {9}，旧模式 {10}，旧保护 {11}，受限 {12}",
                "{0} · root focus {1}, legacy role {2}, focusable {3}, enabled {4}, Text {5}, TextEdit {6}, value pattern {7}, read-only {8}, UIA password {9}, legacy available {10}, legacy protected {11}, limited {12}"),
                name, Bit(f.RootFocused), Role(f.LegacyRole), Bit(k.Focusable), Bit(k.Enabled),
                Bit(f.TextOffered), Bit(f.TextEditOffered), Bit(k.ValueOffered), Bit(k.ReadOnly),
                Bit(k.Password), Bit(k.LegacySupported), Bit(k.LegacySupported == true ? k.Legacy : null), Bit(f.Limited));
        }

        private static void Count(Dictionary<string,int> summary, string key)
        {
            int value;
            summary.TryGetValue(key, out value);
            summary[key] = value + 1;
        }

        private static string Status(Report report)
        {
            if (report.Availability == PairAvailability.NotRunning) return L("当前会话未运行 QQ", "QQ not running in this session");
            if (report.Availability == PairAvailability.Unverified) return L("QQ 进程或签名未核实", "QQ process or signature unverified");
            string state;
            switch (report.Before) {
                case FrontState.Target: state = L("已绑定前台根窗口", "foreground root bound"); break;
                case FrontState.None: state = L("系统未报告前台窗口", "no foreground reported"); break;
                case FrontState.Outside: state = L("未在前台", "not in foreground"); break;
                case FrontState.OtherTrusted: state = L("前台已切至另一个 QQ 窗口", "different QQ window"); break;
                default: state = L("前台归属未确认", "foreground unverified"); break;
            }
            return "QQ " + String.Join(", ", report.Versions) + L(" 已通过身份核验 · ", " verified · ") + state +
                   (report.Partial ? L(" · 部分访问失败", " · partial access") : "") +
                   (report.Rejected ? L(" · 跳过未核验进程", " · unverified process skipped") : "");
        }

        internal static int Run(bool en)
        {
            english = en;
            Console.WriteLine(L("QQ 同窗焦点对照 · 等待前台最多 25 秒，绑定后最多 35 秒。未在前台时不检查控件。",
                                "QQ focus comparison · up to 25 s waiting, then up to 35 s on one foreground root. No background control inspection."));
            Console.WriteLine(L("仅观察已打开的 QQ，无需输入。可在两处输入区交替停留，每处约 4 秒。离开窗口会停止。",
                                "Existing QQ windows only. Do not type. Optionally alternate between two fields for about 4 s each. Leaving the window stops observation."));
            var clock = Stopwatch.StartNew();
            var binding = new FocusPolicy(true);
            var policy = new PairPolicy();
            var profiles = new Dictionary<string,int>();
            var gaps = new Dictionary<string,int>();
            string status = null;
            int rounds = 0, interruptions = 0, best = 0, code = 0;
            while (binding.Remaining(clock.ElapsedMilliseconds) > 0) {
                Report report = null;
                var worker = new Thread(delegate() {
                    try { report = Observer.Read(Product.QQ, binding, clock); }
                    catch (Exception) { /* Do not print provider diagnostics. */ }
                }) { IsBackground = true };
                worker.SetApartmentState(ApartmentState.MTA);
                bool wasBound = binding.Bound;
                long roundStarted = clock.ElapsedMilliseconds;
                if (binding.ReadBudget(roundStarted, roundStarted) <= 0) break;
                worker.Start();
                bool completed = worker.Join(binding.ReadBudget(clock.ElapsedMilliseconds, roundStarted));
                // A verified target may have been bound just before the first
                // deadline. Never renew the original eight-second read limit.
                if (!completed && !wasBound && binding.Bound)
                    completed = worker.Join(binding.ReadBudget(clock.ElapsedMilliseconds, roundStarted));
                if (!completed || report == null) {
                    Count(gaps, L("读取超时或中止，未完成样本已丢弃", "timeout or interruption, pending sample discarded"));
                    if (completed || binding.Remaining(clock.ElapsedMilliseconds) > 0) code = 1;
                    break;
                }
                string line = Status(report);
                if (line != status) { Console.WriteLine(line); status = line; }
                if (report.Before == FrontState.Target) {
                    rounds++;
                    var sample = report.Pair;
                    var gap = report.Gap;
                    if (report.After != FrontState.Target || binding.Remaining(clock.ElapsedMilliseconds) == 0) {
                        sample = null;
                        gap = PairGap.Foreground;
                    }
                    int previous = policy.Steps;
                    PairState state = policy.Observe(sample);
                    if (previous > 0 && policy.Steps == 0) interruptions++;
                    if (state == PairState.Unknown || state == PairState.Conflict) {
                        string reason = state == PairState.Conflict ? L("焦点冲突", "conflicting focus") : Gap(gap);
                        if (sample != null && state == PairState.Unknown && sample.OtherFocused == 0 &&
                            sample.Edit != null && sample.Edit.Focused == true && sample.Group == null &&
                            (sample.PasswordEdit == null || sample.PasswordEdit.Focused == false)) {
                            reason += " · " + Profile(sample, PairState.Edit);
                        }
                        Count(gaps, reason);
                    } else {
                        Count(profiles, Profile(sample, state));
                    }
                    best = Math.Max(best, policy.Steps);
                    if (policy.Repeated || gap == PairGap.Foreground || gap == PairGap.Window) break;
                } else if (wasBound) {
                    Count(gaps, Gap(PairGap.Foreground));
                    break;
                }
                Thread.Sleep(Math.Min(600, binding.Remaining(clock.ElapsedMilliseconds)));
            }
            if (rounds == 0) Console.WriteLine(L("没有可用的 QQ 前台样本。", "No foreground QQ samples."));
            if (profiles.Count != 0) Console.WriteLine(L("稳定复读的属性组合（1 是，0 否，? 未知或不适用）",
                "Consistent snapshot profiles (1 yes, 0 no, ? unknown or not applicable)"));
            foreach (var item in profiles) Console.WriteLine("  {0} × {1}", item.Value, item.Key);
            foreach (var item in gaps) Console.WriteLine("  {0} × {1}", item.Value, item.Key);
            Console.WriteLine(L("前台检查 {0} 轮，稳定序列重置 {1} 次，最长连续交替 {2}/4。",
                "Foreground rounds {0}, sequence resets {1}, longest uninterrupted alternation {2}/4."),
                rounds, interruptions, best);
            Console.WriteLine(policy.Repeated ?
                L("观察到两种焦点状态重复交替。", "Two recurring focus states observed.") :
                L("没有确认完整的四段交替。", "Four alternating visits not confirmed."));
            Console.WriteLine(L("仅用于观察。组控件不能确认为密码框，所有结果均不授权填写。",
                                "Observation only. A group does not establish a password field. No fill authorization."));
            return code;
        }
    }
}
