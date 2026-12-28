using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace FieldObserver
{
    // Narrow read-only subset of the SDK's UIAutomationClient.h. The .NET Framework
    // automation assembly lacks the Legacy state identifier. Reserved slots retain
    // the native COM method order; no pattern, action, text, or global focus API.
    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IReader
    {
        [return: MarshalAs(UnmanagedType.Bool)]
        bool CompareElements(INode first, INode second);
        void Reserved1(); void Reserved2();
        INode ElementFromHandle(IntPtr handle);
        void Reserved4(); void Reserved5(); void Reserved6(); void Reserved7();
        void Reserved8(); void Reserved9(); void Reserved10(); void Reserved11();
        void Reserved12(); IRawWalker RawViewWalker(); void Reserved14(); void Reserved15(); void Reserved16();
        IFields CreateCacheRequest();
        void Reserved18(); void Reserved19();
        IFilter CreatePropertyCondition(int property, [MarshalAs(UnmanagedType.Struct)] object expected);
        void Reserved21();
        IFilter CreateAndCondition(IFilter left, IFilter right);
        void Reserved23(); void Reserved24();
        IFilter CreateOrCondition(IFilter left, IFilter right);
    }

    [ComImport, Guid("4042C624-389C-4AFC-A630-9DF854A541FC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IRawWalker
    {
        INode GetParentElement(INode child);
        INode GetFirstChildElement(INode parent);
        void Reserved2();
        INode GetNextSiblingElement(INode element);
    }

    [ComImport, Guid("352FFBA8-0973-437C-A61F-F64CAFD81DF9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IFilter { }

    [ComImport, Guid("B32A92B5-BC25-4078-9C08-D7EE95C48E03"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IFields { void AddProperty(int property); }

    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface INode
    {
        void Reserved0();
        [return: MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_I4)]
        int[] GetRuntimeId();
        INode FindFirst(int scope, IFilter filter);
        void Reserved3(); void Reserved4();
        IResults FindAllBuildCache(int scope, IFilter filter, IFields fields);
        void Reserved6(); void Reserved7();
        [return: MarshalAs(UnmanagedType.Struct)]
        object GetCurrentPropertyValueEx(int property, [MarshalAs(UnmanagedType.Bool)] bool ignoreDefaults);
        void Reserved9();
        [return: MarshalAs(UnmanagedType.Struct)]
        object GetCachedPropertyValueEx(int property, [MarshalAs(UnmanagedType.Bool)] bool ignoreDefaults);
    }

    [ComImport, Guid("14314595-B4BC-4055-95F2-58F2E42C9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IResults
    {
        int Length();
        INode GetElement(int index);
    }

    internal static class NativeMetadata
    {
        private const int LegacyAvailable = 30090, LegacyState = 30096;
        private const uint Protected = 0x20000000;
        private const int Descendants = (int)TreeScope.Descendants;
        private static readonly int ProcessId = AutomationElement.ProcessIdProperty.Id;
        private static readonly int NativeWindow = AutomationElement.NativeWindowHandleProperty.Id;
        private static readonly int Kind = AutomationElement.ControlTypeProperty.Id;
        private static readonly int Password = AutomationElement.IsPasswordProperty.Id;
        private static readonly int Focusable = AutomationElement.IsKeyboardFocusableProperty.Id;
        private static readonly int Focused = AutomationElement.HasKeyboardFocusProperty.Id;
        private static readonly int Enabled = AutomationElement.IsEnabledProperty.Id;
        private static readonly int Offscreen = AutomationElement.IsOffscreenProperty.Id;
        private static readonly int ValueAvailable = AutomationElement.IsValuePatternAvailableProperty.Id;
        private static readonly int ReadOnlyFlag = ValuePattern.IsReadOnlyProperty.Id;

        internal static bool? ProtectedBit(object state)
        {
            if (state is int) return (unchecked((uint)(int)state) & Protected) != 0;
            if (state is uint) return ((uint)state & Protected) != 0;
            return null;
        }

        private static bool? Cached(INode node, int property)
        {
            return node.GetCachedPropertyValueEx(property, true) as bool?;
        }

        internal static bool? LegacyFlag(INode node, object pid, bool? hidden)
        {
            bool? support = Cached(node, LegacyAvailable);
            if (support == false) return false;
            if (support != true || hidden != false) return null;
            if (!Equals(node.GetCurrentPropertyValueEx(ProcessId, true), pid)) throw new InvalidOperationException();
            return ProtectedBit(node.GetCurrentPropertyValueEx(LegacyState, true));
        }

        internal static FocusKey Snapshot(IReader client, INode root, INode node, Dictionary<int, Identity> family,
                                         bool? legacy)
        {
            object pid = node.GetCachedPropertyValueEx(ProcessId, true);
            Identity member;
            if (!(pid is int) || !family.TryGetValue((int)pid, out member) || !member.Live ||
                !Equals(node.GetCurrentPropertyValueEx(ProcessId, true), pid)) throw new InvalidOperationException();
            bool? hidden = Cached(node, Offscreen);
            bool? offered = Cached(node, ValueAvailable);
            return new FocusKey {
                Pid = (int)pid, Started = member.Process.StartTime.ToFileTimeUtc(), Runtime = node.GetRuntimeId(),
                Kind = node.GetCachedPropertyValueEx(Kind, true) as int?, Hidden = hidden,
                Focused = Cached(node, Focused), Password = Cached(node, Password), Legacy = legacy,
                IsRoot = client.CompareElements(root, node), LegacySupported = Cached(node, LegacyAvailable),
                ValueOffered = offered, ReadOnly = offered == true ? Cached(node, ReadOnlyFlag) : null,
                Focusable = Cached(node, Focusable), Enabled = Cached(node, Enabled)
            };
        }

        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint mode);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);

        private static bool Failure(GroupFrame context, GroupIssue issue)
        {
            return context != null && context.Reject(issue);
        }

        internal static bool InRoot(INode node, int pid, IntPtr root, GroupFrame context = null)
        {
            object actual = node.GetCurrentPropertyValueEx(ProcessId, true);
            if (!(actual is int) || (int)actual <= 0) return Failure(context, GroupIssue.MissingProcess);
            if ((int)actual != pid) return Failure(context, GroupIssue.DifferentProcess);
            var native = node.GetCurrentPropertyValueEx(NativeWindow, true) as int?;
            if (!native.HasValue || native.Value == 0) return true; // Virtual nodes still require the raw parent chain.
            var handle = new IntPtr(native.Value);
            int process;
            if (GetWindowThreadProcessId(handle, out process) == 0) return Failure(context, GroupIssue.MissingProcess);
            if (process != pid) return Failure(context, GroupIssue.DifferentProcess);
            return GetAncestor(handle, 2) == root || Failure(context, GroupIssue.WrongWindow);
        }

        private static List<FocusKey> MissingPath(GroupFrame frame, GroupIssue issue)
        {
            Failure(frame, issue);
            return null;
        }

        // Stop at the exact supplied root. A filtered walker could silently skip a
        // different process, so inspect the direct raw parent at each bounded step.
        internal static List<FocusKey> PathToRoot(IReader client, INode root, IntPtr window,
                                                Identity owner, INode edit, FocusKey key, GroupFrame context = null)
        {
            if (key.Pid != owner.Process.Id || !key.Complete || key.IsRoot || key.Hidden != false ||
                !InRoot(edit, key.Pid, window, context)) return null;
            var path = new List<FocusKey>();
            var walker = client.RawViewWalker();
            INode current = edit;
            for (int depth = 0; depth < FocusFrame.MaxParents; depth++) {
                if (!owner.Live) return MissingPath(context, GroupIssue.OwnerLost);
                if (!InRoot(current, key.Pid, window, context)) return null;
                if (client.CompareElements(current, root)) return MissingPath(context, GroupIssue.Repeated);
                var parent = walker.GetParentElement(current);
                if (parent == null) return MissingPath(context, GroupIssue.MissingParent);
                if (!InRoot(parent, key.Pid, window, context)) return null;
                bool isRoot = client.CompareElements(parent, root);
                if (isRoot && !Equals(parent.GetCurrentPropertyValueEx(NativeWindow, true), window.ToInt32()))
                    return MissingPath(context, GroupIssue.WrongWindow);
                var step = new FocusKey {
                    Pid = key.Pid, Started = key.Started, Runtime = parent.GetRuntimeId(), IsRoot = isRoot,
                    Kind = parent.GetCurrentPropertyValueEx(Kind, true) as int?,
                    Hidden = parent.GetCurrentPropertyValueEx(Offscreen, true) as bool?
                };
                if (!step.Complete) return MissingPath(context, GroupIssue.MissingIdentity);
                if (step.SameNode(key) || path.Exists(step.SameNode)) return MissingPath(context, GroupIssue.Repeated);
                path.Add(step);
                if (isRoot) return path;
                if (step.Kind == ControlType.Window.Id) return MissingPath(context, GroupIssue.NestedWindow);
                if (!step.Kind.HasValue) return MissingPath(context, GroupIssue.UnknownType);
                if (step.Hidden == true) return MissingPath(context, GroupIssue.Hidden);
                current = parent;
            }
            return MissingPath(context, GroupIssue.ParentLimit);
        }

        // Raw view includes nodes omitted by control-view filters. The group is a
        // boundary, never a reason to transfer its keyboard focus to any child.
        private static bool WalkGroup(IReader client, IRawWalker walker, Identity owner, IntPtr window,
                                      GroupFrame frame, INode parent, FocusKey parentKey, int depth)
        {
            if (!owner.Live) return frame.Reject(GroupIssue.OwnerLost);
            if (!InRoot(parent, frame.Host.Pid, window, frame)) return false;
            for (var child = walker.GetFirstChildElement(parent); child != null;
                 child = walker.GetNextSiblingElement(child)) {
                if (depth > GroupFrame.MaxDepth) return frame.Reject(GroupIssue.DepthLimit);
                if (frame.Children.Count >= GroupFrame.MaxNodes) return frame.Reject(GroupIssue.NodeLimit);
                if (!owner.Live) return frame.Reject(GroupIssue.OwnerLost);
                if (!InRoot(child, frame.Host.Pid, window, frame)) return false;
                var direct = walker.GetParentElement(child);
                if (direct == null) return frame.Reject(GroupIssue.MissingParent);
                if (!InRoot(direct, frame.Host.Pid, window, frame)) return false;
                if (!client.CompareElements(parent, direct)) return frame.Reject(GroupIssue.ParentMismatch);
                var key = new FocusKey {
                    Pid = frame.Host.Pid, Started = frame.Host.Started, Runtime = child.GetRuntimeId(),
                    Kind = child.GetCurrentPropertyValueEx(Kind, true) as int?,
                    Hidden = child.GetCurrentPropertyValueEx(Offscreen, true) as bool?
                };
                if (key.Kind == ControlType.Window.Id) return frame.Reject(GroupIssue.NestedWindow);
                GroupIssue issue;
                if (!frame.Add(parentKey, key, depth, out issue)) return frame.Reject(issue);
                if (key.Hidden == false) {
                    key.Password = child.GetCurrentPropertyValueEx(Password, true) as bool?;
                    key.Focused = child.GetCurrentPropertyValueEx(Focused, true) as bool?;
                    key.LegacySupported = child.GetCurrentPropertyValueEx(LegacyAvailable, true) as bool?;
                    if (key.LegacySupported == false) key.Legacy = false;
                    else if (key.LegacySupported == true)
                        key.Legacy = ProtectedBit(child.GetCurrentPropertyValueEx(LegacyState, true));
                }
                if (!WalkGroup(client, walker, owner, window, frame, child, key, depth + 1)) return false;
                if (!owner.Live) return frame.Reject(GroupIssue.OwnerLost);
                if (!InRoot(child, frame.Host.Pid, window, frame)) return false;
                direct = walker.GetParentElement(child);
                if (direct == null) return frame.Reject(GroupIssue.MissingParent);
                if (!owner.Live) return frame.Reject(GroupIssue.OwnerLost);
                if (!InRoot(child, frame.Host.Pid, window, frame) || !InRoot(direct, frame.Host.Pid, window, frame)) return false;
                if (!client.CompareElements(parent, direct)) return frame.Reject(GroupIssue.ParentMismatch);
            }
            return true;
        }

        private static GroupFrame ReadGroup(IReader client, INode root, IntPtr window, Identity owner,
                                            FocusFrame focus, List<INode> nodes)
        {
            if (focus.Nodes.Count != 1) return null;
            var key = focus.Nodes[0];
            if (key.IsRoot || key.Kind != ControlType.Group.Id || !key.Complete || key.Hidden != false ||
                key.Focused != true || key.Pid != owner.Process.Id) return null;
            var frame = new GroupFrame(key, null);
            try {
                var group = nodes[0];
                if (!CheckGroup(owner, window, group, frame)) return frame;
                frame.Step = GroupStep.Ancestry;
                frame.Path = PathToRoot(client, root, window, owner, group, key, frame);
                if (frame.Issue != GroupIssue.None) return frame;
#if LOCAL_GROUP_TEST
                if (simulateUnknown && frame.CheckPath() == GroupIssue.None)
                    frame.Path.Insert(0, new FocusKey { Pid = key.Pid, Started = key.Started,
                        Kind = ControlType.Pane.Id, Hidden = null, Runtime = new[] { -72, -51, -32 } });
#endif
                var issue = frame.CheckPath();
                if (issue != GroupIssue.None && issue != GroupIssue.UnknownVisibility) {
                    frame.Reject(issue);
                    return frame;
                }
                if (issue == GroupIssue.UnknownVisibility) {
                    // Ownership and the entire raw chain are verified. An ancestor
                    // has no visibility flag. Only check whether a child exists.
                    frame.Step = GroupStep.Presence;
                    if (!CheckGroup(owner, window, group, frame)) return frame;
                    bool any = client.RawViewWalker().GetFirstChildElement(group) != null;
                    frame.Step = GroupStep.Recheck;
                    if (!CheckGroup(owner, window, group, frame)) return frame;
                    frame.Step = GroupStep.Ancestry;
                    frame.Reject(issue);
                    frame.HasChild = any;
                    return frame;
                }
                frame.Step = GroupStep.Descendants;
                if (!WalkGroup(client, client.RawViewWalker(), owner, window, frame, group, key, 1)) return frame;
                frame.Step = GroupStep.Recheck;
                frame.Complete = CheckGroup(owner, window, group, frame);
            } catch (COMException) { frame.Reject(GroupIssue.ReadError); }
            return frame;
        }

        private static bool CheckGroup(Identity owner, IntPtr window, INode group, GroupFrame frame)
        {
            if (!owner.Live) return frame.Reject(GroupIssue.OwnerLost);
            if (!InRoot(group, frame.Host.Pid, window, frame)) return false;
            if (!Equals(group.GetCurrentPropertyValueEx(Focused, true), true) ||
                !Equals(group.GetCurrentPropertyValueEx(Offscreen, true), false) ||
                !Equals(group.GetCurrentPropertyValueEx(Kind, true), ControlType.Group.Id))
                return frame.Reject(GroupIssue.HostChanged);
            return true;
        }

#if LOCAL_GROUP_TEST
        [ThreadStatic] private static bool simulateUnknown;

        // Available only to the isolated QQLab test assembly with its own Identity.
        internal static LocalGroup ReadLocalFixture(Identity child, IntPtr hwnd)
        {
            try {
                simulateUnknown = true;
                var report = Read(child, new [] { child }, hwnd, true);
                var group = report == null ? null : report.Group;
                if (group == null || group.Kind != GroupKind.Incomplete ||
                    group.Issue != GroupIssue.UnknownVisibility || !group.HasChild.HasValue ||
                    (group.HasChild.Value && group.Local == null)) throw new InvalidOperationException();
                return group.Local;
            } finally { simulateUnknown = false; }
        }
#endif

        private static bool LocalChildOf(IReader client, IRawWalker walker, Identity owner, IntPtr window,
                                         INode child, INode parent)
        {
            if (!owner.Live || !InRoot(child, owner.Process.Id, window)) return false;
            var direct = walker.GetParentElement(child);
            return direct != null && InRoot(direct, owner.Process.Id, window) && client.CompareElements(parent, direct);
        }

        private static bool WalkLocal(IReader client, IRawWalker walker, Identity owner, IntPtr window,
                                      GroupFrame frame, INode parent, FocusKey parentKey, int depth)
        {
            if (!owner.Live || !InRoot(parent, frame.Host.Pid, window) || depth > LocalGroup.MaxDepth) return false;
            for (var child = walker.GetFirstChildElement(parent); child != null; child = walker.GetNextSiblingElement(child)) {
                if (frame.Children.Count >= LocalGroup.MaxNodes ||
                    !LocalChildOf(client, walker, owner, window, child, parent)) return false;
                var key = new FocusKey {
                    Pid = frame.Host.Pid, Started = frame.Host.Started, Runtime = child.GetRuntimeId(),
                    Hidden = child.GetCurrentPropertyValueEx(Offscreen, true) as bool?
                };
                if (!frame.Add(parentKey, key, depth)) return false;
                if (key.Hidden == false) key.Enabled = child.GetCurrentPropertyValueEx(Enabled, true) as bool?;
                if (key.Hidden == false && key.Enabled == true) {
                    key.Kind = child.GetCurrentPropertyValueEx(Kind, true) as int?;
                    if (key.Kind == ControlType.Window.Id) return false;
                    key.Password = child.GetCurrentPropertyValueEx(Password, true) as bool?;
                    key.LegacySupported = child.GetCurrentPropertyValueEx(LegacyAvailable, true) as bool?;
                    if (key.LegacySupported == false) key.Legacy = false;
                    else if (key.LegacySupported == true)
                        key.Legacy = ProtectedBit(child.GetCurrentPropertyValueEx(LegacyState, true));
                    if (depth < LocalGroup.MaxDepth && key.Kind.HasValue &&
                        !WalkLocal(client, walker, owner, window, frame, child, key, depth + 1)) return false;
                }
                if (!LocalChildOf(client, walker, owner, window, child, parent)) return false;
            }
            return true;
        }

        // Only after three matching focus and ancestry checks. Local observations
        // never change GroupKind.Incomplete, focus, candidates or normal counts.
        private static LocalGroup InspectLocal(IReader client, INode root, IntPtr window, Identity owner,
                                               Dictionary<int, Identity> family, IFilter filter, IFields cache,
                                               INode group, GroupFrame baseline, FocusKey uniqueEdit)
        {
            try {
                var samples = new GroupFrame[3];
                for (int i = 0; i < samples.Length; i++) {
                    var sample = new GroupFrame(baseline.Host, baseline.Path);
                    if (!CheckGroup(owner, window, group, sample) ||
                        !WalkLocal(client, client.RawViewWalker(), owner, window, sample, group, sample.Host, 1))
                        return new LocalGroup();
                    var nodes = FocusNodes(root, filter, cache);
                    if (nodes.Count != 1 || !client.CompareElements(group, nodes[0])) return new LocalGroup();
                    var focus = Measure(client, root, window, owner, family, nodes);
                    if (!baseline.Host.Same(focus.Nodes[0])) return new LocalGroup();
                    var check = ReadGroup(client, root, window, owner, focus, nodes);
                    if (check == null || check.Issue != GroupIssue.UnknownVisibility ||
                        check.HasChild != true || !baseline.SamePath(check)) return new LocalGroup();
                    sample.Complete = true;
                    samples[i] = sample;
                }
                return LocalGroup.Evaluate(samples[0], samples[1], samples[2], uniqueEdit);
            } catch (COMException) { return new LocalGroup(); }
              catch (InvalidOperationException) { return new LocalGroup(); }
        }

        // Outside is a separate middle-snapshot count. An edit with an unknown
        // parent chain is never subtracted from a total and declared a sibling.
        private static void CheckOutside(IReader client, INode root, IntPtr window, Identity owner,
                                         GroupFrame frame, List<INode> fields, GroupEvidence evidence)
        {
            foreach (var node in fields) {
                try {
                    if (!owner.Live || !InRoot(node, frame.Host.Pid, window)) {
                        evidence.OutsideUnknown++; continue;
                    }
                    var key = new FocusKey {
                        Runtime = node.GetRuntimeId(), Pid = frame.Host.Pid, Started = frame.Host.Started,
                        Hidden = Cached(node, Offscreen), Kind = node.GetCachedPropertyValueEx(Kind, true) as int?
                    };
                    if (key.SameNode(frame.Host)) continue;
                    if (!key.Complete || !owner.Live || !InRoot(node, key.Pid, window)) {
                        evidence.OutsideUnknown++; continue;
                    }
                    var path = PathToRoot(client, root, window, owner, node, key);
                    if (path == null || path.Exists(p => p.Hidden == true || (!p.IsRoot && p.Hidden != false) || !p.Kind.HasValue)) {
                        evidence.OutsideUnknown++; continue;
                    }
                    bool inside = path.Exists(frame.Host.SameNode);
                    if (inside != frame.Children.Exists(key.SameNode)) {
                        evidence.OutsideUnknown++; continue;
                    }
                    if (inside) continue;
                    if (key.Kind == ControlType.Edit.Id) evidence.OutsideEdits++;
                    if (Cached(node, Password) == true) evidence.OutsidePasswords++;
                    if (frame.Path[0].SameNode(path[0])) evidence.Siblings++;
                } catch (COMException) { evidence.OutsideUnknown++; }
            }
        }

        private static FocusFrame Measure(IReader client, INode root, IntPtr window, Identity owner,
                                          Dictionary<int, Identity> family, List<INode> nodes,
                                          List<bool?> captured = null)
        {
            var frame = new FocusFrame(owner.Process.Id);
            int edit = -1, edits = 0;
            for (int i = 0; i < nodes.Count; i++) {
                var pid = nodes[i].GetCachedPropertyValueEx(ProcessId, true);
                Identity member;
                if (!(pid is int) || !family.TryGetValue((int)pid, out member) || !member.Live)
                    throw new InvalidOperationException();
                var legacy = captured == null ? LegacyFlag(nodes[i], pid, Cached(nodes[i], Offscreen)) : captured[i];
                var key = Snapshot(client, root, nodes[i], family, legacy);
                frame.Nodes.Add(key);
                if (FocusShape.Role(key) == NodeRole.Edit) { edits++; edit = i; }
            }
            if (edits == 1) {
                try { frame.Path = PathToRoot(client, root, window, owner, nodes[edit], frame.Nodes[edit]); }
                catch (COMException) { frame.Path = null; }
            }
            return frame;
        }

        private static List<INode> FocusNodes(INode root, IFilter filter, IFields cache)
        {
            var matches = root.FindAllBuildCache((int)TreeScope.Subtree, filter, cache);
            int count = matches.Length();
            if (count < 0 || count > FocusFrame.MaxNodes) throw new InvalidOperationException();
            var nodes = new List<INode>();
            for (int i = 0; i < count; i++) nodes.Add(matches.GetElement(i));
            return nodes;
        }

        // A single OR query avoids adding one element more than once when several signals match.
        public static Counts Read(Identity owner, IEnumerable<Identity> cohort, IntPtr window, bool diagnostic = false)
        {
            var client = (IReader)Activator.CreateInstance(Type.GetTypeFromCLSID(
                new Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E"), true));
            INode root = client.ElementFromHandle(window);
            if (root == null || !owner.Live ||
                !Equals(root.GetCurrentPropertyValueEx(ProcessId, true), owner.Process.Id) ||
                !Equals(root.GetCurrentPropertyValueEx(NativeWindow, true), window.ToInt32())) return null;

            var family = new Dictionary<int, Identity>();
            family.Add(owner.Process.Id, owner);
            var trusted = client.CreatePropertyCondition(ProcessId, owner.Process.Id);
            foreach (var peer in cohort) {
                if (family.ContainsKey(peer.Process.Id) || !owner.SameFamily(peer)) continue;
                family.Add(peer.Process.Id, peer);
                trusted = client.CreateOrCondition(trusted, client.CreatePropertyCondition(ProcessId, peer.Process.Id));
            }
            var summary = new Counts();
            summary.HasChildren = root.FindFirst(Descendants, trusted) != null;
            var scope = client.CreateOrCondition(client.CreatePropertyCondition(Kind, ControlType.Edit.Id),
                                                client.CreatePropertyCondition(Kind, ControlType.Document.Id));
            scope = client.CreateOrCondition(scope, client.CreatePropertyCondition(Password, true));
            scope = client.CreateOrCondition(scope, client.CreateAndCondition(
                client.CreatePropertyCondition(LegacyAvailable, true), client.CreatePropertyCondition(Focusable, true)));
            var cache = client.CreateCacheRequest();
            foreach (int p in new[] { ProcessId, Kind, Password, Focusable, Focused, Enabled, Offscreen,
                                      ValueAvailable, ReadOnlyFlag, LegacyAvailable }) cache.AddProperty(p);
            IFilter focusFilter = null;
            List<INode> before = null;
            var focusedNodes = new List<INode>();
            var focusedLegacy = new List<bool?>();
            FocusFrame first = null;
            GroupFrame groupBefore = null;
            FocusKey uniqueEdit = null;
            var visibleFields = new List<INode>();
            int outsideSkipped = 0;
            if (diagnostic) {
                var hasFocus = client.CreatePropertyCondition(Focused, true);
                scope = client.CreateOrCondition(scope, hasFocus);
                focusFilter = client.CreateAndCondition(trusted, hasFocus);
                before = FocusNodes(root, focusFilter, cache);
                first = Measure(client, root, window, owner, family, before);
                groupBefore = ReadGroup(client, root, window, owner, first, before);
            }
            var nodes = root.FindAllBuildCache(diagnostic ? (int)TreeScope.Subtree : Descendants,
                                               client.CreateAndCondition(trusted, scope), cache);
            int count = nodes.Length();
            if (count < 0 || count > 2048) return null;
            for (int i = 0; i < count; i++) {
                var node = nodes.GetElement(i);
                object pid = node.GetCachedPropertyValueEx(ProcessId, true);
                Identity process;
                if (!(pid is int) || !family.TryGetValue((int)pid, out process) || !process.Live || !owner.Live)
                    return null;
                object kind = node.GetCachedPropertyValueEx(Kind, true);
                bool? hidden = Cached(node, Offscreen);
                bool document = Equals(kind, ControlType.Document.Id);
                if (document) summary.Document(hidden);
                bool isEdit = Equals(kind, ControlType.Edit.Id);
                bool? password = Cached(node, Password);
                if (groupBefore != null && hidden == false && (isEdit || password == true)) {
                    if (ReferenceEquals(owner, process) && visibleFields.Count < GroupFrame.MaxNodes)
                        visibleFields.Add(node);
                    else outsideSkipped++;
                }
                bool? legacy = LegacyFlag(node, pid, hidden);
                bool? available = Cached(node, ValueAvailable);
                bool? canFocus = Cached(node, Focusable), focused = Cached(node, Focused), enabled = Cached(node, Enabled);
                if (groupBefore != null && groupBefore.HasChild == true && isEdit && hidden == false &&
                    enabled == true && ReferenceEquals(process, owner) && summary.Edits == 0 &&
                    InRoot(node, owner.Process.Id, window)) {
                    uniqueEdit = new FocusKey { Pid = owner.Process.Id, Started = groupBefore.Host.Started,
                        Runtime = node.GetRuntimeId(), Hidden = hidden, Kind = ControlType.Edit.Id,
                        Enabled = enabled, Password = password };
                }
                if (diagnostic && focused == true) {
                    if (focusedNodes.Count >= FocusFrame.MaxNodes) return null;
                    focusedNodes.Add(node);
                    focusedLegacy.Add(legacy);
                    summary.Focus = FocusPolicy.Classify(kind is int ? (bool?)isEdit : null, document, hidden,
                                                         password, legacy, enabled, canFocus);
                }
                summary.Add(hidden, password, canFocus, focused, enabled,
                            available, available == true ? Cached(node, ReadOnlyFlag) : null,
                            isEdit, legacy, !ReferenceEquals(owner, process));
            }
            if (!diagnostic && count > 0) summary.HasChildren = true;
            if (diagnostic) {
                var middle = Measure(client, root, window, owner, family, focusedNodes, focusedLegacy);
                var groupMiddle = ReadGroup(client, root, window, owner, middle, focusedNodes);
                var outside = new GroupEvidence { OutsideUnknown = outsideSkipped };
                if (groupMiddle != null && groupMiddle.Complete)
                    CheckOutside(client, root, window, owner, groupMiddle, visibleFields, outside);
                var after = FocusNodes(root, focusFilter, cache);
                var last = Measure(client, root, window, owner, family, after);
                var groupAfter = ReadGroup(client, root, window, owner, last, after);
                summary.Shape = FocusShape.Evaluate(first, middle, last);
                if (focusedNodes.Count == 1) summary.Key = middle.Nodes[0];
                bool same = summary.Shape.Stable && before.Count == 1 && focusedNodes.Count == 1 && after.Count == 1 &&
                            client.CompareElements(before[0], focusedNodes[0]) &&
                            client.CompareElements(focusedNodes[0], after[0]);
                if (same && FocusShape.Role(summary.Key) == NodeRole.Group && summary.Key.Hidden == false &&
                    summary.Key.Pid == owner.Process.Id) {
                    summary.Group = GroupEvidence.Evaluate(groupBefore, groupMiddle, groupAfter);
                    if (summary.Group.Kind == GroupKind.Incomplete && summary.Group.HasChild == true) {
                        summary.Group.Local = InspectLocal(client, root, window, owner, family, focusFilter, cache,
                            after[0], groupAfter, summary.Edits == 1 ? uniqueEdit : null);
                    }
                    if (summary.Group.Kind != GroupKind.Changed && summary.Group.Kind != GroupKind.Incomplete) {
                        summary.Group.OutsideUnknown = outside.OutsideUnknown;
                        summary.Group.OutsideEdits = outside.OutsideEdits;
                        summary.Group.OutsidePasswords = outside.OutsidePasswords;
                        summary.Group.Siblings = outside.Siblings;
                    }
                }
                summary.Focus = FocusPolicy.Compare(before.Count, focusedNodes.Count, after.Count, same, summary.Focus);
                if (summary.Shape.Kind == ShapeKind.Changed) summary.Focus = FocusEvidence.Changed;
                else if (summary.Shape.Kind == ShapeKind.Unknown) summary.Focus = FocusEvidence.Unknown;
                if (summary.Focus == FocusEvidence.Password && summary.Shape.Kind != ShapeKind.SingleEdit)
                    summary.Focus = FocusEvidence.Unknown;
                foreach (var id in family.Values) if (!id.Live) return null;
            }
            return summary;
        }
    }
}
