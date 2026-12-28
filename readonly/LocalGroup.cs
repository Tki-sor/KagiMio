using System;

namespace FieldObserver
{
    internal enum LocalRole { Edit, Group, Document, Button, Text, Pane, Custom, Other, Unknown }

    // Limited metadata, separate from regular descendants, field counts and focus decisions.
    internal sealed class LocalGroup
    {
        public const int MaxNodes = 16, MaxDepth = 2;
        public bool Valid { get; private set; }
        public int Total, Eligible, Skipped, Edits, Password, Legacy, Unknown;
        public int LegacyUnavailable, LegacyUnknown, Unmarked, Direct, EditDepth;
        public int Hidden, VisibilityUnknown, Disabled, EnabledUnknown;
        public readonly int[] Roles = new int[Enum.GetValues(typeof(LocalRole)).Length];

        private static LocalRole Role(int? kind)
        {
            switch (kind) {
                case 50004: return LocalRole.Edit;
                case 50026: return LocalRole.Group;
                case 50030: return LocalRole.Document;
                case 50000: return LocalRole.Button;
                case 50020: return LocalRole.Text;
                case 50033: return LocalRole.Pane;
                case 50025: return LocalRole.Custom;
                case null: return LocalRole.Unknown;
                default: return LocalRole.Other;
            }
        }

        public static LocalGroup Evaluate(GroupFrame first, GroupFrame middle, GroupFrame last, FocusKey edit)
        {
            foreach (var frame in new [] { first, middle, last }) {
                if (frame == null || !frame.Complete || frame.Issue != GroupIssue.None ||
                    frame.CheckPath() != GroupIssue.UnknownVisibility ||
                    frame.Children.Count == 0 || frame.Children.Count > MaxNodes) return new LocalGroup();
            }
            if (!first.Same(middle) || !middle.Same(last)) return new LocalGroup();
            var result = new LocalGroup();
            for (int i = 0; i < middle.Children.Count; i++) {
                var node = middle.Children[i];
                int depth = middle.Depth(i);
                if (depth < 1 || depth > MaxDepth) return new LocalGroup();
                result.Total++;
                if (depth == 1) result.Direct++;
                if (node.Hidden != false || node.Enabled != true) {
                    result.Skipped++;
                    if (node.Hidden == true) result.Hidden++;
                    else if (!node.Hidden.HasValue) result.VisibilityUnknown++;
                    else if (node.Enabled == false) result.Disabled++;
                    else result.EnabledUnknown++;
                    continue;
                }
                result.Eligible++;
                LocalRole role = Role(node.Kind);
                result.Roles[(int)role]++;
                if (role == LocalRole.Edit) {
                    result.Edits++;
                    if (node.SameNode(edit) && edit.Kind == node.Kind && edit.Enabled == true && edit.Hidden == false &&
                        edit.Password == node.Password) result.EditDepth = depth;
                }
                if (node.LegacySupported == false) result.LegacyUnavailable++;
                if (!node.Legacy.HasValue) result.LegacyUnknown++;
                if (node.Password == true) result.Password++;
                else if (node.Legacy == true) result.Legacy++;
                else if (node.Password == false && node.Legacy == false) result.Unmarked++;
                else result.Unknown++;
            }
            result.Valid = true;
            return result;
        }
    }
}
