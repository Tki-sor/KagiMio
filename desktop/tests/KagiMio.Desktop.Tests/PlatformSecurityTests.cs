using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services.Platform;
using Xunit;
using Xunit.Abstractions;

namespace KagiMio.Desktop.Tests;

public sealed class PlatformSecurityTests
{
    private readonly ITestOutputHelper _output;

    public PlatformSecurityTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void LocalConfigStore_RoundTripsSettingsCustomAppsRegexRulesAndItemBindings_AndNeverPersistsSecrets()
    {
        string tempDir = CreateTempDir("config-roundtrip");
        try
        {
            var store = new LocalConfigStore(tempDir);

            var settingsModel = new AppSettingsModel
            {
                ThemePreference = ThemePreference.Dark,
                Language = "en-US",
                ShowMascot = false,
                LaunchAtStartup = false,
                LockShortcut = "Ctrl + Alt + K",
                AutoLockMinutes = 30,
                LockOnScreenLock = false,
                EnableWindowsHello = true,
                ClipboardClearSeconds = 60,
                ExcludeClipboardHistory = true,
                AutoSync = false,
                EnableDesktopAutofill = true
            };

            var builtInOverride = new DesktopAppRuleModel
            {
                Id = "qq",
                Name = "QQ Desktop",
                ProcessName = "QQ.exe",
                ProcessMatchMode = MatchMode.Exact,
                WindowTitlePattern = "^QQ.*登录$",
                WindowTitleMatchMode = MatchMode.Regex,
                IsEnabled = true,
                FillStrategy = AutofillStrategy.SmartAutofill,
                IconGlyph = "Q"
            };

            var customApp = new DesktopAppRuleModel
            {
                Id = "custom-erp",
                Name = "Internal ERP",
                ProcessName = @"^erp-(client|admin)\.exe$",
                ProcessMatchMode = MatchMode.Regex,
                WindowTitlePattern = @"^ERP\s+Sign\s+In$",
                WindowTitleMatchMode = MatchMode.Regex,
                IsEnabled = true,
                FillStrategy = AutofillStrategy.ProtectedCopy,
                IconGlyph = "E"
            };

            // Populate a VaultItemModel with real secrets to ensure CaptureOverlayFrom NEVER leaks them.
            var sensitiveItem = new VaultItemModel
            {
                Id = "bw-item-42",
                Category = VaultItemCategory.Login,
                Name = "Corporate ERP",
                Username = "alice@example.com",
                Password = "SuperSecret!Password#2026",
                TotpSecret = "JBSWY3DPEHPK3PXP",
                CardNumber = "4111-2222-3333-4444",
                CardCvv = "987",
                Notes = "Top-secret recovery phrase DO NOT PERSIST"
            };
            sensitiveItem.BoundAppIds.Add("qq");
            sensitiveItem.BoundAppIds.Add("custom-erp");
            sensitiveItem.UriRules.Add(new UriRuleModel { Pattern = "https://erp.example.com", MatchMode = MatchMode.Standard });
            sensitiveItem.UriRules.Add(new UriRuleModel { Pattern = @"^https://.*\.erp\.internal/auth$", MatchMode = MatchMode.Regex });

            var configToSave = new DesktopConfigData
            {
                Settings = AppSettingsSnapshot.FromModel(settingsModel),
                DesktopAppRules =
                [
                    DesktopAppRuleSnapshot.FromModel(builtInOverride, isCustom: false),
                    DesktopAppRuleSnapshot.FromModel(customApp, isCustom: true)
                ],
                ItemBindings = new Dictionary<string, ItemLocalBindingOverlay>(StringComparer.Ordinal)
                {
                    [sensitiveItem.Id] = DesktopConfigData.CaptureOverlayFrom(sensitiveItem)
                }
            };

            store.Save(configToSave);

            Assert.True(File.Exists(store.ConfigFilePath));
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));

            // Strict security redline: serialized JSON must NEVER contain secret keys or values.
            string rawJson = File.ReadAllText(store.ConfigFilePath, Encoding.UTF8);
            string[] forbiddenKeys = ["\"password\"", "\"totpSecret\"", "\"cardCvv\"", "\"cardNumber\"", "\"notes\""];
            foreach (string key in forbiddenKeys)
            {
                Assert.DoesNotContain(key, rawJson, StringComparison.OrdinalIgnoreCase);
            }

            string[] forbiddenValues =
            [
                "SuperSecret!Password#2026",
                "JBSWY3DPEHPK3PXP",
                "4111-2222-3333-4444",
                "987",
                "Top-secret recovery phrase"
            ];
            foreach (string secret in forbiddenValues)
            {
                Assert.DoesNotContain(secret, rawJson, StringComparison.Ordinal);
            }

            // Reload from disk with a new LocalConfigStore instance and verify full round-trip.
            var reloadStore = new LocalConfigStore(tempDir);
            DesktopConfigData loaded = reloadStore.Load();

            Assert.False(reloadStore.LastLoadRecoveredFromCorruption);
            Assert.Equal(LocalConfigStore.CurrentSchemaVersion, loaded.SchemaVersion);

            var appliedSettings = new AppSettingsModel();
            loaded.Settings.ApplyTo(appliedSettings);
            Assert.Equal(ThemePreference.Dark, appliedSettings.ThemePreference);
            Assert.Equal("en-US", appliedSettings.Language);
            Assert.False(appliedSettings.ShowMascot);
            Assert.False(appliedSettings.LaunchAtStartup);
            Assert.Equal("Ctrl + Alt + K", appliedSettings.LockShortcut);
            Assert.Equal(30, appliedSettings.AutoLockMinutes);
            Assert.False(appliedSettings.LockOnScreenLock);
            Assert.True(appliedSettings.EnableWindowsHello);
            Assert.Equal(60, appliedSettings.ClipboardClearSeconds);
            Assert.True(appliedSettings.ExcludeClipboardHistory);
            Assert.False(appliedSettings.AutoSync);
            Assert.True(appliedSettings.EnableDesktopAutofill);

            Assert.Equal(2, loaded.DesktopAppRules.Count);
            DesktopAppRuleSnapshot reloadedCustom = Assert.Single(loaded.DesktopAppRules, r => r.Id == "custom-erp");
            Assert.True(reloadedCustom.IsCustom);
            Assert.Equal(@"^erp-(client|admin)\.exe$", reloadedCustom.ProcessName);
            Assert.Equal(MatchMode.Regex, reloadedCustom.ProcessMatchMode);
            Assert.Equal(@"^ERP\s+Sign\s+In$", reloadedCustom.WindowTitlePattern);
            Assert.Equal(MatchMode.Regex, reloadedCustom.WindowTitleMatchMode);
            Assert.Equal(AutofillStrategy.ProtectedCopy, reloadedCustom.FillStrategy);
            Assert.NotNull(reloadedCustom.MatchRules);
            Assert.Equal(2, reloadedCustom.MatchRules!.Count);
            Assert.Contains(reloadedCustom.MatchRules, r => r.Target == AppRuleTarget.ProcessName && r.Pattern == @"^erp-(client|admin)\.exe$" && r.MatchMode == MatchMode.Regex);
            Assert.Contains(reloadedCustom.MatchRules, r => r.Target == AppRuleTarget.WindowTitle && r.Pattern == @"^ERP\s+Sign\s+In$" && r.MatchMode == MatchMode.Regex);

            Assert.True(loaded.ItemBindings.TryGetValue("bw-item-42", out ItemLocalBindingOverlay? overlay));
            Assert.NotNull(overlay);
            Assert.Equal(["qq", "custom-erp"], overlay.BoundAppIds);
            Assert.Equal(2, overlay.UriRules.Count);
            Assert.Contains(overlay.UriRules, r => r.MatchMode == MatchMode.Regex && r.Pattern == @"^https://.*\.erp\.internal/auth$");

            // Verify overlay merges onto a fresh Bitwarden item cleanly without duplicates.
            var freshItem = new VaultItemModel { Id = "bw-item-42" };
            freshItem.BoundAppIds.Add("qq");
            loaded.ApplyOverlayTo(freshItem);
            Assert.Equal(["qq", "custom-erp"], freshItem.BoundAppIds);
            Assert.Equal(2, freshItem.UriRules.Count);
        }
        finally
        {
            CleanupTempDir(tempDir);
        }
    }

    [Fact]
    public void LocalConfigStore_MigratesLegacyConfigWithoutMatchRules_SkipsBrokenQqTitleAndPreservesCustomTitle()
    {
        string tempDir = CreateTempDir("config-legacy-migration");
        try
        {
            var store = new LocalConfigStore(tempDir);
            const string legacyJson = """
            {
              "schemaVersion": 1,
              "settings": { "language": "zh-CN" },
              "desktopAppRules": [
                {
                  "id": "qq",
                  "name": "QQ",
                  "processName": "QQ.exe",
                  "processMatchMode": "exact",
                  "windowTitlePattern": "^QQ.*登录$",
                  "windowTitleMatchMode": "regex",
                  "isEnabled": true,
                  "fillStrategy": "smartAutofill",
                  "iconGlyph": "Q",
                  "isCustom": false
                },
                {
                  "id": "custom-erp",
                  "name": "Custom ERP",
                  "processName": "erp.exe",
                  "processMatchMode": "exact",
                  "windowTitlePattern": "^ERP Sign In$",
                  "windowTitleMatchMode": "regex",
                  "isEnabled": true,
                  "fillStrategy": "smartAutofill",
                  "iconGlyph": "E",
                  "isCustom": true
                },
                {
                  "id": "empty-title-app",
                  "name": "No Title",
                  "processName": "notitle.exe",
                  "processMatchMode": "exact",
                  "windowTitlePattern": "   ",
                  "windowTitleMatchMode": "contains",
                  "isEnabled": true,
                  "fillStrategy": "smartAutofill",
                  "iconGlyph": "N",
                  "isCustom": true
                }
              ],
              "itemBindings": {}
            }
            """;
            File.WriteAllText(store.ConfigFilePath, legacyJson, Encoding.UTF8);

            DesktopConfigData migrated = store.Load();
            Assert.False(store.LastLoadRecoveredFromCorruption);

            // 1. QQ migrates ProcessName only and drops broken seeded "^QQ.*登录$"
            DesktopAppRuleSnapshot qq = Assert.Single(migrated.DesktopAppRules, r => r.Id == "qq");
            Assert.NotNull(qq.MatchRules);
            AppMatchRuleSnapshot qqSingle = Assert.Single(qq.MatchRules!);
            Assert.Equal(AppRuleTarget.ProcessName, qqSingle.Target);
            Assert.Equal("QQ.exe", qqSingle.Pattern);
            Assert.Equal(MatchMode.Exact, qqSingle.MatchMode);
            Assert.Equal(string.Empty, qq.WindowTitlePattern);

            // 2. Custom non-default window title rule is preserved
            DesktopAppRuleSnapshot erp = Assert.Single(migrated.DesktopAppRules, r => r.Id == "custom-erp");
            Assert.NotNull(erp.MatchRules);
            Assert.Equal(2, erp.MatchRules!.Count);
            Assert.Contains(erp.MatchRules, r => r.Target == AppRuleTarget.ProcessName && r.Pattern == "erp.exe" && r.MatchMode == MatchMode.Exact);
            Assert.Contains(erp.MatchRules, r => r.Target == AppRuleTarget.WindowTitle && r.Pattern == "^ERP Sign In$" && r.MatchMode == MatchMode.Regex);

            // 3. Empty windowTitlePattern is skipped
            DesktopAppRuleSnapshot noTitle = Assert.Single(migrated.DesktopAppRules, r => r.Id == "empty-title-app");
            AppMatchRuleSnapshot noTitleSingle = Assert.Single(noTitle.MatchRules!);
            Assert.Equal(AppRuleTarget.ProcessName, noTitleSingle.Target);
            Assert.Equal("notitle.exe", noTitleSingle.Pattern);
        }
        finally
        {
            CleanupTempDir(tempDir);
        }
    }

    [Fact]
    public void LocalConfigStore_CorruptJson_BacksUpCorruptFileAndFallsBackToDefaults()
    {
        string tempDir = CreateTempDir("config-corrupt");
        try
        {
            var store = new LocalConfigStore(tempDir);
            const string brokenPayload = "{ \"schemaVersion\": 1, \"settings\": { \"themePreference\": INVALID";
            File.WriteAllText(store.ConfigFilePath, brokenPayload, Encoding.UTF8);

            DesktopConfigData recovered = store.Load();

            Assert.True(store.LastLoadRecoveredFromCorruption);
            Assert.False(string.IsNullOrWhiteSpace(store.LastCorruptBackupPath));
            Assert.True(File.Exists(store.LastCorruptBackupPath));
            Assert.Equal(brokenPayload, File.ReadAllText(store.LastCorruptBackupPath!, Encoding.UTF8));

            Assert.Equal(ThemePreference.System, recovered.Settings.ThemePreference);
            Assert.Equal(15, recovered.Settings.AutoLockMinutes);
            Assert.Equal(30, recovered.Settings.ClipboardClearSeconds);
            Assert.Empty(recovered.DesktopAppRules);
            Assert.Empty(recovered.ItemBindings);
        }
        finally
        {
            CleanupTempDir(tempDir);
        }
    }

    [Fact]
    public void LocalConfigStore_DefaultDataDirectory_UsesKagiMioNamespaceOnly()
    {
        string defaultDir = LocalConfigStore.GetDefaultKagiMioDataDirectory();
        Assert.EndsWith("KagiMio", defaultDir, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("nativewarden", defaultDir, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WindowsSessionGuardService_ShortcutParser_ParsesValidAndRejectsInvalid()
    {
        Assert.True(WindowsSessionGuardService.TryParseShortcut("Ctrl + Shift + L", out uint mod1, out uint vk1));
        Assert.Equal(WindowsSessionGuardService.ModControl | WindowsSessionGuardService.ModShift, mod1);
        Assert.Equal((uint)'L', vk1);

        Assert.True(WindowsSessionGuardService.TryParseShortcut("Ctrl+Shift+L", out uint mod2, out uint vk2));
        Assert.Equal(mod1, mod2);
        Assert.Equal(vk1, vk2);

        Assert.True(WindowsSessionGuardService.TryParseShortcut("Alt + F12", out uint mod3, out uint vk3));
        Assert.Equal(WindowsSessionGuardService.ModAlt, mod3);
        Assert.Equal(0x7Bu, vk3); // VK_F12

        Assert.True(WindowsSessionGuardService.TryParseShortcut("Win + Shift + K", out uint mod4, out uint vk4));
        Assert.Equal(WindowsSessionGuardService.ModWin | WindowsSessionGuardService.ModShift, mod4);
        Assert.Equal((uint)'K', vk4);

        Assert.True(WindowsSessionGuardService.TryParseShortcut("Control + Alt + Delete", out uint mod5, out uint vk5));
        Assert.Equal(WindowsSessionGuardService.ModControl | WindowsSessionGuardService.ModAlt, mod5);
        Assert.Equal(0x2Eu, vk5); // VK_DELETE

        string?[] invalidShortcuts =
        [
            null,
            "",
            "   ",
            "L",
            "F12",
            "Ctrl",
            "Ctrl + Shift",
            "Ctrl + A + B",
            "Ctrl + + L",
            "+ Ctrl + L",
            "Ctrl + L +",
            "Ctrl + NotARealKey",
            "Ctrl + F25"
        ];

        foreach (string? invalid in invalidShortcuts)
        {
            Assert.False(
                WindowsSessionGuardService.TryParseShortcut(invalid, out _, out _),
                $"Expected invalid shortcut '{invalid ?? "<null>"}' to be rejected.");
        }
    }

    [Fact]
    public void WindowsSessionGuardService_StartUpdateAndDispose_CompletesCleanlyWithoutHang()
    {
        var sw = Stopwatch.StartNew();
        using (var guard = new WindowsSessionGuardService())
        {
            guard.Start();

            if (OperatingSystem.IsWindows())
            {
                Assert.True(guard.IsRunning);
                Assert.False(guard.UpdateHotkey("InvalidShortcutOnly"));

                // Use a high-modifier rare combination so we avoid colliding with active desktop apps.
                bool registered = guard.UpdateHotkey("Ctrl + Alt + Shift + F12");
                if (registered)
                {
                    Assert.Equal("Ctrl + Alt + Shift + F12", guard.RegisteredHotkey);
                }

                Assert.True(guard.UpdateHotkey(null));
                Assert.Null(guard.RegisteredHotkey);
            }

            guard.Stop();
            Assert.False(guard.IsRunning);
            guard.Dispose(); // Must remain idempotent after Stop()
        }

        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Session guard lifecycle took too long: {sw.Elapsed}");
    }

    [Fact]
    public void WindowsSessionGuardService_SetPopupEscapeCapture_TogglesAndStopsCleanlyWithoutHang()
    {
        var sw = Stopwatch.StartNew();
        using (var guard = new WindowsSessionGuardService())
        {
            // Calling before Start is safe and returns false.
            Assert.False(guard.SetPopupEscapeCapture(true));
            Assert.False(guard.SetPopupEscapeCapture(false));

            guard.Start();

            if (OperatingSystem.IsWindows())
            {
                Assert.True(guard.IsRunning);

                bool captured = guard.SetPopupEscapeCapture(true);
                if (captured)
                {
                    // Idempotent enable while already active.
                    Assert.True(guard.SetPopupEscapeCapture(true));
                }

                // Disable always succeeds cleanly while running.
                Assert.True(guard.SetPopupEscapeCapture(false));
                Assert.True(guard.SetPopupEscapeCapture(false));
            }

            guard.Stop();
            Assert.False(guard.IsRunning);

            // Calling after Stop is safe and does not hang.
            Assert.False(guard.SetPopupEscapeCapture(true));
            Assert.False(guard.SetPopupEscapeCapture(false));
        }

        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Popup Escape capture lifecycle took too long: {sw.Elapsed}");
    }

    [Fact]
    public async Task WindowsProtectedClipboardService_EnforcesSequenceOwnershipAutoClearAndHistoryExclusion()
    {
        var fakeBackend = new FakeClipboardBackend();
        using var clipboard = new WindowsProtectedClipboardService(fakeBackend, tickIntervalMs: 30);

        var countdownEvents = new List<int>();
        clipboard.ClearCountdownChanged += (_, remaining) =>
        {
            lock (countdownEvents)
            {
                countdownEvents.Add(remaining);
            }
        };

        // 1. CopySecret sets history exclusion and starts countdown.
        Assert.True(clipboard.CopySecret("S3cr3t!Token".AsSpan(), excludeFromHistory: true, autoClearSeconds: 3));
        Assert.Equal("S3cr3t!Token", fakeBackend.CurrentText);
        Assert.True(fakeBackend.LastApplyHistoryExclusions);
        Assert.Equal(3, clipboard.ActiveClearRemainingSeconds);

        // 2. Immediate ClearNowIfOwned clears because sequence matches.
        Assert.True(clipboard.ClearNowIfOwned());
        Assert.Null(fakeBackend.CurrentText);
        Assert.Equal(1, fakeBackend.ClearCalls);
        Assert.Equal(0, clipboard.ActiveClearRemainingSeconds);

        // 3. Second ClearNowIfOwned is a no-op.
        Assert.False(clipboard.ClearNowIfOwned());
        Assert.Equal(1, fakeBackend.ClearCalls);

        // 4. Non-sensitive CopyText must NOT apply history exclusion.
        Assert.True(clipboard.CopyText("alice@example.com", isSensitive: false, excludeFromHistory: true, autoClearSeconds: 0));
        Assert.False(fakeBackend.LastApplyHistoryExclusions);

        // 5. External clipboard overwrite advances sequence number => ClearNowIfOwned MUST NOT clear it!
        Assert.True(clipboard.CopySecret("Password#1".AsSpan(), excludeFromHistory: true, autoClearSeconds: 5));
        fakeBackend.SimulateExternalCopy("UserCopiedSomethingElse");
        Assert.False(clipboard.ClearNowIfOwned());
        Assert.Equal("UserCopiedSomethingElse", fakeBackend.CurrentText);
        Assert.Equal(1, fakeBackend.ClearCalls);

        // 6. Auto-clear timer clears automatically when sequence still matches.
        Assert.True(clipboard.CopySecret("AutoClearSecret".AsSpan(), excludeFromHistory: true, autoClearSeconds: 2));
        await WaitUntilAsync(() => fakeBackend.ClearCalls == 2, timeoutMs: 2000);
        Assert.Equal(2, fakeBackend.ClearCalls);
        Assert.Null(fakeBackend.CurrentText);
        Assert.Equal(0, clipboard.ActiveClearRemainingSeconds);

        // 7. Auto-clear timer aborts cleanly if external app overwrites clipboard before timer expires.
        Assert.True(clipboard.CopySecret("WillBeSuperseded".AsSpan(), excludeFromHistory: true, autoClearSeconds: 3));
        fakeBackend.SimulateExternalCopy("ExternalTextSafe");
        await WaitUntilAsync(() => clipboard.ActiveClearRemainingSeconds == 0, timeoutMs: 2000);
        Assert.Equal("ExternalTextSafe", fakeBackend.CurrentText);
        Assert.Equal(2, fakeBackend.ClearCalls);

        lock (countdownEvents)
        {
            Assert.Contains(0, countdownEvents);
        }
    }

    [Fact]
    public void WindowsProtectedClipboardService_RegistersHistoryExclusionFormatsOnWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var (excludeMonitor, canIncludeInHistory, canUploadToCloud) =
            WindowsProtectedClipboardService.ProbeHistoryExclusionFormatIds();

        Assert.InRange(excludeMonitor, 0xC000u, 0xFFFFu);
        Assert.InRange(canIncludeInHistory, 0xC000u, 0xFFFFu);
        Assert.InRange(canUploadToCloud, 0xC000u, 0xFFFFu);
        Assert.NotEqual(excludeMonitor, canIncludeInHistory);
        Assert.NotEqual(canIncludeInHistory, canUploadToCloud);
    }

    [Fact]
    public void WindowsHelloService_BuildKeyName_IsStrictlyIsolatedToKagiMioNamespace()
    {
        string key1 = WindowsHelloService.BuildKeyName("alice@example.com|https://vault.bitwarden.com");
        string key2 = WindowsHelloService.BuildKeyName("alice@example.com|https://vault.bitwarden.com");
        string key3 = WindowsHelloService.BuildKeyName("bob@example.com|https://vault.bitwarden.com");

        Assert.Equal(key1, key2);
        Assert.NotEqual(key1, key3);
        Assert.StartsWith("KagiMio-Hello-", key1, StringComparison.Ordinal);
        Assert.Equal("KagiMio-Hello-".Length + 24, key1.Length);
        Assert.DoesNotContain("NativeWarden", key1, StringComparison.OrdinalIgnoreCase);

        string suffix = key1["KagiMio-Hello-".Length..];
        Assert.All(suffix, c => Assert.True((c is >= '0' and <= '9') || (c is >= 'a' and <= 'f')));
    }

    [Fact]
    public async Task WindowsHelloService_CheckAvailabilityAsync_SmokeCheck_NoInteractivePrompt()
    {
        var service = new WindowsHelloService();
        WindowsHelloAvailability availability = await service.CheckAvailabilityAsync();

        Assert.False(string.IsNullOrWhiteSpace(availability.Detail));
        Assert.Equal(availability.IsAvailable, availability.Tier != DeviceUnlockProtectionTier.Unavailable);

        _output.WriteLine($"Windows Hello availability: IsAvailable={availability.IsAvailable}, Tier={availability.Tier}, Detail={availability.Detail}");
    }

    [Fact]
    public void WindowsHelloService_DpapiHandle_RoundTripsAndIsolatesByAccount()
    {
#if WINDOWS
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string keyA = WindowsHelloService.BuildKeyName("alice@example.com|https://vault.example.com");
        string keyB = WindowsHelloService.BuildKeyName("bob@example.com|https://vault.example.com");

        byte[] secret = RandomNumberGenerator.GetBytes(32);
        byte[]? unwrapped = null;
        try
        {
            byte[] handle = WindowsHelloService.ProtectDpapiHandle(keyA, secret);
            Assert.True(WindowsHelloService.IsDpapiHandle(handle));

            Assert.True(WindowsHelloService.TryUnprotectDpapiHandle(keyA, handle, out unwrapped));
            Assert.NotNull(unwrapped);
            Assert.Equal(secret, unwrapped);

            // Different account entropy MUST fail to unwrap.
            Assert.False(WindowsHelloService.TryUnprotectDpapiHandle(keyB, handle, out byte[]? wrongAccountSecret));
            Assert.Null(wrongAccountSecret);

            // Tampered handle MUST fail to unwrap.
            byte[] tampered = (byte[])handle.Clone();
            tampered[^1] ^= 0xFF;
            Assert.False(WindowsHelloService.TryUnprotectDpapiHandle(keyA, tampered, out byte[]? tamperedSecret));
            Assert.Null(tamperedSecret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
            if (unwrapped is not null)
            {
                CryptographicOperations.ZeroMemory(unwrapped);
            }
        }
#endif
    }

    [Fact]
    public async Task UnavailableWindowsHelloService_GracefullyReportsUnavailable()
    {
        var fallback = new UnavailableWindowsHelloService();

        var availability = await fallback.CheckAvailabilityAsync();
        Assert.False(availability.IsAvailable);
        Assert.Equal(DeviceUnlockProtectionTier.Unavailable, availability.Tier);

        var enroll = await fallback.EnrollAsync("user@example.com");
        Assert.False(enroll.Ok);
        Assert.Equal(DeviceUnlockFailureReason.Unavailable, enroll.FailureReason);

        var unlock = await fallback.UnlockAsync("user@example.com", [1, 2, 3]);
        Assert.False(unlock.Ok);
        Assert.Equal(DeviceUnlockFailureReason.Unavailable, unlock.FailureReason);

        await fallback.RemoveCredentialAsync("user@example.com");
    }

    [Fact]
    public void WindowsStartupRegistrationService_IsolatedSubKey_SetsReadsAndDeletesValue()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // Strictly isolated test registry subkey; NEVER touches HKCU\...\CurrentVersion\Run.
        string testSubKey = $@"Software\KagiMio\UnitTests\Startup_{Guid.NewGuid():N}";
        try
        {
            var service = new WindowsStartupRegistrationService(testSubKey, "KagiMioTest");
            Assert.False(service.IsEnabled());
            Assert.Null(service.GetRegisteredCommand());

            const string fakeExe = @"C:\Program Files\KagiMio\KagiMio.Desktop.exe";
            Assert.True(service.SetEnabled(true, fakeExe));
            Assert.True(service.IsEnabled());
            Assert.Equal($"\"{fakeExe}\" --background", service.GetRegisteredCommand());

            Assert.True(service.SetEnabled(false));
            Assert.False(service.IsEnabled());
            Assert.Null(service.GetRegisteredCommand());

            // Deleting again when absent should remain idempotent and succeed.
            Assert.True(service.SetEnabled(false));
        }
        finally
        {
            WindowsStartupRegistrationService.DeleteSubKeyTreeForTest(testSubKey);
        }
    }

    private static string CreateTempDir(string prefix)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"kagimio-{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void CleanupTempDir(string dir)
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (!predicate() && sw.ElapsedMilliseconds < timeoutMs)
        {
            await Task.Delay(15).ConfigureAwait(false);
        }
    }

    private sealed class FakeClipboardBackend : IClipboardBackend
    {
        private readonly object _lock = new();
        private uint _sequence = 100;

        public string? CurrentText { get; private set; }

        public bool LastApplyHistoryExclusions { get; private set; }

        public int ClearCalls { get; private set; }

        public bool WriteUnicodeText(ReadOnlySpan<char> text, bool applyHistoryExclusions, out uint sequenceNumber)
        {
            lock (_lock)
            {
                CurrentText = new string(text);
                LastApplyHistoryExclusions = applyHistoryExclusions;
                _sequence++;
                sequenceNumber = _sequence;
                return true;
            }
        }

        public uint GetSequenceNumber()
        {
            lock (_lock)
            {
                return _sequence;
            }
        }

        public bool ClearClipboard()
        {
            lock (_lock)
            {
                CurrentText = null;
                ClearCalls++;
                _sequence++;
                return true;
            }
        }

        public void SimulateExternalCopy(string text)
        {
            lock (_lock)
            {
                CurrentText = text;
                _sequence++;
            }
        }
    }
}
