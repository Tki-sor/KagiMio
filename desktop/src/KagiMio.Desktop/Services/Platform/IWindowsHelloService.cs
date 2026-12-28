namespace KagiMio.Desktop.Services.Platform;

public enum DeviceUnlockProtectionTier
{
    Unavailable,
    HardwareNgcKey,
    OsConsentDpapi
}

public enum DeviceUnlockFailureReason
{
    None,
    Unavailable,
    UserCanceled,
    KeyInvalidated,
    Failed
}

public sealed record WindowsHelloAvailability(
    bool IsAvailable,
    DeviceUnlockProtectionTier Tier,
    string Detail);

public sealed record WindowsHelloEnrollResult(
    bool Ok,
    byte[]? Secret,
    byte[]? Handle,
    DeviceUnlockProtectionTier Tier,
    DeviceUnlockFailureReason FailureReason,
    string? ErrorMessage);

public sealed record WindowsHelloUnlockResult(
    bool Ok,
    byte[]? Secret,
    DeviceUnlockProtectionTier Tier,
    DeviceUnlockFailureReason FailureReason,
    string? ErrorMessage);

public interface IWindowsHelloService
{
    Task<WindowsHelloAvailability> CheckAvailabilityAsync(CancellationToken ct = default);

    Task<WindowsHelloEnrollResult> EnrollAsync(
        string accountKey,
        nint ownerWindowHandle = 0,
        CancellationToken ct = default);

    Task<WindowsHelloUnlockResult> UnlockAsync(
        string accountKey,
        byte[] handle,
        nint ownerWindowHandle = 0,
        CancellationToken ct = default);

    Task RemoveCredentialAsync(string accountKey, CancellationToken ct = default);
}
