using System;

namespace FieldObserver
{
    // Fixed non-content allowlist categories. Raw OS strings never leave the reader.
    internal enum WinClassCategory
    {
        Unknown, Edit, ChromeWidgetWin, ChromeRenderWidgetHost, IntermediateD3D, Static, Button, Other
    }

    internal enum FrameworkCategory
    {
        Unknown, Chrome, Win32, WPF, XAML, Qt, DirectUI, Other
    }

    [Flags]
    internal enum FrameworkFlags
    {
        None = 0,
        Chrome = 1,
        Win32 = 2,
        WPF = 4,
        XAML = 8,
        Qt = 16,
        DirectUI = 32,
        Other = 64,
        Unknown = 128
    }

    internal enum AriaRoleCategory
    {
        Unknown, None, Textbox, Searchbox, Group, Radiogroup, Form, Dialog, Region, Combobox, Other
    }

    [Flags]
    internal enum AriaRoleFlags
    {
        None = 0,
        Textbox = 1,
        Searchbox = 2,
        Group = 4,
        Radiogroup = 8,
        Form = 16,
        Dialog = 32,
        Region = 64,
        Combobox = 128,
        Other = 256,
        Unknown = 512
    }

    internal enum MsaaRoleCategory
    {
        Unknown, Text, Grouping, Client, Document, Window, Pane, PushButton, Other
    }

    internal enum FocusHwndRelation
    {
        Unknown, None, EqualsRoot, EqualsActive, ChildOfRoot, SamePidOther, ForeignPid
    }

    internal enum ImeModeCategory
    {
        Unknown, Unavailable, Alphanumeric, Native
    }

    internal enum RuleVersionStatus
    {
        Matched, VersionDrift, UnknownVersion, UnverifiedApp
    }

    internal enum Layer1Context
    {
        VerifiedMatched, VerifiedVersionDrift, BackgroundOrMissing, Unverified
    }

    internal enum Layer2Target
    {
        StandardEdit, ProtectedPasswordEdit, FocusedGroupWithCaretSignal, FocusedGroupWithoutCaret, Conflict, Unknown
    }

    internal enum Layer3PasswordProof
    {
        Unproven, ConfirmedUiaPasswordEdit, ConfirmedNativePasswordEdit, ConfirmedReparentedNativePasswordEdit
    }

    internal enum Layer4Action
    {
        Deny, DegradeToL4ProtectedAssist, AllowStandardAutofill, AllowL2RuleAutofill
    }

    internal enum PairedFieldKind
    {
        None, PairedAccountEdit, PairedReparentedPasswordEdit, Ambiguous, NotLoginForm
    }

    // Strictly in-memory physical-pixel bounding rectangle for popup positioning.
    // NEVER exposes numeric coordinates via ToString() or logs.
    internal struct AnchorRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public bool IsValid
        {
            get
            {
                long w = (long)Right - Left;
                long h = (long)Bottom - Top;
                return w > 0 && h > 0 && w <= 10000 && h <= 10000;
            }
        }

        public bool IsInside(AnchorRect container, int tolerance)
        {
            return IsValid && container.IsValid &&
                (long)Left >= (long)container.Left - tolerance &&
                (long)Top >= (long)container.Top - tolerance &&
                (long)Right <= (long)container.Right + tolerance &&
                (long)Bottom <= (long)container.Bottom + tolerance;
        }

        public override string ToString()
        {
            return IsValid ? "valid" : "none";
        }
    }

    internal static class ProbeMappers
    {
        public static WinClassCategory MapClass(string raw)
        {
            if (String.IsNullOrEmpty(raw)) return WinClassCategory.Unknown;
            string s = raw.Trim();
            if (s.Length == 0) return WinClassCategory.Unknown;
            if (String.Equals(s, "Edit", StringComparison.OrdinalIgnoreCase)) return WinClassCategory.Edit;
            if (s.StartsWith("Chrome_WidgetWin_", StringComparison.OrdinalIgnoreCase)) return WinClassCategory.ChromeWidgetWin;
            if (String.Equals(s, "Chrome_RenderWidgetHostHWND", StringComparison.OrdinalIgnoreCase))
                return WinClassCategory.ChromeRenderWidgetHost;
            if (String.Equals(s, "Intermediate D3D Window", StringComparison.OrdinalIgnoreCase))
                return WinClassCategory.IntermediateD3D;
            if (String.Equals(s, "Static", StringComparison.OrdinalIgnoreCase)) return WinClassCategory.Static;
            if (String.Equals(s, "Button", StringComparison.OrdinalIgnoreCase)) return WinClassCategory.Button;
            return WinClassCategory.Other;
        }

        public static FrameworkCategory MapFramework(string raw)
        {
            if (String.IsNullOrEmpty(raw)) return FrameworkCategory.Unknown;
            string s = raw.Trim();
            if (s.Length == 0) return FrameworkCategory.Unknown;
            if (String.Equals(s, "Chrome", StringComparison.OrdinalIgnoreCase)) return FrameworkCategory.Chrome;
            if (String.Equals(s, "Win32", StringComparison.OrdinalIgnoreCase)) return FrameworkCategory.Win32;
            if (String.Equals(s, "WPF", StringComparison.OrdinalIgnoreCase)) return FrameworkCategory.WPF;
            if (String.Equals(s, "XAML", StringComparison.OrdinalIgnoreCase)) return FrameworkCategory.XAML;
            if (String.Equals(s, "Qt", StringComparison.OrdinalIgnoreCase)) return FrameworkCategory.Qt;
            if (String.Equals(s, "DirectUI", StringComparison.OrdinalIgnoreCase)) return FrameworkCategory.DirectUI;
            return FrameworkCategory.Other;
        }

        public static FrameworkFlags ToFrameworkFlag(FrameworkCategory cat)
        {
            switch (cat) {
                case FrameworkCategory.Chrome: return FrameworkFlags.Chrome;
                case FrameworkCategory.Win32: return FrameworkFlags.Win32;
                case FrameworkCategory.WPF: return FrameworkFlags.WPF;
                case FrameworkCategory.XAML: return FrameworkFlags.XAML;
                case FrameworkCategory.Qt: return FrameworkFlags.Qt;
                case FrameworkCategory.DirectUI: return FrameworkFlags.DirectUI;
                case FrameworkCategory.Other: return FrameworkFlags.Other;
                default: return FrameworkFlags.Unknown;
            }
        }

        public static AriaRoleCategory MapAriaRole(string raw)
        {
            if (raw == null) return AriaRoleCategory.Unknown;
            string s = raw.Trim();
            if (s.Length == 0) return AriaRoleCategory.None;
            if (String.Equals(s, "textbox", StringComparison.OrdinalIgnoreCase)) return AriaRoleCategory.Textbox;
            if (String.Equals(s, "searchbox", StringComparison.OrdinalIgnoreCase)) return AriaRoleCategory.Searchbox;
            if (String.Equals(s, "group", StringComparison.OrdinalIgnoreCase)) return AriaRoleCategory.Group;
            if (String.Equals(s, "radiogroup", StringComparison.OrdinalIgnoreCase)) return AriaRoleCategory.Radiogroup;
            if (String.Equals(s, "form", StringComparison.OrdinalIgnoreCase)) return AriaRoleCategory.Form;
            if (String.Equals(s, "dialog", StringComparison.OrdinalIgnoreCase)) return AriaRoleCategory.Dialog;
            if (String.Equals(s, "region", StringComparison.OrdinalIgnoreCase)) return AriaRoleCategory.Region;
            if (String.Equals(s, "combobox", StringComparison.OrdinalIgnoreCase)) return AriaRoleCategory.Combobox;
            return AriaRoleCategory.Other;
        }

        public static AriaRoleCategory MapAriaRoleObject(object raw)
        {
            if (raw == null) return AriaRoleCategory.Unknown;
            string s = raw as string;
            if (s == null) return AriaRoleCategory.Unknown;
            return MapAriaRole(s);
        }

        public static AriaRoleFlags ToAriaRoleFlag(AriaRoleCategory cat)
        {
            switch (cat) {
                case AriaRoleCategory.None: return AriaRoleFlags.None;
                case AriaRoleCategory.Textbox: return AriaRoleFlags.Textbox;
                case AriaRoleCategory.Searchbox: return AriaRoleFlags.Searchbox;
                case AriaRoleCategory.Group: return AriaRoleFlags.Group;
                case AriaRoleCategory.Radiogroup: return AriaRoleFlags.Radiogroup;
                case AriaRoleCategory.Form: return AriaRoleFlags.Form;
                case AriaRoleCategory.Dialog: return AriaRoleFlags.Dialog;
                case AriaRoleCategory.Region: return AriaRoleFlags.Region;
                case AriaRoleCategory.Combobox: return AriaRoleFlags.Combobox;
                case AriaRoleCategory.Other: return AriaRoleFlags.Other;
                default: return AriaRoleFlags.Unknown;
            }
        }

        public static MsaaRoleCategory MapMsaaRole(int? roleId)
        {
            if (!roleId.HasValue || roleId.Value <= 0) return MsaaRoleCategory.Unknown;
            switch (roleId.Value) {
                case 42: return MsaaRoleCategory.Text;
                case 20: return MsaaRoleCategory.Grouping;
                case 10: return MsaaRoleCategory.Client;
                case 15: return MsaaRoleCategory.Document;
                case 9: return MsaaRoleCategory.Window;
                case 16: return MsaaRoleCategory.Pane;
                case 43: return MsaaRoleCategory.PushButton;
                default: return MsaaRoleCategory.Other;
            }
        }
    }

    internal sealed class NativeTopologyEvidence
    {
        public bool Evaluated { get; set; }
        public bool ActiveEqualsRoot { get; set; }
        public bool ActiveRootMatches { get; set; }
        public bool IsWin32Child { get; set; }
        public bool ActiveHasWsChild { get; set; }
        public bool ActiveHasWsPopup { get; set; }
        public bool ActiveHasOwner { get; set; }
        public bool GaParentMatchesRoot { get; set; }
        public bool GaRootOwnerMatchesRoot { get; set; }

        public bool GuiThreadInfoOk { get; set; }
        public FocusHwndRelation FocusRelation { get; set; }
        public WinClassCategory FocusClass { get; set; }
        public bool FocusSingleLinePasswordEdit { get; set; }
        public bool FocusReparentedSingleLinePasswordEdit { get; set; }
        public bool FocusEnumeratedAsChildOfRoot { get; set; }
        public bool FocusVisible { get; set; }
        public bool FocusEnabled { get; set; }
        public bool FocusReadOnly { get; set; }

        public bool HasCaret { get; set; }
        public bool CaretBlinking { get; set; }
        public bool CaretMatchesFocusHwnd { get; set; }
        public bool CaretRectNonEmpty { get; set; }

        public bool ChildEnumOk { get; set; }
        public int VisibleChildHwnds { get; set; }
        public int SamePidChildHwnds { get; set; }
        public int SamePublisherForeignPidHwnds { get; set; }
        public int OtherPidChildHwnds { get; set; }
        public int VisibleEditChildHwnds { get; set; }
        public int VisiblePasswordEditChildHwnds { get; set; }
        public int ChromeRenderChildHwnds { get; set; }
        public int CustomChildHwnds { get; set; }
        public bool ChildEnumTruncated { get; set; }

        public bool SameAs(NativeTopologyEvidence o)
        {
            if (o == null) return false;
            return Evaluated == o.Evaluated &&
                ActiveEqualsRoot == o.ActiveEqualsRoot &&
                ActiveRootMatches == o.ActiveRootMatches &&
                IsWin32Child == o.IsWin32Child &&
                ActiveHasWsChild == o.ActiveHasWsChild &&
                ActiveHasWsPopup == o.ActiveHasWsPopup &&
                ActiveHasOwner == o.ActiveHasOwner &&
                GaParentMatchesRoot == o.GaParentMatchesRoot &&
                GaRootOwnerMatchesRoot == o.GaRootOwnerMatchesRoot &&
                GuiThreadInfoOk == o.GuiThreadInfoOk &&
                FocusRelation == o.FocusRelation &&
                FocusClass == o.FocusClass &&
                FocusSingleLinePasswordEdit == o.FocusSingleLinePasswordEdit &&
                FocusReparentedSingleLinePasswordEdit == o.FocusReparentedSingleLinePasswordEdit &&
                FocusEnumeratedAsChildOfRoot == o.FocusEnumeratedAsChildOfRoot &&
                FocusVisible == o.FocusVisible &&
                FocusEnabled == o.FocusEnabled &&
                FocusReadOnly == o.FocusReadOnly &&
                HasCaret == o.HasCaret &&
                CaretBlinking == o.CaretBlinking &&
                CaretMatchesFocusHwnd == o.CaretMatchesFocusHwnd &&
                CaretRectNonEmpty == o.CaretRectNonEmpty &&
                ChildEnumOk == o.ChildEnumOk &&
                VisibleChildHwnds == o.VisibleChildHwnds &&
                SamePidChildHwnds == o.SamePidChildHwnds &&
                SamePublisherForeignPidHwnds == o.SamePublisherForeignPidHwnds &&
                OtherPidChildHwnds == o.OtherPidChildHwnds &&
                VisibleEditChildHwnds == o.VisibleEditChildHwnds &&
                VisiblePasswordEditChildHwnds == o.VisiblePasswordEditChildHwnds &&
                ChromeRenderChildHwnds == o.ChromeRenderChildHwnds &&
                CustomChildHwnds == o.CustomChildHwnds &&
                ChildEnumTruncated == o.ChildEnumTruncated;
        }
    }

    internal sealed class DeepUiaEvidence
    {
        public bool Evaluated { get; set; }
        public bool ParentVisibilityMissing { get; set; }
        public int MaxDepthReached { get; set; }
        public int NodesVisited { get; set; }
        public bool HitDepthLimit { get; set; }
        public bool HitNodeLimit { get; set; }
        public bool ReachedLeafOnly { get; set; }

        public int EditCount { get; set; }
        public int ProtectedEditCount { get; set; }
        public int LegacyProtectedCount { get; set; }
        public int GroupCount { get; set; }
        public int PaneCount { get; set; }
        public int CustomCount { get; set; }
        public int DocumentCount { get; set; }
        public int TextCount { get; set; }
        public int ButtonCount { get; set; }
        public int OtherCount { get; set; }

        public int NonControlElementCount { get; set; }
        public int DistinctNativeHwndCount { get; set; }
        public int ForeignPidCount { get; set; }
        public int SamePublisherForeignPidCount { get; set; }
        public int OtherForeignPidCount { get; set; }

        public int ControlViewEditCount { get; set; }
        public int ControlViewPasswordCount { get; set; }
        public int RawViewEditCount { get; set; }
        public int RawViewPasswordCount { get; set; }
        public int RawViewNonControlEditCount { get; set; }
        public int RawViewForeignPidCount { get; set; }

        public FrameworkCategory FocusedFramework { get; set; }
        public AriaRoleCategory FocusedAriaRole { get; set; }
        public bool? FocusedIsControlElement { get; set; }
        public bool FocusedHasDistinctNativeHwnd { get; set; }
        public FrameworkFlags DescendantFrameworks { get; set; }
        public AriaRoleFlags DescendantAriaRoles { get; set; }

        public bool FocusedLegacyStateAvailable { get; set; }
        public bool FocusedLegacyFocused { get; set; }
        public bool FocusedLegacyFocusable { get; set; }
        public bool FocusedLegacyProtected { get; set; }
        public bool FocusedLegacyReadOnly { get; set; }
        public bool FocusedLegacyUnavailable { get; set; }
        public bool FocusedLegacyInvisible { get; set; }
        public bool FocusedLegacyOffscreen { get; set; }

        // Focused target summary (strictly non-content).
        public int FocusedCount { get; set; }
        public bool RootAlsoFocused { get; set; }
        public int NonRootFocusedCount { get; set; }
        public NodeRole FocusedRole { get; set; }
        public bool FocusedVisible { get; set; }
        public bool FocusedEnabled { get; set; }
        public bool FocusedFocusable { get; set; }
        public bool? FocusedUiaIsPassword { get; set; }
        public bool HasFocusConflict { get; set; }
        public bool TreeQueryTruncated { get; set; }

        public bool SameAs(DeepUiaEvidence o)
        {
            if (o == null) return false;
            return Evaluated == o.Evaluated &&
                ParentVisibilityMissing == o.ParentVisibilityMissing &&
                MaxDepthReached == o.MaxDepthReached &&
                NodesVisited == o.NodesVisited &&
                HitDepthLimit == o.HitDepthLimit &&
                HitNodeLimit == o.HitNodeLimit &&
                ReachedLeafOnly == o.ReachedLeafOnly &&
                EditCount == o.EditCount &&
                ProtectedEditCount == o.ProtectedEditCount &&
                LegacyProtectedCount == o.LegacyProtectedCount &&
                GroupCount == o.GroupCount &&
                PaneCount == o.PaneCount &&
                CustomCount == o.CustomCount &&
                DocumentCount == o.DocumentCount &&
                TextCount == o.TextCount &&
                ButtonCount == o.ButtonCount &&
                OtherCount == o.OtherCount &&
                NonControlElementCount == o.NonControlElementCount &&
                DistinctNativeHwndCount == o.DistinctNativeHwndCount &&
                ForeignPidCount == o.ForeignPidCount &&
                SamePublisherForeignPidCount == o.SamePublisherForeignPidCount &&
                OtherForeignPidCount == o.OtherForeignPidCount &&
                ControlViewEditCount == o.ControlViewEditCount &&
                ControlViewPasswordCount == o.ControlViewPasswordCount &&
                RawViewEditCount == o.RawViewEditCount &&
                RawViewPasswordCount == o.RawViewPasswordCount &&
                RawViewNonControlEditCount == o.RawViewNonControlEditCount &&
                RawViewForeignPidCount == o.RawViewForeignPidCount &&
                FocusedFramework == o.FocusedFramework &&
                FocusedAriaRole == o.FocusedAriaRole &&
                FocusedIsControlElement == o.FocusedIsControlElement &&
                FocusedHasDistinctNativeHwnd == o.FocusedHasDistinctNativeHwnd &&
                DescendantFrameworks == o.DescendantFrameworks &&
                DescendantAriaRoles == o.DescendantAriaRoles &&
                FocusedLegacyStateAvailable == o.FocusedLegacyStateAvailable &&
                FocusedLegacyFocused == o.FocusedLegacyFocused &&
                FocusedLegacyFocusable == o.FocusedLegacyFocusable &&
                FocusedLegacyProtected == o.FocusedLegacyProtected &&
                FocusedLegacyReadOnly == o.FocusedLegacyReadOnly &&
                FocusedLegacyUnavailable == o.FocusedLegacyUnavailable &&
                FocusedLegacyInvisible == o.FocusedLegacyInvisible &&
                FocusedLegacyOffscreen == o.FocusedLegacyOffscreen &&
                FocusedCount == o.FocusedCount &&
                RootAlsoFocused == o.RootAlsoFocused &&
                NonRootFocusedCount == o.NonRootFocusedCount &&
                FocusedRole == o.FocusedRole &&
                FocusedVisible == o.FocusedVisible &&
                FocusedEnabled == o.FocusedEnabled &&
                FocusedFocusable == o.FocusedFocusable &&
                FocusedUiaIsPassword == o.FocusedUiaIsPassword &&
                HasFocusConflict == o.HasFocusConflict &&
                TreeQueryTruncated == o.TreeQueryTruncated;
        }
    }

    internal sealed class CaretAndMsaaEvidence
    {
        public bool? FocusedTextPattern2Available { get; set; }
        public bool? FocusedTextCaretActive { get; set; }
        public bool? DocumentTextPattern2Available { get; set; }
        public bool? DocumentTextCaretActive { get; set; }

        public bool MsaaCaretChecked { get; set; }
        public bool MsaaCaretPresent { get; set; }
        public bool? MsaaCaretVisible { get; set; }

        public bool MsaaClientChecked { get; set; }
        public bool MsaaFocusPresent { get; set; }
        public MsaaRoleCategory MsaaFocusRole { get; set; }
        public bool? MsaaFocusProtected { get; set; }
        public bool? MsaaFocusFocused { get; set; }
        public bool? MsaaFocusReadOnly { get; set; }

        public bool SameAs(CaretAndMsaaEvidence o)
        {
            if (o == null) return false;
            return FocusedTextPattern2Available == o.FocusedTextPattern2Available &&
                FocusedTextCaretActive == o.FocusedTextCaretActive &&
                DocumentTextPattern2Available == o.DocumentTextPattern2Available &&
                DocumentTextCaretActive == o.DocumentTextCaretActive &&
                MsaaCaretChecked == o.MsaaCaretChecked &&
                MsaaCaretPresent == o.MsaaCaretPresent &&
                MsaaCaretVisible == o.MsaaCaretVisible &&
                MsaaClientChecked == o.MsaaClientChecked &&
                MsaaFocusPresent == o.MsaaFocusPresent &&
                MsaaFocusRole == o.MsaaFocusRole &&
                MsaaFocusProtected == o.MsaaFocusProtected &&
                MsaaFocusFocused == o.MsaaFocusFocused &&
                MsaaFocusReadOnly == o.MsaaFocusReadOnly;
        }
    }

    internal sealed class ImeEvidence
    {
        public bool Checked { get; set; }
        public bool ImeWndPresent { get; set; }
        public bool? OpenStatus { get; set; }
        public ImeModeCategory ConversionMode { get; set; }

        public bool SameAs(ImeEvidence o)
        {
            if (o == null) return false;
            return Checked == o.Checked &&
                ImeWndPresent == o.ImeWndPresent &&
                OpenStatus == o.OpenStatus &&
                ConversionMode == o.ConversionMode;
        }
    }

    internal sealed class AppAdapterRule
    {
        public Product Product { get; set; }
        public string VerifiedVersion { get; set; }
        public string RuleVersion { get; set; }
        public bool RequireExactVersion { get; set; }
        public bool AllowAutoFillOnlyWithHardProof { get; set; }
        public bool AllowReparentedNativeEditProof { get; set; }
        public bool WriteCapabilityVerified { get; set; }

        public static readonly AppAdapterRule QQRule = new AppAdapterRule {
            Product = Product.QQ,
            VerifiedVersion = "9.9.37.54395",
            RuleVersion = "qq-nt-p0.9-r2",
            RequireExactVersion = true,
            AllowAutoFillOnlyWithHardProof = true,
            AllowReparentedNativeEditProof = true,
            WriteCapabilityVerified = false
        };

        public static AppAdapterRule ForProduct(Product product)
        {
            if (product == Product.QQ) return QQRule;
            return null;
        }

        public RuleVersionStatus CheckVersion(string observedVersion)
        {
            if (String.IsNullOrEmpty(observedVersion) ||
                String.Equals(observedVersion, "0.0.0.0", StringComparison.Ordinal))
                return RuleVersionStatus.UnknownVersion;
            if (String.Equals(observedVersion, VerifiedVersion, StringComparison.Ordinal))
                return RuleVersionStatus.Matched;
            return RuleVersionStatus.VersionDrift;
        }
    }

    internal sealed class ProbeAssessmentInput
    {
        public Product Product { get; set; }
        public bool AppVerified { get; set; }
        public bool ForegroundTarget { get; set; }
        public string ObservedVersion { get; set; }
        public bool SameWindowAndStable { get; set; }
        public bool HasFocusConflict { get; set; }
        public bool FocusedIsSingleVisibleEdit { get; set; }
        public bool? FocusedUiaIsPassword { get; set; }
        public bool FocusedIsSingleVisibleGroup { get; set; }
        public NativeTopologyEvidence Native { get; set; }
        public DeepUiaEvidence Deep { get; set; }
        public CaretAndMsaaEvidence CaretMsaa { get; set; }
        public ImeEvidence Ime { get; set; }
    }

    internal sealed class FourLayerAssessment
    {
        public RuleVersionStatus RuleStatus { get; set; }
        public string RuleVersion { get; set; }
        public Layer1Context Layer1 { get; set; }
        public Layer2Target Layer2 { get; set; }
        public Layer3PasswordProof Layer3 { get; set; }
        public Layer4Action Layer4 { get; set; }
        public bool HasAnyCaretSignal { get; set; }
    }

    internal sealed class PairedFormAssessment
    {
        public FourLayerAssessment Base { get; set; }
        public PairedFieldKind Field { get; set; }
        public bool CanShowPreviewPopup { get; set; }
        public bool CanAllowAutofill { get; set; }
    }

    // Strict 4-layer read-only assessment policy.
    // Auxiliary channels (caret, MSAA, Legacy, IME, deep unfocused descendants) NEVER promote a Group
    // to Layer3PasswordProof or Layer4Action.AllowStandardAutofill.
    internal static class ProbePolicy
    {
        public static bool HasCaretSignal(NativeTopologyEvidence native, CaretAndMsaaEvidence caretMsaa)
        {
            if (native != null && native.Evaluated &&
                (native.HasCaret || native.CaretBlinking || native.CaretRectNonEmpty))
                return true;
            if (caretMsaa != null &&
                (caretMsaa.FocusedTextCaretActive == true ||
                 caretMsaa.DocumentTextCaretActive == true ||
                 caretMsaa.MsaaCaretVisible == true))
                return true;
            return false;
        }

        public static FourLayerAssessment Evaluate(ProbeAssessmentInput input)
        {
            return Evaluate(input, input == null ? null : AppAdapterRule.ForProduct(input.Product));
        }

        public static FourLayerAssessment Evaluate(ProbeAssessmentInput input, AppAdapterRule rule)
        {
            var result = new FourLayerAssessment {
                RuleStatus = RuleVersionStatus.UnverifiedApp,
                RuleVersion = "",
                Layer1 = Layer1Context.Unverified,
                Layer2 = Layer2Target.Unknown,
                Layer3 = Layer3PasswordProof.Unproven,
                Layer4 = Layer4Action.Deny
            };
            if (input == null) return result;

            if (rule != null) result.RuleVersion = rule.RuleVersion;

            // Layer 1: App identity, foreground context & rule version check.
            if (!input.AppVerified || rule == null) {
                result.RuleStatus = RuleVersionStatus.UnverifiedApp;
                result.Layer1 = Layer1Context.Unverified;
                return result;
            }

            result.RuleStatus = rule.CheckVersion(input.ObservedVersion);
            if (!input.ForegroundTarget) {
                result.Layer1 = Layer1Context.BackgroundOrMissing;
                return result;
            }

            if (result.RuleStatus == RuleVersionStatus.Matched) {
                result.Layer1 = Layer1Context.VerifiedMatched;
            } else if (result.RuleStatus == RuleVersionStatus.VersionDrift) {
                result.Layer1 = Layer1Context.VerifiedVersionDrift;
            } else {
                // UnknownVersion fails closed to Unverified -> Deny.
                result.Layer1 = Layer1Context.Unverified;
                return result;
            }

            bool conflict = input.HasFocusConflict ||
                (input.FocusedIsSingleVisibleEdit && input.FocusedIsSingleVisibleGroup) ||
                (input.Deep != null && (input.Deep.HasFocusConflict || input.Deep.NonRootFocusedCount > 1));

            bool caret = HasCaretSignal(input.Native, input.CaretMsaa);
            result.HasAnyCaretSignal = caret;

            if (conflict) {
                result.Layer2 = Layer2Target.Conflict;
                result.Layer3 = Layer3PasswordProof.Unproven;
                result.Layer4 = Layer4Action.Deny;
                return result;
            }

            bool focusedGroupObserved = input.FocusedIsSingleVisibleGroup ||
                (input.Deep != null && input.Deep.Evaluated &&
                 input.Deep.FocusedCount > 0 && input.Deep.FocusedRole == NodeRole.Group);

            // Explicit L2 Reparented Native Password Edit 5-way hard proof (version-pinned).
            // Preserves all Group anti-promotion invariants: if ANY ONE of the 5 independent conditions is missing,
            // evaluation falls back directly to the existing focusedGroupObserved anti-promotion path (Layer3 = Unproven).
            bool reparentedNativeProof =
                rule.AllowReparentedNativeEditProof &&
                result.Layer1 == Layer1Context.VerifiedMatched &&
                input.SameWindowAndStable &&
                !input.HasFocusConflict &&
                (!input.FocusedIsSingleVisibleEdit || input.FocusedUiaIsPassword != false) &&
                // 1) Native topology, GUI thread info, and non-truncated child enumeration succeeded.
                input.Native != null &&
                input.Native.Evaluated &&
                input.Native.GuiThreadInfoOk &&
                input.Native.ChildEnumOk &&
                !input.Native.ChildEnumTruncated &&
                // 2) Reparented non-WS_CHILD / non-WS_POPUP topology on root with active == focus.
                input.Native.ActiveRootMatches &&
                input.Native.GaParentMatchesRoot &&
                !input.Native.ActiveEqualsRoot &&
                !input.Native.ActiveHasWsChild &&
                !input.Native.ActiveHasWsPopup &&
                input.Native.FocusRelation == FocusHwndRelation.EqualsActive &&
                // 3) Single visible, enabled, non-readonly reparented ES_PASSWORD Edit enumerated under root, zero untrusted foreign children.
                input.Native.FocusReparentedSingleLinePasswordEdit &&
                input.Native.FocusEnumeratedAsChildOfRoot &&
                input.Native.FocusVisible &&
                input.Native.FocusEnabled &&
                !input.Native.FocusReadOnly &&
                input.Native.VisiblePasswordEditChildHwnds == 1 &&
                input.Native.OtherPidChildHwnds == 0 &&
                // 4) Live blinking caret bound directly to the focused Edit HWND with non-empty rect.
                input.Native.HasCaret &&
                input.Native.CaretBlinking &&
                input.Native.CaretMatchesFocusHwnd &&
                input.Native.CaretRectNonEmpty &&
                // 5) Independent MSAA corroboration of visible caret + focused, protected, non-readonly Text control.
                input.CaretMsaa != null &&
                input.CaretMsaa.MsaaCaretChecked &&
                input.CaretMsaa.MsaaCaretPresent &&
                input.CaretMsaa.MsaaCaretVisible == true &&
                input.CaretMsaa.MsaaClientChecked &&
                input.CaretMsaa.MsaaFocusPresent &&
                input.CaretMsaa.MsaaFocusRole == MsaaRoleCategory.Text &&
                input.CaretMsaa.MsaaFocusProtected == true &&
                input.CaretMsaa.MsaaFocusFocused == true &&
                input.CaretMsaa.MsaaFocusReadOnly == false;

            // Layer 3: Hard password proof ONLY.
            // Invariant 3: A focused Group NEVER achieves Layer3 != Unproven via weak signals (caret/MSAA/Legacy/IME/deep descendants),
            // even when IsOffscreen is missing on the focused Group (FocusedIsSingleVisibleGroup == false).
            if (reparentedNativeProof) {
                result.Layer3 = Layer3PasswordProof.ConfirmedReparentedNativePasswordEdit;
            } else if (!focusedGroupObserved && input.SameWindowAndStable) {
                if (input.FocusedIsSingleVisibleEdit && input.FocusedUiaIsPassword == true) {
                    result.Layer3 = Layer3PasswordProof.ConfirmedUiaPasswordEdit;
                } else if (input.Native != null && input.Native.Evaluated &&
                           input.Native.FocusSingleLinePasswordEdit &&
                           input.Native.FocusVisible &&
                           input.Native.FocusEnabled &&
                           !input.Native.FocusReadOnly &&
                           input.Native.ActiveEqualsRoot &&
                           input.Native.ActiveRootMatches &&
                           (!input.FocusedIsSingleVisibleEdit || input.FocusedUiaIsPassword != false)) {
                    result.Layer3 = Layer3PasswordProof.ConfirmedNativePasswordEdit;
                }
            }

            // Layer 2: Target classification.
            if (result.Layer3 != Layer3PasswordProof.Unproven) {
                result.Layer2 = Layer2Target.ProtectedPasswordEdit;
            } else if (input.FocusedIsSingleVisibleEdit) {
                if (input.FocusedUiaIsPassword == true) result.Layer2 = Layer2Target.ProtectedPasswordEdit;
                else if (input.FocusedUiaIsPassword == false) result.Layer2 = Layer2Target.StandardEdit;
                else result.Layer2 = Layer2Target.Unknown;
            } else if (input.FocusedIsSingleVisibleGroup) {
                result.Layer2 = caret ? Layer2Target.FocusedGroupWithCaretSignal : Layer2Target.FocusedGroupWithoutCaret;
            } else {
                result.Layer2 = Layer2Target.Unknown;
            }

            // Layer 4: Action decision.
            // L2 reparented native edit proof requires explicit WriteCapabilityVerified; otherwise degrades to L4.
            // Standard L1 autofill requires Layer1 == VerifiedMatched && Layer3 != Unproven && AllowAutoFillOnlyWithHardProof.
            if (result.Layer3 == Layer3PasswordProof.ConfirmedReparentedNativePasswordEdit) {
                result.Layer4 = rule.WriteCapabilityVerified
                    ? Layer4Action.AllowL2RuleAutofill
                    : Layer4Action.DegradeToL4ProtectedAssist;
            } else if (result.Layer1 == Layer1Context.VerifiedMatched &&
                       result.Layer3 != Layer3PasswordProof.Unproven &&
                       rule.AllowAutoFillOnlyWithHardProof) {
                result.Layer4 = Layer4Action.AllowStandardAutofill;
            } else {
                // Invariant 5: Verified foreground app without verified write-capable hard proof degrades to L4 protected assist.
                result.Layer4 = Layer4Action.DegradeToL4ProtectedAssist;
            }
            return result;
        }

        // Selects an in-memory visual anchor inside the verified root window.
        // Never returns an off-screen HWND rect that would clamp a popup to a monitor corner.
        public static AnchorRect SelectVisualAnchor(
            AnchorRect nativeAnchor, AnchorRect uiaAnchor, AnchorRect rootRect, bool isReparentedPassword)
        {
            if (isReparentedPassword) {
                if (nativeAnchor.IsValid && (!rootRect.IsValid || nativeAnchor.IsInside(rootRect, 8)))
                    return nativeAnchor;
                if (uiaAnchor.IsValid && rootRect.IsValid && uiaAnchor.IsInside(rootRect, 8))
                    return uiaAnchor;
                return new AnchorRect();
            }
            if (uiaAnchor.IsValid && (!rootRect.IsValid || uiaAnchor.IsInside(rootRect, 8)))
                return uiaAnchor;
            return new AnchorRect();
        }

        // Strict QQ 9.9.37.54395 dual-field pairing assessment (companion account Edit + reparented ES_PASSWORD Edit).
        public static PairedFormAssessment EvaluatePairedQQ(
            ProbeAssessmentInput input, bool hasValidAnchorRect, AppAdapterRule rule = null)
        {
            AppAdapterRule effectiveRule = rule ?? (input == null ? null : AppAdapterRule.ForProduct(input.Product));
            FourLayerAssessment baseResult = Evaluate(input, effectiveRule);
            var result = new PairedFormAssessment {
                Base = baseResult,
                Field = PairedFieldKind.None,
                CanShowPreviewPopup = false,
                CanAllowAutofill = false
            };

            if (input == null || input.Product != Product.QQ || effectiveRule == null ||
                baseResult.Layer1 != Layer1Context.VerifiedMatched) {
                result.Field = PairedFieldKind.NotLoginForm;
                return result;
            }

            bool conflict = input.HasFocusConflict ||
                baseResult.Layer2 == Layer2Target.Conflict ||
                (input.Deep != null && (input.Deep.HasFocusConflict || input.Deep.NonRootFocusedCount > 1));
            if (conflict || !input.SameWindowAndStable) {
                result.Field = PairedFieldKind.None;
                return result;
            }

            // Branch 1: Confirmed reparented native ES_PASSWORD Edit.
            if (baseResult.Layer3 == Layer3PasswordProof.ConfirmedReparentedNativePasswordEdit) {
                if (!hasValidAnchorRect) {
                    result.Field = PairedFieldKind.None;
                    return result;
                }
                result.Field = PairedFieldKind.PairedReparentedPasswordEdit;
                result.CanShowPreviewPopup = true;
                result.CanAllowAutofill = (baseResult.Layer4 == Layer4Action.AllowL2RuleAutofill);
                return result;
            }

            // Companion login-form structural guard: must have non-truncated native child enum on root
            // with exactly one visible ES_PASSWORD Edit and zero untrusted foreign-PID children.
            if (input.Native == null || !input.Native.Evaluated ||
                !input.Native.ChildEnumOk || input.Native.ChildEnumTruncated) {
                result.Field = PairedFieldKind.NotLoginForm;
                return result;
            }

            if (input.Native.VisiblePasswordEditChildHwnds == 0 || input.Native.OtherPidChildHwnds > 0) {
                result.Field = PairedFieldKind.NotLoginForm;
                return result;
            }

            if (input.Native.VisiblePasswordEditChildHwnds > 1 ||
                (input.Deep != null && input.Deep.Evaluated && input.Deep.ControlViewEditCount > 1)) {
                result.Field = PairedFieldKind.Ambiguous;
                return result;
            }

            // Branch 2: Companion ordinary account Edit in the same verified root window.
            bool pairedAccountProof =
                effectiveRule.AllowReparentedNativeEditProof &&
                hasValidAnchorRect &&
                input.Native.VisiblePasswordEditChildHwnds == 1 &&
                input.Native.OtherPidChildHwnds == 0 &&
                !input.Native.FocusReparentedSingleLinePasswordEdit &&
                !input.Native.FocusSingleLinePasswordEdit &&
                input.Deep != null &&
                input.Deep.Evaluated &&
                !input.Deep.TreeQueryTruncated &&
                input.Deep.DocumentCount == 1 &&
                input.Deep.ControlViewEditCount == 1 &&
                input.Deep.ControlViewPasswordCount == 0 &&
                input.Deep.NonRootFocusedCount == 1 &&
                input.Deep.FocusedRole == NodeRole.Edit &&
                input.Deep.FocusedVisible &&
                input.Deep.FocusedEnabled &&
                input.Deep.FocusedFocusable &&
                input.Deep.FocusedUiaIsPassword == false;

            if (pairedAccountProof) {
                result.Field = PairedFieldKind.PairedAccountEdit;
                result.CanShowPreviewPopup = true;
                result.CanAllowAutofill = effectiveRule.WriteCapabilityVerified;
                return result;
            }

            result.Field = PairedFieldKind.None;
            return result;
        }
    }
}
