using System;
using System.Collections.Generic;
using System.Linq;

namespace FieldObserver
{
    internal enum ShapeKind { None, SingleEdit, AncestorEdit, Conflict, HostOnly, Unknown, Changed }
    internal enum NodeRole { Root, Window, Pane, Group, Document, Custom, Button, Edit, Other, Unknown }

    // One snapshot from a bounded, already verified UIA subtree. Node order is not meaningful.
    // The path, if present, is ordered from the edit's direct parent to the exact window root.
    internal sealed class FocusFrame
    {
        internal const int MaxNodes = 16, MaxParents = 32;
        public readonly int Owner;
        public readonly List<FocusKey> Nodes = new List<FocusKey>();
        public List<FocusKey> Path { get; set; }

        public FocusFrame(int owner) { Owner = owner; }

        public bool Same(FocusFrame other)
        {
            if (other == null || other.Owner != Owner || Nodes.Count != other.Nodes.Count ||
                Nodes.Count > MaxNodes || (Path == null) != (other.Path == null)) return false;
            foreach (var node in Nodes) {
                if (!node.Complete || Nodes.Count(node.SameNode) != 1 ||
                    other.Nodes.Count(node.Same) != 1) return false;
            }
            if (Path == null) return true;
            if (Path.Count != other.Path.Count || Path.Count > MaxParents) return false;
            for (int i = 0; i < Path.Count; i++) {
                var a = Path[i];
                var b = other.Path[i];
                if (!a.SameNode(b) || a.Kind != b.Kind || a.IsRoot != b.IsRoot || a.Hidden != b.Hidden)
                    return false;
            }
            return true;
        }
    }

    // Classification only. No result in this type represents permission to fill.
    internal sealed class FocusShape
    {
        private FocusFrame evidence;
        public ShapeKind Kind { get; private set; }
        public bool Stable { get; private set; }
        public int Total, Edits, Password, Legacy, Unmarked, Unknown;
        public int HostValue, HostWritable, HostCapabilityUnknown, LegacyUnavailable, LegacyUnknown;
        public int Hidden, UnknownVisibility;
        public readonly int[] Roles = new int[Enum.GetValues(typeof(NodeRole)).Length];

        internal bool Supports(FocusKey key)
        {
            return Stable && Kind == ShapeKind.SingleEdit && evidence != null &&
                evidence.Nodes.Count == 1 && evidence.Nodes[0].Same(key);
        }

        internal bool SameProof(FocusShape previous)
        {
            return previous != null && evidence != null && evidence.Same(previous.evidence);
        }

        // Fixed ControlType IDs from UIAutomationClient.h. No localized descriptions or names.
        public static NodeRole Role(FocusKey node)
        {
            if (node.IsRoot) return NodeRole.Root;
            switch (node.Kind) {
                case 50000: return NodeRole.Button;
                case 50004: return NodeRole.Edit;
                case 50025: return NodeRole.Custom;
                case 50026: return NodeRole.Group;
                case 50030: return NodeRole.Document;
                case 50032: return NodeRole.Window;
                case 50033: return NodeRole.Pane;
                case null: return NodeRole.Unknown;
                default: return NodeRole.Other;
            }
        }

        private void Count(FocusKey key)
        {
            Total++;
            NodeRole role = Role(key);
            Roles[(int)role]++;
            if (role == NodeRole.Edit) Edits++;
            else {
                if (key.ValueOffered == true) HostValue++;
                if (key.ValueOffered == true && key.ReadOnly == false && key.Enabled == true) HostWritable++;
                if (!key.ValueOffered.HasValue || (key.ValueOffered == true &&
                    (!key.ReadOnly.HasValue || !key.Enabled.HasValue))) HostCapabilityUnknown++;
            }
            if (key.Hidden == true) Hidden++;
            if (!key.Hidden.HasValue) UnknownVisibility++;
            if (key.LegacySupported == false) LegacyUnavailable++;
            if (!key.Legacy.HasValue) LegacyUnknown++;
            if (key.Password == true) Password++;
            else if (key.Legacy == true) Legacy++;
            else if (key.Password == false && key.Legacy == false) Unmarked++;
            else Unknown++;
        }

        public static FocusShape Evaluate(FocusFrame first, FocusFrame middle, FocusFrame last)
        {
            var shape = new FocusShape();
            if (first == null || middle == null || last == null) {
                shape.Kind = ShapeKind.Unknown;
                return shape;
            }
            foreach (var frame in new[] { first, middle, last }) {
                if (frame.Nodes.Count > FocusFrame.MaxNodes ||
                    (frame.Path != null && frame.Path.Count > FocusFrame.MaxParents) ||
                    frame.Nodes.Any(n => !n.Complete || frame.Nodes.Count(n.SameNode) != 1)) {
                    shape.Kind = ShapeKind.Unknown;
                    return shape;
                }
            }
            if (!first.Same(middle) || !middle.Same(last)) {
                shape.Kind = ShapeKind.Changed;
                return shape;
            }
            shape.Stable = true;
            shape.evidence = middle;
            foreach (var node in middle.Nodes) shape.Count(node);
            shape.Kind = shape.Classify(middle);
            return shape;
        }

        private ShapeKind Classify(FocusFrame frame)
        {
            if (Total == 0) return ShapeKind.None;
            if (Hidden > 0 || UnknownVisibility > 0 || frame.Nodes.Any(n =>
                n.Pid != frame.Owner || n.Focused != true || !n.Kind.HasValue)) return ShapeKind.Unknown;
            if (Edits == 0) return ShapeKind.HostOnly;
            if (Edits != 1) return ShapeKind.Conflict;
            var edit = frame.Nodes.First(n => Role(n) == NodeRole.Edit);
            if (edit.Focusable != true || edit.Enabled != true || !edit.Password.HasValue || !edit.Legacy.HasValue)
                return ShapeKind.Unknown;
            var path = frame.Path;
            if (path == null || path.Count == 0 || path.Count > FocusFrame.MaxParents || !path.Last().IsRoot)
                return ShapeKind.Unknown;
            for (int i = 0; i < path.Count; i++) {
                var p = path[i];
                if (p.Pid != edit.Pid || p.Started != edit.Started || p.Hidden != false || !p.Kind.HasValue ||
                    !p.Complete || p.SameNode(edit) || path.Count(p.SameNode) != 1 ||
                    p.IsRoot != (i == path.Count - 1)) return ShapeKind.Unknown;
            }
            foreach (var node in frame.Nodes) {
                if (node == edit) continue;
                if (node.Kind != 50032 && node.Kind != 50033 && node.Kind != 50026 && node.Kind != 50030)
                    return ShapeKind.Conflict;
                if (node.Password == true || node.Legacy == true) return ShapeKind.Conflict;
                if (!path.Any(p => p.SameNode(node) && p.Kind == node.Kind && p.IsRoot == node.IsRoot))
                    return ShapeKind.Conflict;
            }
            return Total == 1 ? ShapeKind.SingleEdit : ShapeKind.AncestorEdit;
        }
    }
}
