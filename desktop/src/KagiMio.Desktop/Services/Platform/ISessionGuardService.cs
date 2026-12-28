namespace KagiMio.Desktop.Services.Platform;

public enum SessionLockEventKind
{
    SessionLock,
    ConsoleDisconnect,
    PowerSuspend
}

public sealed class SessionLockDetectedEventArgs : EventArgs
{
    public SessionLockDetectedEventArgs(SessionLockEventKind kind)
    {
        Kind = kind;
    }

    public SessionLockEventKind Kind { get; }
}

public interface ISessionGuardService : IDisposable
{
    bool IsRunning { get; }

    string? RegisteredHotkey { get; }

    event EventHandler<SessionLockDetectedEventArgs>? SystemLockOrSleepDetected;

    event EventHandler? GlobalLockHotkeyPressed;

    event EventHandler? PopupEscapePressed;

    void Start(string? initialHotkey = null);

    bool UpdateHotkey(string? shortcut);

    bool SetPopupEscapeCapture(bool enabled);

    void Stop();
}
