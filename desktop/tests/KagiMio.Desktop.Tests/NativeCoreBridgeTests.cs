using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;
using Xunit;

namespace KagiMio.Desktop.Tests;

public sealed class NativeCoreBridgeTests
{
    [Fact]
    public void ParseItemDetailResult_HandlesExplicitNullTotpNumbersWithoutThrowing()
    {
        byte[] json = System.Text.Encoding.UTF8.GetBytes("""
            {
              "ok": true,
              "item": {
                "id": "item-null-totp",
                "item_type": "login",
                "name": "Example",
                "favorite": false,
                "trashed": false,
                "shared": false,
                "notes": null,
                "username": "user@example.test",
                "password": "synthetic-password",
                "totp_uri": null,
                "totp_code": null,
                "totp_period": null,
                "totp_remaining": null,
                "uris": []
              }
            }
            """);

        var method = typeof(NativeCoreBridge).GetMethod(
            "ParseItemDetailResult",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);

        var result = Assert.IsType<CoreItemDetailResult>(method!.Invoke(null, [json]));
        Assert.True(result.Ok);
        Assert.NotNull(result.Item);
        Assert.Null(result.Item!.TotpPeriod);
        Assert.Null(result.Item!.TotpRemaining);
    }

    [Fact]
    public void CoreVersion_IsNonEmpty_AndSafeToReadRepeatedly()
    {
        string version1 = NativeCoreBridge.GetCoreVersion();
        string version2 = NativeCoreBridge.GetCoreVersion();

        Assert.False(string.IsNullOrWhiteSpace(version1));
        Assert.Equal(version1, version2);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_RejectsNullOrBlankDataDirectory(string? invalidPath)
    {
        var ex = Assert.Throws<NativeCoreException>(() => new NativeCoreBridge(invalidPath));
        Assert.Equal("KM-INVALID-INPUT", ex.ErrorCode);
    }

    [Fact]
    public async Task IsolatedDirectory_Lifecycle_Lock_List_Secret_And_ZeroLeakage()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "kagimio-desktop-ffi-test-" + Guid.NewGuid().ToString("N"));
        string isolatedDir = Path.Combine(tempRoot, "isolated-desktop-profile");
        Directory.CreateDirectory(tempRoot);

        try
        {
            using (var bridge = new NativeCoreBridge(isolatedDir))
            {
                Assert.False(string.IsNullOrWhiteSpace(bridge.Version));

                CoreStateSnapshot state = bridge.GetState();
                Assert.True(state.Ok);
                Assert.Equal(CoreVaultState.LoggedOut, state.State);
                Assert.Null(state.Email);
                Assert.Null(state.ServerUrl);
                Assert.Equal(0, state.ItemCount);
                Assert.Equal(bridge.Version, state.Version);

                // Lock & idle-lock checks must succeed cleanly on a live handle.
                Assert.True(bridge.Lock());
                Assert.False(bridge.LockIfIdle());

                // Listing items while logged out / locked must be rejected with zero items.
                RedactedItemListResult listResult = bridge.ListItems();
                Assert.False(listResult.Ok);
                Assert.Empty(listResult.Items);
                Assert.False(string.IsNullOrWhiteSpace(listResult.ErrorCode));

                // Extracting a login secret while locked/logged out must fail with null lease.
                LoginSecretResult secretResult = bridge.TakeLoginSecret("non-existent-id");
                Assert.False(secretResult.Ok);
                Assert.Null(secretResult.Lease);
                Assert.False(string.IsNullOrWhiteSpace(secretResult.ErrorCode));

                // Plain HTTP remote server must be rejected immediately offline without echoing secrets.
                CoreOperationResult insecureLogin = await bridge.LoginPasswordAsync(
                    "http://192.0.2.10",
                    "fictional-user@example.invalid",
                    "SuperSecretTestPass!9981");
                Assert.False(insecureLogin.Ok);
                Assert.Equal("KM-INSECURE-URL", insecureLogin.ErrorCode);
                Assert.DoesNotContain("SuperSecretTestPass!9981", insecureLogin.Message ?? string.Empty);
                Assert.DoesNotContain("fictional-user@example.invalid", insecureLogin.Message ?? string.Empty);
            }

            // Verify storage isolation: never creates any nativewarden path.
            string[] allCreatedEntries = Directory.Exists(tempRoot)
                ? Directory.GetFileSystemEntries(tempRoot, "*", SearchOption.AllDirectories)
                : [];
            Assert.DoesNotContain(
                allCreatedEntries,
                path => path.Contains("nativewarden", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void Dispose_IsIdempotent_AndPreventsUseAfterDispose()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "kagimio-dispose-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var bridge = new NativeCoreBridge(tempDir);
            bridge.Dispose();
            bridge.Dispose(); // Safe idempotent dispose

            Assert.Throws<ObjectDisposedException>(() => bridge.GetState());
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
    public void LoginSecretLease_ZeroizesBuffersOnDispose()
    {
        char[] user = "user@example.test".ToCharArray();
        char[] pass = "SecretPass!1234".ToCharArray();
        char[] totp = "123456".ToCharArray();

        var lease = new LoginSecretLease(user, pass, totp);
        Assert.Equal("user@example.test", lease.ReadUsername());
        Assert.Equal("SecretPass!1234", lease.ReadPassword());
        Assert.Equal("123456", lease.ReadTotp());

        lease.Dispose();

        Assert.True(lease.IsDisposed);
        Assert.All(user, c => Assert.Equal('\0', c));
        Assert.All(pass, c => Assert.Equal('\0', c));
        Assert.All(totp, c => Assert.Equal('\0', c));
        Assert.Throws<ObjectDisposedException>(() => lease.ReadPassword());
    }

    [Fact]
    public async Task ProductionFfiExports_RespectLockedState_RejectInsecureUrl_AndEnforceMemoryHygiene()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "kagimio-desktop-ffi-ext-" + Guid.NewGuid().ToString("N"));
        string isolatedDir = Path.Combine(tempRoot, "isolated-ext-profile");
        Directory.CreateDirectory(tempRoot);

        try
        {
            using var bridge = new NativeCoreBridge(isolatedDir);

            // Device unlock probes on fresh logged-out profile
            Assert.False(bridge.HasDeviceUnlock());
            Assert.Null(bridge.GetDeviceUnlockHandle());

            // Disabling when not configured must never crash and keeps HasDeviceUnlock == false
            _ = bridge.DisableDeviceUnlock();
            Assert.False(bridge.HasDeviceUnlock());

            byte[] secret = Enumerable.Repeat((byte)0x5A, 32).ToArray();
            byte[] handle = Enumerable.Repeat((byte)0xA5, 16).ToArray();
            var enableRes = await bridge.EnableDeviceUnlockAsync(secret, handle, "MasterPass!Secret99");
            Assert.False(enableRes.Ok);
            Assert.DoesNotContain("MasterPass!Secret99", enableRes.Message ?? string.Empty);

            var unlockDeviceRes = await bridge.UnlockWithDeviceAsync(secret);
            Assert.False(unlockDeviceRes.Ok);
            Assert.False(string.IsNullOrWhiteSpace(unlockDeviceRes.ErrorCode));

            // SetAutoLockMinutes requires unlocked vault
            var autoLockRes = bridge.SetAutoLockMinutes(15);
            Assert.False(autoLockRes.Ok);
            Assert.False(string.IsNullOrWhiteSpace(autoLockRes.ErrorCode));

            // Rich vault listing & detail rejected while logged out
            var vaultList = bridge.ListVaultItems(query: null, includeTrashed: true);
            Assert.False(vaultList.Ok);
            Assert.Empty(vaultList.Items);
            Assert.False(string.IsNullOrWhiteSpace(vaultList.ErrorCode));

            var detailRes = bridge.GetItemDetail("non-existent-id");
            Assert.False(detailRes.Ok);
            Assert.Null(detailRes.Item);
            Assert.False(string.IsNullOrWhiteSpace(detailRes.ErrorCode));

            // CRUD endpoints rejected safely when logged out without echoing secrets
            var createRes = await bridge.CreateItemAsync(new CoreItemCreatePayload(
                ItemType: "login",
                Name: "Test Entry",
                Username: "user@example.test",
                Password: "TopSecretPassword!42",
                Uris: [new CoreUriEntry("https://example.test", "default")]));
            Assert.False(createRes.Ok);
            Assert.DoesNotContain("TopSecretPassword!42", createRes.Message ?? string.Empty);

            var updateRes = await bridge.UpdateItemAsync("non-existent-id", new CoreItemUpdatePayload(
                Name: "Updated Name",
                Password: "AnotherSecret!88",
                IncludePassword: true));
            Assert.False(updateRes.Ok);
            Assert.DoesNotContain("AnotherSecret!88", updateRes.Message ?? string.Empty);

            Assert.False((await bridge.SetFavoriteAsync("non-existent-id", true)).Ok);
            Assert.False((await bridge.TrashItemAsync("non-existent-id")).Ok);
            Assert.False((await bridge.RestoreItemAsync("non-existent-id")).Ok);
            Assert.False((await bridge.DeleteItemAsync("non-existent-id")).Ok);

            // RequestEmailCode rejects plain HTTP for remote servers offline without echoing secrets
            var emailCodeRes = await bridge.RequestEmailCodeAsync(
                "http://192.0.2.10",
                "fictional-user@example.invalid",
                "EmailCodeSecret!77");
            Assert.False(emailCodeRes.Ok);
            Assert.Equal("KM-INSECURE-URL", emailCodeRes.ErrorCode);
            Assert.DoesNotContain("EmailCodeSecret!77", emailCodeRes.Message ?? string.Empty);

            // Logout is safe and idempotent on logged-out profile
            var logoutRes = await bridge.LogoutAsync();
            Assert.True(logoutRes.Ok);
            Assert.Equal(CoreVaultState.LoggedOut, logoutRes.State);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ExtendedKdfFfiExports_RejectOutOfBoundsKdf_AndInsecurePreloginOffline()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "kagimio-desktop-ffi-kdf-" + Guid.NewGuid().ToString("N"));
        string isolatedDir = Path.Combine(tempRoot, "isolated-kdf-profile");
        Directory.CreateDirectory(tempRoot);

        try
        {
            using var bridge = new NativeCoreBridge(isolatedDir);

            // Out-of-bounds Argon2id memory (< 16 MiB) rejected offline with KM-INVALID-KDF without echoing secrets
            var badArgon2 = new KdfLoginConfig(KdfAlgorithmOption.Argon2id, Iterations: 3, MemoryMib: 4, Parallelism: 4);
            var loginBadArgon2 = await bridge.LoginPasswordAsync(
                "https://vault.bitwarden.com",
                "fictional-user@example.invalid",
                "KdfSecretPass!4411",
                twoFactorCode: null,
                kdfConfig: badArgon2);
            Assert.False(loginBadArgon2.Ok);
            Assert.Equal("KM-INVALID-KDF", loginBadArgon2.ErrorCode);
            Assert.DoesNotContain("KdfSecretPass!4411", loginBadArgon2.Message ?? string.Empty);

            // Out-of-bounds PBKDF2 iterations (< 5000) rejected offline with KM-INVALID-KDF
            var badPbkdf2 = new KdfLoginConfig(KdfAlgorithmOption.Pbkdf2Sha256, Iterations: 100);
            var loginBadPbkdf2 = await bridge.LoginPasswordAsync(
                "https://vault.bitwarden.com",
                "fictional-user@example.invalid",
                "KdfSecretPass!4422",
                twoFactorCode: null,
                kdfConfig: badPbkdf2);
            Assert.False(loginBadPbkdf2.Ok);
            Assert.Equal("KM-INVALID-KDF", loginBadPbkdf2.ErrorCode);
            Assert.DoesNotContain("KdfSecretPass!4422", loginBadPbkdf2.Message ?? string.Empty);

            // RequestEmailCodeAsync with out-of-bounds KDF also rejected offline with KM-INVALID-KDF
            var emailBadKdf = await bridge.RequestEmailCodeAsync(
                "https://vault.bitwarden.com",
                "fictional-user@example.invalid",
                "KdfSecretPass!4433",
                kdfConfig: badArgon2);
            Assert.False(emailBadKdf.Ok);
            Assert.Equal("KM-INVALID-KDF", emailBadKdf.ErrorCode);
            Assert.DoesNotContain("KdfSecretPass!4433", emailBadKdf.Message ?? string.Empty);

            // Prelogin info rejects plain HTTP remote server offline with KM-INSECURE-URL
            var preloginInsecure = await bridge.GetPreloginInfoAsync(
                "http://192.0.2.10",
                "fictional-user@example.invalid");
            Assert.False(preloginInsecure.Ok);
            Assert.Equal("KM-INSECURE-URL", preloginInsecure.ErrorCode);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void DefaultDataDirectory_IsIsolatedUnderKagiMio()
    {
        string resolved = NativeCoreBridge.ResolveDefaultDataDirectory();
        Assert.False(string.IsNullOrWhiteSpace(resolved));
        Assert.DoesNotContain("nativewarden", resolved, StringComparison.OrdinalIgnoreCase);
    }
}
