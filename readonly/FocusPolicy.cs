using System;
using System.Linq;

namespace FieldObserver
{
    internal enum FrontState { NotRead, Target, OtherTrusted, None, Outside, Unavailable, Switching }
    internal enum FocusEvidence { Unknown, Absent, Document, NonField, UnmarkedEdit, LegacyOnly,
                                  MarkedNonEdit, Password, Changed, Ambiguous }

    // These opaque keys never leave memory. A new instance, thread or owned popup
    // is not the window that was selected when the observation period began.
    internal struct WindowKey
    {
        public int Pid { get; set; }
        public long Started { get; set; }
        public uint Thread { get; set; }
        public IntPtr Root { get; set; }
    }

    // Per-run opaque UIA identity. Neither this identifier nor the PID is printed or saved.
    internal sealed class FocusKey
    {
        public int Pid { get; set; }
        public long Started { get; set; }
        public int[] Runtime { get; set; }
        public int? Kind { get; set; }
        public bool? Focused { get; set; }
        public bool? Password { get; set; }
        public bool? Legacy { get; set; }
        public bool? Hidden { get; set; }
        public bool? Focusable { get; set; }
        public bool? Enabled { get; set; }
        public bool? LegacySupported { get; set; }
        public bool? ValueOffered { get; set; }
        public bool? ReadOnly { get; set; }
        public bool IsRoot { get; set; }

        public bool Complete {
            get { return Pid > 0 && Started > 0 && Runtime != null && Runtime.Length > 0 && Runtime.Length <= 256; }
        }

        public bool SameNode(FocusKey other)
        {
            return other != null && Complete && other.Complete &&
                Pid == other.Pid && Started == other.Started && Runtime.SequenceEqual(other.Runtime);
        }

        public bool Same(FocusKey other)
        {
            return SameNode(other) && IsRoot == other.IsRoot && LegacySupported == other.LegacySupported &&
                ValueOffered == other.ValueOffered && ReadOnly == other.ReadOnly &&
                Kind == other.Kind && Focused == true && other.Focused == true &&
                Password == other.Password && Legacy == other.Legacy && Hidden == other.Hidden &&
                Focusable == other.Focusable && Enabled == other.Enabled;
        }
    }

    internal sealed class FocusPolicy
    {
        private WindowKey? target;
        private long started;
        private volatile bool published;
        private FocusShape previous;
        internal bool PairMode { get; private set; }
        internal FocusPolicy(bool pair = false) { PairMode = pair; }
        public bool Bound { get { return published; } }
        public bool Confirmed { get; private set; }
        public int Remaining(long now)
        {
            long stop = PairMode ? (Bound ? Math.Min(60000, started + 35000) : 25000) :
                                   (Bound ? Math.Min(45000, started + 15000) : 30000);
            return (int)Math.Max(0, stop - now);
        }

        internal int ReadBudget(long now, long roundStarted)
        {
            long left = 8000 - Math.Max(0, now - roundStarted);
            return (int)Math.Max(0, Math.Min(Remaining(now), left));
        }

        public FrontState Match(WindowKey key, long now, bool before)
        {
            if (key.Root == IntPtr.Zero || key.Pid <= 0 || key.Thread == 0 || key.Started <= 0 || Remaining(now) <= 0)
                return FrontState.Unavailable;
            // Publish the window and start time together before the waiting
            // thread is allowed to use the separate observation deadline.
            if (!Bound && before) { target = key; started = now; published = true; }
            return Bound && target.Value.Equals(key) ? FrontState.Target : FrontState.OtherTrusted;
        }

        // No field names or values are needed to distinguish a document or host
        // carrying focus from an edit. A Legacy-only bit is diagnostic, never sufficient.
        public static FocusEvidence Classify(bool? edit, bool document, bool? hidden, bool? password,
                                             bool? legacy, bool? enabled, bool? focusable)
        {
            if (hidden != false || !edit.HasValue) return FocusEvidence.Unknown;
            if (document) return FocusEvidence.Document;
            if (password != true && legacy == true) return FocusEvidence.LegacyOnly;
            if (edit == false) return password == true ? FocusEvidence.MarkedNonEdit : FocusEvidence.NonField;
            if (enabled != true || focusable != true || !password.HasValue || !legacy.HasValue)
                return FocusEvidence.Unknown;
            return password.Value ? FocusEvidence.Password : FocusEvidence.UnmarkedEdit;
        }

        public static FocusEvidence Compare(int first, int middle, int last, bool same, FocusEvidence kind)
        {
            if (first > 1 || middle > 1 || last > 1) return FocusEvidence.Ambiguous;
            if (first != middle || last != middle) return FocusEvidence.Changed;
            if (middle == 0) return FocusEvidence.Absent;
            return same ? kind : FocusEvidence.Changed;
        }

        public Counts Finish(FrontState before, FrontState after, Counts sample, long now, bool canFinish = true)
        {
            Confirmed = false;
            if (!Bound || before != FrontState.Target || after != FrontState.Target || sample == null ||
                Remaining(now) == 0 || sample.Focus == FocusEvidence.Changed ||
                (sample.Shape != null && sample.Shape.Kind == ShapeKind.Changed)) {
                previous = null;
                return null;
            }
            var key = sample.Key;
            if (sample.Focus == FocusEvidence.Password &&
                (sample.Focused != 1 || sample.FocusedPasswords != 1 || sample.Uncertain != 0 ||
                 sample.UnknownVisibility != 0 || sample.Passwords == 0 || !sample.HasChildren ||
                 key == null || !key.Complete || key.Kind != 50004 || key.IsRoot ||
                 key.Pid != target.Value.Pid || key.Started != target.Value.Started ||
                 sample.Shape == null || !sample.Shape.Supports(key) ||
                 key.Password != true || key.Focused != true ||
                 key.Enabled != true || key.Focusable != true || key.Hidden != false || !key.Legacy.HasValue))
                sample.Focus = FocusEvidence.Unknown;
            if (sample.Focus == FocusEvidence.Absent && (sample.Uncertain > 0 || sample.UnknownVisibility > 0))
                sample.Focus = FocusEvidence.Unknown;
            Confirmed = canFinish && sample.Focus == FocusEvidence.Password && sample.Shape.SameProof(previous);
            previous = canFinish && sample.Focus == FocusEvidence.Password ? sample.Shape : null;
            return sample;
        }
    }
}
