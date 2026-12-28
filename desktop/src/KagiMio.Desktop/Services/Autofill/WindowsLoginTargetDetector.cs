using KagiMio.Desktop.Models;

namespace KagiMio.Desktop.Services.Autofill;

internal enum QqRuleVersionStatus
{
    Matched,
    VersionDrift,
    UnknownVersion,
    UnverifiedApp
}

internal enum QqLayer1Context
{
    VerifiedMatched,
    VerifiedVersionDrift,
    BackgroundOrMissing,
    Unverified
}

internal enum QqLayer2Target
{
    StandardEdit,
    ProtectedPasswordEdit,
    FocusedGroupWithCaretSignal,
    FocusedGroupWithoutCaret,
    Conflict,
    Unknown
}

internal enum QqLayer3PasswordProof
{
    Unproven,
    ConfirmedUiaPasswordEdit,
    ConfirmedNativePasswordEdit,
    ConfirmedReparentedNativePasswordEdit
}

internal enum QqLayer4Action
{
    Deny,
    DegradeToL4ProtectedAssist,
    AllowStandardAutofill,
    AllowL2RuleAutofill
}

internal enum QqPairedFieldKind
{
    None,
    PairedAccountEdit,
    PairedReparentedPasswordEdit,
    Ambiguous,
    NotLoginForm
}

internal sealed class QqProbeInput
{
    public bool AppVerified { get; set; }
    public bool ForegroundTarget { get; set; }
    public string ObservedVersion { get; set; } = string.Empty;
    public bool SameWindowAndStable { get; set; }
    public bool HasFocusConflict { get; set; }
    public bool FocusedIsSingleVisibleEdit { get; set; }
    public bool? FocusedUiaIsPassword { get; set; }
    public bool FocusedIsSingleVisibleGroup { get; set; }
    public NativeTopologyEvidence? Native { get; set; }
    public DeepUiaEvidence? Deep { get; set; }
    public CaretAndMsaaEvidence? CaretMsaa { get; set; }
}

internal sealed record QqFourLayerAssessment(
    QqRuleVersionStatus RuleStatus,
    string RuleVersion,
    QqLayer1Context Layer1,
    QqLayer2Target Layer2,
    QqLayer3PasswordProof Layer3,
    QqLayer4Action Layer4,
    bool HasAnyCaretSignal);

internal sealed record QqPairedAssessment(
    QqFourLayerAssessment Base,
    QqPairedFieldKind Field,
    bool CanShowPopup,
    bool CanAllowDirectFill,
    ScreenRect SelectedAnchor);

/// <summary>
/// Dual-pipeline desktop login target detector:
/// 1) Proven P0.9/P0.10 QQ 9.9.37.54395 5-way hard proof + paired account Edit (forced L4 ProtectedCopyAssist).
/// 2) Standard COM UIA login form detection for Win32/WPF/WinUI/Electron/Qt/custom desktop apps.
/// </summary>
public sealed class WindowsLoginTargetDetector
{
    public const string QqRuleVersion = "qq-nt-p0.9-r2";
    public const string QqVerifiedVersion = "9.9.37.54395";
    public const string TencentPublisher = "Tencent Technology (Shenzhen) Company Limited";
    public const bool QqWriteCapabilityVerified = false;

    private static readonly HashSet<string> UnverifiedWriteBlocklist = new(StringComparer.OrdinalIgnoreCase)
    {
        "qq.exe",
        "wechat.exe",
        "weixin.exe",
        "steam.exe",
        "steamwebhelper.exe"
    };

    private readonly MatchingRuleEngine _ruleEngine;
    private readonly int _ownProcessId;

    public WindowsLoginTargetDetector(MatchingRuleEngine? ruleEngine = null, int? ownProcessId = null)
    {
        _ruleEngine = ruleEngine ?? new MatchingRuleEngine();
        _ownProcessId = ownProcessId ?? Environment.ProcessId;
    }

    /// <summary>
    /// Returns true if the target process is on the unverified third-party write blocklist
    /// (QQ, WeChat/Weixin, Steam) and MUST execute in L4 ProtectedCopyAssist mode rather than direct write.
    /// </summary>
    public static bool IsWriteBlockedProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        string fileName = Path.GetFileName(processName.Trim());
        if (UnverifiedWriteBlocklist.Contains(fileName))
        {
            return true;
        }

        if (!fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return UnverifiedWriteBlocklist.Contains(fileName + ".exe");
        }

        return false;
    }

    /// <summary>
    /// Resolves the allowed execution mode for a matched desktop application rule.
    /// Blocklisted third-party apps NEVER resolve to <see cref="AutofillExecutionMode.DirectFill"/>.
    /// </summary>
    public static AutofillExecutionMode ResolveExecutionMode(string? processName, AutofillStrategy strategy)
    {
        if (strategy == AutofillStrategy.ManualOnly)
        {
            return AutofillExecutionMode.ManualOnly;
        }

        if (strategy == AutofillStrategy.ProtectedCopy)
        {
            return AutofillExecutionMode.ProtectedCopyAssist;
        }

        if (IsWriteBlockedProcess(processName))
        {
            return AutofillExecutionMode.ProtectedCopyAssist;
        }

        return AutofillExecutionMode.DirectFill;
    }

    public static bool IsQqProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        string fileName = Path.GetFileName(processName.Trim());
        return string.Equals(fileName, "QQ.exe", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "QQ", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Evaluates enabled <see cref="DesktopAppRuleModel"/> entries against the foreground process name
    /// and in-memory window title using <see cref="MatchingRuleEngine"/>.
    /// </summary>
    public DesktopAppRuleModel? MatchEnabledRule(
        IReadOnlyList<DesktopAppRuleModel> rules,
        string? processName,
        string? windowTitle)
    {
        if (rules is null || rules.Count == 0)
        {
            return null;
        }

        string cleanProc = (processName ?? string.Empty).Trim();
        string cleanTitle = (windowTitle ?? string.Empty).Trim();

        foreach (DesktopAppRuleModel rule in rules)
        {
            if (rule is null || !rule.IsEnabled)
            {
                continue;
            }

            if (_ruleEngine.MatchesDesktopApp(rule, cleanProc, cleanTitle))
            {
                return rule;
            }
        }

        return null;
    }

    internal static QqRuleVersionStatus CheckQqVersion(string? observedVersion)
    {
        if (string.IsNullOrWhiteSpace(observedVersion) ||
            string.Equals(observedVersion, "0.0.0.0", StringComparison.Ordinal))
        {
            return QqRuleVersionStatus.UnknownVersion;
        }

        return string.Equals(observedVersion, QqVerifiedVersion, StringComparison.Ordinal)
            ? QqRuleVersionStatus.Matched
            : QqRuleVersionStatus.VersionDrift;
    }

    internal static bool VerifyQqBinaryIdentity(ForegroundWindowSnapshot snapshot)
    {
        if (!IsQqProcess(snapshot.ProcessName))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(snapshot.OriginalFilename) &&
            !string.Equals(snapshot.OriginalFilename, "QQ.exe", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.Equals(snapshot.AuthenticodePublisher, TencentPublisher, StringComparison.Ordinal) &&
               string.Equals(snapshot.ProductName, "QQ", StringComparison.Ordinal);
    }

    internal static bool HasCaretSignal(NativeTopologyEvidence? native, CaretAndMsaaEvidence? caretMsaa)
    {
        if (native is not null && native.Evaluated &&
            (native.HasCaret || native.CaretBlinking || native.CaretRectNonEmpty))
        {
            return true;
        }

        if (caretMsaa is not null &&
            (caretMsaa.FocusedTextCaretActive == true ||
             caretMsaa.DocumentTextCaretActive == true ||
             caretMsaa.MsaaCaretVisible == true))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Proven P0.9/P0.10 QQ 9.9.37.54395 4-layer policy evaluation (rule <c>qq-nt-p0.9-r2</c>).
    /// Auxiliary signals (caret, MSAA, deep descendants) NEVER promote an ordinary Group to password proof.
    /// </summary>
    internal static QqFourLayerAssessment EvaluateQqFourLayer(QqProbeInput? input)
    {
        if (input is null || !input.AppVerified)
        {
            return new QqFourLayerAssessment(
                QqRuleVersionStatus.UnverifiedApp,
                QqRuleVersion,
                QqLayer1Context.Unverified,
                QqLayer2Target.Unknown,
                QqLayer3PasswordProof.Unproven,
                QqLayer4Action.Deny,
                HasAnyCaretSignal: false);
        }

        QqRuleVersionStatus versionStatus = CheckQqVersion(input.ObservedVersion);
        if (!input.ForegroundTarget)
        {
            return new QqFourLayerAssessment(
                versionStatus,
                QqRuleVersion,
                QqLayer1Context.BackgroundOrMissing,
                QqLayer2Target.Unknown,
                QqLayer3PasswordProof.Unproven,
                QqLayer4Action.Deny,
                HasAnyCaretSignal: false);
        }

        QqLayer1Context layer1;
        if (versionStatus == QqRuleVersionStatus.Matched)
        {
            layer1 = QqLayer1Context.VerifiedMatched;
        }
        else if (versionStatus == QqRuleVersionStatus.VersionDrift)
        {
            layer1 = QqLayer1Context.VerifiedVersionDrift;
        }
        else
        {
            return new QqFourLayerAssessment(
                versionStatus,
                QqRuleVersion,
                QqLayer1Context.Unverified,
                QqLayer2Target.Unknown,
                QqLayer3PasswordProof.Unproven,
                QqLayer4Action.Deny,
                HasAnyCaretSignal: false);
        }

        bool conflict =
            input.HasFocusConflict ||
            (input.FocusedIsSingleVisibleEdit && input.FocusedIsSingleVisibleGroup) ||
            (input.Deep is not null && (input.Deep.HasFocusConflict || input.Deep.NonRootFocusedCount > 1));

        bool caret = HasCaretSignal(input.Native, input.CaretMsaa);
        if (conflict)
        {
            return new QqFourLayerAssessment(
                versionStatus,
                QqRuleVersion,
                layer1,
                QqLayer2Target.Conflict,
                QqLayer3PasswordProof.Unproven,
                QqLayer4Action.Deny,
                caret);
        }

        bool focusedGroupObserved =
            input.FocusedIsSingleVisibleGroup ||
            (input.Deep is not null && input.Deep.Evaluated &&
             input.Deep.FocusedCount > 0 && input.Deep.FocusedRole == UiaNodeRole.Group);

        // 5-way hard proof for QQ 9.9.37.54395 reparented Win32 Edit(ES_PASSWORD).
        bool reparentedNativeProof =
            layer1 == QqLayer1Context.VerifiedMatched &&
            input.SameWindowAndStable &&
            !input.HasFocusConflict &&
            (!input.FocusedIsSingleVisibleEdit || input.FocusedUiaIsPassword != false) &&
            // 1) Native topology, GUI thread info, and non-truncated child enumeration succeeded.
            input.Native is not null &&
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
            // 4) Live blinking caret bound directly to focused Edit HWND with non-empty rect.
            input.Native.HasCaret &&
            input.Native.CaretBlinking &&
            input.Native.CaretMatchesFocusHwnd &&
            input.Native.CaretRectNonEmpty &&
            // 5) Independent MSAA corroboration of visible caret + focused, protected, non-readonly Text control.
            input.CaretMsaa is not null &&
            input.CaretMsaa.MsaaCaretChecked &&
            input.CaretMsaa.MsaaCaretPresent &&
            input.CaretMsaa.MsaaCaretVisible == true &&
            input.CaretMsaa.MsaaClientChecked &&
            input.CaretMsaa.MsaaFocusPresent &&
            input.CaretMsaa.MsaaFocusRole == MsaaRoleCategory.Text &&
            input.CaretMsaa.MsaaFocusProtected == true &&
            input.CaretMsaa.MsaaFocusFocused == true &&
            input.CaretMsaa.MsaaFocusReadOnly == false;

        QqLayer3PasswordProof layer3 = QqLayer3PasswordProof.Unproven;
        if (reparentedNativeProof)
        {
            layer3 = QqLayer3PasswordProof.ConfirmedReparentedNativePasswordEdit;
        }
        else if (!focusedGroupObserved && input.SameWindowAndStable)
        {
            if (input.FocusedIsSingleVisibleEdit && input.FocusedUiaIsPassword == true)
            {
                layer3 = QqLayer3PasswordProof.ConfirmedUiaPasswordEdit;
            }
            else if (input.Native is not null &&
                     input.Native.Evaluated &&
                     input.Native.FocusSingleLinePasswordEdit &&
                     input.Native.FocusVisible &&
                     input.Native.FocusEnabled &&
                     !input.Native.FocusReadOnly &&
                     input.Native.ActiveEqualsRoot &&
                     input.Native.ActiveRootMatches &&
                     (!input.FocusedIsSingleVisibleEdit || input.FocusedUiaIsPassword != false))
            {
                layer3 = QqLayer3PasswordProof.ConfirmedNativePasswordEdit;
            }
        }

        QqLayer2Target layer2;
        if (layer3 != QqLayer3PasswordProof.Unproven)
        {
            layer2 = QqLayer2Target.ProtectedPasswordEdit;
        }
        else if (input.FocusedIsSingleVisibleEdit)
        {
            layer2 = input.FocusedUiaIsPassword == true
                ? QqLayer2Target.ProtectedPasswordEdit
                : input.FocusedUiaIsPassword == false
                    ? QqLayer2Target.StandardEdit
                    : QqLayer2Target.Unknown;
        }
        else if (input.FocusedIsSingleVisibleGroup)
        {
            layer2 = caret
                ? QqLayer2Target.FocusedGroupWithCaretSignal
                : QqLayer2Target.FocusedGroupWithoutCaret;
        }
        else
        {
            layer2 = QqLayer2Target.Unknown;
        }

        // WriteCapabilityVerified is strictly false for QQ -> ALWAYS degrades to L4 ProtectedCopyAssist.
        QqLayer4Action layer4 = QqLayer4Action.DegradeToL4ProtectedAssist;
        if (layer3 == QqLayer3PasswordProof.ConfirmedReparentedNativePasswordEdit && QqWriteCapabilityVerified)
        {
            layer4 = QqLayer4Action.AllowL2RuleAutofill;
        }

        return new QqFourLayerAssessment(versionStatus, QqRuleVersion, layer1, layer2, layer3, layer4, caret);
    }

    /// <summary>
    /// Selects an in-memory visual anchor inside the verified root window.
    /// Falls back to UIA anchor ONLY when <paramref name="isReparentedPassword"/> is already proven
    /// and the reparented native Edit lies outside the root window. NEVER upgrades a Group to password proof.
    /// </summary>
    public static ScreenRect SelectVisualAnchor(
        ScreenRect nativeAnchor,
        ScreenRect uiaAnchor,
        ScreenRect rootRect,
        bool isReparentedPassword)
    {
        if (isReparentedPassword)
        {
            if (nativeAnchor.IsValid && (!rootRect.IsValid || nativeAnchor.IsInside(rootRect, 8)))
            {
                return nativeAnchor;
            }

            if (uiaAnchor.IsValid && rootRect.IsValid && uiaAnchor.IsInside(rootRect, 8))
            {
                return uiaAnchor;
            }

            return default;
        }

        if (uiaAnchor.IsValid && (!rootRect.IsValid || uiaAnchor.IsInside(rootRect, 8)))
        {
            return uiaAnchor;
        }

        return default;
    }

    /// <summary>
    /// Evaluates QQ 9.9.37.54395 dual-field pairing (reparented ES_PASSWORD Edit + companion account Edit).
    /// </summary>
    internal static QqPairedAssessment EvaluateQqPaired(
        QqProbeInput? input,
        ScreenRect nativeAnchor,
        ScreenRect uiaAnchor,
        ScreenRect rootRect)
    {
        QqFourLayerAssessment baseEval = EvaluateQqFourLayer(input);
        bool isReparentedPassword = baseEval.Layer3 == QqLayer3PasswordProof.ConfirmedReparentedNativePasswordEdit;
        ScreenRect selectedAnchor = SelectVisualAnchor(nativeAnchor, uiaAnchor, rootRect, isReparentedPassword);

        if (input is null || baseEval.Layer1 != QqLayer1Context.VerifiedMatched)
        {
            return new QqPairedAssessment(baseEval, QqPairedFieldKind.NotLoginForm, false, false, default);
        }

        bool conflict =
            input.HasFocusConflict ||
            baseEval.Layer2 == QqLayer2Target.Conflict ||
            (input.Deep is not null && (input.Deep.HasFocusConflict || input.Deep.NonRootFocusedCount > 1));

        if (conflict || !input.SameWindowAndStable)
        {
            return new QqPairedAssessment(baseEval, QqPairedFieldKind.None, false, false, default);
        }

        // Branch 1: Confirmed reparented native ES_PASSWORD Edit.
        if (isReparentedPassword)
        {
            if (!selectedAnchor.IsValid)
            {
                return new QqPairedAssessment(baseEval, QqPairedFieldKind.None, false, false, default);
            }

            return new QqPairedAssessment(
                baseEval,
                QqPairedFieldKind.PairedReparentedPasswordEdit,
                CanShowPopup: true,
                CanAllowDirectFill: QqWriteCapabilityVerified,
                SelectedAnchor: selectedAnchor);
        }

        // Structural login-form guard: non-truncated native child enum with exactly one visible ES_PASSWORD Edit
        // and zero untrusted foreign-PID children.
        if (input.Native is null || !input.Native.Evaluated ||
            !input.Native.ChildEnumOk || input.Native.ChildEnumTruncated)
        {
            return new QqPairedAssessment(baseEval, QqPairedFieldKind.NotLoginForm, false, false, default);
        }

        if (input.Native.VisiblePasswordEditChildHwnds == 0 || input.Native.OtherPidChildHwnds > 0)
        {
            return new QqPairedAssessment(baseEval, QqPairedFieldKind.NotLoginForm, false, false, default);
        }

        if (input.Native.VisiblePasswordEditChildHwnds > 1 ||
            (input.Deep is not null && input.Deep.Evaluated && input.Deep.ControlViewEditCount > 1))
        {
            return new QqPairedAssessment(baseEval, QqPairedFieldKind.Ambiguous, false, false, default);
        }

        // Branch 2: Companion ordinary account Edit in the same verified root window.
        bool pairedAccountProof =
            selectedAnchor.IsValid &&
            input.Native.VisiblePasswordEditChildHwnds == 1 &&
            input.Native.OtherPidChildHwnds == 0 &&
            !input.Native.FocusReparentedSingleLinePasswordEdit &&
            !input.Native.FocusSingleLinePasswordEdit &&
            input.Deep is not null &&
            input.Deep.Evaluated &&
            !input.Deep.TreeQueryTruncated &&
            input.Deep.DocumentCount == 1 &&
            input.Deep.ControlViewEditCount == 1 &&
            input.Deep.ControlViewPasswordCount == 0 &&
            input.Deep.NonRootFocusedCount == 1 &&
            input.Deep.FocusedRole == UiaNodeRole.Edit &&
            input.Deep.FocusedVisible &&
            input.Deep.FocusedEnabled &&
            input.Deep.FocusedFocusable &&
            input.Deep.FocusedUiaIsPassword == false;

        if (pairedAccountProof)
        {
            return new QqPairedAssessment(
                baseEval,
                QqPairedFieldKind.PairedAccountEdit,
                CanShowPopup: true,
                CanAllowDirectFill: QqWriteCapabilityVerified,
                SelectedAnchor: selectedAnchor);
        }

        return new QqPairedAssessment(baseEval, QqPairedFieldKind.None, false, false, default);
    }

    /// <summary>
    /// Pure policy evaluation for standard UIA login windows (Win32, WPF, WinUI, Electron, Qt, Steam, custom apps).
    /// Strictly rejects non-login windows without a visible password Edit, read-only/offscreen edits,
    /// own-process windows, and <see cref="AutofillStrategy.ManualOnly"/> rules.
    /// </summary>
    internal AutofillTargetContext? EvaluateStandardLogin(
        int processId,
        string processName,
        nint rootHwnd,
        DesktopAppRuleModel rule,
        StandardUiaLoginSnapshot snapshot,
        bool isDarkHint,
        DateTimeOffset nowUtc)
    {
        if (processId <= 0 || processId == _ownProcessId || rootHwnd == 0 || rule is null || !rule.IsEnabled)
        {
            return null;
        }

        AutofillExecutionMode mode = ResolveExecutionMode(processName, rule.FillStrategy);
        if (mode == AutofillExecutionMode.ManualOnly)
        {
            return null;
        }

        if (!snapshot.Evaluated ||
            snapshot.HasFocusConflict ||
            snapshot.TreeQueryTruncated ||
            !snapshot.HasFocusedEdit ||
            !snapshot.FocusedEnabled ||
            snapshot.FocusedOffscreen ||
            !snapshot.FocusedFocusable ||
            snapshot.FocusedReadOnly ||
            !snapshot.AnchorRect.IsValid)
        {
            return null;
        }

        // Strict non-login rejection:
        // Either the focused control itself is a password Edit, OR the same foreground window
        // contains a unique visible password Edit (rejects search bars, chat windows, and ambiguous forms).
        bool confirmedLoginContext =
            snapshot.FocusedIsPassword ||
            snapshot.VisiblePasswordEditCount == 1;

        if (!confirmedLoginContext)
        {
            return null;
        }

        AutofillFieldKind fieldKind = snapshot.FocusedIsPassword
            ? AutofillFieldKind.Password
            : AutofillFieldKind.Account;

        return new AutofillTargetContext(
            ProcessId: processId,
            ProcessName: processName,
            RootHwnd: rootHwnd,
            FocusHwnd: snapshot.FocusHwnd,
            AppRuleId: rule.Id,
            AppDisplayName: string.IsNullOrWhiteSpace(rule.Name) ? processName : rule.Name,
            FieldKind: fieldKind,
            ExecutionMode: mode,
            AnchorRect: snapshot.AnchorRect,
            IsDarkHint: isDarkHint,
            DetectedAtUtc: nowUtc,
            ControlRuntimeSignature: snapshot.ControlRuntimeSignature);
    }

    /// <summary>
    /// Live foreground inspection orchestrator running on the dedicated STA background worker thread.
    /// </summary>
    internal AutofillTargetContext? DetectForegroundTarget(
        WindowsNativeBridge.IUiaClient uia,
        IReadOnlyList<DesktopAppRuleModel> rules)
    {
        if (!OperatingSystem.IsWindows() || rules is null || rules.Count == 0)
        {
            return null;
        }

        ForegroundWindowSnapshot? fg = WindowsNativeBridge.TryGetForegroundWindowSnapshot(_ownProcessId);
        if (fg is null)
        {
            return null;
        }

        DesktopAppRuleModel? matchedRule = MatchEnabledRule(rules, fg.ProcessName, fg.WindowTitleInMemoryOnly);
        if (matchedRule is null)
        {
            return null;
        }

        AutofillExecutionMode mode = ResolveExecutionMode(fg.ProcessName, matchedRule.FillStrategy);
        if (mode == AutofillExecutionMode.ManualOnly)
        {
            return null;
        }

        DateTimeOffset nowUtc = DateTimeOffset.UtcNow;

        // Pipeline 1: QQ 9.9.37.54395 Multi-Channel Pipeline
        if (IsQqProcess(fg.ProcessName))
        {
            return DetectQqTarget(uia, fg, matchedRule, nowUtc);
        }

        // Pipeline 2: Standard COM UIA Login Pipeline
        Func<int, bool> samePub = WindowsNativeBridge.CreateSamePublisherChecker(fg.ProcessId, fg.AuthenticodePublisher);
        StandardUiaLoginSnapshot snap = WindowsNativeBridge.ReadStandardUiaLoginSnapshot(
            uia,
            fg.ProcessId,
            fg.RootHwnd,
            samePub);

        if (!WindowsNativeBridge.IsForegroundRootStable(fg.RootHwnd, fg.ProcessId, fg.ProcessName))
        {
            return null;
        }

        bool isDark = WindowsNativeBridge.DetectDarkThemeHint(fg.RootHwnd);
        return EvaluateStandardLogin(
            fg.ProcessId,
            fg.ProcessName,
            fg.RootHwnd,
            matchedRule,
            snap,
            isDark,
            nowUtc);
    }

    private AutofillTargetContext? DetectQqTarget(
        WindowsNativeBridge.IUiaClient uia,
        ForegroundWindowSnapshot fg,
        DesktopAppRuleModel matchedRule,
        DateTimeOffset nowUtc)
    {
        bool appVerified = VerifyQqBinaryIdentity(fg);
        if (!appVerified)
        {
            return null;
        }

        Func<int, bool> samePub = WindowsNativeBridge.CreateSamePublisherChecker(fg.ProcessId, fg.AuthenticodePublisher);

        NativeTopologyEvidence native = WindowsNativeBridge.ReadNativeTopology(
            fg.ProcessId,
            fg.RootHwnd,
            fg.ActiveHwnd,
            fg.RootThreadId,
            samePub,
            out nint nativeFocusHwnd,
            out ScreenRect nativeAnchor);

        bool nativeHasCaret = native.Evaluated &&
            (native.HasCaret || native.CaretBlinking || native.CaretRectNonEmpty);

        DeepUiaEvidence deep = WindowsNativeBridge.ReadDeepUiaForQq(
            uia,
            fg.ProcessId,
            fg.RootHwnd,
            samePub,
            out CaretAndMsaaEvidence caretMsaa,
            out ScreenRect uiaAnchor,
            out string uiaSignature,
            nativeHasCaret);

        WindowsNativeBridge.ReadMsaa(fg.RootHwnd, fg.ActiveHwnd, nativeFocusHwnd, caretMsaa);

        bool stable = WindowsNativeBridge.IsForegroundRootStable(fg.RootHwnd, fg.ProcessId, fg.ProcessName);
        if (!stable)
        {
            return null;
        }

        bool isSingleEdit =
            deep.Evaluated &&
            deep.FocusedCount == 1 &&
            !deep.HasFocusConflict &&
            deep.FocusedRole == UiaNodeRole.Edit &&
            deep.FocusedVisible &&
            deep.FocusedEnabled &&
            deep.FocusedFocusable;

        bool isSingleGroup =
            deep.Evaluated &&
            deep.FocusedCount == 1 &&
            !deep.HasFocusConflict &&
            deep.FocusedRole == UiaNodeRole.Group &&
            deep.FocusedVisible;

        var probeInput = new QqProbeInput
        {
            AppVerified = true,
            ForegroundTarget = true,
            ObservedVersion = fg.FileVersion,
            SameWindowAndStable = stable,
            HasFocusConflict = deep.HasFocusConflict,
            FocusedIsSingleVisibleEdit = isSingleEdit,
            FocusedUiaIsPassword = deep.FocusedUiaIsPassword,
            FocusedIsSingleVisibleGroup = isSingleGroup,
            Native = native,
            Deep = deep,
            CaretMsaa = caretMsaa
        };

        ScreenRect rootRect = WindowsNativeBridge.ReadWindowRect(fg.RootHwnd);
        QqPairedAssessment paired = EvaluateQqPaired(probeInput, nativeAnchor, uiaAnchor, rootRect);
        if (!paired.CanShowPopup || !paired.SelectedAnchor.IsValid)
        {
            return null;
        }

        AutofillFieldKind fieldKind = paired.Field == QqPairedFieldKind.PairedReparentedPasswordEdit
            ? AutofillFieldKind.Password
            : AutofillFieldKind.Account;

        string signature = !string.IsNullOrEmpty(uiaSignature)
            ? uiaSignature
            : WindowsNativeBridge.ComputeRuntimeSignature(
                fg.ProcessId,
                fg.RootHwnd,
                nativeFocusHwnd,
                WindowsNativeBridge.ControlTypeEdit,
                runtimeId: null);

        bool isDark = WindowsNativeBridge.DetectDarkThemeHint(fg.RootHwnd);

        // Hard security redline: QQ ALWAYS executes in ProtectedCopyAssist while WriteCapabilityVerified == false.
        return new AutofillTargetContext(
            ProcessId: fg.ProcessId,
            ProcessName: fg.ProcessName,
            RootHwnd: fg.RootHwnd,
            FocusHwnd: nativeFocusHwnd,
            AppRuleId: matchedRule.Id,
            AppDisplayName: string.IsNullOrWhiteSpace(matchedRule.Name) ? "QQ" : matchedRule.Name,
            FieldKind: fieldKind,
            ExecutionMode: AutofillExecutionMode.ProtectedCopyAssist,
            AnchorRect: paired.SelectedAnchor,
            IsDarkHint: isDark,
            DetectedAtUtc: nowUtc,
            ControlRuntimeSignature: signature);
    }
}
