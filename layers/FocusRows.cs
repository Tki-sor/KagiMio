using System;
using System.Windows.Automation;

namespace FieldObserver
{
    // A steady root + child remains a multiple-focus observation. The two
    // records stay separate and neither this type nor the runner can fill.
    internal sealed class FocusRows
    {
        public FocusKey Subject { get; private set; }
        public FocusKey Root { get; private set; }

        private static bool? Flag(INode node,int id)
        {
            return node.GetCachedPropertyValueEx(id,true) as bool?;
        }

        public bool Same(FocusRows before)
        {
            return before!=null && Subject.Same(before.Subject) &&
                (Root==null ? before.Root==null : Root.Same(before.Root));
        }

        public static FocusRows Capture(Identity child,IntPtr window,Counts c)
        {
            if (c==null || c.Documents!=1 || !c.HasChildren || c.Shape==null || !c.Shape.Stable) return null;
            if (c.Shape.Total==1) {
                if (c.Key==null || c.Key.IsRoot || !c.Key.Complete || c.Key.Focused!=true ||
                    !c.Key.Kind.HasValue) return null;
                return new FocusRows { Subject=c.Key };
            }
            if (c.Shape.Total!=2 || c.Shape.Roles[(int)NodeRole.Root]!=1 || !child.Live) return null;
            var client=(IReader)Activator.CreateInstance(Type.GetTypeFromCLSID(
                new Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E"),true));
            var root=client.ElementFromHandle(window);
            int pid=child.Process.Id;
            int process=AutomationElement.ProcessIdProperty.Id;
            int handle=AutomationElement.NativeWindowHandleProperty.Id;
            int kind=AutomationElement.ControlTypeProperty.Id;
            int focused=AutomationElement.HasKeyboardFocusProperty.Id;
            int hidden=AutomationElement.IsOffscreenProperty.Id;
            int marked=AutomationElement.IsPasswordProperty.Id;
            int enabled=AutomationElement.IsEnabledProperty.Id;
            int focusable=AutomationElement.IsKeyboardFocusableProperty.Id;
            int offered=AutomationElement.IsValuePatternAvailableProperty.Id;
            int readOnly=ValuePattern.IsReadOnlyProperty.Id;
            const int legacyAvailable=30090,legacyState=30096;
            if (root==null || !Equals(root.GetCurrentPropertyValueEx(process,true),pid) ||
                !Equals(root.GetCurrentPropertyValueEx(handle,true),window.ToInt32())) return null;
            var filter=client.CreateAndCondition(client.CreatePropertyCondition(process,pid),
                client.CreatePropertyCondition(focused,true));
            var cache=client.CreateCacheRequest();
            foreach (int id in new[] {process,kind,focused,hidden,marked,enabled,focusable,offered,readOnly,legacyAvailable})
                cache.AddProperty(id);
            var rows=root.FindAllBuildCache((int)TreeScope.Subtree,filter,cache);
            if (rows.Length()!=2) return null;
            var pair=new FocusRows();
            for (int i=0;i<2;i++) {
                var node=rows.GetElement(i);
                if (!child.Live || !Equals(node.GetCachedPropertyValueEx(process,true),pid) ||
                    !Equals(node.GetCurrentPropertyValueEx(process,true),pid)) return null;
                var key=new FocusKey {
                    Pid=pid, Started=child.Process.StartTime.ToFileTimeUtc(), Runtime=node.GetRuntimeId(),
                    IsRoot=client.CompareElements(root,node), Kind=node.GetCachedPropertyValueEx(kind,true) as int?,
                    Hidden=Flag(node,hidden), Focused=Flag(node,focused), Password=Flag(node,marked),
                    Focusable=Flag(node,focusable), Enabled=Flag(node,enabled), ValueOffered=Flag(node,offered),
                    LegacySupported=Flag(node,legacyAvailable)
                };
                if (!key.Complete || key.Focused!=true || !key.Kind.HasValue) return null;
                if (key.ValueOffered==true) key.ReadOnly=Flag(node,readOnly);
                if (key.LegacySupported==false) key.Legacy=false;
                else if (key.LegacySupported==true && key.Hidden==false)
                    key.Legacy=NativeMetadata.ProtectedBit(node.GetCurrentPropertyValueEx(legacyState,true));
                if (key.IsRoot) pair.Root=key;
                else pair.Subject=key;
            }
            if (pair.Subject==null || pair.Root==null || pair.Subject.SameNode(pair.Root) ||
                c.Shape.Roles[(int)FocusShape.Role(pair.Subject)]!=1 ||
                c.Shape.Password!=(pair.Root.Password==true ? 1:0)+(pair.Subject.Password==true ? 1:0)) return null;
            return pair;
        }
    }
}
