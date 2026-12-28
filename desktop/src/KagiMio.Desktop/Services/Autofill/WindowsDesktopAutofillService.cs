using KagiMio.Desktop.Models;

namespace KagiMio.Desktop.Services.Autofill;

/// <summary>
/// Production Windows Desktop Autofill Engine running on a dedicated STA background worker thread.
/// Monitors foreground windows for verified login fields, respects vault lock state, never logs
/// titles/coordinates/secrets, and routes writes through <see cref="WindowsDirectFieldWriter"/>.
/// </summary>
public sealed class WindowsDesktopAutofillService : IDesktopAutofillService
{
    private const int IdlePollIntervalMs = 100;
    private const int ConfirmPollIntervalMs = 16;
    private const long NonMatchRecheckMs = 250;
    private const int RequiredConsecutiveHits = 2;

    private readonly object _lifecycleLock = new();
    private readonly object _suppressionLock = new();
    private readonly WindowsLoginTargetDetector _detector;
    private readonly WindowsDirectFieldWriter _writer;
    private readonly Func<IReadOnlyList<DesktopAppRuleModel>, AutofillTargetContext?>? _customDetector;

    private Thread? _workerThread;
    private CancellationTokenSource? _workerCts;
    private ManualResetEventSlim? _stopSignal;

    private Func<bool>? _isVaultUnlocked;
    private Func<IReadOnlyList<DesktopAppRuleModel>>? _getAppRules;
    private Func<string, string, IReadOnlyList<VaultItemModel>>? _matchCandidates;

    private TargetStabilityKey? _latestActiveKey;
    private TargetStabilityKey? _latestPendingKey;
    private TargetStabilityKey? _suppressedKey;
    private bool _suppressCurrentRequested;

    private volatile bool _isRunning;
    private bool _disposed;

    public WindowsDesktopAutofillService(
        MatchingRuleEngine? ruleEngine = null,
        WindowsLoginTargetDetector? detector = null,
        WindowsDirectFieldWriter? writer = null)
        : this(ruleEngine, detector, writer, customDetector: null)
    {
    }

    internal WindowsDesktopAutofillService(
        MatchingRuleEngine? ruleEngine,
        WindowsLoginTargetDetector? detector,
        WindowsDirectFieldWriter? writer,
        Func<IReadOnlyList<DesktopAppRuleModel>, AutofillTargetContext?>? customDetector)
    {
        _detector = detector ?? new WindowsLoginTargetDetector(ruleEngine);
        _writer = writer ?? new WindowsDirectFieldWriter();
        _customDetector = customDetector;
    }

    public bool IsRunning => _isRunning;

    public event EventHandler<AutofillTargetEventArgs>? TargetActivated;

    public event EventHandler? TargetDeactivated;

    public void Start(
        Func<bool> isVaultUnlocked,
        Func<IReadOnlyList<DesktopAppRuleModel>> getAppRules,
        Func<string, string, IReadOnlyList<VaultItemModel>> matchCandidates)
    {
        ArgumentNullException.ThrowIfNull(isVaultUnlocked);
        ArgumentNullException.ThrowIfNull(getAppRules);
        ArgumentNullException.ThrowIfNull(matchCandidates);

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_isRunning)
            {
                return;
            }

            _isVaultUnlocked = isVaultUnlocked;
            _getAppRules = getAppRules;
            _matchCandidates = matchCandidates;

            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            _workerCts?.Dispose();
            _stopSignal?.Dispose();

            _workerCts = new CancellationTokenSource();
            _stopSignal = new ManualResetEventSlim(false);
            CancellationToken token = _workerCts.Token;
            ManualResetEventSlim stopSignal = _stopSignal;

            ResetSuppressionState();

            _isRunning = true;
            _workerThread = new Thread(() => WorkerLoop(token, stopSignal))
            {
                IsBackground = true,
                Name = "KagiMio-DesktopAutofillWorker"
            };
            _workerThread.SetApartmentState(ApartmentState.STA);
            _workerThread.Start();
        }
    }

    public void Stop()
    {
        Thread? threadToJoin;
        CancellationTokenSource? ctsToCancel;
        ManualResetEventSlim? signalToSet;
        bool wasRunning;

        lock (_lifecycleLock)
        {
            wasRunning = _isRunning;
            _isRunning = false;
            threadToJoin = _workerThread;
            ctsToCancel = _workerCts;
            signalToSet = _stopSignal;
            _workerThread = null;
            _workerCts = null;
            _stopSignal = null;
        }

        try
        {
            ctsToCancel?.Cancel();
        }
        catch
        {
            // Ignore cancellation race.
        }

        try
        {
            signalToSet?.Set();
        }
        catch
        {
            // Ignore disposed race.
        }

        if (threadToJoin is not null && threadToJoin != Thread.CurrentThread)
        {
            threadToJoin.Join(TimeSpan.FromSeconds(2));
        }

        ctsToCancel?.Dispose();
        signalToSet?.Dispose();
        ResetSuppressionState();

        if (wasRunning)
        {
            RaiseTargetDeactivated();
        }
    }

    public void SuppressCurrentTargetUntilFocusChanges()
    {
        lock (_suppressionLock)
        {
            if (!_isRunning)
            {
                _suppressedKey = null;
                _suppressCurrentRequested = false;
                return;
            }

            TargetStabilityKey? targetToSuppress = _latestActiveKey ?? _latestPendingKey;
            if (targetToSuppress is not null)
            {
                _suppressedKey = targetToSuppress;
                _suppressCurrentRequested = true;
            }
        }
    }

    public Task<AutofillFillResult> ExecuteDirectFillAsync(
        AutofillTargetContext target,
        char[]? username,
        char[]? password,
        CancellationToken ct = default)
    {
        return _writer.ExecuteDirectFillAsync(target, username, password, ct);
    }

    public void Dispose()
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Stop();
    }

    private void WorkerLoop(CancellationToken ct, ManualResetEventSlim stopSignal)
    {
        WindowsNativeBridge.IUiaClient? uia = null;
        WinEventWakeListener? wakeListener = null;
        using var wakeSignal = new ManualResetEventSlim(false);
        bool popupActive = false;
        TargetStabilityKey? pendingKey = null;
        TargetStabilityKey? activeKey = null;
        ScreenRect activeAnchor = default;
        int consecutiveHits = 0;

        nint lastNonMatchActive = 0;
        nint lastNonMatchRoot = 0;
        int lastNonMatchRuleCount = -1;
        long lastNonMatchTicks = 0;
        bool wakeTriggered = true;

        try
        {
            ResetSuppressionState();

            if (_customDetector is null)
            {
                uia = WindowsNativeBridge.CreateUiaClient();
                wakeListener = WinEventWakeListener.TryStart(wakeSignal);
            }

            while (!ct.IsCancellationRequested && _isRunning)
            {
                bool shouldCheckNow = true;
                try
                {
                    wakeSignal.Reset();

                    lock (_suppressionLock)
                    {
                        if (_suppressCurrentRequested)
                        {
                            _suppressedKey ??= activeKey ?? pendingKey;
                            _suppressCurrentRequested = false;
                            popupActive = false;
                            activeKey = null;
                            activeAnchor = default;
                            _latestActiveKey = null;
                        }
                    }

                    Func<bool>? isUnlocked = _isVaultUnlocked;
                    Func<IReadOnlyList<DesktopAppRuleModel>>? getRules = _getAppRules;
                    Func<string, string, IReadOnlyList<VaultItemModel>>? matchCandidates = _matchCandidates;

                    // Security redline: when vault is locked, stay completely silent and hide immediately.
                    if (isUnlocked is null || getRules is null || matchCandidates is null || !isUnlocked())
                    {
                        pendingKey = null;
                        consecutiveHits = 0;
                        lastNonMatchActive = 0;
                        lastNonMatchRoot = 0;
                        lastNonMatchRuleCount = -1;
                        ResetSuppressionState();
                        if (popupActive)
                        {
                            popupActive = false;
                            activeKey = null;
                            activeAnchor = default;
                            RaiseTargetDeactivated();
                        }

                        if (stopSignal.Wait(IdlePollIntervalMs, ct))
                        {
                            break;
                        }

                        continue;
                    }

                    IReadOnlyList<DesktopAppRuleModel> rules = getRules();
                    nint fgActive = 0;
                    nint fgRoot = 0;

                    if (_customDetector is null && rules.Count > 0)
                    {
                        if (WindowsNativeBridge.TryGetForegroundHwndPair(Environment.ProcessId, out fgActive, out fgRoot))
                        {
                            long nowTicks = Environment.TickCount64;
                            if (!wakeTriggered &&
                                !popupActive &&
                                consecutiveHits == 0 &&
                                fgActive == lastNonMatchActive &&
                                fgRoot == lastNonMatchRoot &&
                                rules.Count == lastNonMatchRuleCount &&
                                (nowTicks - lastNonMatchTicks) < NonMatchRecheckMs)
                            {
                                shouldCheckNow = false;
                            }
                        }
                        else
                        {
                            // No eligible external foreground window (e.g. own process or desktop).
                            fgActive = 0;
                            fgRoot = 0;
                        }
                    }

                    AutofillTargetContext? detected = null;
                    if (shouldCheckNow)
                    {
                        if (_customDetector is null && uia is null)
                        {
                            uia = WindowsNativeBridge.CreateUiaClient();
                        }

                        detected = _customDetector is not null
                            ? _customDetector(rules)
                            : (uia is not null && rules.Count > 0
                                ? _detector.DetectForegroundTarget(uia, rules)
                                : null);

                        if (detected is null || detected.ExecutionMode == AutofillExecutionMode.ManualOnly)
                        {
                            if (_customDetector is null && rules.Count > 0 && fgRoot != 0)
                            {
                                lastNonMatchActive = fgActive;
                                lastNonMatchRoot = fgRoot;
                                lastNonMatchRuleCount = rules.Count;
                                lastNonMatchTicks = Environment.TickCount64;
                            }
                            else
                            {
                                lastNonMatchActive = 0;
                                lastNonMatchRoot = 0;
                                lastNonMatchRuleCount = -1;
                            }
                        }
                        else
                        {
                            lastNonMatchActive = 0;
                            lastNonMatchRoot = 0;
                            lastNonMatchRuleCount = -1;
                        }
                    }
                    else
                    {
                        // Fast-skipped unchanged non-matching foreground window.
                        goto WaitForNextTick;
                    }

                    if (detected is not null && detected.ExecutionMode != AutofillExecutionMode.ManualOnly)
                    {
                        var key = new TargetStabilityKey(
                            detected.ProcessId,
                            detected.RootHwnd,
                            detected.AppRuleId,
                            detected.FieldKind,
                            detected.ExecutionMode);

                        bool isSuppressed;
                        lock (_suppressionLock)
                        {
                            if (_suppressCurrentRequested)
                            {
                                _suppressedKey ??= activeKey ?? pendingKey ?? key;
                                _suppressCurrentRequested = false;
                                popupActive = false;
                                activeKey = null;
                                activeAnchor = default;
                                _latestActiveKey = null;
                            }

                            if (_suppressedKey is not null && _suppressedKey != key)
                            {
                                _suppressedKey = null;
                            }

                            isSuppressed = _suppressedKey == key;
                            _latestPendingKey = key;
                        }

                        if (isSuppressed)
                        {
                            pendingKey = key;
                            consecutiveHits = 0;
                            popupActive = false;
                            activeKey = null;
                            activeAnchor = default;
                        }
                        else
                        {
                            if (pendingKey == key)
                            {
                                consecutiveHits++;
                            }
                            else
                            {
                                pendingKey = key;
                                consecutiveHits = 1;
                                if (popupActive && activeKey != key)
                                {
                                    popupActive = false;
                                    activeKey = null;
                                    activeAnchor = default;
                                    lock (_suppressionLock)
                                    {
                                        _latestActiveKey = null;
                                    }

                                    RaiseTargetDeactivated();
                                }
                            }

                            if (consecutiveHits >= RequiredConsecutiveHits)
                            {
                                bool needsNotify = !popupActive || activeKey != key || activeAnchor != detected.AnchorRect;
                                if (needsNotify)
                                {
                                    IReadOnlyList<VaultItemModel> rawMatches = matchCandidates(detected.AppRuleId, detected.ProcessName);
                                    IReadOnlyList<AutofillCandidateModel> redacted = MapRedactedCandidates(rawMatches, detected.AppDisplayName);

                                    bool suppressedBeforeNotify;
                                    lock (_suppressionLock)
                                    {
                                        if (_suppressCurrentRequested)
                                        {
                                            _suppressedKey ??= key;
                                            _suppressCurrentRequested = false;
                                        }

                                        suppressedBeforeNotify = _suppressedKey == key;
                                        _latestActiveKey = suppressedBeforeNotify ? null : key;
                                    }

                                    if (!suppressedBeforeNotify)
                                    {
                                        popupActive = true;
                                        activeKey = key;
                                        activeAnchor = detected.AnchorRect;
                                        RaiseTargetActivated(detected, redacted);
                                    }
                                }
                            }
                        }
                    }
                    else
                    {
                        pendingKey = null;
                        consecutiveHits = 0;
                        ResetSuppressionState();
                        if (popupActive)
                        {
                            popupActive = false;
                            activeKey = null;
                            activeAnchor = default;
                            RaiseTargetDeactivated();
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    pendingKey = null;
                    consecutiveHits = 0;
                    lastNonMatchActive = 0;
                    lastNonMatchRoot = 0;
                    lastNonMatchRuleCount = -1;
                    ResetSuppressionState();
                    if (popupActive)
                    {
                        popupActive = false;
                        activeKey = null;
                        activeAnchor = default;
                        RaiseTargetDeactivated();
                    }
                }

            WaitForNextTick:
                try
                {
                    int waitMs = consecutiveHits == 1 ? ConfirmPollIntervalMs : IdlePollIntervalMs;
                    if (stopSignal.IsSet || ct.IsCancellationRequested || !_isRunning)
                    {
                        break;
                    }

                    wakeTriggered = wakeSignal.Wait(waitMs, ct);
                    if (stopSignal.IsSet || ct.IsCancellationRequested || !_isRunning)
                    {
                        break;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        finally
        {
            wakeListener?.Dispose();
            WindowsNativeBridge.ReleaseComObjectSafe(uia);
            ResetSuppressionState();
            _isRunning = false;
        }
    }

    private void ResetSuppressionState()
    {
        lock (_suppressionLock)
        {
            _latestActiveKey = null;
            _latestPendingKey = null;
            _suppressedKey = null;
            _suppressCurrentRequested = false;
        }
    }

    internal static IReadOnlyList<AutofillCandidateModel> MapRedactedCandidates(
        IReadOnlyList<VaultItemModel>? rawItems,
        string appDisplayName)
    {
        if (rawItems is null || rawItems.Count == 0)
        {
            return Array.Empty<AutofillCandidateModel>();
        }

        var result = new List<AutofillCandidateModel>(rawItems.Count);
        foreach (VaultItemModel item in rawItems)
        {
            if (item is null || item.IsTrashed || item.Category != VaultItemCategory.Login)
            {
                continue;
            }

            result.Add(new AutofillCandidateModel(
                ItemId: item.Id,
                DisplayName: item.Name,
                Username: item.Username,
                AppName: appDisplayName,
                HasTotp: item.HasTotp,
                Initial: item.Initial));
        }

        return result;
    }

    private void RaiseTargetActivated(AutofillTargetContext target, IReadOnlyList<AutofillCandidateModel> candidates)
    {
        EventHandler<AutofillTargetEventArgs>? handler = TargetActivated;
        if (handler is null)
        {
            return;
        }

        try
        {
            handler.Invoke(this, new AutofillTargetEventArgs(target, candidates));
        }
        catch
        {
            // Isolate UI subscriber exceptions from background worker thread.
        }
    }

    private void RaiseTargetDeactivated()
    {
        EventHandler? handler = TargetDeactivated;
        if (handler is null)
        {
            return;
        }

        try
        {
            handler.Invoke(this, EventArgs.Empty);
        }
        catch
        {
            // Isolate UI subscriber exceptions from background worker thread.
        }
    }

    private readonly record struct TargetStabilityKey(
        int ProcessId,
        nint RootHwnd,
        string AppRuleId,
        AutofillFieldKind FieldKind,
        AutofillExecutionMode ExecutionMode);

    /// <summary>
    /// Lightweight out-of-context WinEvent listener waking the autofill worker within ~1ms on
    /// foreground/focus/minimize transitions. Pure accessibility notification: ZERO keyboard hooks,
    /// ZERO injection.
    /// </summary>
    private sealed class WinEventWakeListener : IDisposable
    {
        private const uint EventSystemForeground = 0x0003;
        private const uint EventSystemMinimizeStart = 0x0016;
        private const uint EventObjectFocus = 0x8005;
        private const uint WinEventOutOfContext = 0x0000;
        private const uint WinEventSkipOwnProcess = 0x0002;
        private const uint WmQuit = 0x0012;
        private const uint GaRoot = 2;

        private readonly ManualResetEventSlim _wakeSignal;
        private readonly ManualResetEventSlim _readySignal = new(false);
        private readonly WinEventProc _callback;
        private Thread? _thread;
        private uint _nativeThreadId;
        private volatile bool _stopping;
        private int _disposed;

        private WinEventWakeListener(ManualResetEventSlim wakeSignal)
        {
            _wakeSignal = wakeSignal;
            _callback = OnWinEvent;
        }

        public static WinEventWakeListener? TryStart(ManualResetEventSlim wakeSignal)
        {
            if (!OperatingSystem.IsWindows())
            {
                return null;
            }

            var listener = new WinEventWakeListener(wakeSignal);
            try
            {
                var thread = new Thread(listener.MessageLoop)
                {
                    IsBackground = true,
                    Name = "KagiMio-WinEventWake"
                };
                listener._thread = thread;
                thread.Start();
                listener._readySignal.Wait(TimeSpan.FromMilliseconds(250));
                return listener;
            }
            catch
            {
                listener.Dispose();
                return null;
            }
        }

        private void MessageLoop()
        {
            nint hookForeground = 0;
            nint hookFocus = 0;
            nint hookMinimize = 0;

            try
            {
                // Force creation of the thread message queue before signaling readiness.
                _ = PeekMessageW(out _, 0, 0, 0, 0);
                _nativeThreadId = GetCurrentThreadId();

                uint flags = WinEventOutOfContext | WinEventSkipOwnProcess;
                hookForeground = SetWinEventHook(EventSystemForeground, EventSystemForeground, 0, _callback, 0, 0, flags);
                hookFocus = SetWinEventHook(EventObjectFocus, EventObjectFocus, 0, _callback, 0, 0, flags);
                hookMinimize = SetWinEventHook(EventSystemMinimizeStart, EventSystemMinimizeStart, 0, _callback, 0, 0, flags);

                _readySignal.Set();

                if (hookForeground == 0 && hookFocus == 0 && hookMinimize == 0)
                {
                    return;
                }

                while (!_stopping && GetMessageW(out NativeMsg msg, 0, 0, 0) > 0)
                {
                    _ = TranslateMessage(ref msg);
                    _ = DispatchMessageW(ref msg);
                }
            }
            catch
            {
                _readySignal.Set();
            }
            finally
            {
                if (hookForeground != 0)
                {
                    _ = UnhookWinEvent(hookForeground);
                }

                if (hookFocus != 0)
                {
                    _ = UnhookWinEvent(hookFocus);
                }

                if (hookMinimize != 0)
                {
                    _ = UnhookWinEvent(hookMinimize);
                }
            }
        }

        private void OnWinEvent(
            nint hWinEventHook,
            uint eventType,
            nint hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime)
        {
            if (_stopping)
            {
                return;
            }

            if (eventType == EventObjectFocus)
            {
                if (hwnd == 0)
                {
                    return;
                }

                // Ignore focus churn from unrelated background windows.
                nint fg = GetForegroundWindow();
                if (fg != 0 && hwnd != fg)
                {
                    nint fgRoot = GetAncestor(fg, GaRoot);
                    nint evRoot = GetAncestor(hwnd, GaRoot);
                    if (fgRoot == 0)
                    {
                        fgRoot = fg;
                    }

                    if (evRoot == 0)
                    {
                        evRoot = hwnd;
                    }

                    if (evRoot != fgRoot)
                    {
                        return;
                    }
                }
            }

            try
            {
                _wakeSignal.Set();
            }
            catch (ObjectDisposedException)
            {
                // Shutting down.
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _stopping = true;
            uint tid = _nativeThreadId;
            if (tid != 0)
            {
                try
                {
                    _ = PostThreadMessageW(tid, WmQuit, 0, 0);
                }
                catch
                {
                    // Ignore teardown race.
                }
            }

            Thread? thread = _thread;
            _thread = null;
            if (thread is not null && thread != Thread.CurrentThread)
            {
                thread.Join(TimeSpan.FromSeconds(1));
            }

            _readySignal.Dispose();
        }

        private delegate void WinEventProc(
            nint hWinEventHook,
            uint eventType,
            nint hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime);

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct NativeMsg
        {
            public nint Hwnd;
            public uint Message;
            public nint WParam;
            public nint LParam;
            public uint Time;
            public int PtX;
            public int PtY;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
        private static extern nint SetWinEventHook(
            uint eventMin,
            uint eventMax,
            nint hmodWinEventProc,
            WinEventProc lpfnWinEventProc,
            uint idProcess,
            uint idThread,
            uint dwFlags);

        [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool UnhookWinEvent(nint hWinEventHook);

        [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
        private static extern int GetMessageW(out NativeMsg lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool PeekMessageW(out NativeMsg lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

        [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool TranslateMessage(ref NativeMsg lpMsg);

        [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
        private static extern nint DispatchMessageW(ref NativeMsg lpMsg);

        [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool PostThreadMessageW(uint idThread, uint msg, nint wParam, nint lParam);

        [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
        private static extern nint GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
        private static extern nint GetAncestor(nint hwnd, uint gaFlags);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern uint GetCurrentThreadId();
    }
}
