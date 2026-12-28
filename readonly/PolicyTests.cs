using System;
using System.Collections.Generic;

namespace FieldObserver
{
    // Only synthetic data and policy classes. No process inspection or automation APIs.
    internal static class PolicyTests
    {
        private static int assertions;
        private static void Check(bool ok)
        {
            if (!ok) {
                Console.Error.WriteLine("FAIL synthetic assertion {0}", assertions + 1);
                Environment.Exit(1);
            }
            assertions++;
        }

        private static WindowKey Window(int root, int process = 4, long birth = 100, uint thread = 7)
        {
            return new WindowKey { Root = new IntPtr(root), Pid = process, Started = birth, Thread = thread };
        }

        private static FocusKey Node(int runtime, int kind)
        {
            return new FocusKey {
                Pid = 4, Started = 100, Runtime = new[] { 1, runtime }, Kind = kind,
                Password = false, Focused = true, Legacy = false, Hidden = false, Focusable = true,
                LegacySupported = true, Enabled = true, ValueOffered = false
            };
        }

        private static FocusFrame Frame(int runtime, bool focusedParent = false)
        {
            var root = Node(90, 50032);
            root.IsRoot = true;
            root.Focused = false;
            var parent = Node(89, 50026);
            parent.Focused = focusedParent;
            var edit = Node(runtime, 50004);
            edit.Password = edit.Legacy = true;
            var frame = new FocusFrame(4) { Path = new List<FocusKey> { parent, root } };
            frame.Nodes.Add(edit);
            if (focusedParent) frame.Nodes.Add(parent);
            return frame;
        }

        private static FocusShape Evaluate(FocusFrame frame)
        {
            return FocusShape.Evaluate(frame, frame, frame);
        }

        private static Counts Hit(int runtime)
        {
            var frame = Frame(runtime);
            var sample = new Counts { HasChildren = true, Focus = FocusEvidence.Password,
                                      Key = frame.Nodes[0], Shape = Evaluate(frame) };
            sample.Add(false, true, true, true, true, true, false, true, true);
            return sample;
        }

        private static void Reject(FocusShape shape)
        {
            var policy = new FocusPolicy();
            var target = policy.Match(Window(1), 100, true);
            for (int i = 0; i < 2; i++) {
                var sample = Hit(1);
                sample.Shape = shape;
                var result = policy.Finish(target, target, sample, 200 + i);
                Check(!policy.Confirmed && (result == null || result.Focus == FocusEvidence.Unknown));
            }
        }

        private static void ShapeTests()
        {
            Check(Evaluate(new FocusFrame(4)).Kind == ShapeKind.None);
            Check(Evaluate(Frame(1)).Kind == ShapeKind.SingleEdit);
            var f = Frame(1, true);
            var shape = Evaluate(f);
            Check(shape.Kind == ShapeKind.AncestorEdit && shape.Stable && shape.Total == 2 &&
                shape.Edits == 1 && shape.Password == 1 && shape.Unmarked == 1 && shape.Unknown == 0 &&
                shape.Roles[(int)NodeRole.Group] == 1);
            Reject(shape);
            var order = Frame(1, true);
            order.Nodes.Reverse();
            Check(FocusShape.Evaluate(f, order, f).Kind == ShapeKind.AncestorEdit);
            var other = Frame(1, true);
            other.Nodes[1].Runtime[1]++;
            Check(FocusShape.Evaluate(f, other, f).Kind == ShapeKind.Changed);
            other = Frame(1, true);
            other.Path.Insert(0, Node(24, 50033));
            Check(FocusShape.Evaluate(f, f, other).Kind == ShapeKind.Changed);
            other = Frame(1, true);
            other.Nodes[0].Password = false;
            Check(FocusShape.Evaluate(f, other, f).Kind == ShapeKind.Changed);
            other = Frame(1, true);
            other.Nodes[1] = Node(87, 50026);
            Check(Evaluate(other).Kind == ShapeKind.Conflict);
            other.Nodes[1] = Node(87, 50004);
            Check(Evaluate(other).Kind == ShapeKind.Conflict);
            other.Nodes[1] = Node(87, 50030);
            Check(Evaluate(other).Kind == ShapeKind.Conflict);
            other.Nodes[1].Pid++;
            Check(Evaluate(other).Kind == ShapeKind.Unknown);
            f = Frame(1, true);
            f.Nodes[1].Kind = 50000;
            Check(Evaluate(f).Kind == ShapeKind.Conflict);
            f.Nodes[1].Kind = 50030;
            f.Nodes[1].Password = f.Nodes[1].Legacy = null;
            Check(Evaluate(f).Unknown == 1 && Evaluate(f).Unmarked == 0);
            f = Frame(1, true);
            f.Nodes[1].Legacy = true;
            Check(Evaluate(f).Kind == ShapeKind.Conflict && Evaluate(f).Legacy == 1);
            f = Frame(1);
            f.Nodes.Add(f.Nodes[0]);
            Check(Evaluate(f).Kind == ShapeKind.Unknown);
            f = Frame(1);
            f.Nodes[0].Runtime = null;
            Check(Evaluate(f).Kind == ShapeKind.Unknown && !Evaluate(f).Stable);
            Reject(null);
            Reject(Evaluate(Frame(2)));
            foreach (var change in new Action<FocusFrame>[] {
                x => x.Path = null, x => x.Path[0].Hidden = true, x => x.Path[0].Hidden = null,
                x => x.Path[0].Pid++, x => x.Path[0].Started++, x => x.Path[0].Kind = null,
                x => x.Path[1].IsRoot = false, x => x.Path.Insert(0, x.Path[0]),
                x => x.Nodes[0].Hidden = true, x => x.Nodes[0].Hidden = null,
                x => x.Nodes[0].Legacy = null, x => x.Nodes[0].Password = null,
                x => x.Nodes[0].Pid++, x => x.Nodes[0].Enabled = null,
                x => { for (int i = 0; i < FocusFrame.MaxParents; i++) x.Path.Insert(0, Node(100+i, 50033)); }
            }) {
                var missing = Frame(1);
                change(missing);
                Check(Evaluate(missing).Kind == ShapeKind.Unknown);
                Reject(Evaluate(missing));
            }
            var host = new FocusFrame(4);
            var doc = Node(4, 50030);
            doc.LegacySupported = false;
            doc.ValueOffered = true;
            doc.ReadOnly = false;
            host.Nodes.Add(doc);
            shape = Evaluate(host);
            Check(shape.Kind == ShapeKind.HostOnly && shape.Roles[(int)NodeRole.Document] == 1 &&
                shape.Unmarked == 1 && shape.LegacyUnavailable == 1 && shape.LegacyUnknown == 0 &&
                shape.HostValue == 1 && shape.HostWritable == 1);
            doc.LegacySupported = true;
            doc.Legacy = null;
            doc.ReadOnly = null;
            shape = Evaluate(host);
            Check(shape.Unknown == 1 && shape.Unmarked == 0 && shape.LegacyUnknown == 1 &&
                shape.LegacyUnavailable == 0 && shape.HostCapabilityUnknown == 1 && shape.HostWritable == 0);
            doc.Legacy = true;
            doc.Password = null;
            Check(Evaluate(host).Legacy == 1 && Evaluate(host).Password == 0);
            doc.Password = true;
            Check(Evaluate(host).Kind == ShapeKind.HostOnly && Evaluate(host).Password == 1);
            Reject(Evaluate(host));
            for (int i = 0; i < FocusFrame.MaxNodes; i++) host.Nodes.Add(Node(100+i, 50025));
            Check(Evaluate(host).Kind == ShapeKind.Unknown);
            var policy = new FocusPolicy();
            var target = policy.Match(Window(1), 100, true);
            policy.Finish(target, target, Hit(1), 200);
            f = Frame(1);
            f.Path[0].Runtime[1]--;
            var sample = Hit(1);
            sample.Shape = Evaluate(f);
            Check(policy.Finish(target, target, sample, 300) != null && !policy.Confirmed);
            Check(policy.Finish(target, target, sample, 400) != null && policy.Confirmed);
        }

        private static GroupFrame Group()
        {
            var host = Node(30, 50026);
            var root = Node(31, 50032);
            root.IsRoot = true;
            root.Hidden = null; // Native root visibility checked separately.
            return new GroupFrame(host, new List<FocusKey> { root }) { Complete = true };
        }

        private static GroupEvidence GroupResult(GroupFrame g) { return GroupEvidence.Evaluate(g, g, g); }

        private static GroupFrame Unclear(bool any)
        {
            var f = Group();
            var ancestor = Child(77, 50033);
            ancestor.Hidden = null;
            f.Path.Insert(0, ancestor);
            f.Step = GroupStep.Ancestry;
            f.Reject(f.CheckPath());
            f.HasChild = any;
            return f;
        }

        private static void GroupFailureTests()
        {
            foreach (bool any in new [] { true, false }) {
                var a = Unclear(any);
                var b = Unclear(any);
                var result = GroupEvidence.Evaluate(a, b, a);
                Check(result.Kind == GroupKind.Incomplete && result.Step == GroupStep.Ancestry &&
                      result.Issue == GroupIssue.UnknownVisibility && result.Failed == 3 &&
                      result.HasChild == any && result.Total == 0 && !result.Mixed);
                Check(!GroupEvidence.Evaluate(a, Unclear(!any), a).HasChild.HasValue);
                b.Path[0].Runtime[1]++;
                Check(!GroupEvidence.Evaluate(a, b, a).HasChild.HasValue);
                b = Unclear(any);
                b.Path[1].Pid++;
                Check(!GroupEvidence.Evaluate(a, b, a).HasChild.HasValue);
                b.Reject(GroupIssue.DifferentProcess);
                result = GroupEvidence.Evaluate(a, b, Group());
                Check(result.Mixed && result.Failed == 2 && !result.HasChild.HasValue);
                b = Unclear(any);
                b.Path[1].IsRoot = false;
                b.Path[1].Kind = 50033;
                Check(!GroupResult(b).HasChild.HasValue && b.CheckPath() == GroupIssue.WrongWindow);
                b = Unclear(any);
                b.Path[0].Hidden = true;
                Check(!GroupResult(b).HasChild.HasValue && b.CheckPath() == GroupIssue.Hidden);
            }
            foreach (GroupIssue failure in Enum.GetValues(typeof(GroupIssue))) {
                if (failure == GroupIssue.None) continue;
                var f = Group();
                f.Step = GroupStep.Descendants;
                f.Reject(failure);
                var result = GroupResult(f);
                Check(result.Issue == failure && result.Kind == GroupKind.Incomplete && !result.HasChild.HasValue &&
                      result.Failed == 3 && result.Total == 0 && !result.Mixed);
            }
        }

        private static GroupFrame LocalInput()
        {
            var f = Unclear(true);
            var sample = new GroupFrame(f.Host, f.Path) { Complete = true };
            var edit = Child(42);
            edit.Password = true;
            if (!sample.Add(sample.Host, edit, 1)) throw new InvalidOperationException();
            return sample;
        }

        private static void LocalTests()
        {
            var a = LocalInput();
            var b = LocalInput();
            var c = LocalInput();
            var local = LocalGroup.Evaluate(a, b, c, b.Children[0]);
            Check(local.Valid && local.Edits == 1 && local.Direct == 1 && local.EditDepth == 1 &&
                  local.Eligible == 1 && local.Password == 1 && local.Total == 1 && local.Skipped == 0);
            Check(LocalGroup.Evaluate(a, b, c, Child(44)).EditDepth == 0);
            Check(GroupResult(a).Kind == GroupKind.Incomplete && GroupResult(a).Total == 0);
            foreach (var change in new Action<GroupFrame>[] {
                x => x.Complete = false, x => x.Host.Hidden = true, x => x.Host.Focused = false,
                x => x.Path[0].Hidden = false, x => x.Path[0].Pid++, x => x.Path[1].IsRoot = false,
                x => x.Children[0].Pid++, x => x.Children[0].Hidden = null, x => x.Children[0].Enabled = null,
                x => x.Children[0].Kind = 50000, x => x.Children[0].Password = false,
                x => x.Children[0].Legacy = true, x => x.Children[0].Runtime[1]++
            }) {
                var altered = LocalInput();
                change(altered);
                var invalid = LocalGroup.Evaluate(a, altered, c, null);
                Check(!invalid.Valid && invalid.Total == 0 && invalid.Password == 0);
            }
            foreach (var skip in new Action<FocusKey>[] {
                x => x.Hidden = true, x => x.Hidden = null,
                x => x.Enabled = false, x => x.Enabled = null
            }) {
                var inactive = LocalInput();
                skip(inactive.Children[0]);
                local = LocalGroup.Evaluate(inactive, inactive, inactive, inactive.Children[0]);
                Check(local.Valid && local.Eligible == 0 && local.Skipped == 1 &&
                    local.EditDepth == 0 && local.Edits == 0 && local.Password == 0);
            }
            var tooMany = LocalInput();
            for (int i = 0; i < LocalGroup.MaxNodes; i++) tooMany.Add(tooMany.Host, Child(100+i), 1);
            Check(!LocalGroup.Evaluate(tooMany, tooMany, tooMany, null).Valid);
            var deep = LocalInput();
            Check(deep.Add(deep.Children[0], Child(43, 50020), 2));
            local = LocalGroup.Evaluate(deep, deep, deep, null);
            Check(local.Valid && local.Total == 2 && local.Direct == 1 && local.Roles[(int)LocalRole.Text] == 1);
            Check(deep.Add(deep.Children[1], Child(44), 3));
            Check(!LocalGroup.Evaluate(deep, deep, deep, null).Valid);
        }

        private static FocusKey Child(int id, int type = 50004)
        {
            var c = Node(id, type);
            c.Focused = false;
            return c;
        }

        private static void GroupTests()
        {
            var g = Group();
            Check(GroupResult(g).Kind == GroupKind.Empty);
            g.Complete = false;
            Check(GroupResult(g).Kind == GroupKind.Incomplete);
            g = Group();
            g.Path.Insert(0, Child(7, 50033));
            g.Path[0].Hidden = null;
            Check(GroupResult(g).Kind == GroupKind.Incomplete);
            g.Path[0].Hidden = false;
            g.Path[0].Pid++;
            Check(GroupResult(g).Kind == GroupKind.Incomplete);
            g = Group();
            var c = Child(32);
            Check(!g.Add(Child(3), c, 1));
            c.Pid++;
            Check(!g.Add(g.Host, c, 1));
            c.Pid--;
            Check(g.Add(g.Host, c, 1) && !g.Add(g.Host, c, 1));
            Check(GroupResult(g).Kind == GroupKind.Unmarked);
            c.Legacy = true;
            Check(GroupResult(g).Kind == GroupKind.LegacyOnly && GroupResult(g).LegacySet == 1);
            c.Password = true;
            var result = GroupResult(g);
            Check(result.Kind == GroupKind.ProtectedEdit && result.Candidates == 1 &&
                result.Password == 1 && result.Legacy == 0 && result.Unfocused == 1 && result.Focused == 0);
            c.Kind = 50000;
            Check(GroupResult(g).Kind == GroupKind.NonEdit && GroupResult(g).NonEdits == 1);
            c.Kind = 50004;
            c.Hidden = true;
            Check(GroupResult(g).Kind == GroupKind.NoCandidate && GroupResult(g).Hidden == 1);
            Check(!g.Add(c, Child(33), 2));
            c.Hidden = null;
            Check(GroupResult(g).Kind == GroupKind.Unknown && GroupResult(g).VisibilityUnknown == 1);
            Check(!g.Add(c, Child(33), 2));
            c.Hidden = false;
            c.Legacy = null;
            Check(GroupResult(g).Kind == GroupKind.Unknown && GroupResult(g).LegacyUnknown == 1);
            c.Legacy = false;
            Check(GroupResult(g).LegacyClear == 1);
            c.LegacySupported = false;
            Check(GroupResult(g).LegacyUnavailable == 1 && GroupResult(g).LegacyClear == 0);
            c.Focused = null;
            Check(GroupResult(g).Kind == GroupKind.Unknown && GroupResult(g).FocusUnknown == 1);
            c.Focused = true;
            Check(GroupResult(g).Kind == GroupKind.Unknown && GroupResult(g).Focused == 1);
            c.Focused = false;
            Check(g.Add(g.Host, Child(33), 1) && GroupResult(g).Kind == GroupKind.Multiple);
            Check(GroupEvidence.Evaluate(g, Group(), g).Kind == GroupKind.Changed);
            var a = Group();
            var b = Group();
            foreach (var snapshot in new [] { a, b }) {
                var parent = Child(1, 50026);
                Check(snapshot.Add(snapshot.Host, parent, 1));
                Check(snapshot.Add(snapshot == a ? parent : snapshot.Host, Child(2), snapshot == a ? 2 : 1));
            }
            Check(GroupEvidence.Evaluate(a, b, a).Kind == GroupKind.Changed);
            var chain = Group();
            var current = chain.Host;
            for (int depth = 1; depth <= GroupFrame.MaxDepth; depth++) {
                var next = Child(100 + depth, 50026);
                Check(chain.Add(current, next, depth));
                current = next;
            }
            Check(!chain.Add(current, Child(500), GroupFrame.MaxDepth + 1));
            var gate = new FocusPolicy();
            var target = gate.Match(Window(1), 100, true);
            gate.Finish(target, target, Hit(1), 200);
            Check(gate.Finish(target, target, Hit(1), 300, false).Focus == FocusEvidence.Password && !gate.Confirmed);
            Check(gate.Finish(target, target, Hit(1), 400) != null && !gate.Confirmed);
            Check(gate.Finish(target, target, Hit(1), 500) != null && gate.Confirmed);
        }

        private static void FocusTests()
        {
            var target = FrontState.Target;
            var pair = new FocusPolicy(true);
            Check(pair.Remaining(0) == 25000 && pair.Remaining(25000) == 0);
            Check(pair.ReadBudget(0, 0) == 8000 && pair.ReadBudget(8000, 0) == 0);
            Check(pair.ReadBudget(24999, 24950) == 1 && pair.ReadBudget(25000, 24950) == 0);
            Check(pair.Match(Window(1), 25000, true) == FrontState.Unavailable && !pair.Bound);
            Check(pair.Match(Window(1), 24999, true) == target && pair.Remaining(24999) == 35000);
            Check(pair.ReadBudget(25000, 24950) == 7950 && pair.ReadBudget(32950, 24950) == 0);
            Check(pair.ReadBudget(59998, 59900) == 1 && pair.ReadBudget(59999, 59900) == 0);
            var early = new FocusPolicy(true);
            Check(early.Match(Window(1), 1, true) == target && early.ReadBudget(35000, 34900) == 1 &&
                  early.ReadBudget(35001, 34900) == 0);
            Check(pair.Match(Window(1), 59998, false) == target && pair.Remaining(59999) == 0);
            Check(pair.Match(Window(2), 26000, false) == FrontState.OtherTrusted);
            var policy = new FocusPolicy();
            var late = new FocusPolicy();
            Check(late.Match(Window(1), 29999, true) == target && late.Remaining(30000) == 14999);
            Check(!policy.Bound && policy.Remaining(29999) == 1);
            Check(policy.Match(Window(1), 30000, true) == FrontState.Unavailable && !policy.Bound);
            Check(policy.Match(Window(0), 0, true) == FrontState.Unavailable && !policy.Bound);
            Check(policy.Match(Window(1), 12000, true) == target && policy.Bound);
            Check(policy.Remaining(12000) == 15000 && policy.Remaining(27000) == 0);
            Check(policy.Match(Window(1), 12001, false) == target);
            Check(policy.Match(Window(2), 12002, false) == FrontState.OtherTrusted);
            Check(policy.Match(Window(1, 5), 12002, false) == FrontState.OtherTrusted);
            Check(policy.Match(Window(1, 4, 101), 12002, false) == FrontState.OtherTrusted);
            Check(policy.Match(Window(1, 4, 100, 8), 12002, false) == FrontState.OtherTrusted);
            foreach (var state in new[] { FrontState.None, FrontState.Outside, FrontState.Unavailable,
                                          FrontState.Switching, FrontState.OtherTrusted }) {
                Check(policy.Finish(target, state, Hit(1), 12005) == null && !policy.Confirmed);
                Check(policy.Finish(state, target, Hit(1), 12005) == null && !policy.Confirmed);
            }
            Check(FocusPolicy.Classify(false, true, false, false, false, null, null) == FocusEvidence.Document);
            Check(FocusPolicy.Classify(false, false, false, false, false, true, null) == FocusEvidence.NonField);
            Check(FocusPolicy.Classify(true, false, false, false, false, true, true) == FocusEvidence.UnmarkedEdit);
            Check(FocusPolicy.Classify(true, false, false, false, true, true, true) == FocusEvidence.LegacyOnly);
            Check(FocusPolicy.Classify(false, false, false, true, true, true, true) == FocusEvidence.MarkedNonEdit);
            Check(FocusPolicy.Classify(true, false, false, true, null, true, true) == FocusEvidence.Unknown);
            Check(FocusPolicy.Classify(true, false, false, true, true, true, true) == FocusEvidence.Password);
            Check(FocusPolicy.Classify(true, false, true, true, true, true, true) == FocusEvidence.Unknown);
            Check(FocusPolicy.Compare(0, 0, 0, false, FocusEvidence.Unknown) == FocusEvidence.Absent);
            Check(FocusPolicy.Compare(1, 1, 0, false, FocusEvidence.Password) == FocusEvidence.Changed);
            Check(FocusPolicy.Compare(1, 1, 1, false, FocusEvidence.Password) == FocusEvidence.Changed);
            Check(FocusPolicy.Compare(2, 1, 1, true, FocusEvidence.Password) == FocusEvidence.Ambiguous);
            Check(FocusPolicy.Compare(1, 1, 1, true, FocusEvidence.NonField) == FocusEvidence.NonField);
            var absent = new Counts { Focus = FocusEvidence.Absent };
            absent.Add(false, false, true, null, true, true, false);
            Check(policy.Finish(target, target, absent, 12500).Focus == FocusEvidence.Unknown);
            var a = Hit(7);
            Check(policy.Finish(target, target, a, 13000) != null && !policy.Confirmed);
            Check(policy.Finish(target, target, Hit(8), 14000) != null && !policy.Confirmed);
            var switched = Hit(8);
            switched.Key.Password = false;
            Check(!switched.Key.Same(Hit(8).Key));
            switched.Focus = FocusPolicy.Compare(1, 1, 1, switched.Key.Same(Hit(8).Key), FocusEvidence.Password);
            Check(policy.Finish(target, target, switched, 15000) == null && !policy.Confirmed);
            var replaced = Hit(8);
            replaced.Key.Started++;
            Check(!replaced.Key.Same(Hit(8).Key));
            var missing = Hit(8);
            missing.Key.Runtime = null;
            Check(policy.Finish(target, target, missing, 16000).Focus == FocusEvidence.Unknown && !policy.Confirmed);
            var partial = Hit(8);
            partial.Key.Legacy = null;
            Check(policy.Finish(target, target, partial, 16001).Focus == FocusEvidence.Unknown && !policy.Confirmed);
            Check(policy.Finish(target, target, Hit(8), 17000) != null && !policy.Confirmed);
            Check(policy.Finish(target, FrontState.Outside, Hit(8), 18000) == null && !policy.Confirmed);
            Check(policy.Finish(target, target, Hit(8), 19000) != null && !policy.Confirmed);
            Check(policy.Finish(target, target, Hit(8), 20000) != null && policy.Confirmed);
            Check(policy.Finish(target, target, Hit(8), 27000) == null && !policy.Confirmed);
        }

        public static void Main()
        {
            const string steam = @"C:\Fixture\steam.exe";
            const string helper = @"C:\Fixture\bin\cef\cef.win7x64\steamwebhelper.exe";
            const string current = @"C:\Fixture\bin\cef\cef.win64\steamwebhelper.exe";
            const string other = @"C:\Fixture\bin\cef\other\steamwebhelper.exe";
            const string file = "steamwebhelper.exe", version = "11.34.72.15";
            const string component = "Steam Client WebHelper";
            Check(Policy.Accept(Product.QQ, @"C:\Fixture\QQ.exe", Policy.Tencent, "QQ", "", null));
            Check(!Policy.Accept(Product.QQ, @"C:\Fixture\QQ.exe", "Unknown", "QQ", "", null));
            Check(!Policy.Accept(Product.QQ, @"C:\Fixture\QQ.exe", Policy.Tencent, "Other", "", null));
            Check(!Policy.Accept(Product.QQ, @"C:\Fixture\QQ.exe", Policy.Tencent, "QQ", "other.exe", null));
            Check(Policy.Accept(Product.WeChat, @"C:\Fixture\Weixin.exe", Policy.Tencent, "微信", "", null));
            Check(!Policy.Accept(Product.WeChat, @"C:\Fixture\QQ.exe", Policy.Tencent, "微信", "", null));
            Check(Policy.Accept(Product.Steam, steam, Policy.Valve, "Steam", "steam.exe", null));
            Check(Policy.Accept(Product.Steam, helper, Policy.Valve, component, file, steam, version, version));
            Check(!Policy.Accept(Product.Steam, helper, Policy.Valve, component, file, null, version, version));
            Check(!Policy.Accept(Product.Steam, helper, Policy.Valve, component, file, @"C:\Other\steam.exe", version, version));
            Check(!Policy.Accept(Product.Steam, helper, Policy.Valve, component, file, @"C:\Fixture\Other.exe", version, version));
            Check(Policy.Accept(Product.Steam, current, Policy.Valve, component, file, steam, version, version));
            Check(!Policy.Accept(Product.Steam, current, Policy.Valve, component, file, steam, "11.23.65.88", version));
            Check(!Policy.Accept(Product.Steam, current, Policy.Valve, component, file, steam, null, null));
            Check(!Policy.Accept(Product.Steam, current, Policy.Valve, component, file, steam, "0.0.0.0", "0.0.0.0"));
            Check(!Policy.Accept(Product.Steam, current, "Unknown", component, file, steam, version, version));
            Check(!Policy.Accept(Product.Steam, current, Policy.Valve, "Steam", file, steam, version, version));
            Check(!Policy.Accept(Product.Steam, current, Policy.Valve, component, "other.exe", steam, version, version));
            Check(!Policy.Accept(Product.Steam, other, Policy.Valve, component, file, steam, version, version));

            var a = new Counts();
            a.Add(true, true, true, false, true, true, false);
            Check(a.Result == Finding.Empty && a.Edits == 0);
            a.Add(false, false, true, true, true, true, false);
            Check(a.Result == Finding.Ordinary);
            var b = new Counts();
            b.Add(false, true, true, true, true, true, false);
            Check(b.Result == Finding.PasswordOnly && a.Result == Finding.Ordinary);
            a.Add(false, true, true, false, true, true, false);
            Check(a.Result == Finding.PossiblePair && a.Focused == 1 && a.FocusedPasswords == 0);
            a.Add(false, false, true, false, true, true, false);
            Check(a.Result == Finding.Unresolved);
            b.Add(false, false, true, false, true, true, true);
            Check(b.Result == Finding.Unresolved && b.Writable == 1);
            var c = new Counts();
            c.Add(false, null, true, false, true, true, false);
            Check(c.Result == Finding.Unresolved);
            var d = new Counts();
            d.Add(false, false, true, true, true, true, false);
            d.Add(false, true, true, true, true, true, false);
            Check(d.Result == Finding.Unresolved);
            var e = new Counts();
            e.Add(false, false, true, false, true, true, false);
            e.Add(false, true, true, true, true, true, null);
            Check(e.Result == Finding.Unresolved && e.Writable == 1);
            var f = new Counts();
            f.Add(false, true, true, false, true, true, false, true, true);
            Check(f.Fields == 1 && f.Passwords == 1 && f.LegacyProtected == 1 && f.LegacyOnly == 0);
            f.Add(false, false, true, false, true, true, false, false, true, true);
            Check(f.Fields == 2 && f.LegacyOnly == 1 && f.PeerFields == 1 && f.Result == Finding.Unresolved);
            var g = new Counts();
            g.Add(false, true, true, true, true, true, false, false, false);
            Check(g.Edits == 0 && g.Passwords == 1 && g.Result == Finding.Unresolved);
            g.Add(null, true, true, true, true, true, false);
            g.Add(true, true, true, true, true, true, false);
            Check(g.Fields == 1 && g.Hidden == 1 && g.UnknownVisibility == 1);
            g.Document(false);
            g.Document(true);
            g.Document(null);
            Check(g.Documents == 1 && g.DocumentHidden == 1 && g.DocumentUnknown == 1);
            var h = new Counts();
            h.Add(false, false, true, false, true, true, false, true, null);
            Check(h.UnknownKind == 1 && h.Ordinary == 0 && h.Result == Finding.Unresolved);
            FocusTests();
            ShapeTests();
            GroupTests();
            GroupFailureTests();
            LocalTests();
            int pairChecks = PairPolicyTests.Run();
            Console.WriteLine("PASS {0} pair comparison assertions.", pairChecks);
            int probeChecks = ProbePolicyTests.Run();
            Console.WriteLine("PASS {0} probe policy assertions.", probeChecks);
            Console.WriteLine("PASS {0} synthetic assertions. No application inspection.", assertions);
        }
    }
}
