using System.Diagnostics;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;
using KagiMio.Desktop.Services.Autofill;
using Xunit;

namespace KagiMio.Desktop.Tests;

public sealed class DesktopAutofillEngineTests
{
    [Fact]
    public void ScreenRect_ToString_AlwaysRedactsCoordinates()
    {
        var rect = new ScreenRect(1234, 567, 320, 44);

        Assert.True(rect.IsValid);
        Assert.Equal("[redacted-rect]", rect.ToString());
        Assert.Equal("[redacted-rect]", $"{rect}");
        Assert.Equal("[redacted-rect]", string.Format("{0}", rect));
        Assert.DoesNotContain("1234", rect.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("567", rect.ToString(), StringComparison.Ordinal);

        var ctx = new AutofillTargetContext(
            ProcessId: 4242,
            ProcessName: "TestLogin.exe",
            RootHwnd: new nint(0x1000),
            FocusHwnd: new nint(0x1004),
            AppRuleId: "test-login",
            AppDisplayName: "Test Login",
            FieldKind: AutofillFieldKind.Password,
            ExecutionMode: AutofillExecutionMode.DirectFill,
            AnchorRect: rect,
            IsDarkHint: true,
            DetectedAtUtc: DateTimeOffset.UtcNow,
            ControlRuntimeSignature: "abc123");

        string ctxText = ctx.ToString();
        Assert.Contains("[redacted-rect]", ctxText, StringComparison.Ordinal);
        Assert.DoesNotContain("1234", ctxText, StringComparison.Ordinal);
        Assert.DoesNotContain("567", ctxText, StringComparison.Ordinal);
    }

    [Fact]
    public void ComputePopupPosition_NormalPlacement_Places6PxBelowAnchorLeftAligned()
    {
        var workArea = new ScreenRect(0, 0, 1920, 1040);
        var anchor = new ScreenRect(400, 300, 260, 36);

        PopupPlacement placement = WindowsPopupHelper.ComputePopupPosition(anchor, 340, 220, workArea);

        Assert.False(placement.FlippedAbove);
        Assert.Equal(400, placement.X);
        Assert.Equal(300 + 36 + WindowsPopupHelper.DefaultVerticalGapPx, placement.Y);
    }

    [Fact]
    public void ComputePopupPosition_BottomOverflow_FlipsAboveAnchor()
    {
        var workArea = new ScreenRect(0, 0, 1920, 1040);
        var anchor = new ScreenRect(500, 920, 260, 36); // bottom = 956, 956 + 6 + 220 = 1182 > 1040

        PopupPlacement placement = WindowsPopupHelper.ComputePopupPosition(anchor, 340, 220, workArea);

        Assert.True(placement.FlippedAbove);
        Assert.Equal(500, placement.X);
        Assert.Equal(920 - WindowsPopupHelper.DefaultVerticalGapPx - 220, placement.Y);
        Assert.True(placement.Y >= workArea.Top);
    }

    [Fact]
    public void ComputePopupPosition_RightOverflow_ClampsLeftInsideWorkArea()
    {
        var workArea = new ScreenRect(0, 0, 1920, 1040);
        var anchor = new ScreenRect(1750, 200, 140, 34); // 1750 + 340 = 2090 > 1920

        PopupPlacement placement = WindowsPopupHelper.ComputePopupPosition(anchor, 340, 200, workArea);

        Assert.False(placement.FlippedAbove);
        Assert.Equal(1920 - 340, placement.X);
        Assert.Equal(200 + 34 + WindowsPopupHelper.DefaultVerticalGapPx, placement.Y);
    }

    [Fact]
    public void ComputePopupPosition_NegativeCoordinateSecondaryMonitor_PlacesAndClampsCorrectly()
    {
        // Secondary monitor positioned to the left of primary monitor (negative X & Y).
        var secondaryWorkArea = new ScreenRect(-1920, -120, 1920, 1040); // Right = 0, Bottom = 920

        // Normal placement on negative monitor
        var anchorNormal = new ScreenRect(-1500, 200, 260, 36);
        PopupPlacement normal = WindowsPopupHelper.ComputePopupPosition(anchorNormal, 340, 200, secondaryWorkArea);
        Assert.False(normal.FlippedAbove);
        Assert.Equal(-1500, normal.X);
        Assert.Equal(242, normal.Y);

        // Right-edge clamp on negative monitor (must not spill past X = 0)
        var anchorRightEdge = new ScreenRect(-200, 200, 180, 36);
        PopupPlacement clampedRight = WindowsPopupHelper.ComputePopupPosition(anchorRightEdge, 340, 200, secondaryWorkArea);
        Assert.Equal(-340, clampedRight.X);
        Assert.True(clampedRight.X + 340 <= secondaryWorkArea.Right);

        // Bottom overflow flip on negative monitor
        var anchorBottom = new ScreenRect(-1000, 820, 260, 36);
        PopupPlacement flipped = WindowsPopupHelper.ComputePopupPosition(anchorBottom, 340, 200, secondaryWorkArea);
        Assert.True(flipped.FlippedAbove);
        Assert.Equal(820 - 6 - 200, flipped.Y);
    }

    [Fact]
    public void ComputePopupPosition_NarrowAndShortScreen_ClampsSafelyWithoutOverflow()
    {
        var narrowWorkArea = new ScreenRect(100, 50, 280, 200);
        var anchor = new ScreenRect(150, 120, 120, 32);

        // Popup wider and taller than space on either side
        PopupPlacement placement = WindowsPopupHelper.ComputePopupPosition(anchor, 360, 180, narrowWorkArea);

        Assert.Equal(narrowWorkArea.Left, placement.X);
        Assert.InRange(placement.Y, narrowWorkArea.Top, narrowWorkArea.Bottom - 180);
    }

    [Theory]
    [InlineData("QQ.exe")]
    [InlineData("qq.exe")]
    [InlineData(@"C:\Program Files\Tencent\QQNT\QQ.exe")]
    [InlineData("steam.exe")]
    [InlineData("steamwebhelper.exe")]
    [InlineData("WeChat.exe")]
    [InlineData("Weixin.exe")]
    public async Task UnverifiedThirdPartyBlocklist_AlwaysForcesProtectedCopyAssist_AndDirectWriterRefuses(string processName)
    {
        Assert.True(WindowsLoginTargetDetector.IsWriteBlockedProcess(processName));
        Assert.Equal(
            AutofillExecutionMode.ProtectedCopyAssist,
            WindowsLoginTargetDetector.ResolveExecutionMode(processName, AutofillStrategy.SmartAutofill));

        // Even if a caller attempts to fabricate a DirectFill context targeting a blocklisted app,
        // WindowsDirectFieldWriter MUST refuse and zeroize secret char[] buffers immediately.
        var writer = new WindowsDirectFieldWriter(ownProcessId: 99999);
        var fabricatedTarget = new AutofillTargetContext(
            ProcessId: 12345,
            ProcessName: processName,
            RootHwnd: new nint(0x2000),
            FocusHwnd: new nint(0x2004),
            AppRuleId: "blocked-app",
            AppDisplayName: processName,
            FieldKind: AutofillFieldKind.Password,
            ExecutionMode: AutofillExecutionMode.DirectFill,
            AnchorRect: new ScreenRect(100, 100, 240, 32),
            IsDarkHint: false,
            DetectedAtUtc: DateTimeOffset.UtcNow,
            ControlRuntimeSignature: "sig");

        char[] userBuf = "alice@example.test".ToCharArray();
        char[] passBuf = "TopSecret#2026!".ToCharArray();

        AutofillFillResult result = await writer.ExecuteDirectFillAsync(fabricatedTarget, userBuf, passBuf);

        Assert.False(result.Ok);
        Assert.Equal(AutofillExecutionMode.ProtectedCopyAssist, result.Mode);
        Assert.Equal("unverified_app_blocked", result.FailureCode);
        Assert.All(userBuf, ch => Assert.Equal('\0', ch));
        Assert.All(passBuf, ch => Assert.Equal('\0', ch));
    }

    [Fact]
    public async Task DirectFieldWriter_RefusesSelfProcessAndProtectedCopyMode_AndAlwaysZeroizesSecrets()
    {
        var writer = new WindowsDirectFieldWriter(ownProcessId: 7777);

        // 1. Self-process rejected
        var selfTarget = new AutofillTargetContext(
            ProcessId: 7777,
            ProcessName: "KagiMio.Desktop.exe",
            RootHwnd: new nint(0x3000),
            FocusHwnd: new nint(0x3004),
            AppRuleId: "self",
            AppDisplayName: "KagiMio",
            FieldKind: AutofillFieldKind.Password,
            ExecutionMode: AutofillExecutionMode.DirectFill,
            AnchorRect: new ScreenRect(100, 100, 240, 32),
            IsDarkHint: false,
            DetectedAtUtc: DateTimeOffset.UtcNow,
            ControlRuntimeSignature: "sig");

        char[] user1 = "self-user".ToCharArray();
        char[] pass1 = "self-pass".ToCharArray();
        AutofillFillResult resSelf = await writer.ExecuteDirectFillAsync(selfTarget, user1, pass1);
        Assert.False(resSelf.Ok);
        Assert.Equal("self_process_blocked", resSelf.FailureCode);
        Assert.All(user1, ch => Assert.Equal('\0', ch));
        Assert.All(pass1, ch => Assert.Equal('\0', ch));

        // 2. ProtectedCopyAssist mode rejected
        var l4Target = selfTarget with
        {
            ProcessId = 8888,
            ProcessName = "CustomErp.exe",
            ExecutionMode = AutofillExecutionMode.ProtectedCopyAssist
        };
        char[] pass2 = "erp-secret".ToCharArray();
        AutofillFillResult resL4 = await writer.ExecuteDirectFillAsync(l4Target, null, pass2);
        Assert.False(resL4.Ok);
        Assert.Equal("mode_not_direct_fill", resL4.FailureCode);
        Assert.All(pass2, ch => Assert.Equal('\0', ch));
    }

    [Fact]
    public void StandardLoginDetector_RejectsNonLoginManualOnlyAndSelfProcess_AndRespectsProtectedCopy()
    {
        var detector = new WindowsLoginTargetDetector(ownProcessId: 5000);
        var validRule = new DesktopAppRuleModel
        {
            Id = "erp",
            Name = "Internal ERP",
            ProcessName = "ErpClient.exe",
            ProcessMatchMode = MatchMode.Exact,
            WindowTitlePattern = "Sign In",
            WindowTitleMatchMode = MatchMode.Contains,
            IsEnabled = true,
            FillStrategy = AutofillStrategy.SmartAutofill
        };

        // 1. Non-login window (ordinary search/chat Edit without any visible password Edit) -> REJECTED!
        var chatSnapshot = new StandardUiaLoginSnapshot
        {
            Evaluated = true,
            HasFocusedEdit = true,
            FocusedEnabled = true,
            FocusedOffscreen = false,
            FocusedFocusable = true,
            FocusedReadOnly = false,
            FocusedIsPassword = false,
            VisiblePasswordEditCount = 0,
            VisibleOrdinaryEditCount = 1,
            AnchorRect = new ScreenRect(200, 200, 300, 34),
            ControlRuntimeSignature = "sig-chat"
        };
        Assert.Null(detector.EvaluateStandardLogin(6001, "ErpClient.exe", new nint(0x4000), validRule, chatSnapshot, false, DateTimeOffset.UtcNow));

        // 2. ManualOnly rule -> SKIPPED!
        var manualRule = new DesktopAppRuleModel
        {
            Id = "erp-manual",
            Name = "ERP Manual",
            ProcessName = "ErpClient.exe",
            IsEnabled = true,
            FillStrategy = AutofillStrategy.ManualOnly
        };
        var loginAccountSnapshot = new StandardUiaLoginSnapshot
        {
            Evaluated = true,
            HasFocusedEdit = true,
            FocusedEnabled = true,
            FocusedOffscreen = false,
            FocusedFocusable = true,
            FocusedReadOnly = false,
            FocusedIsPassword = false,
            VisiblePasswordEditCount = 1,
            VisibleOrdinaryEditCount = 1,
            AnchorRect = new ScreenRect(200, 200, 300, 34),
            ControlRuntimeSignature = "sig-login"
        };
        Assert.Null(detector.EvaluateStandardLogin(6001, "ErpClient.exe", new nint(0x4000), manualRule, loginAccountSnapshot, false, DateTimeOffset.UtcNow));

        // 3. Own process -> REJECTED!
        Assert.Null(detector.EvaluateStandardLogin(5000, "ErpClient.exe", new nint(0x4000), validRule, loginAccountSnapshot, false, DateTimeOffset.UtcNow));

        // 4. ProtectedCopy strategy -> forces ProtectedCopyAssist even for standard app!
        var protectedRule = new DesktopAppRuleModel
        {
            Id = "erp-l4",
            Name = "ERP Protected",
            ProcessName = "ErpClient.exe",
            IsEnabled = true,
            FillStrategy = AutofillStrategy.ProtectedCopy
        };
        AutofillTargetContext? l4Ctx = detector.EvaluateStandardLogin(
            6001, "ErpClient.exe", new nint(0x4000), protectedRule, loginAccountSnapshot, isDarkHint: true, DateTimeOffset.UtcNow);
        Assert.NotNull(l4Ctx);
        Assert.Equal(AutofillExecutionMode.ProtectedCopyAssist, l4Ctx.ExecutionMode);
        Assert.Equal(AutofillFieldKind.Account, l4Ctx.FieldKind);
        Assert.True(l4Ctx.IsDarkHint);

        // 5. Verified standard app with SmartAutofill -> DirectFill!
        AutofillTargetContext? directCtx = detector.EvaluateStandardLogin(
            6001, "ErpClient.exe", new nint(0x4000), validRule, loginAccountSnapshot, isDarkHint: false, DateTimeOffset.UtcNow);
        Assert.NotNull(directCtx);
        Assert.Equal(AutofillExecutionMode.DirectFill, directCtx.ExecutionMode);
        Assert.Equal(AutofillFieldKind.Account, directCtx.FieldKind);

        // 6. Steam with SmartAutofill -> STILL forced to ProtectedCopyAssist!
        var steamRule = new DesktopAppRuleModel
        {
            Id = "steam",
            Name = "Steam",
            ProcessName = "steam.exe",
            IsEnabled = true,
            FillStrategy = AutofillStrategy.SmartAutofill
        };
        AutofillTargetContext? steamCtx = detector.EvaluateStandardLogin(
            6002, "steam.exe", new nint(0x5000), steamRule, loginAccountSnapshot, isDarkHint: true, DateTimeOffset.UtcNow);
        Assert.NotNull(steamCtx);
        Assert.Equal(AutofillExecutionMode.ProtectedCopyAssist, steamCtx.ExecutionMode);
    }

    [Fact]
    public void QqMultiChannelPolicy_FiveWayHardProof_VersionDrift_GroupAntiPromotion_AndVisualAnchorFallback()
    {
        var rootRect = new ScreenRect(100, 100, 420, 560);
        var inBoundsNative = new ScreenRect(150, 320, 260, 38);
        var offscreenNative = new ScreenRect(-32000, -32000, 260, 38);
        var uiaGroupAnchor = new ScreenRect(150, 320, 260, 38);

        // 1. Complete 5-way hard proof on QQ 9.9.37.54395 -> PairedReparentedPasswordEdit + ProtectedCopyAssist only!
        QqProbeInput validPasswordInput = CreateValidQqReparentedPasswordProbe();
        QqPairedAssessment validResult = WindowsLoginTargetDetector.EvaluateQqPaired(
            validPasswordInput, inBoundsNative, default, rootRect);

        Assert.Equal(QqRuleVersionStatus.Matched, validResult.Base.RuleStatus);
        Assert.Equal(WindowsLoginTargetDetector.QqRuleVersion, validResult.Base.RuleVersion);
        Assert.Equal(QqLayer3PasswordProof.ConfirmedReparentedNativePasswordEdit, validResult.Base.Layer3);
        Assert.Equal(QqLayer4Action.DegradeToL4ProtectedAssist, validResult.Base.Layer4);
        Assert.Equal(QqPairedFieldKind.PairedReparentedPasswordEdit, validResult.Field);
        Assert.True(validResult.CanShowPopup);
        Assert.False(validResult.CanAllowDirectFill);
        Assert.Equal(inBoundsNative, validResult.SelectedAnchor);

        // 2. SelectVisualAnchor fallback when reparented native Edit lies outside root window:
        // uses uiaAnchor strictly for visual placement AFTER 5-way proof already succeeded.
        QqPairedAssessment fallbackAnchorResult = WindowsLoginTargetDetector.EvaluateQqPaired(
            validPasswordInput, offscreenNative, uiaGroupAnchor, rootRect);
        Assert.True(fallbackAnchorResult.CanShowPopup);
        Assert.Equal(uiaGroupAnchor, fallbackAnchorResult.SelectedAnchor);

        // 3. Group anti-promotion invariant: focused Group with caret/MSAA signals and valid uiaGroupAnchor
        // MUST NEVER upgrade to password proof or popup when 5-way native proof fails!
        QqProbeInput groupOnlyProbe = CreateValidQqReparentedPasswordProbe();
        groupOnlyProbe.FocusedIsSingleVisibleGroup = true;
        groupOnlyProbe.Native!.FocusReparentedSingleLinePasswordEdit = false; // breaks 5-way hard proof
        QqPairedAssessment groupResult = WindowsLoginTargetDetector.EvaluateQqPaired(
            groupOnlyProbe, default, uiaGroupAnchor, rootRect);

        Assert.Equal(QqLayer3PasswordProof.Unproven, groupResult.Base.Layer3);
        Assert.Equal(QqLayer2Target.FocusedGroupWithCaretSignal, groupResult.Base.Layer2);
        Assert.False(groupResult.CanShowPopup);
        Assert.False(groupResult.CanAllowDirectFill);

        // 4. Version drift (e.g. QQ upgraded to 9.9.38.10000) degrades safely and NEVER shows popup!
        QqProbeInput driftProbe = CreateValidQqReparentedPasswordProbe();
        driftProbe.ObservedVersion = "9.9.38.10000";
        QqPairedAssessment driftResult = WindowsLoginTargetDetector.EvaluateQqPaired(
            driftProbe, inBoundsNative, uiaGroupAnchor, rootRect);

        Assert.Equal(QqRuleVersionStatus.VersionDrift, driftResult.Base.RuleStatus);
        Assert.Equal(QqLayer1Context.VerifiedVersionDrift, driftResult.Base.Layer1);
        Assert.Equal(QqLayer3PasswordProof.Unproven, driftResult.Base.Layer3);
        Assert.Equal(QqPairedFieldKind.NotLoginForm, driftResult.Field);
        Assert.False(driftResult.CanShowPopup);
        Assert.False(driftResult.CanAllowDirectFill);

        // 5. Foreign untrusted child PID breaks 5-way proof and rejects popup!
        QqProbeInput foreignPidProbe = CreateValidQqReparentedPasswordProbe();
        foreignPidProbe.Native!.OtherPidChildHwnds = 1;
        QqPairedAssessment foreignResult = WindowsLoginTargetDetector.EvaluateQqPaired(
            foreignPidProbe, inBoundsNative, uiaGroupAnchor, rootRect);

        Assert.Equal(QqLayer3PasswordProof.Unproven, foreignResult.Base.Layer3);
        Assert.Equal(QqPairedFieldKind.NotLoginForm, foreignResult.Field);
        Assert.False(foreignResult.CanShowPopup);
    }

    [Fact]
    public void QqMultiChannelPolicy_PairedAccountEdit_AcceptsLoginFormAndRejectsChatWindow()
    {
        var rootRect = new ScreenRect(100, 100, 420, 560);
        var accountAnchor = new ScreenRect(150, 250, 260, 38);

        // Companion ordinary account Edit + unique visible password Edit under QQ 9.9.37.54395
        var accountProbe = new QqProbeInput
        {
            AppVerified = true,
            ForegroundTarget = true,
            ObservedVersion = WindowsLoginTargetDetector.QqVerifiedVersion,
            SameWindowAndStable = true,
            FocusedIsSingleVisibleEdit = true,
            FocusedUiaIsPassword = false,
            Native = new NativeTopologyEvidence
            {
                Evaluated = true,
                ChildEnumOk = true,
                ChildEnumTruncated = false,
                VisiblePasswordEditChildHwnds = 1,
                OtherPidChildHwnds = 0
            },
            Deep = new DeepUiaEvidence
            {
                Evaluated = true,
                TreeQueryTruncated = false,
                DocumentCount = 1,
                ControlViewEditCount = 1,
                ControlViewPasswordCount = 0,
                NonRootFocusedCount = 1,
                FocusedCount = 1,
                FocusedRole = UiaNodeRole.Edit,
                FocusedVisible = true,
                FocusedEnabled = true,
                FocusedFocusable = true,
                FocusedUiaIsPassword = false
            }
        };

        QqPairedAssessment pairedAccount = WindowsLoginTargetDetector.EvaluateQqPaired(
            accountProbe, default, accountAnchor, rootRect);
        Assert.Equal(QqPairedFieldKind.PairedAccountEdit, pairedAccount.Field);
        Assert.True(pairedAccount.CanShowPopup);
        Assert.False(pairedAccount.CanAllowDirectFill);
        Assert.Equal(accountAnchor, pairedAccount.SelectedAnchor);

        // Chat / search window without password Edit -> strictly NotLoginForm!
        accountProbe.Native.VisiblePasswordEditChildHwnds = 0;
        QqPairedAssessment chatResult = WindowsLoginTargetDetector.EvaluateQqPaired(
            accountProbe, default, accountAnchor, rootRect);
        Assert.Equal(QqPairedFieldKind.NotLoginForm, chatResult.Field);
        Assert.False(chatResult.CanShowPopup);
    }

    [Fact]
    public void MatchEnabledRule_FiltersDisabledAndEvaluatesDynamicMultiRules()
    {
        var detector = new WindowsLoginTargetDetector();

        // 1. Default ProcessName-only rule (QQ): matches any window title for QQ.exe
        var qqDefault = new DesktopAppRuleModel
        {
            Id = "qq",
            Name = "QQ",
            IsEnabled = true
        };
        qqDefault.MatchRules.Add(new AppMatchRuleItem(AppRuleTarget.ProcessName, "QQ.exe", MatchMode.Exact));
        qqDefault.SyncLegacyRuleFields();

        // 2. Multiple ProcessName rules (OR): WeChat.exe OR Weixin.exe
        var wechatMultiProc = new DesktopAppRuleModel
        {
            Id = "wechat",
            Name = "WeChat",
            IsEnabled = true
        };
        wechatMultiProc.MatchRules.Add(new AppMatchRuleItem(AppRuleTarget.ProcessName, "WeChat.exe", MatchMode.Exact));
        wechatMultiProc.MatchRules.Add(new AppMatchRuleItem(AppRuleTarget.ProcessName, "Weixin.exe", MatchMode.Exact));
        wechatMultiProc.SyncLegacyRuleFields();
        Assert.Equal("WeChat.exe (+1)", wechatMultiProc.RuleSummary);

        // 3. Process + WindowTitle regex (AND across target types): narrows by title
        var githubNarrowed = new DesktopAppRuleModel
        {
            Id = "github",
            Name = "GitHub Desktop",
            IsEnabled = true
        };
        githubNarrowed.MatchRules.Add(new AppMatchRuleItem(AppRuleTarget.ProcessName, "GitHubDesktop.exe", MatchMode.Exact));
        githubNarrowed.MatchRules.Add(new AppMatchRuleItem(AppRuleTarget.WindowTitle, @"^Sign\s+in", MatchMode.Regex));
        githubNarrowed.SyncLegacyRuleFields();

        // 4. Title-only regex (ProcessName deleted): matches by title alone
        var titleOnly = new DesktopAppRuleModel
        {
            Id = "title-only",
            Name = "Enterprise Portal",
            IsEnabled = true
        };
        titleOnly.MatchRules.Add(new AppMatchRuleItem(AppRuleTarget.WindowTitle, @"^CorpPortal\s+Login$", MatchMode.Regex));
        titleOnly.SyncLegacyRuleFields();

        // 5. Explicitly empty rules -> never matches
        var emptyRule = new DesktopAppRuleModel
        {
            Id = "empty",
            Name = "Empty",
            IsEnabled = true
        };
        emptyRule.MarkMatchRulesInitialized();

        var disabledRule = new DesktopAppRuleModel
        {
            Id = "disabled-app",
            Name = "Disabled",
            ProcessName = "App.exe",
            ProcessMatchMode = MatchMode.Exact,
            IsEnabled = false
        };

        var rules = new List<DesktopAppRuleModel> { disabledRule, qqDefault, wechatMultiProc, githubNarrowed, titleOnly, emptyRule };

        Assert.Null(detector.MatchEnabledRule(rules, "App.exe", "Anything"));
        Assert.Equal("qq", detector.MatchEnabledRule(rules, "QQ.exe", "QQ")?.Id);
        Assert.Equal("qq", detector.MatchEnabledRule(rules, "QQ.exe", "QQ 安全登录")?.Id);
        Assert.Equal("wechat", detector.MatchEnabledRule(rules, "WeChat.exe", "Any Title")?.Id);
        Assert.Equal("wechat", detector.MatchEnabledRule(rules, "Weixin.exe", "Any Title")?.Id);
        Assert.Null(detector.MatchEnabledRule(rules, "GitHubDesktop.exe", "Repositories"));
        Assert.Equal("github", detector.MatchEnabledRule(rules, "GitHubDesktop.exe", "Sign in to GitHub")?.Id);
        Assert.Equal("title-only", detector.MatchEnabledRule(rules, "AnyLauncher.exe", "CorpPortal Login")?.Id);
        Assert.Null(detector.MatchEnabledRule(rules, "AnyLauncher.exe", "Other Window"));
    }

    [Fact]
    public async Task WindowsDesktopAutofillService_FastTrigger_FiresTargetActivatedUnder120Ms()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var fakeTarget = new AutofillTargetContext(
            ProcessId: 4242,
            ProcessName: "QQ.exe",
            RootHwnd: new nint(0x1234),
            FocusHwnd: new nint(0x5678),
            AppRuleId: "qq",
            AppDisplayName: "QQ",
            FieldKind: AutofillFieldKind.Password,
            ExecutionMode: AutofillExecutionMode.ProtectedCopyAssist,
            AnchorRect: new ScreenRect(200, 300, 260, 36),
            IsDarkHint: false,
            DetectedAtUtc: DateTimeOffset.UtcNow,
            ControlRuntimeSignature: "sig-qq-fast");

        var activatedTcs = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sw = new Stopwatch();
        using var service = new WindowsDesktopAutofillService(
            ruleEngine: null,
            detector: null,
            writer: null,
            customDetector: _ => fakeTarget);

        service.TargetActivated += (_, _) => activatedTcs.TrySetResult(sw.ElapsedMilliseconds);

        sw.Start();
        service.Start(
            isVaultUnlocked: () => true,
            getAppRules: () => [new DesktopAppRuleModel { Id = "qq", Name = "QQ", ProcessName = "QQ.exe", IsEnabled = true }],
            matchCandidates: (_, _) => Array.Empty<VaultItemModel>());

        Task completed = await Task.WhenAny(activatedTcs.Task, Task.Delay(TimeSpan.FromSeconds(2)));
        Assert.Same(activatedTcs.Task, completed);

        long elapsedMs = await activatedTcs.Task;
        Assert.True(elapsedMs < 120, $"Expected fast TargetActivated < 120ms, actual {elapsedMs}ms");

        service.Stop();
    }

    [Fact]
    public async Task WindowsDesktopAutofillService_FiresTargetActivatedEvenWithZeroCandidates()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var fakeTarget = new AutofillTargetContext(
            ProcessId: 4242,
            ProcessName: "QQ.exe",
            RootHwnd: new nint(0x1234),
            FocusHwnd: new nint(0x5678),
            AppRuleId: "qq",
            AppDisplayName: "QQ",
            FieldKind: AutofillFieldKind.Password,
            ExecutionMode: AutofillExecutionMode.ProtectedCopyAssist,
            AnchorRect: new ScreenRect(200, 300, 260, 36),
            IsDarkHint: false,
            DetectedAtUtc: DateTimeOffset.UtcNow,
            ControlRuntimeSignature: "sig-qq");

        var activatedTcs = new TaskCompletionSource<AutofillTargetEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = new WindowsDesktopAutofillService(
            ruleEngine: null,
            detector: null,
            writer: null,
            customDetector: _ => fakeTarget);

        service.TargetActivated += (_, args) => activatedTcs.TrySetResult(args);

        service.Start(
            isVaultUnlocked: () => true,
            getAppRules: () => [new DesktopAppRuleModel { Id = "qq", Name = "QQ", ProcessName = "QQ.exe", IsEnabled = true }],
            matchCandidates: (_, _) => Array.Empty<VaultItemModel>());

        Task completed = await Task.WhenAny(activatedTcs.Task, Task.Delay(TimeSpan.FromSeconds(3)));
        Assert.Same(activatedTcs.Task, completed);

        AutofillTargetEventArgs evt = await activatedTcs.Task;
        Assert.Equal("qq", evt.Target.AppRuleId);
        Assert.Equal("QQ", evt.Target.AppDisplayName);
        Assert.Empty(evt.Candidates);

        service.Stop();
    }

    [Fact]
    public async Task WindowsDesktopAutofillService_SuppressCurrentTargetUntilFocusChanges_IsSafeAndSuppressesUntilFocusChanges()
    {
        var targetA = new AutofillTargetContext(
            ProcessId: 4242,
            ProcessName: "QQ.exe",
            RootHwnd: new nint(0x1234),
            FocusHwnd: new nint(0x5678),
            AppRuleId: "qq",
            AppDisplayName: "QQ",
            FieldKind: AutofillFieldKind.Password,
            ExecutionMode: AutofillExecutionMode.ProtectedCopyAssist,
            AnchorRect: new ScreenRect(200, 300, 260, 36),
            IsDarkHint: false,
            DetectedAtUtc: DateTimeOffset.UtcNow,
            ControlRuntimeSignature: "sig-qq-pass");

        AutofillTargetContext? currentDetected = targetA;
        int activationCount = 0;
        var firstActivation = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondActivation = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var service = new WindowsDesktopAutofillService(
            ruleEngine: null,
            detector: null,
            writer: null,
            customDetector: _ => Volatile.Read(ref currentDetected));

        // Safe before Start.
        service.SuppressCurrentTargetUntilFocusChanges();

        service.TargetActivated += (_, _) =>
        {
            int count = Interlocked.Increment(ref activationCount);
            if (count == 1)
            {
                firstActivation.TrySetResult(count);
            }
            else if (count == 2)
            {
                secondActivation.TrySetResult(count);
            }
        };

        service.Start(
            isVaultUnlocked: () => true,
            getAppRules: () => [new DesktopAppRuleModel { Id = "qq", Name = "QQ", ProcessName = "QQ.exe", IsEnabled = true }],
            matchCandidates: (_, _) => Array.Empty<VaultItemModel>());

        if (OperatingSystem.IsWindows())
        {
            Task firstDone = await Task.WhenAny(firstActivation.Task, Task.Delay(TimeSpan.FromSeconds(3)));
            Assert.Same(firstActivation.Task, firstDone);

            // Suppress current target while focus stays on the same field (even if anchor moves).
            service.SuppressCurrentTargetUntilFocusChanges();
            Volatile.Write(ref currentDetected, targetA with { AnchorRect = new ScreenRect(220, 320, 260, 36) });

            await Task.Delay(500);
            Assert.Equal(1, Volatile.Read(ref activationCount));

            // Clear focus, let worker observe null, then focus target again -> should activate again.
            Volatile.Write(ref currentDetected, null);
            await Task.Delay(400);
            Volatile.Write(ref currentDetected, targetA);

            Task secondDone = await Task.WhenAny(secondActivation.Task, Task.Delay(TimeSpan.FromSeconds(3)));
            Assert.Same(secondActivation.Task, secondDone);
            Assert.Equal(2, Volatile.Read(ref activationCount));
        }

        service.Stop();

        // Safe after Stop.
        service.SuppressCurrentTargetUntilFocusChanges();
    }

    [Fact]
    public async Task WindowsDesktopAutofillService_StartStopLifecycle_CompletesCleanlyWithoutLeaks()
    {
        var sw = Stopwatch.StartNew();
        using var service = new WindowsDesktopAutofillService();

        Assert.False(service.IsRunning);

        service.Start(
            isVaultUnlocked: () => false,
            getAppRules: () => Array.Empty<DesktopAppRuleModel>(),
            matchCandidates: (_, _) => Array.Empty<VaultItemModel>());

        if (OperatingSystem.IsWindows())
        {
            Assert.True(service.IsRunning);
        }

        // Second Start is idempotent.
        service.Start(
            isVaultUnlocked: () => false,
            getAppRules: () => Array.Empty<DesktopAppRuleModel>(),
            matchCandidates: (_, _) => Array.Empty<VaultItemModel>());

        await Task.Delay(60);

        service.Stop();
        Assert.False(service.IsRunning);

        // Dispose after Stop is idempotent.
        service.Dispose();
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(4), $"Autofill lifecycle took too long: {sw.Elapsed}");
    }

    [Fact]
    public async Task NullDesktopAutofillService_AndRedactedCandidateMapping_EnforceSafetyInvariants()
    {
        using var nullSvc = new NullDesktopAutofillService();
        Assert.False(nullSvc.IsRunning);

        char[] user = "user@test".ToCharArray();
        char[] pass = "pass1234!".ToCharArray();
        var dummyTarget = new AutofillTargetContext(
            100, "App.exe", new nint(1), new nint(2), "app", "App",
            AutofillFieldKind.Password, AutofillExecutionMode.DirectFill,
            new ScreenRect(10, 10, 100, 30), false, DateTimeOffset.UtcNow, "sig");

        AutofillFillResult res = await nullSvc.ExecuteDirectFillAsync(dummyTarget, user, pass);
        Assert.False(res.Ok);
        Assert.Equal("unsupported_platform", res.FailureCode);
        Assert.All(user, ch => Assert.Equal('\0', ch));
        Assert.All(pass, ch => Assert.Equal('\0', ch));

        // Redacted candidate mapping strips trashed items, cards, and notes.
        var items = new List<VaultItemModel>
        {
            new() { Id = "login-1", Category = VaultItemCategory.Login, Name = "QQ Main", Username = "10001", Password = "SECRET", HasTotp = true },
            new() { Id = "login-trashed", Category = VaultItemCategory.Login, Name = "Old", Username = "old", IsTrashed = true },
            new() { Id = "card-1", Category = VaultItemCategory.Card, Name = "Visa", CardNumber = "4111" },
            new() { Id = "note-1", Category = VaultItemCategory.Note, Name = "Note", Notes = "Secret note" }
        };

        IReadOnlyList<AutofillCandidateModel> mapped = WindowsDesktopAutofillService.MapRedactedCandidates(items, "QQ");
        AutofillCandidateModel single = Assert.Single(mapped);
        Assert.Equal("login-1", single.ItemId);
        Assert.Equal("QQ Main", single.DisplayName);
        Assert.Equal("10001", single.Username);
        Assert.Equal("QQ", single.AppName);
        Assert.True(single.HasTotp);
    }

    [Fact]
    public void WindowsNativeBridge_ComUiaClient_InitializesAndReleasesCleanlyOnWindows()
    {
        Assert.False(WindowsPopupHelper.ApplyNoActivateStyle(0));
        Assert.False(WindowsPopupHelper.MovePopupNoActivate(0, 0, 0));

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        bool created = false;
        Exception? threadError = null;
        var sta = new Thread(() =>
        {
            WindowsNativeBridge.IUiaClient? client = null;
            try
            {
                client = WindowsNativeBridge.CreateUiaClient();
                created = client is not null;
                if (client is not null)
                {
                    WindowsNativeBridge.IUiaCondition cond = client.ControlViewCondition();
                    Assert.NotNull(cond);
                    WindowsNativeBridge.ReleaseComObjectSafe(cond);
                }
            }
            catch (Exception ex)
            {
                threadError = ex;
            }
            finally
            {
                WindowsNativeBridge.ReleaseComObjectSafe(client);
            }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        Assert.True(sta.Join(TimeSpan.FromSeconds(3)));
        Assert.Null(threadError);
        Assert.True(created);
    }

    private static QqProbeInput CreateValidQqReparentedPasswordProbe()
    {
        return new QqProbeInput
        {
            AppVerified = true,
            ForegroundTarget = true,
            ObservedVersion = WindowsLoginTargetDetector.QqVerifiedVersion,
            SameWindowAndStable = true,
            HasFocusConflict = false,
            FocusedIsSingleVisibleEdit = false,
            FocusedUiaIsPassword = null,
            FocusedIsSingleVisibleGroup = true,
            Native = new NativeTopologyEvidence
            {
                Evaluated = true,
                GuiThreadInfoOk = true,
                ChildEnumOk = true,
                ChildEnumTruncated = false,
                ActiveRootMatches = true,
                GaParentMatchesRoot = true,
                ActiveEqualsRoot = false,
                ActiveHasWsChild = false,
                ActiveHasWsPopup = false,
                FocusRelation = FocusHwndRelation.EqualsActive,
                FocusReparentedSingleLinePasswordEdit = true,
                FocusEnumeratedAsChildOfRoot = true,
                FocusVisible = true,
                FocusEnabled = true,
                FocusReadOnly = false,
                VisiblePasswordEditChildHwnds = 1,
                OtherPidChildHwnds = 0,
                HasCaret = true,
                CaretBlinking = true,
                CaretMatchesFocusHwnd = true,
                CaretRectNonEmpty = true
            },
            CaretMsaa = new CaretAndMsaaEvidence
            {
                MsaaCaretChecked = true,
                MsaaCaretPresent = true,
                MsaaCaretVisible = true,
                MsaaClientChecked = true,
                MsaaFocusPresent = true,
                MsaaFocusRole = MsaaRoleCategory.Text,
                MsaaFocusProtected = true,
                MsaaFocusFocused = true,
                MsaaFocusReadOnly = false
            }
        };
    }
}
