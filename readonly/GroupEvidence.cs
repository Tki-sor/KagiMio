using System;
using System.Collections.Generic;
using System.Linq;

namespace FieldObserver
{
    internal enum GroupKind { Unknown, Changed, Empty, NoCandidate, Unmarked,
                              ProtectedEdit, LegacyOnly, NonEdit, Multiple, Incomplete }
    internal enum GroupStep { Host, Ancestry, Descendants, Presence, Recheck }
    internal enum GroupIssue { None, InvalidHost, OwnerLost, MissingProcess, DifferentProcess, WrongWindow,
                               MissingParent, ParentMismatch, NestedWindow, Hidden, UnknownVisibility,
                               VisibilityConflict, UnknownType, MissingIdentity, Repeated, ParentLimit,
                               DepthLimit, NodeLimit, HostChanged, ReadError, Incomplete }

    // Ephemeral evidence only. Membership is tied to the same process instance,
    // the same group and the same parent, never inferred from a sibling's position.
    internal sealed class GroupFrame
    {
        internal const int MaxNodes = 64, MaxDepth = 8;
        public readonly FocusKey Host;
        public List<FocusKey> Path { get; set; }
        public GroupStep Step { get; set; }
        public GroupIssue Issue { get; set; }
        public bool? HasChild { get; set; }
        public readonly List<FocusKey> Children = new List<FocusKey>();
        private readonly List<FocusKey> parents = new List<FocusKey>();
        private readonly List<int> depths = new List<int>();
        public bool Complete { get; set; }

        public GroupFrame(FocusKey host, List<FocusKey> path) { Host = host; Path = path; }

        public bool Reject(GroupIssue issue)
        {
            Issue = issue;
            Complete = false;
            return false;
        }

        public GroupIssue CheckPath()
        {
            if (Host == null || !Host.Complete || Host.IsRoot || Host.Kind != 50026 ||
                Host.Focused != true || Host.Hidden != false) return GroupIssue.InvalidHost;
            if (Path == null || Path.Count == 0) return GroupIssue.MissingParent;
            if (Path.Count > FocusFrame.MaxParents) return GroupIssue.ParentLimit;
            bool missingVisibility = false;
            for (int i = 0; i < Path.Count; i++) {
                var p = Path[i];
                if (p == null || !p.Complete) return GroupIssue.MissingIdentity;
                if (p.Pid != Host.Pid || p.Started != Host.Started) return GroupIssue.DifferentProcess;
                if (p.Hidden == true) return GroupIssue.Hidden;
                if (!p.IsRoot && !p.Hidden.HasValue) missingVisibility = true;
                if (p.Kind == null) return GroupIssue.UnknownType;
                if (!p.IsRoot && p.Kind == 50032) return GroupIssue.NestedWindow;
                if (p.IsRoot != (i == Path.Count - 1)) return GroupIssue.WrongWindow;
                if (p.SameNode(Host) || Path.Count(p.SameNode) != 1) return GroupIssue.Repeated;
            }
            return missingVisibility ? GroupIssue.UnknownVisibility : GroupIssue.None;
        }

        public bool Add(FocusKey parent, FocusKey child, int depth)
        {
            GroupIssue ignored;
            return Add(parent, child, depth, out ignored);
        }

        public bool Add(FocusKey parent, FocusKey child, int depth, out GroupIssue why)
        {
            why = GroupIssue.None;
            if (depth <= 0 || depth > MaxDepth) why = GroupIssue.DepthLimit;
            else if (Children.Count >= MaxNodes) why = GroupIssue.NodeLimit;
            else if (parent == null) why = GroupIssue.MissingParent;
            else if (child == null || !child.Complete) why = GroupIssue.MissingIdentity;
            else if (child.IsRoot) why = GroupIssue.WrongWindow;
            else if (child.Pid != Host.Pid || child.Started != Host.Started) why = GroupIssue.DifferentProcess;
            else if (parent.Hidden != false && child.Hidden == false) why = GroupIssue.VisibilityConflict;
            else if (child.SameNode(Host) || Path.Any(child.SameNode) || Children.Any(child.SameNode))
                why = GroupIssue.Repeated;
            if (why != GroupIssue.None) return false;
            int at = Children.FindIndex(parent.SameNode);
            if (depth == 1 ? !parent.SameNode(Host) : at < 0 || depths[at] != depth - 1) {
                why = GroupIssue.ParentMismatch;
                return false;
            }
            Children.Add(child);
            parents.Add(parent);
            depths.Add(depth);
            return true;
        }

        public int Depth(int index) { return depths[index]; }

        public bool SamePath(GroupFrame other)
        {
            if (!Host.Same(other.Host) || Path.Count != other.Path.Count) return false;
            for (int i = 0; i < Path.Count; i++) {
                var p = Path[i];
                var q = other.Path[i];
                if (!p.SameNode(q) || p.Kind != q.Kind || p.Hidden != q.Hidden || p.IsRoot != q.IsRoot) return false;
            }
            return true;
        }

        public bool Same(GroupFrame other)
        {
            if (!SamePath(other) || Children.Count != other.Children.Count) return false;
            for (int i = 0; i < Children.Count; i++) {
                var p = Children[i];
                int at = other.Children.FindIndex(p.SameNode);
                if (at < 0 || !parents[i].SameNode(other.parents[at])) return false;
                var q = other.Children[at];
                if (p.Kind != q.Kind || p.Hidden != q.Hidden || p.Focused != q.Focused || p.Enabled != q.Enabled ||
                    p.Password != q.Password || p.LegacySupported != q.LegacySupported || p.Legacy != q.Legacy)
                    return false;
            }
            return true;
        }
    }

    // Group findings do not participate in any focus or credential decision.
    internal sealed class GroupEvidence
    {
        public GroupKind Kind { get; private set; }
        public GroupIssue Issue { get; private set; }
        public GroupStep Step { get; private set; }
        public int Failed { get; private set; }
        public bool Mixed { get; private set; }
        public bool? HasChild { get; private set; }
        public LocalGroup Local { get; set; }
        public int Total, Edits, NonEdits, Password, Legacy, UnmarkedCount, Unknown;
        public int Hidden, VisibilityUnknown, Focused, Unfocused, FocusUnknown, TypeUnknown;
        public int LegacyUnavailable, LegacyUnknown, LegacyClear, LegacySet, Candidates;
        public int OutsideEdits { get; set; }
        public int OutsidePasswords { get; set; }
        public int Siblings { get; set; }
        public int OutsideUnknown { get; set; }

        private void Count(FocusKey key)
        {
            Total++;
            if (key.Hidden == true) { Hidden++; return; }
            if (!key.Hidden.HasValue) { VisibilityUnknown++; Unknown++; return; }
            bool edit = key.Kind == 50004;
            if (edit) Edits++;
            else if (key.Kind.HasValue) NonEdits++;
            else TypeUnknown++;
            if (key.Focused == true) Focused++;
            else if (key.Focused == false) Unfocused++;
            else FocusUnknown++;
            if (key.LegacySupported == false) LegacyUnavailable++;
            else if (key.Legacy == true) LegacySet++;
            else if (key.Legacy == false) LegacyClear++;
            else LegacyUnknown++;
            if (key.Password == true) Password++;
            else if (key.Legacy == true) Legacy++;
            else if (key.Password == false && key.Legacy == false) UnmarkedCount++;
            if (!key.Password.HasValue || !key.Legacy.HasValue || !key.Kind.HasValue) Unknown++;
            if (edit || key.Password == true || key.Legacy == true) Candidates++;
        }

        public static GroupEvidence Evaluate(GroupFrame first, GroupFrame middle, GroupFrame last)
        {
            var g = new GroupEvidence();
            foreach (var frame in new[] { first, middle, last }) {
                var issue = frame == null ? GroupIssue.InvalidHost :
                    frame.Issue != GroupIssue.None ? frame.Issue : frame.CheckPath();
                if (issue == GroupIssue.None && frame.Complete) continue;
                if (issue == GroupIssue.None) issue = GroupIssue.Incomplete;
                var step = frame == null ? GroupStep.Host : frame.Step;
                if (g.Failed == 0) { g.Issue = issue; g.Step = step; }
                else if (issue != g.Issue || step != g.Step) g.Mixed = true;
                g.Failed++;
            }
            if (g.Failed > 0) {
                g.Kind = GroupKind.Incomplete;
                if (!g.Mixed && g.Failed == 3 && g.Issue == GroupIssue.UnknownVisibility &&
                    g.Step == GroupStep.Ancestry && first.HasChild.HasValue && first.HasChild == middle.HasChild &&
                    middle.HasChild == last.HasChild && first.CheckPath() == GroupIssue.UnknownVisibility &&
                    middle.CheckPath() == GroupIssue.UnknownVisibility && last.CheckPath() == GroupIssue.UnknownVisibility &&
                    first.SamePath(middle) && middle.SamePath(last)) g.HasChild = first.HasChild;
                return g;
            }
            if (!first.Same(middle) || !middle.Same(last)) {
                g.Kind = GroupKind.Changed;
                return g;
            }
            foreach (var child in middle.Children) g.Count(child);
            if (g.Total == 0) g.Kind = GroupKind.Empty;
            else if (g.Candidates > 1) g.Kind = GroupKind.Multiple;
            else if (g.Unknown > 0 || g.FocusUnknown > 0 || g.Focused > 0) g.Kind = GroupKind.Unknown;
            else if (g.Candidates == 0) g.Kind = GroupKind.NoCandidate;
            else if (g.Legacy > 0) g.Kind = GroupKind.LegacyOnly;
            else if (g.Edits == 0) g.Kind = GroupKind.NonEdit;
            else if (g.Password > 0) g.Kind = GroupKind.ProtectedEdit;
            else g.Kind = GroupKind.Unmarked;
            return g;
        }
    }
}
