using System;

namespace FieldObserver
{
    // Observations only. A group is never promoted to an edit, even if marked.
    internal enum PairState { Unknown, Conflict, Edit, Group, Password }

    internal sealed class PairFrame
    {
        public WindowKey Window { get; set; }
        public FocusKey Document { get; set; }
        public FocusKey Edit { get; set; }
        public FocusKey PasswordEdit { get; set; }
        public FocusKey Group { get; set; }
        public bool Stable { get; set; }
        public bool Limited { get; set; }
        public int OtherFocused { get; set; }
        public bool? RootFocused { get; set; }
        public bool? TextOffered { get; set; }
        public bool? TextEditOffered { get; set; }
        public int? LegacyRole { get; set; }

        // A caller can reuse a buffer. Never retain a mutable ID supplied by a reader.
        private static FocusKey Copy(FocusKey k)
        {
            if (k == null) return null;
            return new FocusKey {
                Pid = k.Pid, Started = k.Started, Runtime = (int[])k.Runtime.Clone(),
                Kind = k.Kind, IsRoot = k.IsRoot, Focused = k.Focused, Hidden = k.Hidden,
                Password = k.Password, Legacy = k.Legacy, LegacySupported = k.LegacySupported,
                Enabled = k.Enabled, Focusable = k.Focusable,
                ValueOffered = k.ValueOffered, ReadOnly = k.ReadOnly
            };
        }

        internal PairFrame Copy()
        {
            var result = (PairFrame)MemberwiseClone();
            result.Document = Copy(Document);
            result.Edit = Copy(Edit);
            result.PasswordEdit = Copy(PasswordEdit);
            result.Group = Copy(Group);
            return result;
        }

        private static bool SameKey(FocusKey a, FocusKey b, bool includeFocus)
        {
            if (a == null || b == null) return a == b;
            return a.SameNode(b) && a.Kind == b.Kind && a.IsRoot == b.IsRoot &&
                (!includeFocus || a.Focused == b.Focused) && a.Hidden == b.Hidden &&
                a.Password == b.Password && a.Legacy == b.Legacy && a.LegacySupported == b.LegacySupported &&
                a.Enabled == b.Enabled && a.Focusable == b.Focusable &&
                a.ValueOffered == b.ValueOffered && a.ReadOnly == b.ReadOnly;
        }

        // Common scope when the focus changes. Both standard edits, if present,
        // stay in the document. A Group is supplied only while it claims focus.
        internal bool SameForm(PairFrame other)
        {
            return other != null && Window.Equals(other.Window) && Document != null && Edit != null &&
                SameKey(Document, other.Document, true) && SameKey(Edit, other.Edit, false) &&
                SameKey(PasswordEdit, other.PasswordEdit, false);
        }

        // The reader computes Stable from independent reads, so exclude it here.
        internal bool Same(PairFrame other)
        {
            return SameForm(other) && Edit.Focused == other.Edit.Focused &&
                (PasswordEdit == null || PasswordEdit.Focused == other.PasswordEdit.Focused) &&
                SameKey(Group, other.Group, true) && RootFocused == other.RootFocused &&
                OtherFocused == other.OtherFocused && Limited == other.Limited &&
                TextOffered == other.TextOffered && TextEditOffered == other.TextEditOffered &&
                LegacyRole == other.LegacyRole;
        }
    }

    // No time, user instructions, text or coordinates enter this state machine.
    // Repeated describes only a four-state alternation of the same two identities.
    internal sealed class PairPolicy
    {
        private PairFrame edit, alternate;
        private PairState previous;
        public int Steps { get; private set; }
        public bool Stable { get; private set; }
        public bool Repeated { get { return Steps == 4 && Stable; } }

        public void Reset()
        {
            edit = alternate = null;
            previous = PairState.Unknown;
            Steps = 0;
            Stable = false;
        }

        private static bool Owned(WindowKey window, FocusKey node, NodeRole role)
        {
            return node != null && node.Complete && node.Pid == window.Pid &&
                node.Started == window.Started && node.Hidden == false && FocusShape.Role(node) == role;
        }

        public static PairState Classify(PairFrame f)
        {
            if (f == null || !f.Stable || f.Window.Root == IntPtr.Zero || f.Window.Thread == 0 ||
                f.OtherFocused < 0 || !Owned(f.Window, f.Document, NodeRole.Document) ||
                !Owned(f.Window, f.Edit, NodeRole.Edit) || f.Document.SameNode(f.Edit))
                return PairState.Unknown;
            if (f.OtherFocused != 0 || f.Document.Focused == true ||
                (f.Group != null && f.PasswordEdit != null)) return PairState.Conflict;
            // The common edit needs an explicit negative UIA password flag.
            // Unavailable capability flags remain nullable diagnostics.
            if (!f.Edit.Focused.HasValue || f.Edit.Enabled == false ||
                f.Edit.Password != false || f.Edit.Legacy == true) return PairState.Unknown;

            var second = f.PasswordEdit ?? f.Group;
            if (second == null) return f.Edit.Focused == true ? PairState.Edit : PairState.Unknown;
            bool password = f.PasswordEdit != null;
            if (!Owned(f.Window, second, password ? NodeRole.Edit : NodeRole.Group) ||
                second.SameNode(f.Edit) || second.SameNode(f.Document) ||
                !second.Focused.HasValue || second.Enabled == false ||
                (password && second.Password != true)) return PairState.Unknown;
            if (f.Edit.Focused == true && second.Focused == true) return PairState.Conflict;
            if (second.Focused == true) return password ? PairState.Password : PairState.Group;
            return password && f.Edit.Focused == true ? PairState.Edit : PairState.Unknown;
        }

        public PairState Observe(PairFrame frame)
        {
            PairState state = Classify(frame);
            if (state == PairState.Unknown || state == PairState.Conflict) {
                Reset();
                return state;
            }
            bool primary = state == PairState.Edit;
            PairFrame here = primary ? edit : alternate;
            PairFrame there = primary ? alternate : edit;
            if ((here != null && !here.Same(frame)) || (there != null && !there.SameForm(frame)) ||
                (previous != state && previous != PairState.Unknown && !Stable)) Reset();

            if (previous != state) {
                if (primary && edit == null) edit = frame.Copy();
                if (!primary && alternate == null) alternate = frame.Copy();
                previous = state;
                Stable = false;
            } else if (!Stable) {
                Stable = true;
                Steps = Math.Min(4, Steps + 1);
            }
            return state;
        }
    }
}
