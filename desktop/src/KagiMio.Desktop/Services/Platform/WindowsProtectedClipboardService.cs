using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace KagiMio.Desktop.Services.Platform;

internal interface IClipboardBackend
{
    bool WriteUnicodeText(ReadOnlySpan<char> text, bool applyHistoryExclusions, out uint sequenceNumber);

    uint GetSequenceNumber();

    bool ClearClipboard();
}

public sealed class WindowsProtectedClipboardService : IProtectedClipboardService
{
    public const string ExcludeMonitorFormatName = "ExcludeClipboardContentFromMonitorProcessing";
    public const string CanIncludeInHistoryFormatName = "CanIncludeInClipboardHistory";
    public const string CanUploadToCloudFormatName = "CanUploadClipboardContentToCloud";

    private readonly IClipboardBackend _backend;
    private readonly object _sync = new();
    private readonly int _tickIntervalMs;

    private CancellationTokenSource? _clearCts;
    private uint _ownedSequenceNumber;
    private bool _hasOwnedEntry;
    private int _activeClearRemainingSeconds;
    private bool _disposed;

    public WindowsProtectedClipboardService()
        : this(CreatePlatformBackend(), tickIntervalMs: 1000)
    {
    }

    internal WindowsProtectedClipboardService(IClipboardBackend backend, int tickIntervalMs = 1000)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _tickIntervalMs = Math.Max(10, tickIntervalMs);
    }

    public int ActiveClearRemainingSeconds
    {
        get
        {
            lock (_sync)
            {
                return _activeClearRemainingSeconds;
            }
        }
    }

    public event EventHandler<int>? ClearCountdownChanged;

    public bool CopyText(string text, bool isSensitive, bool excludeFromHistory, int autoClearSeconds)
    {
        if (text is null)
        {
            return false;
        }

        return CopySpanInternal(
            text.AsSpan(),
            applyHistoryExclusions: isSensitive && excludeFromHistory,
            autoClearSeconds: autoClearSeconds);
    }

    public bool CopySecret(ReadOnlySpan<char> secret, bool excludeFromHistory, int autoClearSeconds)
    {
        return CopySpanInternal(
            secret,
            applyHistoryExclusions: excludeFromHistory,
            autoClearSeconds: autoClearSeconds);
    }

    public bool ClearNowIfOwned()
    {
        bool shouldAttemptClear = false;
        uint expectedSequence = 0;
        bool countdownChanged = false;

        lock (_sync)
        {
            CancelPendingTimerLocked();
            if (_activeClearRemainingSeconds != 0)
            {
                _activeClearRemainingSeconds = 0;
                countdownChanged = true;
            }

            if (_hasOwnedEntry)
            {
                expectedSequence = _ownedSequenceNumber;
                shouldAttemptClear = true;
                _hasOwnedEntry = false;
            }
        }

        if (countdownChanged)
        {
            RaiseCountdownChanged(0);
        }

        if (!shouldAttemptClear)
        {
            return false;
        }

        uint currentSequence = _backend.GetSequenceNumber();
        if (currentSequence != expectedSequence)
        {
            // User or another application replaced the clipboard content; do not overwrite it.
            return false;
        }

        return _backend.ClearClipboard();
    }

    public void Dispose()
    {
        bool wasDisposed;
        lock (_sync)
        {
            wasDisposed = _disposed;
            _disposed = true;
        }

        if (!wasDisposed)
        {
            ClearNowIfOwned();
        }
    }

    internal static (uint ExcludeMonitor, uint CanIncludeInHistory, uint CanUploadToCloud) ProbeHistoryExclusionFormatIds()
    {
        if (!OperatingSystem.IsWindows())
        {
            return (0, 0, 0);
        }

        return (
            Win32ClipboardBackend.RegisterFormat(ExcludeMonitorFormatName),
            Win32ClipboardBackend.RegisterFormat(CanIncludeInHistoryFormatName),
            Win32ClipboardBackend.RegisterFormat(CanUploadToCloudFormatName));
    }

    private bool CopySpanInternal(ReadOnlySpan<char> content, bool applyHistoryExclusions, int autoClearSeconds)
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return false;
            }
        }

        if (!_backend.WriteUnicodeText(content, applyHistoryExclusions, out uint sequenceNumber))
        {
            return false;
        }

        int notifySeconds = 0;
        bool shouldNotify = false;
        CancellationTokenSource? timerCts = null;

        lock (_sync)
        {
            if (_disposed)
            {
                return false;
            }

            CancelPendingTimerLocked();
            _ownedSequenceNumber = sequenceNumber;
            _hasOwnedEntry = true;

            if (autoClearSeconds > 0)
            {
                _activeClearRemainingSeconds = autoClearSeconds;
                notifySeconds = autoClearSeconds;
                shouldNotify = true;
                timerCts = new CancellationTokenSource();
                _clearCts = timerCts;
            }
            else if (_activeClearRemainingSeconds != 0)
            {
                _activeClearRemainingSeconds = 0;
                notifySeconds = 0;
                shouldNotify = true;
            }
        }

        if (shouldNotify)
        {
            RaiseCountdownChanged(notifySeconds);
        }

        if (timerCts is not null)
        {
            _ = RunAutoClearCountdownAsync(sequenceNumber, autoClearSeconds, timerCts);
        }

        return true;
    }

    private async Task RunAutoClearCountdownAsync(
        uint expectedSequence,
        int totalSeconds,
        CancellationTokenSource cts)
    {
        CancellationToken token = cts.Token;
        try
        {
            for (int remaining = totalSeconds - 1; remaining >= 0; remaining--)
            {
                await Task.Delay(_tickIntervalMs, token).ConfigureAwait(false);

                // Stop early if another process already changed the clipboard.
                if (_backend.GetSequenceNumber() != expectedSequence)
                {
                    bool notifyZero = false;
                    lock (_sync)
                    {
                        if (ReferenceEquals(_clearCts, cts))
                        {
                            _hasOwnedEntry = false;
                            if (_activeClearRemainingSeconds != 0)
                            {
                                _activeClearRemainingSeconds = 0;
                                notifyZero = true;
                            }
                        }
                    }

                    if (notifyZero)
                    {
                        RaiseCountdownChanged(0);
                    }

                    return;
                }

                if (remaining > 0)
                {
                    bool updated = false;
                    lock (_sync)
                    {
                        if (ReferenceEquals(_clearCts, cts) && !_disposed)
                        {
                            _activeClearRemainingSeconds = remaining;
                            updated = true;
                        }
                    }

                    if (updated)
                    {
                        RaiseCountdownChanged(remaining);
                    }
                }
                else
                {
                    bool shouldClear = false;
                    lock (_sync)
                    {
                        if (ReferenceEquals(_clearCts, cts) && !_disposed && _hasOwnedEntry && _ownedSequenceNumber == expectedSequence)
                        {
                            _activeClearRemainingSeconds = 0;
                            _hasOwnedEntry = false;
                            shouldClear = true;
                        }
                    }

                    if (shouldClear)
                    {
                        if (_backend.GetSequenceNumber() == expectedSequence)
                        {
                            _backend.ClearClipboard();
                        }

                        RaiseCountdownChanged(0);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when a new copy supersedes or ClearNowIfOwned is called.
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_clearCts, cts))
                {
                    _clearCts = null;
                }
            }

            cts.Dispose();
        }
    }

    private void CancelPendingTimerLocked()
    {
        if (_clearCts is not null)
        {
            try
            {
                _clearCts.Cancel();
            }
            catch
            {
                // Ignore cancellation race.
            }

            _clearCts = null;
        }
    }

    private void RaiseCountdownChanged(int remainingSeconds)
    {
        try
        {
            ClearCountdownChanged?.Invoke(this, remainingSeconds);
        }
        catch
        {
            // Never allow listener errors to disrupt clipboard cleanup.
        }
    }

    private static IClipboardBackend CreatePlatformBackend()
    {
        return OperatingSystem.IsWindows()
            ? new Win32ClipboardBackend()
            : new FallbackNoOpClipboardBackend();
    }

    private sealed class FallbackNoOpClipboardBackend : IClipboardBackend
    {
        private uint _sequence;

        public bool WriteUnicodeText(ReadOnlySpan<char> text, bool applyHistoryExclusions, out uint sequenceNumber)
        {
            sequenceNumber = ++_sequence;
            return false;
        }

        public uint GetSequenceNumber() => _sequence;

        public bool ClearClipboard() => false;
    }

    private sealed class Win32ClipboardBackend : IClipboardBackend
    {
        private const uint CfUnicodeText = 13;
        private const uint GmemMoveable = 0x0002;
        private const uint GmemZeroInit = 0x0040;
        private const int MaxOpenAttempts = 12;
        private const int RetryDelayMs = 12;

        private readonly uint _excludeMonitorFormat;
        private readonly uint _canIncludeInHistoryFormat;
        private readonly uint _canUploadToCloudFormat;

        public Win32ClipboardBackend()
        {
            _excludeMonitorFormat = RegisterFormat(ExcludeMonitorFormatName);
            _canIncludeInHistoryFormat = RegisterFormat(CanIncludeInHistoryFormatName);
            _canUploadToCloudFormat = RegisterFormat(CanUploadToCloudFormatName);
        }

        public static uint RegisterFormat(string formatName)
        {
            return RegisterClipboardFormatW(formatName);
        }

        public uint GetSequenceNumber()
        {
            return GetClipboardSequenceNumber();
        }

        public bool WriteUnicodeText(ReadOnlySpan<char> text, bool applyHistoryExclusions, out uint sequenceNumber)
        {
            sequenceNumber = 0;

            if (!TryOpenClipboardWithRetry())
            {
                return false;
            }

            try
            {
                if (!EmptyClipboard())
                {
                    return false;
                }

                if (!SetUnicodeTextData(text))
                {
                    return false;
                }

                if (applyHistoryExclusions)
                {
                    SetDwordZeroFormat(_excludeMonitorFormat);
                    SetDwordZeroFormat(_canIncludeInHistoryFormat);
                    SetDwordZeroFormat(_canUploadToCloudFormat);
                }
            }
            finally
            {
                CloseClipboard();
            }

            sequenceNumber = GetClipboardSequenceNumber();
            return true;
        }

        public bool ClearClipboard()
        {
            if (!TryOpenClipboardWithRetry())
            {
                return false;
            }

            try
            {
                return EmptyClipboard();
            }
            finally
            {
                CloseClipboard();
            }
        }

        private static bool TryOpenClipboardWithRetry()
        {
            for (int attempt = 0; attempt < MaxOpenAttempts; attempt++)
            {
                if (OpenClipboard(0))
                {
                    return true;
                }

                Thread.Sleep(RetryDelayMs);
            }

            return false;
        }

        private static bool SetUnicodeTextData(ReadOnlySpan<char> text)
        {
            int charBytesLen = checked(text.Length * sizeof(char));
            int totalBytes = checked(charBytesLen + sizeof(char)); // UTF-16 NUL terminator

            nint hGlobal = GlobalAlloc(GmemMoveable | GmemZeroInit, (nuint)totalBytes);
            if (hGlobal == 0)
            {
                return false;
            }

            byte[]? tempBytes = charBytesLen > 0 ? new byte[charBytesLen] : null;
            bool transferredToClipboard = false;
            try
            {
                nint ptr = GlobalLock(hGlobal);
                if (ptr == 0)
                {
                    return false;
                }

                try
                {
                    if (tempBytes is not null)
                    {
                        MemoryMarshal.AsBytes(text).CopyTo(tempBytes);
                        Marshal.Copy(tempBytes, 0, ptr, charBytesLen);
                    }

                    // Ensure explicit UTF-16 null terminator.
                    Marshal.WriteInt16(ptr, charBytesLen, 0);
                }
                finally
                {
                    GlobalUnlock(hGlobal);
                }

                nint result = SetClipboardData(CfUnicodeText, hGlobal);
                transferredToClipboard = result != 0;
                return transferredToClipboard;
            }
            finally
            {
                if (tempBytes is not null)
                {
                    CryptographicOperations.ZeroMemory(tempBytes);
                }

                if (!transferredToClipboard)
                {
                    ZeroAndFreeGlobal(hGlobal, totalBytes);
                }
            }
        }

        private static void SetDwordZeroFormat(uint formatId)
        {
            if (formatId == 0)
            {
                return;
            }

            nint hGlobal = GlobalAlloc(GmemMoveable | GmemZeroInit, (nuint)sizeof(uint));
            if (hGlobal == 0)
            {
                return;
            }

            bool transferred = false;
            try
            {
                nint ptr = GlobalLock(hGlobal);
                if (ptr == 0)
                {
                    return;
                }

                try
                {
                    Marshal.WriteInt32(ptr, 0);
                }
                finally
                {
                    GlobalUnlock(hGlobal);
                }

                transferred = SetClipboardData(formatId, hGlobal) != 0;
            }
            finally
            {
                if (!transferred)
                {
                    GlobalFree(hGlobal);
                }
            }
        }

        private static void ZeroAndFreeGlobal(nint hGlobal, int sizeBytes)
        {
            nint ptr = GlobalLock(hGlobal);
            if (ptr != 0)
            {
                try
                {
                    byte[] zeros = new byte[sizeBytes];
                    Marshal.Copy(zeros, 0, ptr, zeros.Length);
                }
                finally
                {
                    GlobalUnlock(hGlobal);
                }
            }

            GlobalFree(hGlobal);
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool OpenClipboard(nint hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern nint SetClipboardData(uint uFormat, nint hMem);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern uint RegisterClipboardFormatW(string lpszFormat);

        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern nint GlobalAlloc(uint uFlags, nuint dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern nint GlobalLock(nint hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalUnlock(nint hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern nint GlobalFree(nint hMem);
    }
}
