using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;

namespace FieldObserver
{
    internal enum Scene {
        Plain, Password, UserAndParent, PasswordAndParent, TwoEdits, UserAndSibling,
        Host, MarkedHost, Unmarked, UserOnly, UserAndSideGroup, Document, RootEdit, GroupHost,
        GroupPassword, GroupNested, GroupSibling, GroupTwo, GroupMixed, GroupHidden, GroupOrdinary,
        GroupEmpty, GroupMarkedButton, GroupOversize,
        PairOptions, PairUnmarked, PairStandard, PairTwoGroups, PairHidden,
        ProbeDeepPassword, ProbeDeepEmpty, ProbeNonControlPassword, ProbeSearchBox, ProbeOptionGroup
    }

    internal sealed class NonControlPasswordBoxPeer : PasswordBoxAutomationPeer
    {
        internal NonControlPasswordBoxPeer(PasswordBox owner) : base(owner) {}
        protected override bool IsControlElementCore() { return false; }
        protected override bool HasKeyboardFocusCore() { return false; }
    }

    internal sealed class DeepProbeGroup : GroupBox
    {
        private readonly bool reportedFocus;
        internal readonly bool NonControlLeaf;
        internal readonly Control InnerChild;

        private static ControlTemplate BareTemplate()
        {
            var template = new ControlTemplate(typeof(GroupBox));
            template.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
            return template;
        }

        internal DeepProbeGroup(bool focused, Control innerChild, bool nonControlLeaf)
        {
            reportedFocus = focused;
            InnerChild = innerChild;
            NonControlLeaf = nonControlLeaf;
            Padding = new Thickness(0);
            Margin = new Thickness(0);
            BorderThickness = new Thickness(0);
            Template = BareTemplate();
            Content = innerChild;
        }

        internal static DeepProbeGroup BuildNested(int nestedLevels, bool withPassword)
        {
            Control leaf = withPassword ? (Control)new PasswordBox { Height = 24 } : null;
            Control current = leaf;
            for (int i = 0; i < nestedLevels; i++) {
                current = new DeepProbeGroup(false, current, false);
            }
            return new DeepProbeGroup(true, current, false);
        }

        internal void CountChanges(Action edit, Action password)
        {
            if (InnerChild is PasswordBox)
                ((PasswordBox)InnerChild).PasswordChanged += delegate { password(); };
            else if (InnerChild is TextBox)
                ((TextBox)InnerChild).TextChanged += delegate { edit(); };
            else if (InnerChild is DeepProbeGroup)
                ((DeepProbeGroup)InnerChild).CountChanges(edit, password);
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new DeepProbeGroupPeer(this, reportedFocus);
        }
    }

    internal sealed class DeepProbeGroupPeer : GroupBoxAutomationPeer
    {
        private readonly bool reportedFocus;
        private readonly List<AutomationPeer> children = new List<AutomationPeer>();

        internal DeepProbeGroupPeer(DeepProbeGroup owner, bool focused) : base(owner)
        {
            reportedFocus = focused;
            if (owner.InnerChild != null) {
                if (owner.NonControlLeaf && owner.InnerChild is PasswordBox) {
                    children.Add(new NonControlPasswordBoxPeer((PasswordBox)owner.InnerChild));
                } else {
                    var peer = UIElementAutomationPeer.CreatePeerForElement(owner.InnerChild);
                    if (peer != null) children.Add(peer);
                }
            }
        }

        protected override bool HasKeyboardFocusCore() { return reportedFocus; }
        protected override List<AutomationPeer> GetChildrenCore() { return children; }
    }

    // All controls are real WPF controls. Only the reported focus bits (and
    // the deliberately marked non-edit negative) differ from normal providers.
    internal sealed class Group : GroupBox
    {
        public readonly Scene Mode;
        public readonly TextBox User = new TextBox();
        public readonly TextBox Other;
        public readonly PasswordBox Secret;
        public readonly Button Side = new Button { Content = "仅测试 / Offline" };
        public readonly GroupBox SideGroup;
        public readonly GroupBox SecondGroup;
        public readonly ProbeGroup Probe;
        public readonly DeepProbeGroup DeepProbe;
        public PairSpot Spot { get; set; }

        internal static bool IsProbeScene(Scene mode)
        {
            return mode >= Scene.ProbeDeepPassword && mode <= Scene.ProbeOptionGroup;
        }

        internal Group(Scene mode)
        {
            Mode=mode;
            Header="KagiMio · 本地空白表单";
            var stack=new StackPanel { Margin=new Thickness(8) };
            stack.Children.Add(User);
            if (IsProbeScene(mode)) {
                if (mode==Scene.ProbeDeepPassword) {
                    DeepProbe=DeepProbeGroup.BuildNested(4,true);
                    stack.Children.Add(DeepProbe);
                }
                else if (mode==Scene.ProbeDeepEmpty) {
                    DeepProbe=DeepProbeGroup.BuildNested(4,false);
                    stack.Children.Add(DeepProbe);
                }
                else if (mode==Scene.ProbeNonControlPassword) {
                    DeepProbe=new DeepProbeGroup(true,new PasswordBox { Height=24 },true);
                    stack.Children.Add(DeepProbe);
                }
                else if (mode==Scene.ProbeOptionGroup) {
                    SideGroup=new GroupBox { Focusable=true, Header="普通选项",
                        Content=new RadioButton { Content="仅测试选项", Height=20 } };
                    stack.Children.Add(SideGroup);
                }
                foreach (Control c in stack.Children) {
                    c.Height=c==DeepProbe ? 60 : c==SideGroup ? 54 : 26;
                    c.Margin=new Thickness(0,3,0,3);
                }
                Content=stack;
                return;
            }
            if (mode==Scene.PairOptions || mode==Scene.PairUnmarked ||
                mode==Scene.PairTwoGroups || mode==Scene.PairHidden) {
                SideGroup=new GroupBox { Focusable=true,
                    Header=mode==Scene.PairOptions ? "普通选项" : "模拟密码区" };
                if (mode==Scene.PairTwoGroups)
                    SecondGroup=new GroupBox { Focusable=true, Header="模拟密码区" };
                if (mode==Scene.PairHidden) {
                    Secret=new PasswordBox { Visibility=Visibility.Hidden };
                    SideGroup.Content=Secret;
                }
            }
            else if (ProbeGroup.IsCase(mode)) {
                if (mode==Scene.GroupSibling) {
                    Secret=new PasswordBox();
                    stack.Children.Add(Secret);
                }
                Probe=new ProbeGroup(mode);
            }
            else if (mode==Scene.Unmarked) {
                Other=new TextBox();
                stack.Children.Add(Other);
            }
            else if (mode!=Scene.Document && mode!=Scene.RootEdit && mode!=Scene.GroupHost) {
                Secret=new PasswordBox();
                stack.Children.Add(Secret);
            }
            if (SideGroup!=null) stack.Children.Add(SideGroup);
            else if (Probe!=null) stack.Children.Add(Probe);
            else if (mode==Scene.UserAndSideGroup || mode==Scene.GroupHost) {
                SideGroup=new GroupBox();
                stack.Children.Add(SideGroup);
            }
            else if (mode!=Scene.PairStandard) stack.Children.Add(Side);
            if (SecondGroup!=null) stack.Children.Add(SecondGroup);
            foreach (Control c in stack.Children) {
                c.Height=(c==Probe && mode!=Scene.GroupSibling) ||
                    (c==SideGroup && mode==Scene.PairHidden) ? 68 : 28;
                c.Margin=new Thickness(0,4,0,4);
            }
            Content=stack;
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            if (Mode==Scene.PairOptions || Mode==Scene.PairUnmarked ||
                Mode==Scene.PairStandard || Mode==Scene.PairTwoGroups || Mode==Scene.PairHidden)
                return new PairDocumentPeer(this);
            return Mode==Scene.Plain ? base.OnCreateAutomationPeer() : new GroupPeer(this);
        }
    }

    internal sealed class LoginPeer : TextBoxAutomationPeer
    {
        private readonly bool reported;
        public LoginPeer(TextBox source, bool reportedFocus) : base(source) { reported=reportedFocus; }
        protected override bool HasKeyboardFocusCore() { return reported; }
    }

    internal sealed class SecretPeer : PasswordBoxAutomationPeer
    {
        private readonly Scene mode;
        public SecretPeer(PasswordBox source, Scene mode) : base(source) { this.mode=mode; }
        protected override bool HasKeyboardFocusCore()
        {
            return mode==Scene.Password || mode==Scene.PasswordAndParent || mode==Scene.TwoEdits;
        }
    }

    internal sealed class SideGroupPeer : GroupBoxAutomationPeer
    {
        public SideGroupPeer(GroupBox source) : base(source) {}
        protected override bool HasKeyboardFocusCore() { return true; }
    }

    internal sealed class SidePeer : ButtonAutomationPeer
    {
        private readonly Scene mode;
        public SidePeer(Button source, Scene mode) : base(source) { this.mode=mode; }
        protected override bool HasKeyboardFocusCore()
        {
            return mode==Scene.UserAndSibling || mode==Scene.Host || mode==Scene.MarkedHost;
        }
        protected override bool IsPasswordCore()
        {
            return mode==Scene.MarkedHost || mode==Scene.GroupMarkedButton;
        }
    }

    internal sealed class GroupPeer : GroupBoxAutomationPeer
    {
        private readonly Scene mode;
        private readonly List<AutomationPeer> children;
        public GroupPeer(Group g) : base(g)
        {
            mode=g.Mode;
            children=new List<AutomationPeer>();
            children.Add(new LoginPeer(g.User,mode==Scene.UserAndParent || mode==Scene.TwoEdits ||
                mode==Scene.UserAndSibling || mode==Scene.UserAndSideGroup || mode==Scene.UserOnly ||
                mode==Scene.RootEdit || mode==Scene.ProbeSearchBox));
            if (g.Secret!=null) children.Add(new SecretPeer(g.Secret,mode));
            if (g.Other!=null) children.Add(new LoginPeer(g.Other,true));
            if (g.DeepProbe!=null) {
                var deepPeer=UIElementAutomationPeer.CreatePeerForElement(g.DeepProbe);
                if (deepPeer!=null) children.Add(deepPeer);
            }
            else if (g.Probe!=null) children.Add(new ProbeGroupPeer(g.Probe,true));
            else if (g.SideGroup!=null) children.Add(new SideGroupPeer(g.SideGroup));
            else if (mode!=Scene.ProbeSearchBox) children.Add(new SidePeer(g.Side,mode));
        }
        protected override bool HasKeyboardFocusCore()
        {
            return mode==Scene.UserAndParent || mode==Scene.PasswordAndParent || mode==Scene.Document;
        }
        protected override AutomationControlType GetAutomationControlTypeCore()
        {
            return mode==Scene.Document || mode==Scene.RootEdit || mode==Scene.GroupHost ||
                ProbeGroup.IsCase(mode) || Group.IsProbeScene(mode)
                ? AutomationControlType.Document : base.GetAutomationControlTypeCore();
        }
        protected override List<AutomationPeer> GetChildrenCore() { return children; }
    }

    internal sealed class Fixture : Window
    {
        private sealed class RootPeer : WindowAutomationPeer
        {
            public RootPeer(Fixture form) : base(form) {}
            protected override bool HasKeyboardFocusCore()
            {
                var group=((Fixture)Owner).view;
                return group!=null && (group.Mode==Scene.RootEdit || group.Spot==PairSpot.Edit);
            }
        }

        protected override AutomationPeer OnCreateAutomationPeer() { return new RootPeer(this); }

        // The sole destination of the single-use selection. A replacement view
        // cannot consume a prior view's authorization, even on the same HWND.
        internal sealed class Choice
        {
            internal readonly Group Source;
            internal readonly int Index;
            internal bool Used;
            internal Choice(Group source, int index) { Source=source; Index=index; }
        }

        private Group view;
        private bool activated;
        private int userChanges, secretChanges;
        public int Writes { get; private set; }
        public int Selections { get; private set; }
        public int Releases { get; private set; }
        public IntPtr Handle { get; private set; }

        internal Fixture()
        {
            ShowActivated=false;
            ShowInTaskbar=false;
            WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;
            Width=252; Height=174;
            WindowStartupLocation=WindowStartupLocation.Manual;
            Left=SystemParameters.WorkArea.Right-Width-12;
            Top=SystemParameters.WorkArea.Bottom-Height-12;
            Padding=new Thickness(6);
            Activated+=delegate { activated=true; };
            SourceInitialized+=delegate {
                Handle=new WindowInteropHelper(this).Handle;
                HwndSource.FromHwnd(Handle).AddHook(IgnoreClick);
            };
            Reset(Scene.Plain);
        }

        private static IntPtr IgnoreClick(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg!=0x0021) return IntPtr.Zero;
            handled=true;
            return new IntPtr(4); // MA_NOACTIVATEANDEAT
        }

        internal Group Reset(Scene mode)
        {
            VerifyAccess();
            view=new Group(mode);
            view.User.TextChanged+=delegate { userChanges++; };
            if (view.Other!=null) view.Other.TextChanged+=delegate { userChanges++; };
            if (view.Secret!=null) view.Secret.PasswordChanged+=delegate { secretChanges++; };
            if (view.Probe!=null)
                view.Probe.CountChanges(delegate { userChanges++; },delegate { secretChanges++; });
            if (view.DeepProbe!=null)
                view.DeepProbe.CountChanges(delegate { userChanges++; },delegate { secretChanges++; });
            Content=view;
            UpdateLayout();
            return view;
        }

        internal bool Current(Group source)
        {
            VerifyAccess();
            return !activated && !IsActive && IsVisible && source==view && Content==view &&
                view.IsVisible && Handle!=IntPtr.Zero && new WindowInteropHelper(this).Handle==Handle;
        }

        internal Choice Select(Group source, int index)
        {
            if (!Current(source) || index<0 || index>=2 || source.Mode!=Scene.Password) return null;
            Selections++;
            return new Choice(source,index);
        }

        internal bool Apply(Choice choice, bool verified)
        {
            VerifyAccess();
            if (choice==null || choice.Used) return false;
            choice.Used=true;
            if (!verified || !Current(choice.Source) || view.Mode!=Scene.Password ||
                view.Secret==null || !view.Secret.IsVisible || !view.User.IsVisible) return false;
            int previousUsers=userChanges, previousSecrets=secretChanges;
            var item=LocalVault.Entry(choice.Index);
            Releases++;
            try {
                view.User.Text=item.Item1;
                view.Secret.Password=item.Item2;
                Writes++;
                // Only this sample inspects its own generated data. Nothing is
                // sent to the reader. Clear before returning to the dispatcher.
                return userChanges==previousUsers+1 && secretChanges==previousSecrets+1 &&
                    view.User.Text==item.Item1 && view.Secret.Password==item.Item2;
            }
            finally {
                view.User.Clear();
                view.Secret.Clear();
            }
        }

        internal bool Untouched(int changes)
        {
            return Current(view) && userChanges+secretChanges==changes;
        }
        internal int Changes { get { return userChanges+secretChanges; } }

        private static class LocalVault
        {
            // No arguments, files, real identities, stores or services.
            internal static Tuple<string,string> Entry(int i)
            {
                if (i==0) return Tuple.Create("one@example.invalid","Local!Entry01");
                if (i==1) return Tuple.Create("two@example.invalid","Only!Example0002");
                throw new ArgumentOutOfRangeException();
            }
        }
    }
}
