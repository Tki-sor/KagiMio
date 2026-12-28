using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace FieldObserver
{
    // Test-only identity. No command line, external PID or HWND can select a
    // target. NativeMetadata validates this process and the fixture HWND again.
    internal sealed class Identity : IDisposable
    {
        public readonly Process Process=System.Diagnostics.Process.GetCurrentProcess();
        public bool Live { get { return !Process.HasExited; } }
        public bool SameFamily(Identity other) { return ReferenceEquals(this,other); }
        public void Dispose() { Process.Dispose(); }
    }

    internal sealed partial class Lab
    {
        private readonly Fixture ui;
        private readonly Identity self;
        private readonly IntPtr window;
        private Group source;
        private string stage;
        private int attempted, passed;

        private Lab(Fixture ui, Identity self)
        {
            this.ui=ui;
            this.self=self;
            window=ui.Handle;
        }

        private T Local<T>(Func<T> action)
        {
            return ui.Dispatcher.Invoke(action,DispatcherPriority.ApplicationIdle);
        }

        private void Load(Scene mode)
        {
            source=Local(delegate { return ui.Reset(mode); });
        }

        private Counts Read()
        {
            Require(Local(delegate { return ui.Current(source) && ui.Handle==window; }));
            var sample=NativeMetadata.Read(self,new[] { self },window,true);
            Require(sample!=null && sample.Shape!=null && sample.Shape.Stable &&
                    Local(delegate { return ui.Current(source); }));
            return sample;
        }

        private static void Require(bool condition)
        {
            if (!condition) throw new InvalidOperationException();
        }

        // This narrow condition is solely for the in-memory local fixture.
        // A matched structure alone is never a real-app filling permission.
        private static bool Eligible(Counts c)
        {
            return c.Result==Finding.PossiblePair && c.Fields==2 && c.Edits==2 &&
                c.Passwords==1 && c.Ordinary==1 && c.Focused==1 && c.FocusedPasswords==1 &&
                c.Hidden==0 && c.PeerFields==0 && c.HasChildren && c.Shape.Stable &&
                c.Shape.Kind==ShapeKind.SingleEdit && c.Shape.Total==1 &&
                c.Shape.Edits==1 && c.Shape.Password==1 && c.Shape.Unknown==0 &&
                c.Focus==FocusEvidence.Password && c.Key!=null && c.Key.Complete;
        }

        private Fixture.Choice Select(Counts observation, int index)
        {
            return !Eligible(observation) ? null :
                Local(delegate { return ui.Select(source,index); });
        }

        private bool Apply(Counts original, Fixture.Choice choice)
        {
            if (choice==null) return false;
            var now=Read();
            bool verified=Eligible(original) && Eligible(now) && original.Key.Same(now.Key);
            return Local(delegate { return ui.Apply(choice,verified); });
        }

        private void Negative(Scene mode, ShapeKind kind, FocusEvidence focus,
                              int total, int edits, int marked)
        {
            Load(mode);
            var c=Read();
            Console.WriteLine("  {0} focus={1} nodes={2} edits={3} marked={4}",
                c.Shape.Kind,c.Focus,c.Shape.Total,c.Shape.Edits,c.Shape.Password);
            Require(c.Shape.Kind==kind && c.Focus==focus && c.Shape.Total==total &&
                    c.Shape.Edits==edits && c.Shape.Password==marked);
            if (mode==Scene.Plain) Require(c.Result==Finding.PossiblePair);
            if (mode==Scene.Unmarked) Require(c.Passwords==0 && c.Edits==2);
            if (kind==ShapeKind.AncestorEdit || mode==Scene.UserAndSideGroup)
                Require(c.Shape.Roles[(int)NodeRole.Group]==1);
            if (mode==Scene.Document) Require(c.Shape.Roles[(int)NodeRole.Document]==1 &&
                c.Documents==1 && c.Fields==1 && c.Edits==1 && c.Ordinary==1 && c.Passwords==0 &&
                c.Shape.Unmarked==1 && c.Shape.Legacy==0 && c.Shape.Password==0);
            if (mode==Scene.UserAndSibling || mode==Scene.Host || mode==Scene.MarkedHost)
                Require(c.Shape.Roles[(int)NodeRole.Button]==1);
            Denied(c);
            if (mode==Scene.Document)
                Console.WriteLine("  ordinary=1 passwordFields=0 selected=0 releases=0 writes=0");
        }

        private void Denied(Counts c)
        {
            int before=Local(delegate { return ui.Changes; });
            int selected=ui.Selections, writes=ui.Writes, released=ui.Releases;
            Require(!Eligible(c) && Select(c,0)==null && Select(c,1)==null);
            Require(Local(delegate { return ui.Untouched(before) && ui.Selections==selected &&
                ui.Writes==writes && ui.Releases==released; }));
        }

        // WPF publishes a known visibility bit for its root. Recreate the
        // missing-property case separately without altering a UIA result.
        // IDs below are synthetic and never passed to a Windows API.
        private static FocusFrame MissingRootFrame()
        {
            var frame=new FocusFrame(1);
            var root=new FocusKey {
                Pid=1, Started=1, Runtime=new[] { 10 }, Kind=50032, IsRoot=true,
                Focused=true, Hidden=null, Legacy=null, Password=false, ValueOffered=null
            };
            var document=new FocusKey {
                Pid=1, Started=1, Runtime=new[] { 11 }, Kind=50030, Hidden=false
            };
            var edit=new FocusKey {
                Pid=1, Started=1, Runtime=new[] { 12 }, Kind=50004, Focused=true,
                Focusable=true, Enabled=true, Hidden=false, Legacy=false, Password=false,
                ValueOffered=true, ReadOnly=false
            };
            frame.Nodes.Add(root);
            frame.Nodes.Add(edit);
            frame.Path=new System.Collections.Generic.List<FocusKey> { document, root };
            return frame;
        }

        private void MissingRoot()
        {
            var middle=MissingRootFrame();
            var shape=FocusShape.Evaluate(MissingRootFrame(),middle,MissingRootFrame());
            Require(shape.Stable && shape.Kind==ShapeKind.Unknown &&
                shape.Total==2 && shape.Edits==1 && shape.Roles[(int)NodeRole.Root]==1 &&
                shape.UnknownVisibility==1 && shape.Unknown==1 && shape.LegacyUnknown==1 &&
                shape.Unmarked==1 && shape.Legacy==0 && shape.Password==0 &&
                shape.HostValue==0 && shape.HostWritable==0 && shape.HostCapabilityUnknown==1);
            var synthetic=new Counts { Shape=shape, HasChildren=true, Focus=FocusEvidence.Unknown };
            synthetic.Document(false);
            foreach (var node in middle.Nodes)
                synthetic.Add(node.Hidden,node.Password,node.Focusable,node.Focused,node.Enabled,
                    node.ValueOffered,node.ReadOnly,node.Kind==50004,node.Legacy);
            Require(synthetic.Fields==1 && synthetic.Ordinary==1 && synthetic.Edits==1 &&
                synthetic.Focused==1 && synthetic.Uncertain==0 && synthetic.Passwords==0 &&
                synthetic.UnknownVisibility==0 && synthetic.LegacyUnknown==0);
            Denied(synthetic);
            Console.WriteLine("  synthetic root visibility/legacy unknown: {0} ordinary=1 marked=0",
                shape.Kind);
        }

        private void OfflineRegression(Scene mode)
        {
            Load(mode);
            var actual=Read();
            var shape=actual.Shape;
            Console.WriteLine("  WPF {0} nodes={1} root={2} group={3} edits={4} unknownVisibility={5} unknownProtection={6} unknownHostCapability={7}",
                shape.Kind,shape.Total,shape.Roles[(int)NodeRole.Root],shape.Roles[(int)NodeRole.Group],
                shape.Edits,shape.UnknownVisibility,shape.Unknown,shape.HostCapabilityUnknown);
            Require(actual.Documents==1 && actual.Fields==1 && actual.Ordinary==1 && actual.Edits==1 &&
                actual.Passwords==0 && actual.UnknownVisibility==0 && actual.LegacyUnknown==0 &&
                actual.Uncertain==0 && shape.Password==0 && shape.Legacy==0 &&
                shape.HostValue==0 && shape.HostWritable==0 && shape.HostCapabilityUnknown==1);
            if (mode==Scene.RootEdit) {
                Require(shape.Total==2 && shape.Edits==1 && shape.Roles[(int)NodeRole.Root]==1 &&
                    shape.Kind==ShapeKind.AncestorEdit && actual.Focus==FocusEvidence.Ambiguous);
                MissingRoot();
            }
            else {
                Require(shape.Total==1 && shape.Edits==0 && shape.Roles[(int)NodeRole.Group]==1 &&
                    shape.Kind==ShapeKind.HostOnly && shape.Unmarked==1 && shape.Unknown==0 &&
                    shape.UnknownVisibility==0 && actual.Focus==FocusEvidence.NonField);
            }
            Denied(actual);
            Console.WriteLine("  documents=1 ordinary=1 passwordFields=0 selected=0 releases=0 writes=0");
        }

        private void Positive()
        {
            Load(Scene.Password);
            int writes=ui.Writes;
            int selections=ui.Selections;
            for (int index=0;index<2;index++) {
                var first=Read();
                Console.WriteLine("  {0} focus={1} fields={2} marked={3}",first.Shape.Kind,first.Focus,
                                  first.Edits,first.Passwords);
                var selection=Select(first,index);
                Require(selection!=null && selection.Index==index && Apply(first,selection));
                int changes=Local(delegate { return ui.Changes; });
                Require(!Apply(first,selection));
                Require(Local(delegate { return ui.Untouched(changes) &&
                    ui.Writes==writes+index+1 && ui.Selections==selections+index+1; }));
                Console.WriteLine("  choice={0} verified=True replay=False",index+1);
            }
        }

        private void Replaced()
        {
            Load(Scene.Password);
            var first=Read();
            Require(Select(first,-1)==null && Select(first,2)==null);
            var selection=Select(first,0);
            Require(selection!=null);
            int writes=ui.Writes;
            Load(Scene.Password);
            int changes=Local(delegate { return ui.Changes; });
            var next=Read();
            Require(Eligible(next) && !first.Key.SameNode(next.Key));
            Require(!Apply(first,selection) && selection.Used);
            Require(Local(delegate { return ui.Untouched(changes) && ui.Writes==writes; }));
        }

        private void Case(string label, Action test)
        {
            attempted++;
            stage=label;
            try {
                test();
                passed++;
                Console.WriteLine("PASS {0}",label);
            }
            catch (Exception ex) {
                Console.WriteLine("FAIL {0} ({1})",stage,ex.GetType().Name);
            }
        }

        private int Run()
        {
            Console.WriteLine("Offline WPF / UIA. Focus flags simulated by peers. All writes local to this form.");
            Case("standard pair without focus",delegate {
                Negative(Scene.Plain,ShapeKind.None,FocusEvidence.Absent,0,0,0); });
            Case("user and parent",delegate {
                Negative(Scene.UserAndParent,ShapeKind.AncestorEdit,FocusEvidence.Ambiguous,2,1,0); });
            Case("password and parent",delegate {
                Negative(Scene.PasswordAndParent,ShapeKind.AncestorEdit,FocusEvidence.Ambiguous,2,1,1); });
            Case("two focused edits",delegate {
                Negative(Scene.TwoEdits,ShapeKind.Conflict,FocusEvidence.Ambiguous,2,2,1); });
            Case("edit and sibling button",delegate {
                Negative(Scene.UserAndSibling,ShapeKind.Conflict,FocusEvidence.Ambiguous,2,1,0); });
            Case("edit and unrelated sibling group",delegate {
                Negative(Scene.UserAndSideGroup,ShapeKind.Conflict,FocusEvidence.Ambiguous,2,1,0); });
            Case("unmarked document host",delegate {
                Negative(Scene.Document,ShapeKind.HostOnly,FocusEvidence.Document,1,0,0); });
            Case("button only",delegate {
                Negative(Scene.Host,ShapeKind.HostOnly,FocusEvidence.NonField,1,0,0); });
            Case("marked button",delegate {
                Negative(Scene.MarkedHost,ShapeKind.HostOnly,FocusEvidence.MarkedNonEdit,1,0,1); });
            Case("two edits without password",delegate {
                Negative(Scene.Unmarked,ShapeKind.SingleEdit,FocusEvidence.UnmarkedEdit,1,1,0); });
            Case("unmarked focused edit",delegate {
                Negative(Scene.UserOnly,ShapeKind.SingleEdit,FocusEvidence.UnmarkedEdit,1,1,0); });
            Case("local root and edit regression",delegate { OfflineRegression(Scene.RootEdit); });
            Case("local group host regression",delegate { OfflineRegression(Scene.GroupHost); });
            GroupCases();
            PairCases();
            ProbeCases();
            Case("replaced controls and invalid choices",Replaced);
            Case("two local choices and replay rejection",Positive);
            Console.WriteLine("RESULT {0}/{1} pairedWrites={2} releases={3}",passed,attempted,ui.Writes,ui.Releases);
            return passed==attempted && ui.Writes==2 && ui.Releases==2 && ui.Selections==3 ? 0 : 1;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length!=0) return 2;
            using (var self=new Identity()) {
                var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                var ui=new Fixture();
                ui.Show();
                var lab=new Lab(ui,self);
                var timeout=new DispatcherTimer { Interval=TimeSpan.FromSeconds(45) };
                timeout.Tick+=delegate { timeout.Stop(); Console.WriteLine("FAIL timeout"); app.Shutdown(1); };
                var worker=new Thread(delegate() {
                    int result=1;
                    try { result=lab.Run(); }
                    catch (Exception) { Console.WriteLine("FAIL test unavailable"); }
                    app.Dispatcher.BeginInvoke(new Action(delegate { app.Shutdown(result); }));
                }) { IsBackground=true };
                worker.SetApartmentState(ApartmentState.MTA);
                timeout.Start();
                worker.Start();
                return app.Run();
            }
        }
    }
}
