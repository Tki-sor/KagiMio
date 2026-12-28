using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;
using KagiMio.Desktop.Services.Autofill;
using KagiMio.Desktop.Services.Platform;
using KagiMio.Desktop.ViewModels;
using Xunit;

namespace KagiMio.Desktop.Tests;

public sealed class ViewModelAndEngineTests
{
    private static readonly string[] ForbiddenEngineerJargon =
    [
        "NotLoginForm",
        "零误触",
        "5维硬证据",
        "UIA标准密码框",
        "Win32 Edit",
        "ES_PASSWORD",
        "Argon2id",
        "AES-256-GCM",
        "Zeroize",
        "Web Crypto",
        "CSPRNG",
        "刷新即销毁",
        "qq-nt-p0.9-r2",
        "安全红线",
        "强制启用"
    ];

    [Fact]
    public void LocalizationService_Is100PercentSymmetric_AndContainsZeroEngineerJargon()
    {
        var zhKeys = LocalizationService.GetAllKeys(LocalizationService.ZhCn).OrderBy(k => k, StringComparer.Ordinal).ToArray();
        var enKeys = LocalizationService.GetAllKeys(LocalizationService.EnUs).OrderBy(k => k, StringComparer.Ordinal).ToArray();

        Assert.NotEmpty(zhKeys);
        Assert.Equal(zhKeys, enKeys);

        var zhDict = LocalizationService.GetDictionaryStatic(LocalizationService.ZhCn);
        var enDict = LocalizationService.GetDictionaryStatic(LocalizationService.EnUs);

        foreach (var (key, value) in zhDict.Concat(enDict))
        {
            Assert.False(string.IsNullOrWhiteSpace(value), $"Empty localization value for key '{key}'");
            foreach (string banned in ForbiddenEngineerJargon)
            {
                // Official Bitwarden KDF algorithm name is permitted exclusively in KDF-specific strings.
                if (string.Equals(banned, "Argon2id", StringComparison.OrdinalIgnoreCase)
                    && key.Contains("kdf", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                Assert.DoesNotContain(banned, value, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Verify live language switching fires PropertyChanged for indexer refresh.
        var loc = new LocalizationService();
        var raisedProperties = new List<string?>();
        loc.PropertyChanged += (_, e) => raisedProperties.Add(e.PropertyName);

        Assert.Equal("欢迎回来", loc["auth.welcome"]);
        loc.CurrentLanguage = LocalizationService.EnUs;
        Assert.Equal("Welcome back", loc["auth.welcome"]);
        Assert.Contains("Item", raisedProperties);
        Assert.Contains(string.Empty, raisedProperties);
    }

    [Fact]
    public void PasswordGeneratorService_DeduplicatesHistory_AppliesCustomSymbols_AndRatesStrength()
    {
        var service = new PasswordGeneratorService();

        var first = service.Generate(new PasswordGenerationOptions(Length: 20, IncludeSymbols: true));
        Assert.Equal(20, first.Value.Length);
        Assert.Equal(4, first.StrengthLevel);
        Assert.Empty(service.History);

        var second = service.Generate(new PasswordGenerationOptions(Length: 20, IncludeSymbols: true));
        Assert.Single(service.History);
        Assert.Equal(first.Value, service.History[0].Value);
        Assert.DoesNotContain(service.History, h => h.Value == service.CurrentPassword);

        // Weak password check (short digits-only)
        var weak = service.Generate(new PasswordGenerationOptions(
            Length: 6,
            IncludeUppercase: false,
            IncludeLowercase: false,
            IncludeDigits: true,
            IncludeSymbols: false,
            AvoidAmbiguous: false));
        Assert.Equal(1, weak.StrengthLevel);
        Assert.DoesNotContain(service.History, h => h.Value == service.CurrentPassword);

        // Custom symbols only
        var customOnly = service.Generate(new PasswordGenerationOptions(
            Length: 16,
            IncludeUppercase: false,
            IncludeLowercase: false,
            IncludeDigits: false,
            IncludeSymbols: true,
            CustomSymbols: "@#",
            AvoidAmbiguous: false));
        Assert.All(customOnly.Value, ch => Assert.Contains(ch, "@#"));
        Assert.All(customOnly.Tokens, token => Assert.Equal(PasswordTokenKind.Symbol, token.Kind));

        // Clear history
        service.ClearHistory();
        Assert.Empty(service.History);
    }

    [Fact]
    public void MatchingRuleEngine_CoversAllModes_ValidatesRegex_AndSyncsBidirectionalBindings()
    {
        var engine = new MatchingRuleEngine();

        Assert.True(engine.TestRule(MatchMode.Standard, "https://github.com/login", "https://gist.github.com/signin").IsMatch);
        Assert.False(engine.TestRule(MatchMode.Standard, "https://github.com", "https://example.org").IsMatch);

        Assert.True(engine.TestRule(MatchMode.StartsWith, "https://www.notion.so", "https://www.notion.so/workspace").IsMatch);
        Assert.False(engine.TestRule(MatchMode.StartsWith, "https://www.notion.so", "https://notion.so").IsMatch);

        Assert.True(engine.TestRule(MatchMode.Exact, "QQ.exe", "qq.exe").IsMatch);
        Assert.False(engine.TestRule(MatchMode.Exact, "QQ.exe", "QQGuild.exe").IsMatch);

        Assert.True(engine.TestRule(MatchMode.Contains, "登录", "QQ 安全登录窗口").IsMatch);
        Assert.False(engine.TestRule(MatchMode.Contains, "登录", "设置").IsMatch);

        Assert.True(engine.TestRule(MatchMode.Regex, @"^QQ.*登录$", "QQ 桌面登录").IsMatch);
        Assert.False(engine.TestRule(MatchMode.Regex, @"^QQ.*登录$", "微信登录").IsMatch);

        Assert.False(engine.TestRule(MatchMode.Never, "QQ.exe", "QQ.exe").IsMatch);

        var validRegex = engine.ValidateRegex(@"^https://.*\.qq\.com/login$");
        Assert.True(validRegex.IsValid);

        var invalidRegex = engine.ValidateRegex("[unclosed-group");
        Assert.False(invalidRegex.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(invalidRegex.ErrorMessage));

        var invalidTest = engine.TestRule(MatchMode.Regex, "[unclosed-group", "QQ.exe");
        Assert.False(invalidTest.IsValid);
        Assert.False(invalidTest.IsMatch);

        // Bidirectional sync across DesktopAutofillViewModel & VaultViewModel
        using var env = CreateTestSession();
        SeedTestItems(env.Session);

        env.DesktopAutofill.SelectApp("wechat");
        Assert.Empty(env.DesktopAutofill.LinkedVaultItems);

        Assert.True(env.DesktopAutofill.BindAccountToSelectedApp("item-github"));
        Assert.Contains(env.DesktopAutofill.LinkedVaultItems, item => item.Id == "item-github");

        env.Vault.SelectItem("item-github");
        Assert.Contains(env.Vault.SelectedItemLinkedApps, app => app.Id == "wechat");

        Assert.True(env.DesktopAutofill.UnbindAccountFromSelectedApp("item-github"));
        Assert.DoesNotContain(env.DesktopAutofill.LinkedVaultItems, item => item.Id == "item-github");
        Assert.DoesNotContain(env.Vault.SelectedItemLinkedApps, app => app.Id == "wechat");
    }

    [Fact]
    public void AuthViewModel_TogglesServerUrlVisibility_AndMapsUsEuAndSelfHostedUrls()
    {
        using var env = CreateTestSession();

        Assert.Equal(ServerType.BitwardenOfficialUs, env.Auth.SelectedServerType);
        Assert.False(env.Auth.ShowServerUrlField);
        Assert.Equal("https://vault.bitwarden.com", env.Auth.ResolveEffectiveServerUrl());

        env.Auth.SelectedServerType = ServerType.BitwardenOfficialEu;
        Assert.False(env.Auth.ShowServerUrlField);
        Assert.Equal("https://vault.bitwarden.eu", env.Auth.ResolveEffectiveServerUrl());

        env.Auth.SelectedServerType = ServerType.SelfHostedVaultwarden;
        env.Auth.ServerUrl = "  https://vw.internal.example  ";
        Assert.True(env.Auth.ShowServerUrlField);
        Assert.Equal("https://vw.internal.example", env.Auth.ResolveEffectiveServerUrl());

        env.Auth.SelectedServerType = ServerType.BitwardenOfficialUs;
        Assert.False(env.Auth.ShowServerUrlField);
        Assert.Equal("https://vault.bitwarden.com", env.Auth.ResolveEffectiveServerUrl());
    }

    [Fact]
    public void KdfLoginConfig_ToKdfJson_SerializesAutoArgon2idAndPbkdf2Accurately()
    {
        Assert.Null(KdfLoginConfig.Auto.ToKdfJson());
        Assert.Null(new KdfLoginConfig(KdfAlgorithmOption.Auto, 6, 32, 4).ToKdfJson());

        var argon2 = new KdfLoginConfig(KdfAlgorithmOption.Argon2id, Iterations: 6, MemoryMib: 32, Parallelism: 4);
        Assert.Equal("{\"algorithm\":\"argon2id\",\"iterations\":6,\"memory_mib\":32,\"parallelism\":4}", argon2.ToKdfJson());

        var pbkdf2 = new KdfLoginConfig(KdfAlgorithmOption.Pbkdf2Sha256, Iterations: 600000);
        Assert.Equal("{\"algorithm\":\"pbkdf2\",\"iterations\":600000}", pbkdf2.ToKdfJson());
    }

    [Fact]
    public void AuthViewModel_ErrorMapping_HandlesPreloginLfp_AndAll400CredentialsAndCoreCodes()
    {
        using var env = CreateTestSession();

        Assert.Equal(KdfAlgorithmOption.Auto, env.Auth.SelectedKdfAlgorithm);

        // KM-400-R-LFP in Auto mode shows concise localized message without referencing a removed panel
        string lfpMsg = env.Auth.MapCoreError("KM-400-R-LFP");
        Assert.Equal(env.Loc["auth.errKdfPreloginHint"], lfpMsg);
        Assert.NotEqual(env.Loc["auth.errGeneric"], lfpMsg);

        // KM-400-R-MEA in Auto mode shows invalid credentials (never generic 认证未完成)
        string meaAutoMsg = env.Auth.MapCoreError("KM-400-R-MEA");
        Assert.Equal(env.Loc["auth.errInvalidCredentials"], meaAutoMsg);
        Assert.NotEqual(env.Loc["auth.errGeneric"], meaAutoMsg);

        // KM-400-R-MEA with manual KDF reminds to verify password & KDF parameters
        env.Auth.SelectedKdfAlgorithm = KdfAlgorithmOption.Argon2id;
        string meaManualMsg = env.Auth.MapCoreError("KM-400-R-MEA");
        Assert.Equal(env.Loc["auth.errInvalidCredentialsKdf"], meaManualMsg);
        Assert.NotEqual(env.Loc["auth.errGeneric"], meaManualMsg);

        // KM-401-* and KM-INVALID-CREDENTIALS also map cleanly
        Assert.Equal(env.Loc["auth.errInvalidCredentialsKdf"], env.Auth.MapCoreError("KM-401-R-TOK"));
        Assert.Equal(env.Loc["auth.errInvalidCredentialsKdf"], env.Auth.MapCoreError("KM-INVALID-CREDENTIALS"));

        // Explicit core error codes map to localized non-jargon user messages
        Assert.Equal(env.Loc["auth.errInvalidKdf"], env.Auth.MapCoreError("KM-INVALID-KDF"));
        Assert.Equal(env.Loc["auth.errServer"], env.Auth.MapCoreError("KM-SERVER"));
        Assert.Equal(env.Loc["auth.errCrypto"], env.Auth.MapCoreError("KM-CRYPTO"));
        Assert.Equal(env.Loc["auth.errSessionExpired"], env.Auth.MapCoreError("KM-SESSION-EXPIRED"));

        // Validate KDF builder bounds & happy paths
        env.Auth.SelectedKdfAlgorithm = KdfAlgorithmOption.Argon2id;
        env.Auth.Argon2MemoryMibInput = "32";
        env.Auth.Argon2IterationsInput = "6";
        env.Auth.Argon2ParallelismInput = "4";
        Assert.True(env.Auth.TryBuildKdfConfig(out var builtArgon2, out var err1));
        Assert.Null(err1);
        Assert.Equal("{\"algorithm\":\"argon2id\",\"iterations\":6,\"memory_mib\":32,\"parallelism\":4}", builtArgon2!.ToKdfJson());

        env.Auth.Argon2MemoryMibInput = "8"; // below 16 MB minimum
        Assert.False(env.Auth.TryBuildKdfConfig(out var invalidArgon2, out var err2));
        Assert.Null(invalidArgon2);
        Assert.Equal(env.Loc["auth.errInvalidKdfArgon2"], err2);

        env.Auth.SelectedKdfAlgorithm = KdfAlgorithmOption.Pbkdf2Sha256;
        env.Auth.Pbkdf2IterationsInput = "600000";
        Assert.True(env.Auth.TryBuildKdfConfig(out var builtPbkdf2, out var err3));
        Assert.Null(err3);
        Assert.Equal("{\"algorithm\":\"pbkdf2\",\"iterations\":600000}", builtPbkdf2!.ToKdfJson());

        env.Auth.Pbkdf2IterationsInput = "100"; // below 5000 minimum
        Assert.False(env.Auth.TryBuildKdfConfig(out var invalidPbkdf2, out var err4));
        Assert.Null(invalidPbkdf2);
        Assert.Equal(env.Loc["auth.errInvalidKdfPbkdf2"], err4);

        // Settings KDF display shows unavailable when logged out
        Assert.Equal(env.Loc["set.kdfUnavailable"], env.Settings.ActiveKdfSummaryText);
    }

    [Fact]
    public void SettingsViewModel_SwitchesTheme_RecordsAndResetsShortcut_AndReportsRuntimeEnvironment()
    {
        using var env = CreateTestSession();
        var observedThemes = new List<ThemePreference>();
        env.Settings.ThemePreferenceChanged += (_, pref) => observedThemes.Add(pref);

        env.Settings.ThemePreference = ThemePreference.Dark;
        env.Settings.ThemePreference = ThemePreference.Light;
        env.Settings.ThemePreference = ThemePreference.System;

        Assert.Equal([ThemePreference.Dark, ThemePreference.Light, ThemePreference.System], observedThemes);

        env.Settings.BeginRecordShortcutCommand.Execute(null);
        Assert.True(env.Settings.IsRecordingShortcut);

        env.Settings.RecordShortcut("Ctrl+Alt+L");
        Assert.False(env.Settings.IsRecordingShortcut);
        Assert.Equal("Ctrl+Alt+L", env.Settings.LockShortcut);

        env.Settings.ResetShortcutCommand.Execute(null);
        Assert.Equal(AppSettingsModel.DefaultLockShortcut, env.Settings.LockShortcut);

        Assert.False(string.IsNullOrWhiteSpace(env.Settings.RuntimeEnvironmentText));
    }

    [Fact]
    public void MainWindowViewModel_LockVault_ClearsSensitiveStateAndGeneratorHistory()
    {
        using var env = CreateTestSession();
        SeedTestItems(env.Session);

        // Populate sensitive Vault view state & password generator history
        env.Vault.SelectItem("item-qq-main");
        env.Vault.ToggleRevealPasswordCommand.Execute(null);
        Assert.True(env.Vault.IsPasswordRevealed);
        Assert.False(string.IsNullOrEmpty(env.Vault.RevealedPassword));

        env.Generator.Regenerate();
        env.Generator.Regenerate();
        Assert.NotEmpty(env.Generator.History);
        Assert.False(string.IsNullOrEmpty(env.Generator.CurrentPassword));

        bool lockEventFired = false;
        env.Main.VaultLocked += (_, _) => lockEventFired = true;

        env.Main.LockVaultCommand.Execute(null);

        Assert.True(lockEventFired);
        Assert.Equal(CoreVaultState.Locked, env.Session.SessionState);
        Assert.Empty(env.Session.Items);
        Assert.False(env.Vault.IsPasswordRevealed);
        Assert.Null(env.Vault.RevealedPassword);
        Assert.Empty(env.Generator.History);
        Assert.Equal(string.Empty, env.Generator.CurrentPassword);
    }

    [Fact]
    public void VaultViewModel_TotpCountdown_FlagsExpiringSoonAtFiveSecondsOrLess()
    {
        using var env = CreateTestSession();
        SeedTestItems(env.Session);
        env.Vault.SelectItem("item-qq-main");

        // At second 26 of a 30-second window => 4 seconds remaining => expiring soon
        env.Vault.RefreshTotp(new DateTimeOffset(2026, 12, 25, 12, 0, 26, TimeSpan.Zero));
        Assert.Equal(4, env.Vault.TotpRemainingSeconds);
        Assert.True(env.Vault.IsTotpExpiringSoon);
        Assert.Equal(6, env.Vault.CurrentTotpCode.Length);
        Assert.All(env.Vault.CurrentTotpCode, ch => Assert.True(char.IsDigit(ch)));

        // At second 10 of a 30-second window => 20 seconds remaining => not expiring soon
        env.Vault.RefreshTotp(new DateTimeOffset(2026, 12, 25, 12, 0, 10, TimeSpan.Zero));
        Assert.Equal(20, env.Vault.TotpRemainingSeconds);
        Assert.False(env.Vault.IsTotpExpiringSoon);
    }

    [Fact]
    public void DesktopAutofillViewModel_DefaultSeedingIsProcessNameOnly_AndDynamicPlusMinusRulesWorkLive()
    {
        using var env = CreateTestSession();
        SeedTestItems(env.Session);

        // All 5 seeded default apps start with ONLY 1 ProcessName Exact rule and no WindowTitle rule.
        Assert.Equal(5, env.Session.DesktopApps.Count);
        foreach (DesktopAppRuleModel app in env.Session.DesktopApps)
        {
            AppMatchRuleItem single = Assert.Single(app.MatchRules);
            Assert.Equal(AppRuleTarget.ProcessName, single.Target);
            Assert.Equal(MatchMode.Exact, single.MatchMode);
            Assert.Equal(string.Empty, app.WindowTitlePattern);
        }

        env.DesktopAutofill.SelectApp("qq");
        Assert.False(env.DesktopAutofill.IsAdvancedRulesExpanded);
        Assert.Null(env.DesktopAutofill.RuleTestMatched);
        Assert.Equal("QQ.exe", env.DesktopAutofill.SelectedApp!.RuleSummary);

        env.DesktopAutofill.RuleTestInput = "QQ.exe";
        Assert.True(env.DesktopAutofill.RuleTestMatched);

        env.DesktopAutofill.RuleTestInput = "QQ 安全登录";
        Assert.False(env.DesktopAutofill.RuleTestMatched);

        // Add (+) a WindowTitle regex rule and verify live rule tester & summary update.
        env.DesktopAutofill.AddMatchRuleCommand.Execute(null);
        Assert.Equal(2, env.DesktopAutofill.SelectedApp.MatchRules.Count);
        var titleRule = env.DesktopAutofill.SelectedApp.MatchRules[1];
        titleRule.Target = AppRuleTarget.WindowTitle;
        titleRule.MatchMode = MatchMode.Regex;
        titleRule.Pattern = @"^QQ.*登录$";

        Assert.True(titleRule.IsRegexValid);
        Assert.Equal("QQ.exe (+1)", env.DesktopAutofill.SelectedApp.RuleSummary);
        Assert.True(env.DesktopAutofill.RuleTestMatched);

        // Invalid regex flags per-row invalid state cleanly.
        titleRule.Pattern = "[broken";
        Assert.False(titleRule.IsRegexValid);
        Assert.False(env.DesktopAutofill.RuleTestMatched);

        // Remove (x) returns to single ProcessName rule.
        env.DesktopAutofill.RemoveMatchRuleCommand.Execute(titleRule);
        Assert.Single(env.DesktopAutofill.SelectedApp.MatchRules);
        Assert.Equal("QQ.exe", env.DesktopAutofill.SelectedApp.RuleSummary);

        env.DesktopAutofill.RuleTestInput = "Notepad.exe";
        Assert.False(env.DesktopAutofill.RuleTestMatched);
    }

    [Fact]
    public async Task AuthViewModel_Uses2026Argon2Defaults_AndPreservesMatchedKdfAcross2faChallenge()
    {
        using var env = CreateTestSession();

        // Bitwarden 2026 Argon2id defaults: 32 MiB / 6 iterations / 4 parallelism
        Assert.Equal("32", env.Auth.Argon2MemoryMibInput);
        Assert.Equal("6", env.Auth.Argon2IterationsInput);
        Assert.Equal("4", env.Auth.Argon2ParallelismInput);

        // Verify ParseOperationResult parses matched_kdf cleanly
        CoreOperationResult parsedArgon2 = NativeCoreBridge.ParseOperationResult(
            """{"ok":false,"error_code":"KM-TWO-FACTOR-REQUIRED","two_factor_providers":["email"],"matched_kdf":{"algorithm":"argon2id","iterations":6,"memory_mib":32,"parallelism":4}}""");
        Assert.NotNull(parsedArgon2.MatchedKdf);
        Assert.Equal("argon2id", parsedArgon2.MatchedKdf!.Algorithm);
        Assert.Equal(6, parsedArgon2.MatchedKdf.Iterations);
        Assert.Equal(32, parsedArgon2.MatchedKdf.MemoryMib);
        Assert.Equal(4, parsedArgon2.MatchedKdf.Parallelism);

        var capturedLoginKdfs = new List<KdfLoginConfig?>();
        KdfLoginConfig? capturedEmailCodeKdf = null;
        int loginAttempt = 0;

        env.Auth.LoginExecutorForTest = (_, _, _, code, kdf) =>
        {
            capturedLoginKdfs.Add(kdf);
            loginAttempt++;
            if (loginAttempt == 1)
            {
                return Task.FromResult(parsedArgon2);
            }

            return Task.FromResult(new CoreOperationResult(
                Ok: true,
                State: CoreVaultState.Unlocked,
                Email: "user@example.test",
                ServerUrl: VaultSessionService.OfficialBitwardenUsUrl,
                ItemCount: 3,
                ErrorCode: null,
                Message: null,
                TwoFactorProviders: Array.Empty<string>()));
        };

        env.Auth.EmailCodeExecutorForTest = (_, _, _, kdf) =>
        {
            capturedEmailCodeKdf = kdf;
            return Task.FromResult(new CoreOperationResult(
                Ok: true,
                State: CoreVaultState.LoggedOut,
                Email: "user@example.test",
                ServerUrl: VaultSessionService.OfficialBitwardenUsUrl,
                ItemCount: 0,
                ErrorCode: null,
                Message: null,
                TwoFactorProviders: Array.Empty<string>()));
        };

        env.Auth.Email = "user@example.test";
        env.Auth.MasterPassword = "TestMasterPassword!2026";
        env.Auth.SelectedKdfAlgorithm = KdfAlgorithmOption.Auto;

        // First submit triggers 2FA challenge and caches MatchedKdf automatically
        await env.Auth.LoginAndSyncCommand.ExecuteAsync(null);
        Assert.True(env.Auth.IsTwoFactorRequired);
        Assert.True(env.Auth.CanSendEmailCode);
        Assert.Null(capturedLoginKdfs[0]);
        Assert.NotNull(env.Auth.DiscoveredChallengeKdf);

        // SendEmailCodeAsync automatically forwards cached MatchedKdf
        await env.Auth.SendEmailCodeCommand.ExecuteAsync(null);
        Assert.NotNull(capturedEmailCodeKdf);
        Assert.Equal(KdfAlgorithmOption.Argon2id, capturedEmailCodeKdf!.Algorithm);
        Assert.Equal(32, capturedEmailCodeKdf.MemoryMib);
        Assert.Equal(6, capturedEmailCodeKdf.Iterations);
        Assert.Equal(4, capturedEmailCodeKdf.Parallelism);

        // Follow-up 2FA submit also automatically forwards cached MatchedKdf and clears it on success
        env.Auth.TwoFactorCode = "123456";
        await env.Auth.LoginAndSyncCommand.ExecuteAsync(null);
        Assert.Equal(2, capturedLoginKdfs.Count);
        Assert.NotNull(capturedLoginKdfs[1]);
        Assert.Equal("{\"algorithm\":\"argon2id\",\"iterations\":6,\"memory_mib\":32,\"parallelism\":4}", capturedLoginKdfs[1]!.ToKdfJson());
        Assert.Null(env.Auth.DiscoveredChallengeKdf);

        // Device verification challenge also caches MatchedKdf and ResetSensitiveInputs clears it
        env.Auth.LoginExecutorForTest = (_, _, _, _, _) => Task.FromResult(new CoreOperationResult(
            Ok: false,
            State: CoreVaultState.LoggedOut,
            Email: null,
            ServerUrl: null,
            ItemCount: null,
            ErrorCode: "KM-DEVICE-VERIFICATION-REQUIRED",
            Message: null,
            TwoFactorProviders: Array.Empty<string>(),
            MatchedKdf: new ActiveKdfInfo("pbkdf2", 600000)));
        env.Auth.MasterPassword = "TestMasterPassword!2026";
        await env.Auth.LoginAndSyncCommand.ExecuteAsync(null);
        Assert.True(env.Auth.IsDeviceVerificationRequired);
        Assert.NotNull(env.Auth.DiscoveredChallengeKdf);
        Assert.Equal("pbkdf2", env.Auth.DiscoveredChallengeKdf!.Algorithm);

        env.Auth.ResetSensitiveInputs();
        Assert.Null(env.Auth.DiscoveredChallengeKdf);
    }

    [Fact]
    public void Program_ParseStartupMode_SupportsAllPreviewFlags()
    {
        Assert.Equal(StartupWindowMode.Auth, Program.ParseStartupMode([]));
        Assert.Equal(StartupWindowMode.Main, Program.ParseStartupMode(["--main"]));
        Assert.Equal(StartupWindowMode.Auth, Program.ParseStartupMode(["--demo"]));
        Assert.Equal(StartupWindowMode.Background, Program.ParseStartupMode(["--background"]));
        Assert.Equal(StartupWindowMode.PreviewPopupLight, Program.ParseStartupMode(["--preview-popup"]));
        Assert.Equal(StartupWindowMode.PreviewPopupDark, Program.ParseStartupMode(["--preview-popup-dark"]));
    }

    [Fact]
    public async Task AuthViewModel_DefaultsToLoginWhenLoggedOut_AndRejectsPasswordUnlock()
    {
        using var env = CreateTestSession();

        Assert.Equal(CoreVaultState.LoggedOut, env.Session.SessionState);
        Assert.True(env.Auth.IsLoginMode);

        // Must never silently unlock when logged out
        var unlockAttempt = await env.Session.UnlockWithMasterPasswordAsync("arbitrary-password");
        Assert.False(unlockAttempt.Ok);
        Assert.Equal("KM-NOT-LOGGED-IN", unlockAttempt.ErrorCode);
        Assert.Equal(CoreVaultState.LoggedOut, env.Session.SessionState);
    }

    [Fact]
    public async Task VaultViewModel_ItemEditor_SaveCancel_AndTrashRestoreDeleteFlows()
    {
        using var env = CreateTestSession();
        SeedTestItems(env.Session);

        int initialAll = env.Vault.AllCount;

        // 1. Open new item editor & cancel clears sensitive draft inputs
        env.Vault.OpenNewItemCommand.Execute(null);
        Assert.True(env.Vault.IsEditorOpen);
        env.Vault.DraftName = "Temp Draft";
        env.Vault.DraftPassword = "SensitiveDraftPassword!99";
        env.Vault.DraftTotpSecret = "JBSWY3DPEHPK3PXP";
        env.Vault.CancelEditCommand.Execute(null);
        Assert.False(env.Vault.IsEditorOpen);
        Assert.Equal(string.Empty, env.Vault.DraftPassword);
        Assert.Equal(string.Empty, env.Vault.DraftTotpSecret);
        Assert.Equal(initialAll, env.Vault.AllCount);

        // 2. Create new Login item with URI rule & bound desktop app
        env.Vault.OpenNewItemCommand.Execute(null);
        env.Vault.DraftName = "Production GitLab";
        env.Vault.DraftUsername = "dev@gitlab.example";
        env.Vault.DraftPassword = "StrongGitLab!Pass2026";
        env.Vault.DraftIsFavorite = true;
        env.Vault.DraftUriRules[0].Pattern = "https://gitlab.example";
        env.Vault.DraftBoundApps.First(a => a.AppId == "github").IsSelected = true;

        await env.Vault.SaveItemCommand.ExecuteAsync(null);
        Assert.False(env.Vault.IsEditorOpen);
        Assert.Equal(string.Empty, env.Vault.DraftPassword);
        Assert.Equal(initialAll + 1, env.Vault.AllCount);
        Assert.NotNull(env.Vault.SelectedItem);
        Assert.Equal("Production GitLab", env.Vault.SelectedItem.Name);
        Assert.Contains("github", env.Vault.SelectedItem.BoundAppIds);
        string createdId = env.Vault.SelectedItem.Id;

        // 3. Move to Trash -> Restore -> Move to Trash -> Delete Permanently
        int initialTrash = env.Vault.TrashCount;
        await env.Vault.MoveToTrashCommand.ExecuteAsync(null);
        Assert.Equal(initialTrash + 1, env.Vault.TrashCount);

        env.Vault.SelectItem(createdId);
        Assert.True(env.Vault.SelectedItem!.IsTrashed);

        await env.Vault.RestoreItemCommand.ExecuteAsync(null);
        Assert.Equal(initialTrash, env.Vault.TrashCount);

        env.Vault.SelectItem(createdId);
        Assert.False(env.Vault.SelectedItem!.IsTrashed);

        await env.Vault.MoveToTrashCommand.ExecuteAsync(null);
        env.Vault.SelectItem(createdId);
        await env.Vault.DeletePermanentlyCommand.ExecuteAsync(null);
        Assert.DoesNotContain(env.Session.Items, i => i.Id == createdId);
    }

    [Fact]
    public void VaultSessionService_PersistsSettingsCustomAppsAndBindingsAcrossInstances_WithoutLeakingSecrets()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "kagimio-persist-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var matching = new MatchingRuleEngine();
            var totp = new TotpService();

            using (var session1 = new VaultSessionService(matching, totp, tempDir))
            {
                SeedTestItems(session1);
                session1.Settings.ThemePreference = ThemePreference.Dark;
                session1.Settings.AutoLockMinutes = 30;
                session1.Settings.ClipboardClearSeconds = 60;

                var customApp = session1.AddDesktopApp(new DesktopAppRuleModel
                {
                    Id = "custom-corp-app",
                    Name = "Corp Client",
                    ProcessName = "CorpClient.exe",
                    ProcessMatchMode = MatchMode.Exact,
                    WindowTitlePattern = "Corp Sign In",
                    WindowTitleMatchMode = MatchMode.Contains,
                    FillStrategy = AutofillStrategy.ProtectedCopy,
                    IsEnabled = true
                });

                Assert.True(session1.BindItemToApp("item-github", customApp.Id));
            }

            // Inspect raw JSON file to guarantee zero secret leakage
            string configPath = Path.Combine(tempDir, LocalConfigStore.ConfigFileName);
            Assert.True(File.Exists(configPath));
            string rawJson = File.ReadAllText(configPath);
            Assert.DoesNotContain("G6#rX9!pT2$mV5wK8@nB", rawJson, StringComparison.Ordinal);
            Assert.DoesNotContain("MFRGGZDFMZTWQ2LK", rawJson, StringComparison.Ordinal);

            // Second instance reloads settings, custom apps, and item binding overlays cleanly
            using (var session2 = new VaultSessionService(matching, totp, tempDir))
            {
                Assert.Equal(ThemePreference.Dark, session2.Settings.ThemePreference);
                Assert.Equal(30, session2.Settings.AutoLockMinutes);
                Assert.Equal(60, session2.Settings.ClipboardClearSeconds);
                Assert.Contains(session2.DesktopApps, a => a.Id == "custom-corp-app" && a.FillStrategy == AutofillStrategy.ProtectedCopy);

                var githubItem = new VaultItemModel
                {
                    Id = "item-github",
                    Category = VaultItemCategory.Login,
                    Name = "GitHub",
                    Username = "kagimio-dev"
                };
                session2.ApplyLocalOverlay(githubItem);
                session2.Items.Add(githubItem);
                Assert.Contains("custom-corp-app", Assert.Single(session2.Items, i => i.Id == "item-github").BoundAppIds);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void AutofillPopupViewModel_HandlesDirectFillAndProtectedCopyAssistModes()
    {
        var loc = new LocalizationService();
        var popup = new AutofillPopupViewModel(loc, isDarkPreview: false);

        var candidates = new[]
        {
            new AutofillCandidateModel("item-qq-main", "QQ 主号", "mio@example.test", "QQ", true, "Q"),
            new AutofillCandidateModel("item-qq-work", "QQ 工作号", "mio.work@example.test", "QQ", false, "Q")
        };

        // 1. DirectFill mode fires CandidateConfirmed directly without showing copy assist bar
        popup.LoadCandidates("Standard App", "app.exe", candidates, isVerified: true, AutofillExecutionMode.DirectFill);
        Assert.False(popup.IsProtectedCopyAssistMode);
        Assert.False(popup.ShowCopyAssistBar);

        AutofillCandidateModel? directConfirmed = null;
        popup.CandidateConfirmed += (_, c) => directConfirmed = c;
        popup.ConfirmSelection();
        Assert.NotNull(directConfirmed);
        Assert.Equal("item-qq-main", directConfirmed.ItemId);
        Assert.False(popup.ShowCopyAssistBar);

        // 2. ProtectedCopyAssist mode expands compact inline copy bar instead of firing DirectFill
        directConfirmed = null;
        popup.LoadCandidates("QQ", "QQ.exe", candidates, isVerified: true, AutofillExecutionMode.ProtectedCopyAssist);
        Assert.True(popup.IsProtectedCopyAssistMode);
        Assert.False(popup.ShowCopyAssistBar);

        popup.ConfirmSelection();
        Assert.Null(directConfirmed);
        Assert.True(popup.ShowCopyAssistBar);

        var requestedCopies = new List<AutofillCopyRequest>();
        popup.CopyFieldRequested += (_, req) => requestedCopies.Add(req);

        popup.CopySelectedUsernameCommand.Execute(null);
        popup.CopySelectedPasswordCommand.Execute(null);
        popup.CopySelectedTotpCommand.Execute(null);

        Assert.Equal(3, requestedCopies.Count);
        Assert.Equal(AutofillCopyFieldKind.Username, requestedCopies[0].Field);
        Assert.Equal(AutofillCopyFieldKind.Password, requestedCopies[1].Field);
        Assert.Equal(AutofillCopyFieldKind.Totp, requestedCopies[2].Field);

        popup.ShowCopyFeedback(loc["popup.copiedPasteHint"]);
        Assert.Equal(loc["popup.copiedPasteHint"], popup.CopyFeedbackText);

        popup.Cancel();
        Assert.False(popup.ShowCopyAssistBar);
        Assert.True(popup.IsDismissed);
    }

    [Fact]
    public void AutofillPopupViewModel_SupportsKeyboardNavigationConfirmAndCancel()
    {
        var loc = new LocalizationService();
        var popup = new AutofillPopupViewModel(loc, isDarkPreview: true);

        Assert.True(popup.IsDarkPreview);
        Assert.Equal(0, popup.SelectedIndex);

        popup.MoveDown();
        Assert.Equal(1, popup.SelectedIndex);

        popup.MoveUp();
        Assert.Equal(0, popup.SelectedIndex);

        AutofillCandidateModel? confirmed = null;
        popup.CandidateConfirmed += (_, c) => confirmed = c;
        popup.ConfirmSelection();
        Assert.NotNull(confirmed);
        Assert.Equal(popup.Candidates[0].ItemId, confirmed.ItemId);

        bool dismissed = false;
        popup.Dismissed += (_, _) => dismissed = true;
        popup.Cancel();
        Assert.True(dismissed);
        Assert.True(popup.IsDismissed);
    }

    [Fact]
    public void AutofillPopupViewModel_EmptyCandidatesState_ExposesEmptyMessageAndRaisesLinkAccountRequested()
    {
        var loc = new LocalizationService();
        var popup = new AutofillPopupViewModel(loc, isDarkPreview: false);
        var qqTarget = new AutofillTargetContext(
            ProcessId: 4242,
            ProcessName: "QQ.exe",
            RootHwnd: new nint(0x1000),
            FocusHwnd: new nint(0x1004),
            AppRuleId: "qq",
            AppDisplayName: "QQ",
            FieldKind: AutofillFieldKind.Password,
            ExecutionMode: AutofillExecutionMode.ProtectedCopyAssist,
            AnchorRect: new ScreenRect(100, 100, 260, 36),
            IsDarkHint: false,
            DetectedAtUtc: DateTimeOffset.UtcNow,
            ControlRuntimeSignature: "sig-qq");

        popup.LoadCandidates(
            "QQ",
            "QQ.exe",
            Array.Empty<AutofillCandidateModel>(),
            isVerified: true,
            executionMode: AutofillExecutionMode.ProtectedCopyAssist,
            target: qqTarget);

        Assert.False(popup.HasCandidates);
        Assert.True(popup.HasTargetAppName);
        Assert.Equal("QQ", popup.TargetAppName);
        Assert.Null(popup.SelectedCandidate);
        Assert.False(popup.ShowCopyAssistBar);
        Assert.Equal(loc["popup.emptyHint"], popup.FooterHintText);

        string? requestedAppId = null;
        popup.LinkAccountRequested += (_, appId) => requestedAppId = appId;
        popup.LinkAccountCommand.Execute(null);
        Assert.Equal("qq", requestedAppId);
    }

    [Fact]
    public void VaultSessionService_ResolveUserInitial_ReturnsEmptyForNumericEmailsAndUppercaseForLetters()
    {
        Assert.Equal(string.Empty, VaultSessionService.ResolveUserInitial("1234567890@qq.example.test"));
        Assert.Equal(string.Empty, VaultSessionService.ResolveUserInitial("  987654@example.com"));
        Assert.Equal(string.Empty, VaultSessionService.ResolveUserInitial("_user@example.com"));
        Assert.Equal(string.Empty, VaultSessionService.ResolveUserInitial("   "));
        Assert.Equal(string.Empty, VaultSessionService.ResolveUserInitial(null));

        Assert.Equal("M", VaultSessionService.ResolveUserInitial("mio@example.test"));
        Assert.Equal("K", VaultSessionService.ResolveUserInitial("  kagimio@example.test"));
        Assert.Equal("澪", VaultSessionService.ResolveUserInitial("澪@example.test"));

        using var env = CreateTestSession();
        Assert.False(env.Session.HasUserInitial);
        Assert.False(env.Main.HasUserInitial);
        Assert.False(env.Auth.HasUserInitial);

        Assert.Equal("M", VaultSessionService.ResolveUserInitial("mio@example.test"));
    }

    [Fact]
    public void VaultViewModel_DistinguishesEmptyVaultState_FromSearchEmptyState_AndCategoryEmptyStates()
    {
        using var env = CreateTestSession();

        // 1. Completely empty vault (no search active)
        Assert.False(env.Vault.HasFilteredItems);
        Assert.False(env.Vault.IsSearchActive);
        Assert.True(env.Vault.ShowEmptyVaultState);
        Assert.False(env.Vault.ShowSearchEmptyState);
        Assert.True(env.Vault.ShowEmptyNewItemButton);
        Assert.Equal(env.Loc["vault.emptyVaultTitle"], env.Vault.EmptyStateTitle);
        Assert.Equal(env.Loc["vault.emptyVaultDesc"], env.Vault.EmptyStateSubtitle);

        // 2. Empty category (Cards) & Trash
        env.Vault.SelectCategoryCommand.Execute(VaultFilterCategory.Card);
        Assert.Equal(env.Loc["vault.emptyCategoryTitle"], env.Vault.EmptyStateTitle);
        Assert.True(env.Vault.ShowEmptyNewItemButton);

        env.Vault.SelectCategoryCommand.Execute(VaultFilterCategory.Trash);
        Assert.Equal(env.Loc["vault.emptyTrashTitle"], env.Vault.EmptyStateTitle);
        Assert.False(env.Vault.ShowEmptyNewItemButton);

        // 3. Populated vault with non-matching search query -> ShowSearchEmptyState
        SeedTestItems(env.Session);
        env.Vault.SelectCategoryCommand.Execute(VaultFilterCategory.All);
        Assert.True(env.Vault.HasFilteredItems);
        Assert.False(env.Vault.ShowEmptyVaultState);
        Assert.False(env.Vault.ShowSearchEmptyState);

        env.Vault.SearchQuery = "nonexistent-keyword-xyz";
        Assert.False(env.Vault.HasFilteredItems);
        Assert.True(env.Vault.IsSearchActive);
        Assert.False(env.Vault.ShowEmptyVaultState);
        Assert.True(env.Vault.ShowSearchEmptyState);
        Assert.Equal(env.Loc["vault.searchEmptyTitle"], env.Vault.EmptyStateTitle);
        Assert.Equal(env.Loc["vault.searchEmptyDesc"], env.Vault.EmptyStateSubtitle);

        // Clearing search restores items
        env.Vault.ClearSearchCommand.Execute(null);
        Assert.True(env.Vault.HasFilteredItems);
        Assert.False(env.Vault.IsSearchActive);
    }

    [Fact]
    public void MatchingRuleEngine_GetSuggestedUnlinkedItemsForApp_SuggestsUnboundMatchesAndSkipsBoundItems()
    {
        var engine = new MatchingRuleEngine();
        var qqApp = new DesktopAppRuleModel
        {
            Id = "qq",
            Name = "QQ",
            ProcessName = "QQ.exe",
            FillStrategy = AutofillStrategy.ProtectedCopy,
            IsEnabled = true
        };
        qqApp.MatchRules.Add(new AppMatchRuleItem(AppRuleTarget.ProcessName, "QQ.exe", MatchMode.Exact));

        var qqMainUnbound = new VaultItemModel
        {
            Id = "item-qq-main",
            Category = VaultItemCategory.Login,
            Name = "QQ 主号",
            Username = "1234567890@qq.example.test"
        };

        var qqUriMatch = new VaultItemModel
        {
            Id = "item-qq-mail",
            Category = VaultItemCategory.Login,
            Name = "个人邮箱",
            Username = "1234567890@qq.example.test",
            UriRules = { new UriRuleModel { Pattern = "https://mail.qq.com", MatchMode = MatchMode.Standard } }
        };

        var qqAlreadyBound = new VaultItemModel
        {
            Id = "item-qq-bound",
            Category = VaultItemCategory.Login,
            Name = "QQ 已绑定号",
            Username = "bound@qq.example.test",
            BoundAppIds = { "qq" }
        };

        var qqTrashed = new VaultItemModel
        {
            Id = "item-qq-trashed",
            Category = VaultItemCategory.Login,
            Name = "QQ 废弃号",
            IsTrashed = true
        };

        var qqNote = new VaultItemModel
        {
            Id = "item-qq-note",
            Category = VaultItemCategory.Note,
            Name = "QQ 密保笔记"
        };

        var unrelated = new VaultItemModel
        {
            Id = "item-github",
            Category = VaultItemCategory.Login,
            Name = "GitHub Main",
            Username = "unrelated@github.example.test",
            UriRules = { new UriRuleModel { Pattern = "https://github.com", MatchMode = MatchMode.Standard } }
        };

        var suggestions = engine.GetSuggestedUnlinkedItemsForApp(
            [qqMainUnbound, qqUriMatch, qqAlreadyBound, qqTrashed, qqNote, unrelated],
            qqApp,
            maxResults: 3);

        Assert.Equal(2, suggestions.Count);
        Assert.Equal("item-qq-main", suggestions[0].Id);
        Assert.Equal("item-qq-mail", suggestions[1].Id);
        Assert.DoesNotContain(suggestions, i => i.Id == "item-qq-bound");
        Assert.DoesNotContain(suggestions, i => i.Id == "item-qq-trashed");
        Assert.DoesNotContain(suggestions, i => i.Id == "item-qq-note");
        Assert.DoesNotContain(suggestions, i => i.Id == "item-github");
    }

    [Fact]
    public void AutofillPopupViewModel_SuggestedCandidatesFlow_RaisesSuggestionBindAndTransitionsToBoundCopyAssist()
    {
        var loc = new LocalizationService();
        var popup = new AutofillPopupViewModel(loc, isDarkPreview: false);
        var qqTarget = new AutofillTargetContext(
            ProcessId: 4242,
            ProcessName: "QQ.exe",
            RootHwnd: new nint(0x1000),
            FocusHwnd: new nint(0x1004),
            AppRuleId: "qq",
            AppDisplayName: "QQ",
            FieldKind: AutofillFieldKind.Password,
            ExecutionMode: AutofillExecutionMode.ProtectedCopyAssist,
            AnchorRect: new ScreenRect(100, 100, 260, 36),
            IsDarkHint: false,
            DetectedAtUtc: DateTimeOffset.UtcNow,
            ControlRuntimeSignature: "sig-qq");

        var suggested = new AutofillCandidateModel("item-qq-main", "QQ 主号", "1234567890@qq.example.test", "QQ", true, "Q");
        popup.LoadCandidates(
            "QQ",
            "QQ.exe",
            Array.Empty<AutofillCandidateModel>(),
            isVerified: true,
            executionMode: AutofillExecutionMode.ProtectedCopyAssist,
            target: qqTarget,
            suggestedCandidates: [suggested]);

        Assert.False(popup.HasCandidates);
        Assert.True(popup.HasSuggestedCandidates);
        Assert.True(popup.ShowSuggestionsState);
        Assert.False(popup.ShowNoAccountsEmptyState);

        AutofillCandidateModel? requestedBind = null;
        popup.SuggestionBindRequested += (_, c) => requestedBind = c;

        popup.BindSuggestedCandidateCommand.Execute(suggested);
        Assert.NotNull(requestedBind);
        Assert.Equal("item-qq-main", requestedBind!.ItemId);

        // Simulate coordinator refreshing popup after persisting bind
        popup.LoadCandidates(
            "QQ",
            "QQ.exe",
            [suggested],
            isVerified: true,
            executionMode: AutofillExecutionMode.ProtectedCopyAssist,
            target: qqTarget);
        popup.ConfirmSelection();

        Assert.True(popup.HasCandidates);
        Assert.False(popup.HasSuggestedCandidates);
        Assert.False(popup.ShowSuggestionsState);
        Assert.False(popup.ShowNoAccountsEmptyState);
        Assert.True(popup.ShowCopyAssistBar);
    }

    [Fact]
    public void Settings_ThreeTierVisualStyle_SwitchesMutuallyExclusively_AndPersistsLauncherPanelOpacity()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "kagimio-style-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var matching = new MatchingRuleEngine();
            var totp = new TotpService();
            var loc = new LocalizationService();

            using (var session1 = new VaultSessionService(matching, totp, tempDir))
            {
                var settingsVm = new SettingsViewModel(session1, loc);
                var authVm = new AuthViewModel(session1, loc);
                var genVm = new GeneratorViewModel(new PasswordGeneratorService(), loc, settings: session1.Settings);
                var afVm = new DesktopAutofillViewModel(session1, matching, loc);
                var vaultVm = new VaultViewModel(session1, matching, new PasswordGeneratorService(), totp, loc);
                var mainVm = new MainWindowViewModel(session1, loc, vaultVm, genVm, afVm, settingsVm);
                var popupVm = new AutofillPopupViewModel(loc);

                Assert.Equal(VisualStyle.Fluent, session1.Settings.VisualStyle);
                Assert.True(settingsVm.UseCpuRendering);
                Assert.True(settingsVm.IsFluentMode);
                Assert.True(authVm.IsPureFluentMode);
                Assert.False(mainVm.IsAnyAnimeMode);
                Assert.False(genVm.IsAnyAnimeMode);
                Assert.False(afVm.IsLauncherMode);
                Assert.True(vaultVm.ShowStandardEmptyState);

                // Explicitly switching skins keeps the selected renderer.
                settingsVm.SelectVisualStyleCommand.Execute(VisualStyle.LauncherAstral);
                Assert.True(settingsVm.UseCpuRendering);
                Assert.True(settingsVm.IsLauncherMode);
                Assert.False(settingsVm.IsGorgeousMode);
                Assert.False(settingsVm.IsFluentMode);
                Assert.True(authVm.IsLauncherMode);
                Assert.False(authVm.IsGorgeousMode);
                Assert.True(mainVm.IsLauncherMode);
                Assert.True(vaultVm.ShowLauncherEmptyHud);
                Assert.False(vaultVm.ShowStandardEmptyState);

                // Switch to Soft Anime (StarlightMio)
                settingsVm.SelectVisualStyleCommand.Execute(VisualStyle.StarlightMio);
                Assert.True(settingsVm.IsGorgeousMode);
                Assert.False(settingsVm.IsLauncherMode);
                Assert.True(authVm.IsGorgeousMode);
                Assert.True(mainVm.IsGorgeousMode);
                Assert.True(vaultVm.ShowStandardEmptyState);
                popupVm.SyncVisualSettings(session1.Settings);
                Assert.True(popupVm.IsGorgeousMode);
                Assert.False(popupVm.IsLauncherMode);

                // Switch to Pure Fluent
                settingsVm.SelectVisualStyleCommand.Execute(VisualStyle.Fluent);
                Assert.True(settingsVm.IsFluentMode);
                Assert.False(settingsVm.IsGorgeousMode);
                Assert.False(settingsVm.IsLauncherMode);
                Assert.False(authVm.IsAnyAnimeMode);
                Assert.False(mainVm.IsAnyAnimeMode);
                popupVm.SyncVisualSettings(session1.Settings);
                Assert.False(popupVm.IsGorgeousMode);
                Assert.False(popupVm.IsLauncherMode);

                // Switch back to LauncherAstral and test opacity clamping & persistence
                settingsVm.SelectVisualStyleCommand.Execute(VisualStyle.LauncherAstral);
                settingsVm.LauncherPanelOpacity = 1.5;
                Assert.Equal(0.94, settingsVm.LauncherPanelOpacity, 3);
                settingsVm.LauncherPanelOpacity = 0.05;
                Assert.Equal(0.25, settingsVm.LauncherPanelOpacity, 3);
                settingsVm.LauncherPanelOpacity = 0.56;
                Assert.Equal("56%", settingsVm.LauncherPanelOpacityText);
            }

            using (var session2 = new VaultSessionService(matching, totp, tempDir))
            {
                Assert.Equal(VisualStyle.LauncherAstral, session2.Settings.VisualStyle);
                Assert.Equal(0.56, session2.Settings.LauncherPanelOpacity, 3);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void LauncherSceneCatalog_AutoFollowsNavSections_LocksExplicitScene_AndPersistsSelection()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "kagimio-scene-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var matching = new MatchingRuleEngine();
            var totp = new TotpService();
            var loc = new LocalizationService();

            Assert.Equal("auto", LauncherSceneCatalog.NormalizeSceneId(null));
            Assert.Equal("auto", LauncherSceneCatalog.NormalizeSceneId("unknown-scene-id"));
            Assert.Equal(LauncherSceneCatalog.GeneratorForgeId, LauncherSceneCatalog.NormalizeSceneId("GENERATOR-FORGE"));
            Assert.Equal(5, LauncherSceneCatalog.MainSelectableScenes.Count);
            Assert.Equal(LauncherSceneCatalog.AuthSceneId, LauncherSceneCatalog.ResolveForAuth().Id);
            var loader = new Avalonia.Platform.StandardAssetLoader(typeof(LauncherSceneCatalog).Assembly);
            foreach (LauncherSceneDefinition scene in LauncherSceneCatalog.AllScenes)
            {
                bool hasDark = HasAnyVariant(loader, scene.DedicatedDarkAssetUri);
                bool hasLight = HasAnyVariant(loader, scene.DedicatedLightAssetUri);
                Assert.True(hasDark || hasLight, $"Expected embedded dedicated CG asset for scene '{scene.Id}'.");
            }

            using (var session1 = new VaultSessionService(matching, totp, tempDir))
            {
                var vaultVm = new VaultViewModel(session1, matching, new PasswordGeneratorService(), totp, loc);
                var genVm = new GeneratorViewModel(new PasswordGeneratorService(), loc, settings: session1.Settings);
                var afVm = new DesktopAutofillViewModel(session1, matching, loc);
                var setVm = new SettingsViewModel(session1, loc);
                var mainVm = new MainWindowViewModel(session1, loc, vaultVm, genVm, afVm, setVm);

                Assert.True(mainVm.IsAutoLauncherScene);
                Assert.Equal(LauncherSceneCatalog.VaultSanctuaryId, mainVm.ActiveLauncherSceneId);

                mainVm.ActiveNavSection = MainNavSection.Generator;
                Assert.Equal(LauncherSceneCatalog.GeneratorForgeId, mainVm.ActiveLauncherSceneId);

                mainVm.ActiveNavSection = MainNavSection.DesktopAutofill;
                Assert.Equal(LauncherSceneCatalog.AutofillMatrixId, mainVm.ActiveLauncherSceneId);

                mainVm.ActiveNavSection = MainNavSection.Settings;
                Assert.Equal(LauncherSceneCatalog.SettingsLoungeId, mainVm.ActiveLauncherSceneId);

                // Explicit scene pin stays fixed across page switches
                mainVm.SelectLauncherSceneCommand.Execute(LauncherSceneCatalog.VaultAuroraId);
                Assert.False(mainVm.IsAutoLauncherScene);
                Assert.Equal(LauncherSceneCatalog.VaultAuroraId, mainVm.ActiveLauncherSceneId);
                mainVm.ActiveNavSection = MainNavSection.Vault;
                Assert.Equal(LauncherSceneCatalog.VaultAuroraId, mainVm.ActiveLauncherSceneId);
                Assert.Equal(LauncherSceneCatalog.VaultAuroraId, setVm.LauncherSceneId);
            }

            using (var session2 = new VaultSessionService(matching, totp, tempDir))
            {
                Assert.Equal(LauncherSceneCatalog.VaultAuroraId, session2.Settings.LauncherSceneId);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static bool HasAnyVariant(Avalonia.Platform.StandardAssetLoader loader, string uri)
    {
        if (loader.Exists(new Uri(uri, UriKind.Absolute)))
        {
            return true;
        }

        int dot = uri.LastIndexOf('.');
        string baseUri = dot > uri.LastIndexOf('/') ? uri[..dot] : uri;
        foreach (string ext in new[] { ".png", ".jpeg", ".jpg" })
        {
            if (loader.Exists(new Uri(baseUri + ext, UriKind.Absolute)))
            {
                return true;
            }
        }

        return false;
    }

    [Fact]
    public void BulkObservableCollection_ReplaceAll_EmitsSingleResetNotificationForLargeLists()
    {
        var collection = new BulkObservableCollection<int>();
        var actions = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
        collection.CollectionChanged += (_, e) => actions.Add(e.Action);

        collection.ReplaceAll(Enumerable.Range(0, 1000));

        Assert.Equal(1000, collection.Count);
        Assert.Equal(0, collection[0]);
        Assert.Equal(999, collection[999]);
        Assert.Single(actions);
        Assert.Equal(System.Collections.Specialized.NotifyCollectionChangedAction.Reset, actions[0]);

        string vaultAxaml = File.ReadAllText(Path.Combine(FindRepoRoot(), "desktop", "src", "KagiMio.Desktop", "Views", "VaultView.axaml"));
        Assert.Contains("VirtualizingStackPanel", vaultAxaml, StringComparison.Ordinal);
        Assert.Contains("vault-virtual-list", vaultAxaml, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "TestDesktop.cmd")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate KagiMio repo root.");
    }

    private static void SeedTestItems(VaultSessionService session)
    {
        session.SessionState = CoreVaultState.Unlocked;
        var qqMain = new VaultItemModel
        {
            Id = "item-qq-main",
            Category = VaultItemCategory.Login,
            Name = "QQ 主号",
            NameEn = "QQ Main",
            Username = "mio@example.test",
            Password = "K9!mP4#vR8@qL2xW7&nT",
            TotpSecret = "JBSWY3DPEHPK3PXP",
            HasTotp = true,
            IsFavorite = true
        };
        qqMain.BoundAppIds.Add("qq");
        qqMain.UriRules.Add(new UriRuleModel { Pattern = "https://im.qq.com", MatchMode = MatchMode.Standard });
        session.AddOrUpdateVaultItem(qqMain);

        var github = new VaultItemModel
        {
            Id = "item-github",
            Category = VaultItemCategory.Login,
            Name = "GitHub",
            NameEn = "GitHub",
            Username = "kagimio-dev",
            Password = "G6#rX9!pT2$mV5wK8@nB",
            TotpSecret = "MFRGGZDFMZTWQ2LK",
            HasTotp = true,
            IsFavorite = true
        };
        github.BoundAppIds.Add("github");
        github.UriRules.Add(new UriRuleModel { Pattern = "https://github.com", MatchMode = MatchMode.Standard });
        session.AddOrUpdateVaultItem(github);
    }

    private static TestHarness CreateTestSession()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "kagimio-vm-test-" + Guid.NewGuid().ToString("N"));
        var loc = new LocalizationService();
        var matching = new MatchingRuleEngine();
        var generator = new PasswordGeneratorService();
        var totp = new TotpService();
        var session = new VaultSessionService(matching, totp, tempDir);
        var auth = new AuthViewModel(session, loc);
        var vault = new VaultViewModel(session, matching, generator, totp, loc);
        var genVm = new GeneratorViewModel(generator, loc);
        var afVm = new DesktopAutofillViewModel(session, matching, loc);
        var setVm = new SettingsViewModel(session, loc);
        var main = new MainWindowViewModel(session, loc, vault, genVm, afVm, setVm);

        return new TestHarness(tempDir, loc, session, auth, vault, genVm, afVm, setVm, main);
    }

    private sealed class TestHarness(
        string tempDir,
        LocalizationService loc,
        VaultSessionService session,
        AuthViewModel auth,
        VaultViewModel vault,
        GeneratorViewModel generator,
        DesktopAutofillViewModel desktopAutofill,
        SettingsViewModel settings,
        MainWindowViewModel main) : IDisposable
    {
        public LocalizationService Loc { get; } = loc;
        public VaultSessionService Session { get; } = session;
        public AuthViewModel Auth { get; } = auth;
        public VaultViewModel Vault { get; } = vault;
        public GeneratorViewModel Generator { get; } = generator;
        public DesktopAutofillViewModel DesktopAutofill { get; } = desktopAutofill;
        public SettingsViewModel Settings { get; } = settings;
        public MainWindowViewModel Main { get; } = main;

        public void Dispose()
        {
            Session.Dispose();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
