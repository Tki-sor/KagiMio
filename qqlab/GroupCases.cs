using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace FieldObserver
{
    // The visual tree and the UIA tree have the same children. Only this
    // group's peer claims focus, including in the nested password case.
    internal sealed class ProbeGroup : GroupBox
    {
        internal readonly Panel Items;

        internal static bool IsCase(Scene mode)
        {
            return mode>=Scene.GroupPassword && mode<=Scene.GroupOversize;
        }

        internal ProbeGroup(Scene mode)
        {
            Padding=new Thickness(0);
            Items=mode==Scene.GroupOversize
                ? (Panel)new System.Windows.Controls.Primitives.UniformGrid { Columns=13 }
                : new StackPanel();
            switch (mode) {
                case Scene.GroupPassword:
                    Items.Children.Add(new PasswordBox());
                    break;
                case Scene.GroupNested:
                    Items.Children.Add(new ProbeGroup(Scene.GroupPassword));
                    break;
                case Scene.GroupTwo:
                    Items.Children.Add(new PasswordBox());
                    Items.Children.Add(new PasswordBox());
                    break;
                case Scene.GroupMixed:
                    Items.Children.Add(new TextBox());
                    Items.Children.Add(new PasswordBox());
                    break;
                case Scene.GroupOrdinary:
                    Items.Children.Add(new TextBox());
                    break;
                case Scene.GroupHidden:
                    Items.Children.Add(new PasswordBox { Visibility=Visibility.Hidden });
                    break;
                case Scene.GroupMarkedButton:
                    Items.Children.Add(new Button());
                    break;
                case Scene.GroupOversize:
                    for (int i=0;i<=GroupFrame.MaxNodes;i++) Items.Children.Add(new Button());
                    break;
                case Scene.GroupSibling:
                case Scene.GroupEmpty:
                    break;
                default: throw new InvalidOperationException();
            }
            if (mode!=Scene.GroupOversize)
                foreach (Control item in Items.Children) item.Height=item is ProbeGroup ? 48 : 22;
            Content=Items;
        }

        internal void CountChanges(Action edit, Action password)
        {
            foreach (Control item in Items.Children) {
                if (item is TextBox) ((TextBox)item).TextChanged+=delegate { edit(); };
                if (item is PasswordBox) ((PasswordBox)item).PasswordChanged+=delegate { password(); };
                if (item is ProbeGroup) ((ProbeGroup)item).CountChanges(edit,password);
            }
        }
    }

    internal sealed class ProbeGroupPeer : GroupBoxAutomationPeer
    {
        private readonly bool reportedFocus;
        private readonly List<AutomationPeer> children=new List<AutomationPeer>();

        internal ProbeGroupPeer(ProbeGroup group, bool focused) : base(group)
        {
            reportedFocus=focused;
            foreach (Control item in group.Items.Children) {
                if (item is PasswordBox) children.Add(new PasswordBoxAutomationPeer((PasswordBox)item));
                else if (item is TextBox) children.Add(new TextBoxAutomationPeer((TextBox)item));
                else if (item is ProbeGroup) children.Add(new ProbeGroupPeer((ProbeGroup)item,false));
                else if (item is Button && group.Items.Children.Count==1)
                    children.Add(new SidePeer((Button)item,Scene.GroupMarkedButton));
                else if (item is Button) children.Add(new ButtonAutomationPeer((Button)item));
                else throw new InvalidOperationException();
            }
        }

        protected override bool HasKeyboardFocusCore() { return reportedFocus; }
        protected override List<AutomationPeer> GetChildrenCore() { return children; }
    }

    internal sealed partial class Lab
    {
        private void CheckGroup(Scene mode, GroupKind kind, int controls, int edits, int marked,
                                int outside=0)
        {
            Load(mode);
            var c=Read();
            Require(c.Shape.Kind==ShapeKind.HostOnly && c.Shape.Total==1 &&
                c.Shape.Roles[(int)NodeRole.Group]==1 && c.Shape.Edits==0 &&
                c.Focus==FocusEvidence.NonField && c.Focused==0 && c.FocusedPasswords==0 &&
                c.Documents==1 && c.Group!=null);
            var g=c.Group;
            Console.WriteLine("  {0} total={1} edit={2} marked={3} nonEdit={4} unfocused={5} " +
                "focused={6} hidden={7} unknown={8} outsideEdits={9} outsidePasswords={10} siblings={11} " +
                "issue={12} failed={13} mixed={14}",
                g.Kind,g.Total,g.Edits,g.Password,g.NonEdits,g.Unfocused,g.Focused,
                g.Hidden,g.Unknown,g.OutsideEdits,g.OutsidePasswords,g.Siblings,g.Issue,g.Failed,g.Mixed);
            Require(g.Kind==kind && g.Edits==edits && g.Password==marked && g.Focused==0);
            if (mode==Scene.GroupOversize) {
                Require(g.Issue==GroupIssue.NodeLimit && g.Step==GroupStep.Descendants &&
                    g.Failed==3 && !g.Mixed && g.Total==0 && g.Candidates==0 &&
                    Local(delegate { return source.Probe.Items.Children.Count==GroupFrame.MaxNodes+1; }));
                Console.WriteLine("  rejected at {0} for all three snapshots",g.Step);
            }
            else {
                // Raw WPF trees also expose template peers under each edit.
                // Preserve all counts without assuming one node per control.
                int visible=g.Total-g.Hidden;
                Require(g.Issue==GroupIssue.None && g.Failed==0 && !g.Mixed &&
                    g.Total>=controls && g.Legacy==0 && g.Unknown==0 &&
                    g.NonEdits==visible-edits && g.Unfocused==visible && g.FocusUnknown==0 &&
                    g.Candidates==(mode==Scene.GroupMarkedButton ? 1 : edits) &&
                    g.VisibilityUnknown==0 && g.OutsideUnknown==0 &&
                    g.OutsideEdits==1+outside && g.OutsidePasswords==outside && g.Siblings==1+outside &&
                    c.Edits==1+outside+edits && c.Passwords==outside+marked);
                if (controls==0) Require(g.Total==0);
                if (mode==Scene.GroupHidden) Require(g.Hidden>0 && visible==0);
                else Require(visible>=controls);
            }
            CheckLocal(mode,edits,marked);
            Denied(c);
        }

        // Offline-only entry point. The UIA subtree is the current WPF group.
        // Only the outer ancestor's missing visibility flag is simulated.
        private void CheckLocal(Scene mode, int edits, int marked)
        {
            int changes=Local(delegate { Require(ui.Current(source) && ui.Handle==window); return ui.Changes; });
            int selections=ui.Selections, releases=ui.Releases, writes=ui.Writes;
            var local=NativeMetadata.ReadLocalFixture(self,window);
            Require(Local(delegate { return ui.Current(source) && ui.Untouched(changes) &&
                ui.Selections==selections && ui.Releases==releases && ui.Writes==writes; }));
            if (mode==Scene.GroupSibling || mode==Scene.GroupEmpty) {
                Require(local==null);
                Console.WriteLine("  local: no first child, skipped");
                return;
            }
            Require(local!=null);
            Console.WriteLine("  local: valid={0} total={1} eligible={2} skipped={3} edit={4} marked={5} unknown={6}",
                local.Valid,local.Total,local.Eligible,local.Skipped,local.Edits,local.Password,local.Unknown);
            if (mode==Scene.GroupOversize) {
                Require(!local.Valid && local.Total==0 && local.Edits==0 && local.Password==0);
                return;
            }
            Require(local.Valid && local.Total>0 && local.Eligible+local.Skipped==local.Total &&
                local.Edits==edits && local.Roles[(int)LocalRole.Edit]==edits &&
                local.Password==marked && local.Unknown==0 && local.EditDepth==0);
            if (mode==Scene.GroupNested) Require(local.Roles[(int)LocalRole.Group]==1);
            if (mode==Scene.GroupMarkedButton) Require(local.Roles[(int)LocalRole.Button]==1);
            if (mode==Scene.GroupHidden) Require(local.Eligible==0 && local.Skipped>0);
            if (mode==Scene.GroupPassword || mode==Scene.GroupNested || mode==Scene.GroupOrdinary) {
                // The regular version has two visible edits. Temporarily hide
                // only our outer dummy input to check the single-ID match.
                try {
                    Local(delegate { source.User.Visibility=Visibility.Hidden; ui.UpdateLayout(); return true; });
                    var one=Read();
                    Require(one.Edits==1 && one.Passwords==marked && one.Focused==0);
                    var match=NativeMetadata.ReadLocalFixture(self,window);
                    int depth=mode==Scene.GroupNested ? 2 : 1;
                    Require(match!=null && match.Valid && match.Edits==1 && match.Password==marked &&
                        match.EditDepth==depth);
                    Denied(one);
                    Console.WriteLine("  local unique edit: depth={0} marked={1} no selection",depth,marked);
                } finally {
                    Local(delegate { source.User.Visibility=Visibility.Visible; ui.UpdateLayout(); return true; });
                }
                Require(Local(delegate { return ui.Current(source) && ui.Untouched(changes) &&
                    ui.Selections==selections && ui.Releases==releases && ui.Writes==writes; }));
            }
        }

        private void GroupCases()
        {
            Case("group contains one unfocused password",delegate {
                CheckGroup(Scene.GroupPassword,GroupKind.ProtectedEdit,1,1,1); });
            Case("nested password under unfocused inner group",delegate {
                CheckGroup(Scene.GroupNested,GroupKind.ProtectedEdit,2,1,1); });
            Case("sibling password stays outside empty group",delegate {
                CheckGroup(Scene.GroupSibling,GroupKind.Empty,0,0,0,1); });
            Case("group contains two password fields",delegate {
                CheckGroup(Scene.GroupTwo,GroupKind.Multiple,2,2,2); });
            Case("ordinary and protected fields in one group",delegate {
                CheckGroup(Scene.GroupMixed,GroupKind.Multiple,2,2,1); });
            Case("hidden group password",delegate {
                CheckGroup(Scene.GroupHidden,GroupKind.NoCandidate,1,0,0); });
            Case("ordinary edit in group",delegate {
                CheckGroup(Scene.GroupOrdinary,GroupKind.Unmarked,1,1,0); });
            Case("empty group with outside ordinary edit",delegate {
                CheckGroup(Scene.GroupEmpty,GroupKind.Empty,0,0,0); });
            Case("marked button inside group",delegate {
                CheckGroup(Scene.GroupMarkedButton,GroupKind.NonEdit,1,0,1); });
            Case("over-limit group cannot count as empty",delegate {
                CheckGroup(Scene.GroupOversize,GroupKind.Incomplete,0,0,0); });
        }
    }
}
