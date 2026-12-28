using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;
using KagiMio.Desktop.Services.Platform;

namespace KagiMio.Desktop.ViewModels;

public sealed class FrameRateOption(int limit, string label) : ObservableObject
{
    private string _label = label;

    public int Limit { get; } = limit;

    public string Label
    {
        get => _label;
        internal set => SetProperty(ref _label, value);
    }
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly VaultSessionService _session;
    private readonly ISessionGuardService? _sessionGuard;
    private readonly FrameRateOption _followDisplay = new(0, string.Empty);
    private int _displayRefreshRate = 60;

    [ObservableProperty]
    private SettingsGroup _activeGroup = SettingsGroup.General;

    [ObservableProperty]
    private bool _isRecordingShortcut;

    [ObservableProperty]
    private bool _isLicenseOverlayOpen;

    [ObservableProperty]
    private bool _isHelloEnrollPromptOpen;

    [ObservableProperty]
    private string _helloEnrollPassword = string.Empty;

    [ObservableProperty]
    private string? _helloEnrollError;

    [ObservableProperty]
    private bool _isHelloEnrolling;

    [ObservableProperty]
    private string? _statusFeedbackMessage;

    public SettingsViewModel(
        VaultSessionService session,
        LocalizationService loc,
        ISessionGuardService? sessionGuard = null)
    {
        _session = session;
        _sessionGuard = sessionGuard;
        Loc = loc;

        AppVersionText = "v0.9.2";
        CoreVersionText = $"v{session.CoreVersion}";
        RuntimeEnvironmentText = BuildRuntimeEnvironmentText();

        // Sync initial language from persisted config.
        Loc.CurrentLanguage = LocalizationService.NormalizeLanguage(session.Settings.Language);
        RefreshFrameRateOptions();

        _session.Settings.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(AppSettingsModel.VisualStyle):
                    OnPropertyChanged(nameof(VisualStyle));
                    OnPropertyChanged(nameof(IsGorgeousMode));
                    OnPropertyChanged(nameof(IsLauncherMode));
                    OnPropertyChanged(nameof(IsAnyAnimeMode));
                    OnPropertyChanged(nameof(IsFluentMode));
                    OnPropertyChanged(nameof(LightThemeLabel));
                    OnPropertyChanged(nameof(DarkThemeLabel));
                    break;
                case nameof(AppSettingsModel.BackgroundAmbienceOpacity):
                    OnPropertyChanged(nameof(BackgroundAmbienceOpacity));
                    OnPropertyChanged(nameof(BackgroundAmbienceOpacityText));
                    break;
                case nameof(AppSettingsModel.UseCpuRendering):
                    OnPropertyChanged(nameof(UseCpuRendering));
                    OnPropertyChanged(nameof(UseGpuRendering));
                    break;
                case nameof(AppSettingsModel.FrameRateLimit):
                    RefreshFrameRateOptions();
                    OnPropertyChanged(nameof(FrameRateLimit));
                    OnPropertyChanged(nameof(SelectedFrameRateOption));
                    break;
                case nameof(AppSettingsModel.EnableVSync):
                    OnPropertyChanged(nameof(EnableVSync));
                    break;
                case nameof(AppSettingsModel.LauncherPanelOpacity):
                    OnPropertyChanged(nameof(LauncherPanelOpacity));
                    OnPropertyChanged(nameof(LauncherPanelOpacityText));
                    break;
                case nameof(AppSettingsModel.LauncherSceneId):
                    OnPropertyChanged(nameof(LauncherSceneId));
                    OnPropertyChanged(nameof(IsAutoLauncherScene));
                    SyncSceneSelections();
                    break;
                case nameof(AppSettingsModel.ThemePreference):
                    RefreshSceneThumbnails();
                    break;
                case nameof(AppSettingsModel.EnableGorgeousDecorations):
                    OnPropertyChanged(nameof(EnableGorgeousDecorations));
                    break;
                case nameof(AppSettingsModel.EnableMicroAnimations):
                    OnPropertyChanged(nameof(EnableMicroAnimations));
                    break;
                case nameof(AppSettingsModel.ShowMascot):
                    OnPropertyChanged(nameof(ShowMascot));
                    break;
            }
        };

        Loc.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(LocalizationService.CurrentLanguage))
            {
                return;
            }

            RefreshFrameRateOptions();
            OnPropertyChanged(nameof(LicenseNoticeText));
            OnPropertyChanged(nameof(ShortcutDisplayText));
            OnPropertyChanged(nameof(ActiveKdfSummaryText));
            OnPropertyChanged(nameof(LightThemeLabel));
            OnPropertyChanged(nameof(DarkThemeLabel));
            foreach (LauncherSceneOptionItem item in LauncherSceneOptions)
            {
                item.RefreshLocalizedText();
            }
        };

        foreach (LauncherSceneDefinition def in LauncherSceneCatalog.MainSelectableScenes)
        {
            LauncherSceneOptions.Add(new LauncherSceneOptionItem(def, loc, session.Settings.ThemePreference != ThemePreference.Light));
        }
        SyncSceneSelections();
    }

    public event EventHandler<ThemePreference>? ThemePreferenceChanged;

    public event EventHandler<string>? ActionFeedbackRequested;

    public Func<nint>? OwnerWindowHandleProvider { get; set; }

    public LocalizationService Loc { get; }

    public AppSettingsModel Model => _session.Settings;

    public ThemePreference ThemePreference
    {
        get => _session.Settings.ThemePreference;
        set
        {
            if (_session.Settings.ThemePreference != value)
            {
                _session.Settings.ThemePreference = value;
                OnPropertyChanged();
                ThemePreferenceChanged?.Invoke(this, value);
            }
        }
    }

    public string Language
    {
        get => _session.Settings.Language;
        set
        {
            string normalized = LocalizationService.NormalizeLanguage(value);
            if (!string.Equals(_session.Settings.Language, normalized, StringComparison.Ordinal))
            {
                _session.Settings.Language = normalized;
                Loc.CurrentLanguage = normalized;
                OnPropertyChanged();
            }
            else if (!string.Equals(Loc.CurrentLanguage, normalized, StringComparison.Ordinal))
            {
                Loc.CurrentLanguage = normalized;
            }
        }
    }

    public bool ShowMascot
    {
        get => _session.Settings.ShowMascot;
        set => _session.Settings.ShowMascot = value;
    }

    public VisualStyle VisualStyle
    {
        get => _session.Settings.VisualStyle;
        set => _session.Settings.VisualStyle = value;
    }

    public bool IsGorgeousMode => _session.Settings.VisualStyle == VisualStyle.StarlightMio;

    public bool IsLauncherMode => _session.Settings.VisualStyle == VisualStyle.LauncherAstral;

    public bool IsAnyAnimeMode => IsGorgeousMode || IsLauncherMode;

    public bool IsFluentMode => _session.Settings.VisualStyle == VisualStyle.Fluent;

    public bool UseCpuRendering
    {
        get => _session.Settings.UseCpuRendering;
        set => _session.Settings.UseCpuRendering = value;
    }

    // Keep a single preference so existing profiles and the live renderer always agree.
    public bool UseGpuRendering
    {
        get => !UseCpuRendering;
        set => UseCpuRendering = !value;
    }

    public bool SupportsFrameTiming => OperatingSystem.IsWindows();

    public bool EnableVSync
    {
        get => Model.EnableVSync;
        set => Model.EnableVSync = value;
    }

    public int FrameRateLimit
    {
        get => Model.FrameRateLimit;
        set => Model.FrameRateLimit = value;
    }

    public int DisplayRefreshRate
    {
        get => _displayRefreshRate;
        set
        {
            if (SetProperty(ref _displayRefreshRate, value > 0 ? value : 60))
            {
                RefreshFrameRateOptions();
            }
        }
    }

    public ObservableCollection<FrameRateOption> FrameRateOptions { get; } =
    [
        new(60, "60 FPS"), new(90, "90 FPS"), new(120, "120 FPS")
    ];

    public FrameRateOption? SelectedFrameRateOption
    {
        get => FrameRateOptions.FirstOrDefault(option => option.Limit == FrameRateLimit);
        set
        {
            if (value is not null && FrameRateOptions.Contains(value))
            {
                FrameRateLimit = value.Limit;
            }
        }
    }

    private void RefreshFrameRateOptions()
    {
        // Keep a selected follow mode across monitors until the user chooses a fixed cap.
        if (DisplayRefreshRate > 120 || FrameRateLimit == 0)
        {
            _followDisplay.Label = Loc.Format("set.frameRateDisplayFmt", DisplayRefreshRate);
            if (!FrameRateOptions.Contains(_followDisplay))
            {
                FrameRateOptions.Add(_followDisplay);
            }
        }
        else
        {
            FrameRateOptions.Remove(_followDisplay);
        }
    }

    public string LightThemeLabel => _session.Settings.VisualStyle switch
    {
        VisualStyle.LauncherAstral => Loc["set.themeLightCrystal"],
        VisualStyle.StarlightMio => Loc["set.themeLightStarlight"],
        _ => Loc["theme.light"]
    };

    public string DarkThemeLabel => _session.Settings.VisualStyle switch
    {
        VisualStyle.LauncherAstral => Loc["set.themeDarkAstral"],
        VisualStyle.StarlightMio => Loc["set.themeDarkMidnight"],
        _ => Loc["theme.dark"]
    };

    public double BackgroundAmbienceOpacity
    {
        get => _session.Settings.BackgroundAmbienceOpacity;
        set
        {
            double clamped = double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.72;
            if (!_session.Settings.BackgroundAmbienceOpacity.Equals(clamped))
            {
                _session.Settings.BackgroundAmbienceOpacity = clamped;
            }
        }
    }

    public string BackgroundAmbienceOpacityText => $"{(int)Math.Round(BackgroundAmbienceOpacity * 100.0)}%";

    public double LauncherPanelOpacity
    {
        get => _session.Settings.LauncherPanelOpacity;
        set
        {
            double clamped = double.IsFinite(value) ? Math.Clamp(value, 0.25, 0.94) : 0.62;
            if (!_session.Settings.LauncherPanelOpacity.Equals(clamped))
            {
                _session.Settings.LauncherPanelOpacity = clamped;
            }
        }
    }

    public string LauncherPanelOpacityText => $"{(int)Math.Round(LauncherPanelOpacity * 100.0)}%";

    public string LauncherSceneId
    {
        get => _session.Settings.LauncherSceneId;
        set => _session.Settings.LauncherSceneId = LauncherSceneCatalog.NormalizeSceneId(value);
    }

    public bool IsAutoLauncherScene =>
        string.Equals(_session.Settings.LauncherSceneId, LauncherSceneCatalog.AutoSceneId, StringComparison.Ordinal);

    public ObservableCollection<LauncherSceneOptionItem> LauncherSceneOptions { get; } = [];

    public bool EnableGorgeousDecorations
    {
        get => _session.Settings.EnableGorgeousDecorations;
        set => _session.Settings.EnableGorgeousDecorations = value;
    }

    public bool EnableMicroAnimations
    {
        get => _session.Settings.EnableMicroAnimations;
        set => _session.Settings.EnableMicroAnimations = value;
    }

    public bool LaunchAtStartup
    {
        get => _session.Settings.LaunchAtStartup;
        set
        {
            if (_session.Settings.LaunchAtStartup != value)
            {
                if (_session.ApplyLaunchOnStartup(value))
                {
                    OnPropertyChanged();
                }
                else
                {
                    EmitFeedback(Loc["set.startupFailedToast"]);
                    OnPropertyChanged();
                }
            }
        }
    }

    public string LockShortcut
    {
        get => _session.Settings.LockShortcut;
        set
        {
            if (!string.Equals(_session.Settings.LockShortcut, value, StringComparison.Ordinal))
            {
                _session.Settings.LockShortcut = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShortcutDisplayText));
            }
        }
    }

    public string ShortcutDisplayText => IsRecordingShortcut ? Loc["set.hotkeyPrompt"] : LockShortcut;

    public int AutoLockMinutes
    {
        get => _session.Settings.AutoLockMinutes;
        set
        {
            if (_session.Settings.AutoLockMinutes != value)
            {
                _ = _session.ApplyAutoLockMinutesAsync(value);
                OnPropertyChanged();
                EmitFeedback(Loc["set.autoLockSavedToast"]);
            }
        }
    }

    public bool LockOnScreenLock
    {
        get => _session.Settings.LockOnScreenLock;
        set
        {
            if (_session.Settings.LockOnScreenLock != value)
            {
                _session.Settings.LockOnScreenLock = value;
                OnPropertyChanged();
            }
        }
    }

    public bool EnableWindowsHello
    {
        get => _session.IsWindowsHelloEnrolled;
        set
        {
            bool current = EnableWindowsHello;
            if (current == value)
            {
                return;
            }

            if (value)
            {
                // Require explicit inline master password confirmation for real device unlock enrollment.
                HelloEnrollPassword = string.Empty;
                HelloEnrollError = null;
                IsHelloEnrollPromptOpen = true;
                OnPropertyChanged();
            }
            else
            {
                IsHelloEnrollPromptOpen = false;
                HelloEnrollPassword = string.Empty;
                HelloEnrollError = null;
                _ = DisableHelloInternalAsync();
            }
        }
    }

    public int ClipboardClearSeconds
    {
        get => _session.Settings.ClipboardClearSeconds;
        set
        {
            if (_session.Settings.ClipboardClearSeconds != value)
            {
                _session.Settings.ClipboardClearSeconds = value;
                OnPropertyChanged();
            }
        }
    }

    public bool ExcludeClipboardHistory
    {
        get => _session.Settings.ExcludeClipboardHistory;
        set
        {
            if (_session.Settings.ExcludeClipboardHistory != value)
            {
                _session.Settings.ExcludeClipboardHistory = value;
                OnPropertyChanged();
            }
        }
    }

    public bool AutoSync
    {
        get => _session.Settings.AutoSync;
        set
        {
            if (_session.Settings.AutoSync != value)
            {
                _session.Settings.AutoSync = value;
                OnPropertyChanged();
            }
        }
    }

    public string DataDirectoryDisplay => _session.Settings.DataDirectoryDisplay;

    public string ConnectedEmail => _session.CurrentEmail;

    public string ConnectedServerUrl => _session.CurrentServerUrl;

    public string ActiveKdfSummaryText
    {
        get
        {
            var kdf = _session.ActiveKdf;
            if (kdf is null)
            {
                return Loc["set.kdfUnavailable"];
            }

            if (string.Equals(kdf.Algorithm, "argon2id", StringComparison.OrdinalIgnoreCase))
            {
                return Loc.Format(
                    "set.kdfSummaryArgon2Fmt",
                    kdf.MemoryMib ?? 64,
                    kdf.Iterations,
                    kdf.Parallelism ?? 4);
            }

            return Loc.Format(
                "set.kdfSummaryPbkdf2Fmt",
                kdf.Iterations.ToString("N0", CultureInfo.InvariantCulture));
        }
    }

    public string AppVersionText { get; }

    public string CoreVersionText { get; }

    public string RuntimeEnvironmentText { get; }

    public string LicenseNoticeText => Loc["about.licenseBody"];

    public void RefreshConnectionInfo()
    {
        OnPropertyChanged(nameof(ConnectedEmail));
        OnPropertyChanged(nameof(ConnectedServerUrl));
        OnPropertyChanged(nameof(ActiveKdfSummaryText));
        OnPropertyChanged(nameof(DataDirectoryDisplay));
        OnPropertyChanged(nameof(EnableWindowsHello));
    }

    public bool DismissOpenOverlays()
    {
        if (IsLicenseOverlayOpen)
        {
            IsLicenseOverlayOpen = false;
            return true;
        }

        if (IsHelloEnrollPromptOpen)
        {
            CancelHelloEnroll();
            return true;
        }

        return false;
    }

    [RelayCommand]
    private void SelectGroup(SettingsGroup group)
    {
        ActiveGroup = group;
    }

    [RelayCommand]
    private void SetTheme(ThemePreference preference)
    {
        ThemePreference = preference;
    }

    [RelayCommand]
    private void SelectVisualStyle(VisualStyle style)
    {
        VisualStyle = style;
    }

    [RelayCommand]
    private void SelectLauncherScene(string? sceneId)
    {
        LauncherSceneId = LauncherSceneCatalog.NormalizeSceneId(sceneId);
    }

    private void SyncSceneSelections()
    {
        string normalized = LauncherSceneCatalog.NormalizeSceneId(_session.Settings.LauncherSceneId);
        foreach (LauncherSceneOptionItem item in LauncherSceneOptions)
        {
            item.IsSelected = string.Equals(item.Id, normalized, StringComparison.Ordinal);
        }
    }

    private void RefreshSceneThumbnails()
    {
        bool isDark = _session.Settings.ThemePreference != ThemePreference.Light;
        foreach (LauncherSceneOptionItem item in LauncherSceneOptions)
        {
            item.UpdateTheme(isDark);
        }
    }

    [RelayCommand]
    private void BeginRecordShortcut()
    {
        IsRecordingShortcut = true;
    }

    public void RecordShortcut(string keyGesture)
    {
        if (string.IsNullOrWhiteSpace(keyGesture))
        {
            IsRecordingShortcut = false;
            return;
        }

        string candidate = keyGesture.Trim();
        IsRecordingShortcut = false;

        if (_sessionGuard is { IsRunning: true })
        {
            string previous = LockShortcut;
            if (!_sessionGuard.UpdateHotkey(candidate))
            {
                // Restore previous hotkey registration if the new one failed (e.g. OS conflict).
                _ = _sessionGuard.UpdateHotkey(previous);
                EmitFeedback(Loc["set.hotkeyConflict"]);
                return;
            }
        }

        LockShortcut = candidate;
        EmitFeedback(Loc["set.hotkeyUpdated"]);
    }

    public void CancelRecordShortcut()
    {
        IsRecordingShortcut = false;
    }

    [RelayCommand]
    private void ResetShortcut()
    {
        IsRecordingShortcut = false;
        const string defaultShortcut = AppSettingsModel.DefaultLockShortcut;
        if (_sessionGuard is { IsRunning: true } && !_sessionGuard.UpdateHotkey(defaultShortcut))
        {
            EmitFeedback(Loc["set.hotkeyConflict"]);
            return;
        }

        LockShortcut = defaultShortcut;
        EmitFeedback(Loc["set.hotkeyReset"]);
    }

    [RelayCommand]
    private async Task ConfirmHelloEnrollAsync()
    {
        if (IsHelloEnrolling)
        {
            return;
        }

        HelloEnrollError = null;
        if (string.IsNullOrWhiteSpace(HelloEnrollPassword))
        {
            HelloEnrollError = Loc["auth.errEmptyPw"];
            return;
        }

        IsHelloEnrolling = true;
        string password = HelloEnrollPassword;
        HelloEnrollPassword = string.Empty;
        try
        {
            nint ownerHwnd = OwnerWindowHandleProvider?.Invoke() ?? 0;
            var result = await _session.EnableWindowsHelloAsync(password, ownerHwnd);
            if (result.Ok)
            {
                IsHelloEnrollPromptOpen = false;
                OnPropertyChanged(nameof(EnableWindowsHello));
                EmitFeedback(Loc["set.helloEnabledToast"]);
            }
            else
            {
                HelloEnrollError = result.ErrorCode switch
                {
                    "KM-HELLO-UNAVAILABLE" => Loc["set.helloUnavailableToast"],
                    "KM-HELLO-CANCELED" => Loc["auth.errHelloCanceled"],
                    "KM-WRONG-PASSWORD" => Loc["auth.errWrongPassword"],
                    _ => Loc["set.helloFailedToast"]
                };
                OnPropertyChanged(nameof(EnableWindowsHello));
            }
        }
        finally
        {
            IsHelloEnrolling = false;
        }
    }

    [RelayCommand]
    private void CancelHelloEnroll()
    {
        HelloEnrollPassword = string.Empty;
        HelloEnrollError = null;
        IsHelloEnrollPromptOpen = false;
        OnPropertyChanged(nameof(EnableWindowsHello));
    }

    [RelayCommand]
    private void CheckUpdate()
    {
        EmitFeedback(Loc.Format("about.offlineUpdateStatus", AppVersionText));
    }

    [RelayCommand]
    private void OpenDataDirectory()
    {
        OpenDirectoryInExplorer(DataDirectoryDisplay);
        EmitFeedback(Loc["about.openedDataDir"]);
    }

    [RelayCommand]
    private void ViewLogs()
    {
        OpenDirectoryInExplorer(DataDirectoryDisplay);
        EmitFeedback(Loc["about.openedLogs"]);
    }

    [RelayCommand]
    private void OpenRepository()
    {
        IsLicenseOverlayOpen = true;
        EmitFeedback(Loc["about.openedRepo"]);
    }

    [RelayCommand]
    private void ImportData()
    {
        EmitFeedback(Loc["set.importToast"]);
    }

    [RelayCommand]
    private void ExportBackup()
    {
        EmitFeedback(Loc["set.exportToast"]);
    }

    [RelayCommand]
    private void OpenLicenseOverlay()
    {
        IsLicenseOverlayOpen = true;
    }

    [RelayCommand]
    private void CloseLicenseOverlay()
    {
        IsLicenseOverlayOpen = false;
    }

    partial void OnIsRecordingShortcutChanged(bool value)
    {
        OnPropertyChanged(nameof(ShortcutDisplayText));
    }

    private async Task DisableHelloInternalAsync()
    {
        await _session.DisableWindowsHelloAsync();
        OnPropertyChanged(nameof(EnableWindowsHello));
        EmitFeedback(Loc["set.helloDisabledToast"]);
    }

    private static void OpenDirectoryInExplorer(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // Never crash if shell launch is restricted.
        }
    }

    private void EmitFeedback(string message)
    {
        StatusFeedbackMessage = message;
        ActionFeedbackRequested?.Invoke(this, message);
    }

    private static string BuildRuntimeEnvironmentText()
    {
        string os = RuntimeInformation.OSDescription.Trim();
        string arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
        string fx = RuntimeInformation.FrameworkDescription.Trim();
        return $"{os} ({arch}) · {fx}";
    }
}
