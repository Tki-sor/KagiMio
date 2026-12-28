using System.ComponentModel;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services.Autofill;
using KagiMio.Desktop.Services.Platform;
using KagiMio.Desktop.ViewModels;
using KagiMio.Desktop.Views;

namespace KagiMio.Desktop.Services;

/// <summary>
/// Orchestrates lifecycle transitions across KagiMio's three independent window morphologies:
/// <see cref="AuthWindow"/> (420x520), <see cref="MainWindow"/> (1160x740), and
/// <see cref="AutofillPopupWindow"/> (340px topmost non-activating overlay), together with
/// System Tray, Session Guard, Idle Auto-Lock, and Desktop Autofill Engine.
/// </summary>
public sealed class WindowCoordinator : IDisposable
{
    private readonly IClassicDesktopStyleApplicationLifetime _desktop;
    private readonly VaultSessionService _session;
    private readonly MatchingRuleEngine _matchingEngine;
    private readonly LocalizationService _loc;
    private readonly AuthViewModel _authVm;
    private readonly MainWindowViewModel _mainVm;
    private readonly AutofillPopupViewModel _popupVm;
    private readonly ISessionGuardService? _sessionGuard;
    private readonly IDesktopAutofillService _autofillService;
    private readonly DispatcherTimer _idleCheckTimer;

    private StartupWindowMode _startupMode = StartupWindowMode.Auth;
    private AuthWindow? _authWindow;
    private MainWindow? _mainWindow;
    private AutofillPopupWindow? _popupWindow;
    private nint _popupNoActivateAppliedForHwnd;
    private PopupPlacement? _lastPopupPlacement;
    private TrayIcon? _trayIcon;
    private WindowsTrayIconHost? _winTrayHost;
    private TrayMenuWindow? _trayMenuWindow;
    private NativeMenuItem? _trayOpenItem;
    private NativeMenuItem? _trayLockItem;
    private NativeMenuItem? _trayExitItem;
    private bool _isShuttingDown;
    private bool _disposed;

    public WindowCoordinator(
        IClassicDesktopStyleApplicationLifetime desktop,
        VaultSessionService session,
        MatchingRuleEngine matchingEngine,
        LocalizationService loc,
        AuthViewModel authVm,
        MainWindowViewModel mainVm,
        AutofillPopupViewModel popupVm,
        ISessionGuardService? sessionGuard = null,
        IDesktopAutofillService? autofillService = null)
    {
        _desktop = desktop;
        _session = session;
        _matchingEngine = matchingEngine;
        _loc = loc;
        _authVm = authVm;
        _mainVm = mainVm;
        _popupVm = popupVm;
        _sessionGuard = sessionGuard;
        _autofillService = autofillService ?? (OperatingSystem.IsWindows()
            ? new WindowsDesktopAutofillService(matchingEngine)
            : new NullDesktopAutofillService());

        _authVm.Authenticated += OnAuthenticated;
        _mainVm.VaultLocked += OnVaultLocked;
        _mainVm.SwitchAccountRequested += OnSwitchAccountRequested;
        _popupVm.CandidateConfirmed += OnPopupCandidateConfirmed;
        _popupVm.CopyFieldRequested += OnPopupCopyFieldRequested;
        _popupVm.LinkAccountRequested += OnPopupLinkAccountRequested;
        _popupVm.SuggestionBindRequested += OnPopupSuggestionBindRequested;
        _popupVm.Dismissed += OnPopupDismissed;
        _session.Settings.PropertyChanged += OnSettingsPropertyChanged;
        _loc.PropertyChanged += OnLocalizationChanged;

        _popupVm.SyncVisualSettings(_session.Settings);

        if (_sessionGuard is not null)
        {
            _sessionGuard.SystemLockOrSleepDetected += OnSystemLockOrSleepDetected;
            _sessionGuard.GlobalLockHotkeyPressed += OnGlobalLockHotkeyPressed;
            _sessionGuard.PopupEscapePressed += OnPopupEscapePressed;
        }

        _autofillService.TargetActivated += OnAutofillTargetActivated;
        _autofillService.TargetDeactivated += OnAutofillTargetDeactivated;

        _idleCheckTimer = new DispatcherTimer(
            TimeSpan.FromSeconds(15),
            DispatcherPriority.Background,
            OnIdleCheckTick);
    }

    private bool IsPreviewMode =>
        _startupMode is StartupWindowMode.Main
            or StartupWindowMode.PreviewPopupLight
            or StartupWindowMode.PreviewPopupDark;

    public Window? Start(StartupWindowMode mode)
    {
        _startupMode = mode;

        if (!IsPreviewMode)
        {
            InitializeTrayIcon();
            StartBackgroundGuards();
            _desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        }

        return mode switch
        {
            StartupWindowMode.Main => ShowMainWindowForPreview(),
            StartupWindowMode.PreviewPopupLight => ShowStandalonePopup(isDark: false),
            StartupWindowMode.PreviewPopupDark => ShowStandalonePopup(isDark: true),
            StartupWindowMode.Background => StartBackgroundMode(),
            _ => ShowAuthWindow(loginMode: _session.SessionState == CoreVaultState.LoggedOut)
        };
    }

    public AuthWindow ShowAuthWindow(bool loginMode)
    {
        StopAutofillAndHidePopup();
        WarmLauncherScene(isAuth: true);
        _authVm.ResetSensitiveInputs();
        _authVm.RefreshAccountSummary();
        if (loginMode)
        {
            _authVm.SwitchToLoginCommand.Execute(null);
        }
        else
        {
            _authVm.BackToUnlockCommand.Execute(null);
        }

        var nextAuth = new AuthWindow { DataContext = _authVm };
        nextAuth.Closed += OnAuthWindowClosed;
        var previousMain = _mainWindow;
        var previousAuth = _authWindow;

        _authWindow = nextAuth;
        _mainWindow = null;
        _desktop.MainWindow = nextAuth;

        nextAuth.Show();
        nextAuth.Activate();

        if (previousMain is not null)
        {
            previousMain.HideToTrayOnClose = false;
            previousMain.Close();
        }

        if (previousAuth is not null && !ReferenceEquals(previousAuth, nextAuth))
        {
            previousAuth.Closed -= OnAuthWindowClosed;
            previousAuth.Close();
        }

        UpdateTrayMenuState();
        return nextAuth;
    }

    public MainWindow ShowMainWindow(string? welcomeToast = null)
    {
        // The view models track item changes even while hidden in the tray. Rebuilding
        // both lists here would discard scroll state and reload the selected item.
        _mainVm.RefreshSessionMetadata();
        _mainVm.Generator.EnsureInitialValueAfterUnlock();
        _mainVm.Settings.RefreshConnectionInfo();

        if (_mainWindow is not null)
        {
            _mainWindow.HideToTrayOnClose = !IsPreviewMode && HasActiveTrayIcon;
            if (!_mainWindow.IsVisible)
            {
                _mainWindow.Show();
            }

            if (_mainWindow.WindowState == WindowState.Minimized)
            {
                _mainWindow.WindowState = WindowState.Normal;
            }

            _mainWindow.Activate();
            if (!string.IsNullOrWhiteSpace(welcomeToast))
            {
                _mainVm.ShowToast(welcomeToast);
            }

            SyncAutofillEngineState();
            UpdateTrayMenuState();
            return _mainWindow;
        }

        WarmLauncherScene(isAuth: false);
        var nextMain = new MainWindow
        {
            DataContext = _mainVm,
            HideToTrayOnClose = !IsPreviewMode && HasActiveTrayIcon
        };
        var previousAuth = _authWindow;

        _mainWindow = nextMain;
        _authWindow = null;
        _desktop.MainWindow = nextMain;

        nextMain.Show();
        nextMain.Activate();

        if (!string.IsNullOrWhiteSpace(welcomeToast))
        {
            _mainVm.ShowToast(welcomeToast);
        }

        if (previousAuth is not null)
        {
            previousAuth.Closed -= OnAuthWindowClosed;
            previousAuth.Close();
        }

        SyncAutofillEngineState();
        UpdateTrayMenuState();
        return nextMain;
    }

    private void WarmLauncherScene(bool isAuth)
    {
        if (_session.Settings.VisualStyle != VisualStyle.LauncherAstral || !_session.Settings.ShowMascot)
        {
            return;
        }

        // Decode only the upcoming wallpaper while the window builds its controls.
        var scene = isAuth
            ? LauncherSceneCatalog.ResolveForAuth()
            : LauncherSceneCatalog.ResolveForMainNav(_session.Settings.LauncherSceneId, _mainVm.ActiveNavSection);
        var uri = scene.ResolveAssetUri(Application.Current?.ActualThemeVariant == ThemeVariant.Dark);
        _ = LauncherBitmapCache.Backgrounds.LoadAsync(uri);
    }

    public AutofillPopupWindow ShowStandalonePopup(bool isDark)
    {
        _popupVm.SyncVisualSettings(_session.Settings);
        _popupVm.IsDarkPreview = isDark;
        _popupVm.LoadDefaultPreviewCandidates();

        var popup = new AutofillPopupWindow
        {
            DataContext = _popupVm,
            IsStandalonePreview = true,
            ShowActivated = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        _popupWindow = popup;
        _desktop.MainWindow = popup;
        (Application.Current as App)?.TrackDisplay(popup);
        popup.Show();
        return popup;
    }

    public void ExitApplication()
    {
        if (_isShuttingDown)
        {
            return;
        }

        _isShuttingDown = true;
        if (_mainWindow is not null)
        {
            _mainWindow.HideToTrayOnClose = false;
        }

        Dispose();
        _desktop.Shutdown();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _isShuttingDown = true;
        _idleCheckTimer.Stop();

        _authVm.Authenticated -= OnAuthenticated;
        _mainVm.VaultLocked -= OnVaultLocked;
        _mainVm.SwitchAccountRequested -= OnSwitchAccountRequested;
        _popupVm.CandidateConfirmed -= OnPopupCandidateConfirmed;
        _popupVm.CopyFieldRequested -= OnPopupCopyFieldRequested;
        _popupVm.LinkAccountRequested -= OnPopupLinkAccountRequested;
        _popupVm.SuggestionBindRequested -= OnPopupSuggestionBindRequested;
        _popupVm.Dismissed -= OnPopupDismissed;
        _session.Settings.PropertyChanged -= OnSettingsPropertyChanged;
        _loc.PropertyChanged -= OnLocalizationChanged;

        if (_sessionGuard is not null)
        {
            _sessionGuard.SystemLockOrSleepDetected -= OnSystemLockOrSleepDetected;
            _sessionGuard.GlobalLockHotkeyPressed -= OnGlobalLockHotkeyPressed;
            _sessionGuard.PopupEscapePressed -= OnPopupEscapePressed;
            _sessionGuard.SetPopupEscapeCapture(false);
            _sessionGuard.Dispose();
        }

        _autofillService.TargetActivated -= OnAutofillTargetActivated;
        _autofillService.TargetDeactivated -= OnAutofillTargetDeactivated;
        _autofillService.Dispose();

        if (_popupWindow is not null && !_popupWindow.IsStandalonePreview)
        {
            try
            {
                _popupWindow.Close();
            }
            catch
            {
                // Ignore close race during shutdown.
            }

            _popupWindow = null;
            _popupNoActivateAppliedForHwnd = 0;
            _lastPopupPlacement = null;
        }

        DisposeTrayIcon();
    }

    private Window? StartBackgroundMode()
    {
        if (_session.SessionState == CoreVaultState.Unlocked)
        {
            SyncAutofillEngineState();
            UpdateTrayMenuState();
            return null;
        }

        return ShowAuthWindow(loginMode: _session.SessionState == CoreVaultState.LoggedOut);
    }

    private MainWindow ShowMainWindowForPreview()
    {
        return ShowMainWindow();
    }

    private void StartBackgroundGuards()
    {
        try
        {
            _sessionGuard?.Start(_session.Settings.LockShortcut);
        }
        catch
        {
            // Session guard registration is best-effort.
        }

        _idleCheckTimer.Start();
    }

    private bool HasActiveTrayIcon => _winTrayHost is not null || _trayIcon is not null;

    private void InitializeTrayIcon()
    {
        if (Application.Current is null || HasActiveTrayIcon)
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                _winTrayHost = new WindowsTrayIconHost(
                    "KagiMio",
                    onOpen: () => Dispatcher.UIThread.Post(RestoreFromTray),
                    onContextMenu: (x, y) => Dispatcher.UIThread.Post(() => ShowCustomTrayMenu(x, y)));
                if (_winTrayHost.Start())
                {
                    return;
                }

                _winTrayHost.Dispose();
                _winTrayHost = null;
            }
            catch
            {
                _winTrayHost?.Dispose();
                _winTrayHost = null;
            }
        }

        try
        {
            var menu = new NativeMenu();

            _trayOpenItem = new NativeMenuItem(_loc["tray.open"]);
            _trayOpenItem.Click += (_, _) => RestoreFromTray();
            menu.Add(_trayOpenItem);

            _trayLockItem = new NativeMenuItem(_loc["tray.lock"]);
            _trayLockItem.Click += (_, _) => LockFromBackground();
            menu.Add(_trayLockItem);

            menu.Add(new NativeMenuItemSeparator());

            _trayExitItem = new NativeMenuItem(_loc["tray.exit"]);
            _trayExitItem.Click += (_, _) => ExitApplication();
            menu.Add(_trayExitItem);

            WindowIcon? trayWindowIcon = TryLoadAppIcon();
            _trayIcon = new TrayIcon
            {
                Icon = trayWindowIcon,
                ToolTipText = "KagiMio",
                Menu = menu,
                IsVisible = true
            };
            _trayIcon.Clicked += (_, _) => RestoreFromTray();

            TrayIcon.SetIcons(Application.Current, new TrayIcons { _trayIcon });
            UpdateTrayMenuState();
        }
        catch
        {
            _trayIcon = null;
        }
    }

    private void ShowCustomTrayMenu(int cursorX, int cursorY)
    {
        if (_disposed)
        {
            return;
        }

        _trayMenuWindow ??= new TrayMenuWindow();
        _trayMenuWindow.ShowAtCursor(
            cursorX,
            cursorY,
            _session.Settings.VisualStyle,
            _loc["tray.open"],
            _loc["tray.lock"],
            _loc["tray.exit"],
            canLock: _session.SessionState == CoreVaultState.Unlocked,
            onOpen: RestoreFromTray,
            onLock: LockFromBackground,
            onExit: ExitApplication);
    }

    private void DisposeTrayIcon()
    {
        if (_trayMenuWindow is not null)
        {
            try
            {
                _trayMenuWindow.Close();
            }
            catch
            {
                // Ignore tray menu teardown errors.
            }

            _trayMenuWindow = null;
        }

        if (_winTrayHost is not null)
        {
            try
            {
                _winTrayHost.Dispose();
            }
            catch
            {
                // Ignore Win32 tray host teardown errors.
            }

            _winTrayHost = null;
        }

        if (_trayIcon is not null)
        {
            try
            {
                _trayIcon.IsVisible = false;
                _trayIcon.Dispose();
            }
            catch
            {
                // Ignore tray teardown errors.
            }

            _trayIcon = null;
        }

        if (Application.Current is not null)
        {
            try
            {
                TrayIcon.SetIcons(Application.Current, new TrayIcons());
            }
            catch
            {
                // Ignore tray teardown errors.
            }
        }
    }

    private void UpdateTrayMenuState()
    {
        if (_trayOpenItem is not null)
        {
            _trayOpenItem.Header = _loc["tray.open"];
        }

        if (_trayLockItem is not null)
        {
            _trayLockItem.Header = _loc["tray.lock"];
            _trayLockItem.IsEnabled = _session.SessionState == CoreVaultState.Unlocked;
        }

        if (_trayExitItem is not null)
        {
            _trayExitItem.Header = _loc["tray.exit"];
        }
    }

    private void RestoreFromTray()
    {
        if (_disposed)
        {
            return;
        }

        if (_session.SessionState == CoreVaultState.Unlocked)
        {
            ShowMainWindow();
        }
        else if (_authWindow is not null)
        {
            if (!_authWindow.IsVisible)
            {
                _authWindow.Show();
            }

            if (_authWindow.WindowState == WindowState.Minimized)
            {
                _authWindow.WindowState = WindowState.Normal;
            }

            _authWindow.Activate();
        }
        else
        {
            ShowAuthWindow(loginMode: _session.SessionState == CoreVaultState.LoggedOut);
        }
    }

    private void LockFromBackground()
    {
        if (_disposed || _session.SessionState != CoreVaultState.Unlocked)
        {
            return;
        }

        _mainVm.LockVaultCommand.Execute(null);
    }

    private void OnAuthWindowClosed(object? sender, EventArgs e)
    {
        if (_isShuttingDown || _disposed)
        {
            return;
        }

        // If the user explicitly closed the AuthWindow while not unlocked and no MainWindow exists, exit cleanly.
        if (ReferenceEquals(_authWindow, sender) && _mainWindow is null && _session.SessionState != CoreVaultState.Unlocked)
        {
            ExitApplication();
        }
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettingsModel.EnableDesktopAutofill))
        {
            SyncAutofillEngineState();
        }
        else if (e.PropertyName is nameof(AppSettingsModel.VisualStyle)
            or nameof(AppSettingsModel.EnableGorgeousDecorations)
            or nameof(AppSettingsModel.ShowMascot)
            or nameof(AppSettingsModel.EnableMicroAnimations)
            or nameof(AppSettingsModel.LauncherPanelOpacity))
        {
            _popupVm.SyncVisualSettings(_session.Settings);
        }
    }

    private void OnLocalizationChanged(object? sender, PropertyChangedEventArgs e)
    {
        UpdateTrayMenuState();
    }

    private void OnSystemLockOrSleepDetected(object? sender, SessionLockDetectedEventArgs e)
    {
        if (!_session.Settings.LockOnScreenLock)
        {
            return;
        }

        Dispatcher.UIThread.Post(LockFromBackground, DispatcherPriority.Send);
    }

    private void OnGlobalLockHotkeyPressed(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(LockFromBackground, DispatcherPriority.Send);
    }

    private void OnPopupEscapePressed(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _autofillService.SuppressCurrentTargetUntilFocusChanges();
            _popupVm.Cancel();
            HideLivePopup();
        }, DispatcherPriority.Send);
    }

    private void OnIdleCheckTick(object? sender, EventArgs e)
    {
        if (_disposed || _session.SessionState != CoreVaultState.Unlocked || _session.CoreBridge is null)
        {
            return;
        }

        try
        {
            if (_session.CoreBridge.LockIfIdle())
            {
                LockFromBackground();
            }
        }
        catch
        {
            // Never crash UI timer on transient bridge error.
        }
    }

    private void SyncAutofillEngineState()
    {
        if (_disposed || IsPreviewMode)
        {
            return;
        }

        if (_session.SessionState == CoreVaultState.Unlocked && _session.Settings.EnableDesktopAutofill)
        {
            if (!_autofillService.IsRunning)
            {
                PreWarmLivePopup();
                _autofillService.Start(
                    isVaultUnlocked: () => !_disposed
                        && _session.SessionState == CoreVaultState.Unlocked
                        && _session.Settings.EnableDesktopAutofill,
                    getAppRules: SnapshotDesktopAppRules,
                    matchCandidates: MatchCandidatesForApp);
            }
        }
        else
        {
            StopAutofillAndHidePopup();
        }
    }

    private void StopAutofillAndHidePopup()
    {
        _autofillService.Stop();
        HideLivePopup();
    }

    private IReadOnlyList<DesktopAppRuleModel> SnapshotDesktopAppRules()
    {
        try
        {
            return _session.DesktopApps.ToArray();
        }
        catch
        {
            return Array.Empty<DesktopAppRuleModel>();
        }
    }

    private IReadOnlyList<VaultItemModel> MatchCandidatesForApp(string appRuleId, string processName)
    {
        try
        {
            return _matchingEngine.GetLinkedItemsForApp(_session.Items.ToArray(), appRuleId);
        }
        catch
        {
            return Array.Empty<VaultItemModel>();
        }
    }

    private void PreWarmLivePopup()
    {
        if (_disposed || IsPreviewMode || !OperatingSystem.IsWindows())
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(PreWarmLivePopup, DispatcherPriority.Background);
            return;
        }

        if (_popupWindow is not null && !_popupWindow.IsStandalonePreview)
        {
            return;
        }

        try
        {
            var popup = new AutofillPopupWindow
            {
                DataContext = _popupVm,
                IsStandalonePreview = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Opacity = 0
            };

            _popupWindow = popup;
            _popupNoActivateAppliedForHwnd = 0;
            _lastPopupPlacement = null;

            popup.Show();
            nint hwnd = popup.TryGetPlatformHandle()?.Handle ?? 0;
            if (hwnd != 0)
            {
                if (WindowsPopupHelper.ApplyNoActivateStyle(hwnd))
                {
                    _popupNoActivateAppliedForHwnd = hwnd;
                }
            }

            popup.Hide();
            popup.Opacity = 1;
        }
        catch
        {
            if (_popupWindow is not null && !_popupWindow.IsStandalonePreview)
            {
                _popupWindow.Opacity = 1;
            }
        }
    }

    private void OnAutofillTargetActivated(object? sender, AutofillTargetEventArgs e)
    {
        Dispatcher.UIThread.Post(() => ShowLivePopup(e.Target, e.Candidates), DispatcherPriority.Send);
    }

    private void OnAutofillTargetDeactivated(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(HideLivePopup, DispatcherPriority.Send);
    }

    private void ShowLivePopup(AutofillTargetContext target, IReadOnlyList<AutofillCandidateModel> candidates)
    {
        if (_disposed || _session.SessionState != CoreVaultState.Unlocked)
        {
            HideLivePopup();
            return;
        }

        if (_popupWindow is null || _popupWindow.IsStandalonePreview)
        {
            _popupWindow = new AutofillPopupWindow
            {
                DataContext = _popupVm,
                IsStandalonePreview = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual
            };
            _popupNoActivateAppliedForHwnd = 0;
            _lastPopupPlacement = null;
        }

        IReadOnlyList<AutofillCandidateModel> suggested = Array.Empty<AutofillCandidateModel>();
        if (candidates.Count == 0)
        {
            DesktopAppRuleModel? appRule = _session.DesktopApps.FirstOrDefault(a =>
                string.Equals(a.Id, target.AppRuleId, StringComparison.OrdinalIgnoreCase));
            IReadOnlyList<VaultItemModel> suggestedItems = _matchingEngine.GetSuggestedUnlinkedItemsForApp(
                _session.Items.ToArray(),
                appRule,
                maxResults: 3);
            if (suggestedItems.Count > 0)
            {
                suggested = suggestedItems
                    .Select(item => new AutofillCandidateModel(
                        item.Id,
                        item.GetDisplayName(_loc.CurrentLanguage),
                        item.Username,
                        target.AppDisplayName,
                        item.HasTotp,
                        item.Initial))
                    .ToArray();
            }
        }

        _popupVm.SyncVisualSettings(_session.Settings);
        _popupVm.IsDarkPreview = target.IsDarkHint;
        _popupVm.LoadCandidates(
            target.AppDisplayName,
            target.ProcessName,
            candidates,
            isVerified: true,
            executionMode: target.ExecutionMode,
            target: target,
            suggestedCandidates: suggested);

        ThemeVariant targetTheme = target.IsDarkHint ? ThemeVariant.Dark : ThemeVariant.Light;
        if (!Equals(_popupWindow.RequestedThemeVariant, targetTheme))
        {
            _popupWindow.RequestedThemeVariant = targetTheme;
        }

        bool wasVisible = _popupWindow.IsVisible;
        nint preShowHwnd = _popupWindow.TryGetPlatformHandle()?.Handle ?? 0;
        if (preShowHwnd != 0 && preShowHwnd != _popupNoActivateAppliedForHwnd)
        {
            if (WindowsPopupHelper.ApplyNoActivateStyle(preShowHwnd))
            {
                _popupNoActivateAppliedForHwnd = preShowHwnd;
            }
        }

        if (!wasVisible)
        {
            _popupWindow.Show();
        }

        nint hwnd = _popupWindow.TryGetPlatformHandle()?.Handle ?? 0;
        if (hwnd != 0 && hwnd != _popupNoActivateAppliedForHwnd)
        {
            if (WindowsPopupHelper.ApplyNoActivateStyle(hwnd))
            {
                _popupNoActivateAppliedForHwnd = hwnd;
            }
        }

        double scaling = _popupWindow.RenderScaling > 0 ? _popupWindow.RenderScaling : 1.0;
        int popupWidthPx = (int)Math.Ceiling(340 * scaling);
        double logicalHeight = candidates.Count > 0
            ? (_popupWindow.Bounds.Height > 40
                ? _popupWindow.Bounds.Height
                : (76 + Math.Min(candidates.Count, 5) * 52))
            : (suggested.Count > 0
                ? (108 + Math.Min(suggested.Count, 3) * 52)
                : 124);
        int popupHeightPx = (int)Math.Ceiling(logicalHeight * scaling);

        ScreenRect workArea = ResolveMonitorWorkArea(_popupWindow, target.AnchorRect);
        PopupPlacement placement = WindowsPopupHelper.ComputePopupPosition(
            target.AnchorRect,
            popupWidthPx,
            popupHeightPx,
            workArea);

        if (!wasVisible || _lastPopupPlacement != placement)
        {
            if (hwnd != 0)
            {
                WindowsPopupHelper.MovePopupNoActivate(hwnd, placement.X, placement.Y);
            }
            else
            {
                _popupWindow.Position = new PixelPoint(placement.X, placement.Y);
            }

            _lastPopupPlacement = placement;
        }

        _sessionGuard?.SetPopupEscapeCapture(true);
    }

    private void OnPopupLinkAccountRequested(object? sender, string appRuleId)
    {
        HideLivePopup();
        ShowMainWindow();
        _mainVm.OpenLinkAccountDialogForApp(appRuleId);
    }

    private void OnPopupSuggestionBindRequested(object? sender, AutofillCandidateModel suggested)
    {
        AutofillTargetContext? target = _popupVm.ActiveTarget;
        if (target is null || string.IsNullOrWhiteSpace(target.AppRuleId))
        {
            return;
        }

        _session.BindItemToApp(suggested.ItemId, target.AppRuleId);

        var boundCandidates = MatchCandidatesForApp(target.AppRuleId, target.ProcessName)
            .Select(item => new AutofillCandidateModel(
                item.Id,
                item.GetDisplayName(_loc.CurrentLanguage),
                item.Username,
                target.AppDisplayName,
                item.HasTotp,
                item.Initial))
            .ToArray();

        _popupVm.LoadCandidates(
            target.AppDisplayName,
            target.ProcessName,
            boundCandidates,
            isVerified: true,
            executionMode: target.ExecutionMode,
            target: target);

        int idx = -1;
        for (int i = 0; i < _popupVm.Candidates.Count; i++)
        {
            if (string.Equals(_popupVm.Candidates[i].ItemId, suggested.ItemId, StringComparison.Ordinal))
            {
                idx = i;
                break;
            }
        }

        if (idx >= 0)
        {
            _popupVm.SelectedIndex = idx;
            _popupVm.ConfirmSelection();
        }
    }

    private void HideLivePopup()
    {
        _sessionGuard?.SetPopupEscapeCapture(false);
        if (_popupWindow is not null && !_popupWindow.IsStandalonePreview && _popupWindow.IsVisible)
        {
            _popupWindow.Hide();
        }
    }

    private void OnPopupDismissed(object? sender, EventArgs e)
    {
        _autofillService.SuppressCurrentTargetUntilFocusChanges();
        HideLivePopup();
    }

    private async void OnPopupCandidateConfirmed(object? sender, AutofillCandidateModel candidate)
    {
        AutofillTargetContext? target = _popupVm.ActiveTarget;
        if (target is null || target.ExecutionMode != AutofillExecutionMode.DirectFill)
        {
            return;
        }

        VaultItemModel? item = _session.Items.FirstOrDefault(i =>
            string.Equals(i.Id, candidate.ItemId, StringComparison.Ordinal));
        bool passwordHidden = item is not null && !item.CanViewPassword;

        if (passwordHidden && target.FieldKind == AutofillFieldKind.Password)
        {
            _popupVm.ShowCopyFeedback(_loc["popup.passwordHiddenBlocked"]);
            if (_mainWindow is not null && _mainWindow.IsVisible)
            {
                _mainVm.ShowToast(_loc["popup.passwordHiddenBlocked"]);
            }

            return;
        }

        var leaseResult = _session.TryTakeLoginSecret(candidate.ItemId);
        if (!leaseResult.Ok || leaseResult.Lease is null)
        {
            HideLivePopup();
            return;
        }

        char[]? usernameChars = null;
        char[]? passwordChars = null;
        try
        {
            using (leaseResult.Lease)
            {
                usernameChars = leaseResult.Lease.CopyUsernameChars();
                passwordChars = passwordHidden ? null : leaseResult.Lease.CopyPasswordChars();
            }

            HideLivePopup();
            var fillResult = await _autofillService.ExecuteDirectFillAsync(target, usernameChars, passwordChars);
            if (!fillResult.Ok && _mainWindow is not null && _mainWindow.IsVisible)
            {
                _mainVm.ShowToast(_loc["popup.fillFailedStatus"]);
            }
        }
        finally
        {
            ZeroizeChars(usernameChars);
            ZeroizeChars(passwordChars);
        }
    }

    private void OnPopupCopyFieldRequested(object? sender, AutofillCopyRequest request)
    {
        VaultItemModel? item = _session.Items.FirstOrDefault(i =>
            string.Equals(i.Id, request.Candidate.ItemId, StringComparison.Ordinal));
        bool passwordHidden = item is not null && !item.CanViewPassword;

        if (passwordHidden && request.Field is AutofillCopyFieldKind.Password or AutofillCopyFieldKind.Totp)
        {
            _popupVm.ShowCopyFeedback(_loc["popup.passwordHiddenBlocked"]);
            return;
        }

        var leaseResult = _session.TryTakeLoginSecret(request.Candidate.ItemId);
        if (!leaseResult.Ok || leaseResult.Lease is null)
        {
            return;
        }

        using (leaseResult.Lease)
        {
            bool copied = false;
            int clearSeconds = _session.Settings.ClipboardClearSeconds;
            bool excludeHistory = _session.Settings.ExcludeClipboardHistory;

            switch (request.Field)
            {
                case AutofillCopyFieldKind.Username when leaseResult.Lease.HasUsername:
                    string? username = leaseResult.Lease.ReadUsername();
                    if (!string.IsNullOrEmpty(username))
                    {
                        copied = _session.ProtectedClipboard.CopyText(
                            username,
                            isSensitive: false,
                            excludeFromHistory: false,
                            autoClearSeconds: 0);
                    }

                    break;

                case AutofillCopyFieldKind.Password when !passwordHidden && leaseResult.Lease.HasPassword:
                    copied = _session.ProtectedClipboard.CopySecret(
                        leaseResult.Lease.PasswordSpan,
                        excludeFromHistory: excludeHistory,
                        autoClearSeconds: clearSeconds);
                    break;

                case AutofillCopyFieldKind.Totp when !passwordHidden && leaseResult.Lease.HasTotp:
                    copied = _session.ProtectedClipboard.CopySecret(
                        leaseResult.Lease.TotpSpan,
                        excludeFromHistory: excludeHistory,
                        autoClearSeconds: clearSeconds);
                    break;
            }

            if (copied)
            {
                _popupVm.ShowCopyFeedback(_loc["popup.copiedPasteHint"]);
            }
        }
    }

    private static ScreenRect ResolveMonitorWorkArea(Window window, ScreenRect anchorRect)
    {
        try
        {
            var screen = window.Screens.ScreenFromPoint(new PixelPoint(anchorRect.Left, anchorRect.Top))
                ?? window.Screens.Primary;
            if (screen is not null)
            {
                var wa = screen.WorkingArea;
                return new ScreenRect(wa.X, wa.Y, wa.Width, wa.Height);
            }
        }
        catch
        {
            // Fall back to safe 1920x1040 work area if display query fails.
        }

        return new ScreenRect(0, 0, 1920, 1040);
    }

    private static WindowIcon? TryLoadAppIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://KagiMio.Desktop/Assets/kagimio.ico"));
            return new WindowIcon(stream);
        }
        catch
        {
            return null;
        }
    }

    private static void ZeroizeChars(char[]? buffer)
    {
        if (buffer is null || buffer.Length == 0)
        {
            return;
        }

        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(buffer.AsSpan()));
        Array.Clear(buffer, 0, buffer.Length);
    }

    private void OnAuthenticated(object? sender, EventArgs e)
    {
        string toast = _authVm.IsLoginMode ? _loc["auth.signedInToast"] : _loc["auth.unlockedToast"];
        ShowMainWindow(toast);
    }

    private void OnVaultLocked(object? sender, EventArgs e)
    {
        StopAutofillAndHidePopup();
        if (_authWindow is null)
        {
            ShowAuthWindow(loginMode: _session.SessionState == CoreVaultState.LoggedOut);
        }
    }

    private void OnSwitchAccountRequested(object? sender, bool openLoginMode)
    {
        StopAutofillAndHidePopup();
        ShowAuthWindow(loginMode: openLoginMode);
    }
}
