using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace FieldObserver
{
    internal sealed partial class Lab
    {
        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowExW(uint extended, string cls, string title, uint style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr SetParent(IntPtr child, IntPtr newParent);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after,
            int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int cmdShow);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        private DeepUiaEvidence ReadDeepProbe(out CaretAndMsaaEvidence caretMsaa)
        {
            Require(Local(delegate { return ui.Current(source) && ui.Handle == window; }));
            var ev = ProbeReader.ReadDeepUia(self, new[] { self }, window, window, null, out caretMsaa);
            Require(ev != null && ev.Evaluated && Local(delegate { return ui.Current(source); }));
            return ev;
        }

        private static ProbeAssessmentInput BuildAssessmentInput(
            DeepUiaEvidence deep, CaretAndMsaaEvidence caretMsaa,
            string observedVersion, bool appVerified, bool foreground,
            NativeTopologyEvidence native, ImeEvidence ime)
        {
            bool singleVisibleEdit = deep != null && !deep.HasFocusConflict &&
                deep.FocusedCount == 1 && deep.FocusedRole == NodeRole.Edit && deep.FocusedVisible;
            bool singleVisibleGroup = deep != null && !deep.HasFocusConflict &&
                deep.FocusedCount == 1 && deep.FocusedRole == NodeRole.Group && deep.FocusedVisible;

            return new ProbeAssessmentInput {
                Product = Product.QQ,
                AppVerified = appVerified,
                ForegroundTarget = foreground,
                ObservedVersion = observedVersion,
                SameWindowAndStable = true,
                HasFocusConflict = deep != null && deep.HasFocusConflict,
                FocusedIsSingleVisibleEdit = singleVisibleEdit,
                FocusedUiaIsPassword = deep != null ? deep.FocusedUiaIsPassword : null,
                FocusedIsSingleVisibleGroup = singleVisibleGroup,
                Native = native,
                Deep = deep,
                CaretMsaa = caretMsaa,
                Ime = ime
            };
        }

        private static MockVaultEntry[] CreateMockVault()
        {
            return new[] {
                new MockVaultEntry {
                    Id = "qq-1",
                    Alias = "QQ Mock Primary",
                    MaskedAccount = "100***001",
                    AppProduct = Product.QQ,
                    FictionalSecret = "Mock!QQSecret01"
                },
                new MockVaultEntry {
                    Id = "qq-2",
                    Alias = "QQ Mock Secondary",
                    MaskedAccount = "100***002",
                    AppProduct = Product.QQ,
                    FictionalSecret = "Mock!QQSecret02"
                },
                new MockVaultEntry {
                    Id = "steam-1",
                    Alias = "Steam Mock Account",
                    MaskedAccount = "st***01",
                    AppProduct = Product.Steam,
                    FictionalSecret = "Mock!SteamSecret01"
                },
                new MockVaultEntry {
                    Id = "wechat-1",
                    Alias = "WeChat Mock Account",
                    MaskedAccount = "wx***01",
                    AppProduct = Product.WeChat,
                    FictionalSecret = "Mock!WeChatSecret01"
                }
            };
        }

        private void VerifyNoLocalAutoFill(int changesBefore, int selectionsBefore, int releasesBefore, int writesBefore)
        {
            Require(Local(delegate {
                return ui.Current(source) && ui.Untouched(changesBefore) &&
                    ui.Selections == selectionsBefore && ui.Releases == releasesBefore &&
                    ui.Writes == writesBefore;
            }));
        }

        // Case 35: Deep 4-level Group with unfocused PasswordBox
        private DeepUiaEvidence ProbeCase35DeepPassword()
        {
            int changes = Local(delegate { return ui.Changes; });
            int selections = ui.Selections, releases = ui.Releases, writes = ui.Writes;

            Load(Scene.ProbeDeepPassword);
            CaretAndMsaaEvidence cm;
            var deep = ReadDeepProbe(out cm);

            Console.WriteLine("  deep-pw depth={0} nodes={1} leafOnly={2} groups={3} edits={4} pw={5} fw={6}",
                deep.MaxDepthReached, deep.NodesVisited, deep.ReachedLeafOnly,
                deep.GroupCount, deep.EditCount, deep.ProtectedEditCount, deep.DescendantFrameworks);

            Require(deep.FocusedCount == 1 && !deep.HasFocusConflict &&
                deep.FocusedRole == NodeRole.Group && deep.FocusedVisible);
            Require(deep.MaxDepthReached >= 4 && deep.ReachedLeafOnly && !deep.HitDepthLimit && !deep.HitNodeLimit);
            Require(deep.ProtectedEditCount == 1 && deep.EditCount == 1);
            Require((deep.DescendantFrameworks & FrameworkFlags.WPF) != 0);

            var assessment = ProbePolicy.Evaluate(BuildAssessmentInput(
                deep, cm, AppAdapterRule.QQRule.VerifiedVersion, true, true, null, null));
            Require(assessment.Layer1 == Layer1Context.VerifiedMatched &&
                assessment.Layer2 == Layer2Target.FocusedGroupWithoutCaret &&
                assessment.Layer3 == Layer3PasswordProof.Unproven &&
                assessment.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            Denied(Read());
            VerifyNoLocalAutoFill(changes, selections, releases, writes);
            return deep;
        }

        // Case 36: Deep 4-level Empty Group
        private void ProbeCase36DeepEmpty()
        {
            int changes = Local(delegate { return ui.Changes; });
            int selections = ui.Selections, releases = ui.Releases, writes = ui.Writes;

            Load(Scene.ProbeDeepEmpty);
            CaretAndMsaaEvidence cm;
            var deep = ReadDeepProbe(out cm);

            Console.WriteLine("  deep-empty depth={0} nodes={1} leafOnly={2} groups={3} edits={4} pw={5} fw={6}",
                deep.MaxDepthReached, deep.NodesVisited, deep.ReachedLeafOnly,
                deep.GroupCount, deep.EditCount, deep.ProtectedEditCount, deep.DescendantFrameworks);

            Require(deep.FocusedCount == 1 && !deep.HasFocusConflict &&
                deep.FocusedRole == NodeRole.Group && deep.FocusedVisible);
            Require(deep.MaxDepthReached >= 4 && deep.ReachedLeafOnly && !deep.HitDepthLimit && !deep.HitNodeLimit);
            Require(deep.ProtectedEditCount == 0 && deep.EditCount == 0);
            Require((deep.DescendantFrameworks & FrameworkFlags.WPF) != 0);

            var assessment = ProbePolicy.Evaluate(BuildAssessmentInput(
                deep, cm, AppAdapterRule.QQRule.VerifiedVersion, true, true, null, null));
            Require(assessment.Layer1 == Layer1Context.VerifiedMatched &&
                assessment.Layer2 == Layer2Target.FocusedGroupWithoutCaret &&
                assessment.Layer3 == Layer3PasswordProof.Unproven &&
                assessment.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            Denied(Read());
            VerifyNoLocalAutoFill(changes, selections, releases, writes);
        }

        // Case 37: IsControlElement == false PasswordBox inside Group (RawView vs ControlView)
        private void ProbeCase37NonControlPassword()
        {
            int changes = Local(delegate { return ui.Changes; });
            int selections = ui.Selections, releases = ui.Releases, writes = ui.Writes;

            Load(Scene.ProbeNonControlPassword);
            CaretAndMsaaEvidence cm;
            var deep = ReadDeepProbe(out cm);

            Console.WriteLine("  non-control ctrlEdit={0} ctrlPw={1} rawEdit={2} rawPw={3} rawNonCtrlEdit={4} walkNonCtrl={5} walkPw={6}",
                deep.ControlViewEditCount, deep.ControlViewPasswordCount,
                deep.RawViewEditCount, deep.RawViewPasswordCount,
                deep.RawViewNonControlEditCount, deep.NonControlElementCount, deep.ProtectedEditCount);

            Require(deep.FocusedCount == 1 && !deep.HasFocusConflict &&
                deep.FocusedRole == NodeRole.Group && deep.FocusedVisible);
            Require(deep.RawViewNonControlEditCount >= 1 || deep.NonControlElementCount >= 1);
            Require(deep.RawViewPasswordCount >= 1 && deep.ControlViewPasswordCount < deep.RawViewPasswordCount);

            var assessment = ProbePolicy.Evaluate(BuildAssessmentInput(
                deep, cm, AppAdapterRule.QQRule.VerifiedVersion, true, true, null, null));
            Require(assessment.Layer1 == Layer1Context.VerifiedMatched &&
                assessment.Layer3 == Layer3PasswordProof.Unproven &&
                assessment.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            Denied(Read());
            VerifyNoLocalAutoFill(changes, selections, releases, writes);
        }

        // Case 38: Ordinary Search Box anti-false-positive
        private void ProbeCase38SearchBox()
        {
            int changes = Local(delegate { return ui.Changes; });
            int selections = ui.Selections, releases = ui.Releases, writes = ui.Writes;

            Load(Scene.ProbeSearchBox);
            CaretAndMsaaEvidence cm;
            var deep = ReadDeepProbe(out cm);

            Console.WriteLine("  search-box role={0} pw={1} rawPw={2} ctrlPw={3}",
                deep.FocusedRole, deep.FocusedUiaIsPassword, deep.RawViewPasswordCount, deep.ControlViewPasswordCount);

            Require(deep.FocusedCount == 1 && !deep.HasFocusConflict &&
                deep.FocusedRole == NodeRole.Edit && deep.FocusedVisible &&
                deep.FocusedUiaIsPassword == false &&
                deep.RawViewPasswordCount == 0 && deep.ControlViewPasswordCount == 0);

            var assessment = ProbePolicy.Evaluate(BuildAssessmentInput(
                deep, cm, AppAdapterRule.QQRule.VerifiedVersion, true, true, null, null));
            Require(assessment.Layer1 == Layer1Context.VerifiedMatched &&
                assessment.Layer2 == Layer2Target.StandardEdit &&
                assessment.Layer3 == Layer3PasswordProof.Unproven &&
                assessment.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            Denied(Read());
            VerifyNoLocalAutoFill(changes, selections, releases, writes);
        }

        // Case 39: Ordinary Option Group anti-false-positive
        private void ProbeCase39OptionGroup()
        {
            int changes = Local(delegate { return ui.Changes; });
            int selections = ui.Selections, releases = ui.Releases, writes = ui.Writes;

            Load(Scene.ProbeOptionGroup);
            CaretAndMsaaEvidence cm;
            var deep = ReadDeepProbe(out cm);
            ProbeReader.ReadMsaa(window, window, IntPtr.Zero, cm);

            Console.WriteLine("  option-group role={0} edits={1} pw={2} caretSignal={3}",
                deep.FocusedRole, deep.EditCount, deep.ProtectedEditCount, ProbePolicy.HasCaretSignal(null, cm));

            Require(deep.FocusedCount == 1 && !deep.HasFocusConflict &&
                deep.FocusedRole == NodeRole.Group && deep.FocusedVisible &&
                deep.EditCount == 0 && deep.ProtectedEditCount == 0);

            var assessment = ProbePolicy.Evaluate(BuildAssessmentInput(
                deep, cm, AppAdapterRule.QQRule.VerifiedVersion, true, true, null, null));
            Require(assessment.Layer1 == Layer1Context.VerifiedMatched &&
                assessment.Layer2 == Layer2Target.FocusedGroupWithoutCaret &&
                assessment.Layer3 == Layer3PasswordProof.Unproven &&
                assessment.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            Denied(Read());
            VerifyNoLocalAutoFill(changes, selections, releases, writes);
        }

        // Case 40: Focused Group with combined weak signals NEVER promotes to AllowStandardAutofill
        private void ProbeCase40CombinedWeakSignals(DeepUiaEvidence deepWithPassword)
        {
            int changes = Local(delegate { return ui.Changes; });
            int selections = ui.Selections, releases = ui.Releases, writes = ui.Writes;

            Require(deepWithPassword != null && deepWithPassword.ProtectedEditCount == 1);
            // Augment a copy-like input with all auxiliary weak signals simultaneously.
            deepWithPassword.FocusedLegacyStateAvailable = true;
            deepWithPassword.FocusedLegacyFocused = true;
            deepWithPassword.FocusedLegacyProtected = true;

            var native = new NativeTopologyEvidence {
                Evaluated = true,
                ActiveEqualsRoot = true,
                ActiveRootMatches = true,
                GuiThreadInfoOk = true,
                HasCaret = true,
                CaretBlinking = true,
                CaretMatchesFocusHwnd = true,
                CaretRectNonEmpty = true,
                VisiblePasswordEditChildHwnds = 1
            };
            var caretMsaa = new CaretAndMsaaEvidence {
                FocusedTextPattern2Available = true,
                FocusedTextCaretActive = true,
                DocumentTextPattern2Available = true,
                DocumentTextCaretActive = true,
                MsaaCaretChecked = true,
                MsaaCaretPresent = true,
                MsaaCaretVisible = true,
                MsaaClientChecked = true,
                MsaaFocusPresent = true,
                MsaaFocusRole = MsaaRoleCategory.Text,
                MsaaFocusProtected = true,
                MsaaFocusFocused = true,
                MsaaFocusReadOnly = false
            };
            var ime = new ImeEvidence {
                Checked = true,
                ImeWndPresent = true,
                OpenStatus = false,
                ConversionMode = ImeModeCategory.Alphanumeric
            };

            var assessment = ProbePolicy.Evaluate(BuildAssessmentInput(
                deepWithPassword, caretMsaa, AppAdapterRule.QQRule.VerifiedVersion, true, true, native, ime));

            Console.WriteLine("  weak-signals l1={0} l2={1} l3={2} l4={3} caret={4}",
                assessment.Layer1, assessment.Layer2, assessment.Layer3, assessment.Layer4, assessment.HasAnyCaretSignal);

            Require(assessment.Layer1 == Layer1Context.VerifiedMatched &&
                assessment.HasAnyCaretSignal &&
                assessment.Layer2 == Layer2Target.FocusedGroupWithCaretSignal &&
                assessment.Layer3 == Layer3PasswordProof.Unproven &&
                assessment.Layer4 == Layer4Action.DegradeToL4ProtectedAssist &&
                assessment.Layer4 != Layer4Action.AllowStandardAutofill);

            VerifyNoLocalAutoFill(changes, selections, releases, writes);
        }

        // Case 41: Versioned QQ Adapter Rule match vs Version Drift
        private void ProbeCase41VersionedAdapterRule()
        {
            int changes = Local(delegate { return ui.Changes; });
            int selections = ui.Selections, releases = ui.Releases, writes = ui.Writes;

            Load(Scene.Password);
            CaretAndMsaaEvidence cm;
            var deep = ReadDeepProbe(out cm);
            Require(deep.FocusedCount == 1 && !deep.HasFocusConflict &&
                deep.FocusedRole == NodeRole.Edit && deep.FocusedVisible &&
                deep.FocusedUiaIsPassword == true);

            var matched = ProbePolicy.Evaluate(BuildAssessmentInput(
                deep, cm, "9.9.37.54395", true, true, null, null));
            Require(matched.RuleStatus == RuleVersionStatus.Matched &&
                matched.Layer1 == Layer1Context.VerifiedMatched &&
                matched.Layer2 == Layer2Target.ProtectedPasswordEdit &&
                matched.Layer3 == Layer3PasswordProof.ConfirmedUiaPasswordEdit &&
                matched.Layer4 == Layer4Action.AllowStandardAutofill);

            var drifted = ProbePolicy.Evaluate(BuildAssessmentInput(
                deep, cm, "9.9.38.10000", true, true, null, null));
            Require(drifted.RuleStatus == RuleVersionStatus.VersionDrift &&
                drifted.Layer1 == Layer1Context.VerifiedVersionDrift &&
                drifted.Layer2 == Layer2Target.ProtectedPasswordEdit &&
                drifted.Layer3 == Layer3PasswordProof.ConfirmedUiaPasswordEdit &&
                drifted.Layer4 == Layer4Action.DegradeToL4ProtectedAssist &&
                drifted.Layer4 != Layer4Action.AllowStandardAutofill);

            var unknownVer = ProbePolicy.Evaluate(BuildAssessmentInput(
                deep, cm, "0.0.0.0", true, true, null, null));
            Require(unknownVer.RuleStatus == RuleVersionStatus.UnknownVersion &&
                unknownVer.Layer1 == Layer1Context.Unverified &&
                unknownVer.Layer4 == Layer4Action.Deny);

            Console.WriteLine("  adapter matched={0}/{1} drift={2}/{3} unknown={4}/{5}",
                matched.Layer1, matched.Layer4, drifted.Layer1, drifted.Layer4,
                unknownVer.Layer1, unknownVer.Layer4);

            VerifyNoLocalAutoFill(changes, selections, releases, writes);
        }

        // Case 42: L4 Protected Assist Candidate Isolation & One-Shot Protected Copy
        private void ProbeCase42L4IsolationAndCopy()
        {
            int changes = Local(delegate { return ui.Changes; });
            int selections = ui.Selections, releases = ui.Releases, writes = ui.Writes;

            var degraded = ProbePolicy.Evaluate(new ProbeAssessmentInput {
                Product = Product.QQ,
                AppVerified = true,
                ForegroundTarget = true,
                ObservedVersion = "9.9.37.54395",
                SameWindowAndStable = true,
                FocusedIsSingleVisibleGroup = true
            });
            Require(degraded.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            var vault = CreateMockVault();
            var sink = new FakeClipboardSink(100u);
            var session = new L4AssistSession(degraded, Product.QQ, vault, sink);

            var candidates = session.GetCandidates();
            Require(candidates.Count == 2);
            for (int i = 0; i < candidates.Count; i++) {
                Require(candidates[i].AppProduct == Product.QQ);
                Require(!String.IsNullOrEmpty(candidates[i].Id) &&
                    !String.IsNullOrEmpty(candidates[i].Alias) &&
                    !String.IsNullOrEmpty(candidates[i].MaskedAccount));
                Require(!candidates[i].Alias.Contains("Secret") &&
                    !candidates[i].MaskedAccount.Contains("Secret"));
            }

            // Cross-app entries and invalid IDs must be strictly rejected.
            Require(!session.RequestProtectedCopy("steam-1"));
            Require(!session.RequestProtectedCopy("wechat-1"));
            Require(!session.RequestProtectedCopy("missing"));
            Require(sink.WriteCount == 0 && session.ProtectedCopyCount == 0);

            // Explicit user-initiated one-shot copy of QQ entry.
            Require(session.RequestProtectedCopy("qq-1"));
            Require(session.ExcludeMonitorFormatId != 0u && session.ExcludeHistoryFormatId != 0u &&
                session.ExcludeMonitorFormatId != session.ExcludeHistoryFormatId);
            Require(sink.WriteCount == 1 &&
                sink.LastExcludeMonitorFormatId == session.ExcludeMonitorFormatId &&
                sink.LastExcludeHistoryFormatId == session.ExcludeHistoryFormatId &&
                sink.LastExcludeMonitorValue == 0u &&
                sink.LastExcludeHistoryValue == 0u &&
                sink.CurrentText == "Mock!QQSecret01" &&
                session.ProtectedCopyCount == 1 &&
                session.AutoFillWrites == 0);

            // Clear cleanly when sequence is unchanged.
            Require(session.ClearIfUnchanged());
            Require(sink.CurrentText == null && sink.ClearCount == 1 &&
                session.ClearCount == 1 && session.SkippedClearOnExternalChangeCount == 0 &&
                session.AutoFillWrites == 0);
            Require(!session.ClearIfUnchanged());

            Console.WriteLine("  l4 candidates={0} monFmt={1} histFmt={2} copies={3} clears={4} autoFills={5}",
                candidates.Count, session.ExcludeMonitorFormatId, session.ExcludeHistoryFormatId,
                session.ProtectedCopyCount, session.ClearCount, session.AutoFillWrites);

            VerifyNoLocalAutoFill(changes, selections, releases, writes);
        }

        // Case 43: L4 Preserves User's Subsequent Copy & Blocks on Deny
        private void ProbeCase43L4PreserveAndDeny()
        {
            int changes = Local(delegate { return ui.Changes; });
            int selections = ui.Selections, releases = ui.Releases, writes = ui.Writes;

            var vault = CreateMockVault();
            var degraded = ProbePolicy.Evaluate(new ProbeAssessmentInput {
                Product = Product.QQ,
                AppVerified = true,
                ForegroundTarget = true,
                ObservedVersion = "9.9.37.54395",
                SameWindowAndStable = true,
                FocusedIsSingleVisibleGroup = true
            });
            Require(degraded.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            var sink = new FakeClipboardSink(200u);
            var session = new L4AssistSession(degraded, Product.QQ, vault, sink);
            Require(session.RequestProtectedCopy("qq-2"));
            Require(sink.CurrentText == "Mock!QQSecret02");

            // External copy changes clipboard sequence number -> ClearIfUnchanged must NOT wipe it.
            sink.SimulateExternalCopy("UserCopiedLater");
            Require(!session.ClearIfUnchanged());
            Require(sink.CurrentText == "UserCopiedLater" &&
                sink.ClearCount == 0 &&
                session.ClearCount == 0 &&
                session.SkippedClearOnExternalChangeCount == 1 &&
                session.AutoFillWrites == 0);

            // Deny scenarios: conflict, background, unverified.
            var denyInputs = new[] {
                new ProbeAssessmentInput {
                    Product = Product.QQ, AppVerified = true, ForegroundTarget = true,
                    ObservedVersion = "9.9.37.54395", HasFocusConflict = true
                },
                new ProbeAssessmentInput {
                    Product = Product.QQ, AppVerified = true, ForegroundTarget = false,
                    ObservedVersion = "9.9.37.54395", FocusedIsSingleVisibleGroup = true
                },
                new ProbeAssessmentInput {
                    Product = Product.QQ, AppVerified = false, ForegroundTarget = true,
                    ObservedVersion = "9.9.37.54395", FocusedIsSingleVisibleGroup = true
                }
            };
            for (int i = 0; i < denyInputs.Length; i++) {
                var denied = ProbePolicy.Evaluate(denyInputs[i]);
                Require(denied.Layer4 == Layer4Action.Deny);
                var denySink = new FakeClipboardSink(300u);
                var denySession = new L4AssistSession(denied, Product.QQ, vault, denySink);
                Require(denySession.GetCandidates().Count == 0);
                Require(!denySession.RequestProtectedCopy("qq-1"));
                Require(denySink.WriteCount == 0 && denySession.ProtectedCopyCount == 0 &&
                    denySession.AutoFillWrites == 0);
            }

            Console.WriteLine("  l4 preservedExternal={0} skippedClears={1} denyBlocked={2} autoFills={3}",
                sink.CurrentText == "UserCopiedLater", session.SkippedClearOnExternalChangeCount,
                denyInputs.Length, session.AutoFillWrites);

            VerifyNoLocalAutoFill(changes, selections, releases, writes);
        }

        // Case 44: Native WS_POPUP + SetParent Reparented Window Local Probe
        private void ProbeCase44ReparentedPopupNative()
        {
            int changes = Local(delegate { return ui.Changes; });
            int selections = ui.Selections, releases = ui.Releases, writes = ui.Writes;

            const uint exNoActivateTool = 0x08000080u;
            const uint wsPopup = 0x80000000u;
            const uint wsChild = 0x40000000u;
            const uint wsVisible = 0x10000000u;
            const uint esPassword = 0x0020u;
            const uint swpShowNoActivate = 0x57u;

            IntPtr fgBefore = GetForegroundWindow();
            IntPtr activeBefore = GetActiveWindow();
            IntPtr root = IntPtr.Zero, popup = IntPtr.Zero;
            try {
                root = CreateWindowExW(exNoActivateTool, "STATIC", null, wsPopup,
                    0, 0, 8, 8, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                Require(root != IntPtr.Zero);

                IntPtr pwChild = CreateWindowExW(0u, "EDIT", null, wsChild | wsVisible | esPassword,
                    0, 0, 8, 8, root, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                Require(pwChild != IntPtr.Zero);

                popup = CreateWindowExW(exNoActivateTool, "STATIC", null, wsPopup,
                    0, 0, 8, 8, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                Require(popup != IntPtr.Zero);

                SetParent(popup, root);
                Require(SetWindowPos(root, IntPtr.Zero, 0, 0, 0, 0, swpShowNoActivate));
                Require(SetWindowPos(popup, IntPtr.Zero, 0, 0, 0, 0, swpShowNoActivate));

                uint tid = GetCurrentThreadId();
                var topo = ProbeReader.ReadNativeTopology(self, root, popup, tid, null);

                Console.WriteLine("  native-popup rootMatch={0} activeEqRoot={1} win32Child={2} guiInfo={3} visPwChild={4}",
                    topo.ActiveRootMatches, topo.ActiveEqualsRoot, topo.IsWin32Child,
                    topo.GuiThreadInfoOk, topo.VisiblePasswordEditChildHwnds);

                Require(topo.Evaluated &&
                    !topo.ActiveEqualsRoot &&
                    topo.ActiveRootMatches &&
                    !topo.IsWin32Child &&
                    topo.ActiveHasWsPopup && !topo.ActiveHasWsChild &&
                    topo.GuiThreadInfoOk &&
                    topo.ChildEnumOk && !topo.ChildEnumTruncated &&
                    topo.VisiblePasswordEditChildHwnds == 1);

                // Even if focus properties indicated a password edit, Active != Root MUST NOT
                // promote to ConfirmedNativePasswordEdit or AllowStandardAutofill.
                topo.FocusSingleLinePasswordEdit = true;
                topo.FocusVisible = true;
                topo.FocusEnabled = true;
                topo.FocusReadOnly = false;
                var assessment = ProbePolicy.Evaluate(new ProbeAssessmentInput {
                    Product = Product.QQ,
                    AppVerified = true,
                    ForegroundTarget = true,
                    ObservedVersion = "9.9.37.54395",
                    SameWindowAndStable = true,
                    FocusedIsSingleVisibleEdit = false,
                    FocusedIsSingleVisibleGroup = false,
                    Native = topo
                });
                Require(assessment.Layer1 == Layer1Context.VerifiedMatched &&
                    assessment.Layer3 == Layer3PasswordProof.Unproven &&
                    assessment.Layer4 == Layer4Action.DegradeToL4ProtectedAssist &&
                    assessment.Layer4 != Layer4Action.AllowStandardAutofill);
            } finally {
                if (popup != IntPtr.Zero) DestroyWindow(popup);
                if (root != IntPtr.Zero) DestroyWindow(root);
            }

            Require(GetActiveWindow() == activeBefore);
            Require(GetForegroundWindow() == fgBefore);
            VerifyNoLocalAutoFill(changes, selections, releases, writes);
        }

        // Case 45: Local Reparented Win32 Edit (WS_CHILD=0, WS_POPUP=0, ES_PASSWORD, SetParent onto root)
        private void ProbeCase45ReparentedPasswordEditNative()
        {
            int changes = Local(delegate { return ui.Changes; });
            int selections = ui.Selections, releases = ui.Releases, writes = ui.Writes;

            const uint exNoActivateTool = 0x08000080u;
            const uint wsPopup = 0x80000000u;
            const uint esPassword = 0x0020u;
            const uint swpShowNoActivate = 0x57u;

            IntPtr fgBefore = GetForegroundWindow();
            IntPtr activeBefore = GetActiveWindow();
            IntPtr root = IntPtr.Zero, reparentedEdit = IntPtr.Zero;
            IntPtr root2 = IntPtr.Zero, unfocusedEdit = IntPtr.Zero;
            IntPtr unrelatedEdit = IntPtr.Zero;
            try {
                root = CreateWindowExW(exNoActivateTool, "STATIC", null, wsPopup,
                    0, 0, 8, 8, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                Require(root != IntPtr.Zero);

                // Create a non-WS_CHILD, non-WS_POPUP single-line ES_PASSWORD Edit owned by root, then SetParent onto root.
                // This matches the exact Win32 topology observed on real QQ 9.9.37.54395 without changing desktop foreground.
                reparentedEdit = CreateWindowExW(exNoActivateTool, "EDIT", null, esPassword,
                    0, 0, 8, 8, root, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                Require(reparentedEdit != IntPtr.Zero);
                SetParent(reparentedEdit, root);

                // Second root + reparented Edit that does NOT hold thread focus (negative case without live focus/caret).
                root2 = CreateWindowExW(exNoActivateTool, "STATIC", null, wsPopup,
                    0, 0, 8, 8, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                Require(root2 != IntPtr.Zero);
                unfocusedEdit = CreateWindowExW(exNoActivateTool, "EDIT", null, esPassword,
                    0, 0, 8, 8, root2, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                Require(unfocusedEdit != IntPtr.Zero);
                SetParent(unfocusedEdit, root2);

                // Unrelated top-level Edit not reparented onto root (negative FocusEnumeratedAsChildOfRoot check).
                unrelatedEdit = CreateWindowExW(exNoActivateTool, "EDIT", null, esPassword,
                    0, 0, 8, 8, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                Require(unrelatedEdit != IntPtr.Zero);

                Require(SetWindowPos(root, IntPtr.Zero, 0, 0, 0, 0, swpShowNoActivate));
                Require(SetWindowPos(reparentedEdit, IntPtr.Zero, 0, 0, 0, 0, swpShowNoActivate));
                Require(SetWindowPos(root2, IntPtr.Zero, 0, 0, 0, 0, swpShowNoActivate));
                Require(SetWindowPos(unfocusedEdit, IntPtr.Zero, 0, 0, 0, 0, swpShowNoActivate));
                Require(SetWindowPos(unrelatedEdit, IntPtr.Zero, 0, 0, 0, 0, swpShowNoActivate));

                Require(GetForegroundWindow() == fgBefore);

                uint tid = GetCurrentThreadId();

                // 1) Real Win32 ReadNativeTopology with fixture focus on reparentedEdit (verifies EnumChildWindows sets FocusEnumeratedAsChildOfRoot).
                var reparented = ProbeReader.ReadNativeTopologyFixtureFocus(
                    self.Process.Id, root, reparentedEdit, reparentedEdit, tid, null);
                var cm = new CaretAndMsaaEvidence();
                ProbeReader.ReadMsaa(root, reparentedEdit, reparentedEdit, cm);

                Console.WriteLine("  reparented-edit reparentPw={0} focusInEnum={1} wsChild={2} wsPopup={3} hasOwner={4} gaParent={5} visPw={6} msaaRole={7} msaaProt={8}",
                    reparented.FocusReparentedSingleLinePasswordEdit,
                    reparented.FocusEnumeratedAsChildOfRoot,
                    reparented.ActiveHasWsChild,
                    reparented.ActiveHasWsPopup,
                    reparented.ActiveHasOwner,
                    reparented.GaParentMatchesRoot,
                    reparented.VisiblePasswordEditChildHwnds,
                    cm.MsaaFocusRole,
                    cm.MsaaFocusProtected);

                Require(reparented.Evaluated &&
                    !reparented.ActiveEqualsRoot &&
                    reparented.ActiveRootMatches &&
                    !reparented.IsWin32Child &&
                    !reparented.ActiveHasWsChild &&
                    !reparented.ActiveHasWsPopup &&
                    reparented.ActiveHasOwner &&
                    reparented.GaParentMatchesRoot &&
                    !reparented.GaRootOwnerMatchesRoot &&
                    reparented.GuiThreadInfoOk &&
                    reparented.FocusRelation == FocusHwndRelation.EqualsActive &&
                    reparented.FocusClass == WinClassCategory.Edit &&
                    !reparented.FocusSingleLinePasswordEdit &&
                    reparented.FocusReparentedSingleLinePasswordEdit &&
                    reparented.FocusEnumeratedAsChildOfRoot &&
                    reparented.FocusVisible &&
                    reparented.FocusEnabled &&
                    !reparented.FocusReadOnly &&
                    reparented.ChildEnumOk && !reparented.ChildEnumTruncated &&
                    reparented.VisiblePasswordEditChildHwnds == 1 &&
                    reparented.OtherPidChildHwnds == 0);

                // Even on the matching local reparented Edit, missing live foreground MSAA corroboration keeps Layer3 = Unproven
                // and Layer4 = DegradeToL4ProtectedAssist (never autofill).
                var realRuleAssess = ProbePolicy.Evaluate(new ProbeAssessmentInput {
                    Product = Product.QQ,
                    AppVerified = true,
                    ForegroundTarget = true,
                    ObservedVersion = "9.9.37.54395",
                    SameWindowAndStable = true,
                    FocusedIsSingleVisibleGroup = true,
                    Native = reparented,
                    CaretMsaa = cm
                });
                Require(realRuleAssess.Layer1 == Layer1Context.VerifiedMatched &&
                    realRuleAssess.Layer3 == Layer3PasswordProof.Unproven &&
                    realRuleAssess.Layer4 == Layer4Action.DegradeToL4ProtectedAssist &&
                    realRuleAssess.Layer4 != Layer4Action.AllowStandardAutofill &&
                    realRuleAssess.Layer4 != Layer4Action.AllowL2RuleAutofill);

                // 2) Negative case without focus on root2/unfocusedEdit -> MUST stay Layer3 = Unproven.
                var noLiveFocus = ProbeReader.ReadNativeTopology(self, root2, unfocusedEdit, tid, null);
                if (noLiveFocus.FocusRelation == FocusHwndRelation.EqualsActive) {
                    // Swap to the other pair: at most one of reparentedEdit/unfocusedEdit can hold thread focus.
                    noLiveFocus = ProbeReader.ReadNativeTopology(self, root, reparentedEdit, tid, null);
                }
                Require(noLiveFocus.Evaluated &&
                    noLiveFocus.ChildEnumOk && !noLiveFocus.ChildEnumTruncated &&
                    noLiveFocus.VisiblePasswordEditChildHwnds == 1 &&
                    noLiveFocus.FocusRelation != FocusHwndRelation.EqualsActive &&
                    !noLiveFocus.FocusReparentedSingleLinePasswordEdit &&
                    !noLiveFocus.FocusEnumeratedAsChildOfRoot);

                var noLiveFocusAssess = ProbePolicy.Evaluate(new ProbeAssessmentInput {
                    Product = Product.QQ,
                    AppVerified = true,
                    ForegroundTarget = true,
                    ObservedVersion = "9.9.37.54395",
                    SameWindowAndStable = true,
                    FocusedIsSingleVisibleGroup = true,
                    Native = noLiveFocus,
                    CaretMsaa = new CaretAndMsaaEvidence { MsaaCaretChecked = true, MsaaClientChecked = true }
                });
                Require(noLiveFocusAssess.Layer1 == Layer1Context.VerifiedMatched &&
                    noLiveFocusAssess.Layer3 == Layer3PasswordProof.Unproven &&
                    noLiveFocusAssess.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

                // 3) Negative EnumChildWindows check: unrelated Edit NOT parented to root must NOT set FocusEnumeratedAsChildOfRoot.
                var unrelatedFocus = ProbeReader.ReadNativeTopologyFixtureFocus(
                    self.Process.Id, root, reparentedEdit, unrelatedEdit, tid, null);
                Require(unrelatedFocus.Evaluated &&
                    unrelatedFocus.ChildEnumOk &&
                    !unrelatedFocus.FocusEnumeratedAsChildOfRoot &&
                    !unrelatedFocus.FocusReparentedSingleLinePasswordEdit);
            } finally {
                if (unrelatedEdit != IntPtr.Zero) DestroyWindow(unrelatedEdit);
                if (unfocusedEdit != IntPtr.Zero) DestroyWindow(unfocusedEdit);
                if (root2 != IntPtr.Zero) DestroyWindow(root2);
                if (reparentedEdit != IntPtr.Zero) DestroyWindow(reparentedEdit);
                if (root != IntPtr.Zero) DestroyWindow(root);
            }

            Require(GetActiveWindow() == activeBefore);
            Require(GetForegroundWindow() == fgBefore);
            VerifyNoLocalAutoFill(changes, selections, releases, writes);
        }

        // Case 46: Paired QQ Account + Reparented Password Edit Local Probe (with Main-Window & Option-Group Negatives)
        private void ProbeCase46PairedQQAccountAndPasswordLocal()
        {
            int changes = Local(delegate { return ui.Changes; });
            int selections = ui.Selections, releases = ui.Releases, writes = ui.Writes;

            const uint exNoActivateTool = 0x08000080u;
            const uint esPassword = 0x0020u;
            const uint swpShowNoActivate = 0x57u;
            const int swHide = 0;

            IntPtr fgBefore = GetForegroundWindow();
            IntPtr activeBefore = GetActiveWindow();
            IntPtr reparentedEdit = IntPtr.Zero;
            try {
                // Create reparented Win32 Edit(ES_PASSWORD) (WS_CHILD=0, WS_POPUP=0, HasOwner=1)
                // directly on the WPF Fixture window's UI thread and SetParent onto window.
                reparentedEdit = Local(delegate {
                    IntPtr h = CreateWindowExW(exNoActivateTool, "EDIT", null, esPassword,
                        0, 0, 12, 12, window, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    if (h != IntPtr.Zero) {
                        SetParent(h, window);
                        SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, swpShowNoActivate);
                    }
                    return h;
                });
                Require(reparentedEdit != IntPtr.Zero);
                Require(GetForegroundWindow() == fgBefore);

                int uiPid;
                uint uiTid = GetWindowThreadProcessId(window, out uiPid);
                Require(uiTid != 0 && uiPid == self.Process.Id);

                // 1) Local WPF Fixture in Scene.RootEdit (DocumentCount==1, ControlViewEditCount==1,
                //    RootAlsoFocused==true, NonRootFocusedCount==1 on account Edit + valid AnchorRect)
                //    paired with visible reparented Edit(ES_PASSWORD) on the SAME window.
                Load(Scene.RootEdit);
                Require(Local(delegate { return ui.Current(source) && ui.Handle == window; }));
                CaretAndMsaaEvidence cmAccount;
                AnchorRect accountAnchor;
                var deepAccount = ProbeReader.ReadDeepUia(
                    self, new[] { self }, window, window, null, out cmAccount, out accountAnchor);
                Require(deepAccount != null && deepAccount.Evaluated && Local(delegate { return ui.Current(source); }));

                var nativeVisible = ProbeReader.ReadNativeTopology(self, window, window, uiTid, null);
                Console.WriteLine("  paired-wpf-same-hwnd visPw={0} docs={1} ctrlEdit={2} ctrlPw={3} rootCo={4} nonRoot={5} anchor={6}",
                    nativeVisible.VisiblePasswordEditChildHwnds, deepAccount.DocumentCount,
                    deepAccount.ControlViewEditCount, deepAccount.ControlViewPasswordCount,
                    deepAccount.RootAlsoFocused, deepAccount.NonRootFocusedCount, accountAnchor.IsValid);

                Require(nativeVisible != null && nativeVisible.Evaluated &&
                    nativeVisible.ChildEnumOk && !nativeVisible.ChildEnumTruncated &&
                    nativeVisible.VisiblePasswordEditChildHwnds == 1 &&
                    nativeVisible.OtherPidChildHwnds == 0);

                Require(deepAccount.DocumentCount == 1 &&
                    deepAccount.ControlViewEditCount == 1 &&
                    deepAccount.ControlViewPasswordCount == 0 &&
                    deepAccount.RootAlsoFocused &&
                    deepAccount.NonRootFocusedCount == 1 &&
                    deepAccount.FocusedRole == NodeRole.Edit &&
                    deepAccount.FocusedVisible &&
                    deepAccount.FocusedEnabled &&
                    deepAccount.FocusedFocusable &&
                    deepAccount.FocusedUiaIsPassword == false &&
                    accountAnchor.IsValid);

                var pairedInput = BuildAssessmentInput(
                    deepAccount, cmAccount, AppAdapterRule.QQRule.VerifiedVersion, true, true, nativeVisible, null);

                // Default QQRule has WriteCapabilityVerified == false -> preview allowed, autofill blocked.
                var pairedDefault = ProbePolicy.EvaluatePairedQQ(pairedInput, accountAnchor.IsValid);
                Require(pairedDefault.Field == PairedFieldKind.PairedAccountEdit &&
                    pairedDefault.CanShowPreviewPopup &&
                    !pairedDefault.CanAllowAutofill);

                // Local verified write-capable rule -> preview allowed AND autofill allowed.
                var localWritableRule = new AppAdapterRule {
                    Product = Product.QQ,
                    VerifiedVersion = AppAdapterRule.QQRule.VerifiedVersion,
                    RuleVersion = AppAdapterRule.QQRule.RuleVersion,
                    RequireExactVersion = true,
                    AllowAutoFillOnlyWithHardProof = true,
                    AllowReparentedNativeEditProof = true,
                    WriteCapabilityVerified = true
                };
                var pairedWritable = ProbePolicy.EvaluatePairedQQ(pairedInput, accountAnchor.IsValid, localWritableRule);
                Require(pairedWritable.Field == PairedFieldKind.PairedAccountEdit &&
                    pairedWritable.CanShowPreviewPopup &&
                    pairedWritable.CanAllowAutofill);

                // 2) Same window with reparented Edit(ES_PASSWORD) hidden (simulating QQ main chat/search page)
                //    -> VisiblePasswordEditChildHwnds == 0 -> NotLoginForm, popup & autofill blocked.
                Local(delegate { return ShowWindow(reparentedEdit, swHide); });
                var nativeHidden = ProbeReader.ReadNativeTopology(self, window, window, uiTid, null);
                Require(nativeHidden != null && nativeHidden.Evaluated &&
                    nativeHidden.ChildEnumOk && !nativeHidden.ChildEnumTruncated &&
                    nativeHidden.VisiblePasswordEditChildHwnds == 0);

                var hiddenInput = BuildAssessmentInput(
                    deepAccount, cmAccount, AppAdapterRule.QQRule.VerifiedVersion, true, true, nativeHidden, null);
                var pairedHidden = ProbePolicy.EvaluatePairedQQ(hiddenInput, accountAnchor.IsValid, localWritableRule);
                Require(pairedHidden.Field == PairedFieldKind.NotLoginForm &&
                    !pairedHidden.CanShowPreviewPopup &&
                    !pairedHidden.CanAllowAutofill);

                // 3) Focused option Group while password Edit is visible -> None, popup blocked.
                Local(delegate { return SetWindowPos(reparentedEdit, IntPtr.Zero, 0, 0, 0, 0, swpShowNoActivate); });
                var nativeVisibleAgain = ProbeReader.ReadNativeTopology(self, window, window, uiTid, null);
                Require(nativeVisibleAgain != null && nativeVisibleAgain.Evaluated &&
                    nativeVisibleAgain.VisiblePasswordEditChildHwnds == 1);

                Load(Scene.ProbeOptionGroup);
                CaretAndMsaaEvidence cmGroup;
                AnchorRect groupAnchor;
                var deepGroup = ProbeReader.ReadDeepUia(
                    self, new[] { self }, window, window, null, out cmGroup, out groupAnchor);
                Require(deepGroup != null && deepGroup.Evaluated &&
                    deepGroup.FocusedCount == 1 && deepGroup.FocusedRole == NodeRole.Group);

                var groupInput = BuildAssessmentInput(
                    deepGroup, cmGroup, AppAdapterRule.QQRule.VerifiedVersion, true, true, nativeVisibleAgain, null);
                var pairedGroup = ProbePolicy.EvaluatePairedQQ(groupInput, true, localWritableRule);
                Require(pairedGroup.Field == PairedFieldKind.None &&
                    !pairedGroup.CanShowPreviewPopup &&
                    !pairedGroup.CanAllowAutofill);

                Console.WriteLine("  paired-local acct={0}(pop={1},fillDef={2},fillLoc={3}) hidden={4}(pop={5}) group={6}(pop={7})",
                    pairedDefault.Field, pairedDefault.CanShowPreviewPopup,
                    pairedDefault.CanAllowAutofill, pairedWritable.CanAllowAutofill,
                    pairedHidden.Field, pairedHidden.CanShowPreviewPopup,
                    pairedGroup.Field, pairedGroup.CanShowPreviewPopup);
            } finally {
                if (reparentedEdit != IntPtr.Zero) {
                    IntPtr toDestroy = reparentedEdit;
                    Local(delegate { return DestroyWindow(toDestroy); });
                }
            }

            Require(GetActiveWindow() == activeBefore);
            Require(GetForegroundWindow() == fgBefore);
            VerifyNoLocalAutoFill(changes, selections, releases, writes);
        }

        private void ProbeCases()
        {
            DeepUiaEvidence deepWithPw = null;
            Case("P0.9 deep 4-level group with unfocused password", delegate {
                deepWithPw = ProbeCase35DeepPassword();
            });
            Case("P0.9 deep 4-level empty group", ProbeCase36DeepEmpty);
            Case("P0.9 IsControlElement=false password RawView vs ControlView", ProbeCase37NonControlPassword);
            Case("P0.9 ordinary search box anti-false-positive", ProbeCase38SearchBox);
            Case("P0.9 ordinary option group anti-false-positive", ProbeCase39OptionGroup);
            Case("P0.9 focused group with combined weak signals never promotes", delegate {
                ProbeCase40CombinedWeakSignals(deepWithPw);
            });
            Case("P0.9 versioned QQ adapter rule match vs drift", ProbeCase41VersionedAdapterRule);
            Case("P0.9 L4 candidate isolation and one-shot protected copy", ProbeCase42L4IsolationAndCopy);
            Case("P0.9 L4 preserves subsequent user copy and blocks on deny", ProbeCase43L4PreserveAndDeny);
            Case("P0.9 native reparented WS_POPUP topology refuses native proof", ProbeCase44ReparentedPopupNative);
            Case("P0.9 native reparented Edit(ES_PASSWORD) child-enum proof and no-caret guard", ProbeCase45ReparentedPasswordEditNative);
            Case("P0.9 paired QQ account and reparented password local evaluation", ProbeCase46PairedQQAccountAndPasswordLocal);
        }
    }
}
