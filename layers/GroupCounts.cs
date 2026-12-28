using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace FieldObserver
{
    // Count only visible, enabled children and grandchildren of the exact
    // focused group in the local sample. Check ancestry even for a dual
    // root + group focus without changing the shared reader's verdict.
    internal sealed class GroupCounts
    {
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd,int flags);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        private readonly Identity child;
        private readonly IntPtr hwnd;
        private readonly IReader client;
        private readonly IRawWalker walker;
        private int seen, groups, edits;

        private GroupCounts(Identity source, IntPtr window)
        {
            child=source;
            hwnd=window;
            client=(IReader)Activator.CreateInstance(Type.GetTypeFromCLSID(
                new Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E"),true));
            walker=client.RawViewWalker();
        }

        private bool Own(INode node)
        {
            if (node==null || !child.Live ||
                !Equals(node.GetCurrentPropertyValueEx(AutomationElement.ProcessIdProperty.Id,true),child.Process.Id))
                return false;
            int? raw=node.GetCurrentPropertyValueEx(AutomationElement.NativeWindowHandleProperty.Id,true) as int?;
            if (!raw.HasValue || raw.Value==0) return true;
            uint pid;
            var handle=new IntPtr(raw.Value);
            return GetWindowThreadProcessId(handle,out pid)!=0 && pid==child.Process.Id &&
                GetAncestor(handle,2)==hwnd;
        }

        private bool Scan(INode parent,int depth)
        {
            for (var node=walker.GetFirstChildElement(parent); node!=null; node=walker.GetNextSiblingElement(node)) {
                if (++seen>LocalGroup.MaxNodes || !Own(node)) return false;
                var direct=walker.GetParentElement(node);
                if (!Own(direct) || !client.CompareElements(parent,direct)) return false;
                var hidden=node.GetCurrentPropertyValueEx(AutomationElement.IsOffscreenProperty.Id,true) as bool?;
                var enabled=node.GetCurrentPropertyValueEx(AutomationElement.IsEnabledProperty.Id,true) as bool?;
                if (!hidden.HasValue || !enabled.HasValue) return false;
                if (hidden==false && enabled==true) {
                    var type=node.GetCurrentPropertyValueEx(AutomationElement.ControlTypeProperty.Id,true) as int?;
                    if (!type.HasValue || type==ControlType.Window.Id) return false;
                    if (type==ControlType.Group.Id) groups++;
                    if (type==ControlType.Edit.Id) edits++;
                    if (depth<LocalGroup.MaxDepth && !Scan(node,depth+1)) return false;
                }
                if (!Own(node) || !client.CompareElements(parent,walker.GetParentElement(node))) return false;
            }
            return true;
        }

        private bool Measure(FocusKey key)
        {
            var root=client.ElementFromHandle(hwnd);
            if (!Own(root) || !Equals(root.GetCurrentPropertyValueEx(
                AutomationElement.NativeWindowHandleProperty.Id,true),hwnd.ToInt32())) return false;
            var focused=client.CreatePropertyCondition(AutomationElement.HasKeyboardFocusProperty.Id,true);
            var owned=client.CreatePropertyCondition(AutomationElement.ProcessIdProperty.Id,child.Process.Id);
            var group=root.FindFirst((int)TreeScope.Descendants,client.CreateAndCondition(owned,focused));
            if (!Own(group) || key.Hidden!=false || key.Enabled!=true ||
                !key.Runtime.SequenceEqual(group.GetRuntimeId())) return false;
            var current=group;
            int depth=0;
            while (!client.CompareElements(current,root)) {
                if (++depth>FocusFrame.MaxParents) return false;
                current=walker.GetParentElement(current);
                if (!Own(current)) return false;
            }
            return Own(group) &&
                Equals(group.GetCurrentPropertyValueEx(AutomationElement.ControlTypeProperty.Id,true),ControlType.Group.Id) &&
                Scan(group,1) && Own(group) &&
                Equals(group.GetCurrentPropertyValueEx(AutomationElement.HasKeyboardFocusProperty.Id,true),true);
        }

        internal static void Read(Identity child,IntPtr window,Counts c,FocusRows rows,out int? groups,out int? edits)
        {
            groups=null; edits=null;
            var g=c.Group;
            if (g==null ? rows.Root==null : g.Kind==GroupKind.Changed) return;
            if (g!=null && g.Kind==GroupKind.Incomplete) {
                if (g.Local!=null && g.Local.Valid) {
                    groups=g.Local.Roles[(int)LocalRole.Group];
                    edits=g.Local.Edits;
                }
                return;
            }
            var count=new GroupCounts(child,window);
            if (!count.Measure(rows.Subject)) return;
            groups=count.groups;
            edits=count.edits;
        }
    }
}
