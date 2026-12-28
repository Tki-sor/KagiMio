using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace FieldObserver
{
    internal sealed class Observation
    {
        private delegate bool Visit(IntPtr hwnd,IntPtr state);
        [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread,Visit visit,IntPtr state);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd,int flags);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attr,out int value,int size);
        private readonly Identity child;
        private IntPtr bound;
        private uint ownerThread;
        private int roots;

        internal Observation(Identity source) { child=source; }

        // Enumerate only the threads of the process that owns the private pipe.
        private IntPtr Unique()
        {
            if (!child.Live) return IntPtr.Zero;
            int found=0;
            IntPtr result=IntPtr.Zero;
            child.Process.Refresh();
            foreach (ProcessThread t in child.Process.Threads) {
                EnumThreadWindows((uint)t.Id,delegate(IntPtr hwnd, IntPtr state) {
                    uint pid;
                    if (GetWindowThreadProcessId(hwnd,out pid)!=(uint)t.Id || pid!=child.Process.Id ||
                        !IsWindowVisible(hwnd) || GetAncestor(hwnd,2)!=hwnd) return true;
                    result=hwnd;
                    found++;
                    return true;
                },IntPtr.Zero);
            }
            roots=found;
            return child.Live && found==1 ? result : IntPtr.Zero;
        }

        private bool Active(IntPtr hwnd,uint expected)
        {
            uint pid;
            int cloaked;
            return expected!=0 && hwnd!=IntPtr.Zero && child.Live && GetForegroundWindow()==hwnd &&
                GetWindowThreadProcessId(hwnd,out pid)==expected && pid==child.Process.Id &&
                GetAncestor(hwnd,2)==hwnd && IsWindowVisible(hwnd) && IsWindowEnabled(hwnd) &&
                !IsIconic(hwnd) && DwmGetWindowAttribute(hwnd,14,out cloaked,4)==0 && cloaked==0;
        }

        private static string State(string status) { return "{\"status\":\""+status+"\"}"; }
        private static string Bit(bool? value) { return !value.HasValue ? "null" : value.Value ? "1" : "0"; }

        private static string Stats(Counts c, FocusRows rows,int? groups, int? innerEdits)
        {
            var key=rows.Subject;
            var root=rows.Root;
            var role=FocusShape.Role(key);
            return string.Format(CultureInfo.InvariantCulture,
                "{{\"status\":\"{19}\",\"edits\":{0},\"passwords\":{1},\"focused\":{2},"+
                "\"role\":\"{3}\",\"marked\":{4},\"visible\":{5},\"legacy\":{6},\"legacyAvailable\":{7},"+
                "\"focusedEdits\":{8},\"groups\":{9},\"groupEdits\":{10},\"uncertain\":{11},"+
                "\"hidden\":{12},\"visibilityUnknown\":{13},\"documents\":{14},\"editable\":{15},"+
                "\"legacyProtected\":{16},\"legacyUnknown\":{17},\"enabled\":{18},"+
                "\"rootCount\":{20},\"rootMarked\":{21},\"rootLegacy\":{22},"+
                "\"rootLegacyAvailable\":{23},\"rootVisible\":{24},\"authorized\":false}}",
                c.Edits,c.Passwords,c.Shape.Total,role,Bit(key.Password),Bit(!key.Hidden),
                key.LegacySupported==true ? Bit(key.Legacy) : "null",Bit(key.LegacySupported),
                c.Shape.Edits,groups.HasValue ? groups.Value.ToString(CultureInfo.InvariantCulture) : "null",
                innerEdits.HasValue ? innerEdits.Value.ToString(CultureInfo.InvariantCulture) : "null",
                c.Uncertain,c.Hidden,c.UnknownVisibility,c.Documents,
                key.ValueOffered==true ? Bit(!key.ReadOnly) : "null",c.LegacyProtected,c.LegacyUnknown,Bit(key.Enabled),
                root==null ? "ok" : "multiple",root==null ? 0 : 1,root==null ? "null" : Bit(root.Password),
                root!=null && root.LegacySupported==true ? Bit(root.Legacy) : "null",
                root==null ? "null" : Bit(root.LegacySupported),root==null ? "null" : Bit(!root.Hidden));
        }

        private string Unready(string issue, Counts c)
        {
            var roles=new StringBuilder();
            var s=c==null ? null : c.Shape;
            if (s!=null) {
                for (int i=0;i<s.Roles.Length;i++) {
                    if (s.Roles[i]==0) continue;
                    if (roles.Length!=0) roles.Append(',');
                    roles.Append((NodeRole)i).Append('=').Append(s.Roles[i]);
                }
            }
            if (issue==null) {
                issue=c==null ? "provider" : !c.HasChildren ? "children" : c.Documents!=1 ? "document" :
                    s==null || !s.Stable ? "shape" : s.Total!=1 ? "focus" : "identity";
            }
            return string.Format(CultureInfo.InvariantCulture,
                "{{\"status\":\"unready\",\"reason\":\"{0}\",\"roots\":{1},\"roles\":\"{2}\","+
                "\"focused\":{3},\"focusedEdits\":{4},\"documents\":{5},\"edits\":{6},\"passwords\":{7},\"uncertain\":{8}}}",
                issue,roots,roles.Length==0 ? "none" : roles.ToString(),
                s==null ? "null" : s.Total.ToString(),s==null ? "null" : s.Edits.ToString(),
                c==null ? "null" : c.Documents.ToString(),c==null ? "null" : c.Edits.ToString(),
                c==null ? "null" : c.Passwords.ToString(),c==null ? "null" : c.Uncertain.ToString());
        }

        internal string Sample()
        {
            try {
                IntPtr hwnd=Unique();
                if (hwnd==IntPtr.Zero) return Unready("root",null);
                uint pid,thread=GetWindowThreadProcessId(hwnd,out pid);
                if (bound!=IntPtr.Zero && (bound!=hwnd || ownerThread!=thread)) return State("changed");
                if (pid!=child.Process.Id || !Active(hwnd,thread)) return State("background");
                Thread.Sleep(35);
                if (!Active(hwnd,thread)) return State("changed");
                bound=hwnd;
                ownerThread=thread;
                var first=NativeMetadata.Read(child,new[]{child},bound,true);
                if (!Active(bound,thread)) return State("changed");
                if (first!=null && first.Shape!=null && first.Shape.Kind==ShapeKind.Changed)
                    return State("changed");
                var before=FocusRows.Capture(child,bound,first);
                if (!Active(bound,thread)) return State("changed");
                if (before==null) return Unready(null,first);
                int? groups=null, innerEdits=null;
                if (FocusShape.Role(before.Subject)==NodeRole.Group)
                    GroupCounts.Read(child,bound,first,before,out groups,out innerEdits);
                Thread.Sleep(35);
                if (!Active(bound,thread)) return State("changed");
                var last=NativeMetadata.Read(child,new[]{child},bound,true);
                if (!Active(bound,thread)) return State("changed");
                var after=FocusRows.Capture(child,bound,last);
                if (after==null || !after.Same(before) || !last.Shape.SameProof(first.Shape) || Unique()!=bound ||
                    !Active(bound,thread)) return State("changed");
                int? groupsAfter=null, editsAfter=null;
                if (FocusShape.Role(after.Subject)==NodeRole.Group)
                    GroupCounts.Read(child,bound,last,after,out groupsAfter,out editsAfter);
                if (!Active(bound,thread) || groups!=groupsAfter || innerEdits!=editsAfter ||
                    first.PeerFields!=0 || last.PeerFields!=0 ||
                    Stats(first,before,groups,innerEdits)!=Stats(last,after,groupsAfter,editsAfter)) return State("changed");
                return Stats(last,after,groupsAfter,editsAfter);
            }
            catch (COMException) { return Unready("provider",null); }
            catch (Exception) { return State("error"); }
        }
    }
}
