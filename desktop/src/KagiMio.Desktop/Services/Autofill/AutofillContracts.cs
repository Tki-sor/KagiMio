using System.Security.Cryptography;
using KagiMio.Desktop.Models;

namespace KagiMio.Desktop.Services.Autofill;

/// <summary>
/// Execution tier selected for a detected desktop login target.
/// </summary>
public enum AutofillExecutionMode
{
    /// <summary>
    /// Verified standard Win32/UIA target eligible for pre-write re-verified direct field filling.
    /// </summary>
    DirectFill,

    /// <summary>
    /// L4 Protected Copy Assist mode (forced for unverified third-party apps such as QQ/WeChat/Steam
    /// or rules configured with <see cref="AutofillStrategy.ProtectedCopy"/>).
    /// </summary>
    ProtectedCopyAssist,

    /// <summary>
    /// Rule explicitly disabled automatic popup presentation.
    /// </summary>
    ManualOnly
}

/// <summary>
/// Kind of login input currently focused in the foreground target window.
/// </summary>
public enum AutofillFieldKind
{
    Account,
    Password
}

/// <summary>
/// Strictly in-memory physical-pixel rectangle used for popup anchoring and monitor layout.
/// Overrides <see cref="ToString"/> to prevent coordinates from ever leaking into logs or diagnostics.
/// </summary>
public readonly record struct ScreenRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;

    public int Bottom => Top + Height;

    public bool IsValid =>
        Width > 0 &&
        Height > 0 &&
        Width <= 10000 &&
        Height <= 10000 &&
        Left >= -32768 &&
        Left <= 32768 &&
        Top >= -32768 &&
        Top <= 32768;

    public static ScreenRect FromLtrb(int left, int top, int right, int bottom)
    {
        long width = (long)right - left;
        long height = (long)bottom - top;
        if (width <= 0 || height <= 0 || width > 10000 || height > 10000)
        {
            return default;
        }

        return new ScreenRect(left, top, (int)width, (int)height);
    }

    public bool IsInside(ScreenRect container, int tolerance)
    {
        return IsValid &&
               container.IsValid &&
               (long)Left >= (long)container.Left - tolerance &&
               (long)Top >= (long)container.Top - tolerance &&
               (long)Right <= (long)container.Right + tolerance &&
               (long)Bottom <= (long)container.Bottom + tolerance;
    }

    public override string ToString() => "[redacted-rect]";
}

/// <summary>
/// Strictly non-secret metadata describing an active verified desktop login target.
/// Window titles, control names, and credential secrets are never stored on this object.
/// </summary>
public sealed record AutofillTargetContext(
    int ProcessId,
    string ProcessName,
    nint RootHwnd,
    nint FocusHwnd,
    string AppRuleId,
    string AppDisplayName,
    AutofillFieldKind FieldKind,
    AutofillExecutionMode ExecutionMode,
    ScreenRect AnchorRect,
    bool IsDarkHint,
    DateTimeOffset DetectedAtUtc,
    string ControlRuntimeSignature)
{
    public override string ToString()
        => $"AutofillTargetContext(Mode={ExecutionMode}, Field={FieldKind}, Rect={AnchorRect})";
}

/// <summary>
/// Event payload raised when a verified login input is stably focused and matched candidates exist.
/// Candidates are strictly redacted (display metadata only; never passwords or TOTP secrets).
/// </summary>
public sealed class AutofillTargetEventArgs : EventArgs
{
    public AutofillTargetEventArgs(
        AutofillTargetContext target,
        IReadOnlyList<AutofillCandidateModel> candidates)
    {
        Target = target ?? throw new ArgumentNullException(nameof(target));
        Candidates = candidates ?? throw new ArgumentNullException(nameof(candidates));
    }

    public AutofillTargetContext Target { get; }

    public IReadOnlyList<AutofillCandidateModel> Candidates { get; }
}

/// <summary>
/// Result of attempting a direct autofill write operation.
/// </summary>
public sealed record AutofillFillResult(
    bool Ok,
    AutofillExecutionMode Mode,
    string? FailureCode,
    string? FailureMessage)
{
    public static AutofillFillResult Success(AutofillExecutionMode mode)
        => new(true, mode, null, null);

    public static AutofillFillResult Failure(AutofillExecutionMode mode, string failureCode, string failureMessage)
        => new(false, mode, failureCode, failureMessage);
}

/// <summary>
/// Background desktop autofill engine that monitors foreground windows for verified login fields
/// and performs safe pre-write re-verified direct fills where permitted.
/// </summary>
public interface IDesktopAutofillService : IDisposable
{
    bool IsRunning { get; }

    void Start(
        Func<bool> isVaultUnlocked,
        Func<IReadOnlyList<DesktopAppRuleModel>> getAppRules,
        Func<string, string, IReadOnlyList<VaultItemModel>> matchCandidates);

    void Stop();

    void SuppressCurrentTargetUntilFocusChanges();

    event EventHandler<AutofillTargetEventArgs>? TargetActivated;

    event EventHandler? TargetDeactivated;

    Task<AutofillFillResult> ExecuteDirectFillAsync(
        AutofillTargetContext target,
        char[]? username,
        char[]? password,
        CancellationToken ct = default);
}

/// <summary>
/// Cross-platform no-op implementation used on non-Windows operating systems.
/// </summary>
public sealed class NullDesktopAutofillService : IDesktopAutofillService
{
    public bool IsRunning => false;

    public event EventHandler<AutofillTargetEventArgs>? TargetActivated
    {
        add { }
        remove { }
    }

    public event EventHandler? TargetDeactivated
    {
        add { }
        remove { }
    }

    public void Start(
        Func<bool> isVaultUnlocked,
        Func<IReadOnlyList<DesktopAppRuleModel>> getAppRules,
        Func<string, string, IReadOnlyList<VaultItemModel>> matchCandidates)
    {
    }

    public void Stop()
    {
    }

    public void SuppressCurrentTargetUntilFocusChanges()
    {
    }

    public Task<AutofillFillResult> ExecuteDirectFillAsync(
        AutofillTargetContext target,
        char[]? username,
        char[]? password,
        CancellationToken ct = default)
    {
        try
        {
            return Task.FromResult(AutofillFillResult.Failure(
                AutofillExecutionMode.ManualOnly,
                "unsupported_platform",
                "Desktop autofill direct write is only supported on Windows."));
        }
        finally
        {
            ZeroizeChars(username);
            ZeroizeChars(password);
        }
    }

    public void Dispose()
    {
    }

    internal static void ZeroizeChars(char[]? buffer)
    {
        if (buffer is null || buffer.Length == 0)
        {
            return;
        }

        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(buffer.AsSpan()));
        Array.Clear(buffer, 0, buffer.Length);
    }
}
