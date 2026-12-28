using CommunityToolkit.Mvvm.ComponentModel;

namespace KagiMio.Desktop.Models;

public sealed partial class AppSettingsModel : ObservableObject
{
    public const string DefaultLockShortcut = "Ctrl+Shift+L";
    public const VisualStyle DefaultVisualStyle = VisualStyle.Fluent;
    public const bool DefaultUseCpuRendering = true;
    public const int DefaultFrameRateLimit = 60;

    [ObservableProperty]
    private ThemePreference _themePreference = ThemePreference.System;

    [ObservableProperty]
    private VisualStyle _visualStyle = DefaultVisualStyle;

    [ObservableProperty]
    private bool _useCpuRendering = DefaultUseCpuRendering;

    private int _frameRateLimit = DefaultFrameRateLimit;

    // Zero follows the active display. Persist the choice, never the measured refresh rate.
    public int FrameRateLimit
    {
        get => _frameRateLimit;
        set => SetProperty(ref _frameRateLimit, NormalizeFrameRateLimit(value));
    }

    public static int NormalizeFrameRateLimit(int value) =>
        value is 0 or 60 or 90 or 120 ? value : DefaultFrameRateLimit;

    [ObservableProperty]
    private bool _enableVSync;

    [ObservableProperty]
    private double _backgroundAmbienceOpacity = 0.72;

    [ObservableProperty]
    private double _launcherPanelOpacity = 0.62;

    [ObservableProperty]
    private string _launcherSceneId = LauncherSceneCatalog.AutoSceneId;

    [ObservableProperty]
    private bool _enableGorgeousDecorations = true;

    [ObservableProperty]
    private bool _enableMicroAnimations = true;

    [ObservableProperty]
    private string _language = "zh-CN";

    partial void OnLauncherSceneIdChanged(string value)
    {
        string normalized = LauncherSceneCatalog.NormalizeSceneId(value);
        if (!string.Equals(value, normalized, StringComparison.Ordinal))
        {
            LauncherSceneId = normalized;
        }
    }

    partial void OnBackgroundAmbienceOpacityChanged(double value)
    {
        double clamped = double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.72;
        if (!value.Equals(clamped))
        {
            BackgroundAmbienceOpacity = clamped;
        }
    }

    partial void OnLauncherPanelOpacityChanged(double value)
    {
        double clamped = double.IsFinite(value) ? Math.Clamp(value, 0.25, 0.94) : 0.62;
        if (!value.Equals(clamped))
        {
            LauncherPanelOpacity = clamped;
        }
    }

    [ObservableProperty]
    private bool _showMascot = true;

    [ObservableProperty]
    private bool _launchAtStartup = true;

    [ObservableProperty]
    private string _lockShortcut = DefaultLockShortcut;

    [ObservableProperty]
    private int _autoLockMinutes = 15;

    [ObservableProperty]
    private bool _lockOnScreenLock = true;

    [ObservableProperty]
    private bool _enableWindowsHello = true;

    [ObservableProperty]
    private int _clipboardClearSeconds = 30;

    [ObservableProperty]
    private bool _excludeClipboardHistory = true;

    [ObservableProperty]
    private bool _autoSync = true;

    [ObservableProperty]
    private bool _enableDesktopAutofill = true;

    [ObservableProperty]
    private string _dataDirectoryDisplay = string.Empty;
}
