using System;

namespace FieldObserver
{
    // All identities and flags are synthetic. No process, UIA or native calls.
    internal static class PairPolicyTests
    {
        private static int count;

        private static void Check(bool value)
        {
            if (!value) throw new InvalidOperationException("Pair assertion " + (count + 1));
            count++;
        }

        private static FocusKey Node(int id, int type, bool focused)
        {
            return new FocusKey {
                Pid = 8, Started = 90, Runtime = new[] { 1, id }, Kind = type,
                Focused = focused, Hidden = false, Enabled = true, Focusable = type != 50030,
                Password = false, Legacy = false, LegacySupported = true, ValueOffered = type == 50004
            };
        }

        private static PairFrame Frame(bool primary, bool password = false)
        {
            var sample = new PairFrame {
                Stable = true, Window = new WindowKey { Pid = 8, Started = 90, Root = new IntPtr(3), Thread = 2 },
                Document = Node(10, 50030, false), Edit = Node(11, 50004, primary),
                TextOffered = primary || password, LegacyRole = primary || password ? 42 : 20,
                RootFocused = primary
            };
            if (password) {
                sample.PasswordEdit = Node(12, 50004, !primary);
                sample.PasswordEdit.Password = sample.PasswordEdit.Legacy = true;
            } else if (!primary) {
                sample.Group = Node(13, 50026, true);
                sample.Group.ValueOffered = null;
                sample.Limited = true;
            }
            return sample;
        }

        private static void Twice(PairPolicy policy, bool primary, bool password = false)
        {
            policy.Observe(Frame(primary, password));
            policy.Observe(Frame(primary, password));
        }

        private static void Alternation(bool primary, bool password)
        {
            var policy = new PairPolicy();
            for (int i = 0; i < 4; i++) {
                PairState state = primary ? PairState.Edit : password ? PairState.Password : PairState.Group;
                Check(policy.Observe(Frame(primary, password)) == state && !policy.Stable &&
                    policy.Steps == i && !policy.Repeated);
                Check(policy.Observe(Frame(primary, password)) == state && policy.Stable &&
                    policy.Steps == i + 1 && policy.Repeated == (i == 3));
                // Dwell does not count as another visit.
                Check(policy.Observe(Frame(primary, password)) == state && policy.Steps == i + 1);
                primary = !primary;
            }
            policy.Reset();
            Check(!policy.Repeated && !policy.Stable && policy.Steps == 0);
        }

        private static void Interrupt(Action<PairFrame> change, PairState reason)
        {
            var policy = new PairPolicy();
            Twice(policy, true);
            Twice(policy, false);
            Twice(policy, true);
            var group = Frame(false);
            change(group);
            Check(policy.Observe(group) == reason && !policy.Stable && policy.Steps == 0 && !policy.Repeated);
            Twice(policy, false);
            Check(policy.Steps == 1 && !policy.Repeated);
        }

        private static void Revisit(Action<PairFrame> change)
        {
            var policy = new PairPolicy();
            Twice(policy, true);
            Twice(policy, false);
            Twice(policy, true);
            var other = Frame(false);
            change(other);
            Check(!other.Same(Frame(false)));
            policy.Observe(other);
            policy.Observe(other);
            Check(policy.Steps <= 1 && !policy.Repeated);
        }

        internal static int Run()
        {
            count = 0;
            Alternation(true, false);
            Alternation(false, false);
            Alternation(true, true);
            Alternation(false, true);
            Interrupt(x => x.Stable = false, PairState.Unknown);
            Interrupt(x => { var w = x.Window; w.Root = IntPtr.Zero; x.Window = w; }, PairState.Unknown);
            Interrupt(x => { var w = x.Window; w.Thread = 0; x.Window = w; }, PairState.Unknown);
            Interrupt(x => x.Document = null, PairState.Unknown);
            Interrupt(x => x.Document.Hidden = null, PairState.Unknown);
            Interrupt(x => x.Document.Runtime = new int[0], PairState.Unknown);
            Interrupt(x => x.Document.Kind = 50032, PairState.Unknown);
            Interrupt(x => x.Edit = null, PairState.Unknown);
            Interrupt(x => x.Edit.Runtime = null, PairState.Unknown);
            Interrupt(x => x.Edit.Hidden = true, PairState.Unknown);
            Interrupt(x => x.Edit.Focused = null, PairState.Unknown);
            Interrupt(x => x.Edit.Password = true, PairState.Unknown);
            Interrupt(x => x.Edit.Password = null, PairState.Unknown);
            Interrupt(x => x.Edit.Legacy = true, PairState.Unknown);
            Interrupt(x => x.Edit.Runtime = x.Document.Runtime, PairState.Unknown);
            Interrupt(x => x.Group.Runtime = new int[257], PairState.Unknown);
            Interrupt(x => x.Group.Runtime = x.Edit.Runtime, PairState.Unknown);
            Interrupt(x => x.Group.Runtime = x.Document.Runtime, PairState.Unknown);
            Interrupt(x => x.Group.Pid++, PairState.Unknown);
            Interrupt(x => x.Group.Started++, PairState.Unknown);
            Interrupt(x => x.Group.Enabled = false, PairState.Unknown);
            Interrupt(x => x.Group.Hidden = true, PairState.Unknown);
            Interrupt(x => x.Group.IsRoot = true, PairState.Unknown);
            Interrupt(x => x.Group.Kind = 50004, PairState.Unknown);
            Interrupt(x => x.Group.Focused = false, PairState.Unknown);
            Interrupt(x => x.Group.Focused = null, PairState.Unknown);
            Interrupt(x => x.OtherFocused = 1, PairState.Conflict);
            Interrupt(x => x.Edit.Focused = true, PairState.Conflict);
            Interrupt(x => x.Document.Focused = true, PairState.Conflict);
            Interrupt(x => x.PasswordEdit = Frame(false, true).PasswordEdit, PairState.Conflict);
            Revisit(x => { var w = x.Window; w.Thread++; x.Window = w; });
            Revisit(x => { var w = x.Window; w.Root = new IntPtr(4); x.Window = w; });
            Revisit(x => { var w = x.Window; w.Started++; x.Window = w;
                x.Document.Started = x.Edit.Started = x.Group.Started = w.Started; });
            Revisit(x => { var w = x.Window; w.Pid++; x.Window = w;
                x.Document.Pid = x.Edit.Pid = x.Group.Pid = w.Pid; });
            Revisit(x => x.Document.Runtime[1]++);
            Revisit(x => x.Edit.Runtime[1]++);
            Revisit(x => x.Group.Runtime[1]++);
            Revisit(x => x.Group.LegacySupported = null);
            Revisit(x => x.Group.Focusable = null);
            Revisit(x => x.Group.Password = null);
            Revisit(x => x.Group.ValueOffered = false);
            Revisit(x => x.Limited = false);
            Revisit(x => x.LegacyRole = null);
            Revisit(x => x.RootFocused = null);
            Revisit(x => x.TextOffered = null);
            Revisit(x => x.TextEditOffered = false);

            var p = new PairPolicy();
            Twice(p, true);
            p.Observe(Frame(false));
            Twice(p, true);
            Check(p.Steps == 1 && !p.Repeated);
            Twice(p, false);
            Twice(p, true);
            Twice(p, false);
            Check(p.Repeated);
            Check(p.Observe(null) == PairState.Unknown && !p.Repeated && p.Steps == 0);
            Twice(p, true, true);
            Twice(p, false, true);
            Twice(p, true, true);
            var changed = Frame(false, true);
            changed.PasswordEdit.Runtime[1]++;
            p.Observe(changed);
            p.Observe(changed);
            Check(!p.Repeated && p.Steps == 1);
            changed.PasswordEdit.Password = false;
            Check(p.Observe(changed) == PairState.Unknown && p.Steps == 0);
            changed.PasswordEdit.Password = true;
            changed.PasswordEdit.Runtime = changed.Edit.Runtime;
            Check(p.Observe(changed) == PairState.Unknown);

            // One reader buffer reused for both observations must not mask a change.
            var shared = Frame(true);
            p.Observe(shared);
            shared.Edit.Runtime[1]++;
            p.Observe(shared);
            Check(!p.Stable && p.Steps == 0);
            p.Observe(shared);
            Check(p.Stable && p.Steps == 1);

            // An ordinary group and a mock input group have identical public data.
            // No metadata-only round trip can establish the purpose of either.
            var ordinary = Frame(false);
            var mock = Frame(false);
            Check(ordinary.Same(mock) && PairPolicy.Classify(ordinary) == PairState.Group &&
                PairPolicy.Classify(mock) == PairState.Group);
            mock.Group.Password = mock.Group.Legacy = true;
            Check(PairPolicy.Classify(mock) == PairState.Group);
            var unknown = Frame(false);
            unknown.TextOffered = unknown.TextEditOffered = unknown.Group.ValueOffered = null;
            unknown.Group.Legacy = unknown.Group.Focusable = unknown.Group.Password = null;
            Check(PairPolicy.Classify(unknown) == PairState.Group && !unknown.Same(ordinary));
            var unmarked = Frame(false, true);
            unmarked.PasswordEdit.Password = null;
            Check(PairPolicy.Classify(unmarked) == PairState.Unknown);
            return count;
        }
    }
}
