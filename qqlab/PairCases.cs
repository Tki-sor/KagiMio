using System;
using System.Collections.Generic;
using System.Windows.Automation.Peers;

namespace FieldObserver
{
    // Move only the local peer's reported bit. The same document and real
    // controls remain present throughout each cycle. No keyboard focus.
    internal enum PairSpot { None, Edit, Group, Password, Both, SecondGroup }

    internal sealed class PairDocumentPeer : GroupBoxAutomationPeer
    {
        private sealed class Login : TextBoxAutomationPeer
        {
            private readonly Group form;
            internal Login(Group g) : base(g.User) { form=g; }
            protected override bool HasKeyboardFocusCore()
            {
                return form.Spot==PairSpot.Edit || form.Spot==PairSpot.Both;
            }
        }
        private sealed class Host : GroupBoxAutomationPeer
        {
            private readonly Group form;
            private readonly bool second;
            private readonly List<AutomationPeer> children=new List<AutomationPeer>();
            internal Host(Group g, bool other) : base(other ? g.SecondGroup : g.SideGroup)
            {
                form=g;
                second=other;
                if (!second && g.Mode==Scene.PairHidden) children.Add(new Secret(g));
            }
            protected override List<AutomationPeer> GetChildrenCore() { return children; }
            protected override bool HasKeyboardFocusCore()
            {
                return second ? form.Spot==PairSpot.SecondGroup :
                    form.Spot==PairSpot.Group || form.Spot==PairSpot.Both;
            }
        }
        private sealed class Secret : PasswordBoxAutomationPeer
        {
            private readonly Group form;
            internal Secret(Group g) : base(g.Secret) { form=g; }
            protected override bool HasKeyboardFocusCore() { return form.Spot==PairSpot.Password; }
        }
        private readonly List<AutomationPeer> children=new List<AutomationPeer>();
        internal PairDocumentPeer(Group form) : base(form)
        {
            children.Add(new Login(form));
            if (form.Mode==Scene.PairStandard) children.Add(new Secret(form));
            else children.Add(new Host(form,false));
            if (form.SecondGroup!=null) children.Add(new Host(form,true));
        }
        protected override AutomationControlType GetAutomationControlTypeCore()
        {
            return AutomationControlType.Document;
        }
        protected override List<AutomationPeer> GetChildrenCore() { return children; }
    }

    internal sealed partial class Lab
    {
        private PairFrame Observe(PairPolicy policy, PairSpot spot, PairState expected)
        {
            Require(Local(delegate {
                if (!ui.Current(source) || ui.Handle!=window) return false;
                source.Spot=spot;
                return true;
            }));
            PairFrame previous=null;
            for (int sample=0; sample<2; sample++) {
                PairGap gap;
                var frame=PairReader.Read(self,window,delegate { return self.Live; },out gap);
                var state=policy.Observe(frame);
                if (gap!=PairGap.None || expected!=state)
                    Console.WriteLine("  spot={0} gap={1} state={2}",spot,gap,state);
                Require(gap==PairGap.None && frame!=null && frame.Stable && state==expected &&
                    frame.Window.Root==window && frame.Window.Pid==self.Process.Id &&
                    frame.Document!=null && frame.Edit!=null && frame.Edit.Password==false &&
                    frame.RootFocused==(spot==PairSpot.Edit) &&
                    (previous==null || frame.Same(previous)) &&
                    Local(delegate { return ui.Current(source); }));
                previous=frame;
            }
            if (expected==PairState.Unknown || expected==PairState.Conflict)
                Require(!policy.Stable && policy.Steps==0 && !policy.Repeated);
            else Require(policy.Stable);
            // Separate local vault check. The reader and state machine have
            // no selection API. Only the original two-account case writes.
            if (expected!=PairState.Password) Denied(Read());
            return previous;
        }

        private static string Bit(bool? value)
        {
            return value.HasValue ? (value.Value ? "yes" : "no") : "unknown";
        }

        private static string Profile(PairFrame frame)
        {
            var target=frame.Group ?? frame.PasswordEdit;
            return String.Format("focusable={0} protected={1} legacy={2} value={3} text={4} textEdit={5}",
                Bit(target.Focusable),Bit(target.Password),Bit(target.Legacy),Bit(target.ValueOffered),
                Bit(frame.TextOffered),Bit(frame.TextEditOffered));
        }

        private static bool SameGroupEvidence(PairFrame a, PairFrame b)
        {
            var x=a.Group;
            var y=b.Group;
            return x!=null && y!=null && x.Kind==y.Kind && x.Focused==y.Focused &&
                x.Hidden==y.Hidden && x.Focusable==y.Focusable && x.Enabled==y.Enabled &&
                x.Password==y.Password && x.Legacy==y.Legacy && x.LegacySupported==y.LegacySupported &&
                x.ValueOffered==y.ValueOffered && x.ReadOnly==y.ReadOnly && a.LegacyRole==b.LegacyRole &&
                a.TextOffered==b.TextOffered && a.TextEditOffered==b.TextEditOffered &&
                a.RootFocused==b.RootFocused && a.OtherFocused==b.OtherFocused && a.Limited==b.Limited;
        }

        private PairFrame Cycle(Scene scene)
        {
            Load(scene);
            bool standard=scene==Scene.PairStandard;
            var policy=new PairPolicy();
            PairFrame first=null, other=null;
            for (int step=1;step<=4;step++) {
                bool login=step%2==1;
                var f=Observe(policy,login ? PairSpot.Edit : standard ? PairSpot.Password : PairSpot.Group,
                    login ? PairState.Edit : standard ? PairState.Password : PairState.Group);
                Require(policy.Steps==step && policy.Repeated==(step==4) &&
                    (first==null || f.SameForm(first)));
                if (standard) Require(f.PasswordEdit!=null && f.PasswordEdit.Password==true &&
                    f.PasswordEdit.Focused==!login && f.Group==null);
                else Require(f.PasswordEdit==null && (login ? f.Group==null :
                    f.Group!=null && f.Group.Password==false && f.Group.Legacy!=true));
                if (login) {
                    Require(first==null || f.Same(first));
                    first=f;
                } else {
                    Require(other==null || f.Same(other));
                    other=f;
                }
            }
            Console.WriteLine("  repeated={0} steps={1} second={2} {3}",policy.Repeated,
                policy.Steps,standard ? "Password" : "Group",Profile(other));
            return other;
        }

        private void Interrupted(PairSpot interrupt)
        {
            Load(Scene.PairUnmarked);
            var policy=new PairPolicy();
            var before=Observe(policy,PairSpot.Edit,PairState.Edit);
            Observe(policy,PairSpot.Group,PairState.Group);
            Require(policy.Steps==2);
            Observe(policy,interrupt,interrupt==PairSpot.None ? PairState.Unknown : PairState.Conflict);
            var again=Observe(policy,PairSpot.Edit,PairState.Edit);
            Observe(policy,PairSpot.Group,PairState.Group);
            Require(before.Same(again) && policy.Steps==2 && !policy.Repeated);
        }

        private void NewDocument()
        {
            var policy=new PairPolicy();
            Load(Scene.PairUnmarked);
            Observe(policy,PairSpot.Edit,PairState.Edit);
            var old=Observe(policy,PairSpot.Group,PairState.Group);
            Require(policy.Steps==2);
            Load(Scene.PairUnmarked);
            Observe(policy,PairSpot.Edit,PairState.Edit);
            var changed=Observe(policy,PairSpot.Group,PairState.Group);
            Require(old.Window.Equals(changed.Window) && !old.Document.SameNode(changed.Document) &&
                !old.Edit.SameNode(changed.Edit) && !old.Group.SameNode(changed.Group) &&
                policy.Steps==2 && !policy.Repeated);
        }

        private void DifferentGroup()
        {
            Load(Scene.PairTwoGroups);
            var policy=new PairPolicy();
            var login=Observe(policy,PairSpot.Edit,PairState.Edit);
            var first=Observe(policy,PairSpot.Group,PairState.Group);
            Require(login.Same(Observe(policy,PairSpot.Edit,PairState.Edit)) && policy.Steps==3);
            var second=Observe(policy,PairSpot.SecondGroup,PairState.Group);
            Require(first.SameForm(second) && !first.Group.SameNode(second.Group) &&
                SameGroupEvidence(first,second) && policy.Steps==1 && !policy.Repeated);
        }

        private void PairCases()
        {
            int changes=Local(delegate { return ui.Changes; });
            int selected=ui.Selections, released=ui.Releases, written=ui.Writes;
            PairFrame options=null;
            Case("ordinary options cycle",delegate { options=Cycle(Scene.PairOptions); });
            Case("unmarked proxy cycle",delegate {
                var proxy=Cycle(Scene.PairUnmarked);
                Require(options!=null && SameGroupEvidence(options,proxy));
            });
            Case("hidden password child leaves group evidence unchanged",delegate {
                var hidden=Cycle(Scene.PairHidden);
                var c=Read();
                Require(options!=null && SameGroupEvidence(options,hidden) &&
                    c.Hidden==1 && c.Edits==1 && c.Passwords==0 && c.Group!=null &&
                    c.Group.Kind==GroupKind.NoCandidate && c.Group.Hidden>0 &&
                    c.Group.Hidden==c.Group.Total && c.Group.Password==0);
                Denied(c);
                Console.WriteLine("  hiddenFields={0} hiddenGroupNodes={1} visiblePasswords={2}",
                    c.Hidden,c.Group.Hidden,c.Passwords);
            });
            Case("visible standard password cycle",delegate { Cycle(Scene.PairStandard); });
            Case("dual focus breaks cycle",delegate { Interrupted(PairSpot.Both); });
            Case("absent focus breaks cycle",delegate { Interrupted(PairSpot.None); });
            Case("document replacement breaks cycle",NewDocument);
            Case("different group in same document breaks cycle",DifferentGroup);
            Case("observation does not release or write",delegate {
                Require(Local(delegate { return ui.Untouched(changes) && selected==ui.Selections &&
                    written==ui.Writes && released==ui.Releases; }));
            });
        }
    }
}
