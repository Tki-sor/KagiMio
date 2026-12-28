using System.Security.Cryptography;
using System.Text;

#if WINDOWS
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Windows.Security.Credentials;
using Windows.Security.Credentials.UI;
using Windows.Security.Cryptography;
using Windows.Storage.Streams;
#endif

namespace KagiMio.Desktop.Services.Platform;

public sealed class UnavailableWindowsHelloService : IWindowsHelloService
{
    private readonly string _reason;

    public UnavailableWindowsHelloService(string reason = "Windows Hello is only supported on Windows 10/11.")
    {
        _reason = reason;
    }

    public Task<WindowsHelloAvailability> CheckAvailabilityAsync(CancellationToken ct = default)
    {
        return Task.FromResult(new WindowsHelloAvailability(
            IsAvailable: false,
            Tier: DeviceUnlockProtectionTier.Unavailable,
            Detail: _reason));
    }

    public Task<WindowsHelloEnrollResult> EnrollAsync(
        string accountKey,
        nint ownerWindowHandle = 0,
        CancellationToken ct = default)
    {
        return Task.FromResult(new WindowsHelloEnrollResult(
            Ok: false,
            Secret: null,
            Handle: null,
            Tier: DeviceUnlockProtectionTier.Unavailable,
            FailureReason: DeviceUnlockFailureReason.Unavailable,
            ErrorMessage: _reason));
    }

    public Task<WindowsHelloUnlockResult> UnlockAsync(
        string accountKey,
        byte[] handle,
        nint ownerWindowHandle = 0,
        CancellationToken ct = default)
    {
        return Task.FromResult(new WindowsHelloUnlockResult(
            Ok: false,
            Secret: null,
            Tier: DeviceUnlockProtectionTier.Unavailable,
            FailureReason: DeviceUnlockFailureReason.Unavailable,
            ErrorMessage: _reason));
    }

    public Task RemoveCredentialAsync(string accountKey, CancellationToken ct = default)
    {
        return Task.CompletedTask;
    }
}

public sealed class WindowsHelloService : IWindowsHelloService
{
    public const string KeyNamePrefix = "KagiMio-Hello-";

    private const int KeyHashHexLength = 24;
#if WINDOWS
    private const int SecretLengthBytes = 32;
    private const int ChallengeLengthBytes = 32;
    private const string DefaultEnrollPrompt = "Verify your identity to enable Windows Hello unlock for KagiMio.";
    private const string DefaultUnlockPrompt = "Verify your identity to unlock your KagiMio vault.";
#endif

    private static readonly byte[] DpapiHandlePrefix = Encoding.ASCII.GetBytes("DPAPI1:");

    public static IWindowsHelloService CreateDefault()
    {
#if WINDOWS
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            return new WindowsHelloService();
        }
#endif
        return new UnavailableWindowsHelloService();
    }

    /// <summary>
    /// Builds an isolated Windows Hello NGC key name strictly namespaced to KagiMio.
    /// Format: "KagiMio-Hello-" + lowercase hex SHA-256(accountKey)[..24].
    /// </summary>
    public static string BuildKeyName(string accountKey)
    {
        if (string.IsNullOrWhiteSpace(accountKey))
        {
            throw new ArgumentException("Account key must not be empty.", nameof(accountKey));
        }

        byte[] inputBytes = Encoding.UTF8.GetBytes(accountKey.Trim());
        byte[] hashBytes = SHA256.HashData(inputBytes);
        try
        {
            string hex = Convert.ToHexString(hashBytes).ToLowerInvariant();
            return KeyNamePrefix + hex[..KeyHashHexLength];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(hashBytes);
        }
    }

    internal static bool IsDpapiHandle(ReadOnlySpan<byte> handle)
    {
        return handle.Length > DpapiHandlePrefix.Length &&
               handle[..DpapiHandlePrefix.Length].SequenceEqual(DpapiHandlePrefix);
    }

    public async Task<WindowsHelloAvailability> CheckAvailabilityAsync(CancellationToken ct = default)
    {
#if WINDOWS
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            return new WindowsHelloAvailability(false, DeviceUnlockProtectionTier.Unavailable, "Requires Windows 10 2004 or newer.");
        }

        return await CheckAvailabilityWindowsAsync(ct).ConfigureAwait(false);
#else
        await Task.CompletedTask.ConfigureAwait(false);
        return new WindowsHelloAvailability(false, DeviceUnlockProtectionTier.Unavailable, "Windows Hello is unavailable on this platform.");
#endif
    }

    public async Task<WindowsHelloEnrollResult> EnrollAsync(
        string accountKey,
        nint ownerWindowHandle = 0,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(accountKey))
        {
            return new WindowsHelloEnrollResult(
                Ok: false,
                Secret: null,
                Handle: null,
                Tier: DeviceUnlockProtectionTier.Unavailable,
                FailureReason: DeviceUnlockFailureReason.Failed,
                ErrorMessage: "Account key is required.");
        }

#if WINDOWS
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            return new WindowsHelloEnrollResult(
                Ok: false,
                Secret: null,
                Handle: null,
                Tier: DeviceUnlockProtectionTier.Unavailable,
                FailureReason: DeviceUnlockFailureReason.Unavailable,
                ErrorMessage: "Requires Windows 10 2004 or newer.");
        }

        return await EnrollWindowsAsync(accountKey, ownerWindowHandle, ct).ConfigureAwait(false);
#else
        await Task.CompletedTask.ConfigureAwait(false);
        return new WindowsHelloEnrollResult(
            Ok: false,
            Secret: null,
            Handle: null,
            Tier: DeviceUnlockProtectionTier.Unavailable,
            FailureReason: DeviceUnlockFailureReason.Unavailable,
            ErrorMessage: "Windows Hello is unavailable on this platform.");
#endif
    }

    public async Task<WindowsHelloUnlockResult> UnlockAsync(
        string accountKey,
        byte[] handle,
        nint ownerWindowHandle = 0,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(accountKey))
        {
            return new WindowsHelloUnlockResult(
                Ok: false,
                Secret: null,
                Tier: DeviceUnlockProtectionTier.Unavailable,
                FailureReason: DeviceUnlockFailureReason.Failed,
                ErrorMessage: "Account key is required.");
        }

        if (handle is null || handle.Length == 0)
        {
            return new WindowsHelloUnlockResult(
                Ok: false,
                Secret: null,
                Tier: DeviceUnlockProtectionTier.Unavailable,
                FailureReason: DeviceUnlockFailureReason.KeyInvalidated,
                ErrorMessage: "Windows Hello unlock handle is missing or empty.");
        }

#if WINDOWS
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            return new WindowsHelloUnlockResult(
                Ok: false,
                Secret: null,
                Tier: DeviceUnlockProtectionTier.Unavailable,
                FailureReason: DeviceUnlockFailureReason.Unavailable,
                ErrorMessage: "Requires Windows 10 2004 or newer.");
        }

        return await UnlockWindowsAsync(accountKey, handle, ownerWindowHandle, ct).ConfigureAwait(false);
#else
        await Task.CompletedTask.ConfigureAwait(false);
        return new WindowsHelloUnlockResult(
            Ok: false,
            Secret: null,
            Tier: DeviceUnlockProtectionTier.Unavailable,
            FailureReason: DeviceUnlockFailureReason.Unavailable,
            ErrorMessage: "Windows Hello is unavailable on this platform.");
#endif
    }

    public async Task RemoveCredentialAsync(string accountKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(accountKey))
        {
            return;
        }

#if WINDOWS
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            return;
        }

        await RemoveCredentialWindowsAsync(accountKey, ct).ConfigureAwait(false);
#else
        await Task.CompletedTask.ConfigureAwait(false);
#endif
    }

#if WINDOWS
    [SupportedOSPlatform("windows10.0.19041.0")]
    private static async Task<WindowsHelloAvailability> CheckAvailabilityWindowsAsync(CancellationToken ct)
    {
        bool ngcSupported = false;
        string? ngcError = null;
        try
        {
            ngcSupported = await KeyCredentialManager.IsSupportedAsync().AsTask(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            ngcError = ex.Message;
        }

        if (ngcSupported)
        {
            return new WindowsHelloAvailability(
                IsAvailable: true,
                Tier: DeviceUnlockProtectionTier.HardwareNgcKey,
                Detail: "Windows Hello hardware NGC key is available.");
        }

        try
        {
            UserConsentVerifierAvailability consent = await UserConsentVerifier.CheckAvailabilityAsync()
                .AsTask(ct)
                .ConfigureAwait(false);

            if (consent == UserConsentVerifierAvailability.Available)
            {
                return new WindowsHelloAvailability(
                    IsAvailable: true,
                    Tier: DeviceUnlockProtectionTier.OsConsentDpapi,
                    Detail: "Windows Hello user consent with DPAPI key protection is available.");
            }

            string detail = $"Windows Hello unavailable ({consent}).";
            if (!string.IsNullOrWhiteSpace(ngcError))
            {
                detail = $"{detail} NGC probe: {ngcError}";
            }

            return new WindowsHelloAvailability(
                IsAvailable: false,
                Tier: DeviceUnlockProtectionTier.Unavailable,
                Detail: detail);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new WindowsHelloAvailability(
                IsAvailable: false,
                Tier: DeviceUnlockProtectionTier.Unavailable,
                Detail: $"Windows Hello probe failed: {ex.Message}");
        }
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static async Task<WindowsHelloEnrollResult> EnrollWindowsAsync(
        string accountKey,
        nint ownerWindowHandle,
        CancellationToken ct)
    {
        string keyName = BuildKeyName(accountKey);

        bool ngcSupported = false;
        try
        {
            ngcSupported = await KeyCredentialManager.IsSupportedAsync().AsTask(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new WindowsHelloEnrollResult(false, null, null, DeviceUnlockProtectionTier.Unavailable, DeviceUnlockFailureReason.UserCanceled, "Canceled.");
        }
        catch
        {
            ngcSupported = false;
        }

        if (ngcSupported)
        {
            return await EnrollHardwareNgcAsync(keyName, ct).ConfigureAwait(false);
        }

        return await EnrollOsConsentDpapiAsync(keyName, ownerWindowHandle, ct).ConfigureAwait(false);
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static async Task<WindowsHelloEnrollResult> EnrollHardwareNgcAsync(string keyName, CancellationToken ct)
    {
        byte[]? challenge = null;
        try
        {
            KeyCredentialRetrievalResult createResult = await KeyCredentialManager
                .RequestCreateAsync(keyName, KeyCredentialCreationOption.ReplaceExisting)
                .AsTask(ct)
                .ConfigureAwait(false);

            if (createResult.Status != KeyCredentialStatus.Success || createResult.Credential is null)
            {
                return new WindowsHelloEnrollResult(
                    Ok: false,
                    Secret: null,
                    Handle: null,
                    Tier: DeviceUnlockProtectionTier.HardwareNgcKey,
                    FailureReason: MapNgcFailure(createResult.Status, isUnlock: false),
                    ErrorMessage: $"Windows Hello key creation failed: {createResult.Status}");
            }

            challenge = RandomNumberGenerator.GetBytes(ChallengeLengthBytes);
            IBuffer challengeBuffer = CryptographicBuffer.CreateFromByteArray(challenge);

            KeyCredentialOperationResult signResult = await createResult.Credential
                .RequestSignAsync(challengeBuffer)
                .AsTask(ct)
                .ConfigureAwait(false);

            if (signResult.Status != KeyCredentialStatus.Success || signResult.Result is null)
            {
                CryptographicOperations.ZeroMemory(challenge);
                return new WindowsHelloEnrollResult(
                    Ok: false,
                    Secret: null,
                    Handle: null,
                    Tier: DeviceUnlockProtectionTier.HardwareNgcKey,
                    FailureReason: MapNgcFailure(signResult.Status, isUnlock: false),
                    ErrorMessage: $"Windows Hello challenge signature failed: {signResult.Status}");
            }

            CryptographicBuffer.CopyToByteArray(signResult.Result, out byte[] signatureBytes);
            if (signatureBytes is null || signatureBytes.Length == 0)
            {
                CryptographicOperations.ZeroMemory(challenge);
                return new WindowsHelloEnrollResult(
                    Ok: false,
                    Secret: null,
                    Handle: null,
                    Tier: DeviceUnlockProtectionTier.HardwareNgcKey,
                    FailureReason: DeviceUnlockFailureReason.Failed,
                    ErrorMessage: "Windows Hello returned an empty signature.");
            }

            byte[] secret;
            try
            {
                secret = SHA256.HashData(signatureBytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(signatureBytes);
            }

            return new WindowsHelloEnrollResult(
                Ok: true,
                Secret: secret,
                Handle: challenge,
                Tier: DeviceUnlockProtectionTier.HardwareNgcKey,
                FailureReason: DeviceUnlockFailureReason.None,
                ErrorMessage: null);
        }
        catch (OperationCanceledException)
        {
            if (challenge is not null)
            {
                CryptographicOperations.ZeroMemory(challenge);
            }

            return new WindowsHelloEnrollResult(
                Ok: false,
                Secret: null,
                Handle: null,
                Tier: DeviceUnlockProtectionTier.HardwareNgcKey,
                FailureReason: DeviceUnlockFailureReason.UserCanceled,
                ErrorMessage: "Windows Hello enrollment was canceled.");
        }
        catch (Exception ex)
        {
            if (challenge is not null)
            {
                CryptographicOperations.ZeroMemory(challenge);
            }

            return new WindowsHelloEnrollResult(
                Ok: false,
                Secret: null,
                Handle: null,
                Tier: DeviceUnlockProtectionTier.HardwareNgcKey,
                FailureReason: DeviceUnlockFailureReason.Failed,
                ErrorMessage: ex.Message);
        }
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static async Task<WindowsHelloEnrollResult> EnrollOsConsentDpapiAsync(
        string keyName,
        nint ownerWindowHandle,
        CancellationToken ct)
    {
        try
        {
            UserConsentVerifierAvailability availability = await UserConsentVerifier
                .CheckAvailabilityAsync()
                .AsTask(ct)
                .ConfigureAwait(false);

            if (availability != UserConsentVerifierAvailability.Available)
            {
                return new WindowsHelloEnrollResult(
                    Ok: false,
                    Secret: null,
                    Handle: null,
                    Tier: DeviceUnlockProtectionTier.Unavailable,
                    FailureReason: DeviceUnlockFailureReason.Unavailable,
                    ErrorMessage: $"Windows Hello is unavailable ({availability}).");
            }

            UserConsentVerificationResult consent = await RequestUserConsentAsync(
                ownerWindowHandle,
                DefaultEnrollPrompt,
                ct).ConfigureAwait(false);

            if (consent != UserConsentVerificationResult.Verified)
            {
                return new WindowsHelloEnrollResult(
                    Ok: false,
                    Secret: null,
                    Handle: null,
                    Tier: DeviceUnlockProtectionTier.OsConsentDpapi,
                    FailureReason: MapConsentFailure(consent),
                    ErrorMessage: $"Windows Hello verification failed: {consent}");
            }

            byte[] secret = RandomNumberGenerator.GetBytes(SecretLengthBytes);
            try
            {
                byte[] handle = ProtectDpapiHandle(keyName, secret);
                return new WindowsHelloEnrollResult(
                    Ok: true,
                    Secret: secret,
                    Handle: handle,
                    Tier: DeviceUnlockProtectionTier.OsConsentDpapi,
                    FailureReason: DeviceUnlockFailureReason.None,
                    ErrorMessage: null);
            }
            catch
            {
                CryptographicOperations.ZeroMemory(secret);
                throw;
            }
        }
        catch (OperationCanceledException)
        {
            return new WindowsHelloEnrollResult(
                Ok: false,
                Secret: null,
                Handle: null,
                Tier: DeviceUnlockProtectionTier.OsConsentDpapi,
                FailureReason: DeviceUnlockFailureReason.UserCanceled,
                ErrorMessage: "Windows Hello enrollment was canceled.");
        }
        catch (Exception ex)
        {
            return new WindowsHelloEnrollResult(
                Ok: false,
                Secret: null,
                Handle: null,
                Tier: DeviceUnlockProtectionTier.OsConsentDpapi,
                FailureReason: DeviceUnlockFailureReason.Failed,
                ErrorMessage: ex.Message);
        }
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static async Task<WindowsHelloUnlockResult> UnlockWindowsAsync(
        string accountKey,
        byte[] handle,
        nint ownerWindowHandle,
        CancellationToken ct)
    {
        string keyName = BuildKeyName(accountKey);

        if (IsDpapiHandle(handle))
        {
            return await UnlockOsConsentDpapiAsync(keyName, handle, ownerWindowHandle, ct).ConfigureAwait(false);
        }

        return await UnlockHardwareNgcAsync(keyName, handle, ct).ConfigureAwait(false);
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static async Task<WindowsHelloUnlockResult> UnlockHardwareNgcAsync(
        string keyName,
        byte[] challenge,
        CancellationToken ct)
    {
        try
        {
            bool ngcSupported = await KeyCredentialManager.IsSupportedAsync().AsTask(ct).ConfigureAwait(false);
            if (!ngcSupported)
            {
                return new WindowsHelloUnlockResult(
                    Ok: false,
                    Secret: null,
                    Tier: DeviceUnlockProtectionTier.Unavailable,
                    FailureReason: DeviceUnlockFailureReason.Unavailable,
                    ErrorMessage: "Windows Hello hardware NGC key is not supported on this device.");
            }

            KeyCredentialRetrievalResult openResult = await KeyCredentialManager
                .OpenAsync(keyName)
                .AsTask(ct)
                .ConfigureAwait(false);

            if (openResult.Status != KeyCredentialStatus.Success || openResult.Credential is null)
            {
                return new WindowsHelloUnlockResult(
                    Ok: false,
                    Secret: null,
                    Tier: DeviceUnlockProtectionTier.HardwareNgcKey,
                    FailureReason: MapNgcFailure(openResult.Status, isUnlock: true),
                    ErrorMessage: $"Windows Hello key could not be opened: {openResult.Status}");
            }

            IBuffer challengeBuffer = CryptographicBuffer.CreateFromByteArray(challenge);
            KeyCredentialOperationResult signResult = await openResult.Credential
                .RequestSignAsync(challengeBuffer)
                .AsTask(ct)
                .ConfigureAwait(false);

            if (signResult.Status != KeyCredentialStatus.Success || signResult.Result is null)
            {
                return new WindowsHelloUnlockResult(
                    Ok: false,
                    Secret: null,
                    Tier: DeviceUnlockProtectionTier.HardwareNgcKey,
                    FailureReason: MapNgcFailure(signResult.Status, isUnlock: true),
                    ErrorMessage: $"Windows Hello challenge verification failed: {signResult.Status}");
            }

            CryptographicBuffer.CopyToByteArray(signResult.Result, out byte[] signatureBytes);
            if (signatureBytes is null || signatureBytes.Length == 0)
            {
                return new WindowsHelloUnlockResult(
                    Ok: false,
                    Secret: null,
                    Tier: DeviceUnlockProtectionTier.HardwareNgcKey,
                    FailureReason: DeviceUnlockFailureReason.Failed,
                    ErrorMessage: "Windows Hello returned an empty signature.");
            }

            byte[] secret;
            try
            {
                secret = SHA256.HashData(signatureBytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(signatureBytes);
            }

            return new WindowsHelloUnlockResult(
                Ok: true,
                Secret: secret,
                Tier: DeviceUnlockProtectionTier.HardwareNgcKey,
                FailureReason: DeviceUnlockFailureReason.None,
                ErrorMessage: null);
        }
        catch (OperationCanceledException)
        {
            return new WindowsHelloUnlockResult(
                Ok: false,
                Secret: null,
                Tier: DeviceUnlockProtectionTier.HardwareNgcKey,
                FailureReason: DeviceUnlockFailureReason.UserCanceled,
                ErrorMessage: "Windows Hello unlock was canceled.");
        }
        catch (Exception ex)
        {
            return new WindowsHelloUnlockResult(
                Ok: false,
                Secret: null,
                Tier: DeviceUnlockProtectionTier.HardwareNgcKey,
                FailureReason: DeviceUnlockFailureReason.Failed,
                ErrorMessage: ex.Message);
        }
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static async Task<WindowsHelloUnlockResult> UnlockOsConsentDpapiAsync(
        string keyName,
        byte[] handle,
        nint ownerWindowHandle,
        CancellationToken ct)
    {
        try
        {
            UserConsentVerifierAvailability availability = await UserConsentVerifier
                .CheckAvailabilityAsync()
                .AsTask(ct)
                .ConfigureAwait(false);

            if (availability != UserConsentVerifierAvailability.Available)
            {
                return new WindowsHelloUnlockResult(
                    Ok: false,
                    Secret: null,
                    Tier: DeviceUnlockProtectionTier.Unavailable,
                    FailureReason: DeviceUnlockFailureReason.Unavailable,
                    ErrorMessage: $"Windows Hello is unavailable ({availability}).");
            }

            UserConsentVerificationResult consent = await RequestUserConsentAsync(
                ownerWindowHandle,
                DefaultUnlockPrompt,
                ct).ConfigureAwait(false);

            if (consent != UserConsentVerificationResult.Verified)
            {
                return new WindowsHelloUnlockResult(
                    Ok: false,
                    Secret: null,
                    Tier: DeviceUnlockProtectionTier.OsConsentDpapi,
                    FailureReason: MapConsentFailure(consent),
                    ErrorMessage: $"Windows Hello verification failed: {consent}");
            }

            if (!TryUnprotectDpapiHandle(keyName, handle, out byte[]? secret) || secret is null || secret.Length == 0)
            {
                return new WindowsHelloUnlockResult(
                    Ok: false,
                    Secret: null,
                    Tier: DeviceUnlockProtectionTier.OsConsentDpapi,
                    FailureReason: DeviceUnlockFailureReason.KeyInvalidated,
                    ErrorMessage: "Protected unlock material could not be unwrapped.");
            }

            return new WindowsHelloUnlockResult(
                Ok: true,
                Secret: secret,
                Tier: DeviceUnlockProtectionTier.OsConsentDpapi,
                FailureReason: DeviceUnlockFailureReason.None,
                ErrorMessage: null);
        }
        catch (OperationCanceledException)
        {
            return new WindowsHelloUnlockResult(
                Ok: false,
                Secret: null,
                Tier: DeviceUnlockProtectionTier.OsConsentDpapi,
                FailureReason: DeviceUnlockFailureReason.UserCanceled,
                ErrorMessage: "Windows Hello unlock was canceled.");
        }
        catch (Exception ex)
        {
            return new WindowsHelloUnlockResult(
                Ok: false,
                Secret: null,
                Tier: DeviceUnlockProtectionTier.OsConsentDpapi,
                FailureReason: DeviceUnlockFailureReason.Failed,
                ErrorMessage: ex.Message);
        }
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static async Task RemoveCredentialWindowsAsync(string accountKey, CancellationToken ct)
    {
        try
        {
            bool ngcSupported = await KeyCredentialManager.IsSupportedAsync().AsTask(ct).ConfigureAwait(false);
            if (!ngcSupported)
            {
                return;
            }

            string keyName = BuildKeyName(accountKey);
            await KeyCredentialManager.DeleteAsync(keyName).AsTask(ct).ConfigureAwait(false);
        }
        catch
        {
            // Best-effort removal.
        }
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static async Task<UserConsentVerificationResult> RequestUserConsentAsync(
        nint ownerWindowHandle,
        string message,
        CancellationToken ct)
    {
        if (ownerWindowHandle != 0)
        {
            try
            {
                var operation = UserConsentVerifierInterop.RequestVerificationForWindowAsync(ownerWindowHandle, message);
                return await operation.AsTask(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Fall back to unowned prompt if interop binding is unavailable in the host process.
            }
        }

        return await UserConsentVerifier.RequestVerificationAsync(message).AsTask(ct).ConfigureAwait(false);
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static DeviceUnlockFailureReason MapNgcFailure(KeyCredentialStatus status, bool isUnlock)
    {
        return status switch
        {
            KeyCredentialStatus.UserCanceled or KeyCredentialStatus.UserPrefersPassword => DeviceUnlockFailureReason.UserCanceled,
            KeyCredentialStatus.NotFound => isUnlock ? DeviceUnlockFailureReason.KeyInvalidated : DeviceUnlockFailureReason.Unavailable,
            KeyCredentialStatus.SecurityDeviceLocked => DeviceUnlockFailureReason.Failed,
            _ => DeviceUnlockFailureReason.Failed
        };
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static DeviceUnlockFailureReason MapConsentFailure(UserConsentVerificationResult result)
    {
        return result switch
        {
            UserConsentVerificationResult.Canceled => DeviceUnlockFailureReason.UserCanceled,
            UserConsentVerificationResult.DeviceNotPresent or
            UserConsentVerificationResult.NotConfiguredForUser or
            UserConsentVerificationResult.DisabledByPolicy => DeviceUnlockFailureReason.Unavailable,
            _ => DeviceUnlockFailureReason.Failed
        };
    }

    [SupportedOSPlatform("windows")]
    internal static byte[] ProtectDpapiHandle(string keyName, byte[] plaintextSecret)
    {
        byte[] entropy = DeriveDpapiEntropy(keyName);
        try
        {
            byte[] protectedBlob = Win32Dpapi.Protect(plaintextSecret, entropy);
            byte[] handle = new byte[DpapiHandlePrefix.Length + protectedBlob.Length];
            System.Buffer.BlockCopy(DpapiHandlePrefix, 0, handle, 0, DpapiHandlePrefix.Length);
            System.Buffer.BlockCopy(protectedBlob, 0, handle, DpapiHandlePrefix.Length, protectedBlob.Length);
            return handle;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(entropy);
        }
    }

    [SupportedOSPlatform("windows")]
    internal static bool TryUnprotectDpapiHandle(string keyName, byte[] handle, out byte[]? plaintextSecret)
    {
        plaintextSecret = null;
        if (!IsDpapiHandle(handle))
        {
            return false;
        }

        byte[] ciphertext = new byte[handle.Length - DpapiHandlePrefix.Length];
        System.Buffer.BlockCopy(handle, DpapiHandlePrefix.Length, ciphertext, 0, ciphertext.Length);

        byte[] entropy = DeriveDpapiEntropy(keyName);
        try
        {
            return Win32Dpapi.TryUnprotect(ciphertext, entropy, out plaintextSecret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(entropy);
        }
    }

    private static byte[] DeriveDpapiEntropy(string keyName)
    {
        return SHA256.HashData(Encoding.UTF8.GetBytes("KagiMio-DPAPI-Entropy:" + keyName));
    }

    [SupportedOSPlatform("windows")]
    private static class Win32Dpapi
    {
        private const uint CryptProtectUiForbidden = 0x1;

        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public uint cbData;
            public nint pbData;
        }

        public static byte[] Protect(byte[] plaintext, byte[] entropy)
        {
            DataBlob dataIn = default;
            DataBlob entropyBlob = default;
            DataBlob dataOut = default;

            try
            {
                dataIn = AllocateBlob(plaintext);
                entropyBlob = AllocateBlob(entropy);

                bool ok = CryptProtectData(
                    ref dataIn,
                    szDataDescr: null,
                    ref entropyBlob,
                    pvReserved: 0,
                    pPromptStruct: 0,
                    dwFlags: CryptProtectUiForbidden,
                    out dataOut);

                if (!ok || dataOut.pbData == 0 || dataOut.cbData == 0)
                {
                    int err = Marshal.GetLastWin32Error();
                    throw new CryptographicException($"CryptProtectData failed with Win32 error {err}.");
                }

                byte[] output = new byte[checked((int)dataOut.cbData)];
                Marshal.Copy(dataOut.pbData, output, 0, output.Length);
                return output;
            }
            finally
            {
                ZeroAndFreeHGlobal(ref dataIn);
                ZeroAndFreeHGlobal(ref entropyBlob);
                ZeroAndLocalFree(ref dataOut);
            }
        }

        public static bool TryUnprotect(byte[] ciphertext, byte[] entropy, out byte[]? plaintext)
        {
            plaintext = null;
            DataBlob dataIn = default;
            DataBlob entropyBlob = default;
            DataBlob dataOut = default;

            try
            {
                dataIn = AllocateBlob(ciphertext);
                entropyBlob = AllocateBlob(entropy);

                bool ok = CryptUnprotectData(
                    ref dataIn,
                    ppszDataDescr: 0,
                    ref entropyBlob,
                    pvReserved: 0,
                    pPromptStruct: 0,
                    dwFlags: CryptProtectUiForbidden,
                    out dataOut);

                if (!ok || dataOut.pbData == 0 || dataOut.cbData == 0)
                {
                    return false;
                }

                byte[] output = new byte[checked((int)dataOut.cbData)];
                Marshal.Copy(dataOut.pbData, output, 0, output.Length);
                plaintext = output;
                return true;
            }
            finally
            {
                ZeroAndFreeHGlobal(ref dataIn);
                ZeroAndFreeHGlobal(ref entropyBlob);
                ZeroAndLocalFree(ref dataOut);
            }
        }

        private static DataBlob AllocateBlob(byte[] bytes)
        {
            if (bytes.Length == 0)
            {
                return default;
            }

            nint ptr = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
            return new DataBlob
            {
                cbData = (uint)bytes.Length,
                pbData = ptr
            };
        }

        private static void ZeroAndFreeHGlobal(ref DataBlob blob)
        {
            if (blob.pbData == 0)
            {
                return;
            }

            if (blob.cbData > 0)
            {
                byte[] zeros = new byte[checked((int)blob.cbData)];
                Marshal.Copy(zeros, 0, blob.pbData, zeros.Length);
            }

            Marshal.FreeHGlobal(blob.pbData);
            blob = default;
        }

        private static void ZeroAndLocalFree(ref DataBlob blob)
        {
            if (blob.pbData == 0)
            {
                return;
            }

            if (blob.cbData > 0)
            {
                byte[] zeros = new byte[checked((int)blob.cbData)];
                Marshal.Copy(zeros, 0, blob.pbData, zeros.Length);
            }

            _ = LocalFree(blob.pbData);
            blob = default;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptProtectData(
            ref DataBlob pDataIn,
            string? szDataDescr,
            ref DataBlob pOptionalEntropy,
            nint pvReserved,
            nint pPromptStruct,
            uint dwFlags,
            out DataBlob pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptUnprotectData(
            ref DataBlob pDataIn,
            nint ppszDataDescr,
            ref DataBlob pOptionalEntropy,
            nint pvReserved,
            nint pPromptStruct,
            uint dwFlags,
            out DataBlob pDataOut);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern nint LocalFree(nint hMem);
    }
#endif
}
