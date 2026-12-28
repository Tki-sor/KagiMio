using System;

namespace FieldObserver
{
    // Pure policy and allowlist mapper tests. Zero Win32, UIA, or process inspection.
    internal static class ProbePolicyTests
    {
        private static int count;

        private static void Check(bool ok)
        {
            if (!ok) throw new InvalidOperationException("ProbePolicy assertion " + (count + 1));
            count++;
        }

        private static ProbeAssessmentInput BaseQQ()
        {
            return new ProbeAssessmentInput {
                Product = Product.QQ,
                AppVerified = true,
                ForegroundTarget = true,
                ObservedVersion = AppAdapterRule.QQRule.VerifiedVersion,
                SameWindowAndStable = true,
                Native = new NativeTopologyEvidence {
                    Evaluated = true,
                    ActiveEqualsRoot = true,
                    ActiveRootMatches = true,
                    GuiThreadInfoOk = true,
                    ChildEnumOk = true
                },
                Deep = new DeepUiaEvidence { Evaluated = true },
                CaretMsaa = new CaretAndMsaaEvidence { MsaaCaretChecked = true, MsaaClientChecked = true },
                Ime = new ImeEvidence()
            };
        }

        private static void TestMappers()
        {
            // WinClassCategory allowlist
            Check(ProbeMappers.MapClass(null) == WinClassCategory.Unknown);
            Check(ProbeMappers.MapClass("") == WinClassCategory.Unknown);
            Check(ProbeMappers.MapClass("   ") == WinClassCategory.Unknown);
            Check(ProbeMappers.MapClass("Edit") == WinClassCategory.Edit);
            Check(ProbeMappers.MapClass("EDIT") == WinClassCategory.Edit);
            Check(ProbeMappers.MapClass("Chrome_WidgetWin_1") == WinClassCategory.ChromeWidgetWin);
            Check(ProbeMappers.MapClass("chrome_widgetwin_0") == WinClassCategory.ChromeWidgetWin);
            Check(ProbeMappers.MapClass("Chrome_RenderWidgetHostHWND") == WinClassCategory.ChromeRenderWidgetHost);
            Check(ProbeMappers.MapClass("Intermediate D3D Window") == WinClassCategory.IntermediateD3D);
            Check(ProbeMappers.MapClass("Static") == WinClassCategory.Static);
            Check(ProbeMappers.MapClass("Button") == WinClassCategory.Button);
            Check(ProbeMappers.MapClass("TXGuiFoundation") == WinClassCategory.Other);
            Check(ProbeMappers.MapClass("SecretPasswordWindow_12345") == WinClassCategory.Other);

            // FrameworkCategory allowlist
            Check(ProbeMappers.MapFramework(null) == FrameworkCategory.Unknown);
            Check(ProbeMappers.MapFramework("") == FrameworkCategory.Unknown);
            Check(ProbeMappers.MapFramework("Chrome") == FrameworkCategory.Chrome);
            Check(ProbeMappers.MapFramework("win32") == FrameworkCategory.Win32);
            Check(ProbeMappers.MapFramework("WPF") == FrameworkCategory.WPF);
            Check(ProbeMappers.MapFramework("XAML") == FrameworkCategory.XAML);
            Check(ProbeMappers.MapFramework("Qt") == FrameworkCategory.Qt);
            Check(ProbeMappers.MapFramework("DirectUI") == FrameworkCategory.DirectUI);
            Check(ProbeMappers.MapFramework("SensitiveInternalFramework") == FrameworkCategory.Other);
            Check(ProbeMappers.ToFrameworkFlag(FrameworkCategory.WPF) == FrameworkFlags.WPF);
            Check(ProbeMappers.ToFrameworkFlag(FrameworkCategory.Other) == FrameworkFlags.Other);

            // AriaRoleCategory allowlist
            Check(ProbeMappers.MapAriaRole(null) == AriaRoleCategory.Unknown);
            Check(ProbeMappers.MapAriaRole("") == AriaRoleCategory.None);
            Check(ProbeMappers.MapAriaRole("   ") == AriaRoleCategory.None);
            Check(ProbeMappers.MapAriaRole("textbox") == AriaRoleCategory.Textbox);
            Check(ProbeMappers.MapAriaRole("SEARCHBOX") == AriaRoleCategory.Searchbox);
            Check(ProbeMappers.MapAriaRole("group") == AriaRoleCategory.Group);
            Check(ProbeMappers.MapAriaRole("radiogroup") == AriaRoleCategory.Radiogroup);
            Check(ProbeMappers.MapAriaRole("form") == AriaRoleCategory.Form);
            Check(ProbeMappers.MapAriaRole("dialog") == AriaRoleCategory.Dialog);
            Check(ProbeMappers.MapAriaRole("region") == AriaRoleCategory.Region);
            Check(ProbeMappers.MapAriaRole("combobox") == AriaRoleCategory.Combobox);
            Check(ProbeMappers.MapAriaRole("my_secret_aria_role") == AriaRoleCategory.Other);
            Check(ProbeMappers.MapAriaRoleObject(null) == AriaRoleCategory.Unknown);
            Check(ProbeMappers.MapAriaRoleObject(42) == AriaRoleCategory.Unknown);
            Check(ProbeMappers.MapAriaRoleObject("textbox") == AriaRoleCategory.Textbox);

            // MsaaRoleCategory allowlist
            Check(ProbeMappers.MapMsaaRole(null) == MsaaRoleCategory.Unknown);
            Check(ProbeMappers.MapMsaaRole(0) == MsaaRoleCategory.Unknown);
            Check(ProbeMappers.MapMsaaRole(-5) == MsaaRoleCategory.Unknown);
            Check(ProbeMappers.MapMsaaRole(42) == MsaaRoleCategory.Text);
            Check(ProbeMappers.MapMsaaRole(20) == MsaaRoleCategory.Grouping);
            Check(ProbeMappers.MapMsaaRole(10) == MsaaRoleCategory.Client);
            Check(ProbeMappers.MapMsaaRole(15) == MsaaRoleCategory.Document);
            Check(ProbeMappers.MapMsaaRole(9) == MsaaRoleCategory.Window);
            Check(ProbeMappers.MapMsaaRole(16) == MsaaRoleCategory.Pane);
            Check(ProbeMappers.MapMsaaRole(43) == MsaaRoleCategory.PushButton);
            Check(ProbeMappers.MapMsaaRole(999) == MsaaRoleCategory.Other);
        }

        private static void TestVersionRulesAndLayer1()
        {
            var qqRule = AppAdapterRule.ForProduct(Product.QQ);
            Check(qqRule != null && qqRule.VerifiedVersion == "9.9.37.54395" &&
                  qqRule.RuleVersion == "qq-nt-p0.9-r2" &&
                  qqRule.RequireExactVersion && qqRule.AllowAutoFillOnlyWithHardProof &&
                  qqRule.AllowReparentedNativeEditProof && !qqRule.WriteCapabilityVerified);
            Check(AppAdapterRule.ForProduct(Product.WeChat) == null);
            Check(AppAdapterRule.ForProduct(Product.Steam) == null);
            Check(qqRule.CheckVersion("9.9.37.54395") == RuleVersionStatus.Matched);
            Check(qqRule.CheckVersion("9.9.38.0") == RuleVersionStatus.VersionDrift);
            Check(qqRule.CheckVersion("9.9.37.54394") == RuleVersionStatus.VersionDrift);
            Check(qqRule.CheckVersion("0.0.0.0") == RuleVersionStatus.UnknownVersion);
            Check(qqRule.CheckVersion("") == RuleVersionStatus.UnknownVersion);
            Check(qqRule.CheckVersion(null) == RuleVersionStatus.UnknownVersion);

            // Null / unverified / background / unknown version -> Deny
            var nullRes = ProbePolicy.Evaluate(null);
            Check(nullRes.Layer1 == Layer1Context.Unverified && nullRes.Layer4 == Layer4Action.Deny);

            var unverified = BaseQQ();
            unverified.AppVerified = false;
            unverified.FocusedIsSingleVisibleEdit = true;
            unverified.FocusedUiaIsPassword = true;
            var r = ProbePolicy.Evaluate(unverified);
            Check(r.RuleStatus == RuleVersionStatus.UnverifiedApp && r.Layer1 == Layer1Context.Unverified &&
                  r.Layer2 == Layer2Target.Unknown && r.Layer3 == Layer3PasswordProof.Unproven &&
                  r.Layer4 == Layer4Action.Deny);

            var bg = BaseQQ();
            bg.ForegroundTarget = false;
            bg.FocusedIsSingleVisibleEdit = true;
            bg.FocusedUiaIsPassword = true;
            r = ProbePolicy.Evaluate(bg);
            Check(r.RuleStatus == RuleVersionStatus.Matched && r.Layer1 == Layer1Context.BackgroundOrMissing &&
                  r.Layer3 == Layer3PasswordProof.Unproven && r.Layer4 == Layer4Action.Deny);

            var unknownVer = BaseQQ();
            unknownVer.ObservedVersion = "0.0.0.0";
            unknownVer.FocusedIsSingleVisibleEdit = true;
            unknownVer.FocusedUiaIsPassword = true;
            r = ProbePolicy.Evaluate(unknownVer);
            Check(r.RuleStatus == RuleVersionStatus.UnknownVersion && r.Layer1 == Layer1Context.Unverified &&
                  r.Layer3 == Layer3PasswordProof.Unproven && r.Layer4 == Layer4Action.Deny);

            var steam = BaseQQ();
            steam.Product = Product.Steam;
            steam.FocusedIsSingleVisibleEdit = true;
            steam.FocusedUiaIsPassword = true;
            r = ProbePolicy.Evaluate(steam);
            Check(r.RuleStatus == RuleVersionStatus.UnverifiedApp && r.Layer1 == Layer1Context.Unverified &&
                  r.Layer4 == Layer4Action.Deny);
        }

        private static void TestHardProofsAndVersionDrift()
        {
            // 1) UIA Password Edit + exact matched version -> AllowStandardAutofill
            var uiaPw = BaseQQ();
            uiaPw.FocusedIsSingleVisibleEdit = true;
            uiaPw.FocusedUiaIsPassword = true;
            var r = ProbePolicy.Evaluate(uiaPw);
            Check(r.Layer1 == Layer1Context.VerifiedMatched &&
                  r.Layer2 == Layer2Target.ProtectedPasswordEdit &&
                  r.Layer3 == Layer3PasswordProof.ConfirmedUiaPasswordEdit &&
                  r.Layer4 == Layer4Action.AllowStandardAutofill);

            // Version drift downgrades UIA hard proof to DegradeToL4ProtectedAssist
            uiaPw.ObservedVersion = "9.9.38.0";
            r = ProbePolicy.Evaluate(uiaPw);
            Check(r.RuleStatus == RuleVersionStatus.VersionDrift &&
                  r.Layer1 == Layer1Context.VerifiedVersionDrift &&
                  r.Layer2 == Layer2Target.ProtectedPasswordEdit &&
                  r.Layer3 == Layer3PasswordProof.ConfirmedUiaPasswordEdit &&
                  r.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            // Unstable UIA password edit -> Layer3 Unproven, Layer4 DegradeToL4ProtectedAssist
            var unstable = BaseQQ();
            unstable.FocusedIsSingleVisibleEdit = true;
            unstable.FocusedUiaIsPassword = true;
            unstable.SameWindowAndStable = false;
            r = ProbePolicy.Evaluate(unstable);
            Check(r.Layer2 == Layer2Target.ProtectedPasswordEdit &&
                  r.Layer3 == Layer3PasswordProof.Unproven &&
                  r.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            // Standard unmarked UIA edit -> StandardEdit, Unproven, DegradeToL4ProtectedAssist
            var stdEdit = BaseQQ();
            stdEdit.FocusedIsSingleVisibleEdit = true;
            stdEdit.FocusedUiaIsPassword = false;
            r = ProbePolicy.Evaluate(stdEdit);
            Check(r.Layer2 == Layer2Target.StandardEdit &&
                  r.Layer3 == Layer3PasswordProof.Unproven &&
                  r.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            // 2) Native EDIT + ES_PASSWORD with ActiveEqualsRoot -> ConfirmedNativePasswordEdit -> AllowStandardAutofill
            var natPw = BaseQQ();
            natPw.Native.FocusSingleLinePasswordEdit = true;
            natPw.Native.FocusVisible = true;
            natPw.Native.FocusEnabled = true;
            natPw.Native.FocusReadOnly = false;
            natPw.Native.ActiveEqualsRoot = true;
            natPw.Native.ActiveRootMatches = true;
            r = ProbePolicy.Evaluate(natPw);
            Check(r.Layer1 == Layer1Context.VerifiedMatched &&
                  r.Layer2 == Layer2Target.ProtectedPasswordEdit &&
                  r.Layer3 == Layer3PasswordProof.ConfirmedNativePasswordEdit &&
                  r.Layer4 == Layer4Action.AllowStandardAutofill);

            // Version drift downgrades Native hard proof to DegradeToL4ProtectedAssist
            natPw.ObservedVersion = "9.9.38.100";
            r = ProbePolicy.Evaluate(natPw);
            Check(r.Layer1 == Layer1Context.VerifiedVersionDrift &&
                  r.Layer3 == Layer3PasswordProof.ConfirmedNativePasswordEdit &&
                  r.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            // Native password edit negative guards: any single missing guard -> Unproven & DegradeToL4ProtectedAssist
            Action<ProbeAssessmentInput>[] nativeBreaks = {
                x => x.Native.ActiveEqualsRoot = false,
                x => x.Native.ActiveRootMatches = false,
                x => x.Native.FocusVisible = false,
                x => x.Native.FocusEnabled = false,
                x => x.Native.FocusReadOnly = true,
                x => x.Native.Evaluated = false,
                x => x.SameWindowAndStable = false,
                x => { x.FocusedIsSingleVisibleEdit = true; x.FocusedUiaIsPassword = false; }
            };
            for (int i = 0; i < nativeBreaks.Length; i++) {
                var broken = BaseQQ();
                broken.Native.FocusSingleLinePasswordEdit = true;
                broken.Native.FocusVisible = true;
                broken.Native.FocusEnabled = true;
                broken.Native.FocusReadOnly = false;
                broken.Native.ActiveEqualsRoot = true;
                broken.Native.ActiveRootMatches = true;
                nativeBreaks[i](broken);
                r = ProbePolicy.Evaluate(broken);
                Check(r.Layer3 == Layer3PasswordProof.Unproven &&
                      r.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);
            }
        }

        private static void TestAntiPromotionGroupInvariants()
        {
            // Group without any caret signal
            var g0 = BaseQQ();
            g0.FocusedIsSingleVisibleGroup = true;
            var r = ProbePolicy.Evaluate(g0);
            Check(r.Layer1 == Layer1Context.VerifiedMatched &&
                  r.Layer2 == Layer2Target.FocusedGroupWithoutCaret &&
                  r.Layer3 == Layer3PasswordProof.Unproven &&
                  r.Layer4 == Layer4Action.DegradeToL4ProtectedAssist &&
                  !r.HasAnyCaretSignal);

            // Every individual auxiliary signal on a focused Group MUST stay Unproven + DegradeToL4ProtectedAssist
            Action<ProbeAssessmentInput>[] signals = {
                x => { x.CaretMsaa.FocusedTextPattern2Available = true; x.CaretMsaa.FocusedTextCaretActive = true; },
                x => { x.CaretMsaa.DocumentTextPattern2Available = true; x.CaretMsaa.DocumentTextCaretActive = true; },
                x => { x.Native.HasCaret = true; x.Native.CaretBlinking = true; x.Native.CaretRectNonEmpty = true; },
                x => { x.CaretMsaa.MsaaCaretPresent = true; x.CaretMsaa.MsaaCaretVisible = true; },
                x => { x.CaretMsaa.MsaaFocusPresent = true; x.CaretMsaa.MsaaFocusProtected = true; x.CaretMsaa.MsaaFocusFocused = true; },
                x => { x.Deep.FocusedLegacyStateAvailable = true; x.Deep.FocusedLegacyProtected = true; x.Deep.FocusedLegacyFocused = true; },
                x => { x.Ime.Checked = true; x.Ime.ImeWndPresent = true; x.Ime.OpenStatus = false; x.Ime.ConversionMode = ImeModeCategory.Alphanumeric; },
                x => { x.Deep.ProtectedEditCount = 1; x.Deep.EditCount = 1; x.Deep.RawViewPasswordCount = 1; },
                x => { x.Deep.ForeignPidCount = 1; x.Deep.SamePublisherForeignPidCount = 1; }
            };
            bool[] expectCaret = { true, true, true, true, false, false, false, false, false };
            for (int i = 0; i < signals.Length; i++) {
                var g = BaseQQ();
                g.FocusedIsSingleVisibleGroup = true;
                signals[i](g);
                r = ProbePolicy.Evaluate(g);
                Check(r.Layer3 == Layer3PasswordProof.Unproven);
                Check(r.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);
                Check(r.Layer2 == (expectCaret[i]
                    ? Layer2Target.FocusedGroupWithCaretSignal
                    : Layer2Target.FocusedGroupWithoutCaret));
            }

            // Combined worst-case: ALL signals + even Native password edit flag simultaneously on a focused Group!
            var kitchenSink = BaseQQ();
            kitchenSink.FocusedIsSingleVisibleGroup = true;
            kitchenSink.CaretMsaa.FocusedTextPattern2Available = true;
            kitchenSink.CaretMsaa.FocusedTextCaretActive = true;
            kitchenSink.CaretMsaa.DocumentTextPattern2Available = true;
            kitchenSink.CaretMsaa.DocumentTextCaretActive = true;
            kitchenSink.CaretMsaa.MsaaCaretPresent = true;
            kitchenSink.CaretMsaa.MsaaCaretVisible = true;
            kitchenSink.CaretMsaa.MsaaFocusPresent = true;
            kitchenSink.CaretMsaa.MsaaFocusProtected = true;
            kitchenSink.CaretMsaa.MsaaFocusFocused = true;
            kitchenSink.Native.HasCaret = true;
            kitchenSink.Native.CaretBlinking = true;
            kitchenSink.Native.CaretRectNonEmpty = true;
            kitchenSink.Native.FocusSingleLinePasswordEdit = true;
            kitchenSink.Native.FocusVisible = true;
            kitchenSink.Native.FocusEnabled = true;
            kitchenSink.Deep.FocusedLegacyStateAvailable = true;
            kitchenSink.Deep.FocusedLegacyProtected = true;
            kitchenSink.Deep.ProtectedEditCount = 1;
            kitchenSink.Deep.ForeignPidCount = 1;
            kitchenSink.Ime.Checked = true;
            kitchenSink.Ime.ImeWndPresent = true;
            kitchenSink.Ime.OpenStatus = false;
            r = ProbePolicy.Evaluate(kitchenSink);
            Check(r.Layer2 == Layer2Target.FocusedGroupWithCaretSignal &&
                  r.Layer3 == Layer3PasswordProof.Unproven &&
                  r.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            // Focused Group with missing IsOffscreen (FocusedIsSingleVisibleGroup == false) MUST still block native promotion.
            var groupMissingVis = BaseQQ();
            groupMissingVis.FocusedIsSingleVisibleGroup = false;
            groupMissingVis.Deep.Evaluated = true;
            groupMissingVis.Deep.FocusedCount = 1;
            groupMissingVis.Deep.FocusedRole = NodeRole.Group;
            groupMissingVis.Deep.FocusedVisible = false;
            groupMissingVis.Native.FocusSingleLinePasswordEdit = true;
            groupMissingVis.Native.FocusVisible = true;
            groupMissingVis.Native.FocusEnabled = true;
            groupMissingVis.Native.FocusReadOnly = false;
            groupMissingVis.Native.ActiveEqualsRoot = true;
            groupMissingVis.Native.ActiveRootMatches = true;
            r = ProbePolicy.Evaluate(groupMissingVis);
            Check(r.Layer2 == Layer2Target.Unknown &&
                  r.Layer3 == Layer3PasswordProof.Unproven &&
                  r.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);
        }

        private static void TestConflictsAndEquality()
        {
            var c1 = BaseQQ();
            c1.HasFocusConflict = true;
            c1.FocusedIsSingleVisibleEdit = true;
            c1.FocusedUiaIsPassword = true;
            var r = ProbePolicy.Evaluate(c1);
            Check(r.Layer2 == Layer2Target.Conflict &&
                  r.Layer3 == Layer3PasswordProof.Unproven &&
                  r.Layer4 == Layer4Action.Deny);

            var c2 = BaseQQ();
            c2.Deep.HasFocusConflict = true;
            r = ProbePolicy.Evaluate(c2);
            Check(r.Layer2 == Layer2Target.Conflict && r.Layer4 == Layer4Action.Deny);

            var c3 = BaseQQ();
            c3.FocusedIsSingleVisibleEdit = true;
            c3.FocusedIsSingleVisibleGroup = true;
            c3.FocusedUiaIsPassword = true;
            r = ProbePolicy.Evaluate(c3);
            Check(r.Layer2 == Layer2Target.Conflict &&
                  r.Layer3 == Layer3PasswordProof.Unproven &&
                  r.Layer4 == Layer4Action.Deny);

            // Evidence SameAs checks
            var n1 = new NativeTopologyEvidence { Evaluated = true, ActiveRootMatches = true, VisibleEditChildHwnds = 1 };
            var n2 = new NativeTopologyEvidence { Evaluated = true, ActiveRootMatches = true, VisibleEditChildHwnds = 1 };
            Check(n1.SameAs(n2));
            n2.IsWin32Child = true;
            Check(!n1.SameAs(n2));
            n2.IsWin32Child = false;
            n2.FocusReparentedSingleLinePasswordEdit = true;
            Check(!n1.SameAs(n2));
            n2.FocusReparentedSingleLinePasswordEdit = false;
            n2.FocusEnumeratedAsChildOfRoot = true;
            Check(!n1.SameAs(n2));

            var d1 = new DeepUiaEvidence { Evaluated = true, MaxDepthReached = 4, ReachedLeafOnly = true, DocumentCount = 1, RootAlsoFocused = true, NonRootFocusedCount = 1 };
            var d2 = new DeepUiaEvidence { Evaluated = true, MaxDepthReached = 4, ReachedLeafOnly = true, DocumentCount = 1, RootAlsoFocused = true, NonRootFocusedCount = 1 };
            Check(d1.SameAs(d2));
            d2.ProtectedEditCount = 1;
            Check(!d1.SameAs(d2));
            d2.ProtectedEditCount = 0;
            d2.DocumentCount = 2;
            Check(!d1.SameAs(d2));
            d2.DocumentCount = 1;
            d2.RootAlsoFocused = false;
            Check(!d1.SameAs(d2));
            d2.RootAlsoFocused = true;
            d2.NonRootFocusedCount = 0;
            Check(!d1.SameAs(d2));

            var cm1 = new CaretAndMsaaEvidence { MsaaCaretChecked = true, MsaaFocusRole = MsaaRoleCategory.Grouping };
            var cm2 = new CaretAndMsaaEvidence { MsaaCaretChecked = true, MsaaFocusRole = MsaaRoleCategory.Grouping };
            Check(cm1.SameAs(cm2));
            cm2.FocusedTextCaretActive = true;
            Check(!cm1.SameAs(cm2));

            var i1 = new ImeEvidence { Checked = true, ImeWndPresent = true, OpenStatus = false, ConversionMode = ImeModeCategory.Alphanumeric };
            var i2 = new ImeEvidence { Checked = true, ImeWndPresent = true, OpenStatus = false, ConversionMode = ImeModeCategory.Alphanumeric };
            Check(i1.SameAs(i2));
            i2.ConversionMode = ImeModeCategory.Native;
            Check(!i1.SameAs(i2));
        }

        private static ProbeAssessmentInput RealQQ993754395Snapshot()
        {
            return new ProbeAssessmentInput {
                Product = Product.QQ,
                AppVerified = true,
                ForegroundTarget = true,
                ObservedVersion = "9.9.37.54395",
                SameWindowAndStable = true,
                HasFocusConflict = false,
                FocusedIsSingleVisibleEdit = false,
                FocusedUiaIsPassword = false,
                FocusedIsSingleVisibleGroup = true,
                Native = new NativeTopologyEvidence {
                    Evaluated = true,
                    ActiveEqualsRoot = false,
                    ActiveRootMatches = true,
                    IsWin32Child = false,
                    ActiveHasWsChild = false,
                    ActiveHasWsPopup = false,
                    ActiveHasOwner = true,
                    GaParentMatchesRoot = true,
                    GaRootOwnerMatchesRoot = false,
                    GuiThreadInfoOk = true,
                    FocusRelation = FocusHwndRelation.EqualsActive,
                    FocusClass = WinClassCategory.Edit,
                    FocusSingleLinePasswordEdit = false,
                    FocusReparentedSingleLinePasswordEdit = true,
                    FocusEnumeratedAsChildOfRoot = true,
                    FocusVisible = true,
                    FocusEnabled = true,
                    FocusReadOnly = false,
                    HasCaret = true,
                    CaretBlinking = true,
                    CaretMatchesFocusHwnd = true,
                    CaretRectNonEmpty = true,
                    ChildEnumOk = true,
                    ChildEnumTruncated = false,
                    VisibleChildHwnds = 3,
                    SamePidChildHwnds = 2,
                    SamePublisherForeignPidHwnds = 1,
                    OtherPidChildHwnds = 0,
                    VisibleEditChildHwnds = 1,
                    VisiblePasswordEditChildHwnds = 1,
                    ChromeRenderChildHwnds = 1,
                    CustomChildHwnds = 0
                },
                Deep = new DeepUiaEvidence {
                    Evaluated = true,
                    MaxDepthReached = 3,
                    NodesVisited = 3,
                    ReachedLeafOnly = true,
                    GroupCount = 3,
                    ControlViewEditCount = 1,
                    ControlViewPasswordCount = 0,
                    RawViewEditCount = 1,
                    RawViewPasswordCount = 0,
                    RawViewNonControlEditCount = 0,
                    RawViewForeignPidCount = 0,
                    FocusedCount = 1,
                    FocusedRole = NodeRole.Group,
                    FocusedVisible = true,
                    FocusedEnabled = true,
                    FocusedFocusable = true,
                    FocusedUiaIsPassword = false,
                    FocusedFramework = FrameworkCategory.Chrome,
                    FocusedAriaRole = AriaRoleCategory.Group,
                    FocusedIsControlElement = true,
                    FocusedHasDistinctNativeHwnd = false
                },
                CaretMsaa = new CaretAndMsaaEvidence {
                    MsaaCaretChecked = true,
                    MsaaCaretPresent = true,
                    MsaaCaretVisible = true,
                    MsaaClientChecked = true,
                    MsaaFocusPresent = true,
                    MsaaFocusRole = MsaaRoleCategory.Text,
                    MsaaFocusProtected = true,
                    MsaaFocusFocused = true,
                    MsaaFocusReadOnly = false
                },
                Ime = new ImeEvidence()
            };
        }

        private static void TestReparentedNativePasswordEditProof()
        {
            // 1) Exact replay of verified real QQ 9.9.37.54395 --qq-probe snapshot.
            // Layer 3 proves reparented native password edit; Layer 4 MUST stay DegradeToL4ProtectedAssist
            // because QQRule.WriteCapabilityVerified is false.
            var realQQ = RealQQ993754395Snapshot();
            var r = ProbePolicy.Evaluate(realQQ);
            Check(r.RuleStatus == RuleVersionStatus.Matched &&
                  r.RuleVersion == "qq-nt-p0.9-r2" &&
                  r.Layer1 == Layer1Context.VerifiedMatched &&
                  r.Layer2 == Layer2Target.ProtectedPasswordEdit &&
                  r.Layer3 == Layer3PasswordProof.ConfirmedReparentedNativePasswordEdit &&
                  r.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            // 2) Same snapshot with a local write-verified L2 rule -> AllowL2RuleAutofill.
            var writeVerifiedRule = new AppAdapterRule {
                Product = Product.QQ,
                VerifiedVersion = "9.9.37.54395",
                RuleVersion = "qq-local-write-verified-test",
                RequireExactVersion = true,
                AllowAutoFillOnlyWithHardProof = true,
                AllowReparentedNativeEditProof = true,
                WriteCapabilityVerified = true
            };
            r = ProbePolicy.Evaluate(RealQQ993754395Snapshot(), writeVerifiedRule);
            Check(r.Layer1 == Layer1Context.VerifiedMatched &&
                  r.Layer2 == Layer2Target.ProtectedPasswordEdit &&
                  r.Layer3 == Layer3PasswordProof.ConfirmedReparentedNativePasswordEdit &&
                  r.Layer4 == Layer4Action.AllowL2RuleAutofill);

            // 3) Negative case: version drift (9.9.38.0) -> VerifiedVersionDrift, Unproven, DegradeToL4ProtectedAssist.
            var drifted = RealQQ993754395Snapshot();
            drifted.ObservedVersion = "9.9.38.0";
            r = ProbePolicy.Evaluate(drifted);
            Check(r.RuleStatus == RuleVersionStatus.VersionDrift &&
                  r.Layer1 == Layer1Context.VerifiedVersionDrift &&
                  r.Layer2 == Layer2Target.FocusedGroupWithCaretSignal &&
                  r.Layer3 == Layer3PasswordProof.Unproven &&
                  r.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);
            r = ProbePolicy.Evaluate(drifted, writeVerifiedRule);
            Check(r.Layer1 == Layer1Context.VerifiedVersionDrift &&
                  r.Layer3 == Layer3PasswordProof.Unproven &&
                  r.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            // 4) Negative case: generic app / rule without AllowReparentedNativeEditProof -> Unproven.
            var noReparentRule = new AppAdapterRule {
                Product = Product.QQ,
                VerifiedVersion = "9.9.37.54395",
                RuleVersion = "generic-no-reparent",
                RequireExactVersion = true,
                AllowAutoFillOnlyWithHardProof = true,
                AllowReparentedNativeEditProof = false,
                WriteCapabilityVerified = true
            };
            r = ProbePolicy.Evaluate(RealQQ993754395Snapshot(), noReparentRule);
            Check(r.Layer1 == Layer1Context.VerifiedMatched &&
                  r.Layer2 == Layer2Target.FocusedGroupWithCaretSignal &&
                  r.Layer3 == Layer3PasswordProof.Unproven &&
                  r.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            // 5) Single-condition ablations: dropping ANY ONE hard condition MUST revert to Layer3 = Unproven.
            Action<ProbeAssessmentInput>[] ablations = {
                x => x.Native.FocusEnumeratedAsChildOfRoot = false,
                x => x.Native.VisiblePasswordEditChildHwnds = 2,
                x => x.Native.VisiblePasswordEditChildHwnds = 0,
                x => x.Native.OtherPidChildHwnds = 1,
                x => x.CaretMsaa.MsaaFocusProtected = false,
                x => x.CaretMsaa.MsaaFocusProtected = null,
                x => x.CaretMsaa.MsaaFocusRole = MsaaRoleCategory.Grouping,
                x => x.Native.CaretMatchesFocusHwnd = false,
                x => x.Native.CaretBlinking = false,
                x => x.Native.HasCaret = false,
                x => x.Native.CaretRectNonEmpty = false,
                x => x.Native.FocusReparentedSingleLinePasswordEdit = false,
                x => x.Native.FocusReadOnly = true,
                x => x.Native.FocusVisible = false,
                x => x.Native.FocusEnabled = false,
                x => x.Native.GuiThreadInfoOk = false,
                x => x.Native.ChildEnumOk = false,
                x => x.Native.ChildEnumTruncated = true,
                x => x.Native.ActiveEqualsRoot = true,
                x => x.Native.ActiveRootMatches = false,
                x => x.Native.GaParentMatchesRoot = false,
                x => x.Native.ActiveHasWsChild = true,
                x => x.Native.ActiveHasWsPopup = true,
                x => x.Native.FocusRelation = FocusHwndRelation.ChildOfRoot,
                x => x.CaretMsaa.MsaaCaretChecked = false,
                x => x.CaretMsaa.MsaaCaretPresent = false,
                x => x.CaretMsaa.MsaaCaretVisible = false,
                x => x.CaretMsaa.MsaaClientChecked = false,
                x => x.CaretMsaa.MsaaFocusPresent = false,
                x => x.CaretMsaa.MsaaFocusFocused = false,
                x => x.CaretMsaa.MsaaFocusReadOnly = true,
                x => x.SameWindowAndStable = false,
                x => x.Native = null,
                x => x.CaretMsaa = null
            };
            for (int i = 0; i < ablations.Length; i++) {
                var broken = RealQQ993754395Snapshot();
                ablations[i](broken);
                var rDefault = ProbePolicy.Evaluate(broken);
                Check(rDefault.Layer3 == Layer3PasswordProof.Unproven &&
                      rDefault.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);
                var rWrite = ProbePolicy.Evaluate(broken, writeVerifiedRule);
                Check(rWrite.Layer3 == Layer3PasswordProof.Unproven &&
                      rWrite.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);
            }
        }

        private static ProbeAssessmentInput RealQQ993754395AccountSnapshot()
        {
            return new ProbeAssessmentInput {
                Product = Product.QQ,
                AppVerified = true,
                ForegroundTarget = true,
                ObservedVersion = "9.9.37.54395",
                SameWindowAndStable = true,
                HasFocusConflict = false,
                FocusedIsSingleVisibleEdit = true,
                FocusedUiaIsPassword = false,
                FocusedIsSingleVisibleGroup = false,
                Native = new NativeTopologyEvidence {
                    Evaluated = true,
                    ActiveEqualsRoot = true,
                    ActiveRootMatches = true,
                    GuiThreadInfoOk = true,
                    FocusRelation = FocusHwndRelation.ChildOfRoot,
                    FocusClass = WinClassCategory.ChromeRenderWidgetHost,
                    FocusSingleLinePasswordEdit = false,
                    FocusReparentedSingleLinePasswordEdit = false,
                    FocusEnumeratedAsChildOfRoot = true,
                    FocusVisible = true,
                    FocusEnabled = true,
                    FocusReadOnly = false,
                    ChildEnumOk = true,
                    ChildEnumTruncated = false,
                    VisibleChildHwnds = 3,
                    SamePidChildHwnds = 2,
                    SamePublisherForeignPidHwnds = 1,
                    OtherPidChildHwnds = 0,
                    VisibleEditChildHwnds = 1,
                    VisiblePasswordEditChildHwnds = 1,
                    ChromeRenderChildHwnds = 1,
                    CustomChildHwnds = 0
                },
                Deep = new DeepUiaEvidence {
                    Evaluated = true,
                    DocumentCount = 1,
                    ControlViewEditCount = 1,
                    ControlViewPasswordCount = 0,
                    RawViewEditCount = 1,
                    RawViewPasswordCount = 0,
                    FocusedCount = 1,
                    RootAlsoFocused = true,
                    NonRootFocusedCount = 1,
                    FocusedRole = NodeRole.Edit,
                    FocusedVisible = true,
                    FocusedEnabled = true,
                    FocusedFocusable = true,
                    FocusedUiaIsPassword = false,
                    FocusedFramework = FrameworkCategory.Chrome,
                    FocusedAriaRole = AriaRoleCategory.Textbox,
                    FocusedIsControlElement = true
                },
                CaretMsaa = new CaretAndMsaaEvidence {
                    MsaaCaretChecked = true,
                    MsaaClientChecked = true
                },
                Ime = new ImeEvidence()
            };
        }

        private static bool ContainsAnyDigit(string s)
        {
            if (String.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++) {
                if (s[i] >= '0' && s[i] <= '9') return true;
            }
            return false;
        }

        private static void TestAnchorRectAndPairedQQ()
        {
            // 1) AnchorRect bounds & zero-coordinate-leak ToString()
            var emptyRect = new AnchorRect();
            Check(!emptyRect.IsValid && emptyRect.ToString() == "none" && !ContainsAnyDigit(emptyRect.ToString()));

            var validRect = new AnchorRect { Left = 120, Top = 240, Right = 420, Bottom = 280 };
            Check(validRect.IsValid && validRect.ToString() == "valid" && !ContainsAnyDigit(validRect.ToString()));

            var multiMonRect = new AnchorRect { Left = -1600, Top = 100, Right = -1300, Bottom = 140 };
            Check(multiMonRect.IsValid && multiMonRect.ToString() == "valid" && !ContainsAnyDigit(multiMonRect.ToString()));

            var maxEdgeRect = new AnchorRect { Left = 0, Top = 0, Right = 10000, Bottom = 10000 };
            Check(maxEdgeRect.IsValid && maxEdgeRect.ToString() == "valid");

            Check(!(new AnchorRect { Left = 100, Top = 100, Right = 100, Bottom = 140 }).IsValid);
            Check(!(new AnchorRect { Left = 100, Top = 140, Right = 200, Bottom = 140 }).IsValid);
            Check(!(new AnchorRect { Left = 200, Top = 100, Right = 100, Bottom = 140 }).IsValid);
            Check(!(new AnchorRect { Left = 0, Top = 0, Right = 10001, Bottom = 40 }).IsValid);
            Check(!(new AnchorRect { Left = 0, Top = 0, Right = 40, Bottom = 10001 }).IsValid);
            Check(!(new AnchorRect { Left = Int32.MinValue, Top = 0, Right = Int32.MaxValue, Bottom = 40 }).IsValid);
            Check((new AnchorRect { Left = 10, Top = 20, Right = 10, Bottom = 20 }).ToString() == "none");

            // 1b) AnchorRect.IsInside & ProbePolicy.SelectVisualAnchor
            var rootWin = new AnchorRect { Left = 400, Top = 200, Right = 820, Bottom = 720 };
            var nativeInside = new AnchorRect { Left = 460, Top = 420, Right = 760, Bottom = 460 };
            var nativeOffscreen = new AnchorRect { Left = 2400, Top = 1400, Right = 2600, Bottom = 1440 };
            var uiaInside = new AnchorRect { Left = 450, Top = 415, Right = 770, Bottom = 465 };
            var uiaOutside = new AnchorRect { Left = 900, Top = 415, Right = 1100, Bottom = 465 };
            var edgeToleranceOk = new AnchorRect { Left = 392, Top = 192, Right = 828, Bottom = 728 };
            var edgeToleranceFail = new AnchorRect { Left = 391, Top = 200, Right = 820, Bottom = 720 };

            Check(nativeInside.IsInside(rootWin, 8));
            Check(edgeToleranceOk.IsInside(rootWin, 8));
            Check(!edgeToleranceFail.IsInside(rootWin, 8));
            Check(!nativeOffscreen.IsInside(rootWin, 8));
            Check(!emptyRect.IsInside(rootWin, 8));
            Check(!nativeInside.IsInside(emptyRect, 8));

            // Reparented password Edit inside rootRect -> selects nativeAnchor
            var selPwNative = ProbePolicy.SelectVisualAnchor(nativeInside, uiaInside, rootWin, true);
            Check(selPwNative.IsValid && selPwNative.Left == nativeInside.Left && selPwNative.Top == nativeInside.Top);

            // Reparented password Edit off-screen outside rootRect + UIA Group inside rootRect -> selects uiaAnchor
            var selPwFallback = ProbePolicy.SelectVisualAnchor(nativeOffscreen, uiaInside, rootWin, true);
            Check(selPwFallback.IsValid && selPwFallback.Left == uiaInside.Left && selPwFallback.Top == uiaInside.Top);

            // Both outside rootRect -> returns invalid AnchorRect (never clamps off-screen HWND to corner)
            var selPwBothOut = ProbePolicy.SelectVisualAnchor(nativeOffscreen, uiaOutside, rootWin, true);
            Check(!selPwBothOut.IsValid);

            // Reparented password with invalid rootRect -> allows valid nativeAnchor, rejects unverified uiaAnchor fallback
            var selPwNoRoot = ProbePolicy.SelectVisualAnchor(nativeInside, uiaInside, emptyRect, true);
            Check(selPwNoRoot.IsValid && selPwNoRoot.Left == nativeInside.Left);
            var selPwNoRootNoNative = ProbePolicy.SelectVisualAnchor(emptyRect, uiaInside, emptyRect, true);
            Check(!selPwNoRootNoNative.IsValid);

            // Account box inside vs outside rootRect
            var selAcctIn = ProbePolicy.SelectVisualAnchor(nativeOffscreen, uiaInside, rootWin, false);
            Check(selAcctIn.IsValid && selAcctIn.Left == uiaInside.Left && selAcctIn.Top == uiaInside.Top);
            var selAcctOut = ProbePolicy.SelectVisualAnchor(nativeInside, uiaOutside, rootWin, false);
            Check(!selAcctOut.IsValid);
            var selAcctNoRoot = ProbePolicy.SelectVisualAnchor(emptyRect, uiaInside, emptyRect, false);
            Check(selAcctNoRoot.IsValid && selAcctNoRoot.Left == uiaInside.Left);

            var writeVerifiedRule = new AppAdapterRule {
                Product = Product.QQ,
                VerifiedVersion = "9.9.37.54395",
                RuleVersion = "qq-local-write-verified-test",
                RequireExactVersion = true,
                AllowAutoFillOnlyWithHardProof = true,
                AllowReparentedNativeEditProof = true,
                WriteCapabilityVerified = true
            };

            // 2) Real QQ password snapshot + valid rect -> PairedReparentedPasswordEdit, preview=true, autofill=false
            var pwPaired = ProbePolicy.EvaluatePairedQQ(RealQQ993754395Snapshot(), true);
            Check(pwPaired.Field == PairedFieldKind.PairedReparentedPasswordEdit &&
                  pwPaired.CanShowPreviewPopup &&
                  !pwPaired.CanAllowAutofill &&
                  pwPaired.Base.Layer3 == Layer3PasswordProof.ConfirmedReparentedNativePasswordEdit &&
                  pwPaired.Base.Layer4 == Layer4Action.DegradeToL4ProtectedAssist);

            // 3) Real QQ account snapshot (RootAlsoFocused=true, NonRootFocusedCount=1) + valid rect -> PairedAccountEdit, preview=true, autofill=false
            var acctPaired = ProbePolicy.EvaluatePairedQQ(RealQQ993754395AccountSnapshot(), true);
            Check(acctPaired.Field == PairedFieldKind.PairedAccountEdit &&
                  acctPaired.CanShowPreviewPopup &&
                  !acctPaired.CanAllowAutofill &&
                  acctPaired.Base.Layer1 == Layer1Context.VerifiedMatched);

            // Also works when root is not co-focused
            var acctNoCoFocus = RealQQ993754395AccountSnapshot();
            acctNoCoFocus.Deep.RootAlsoFocused = false;
            var r = ProbePolicy.EvaluatePairedQQ(acctNoCoFocus, true);
            Check(r.Field == PairedFieldKind.PairedAccountEdit && r.CanShowPreviewPopup && !r.CanAllowAutofill);

            // 4) Local rule with WriteCapabilityVerified=true -> CanAllowAutofill=true on BOTH paired fields
            var pwWrite = ProbePolicy.EvaluatePairedQQ(RealQQ993754395Snapshot(), true, writeVerifiedRule);
            Check(pwWrite.Field == PairedFieldKind.PairedReparentedPasswordEdit &&
                  pwWrite.CanShowPreviewPopup &&
                  pwWrite.CanAllowAutofill);

            var acctWrite = ProbePolicy.EvaluatePairedQQ(RealQQ993754395AccountSnapshot(), true, writeVerifiedRule);
            Check(acctWrite.Field == PairedFieldKind.PairedAccountEdit &&
                  acctWrite.CanShowPreviewPopup &&
                  acctWrite.CanAllowAutofill);

            // 5) Negative: Chat/search window (VisiblePasswordEditChildHwnds == 0) -> NotLoginForm
            var chatWin = RealQQ993754395AccountSnapshot();
            chatWin.Native.VisiblePasswordEditChildHwnds = 0;
            r = ProbePolicy.EvaluatePairedQQ(chatWin, true);
            Check(r.Field == PairedFieldKind.NotLoginForm && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            // 6) Negative: Two ordinary edits (ControlViewEditCount == 2) -> Ambiguous
            var twoEdits = RealQQ993754395AccountSnapshot();
            twoEdits.Deep.ControlViewEditCount = 2;
            r = ProbePolicy.EvaluatePairedQQ(twoEdits, true);
            Check(r.Field == PairedFieldKind.Ambiguous && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            // 7) Negative: Two visible password edits (VisiblePasswordEditChildHwnds == 2) -> Ambiguous
            var twoPwEdits = RealQQ993754395AccountSnapshot();
            twoPwEdits.Native.VisiblePasswordEditChildHwnds = 2;
            r = ProbePolicy.EvaluatePairedQQ(twoPwEdits, true);
            Check(r.Field == PairedFieldKind.Ambiguous && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            // 8) Negative: Focused option Group / Button / Document -> None
            NodeRole[] nonEditRoles = { NodeRole.Group, NodeRole.Button, NodeRole.Document, NodeRole.Other };
            for (int i = 0; i < nonEditRoles.Length; i++) {
                var nonEdit = RealQQ993754395AccountSnapshot();
                nonEdit.FocusedIsSingleVisibleEdit = false;
                nonEdit.FocusedIsSingleVisibleGroup = (nonEditRoles[i] == NodeRole.Group);
                nonEdit.Deep.FocusedRole = nonEditRoles[i];
                r = ProbePolicy.EvaluatePairedQQ(nonEdit, true);
                Check(r.Field == PairedFieldKind.None && !r.CanShowPreviewPopup && !r.CanAllowAutofill);
            }

            // 9) Negative: Root-only focus (NonRootFocusedCount == 0, RootAlsoFocused == true) -> None
            var rootOnly = RealQQ993754395AccountSnapshot();
            rootOnly.FocusedIsSingleVisibleEdit = false;
            rootOnly.Deep.NonRootFocusedCount = 0;
            rootOnly.Deep.RootAlsoFocused = true;
            rootOnly.Deep.FocusedCount = 1;
            rootOnly.Deep.FocusedRole = NodeRole.Root;
            r = ProbePolicy.EvaluatePairedQQ(rootOnly, true);
            Check(r.Field == PairedFieldKind.None && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            // 10) Negative: Focus conflict (NonRootFocusedCount == 2) -> None
            var conflictAcct = RealQQ993754395AccountSnapshot();
            conflictAcct.Deep.NonRootFocusedCount = 2;
            r = ProbePolicy.EvaluatePairedQQ(conflictAcct, true);
            Check(r.Field == PairedFieldKind.None && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            var conflictPw = RealQQ993754395Snapshot();
            conflictPw.Deep.NonRootFocusedCount = 2;
            r = ProbePolicy.EvaluatePairedQQ(conflictPw, true, writeVerifiedRule);
            Check(r.Field == PairedFieldKind.None && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            // 11) Negative: Version drift (9.9.38.0) -> NotLoginForm
            var driftAcct = RealQQ993754395AccountSnapshot();
            driftAcct.ObservedVersion = "9.9.38.0";
            r = ProbePolicy.EvaluatePairedQQ(driftAcct, true, writeVerifiedRule);
            Check(r.Field == PairedFieldKind.NotLoginForm && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            var driftPw = RealQQ993754395Snapshot();
            driftPw.ObservedVersion = "9.9.38.0";
            r = ProbePolicy.EvaluatePairedQQ(driftPw, true, writeVerifiedRule);
            Check(r.Field == PairedFieldKind.NotLoginForm && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            // 12) Negative: Foreign untrusted child (OtherPidChildHwnds == 1) -> NotLoginForm
            var foreignAcct = RealQQ993754395AccountSnapshot();
            foreignAcct.Native.OtherPidChildHwnds = 1;
            r = ProbePolicy.EvaluatePairedQQ(foreignAcct, true, writeVerifiedRule);
            Check(r.Field == PairedFieldKind.NotLoginForm && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            var foreignPw = RealQQ993754395Snapshot();
            foreignPw.Native.OtherPidChildHwnds = 1;
            r = ProbePolicy.EvaluatePairedQQ(foreignPw, true, writeVerifiedRule);
            Check(r.Field == PairedFieldKind.NotLoginForm && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            // 13) Negative: Invalid anchor rect (hasValidAnchorRect == false) -> CanShowPreviewPopup = false, CanAllowAutofill = false
            r = ProbePolicy.EvaluatePairedQQ(RealQQ993754395AccountSnapshot(), false, writeVerifiedRule);
            Check(r.Field == PairedFieldKind.None && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            r = ProbePolicy.EvaluatePairedQQ(RealQQ993754395Snapshot(), false, writeVerifiedRule);
            Check(r.Field == PairedFieldKind.None && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            // 14) Negative: Null / unverified / background / non-QQ product -> NotLoginForm
            r = ProbePolicy.EvaluatePairedQQ(null, true);
            Check(r.Field == PairedFieldKind.NotLoginForm && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            var bgAcct = RealQQ993754395AccountSnapshot();
            bgAcct.ForegroundTarget = false;
            r = ProbePolicy.EvaluatePairedQQ(bgAcct, true);
            Check(r.Field == PairedFieldKind.NotLoginForm && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            var unverifiedAcct = RealQQ993754395AccountSnapshot();
            unverifiedAcct.AppVerified = false;
            r = ProbePolicy.EvaluatePairedQQ(unverifiedAcct, true);
            Check(r.Field == PairedFieldKind.NotLoginForm && !r.CanShowPreviewPopup && !r.CanAllowAutofill);

            // 15) Single-condition ablations on PairedAccountEdit
            Action<ProbeAssessmentInput>[] accountAblations = {
                x => x.Deep.DocumentCount = 0,
                x => x.Deep.DocumentCount = 2,
                x => x.Deep.ControlViewEditCount = 0,
                x => x.Deep.ControlViewPasswordCount = 1,
                x => x.Deep.FocusedVisible = false,
                x => x.Deep.FocusedEnabled = false,
                x => x.Deep.FocusedFocusable = false,
                x => x.Deep.FocusedUiaIsPassword = true,
                x => x.Deep.FocusedUiaIsPassword = null,
                x => x.Deep.Evaluated = false,
                x => x.Deep.TreeQueryTruncated = true,
                x => x.Native.FocusReparentedSingleLinePasswordEdit = true,
                x => x.SameWindowAndStable = false
            };
            for (int i = 0; i < accountAblations.Length; i++) {
                var broken = RealQQ993754395AccountSnapshot();
                accountAblations[i](broken);
                var rb = ProbePolicy.EvaluatePairedQQ(broken, true, writeVerifiedRule);
                Check(rb.Field == PairedFieldKind.None && !rb.CanShowPreviewPopup && !rb.CanAllowAutofill);
            }

            Action<ProbeAssessmentInput>[] nativeFailClosed = {
                x => x.Native = null,
                x => x.Native.Evaluated = false,
                x => x.Native.ChildEnumOk = false,
                x => x.Native.ChildEnumTruncated = true
            };
            for (int i = 0; i < nativeFailClosed.Length; i++) {
                var broken = RealQQ993754395AccountSnapshot();
                nativeFailClosed[i](broken);
                var rb = ProbePolicy.EvaluatePairedQQ(broken, true, writeVerifiedRule);
                Check(rb.Field == PairedFieldKind.NotLoginForm && !rb.CanShowPreviewPopup && !rb.CanAllowAutofill);
            }
        }

        internal static int Run()
        {
            count = 0;
            TestMappers();
            TestVersionRulesAndLayer1();
            TestHardProofsAndVersionDrift();
            TestAntiPromotionGroupInvariants();
            TestReparentedNativePasswordEditProof();
            TestConflictsAndEquality();
            TestAnchorRectAndPairedQQ();
            return count;
        }
    }
}
