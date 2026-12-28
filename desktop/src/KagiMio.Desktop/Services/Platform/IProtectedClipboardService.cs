namespace KagiMio.Desktop.Services.Platform;

public interface IProtectedClipboardService : IDisposable
{
    int ActiveClearRemainingSeconds { get; }

    event EventHandler<int>? ClearCountdownChanged;

    bool CopyText(string text, bool isSensitive, bool excludeFromHistory, int autoClearSeconds);

    bool CopySecret(ReadOnlySpan<char> secret, bool excludeFromHistory, int autoClearSeconds);

    bool ClearNowIfOwned();
}
