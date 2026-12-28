using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace FieldObserver
{
    internal enum PairGap { None, Foreground, Window, Limit, Document, Edit, Ancestry, Changed, Provider }

    // Three in-memory snapshots of one already verified window. No global focus
    // lookup, labels, control strings, ranges or input data. IDs never leave memory.
    internal sealed class PairReader
    {
        private const int Role = 30095, LegacyAvailable = 30090, TextAvailable = 30040, TextEditAvailable = 30149;
        private static readonly int Kind = AutomationElement.ControlTypeProperty.Id;
        private static readonly int Focus = AutomationElement.HasKeyboardFocusProperty.Id;
        private static readonly int Pid = AutomationElement.ProcessIdProperty.Id;
        private static readonly int Hwnd = AutomationElement.NativeWindowHandleProperty.Id;
        private static readonly int Offscreen = AutomationElement.IsOffscreenProperty.Id;
        private static readonly int Password = AutomationElement.IsPasswordProperty.Id;
        private readonly Identity owner;
        private readonly IntPtr window;
        private readonly IReader client;
        private readonly Dictionary<int, Identity> family = new Dictionary<int, Identity>();
        private readonly IFilter filter;
        private readonly IFields cache;
        private readonly WindowKey origin;
        private readonly Func<bool> check;

        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int process);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint mode);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);

        private PairReader(Identity source, IntPtr hwnd, Func<bool> current)
        {
            owner = source;
            window = hwnd;
            check = current;
            int process;
            uint thread = GetWindowThreadProcessId(hwnd, out process);
            origin = new WindowKey { Pid = owner.Process.Id, Thread = thread, Root = hwnd,
                Started = owner.Process.StartTime.ToFileTimeUtc() };
            family.Add(origin.Pid, owner);
            client = (IReader)Activator.CreateInstance(Type.GetTypeFromCLSID(
                new Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E"), true));
            var fields = client.CreateOrCondition(client.CreatePropertyCondition(Kind, ControlType.Document.Id),
                                                   client.CreatePropertyCondition(Kind, ControlType.Edit.Id));
            fields = client.CreateOrCondition(fields, client.CreatePropertyCondition(Focus, true));
            fields = client.CreateOrCondition(fields, client.CreatePropertyCondition(Password, true));
            filter = client.CreateAndCondition(client.CreatePropertyCondition(Pid, origin.Pid), fields);
            cache = client.CreateCacheRequest();
            foreach (int property in new [] { Pid, Kind, Focus, Password, Offscreen, LegacyAvailable,
                AutomationElement.IsKeyboardFocusableProperty.Id, AutomationElement.IsEnabledProperty.Id,
                AutomationElement.IsValuePatternAvailableProperty.Id, ValuePattern.IsReadOnlyProperty.Id })
                cache.AddProperty(property);
        }

        private bool SameWindow()
        {
            int pid;
            return owner.Live && window != IntPtr.Zero && origin.Thread != 0 && GetAncestor(window, 2) == window &&
                   IsWindowVisible(window) && !IsIconic(window) &&
                   GetWindowThreadProcessId(window, out pid) == origin.Thread && pid == origin.Pid;
        }

        private sealed class Snapshot
        {
            public readonly PairFrame Frame = new PairFrame();
            public FocusKey Root;
            public readonly List<FocusKey> Nodes = new List<FocusKey>();
            public readonly List<List<FocusKey>> Paths = new List<List<FocusKey>>();

            public bool Same(Snapshot other)
            {
                if (!Root.SameNode(other.Root) || !Frame.Same(other.Frame) || Nodes.Count != other.Nodes.Count)
                    return false;
                for (int i = 0; i < Nodes.Count; i++) {
                    int index = other.Nodes.FindIndex(Nodes[i].SameNode);
                    if (index < 0) return false;
                    var left = Paths[i];
                    var right = other.Paths[index];
                    if (left.Count != right.Count) return false;
                    for (int j = 0; j < left.Count; j++)
                        if (!left[j].SameNode(right[j]) || left[j].Hidden != right[j].Hidden ||
                            left[j].Kind != right[j].Kind || left[j].IsRoot != right[j].IsRoot) return false;
                }
                return true;
            }
        }

        private static int? FixedRole(INode node)
        {
            object value = node.GetCurrentPropertyValueEx(Role, true);
            int code;
            if (value is int) code = (int)value;
            else if (value is uint && (uint)value <= Int32.MaxValue) code = (int)(uint)value;
            else return null;
            // MSAA window, client, document, pane, grouping, static text, text,
            // push button. Map everything else to an anonymous 'other' category.
            switch (code) {
                case 9: case 10: case 15: case 16: case 20: case 41: case 42: case 43: return code;
                default: return code <= 0 ? (int?)null : 0;
            }
        }

        private PairGap Take(Snapshot snap)
        {
            if (!check()) return PairGap.Foreground;
            if (!SameWindow()) return PairGap.Window;
            INode root = client.ElementFromHandle(window);
            if (root == null || !NativeMetadata.InRoot(root, origin.Pid, window) ||
                !Equals(root.GetCurrentPropertyValueEx(Hwnd, true), window.ToInt32())) return PairGap.Window;
            snap.Root = new FocusKey { Pid = origin.Pid, Started = origin.Started, Runtime = root.GetRuntimeId() };
            if (!snap.Root.Complete) return PairGap.Window;
            var frame = snap.Frame;
            frame.Window = origin;
            frame.RootFocused = root.GetCurrentPropertyValueEx(Focus, true) as bool?;
            var nodes = root.FindAllBuildCache((int)TreeScope.Subtree, filter, cache);
            int count = nodes.Length();
            if (count < 0 || count > 64) return PairGap.Limit;
            int focused = 0;
            bool rootSeen = false;
            for (int i = 0; i < count; i++) {
                if (!check()) return PairGap.Foreground;
                var node = nodes.GetElement(i);
                if (!owner.Live || !Equals(node.GetCachedPropertyValueEx(Pid, true), origin.Pid) ||
                    !NativeMetadata.InRoot(node, origin.Pid, window)) return PairGap.Window;
                bool? hidden = node.GetCachedPropertyValueEx(Offscreen, true) as bool?;
                bool? focus = node.GetCachedPropertyValueEx(Focus, true) as bool?;
                if (client.CompareElements(root, node)) {
                    if (rootSeen || focus != true || frame.RootFocused != true || hidden == true) return PairGap.Changed;
                    rootSeen = true;
                    frame.Limited = true;
                    continue;
                }
                if (hidden == true && focus == false) continue;
                if (hidden != false) return PairGap.Ancestry;
                var key = NativeMetadata.Snapshot(client, root, node, family,
                    NativeMetadata.LegacyFlag(node, origin.Pid, hidden));
                if (!key.Complete || key.IsRoot || snap.Nodes.Any(key.SameNode)) return PairGap.Changed;
                var path = NativeMetadata.PathToRoot(client, root, window, owner, node, key);
                if (path == null || path.Count == 0 || !path.Last().SameNode(snap.Root) ||
                    path.Any(p => p.Hidden == true || !p.Kind.HasValue)) return PairGap.Ancestry;
                if (path.Any(p => !p.Hidden.HasValue)) frame.Limited = true;
                snap.Nodes.Add(key);
                snap.Paths.Add(path);
                if (key.Kind == ControlType.Document.Id) {
                    if (frame.Document != null) return PairGap.Document;
                    frame.Document = key;
                    if (focus == true) frame.OtherFocused++;
                } else if (key.Kind == ControlType.Edit.Id) {
                    if (key.Password == true) {
                        if (frame.PasswordEdit != null) return PairGap.Edit;
                        frame.PasswordEdit = key;
                    } else {
                        if (frame.Edit != null) return PairGap.Edit;
                        frame.Edit = key;
                    }
                } else if (key.Kind == ControlType.Group.Id && focus == true && frame.Group == null) {
                    frame.Group = key;
                } else if (focus == true) frame.OtherFocused++;
                else return PairGap.Edit;
                if (focus == true) {
                    focused++;
                    if (key.Kind == ControlType.Edit.Id || key.Kind == ControlType.Group.Id) {
                        if (!check() || !owner.Live) return PairGap.Foreground;
                        frame.TextOffered = node.GetCurrentPropertyValueEx(TextAvailable, true) as bool?;
                        frame.TextEditOffered = node.GetCurrentPropertyValueEx(TextEditAvailable, true) as bool?;
                        if (key.LegacySupported == true) frame.LegacyRole = FixedRole(node);
                    }
                }
            }
            if (frame.RootFocused == true && !rootSeen) return PairGap.Changed;
            if (frame.Document == null) return PairGap.Document;
            if (frame.Edit == null) return PairGap.Edit;
            for (int i = 0; i < snap.Nodes.Count; i++) {
                var key = snap.Nodes[i];
                if (key != frame.Document && !snap.Paths[i].Any(frame.Document.SameNode)) return PairGap.Ancestry;
            }
            if (focused != 1) { frame.LegacyRole = null; frame.TextOffered = frame.TextEditOffered = null; }
            if (!check()) return PairGap.Foreground;
            return SameWindow() ? PairGap.None : PairGap.Window;
        }

        public static PairFrame Read(Identity source, IntPtr window, Func<bool> check, out PairGap gap)
        {
            gap = PairGap.Provider;
            try {
                var reader = new PairReader(source, window, check);
                var first = new Snapshot();
                var middle = new Snapshot();
                var last = new Snapshot();
                foreach (var snap in new [] { first, middle, last }) {
                    gap = reader.Take(snap);
                    if (gap != PairGap.None) return null;
                }
                if (!first.Same(middle) || !middle.Same(last)) { gap = PairGap.Changed; return null; }
                middle.Frame.Stable = true;
                return middle.Frame;
            } catch (Exception) { gap = PairGap.Provider; return null; }
        }

#if LOCAL_GROUP_TEST
        internal static PairFrame Read(Identity source, IntPtr window)
        {
            PairGap gap;
            return Read(source, window, () => source.Live, out gap);
        }
#endif
    }
}
