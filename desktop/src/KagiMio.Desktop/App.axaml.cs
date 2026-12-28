using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;
using KagiMio.Desktop.Services.Autofill;
using KagiMio.Desktop.Services.Platform;
using KagiMio.Desktop.ViewModels;
using KagiMio.Rendering;
using Avalonia.Threading;

namespace KagiMio.Desktop;

public sealed partial class App : Application
{
    private WindowCoordinator? _windowCoordinator;

    public StartupWindowMode StartupMode { get; set; } = StartupWindowMode.Auth;
    internal (LocalConfigStore Store, DesktopConfigData Data)? StartupConfig { get; set; }
    internal RenderMode Renderer { get; init; } = new(true);
    public bool IsCpuRendering => Renderer.UseCpu;
    internal event Action? RenderModeChanged;

    public LocalizationService? Localization { get; private set; }

    public VaultSessionService? Session { get; private set; }

    public AuthViewModel? AuthViewModel { get; private set; }

    public MainWindowViewModel? MainWindowViewModel { get; private set; }

    public AutofillPopupViewModel? AutofillPopupViewModel { get; private set; }

    public WindowCoordinator? WindowCoordinator => _windowCoordinator;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var loc = new LocalizationService();
        var matchingEngine = new MatchingRuleEngine();
        var passwordGenerator = new PasswordGeneratorService();
        var totpService = new TotpService();
        var session = StartupConfig is { } initial
            ? new VaultSessionService(matchingEngine, totpService, initial.Store, initial.Data)
            : new VaultSessionService(matchingEngine, totpService);
        StartupConfig = null;
        Renderer.UseCpu = session.Settings.UseCpuRendering;
        session.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(AppSettingsModel.UseCpuRendering)) return;
            Renderer.UseCpu = session.Settings.UseCpuRendering;
            RenderModeChanged?.Invoke();
        };
        Renderer.GpuUnavailable += () => Dispatcher.UIThread.Post(() =>
        {
            if (!Renderer.UseCpu || session.Settings.UseCpuRendering) return;
            session.Settings.UseCpuRendering = true;
            MainWindowViewModel?.ShowToast(loc["set.gpuUnavailable"]);
        });

        ISessionGuardService? sessionGuard = OperatingSystem.IsWindows()
            ? new WindowsSessionGuardService()
            : null;
        IDesktopAutofillService autofillService = OperatingSystem.IsWindows()
            ? new WindowsDesktopAutofillService(matchingEngine)
            : new NullDesktopAutofillService();

        var authVm = new AuthViewModel(session, loc);
        var vaultVm = new VaultViewModel(session, matchingEngine, passwordGenerator, totpService, loc);
        var generatorVm = new GeneratorViewModel(passwordGenerator, loc, session.ProtectedClipboard, session.Settings);
        var autofillVm = new DesktopAutofillViewModel(session, matchingEngine, loc);
        var settingsVm = new SettingsViewModel(session, loc, sessionGuard);
        void ApplyFramePacing() => Renderer.SetFramePacing(session.Settings.FrameRateLimit,
            settingsVm.DisplayRefreshRate, session.Settings.EnableVSync);
        ApplyFramePacing();
        session.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettingsModel.FrameRateLimit) or nameof(AppSettingsModel.EnableVSync))
                ApplyFramePacing();
        };
        settingsVm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.DisplayRefreshRate)) ApplyFramePacing();
        };
        var mainVm = new MainWindowViewModel(session, loc, vaultVm, generatorVm, autofillVm, settingsVm);
        var popupVm = new AutofillPopupViewModel(loc, StartupMode == StartupWindowMode.PreviewPopupDark);

        settingsVm.ThemePreferenceChanged += (_, pref) => ApplyThemePreference(pref);

        Localization = loc;
        Session = session;
        AuthViewModel = authVm;
        MainWindowViewModel = mainVm;
        AutofillPopupViewModel = popupVm;

        // Apply persisted theme preference immediately (unless overridden by standalone popup preview).
        ApplyThemePreference(session.Settings.ThemePreference);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (StartupMode == StartupWindowMode.PreviewPopupLight)
            {
                ApplyThemePreference(ThemePreference.Light);
            }
            else if (StartupMode == StartupWindowMode.PreviewPopupDark)
            {
                ApplyThemePreference(ThemePreference.Dark);
            }

            _windowCoordinator = new WindowCoordinator(
                desktop,
                session,
                matchingEngine,
                loc,
                authVm,
                mainVm,
                popupVm,
                sessionGuard,
                autofillService);

            // Explicit tray exits can bypass ShutdownRequested. Flush pending preferences
            // when the lifetime actually exits, including after the last preview closes.
            desktop.Exit += (_, _) =>
            {
                _windowCoordinator?.Dispose();
                session.Dispose();
            };

            _windowCoordinator.Start(StartupMode);
        }

        base.OnFrameworkInitializationCompleted();
    }

    public void ApplyThemePreference(ThemePreference preference)
    {
        RequestedThemeVariant = preference switch
        {
            ThemePreference.Light => ThemeVariant.Light,
            ThemePreference.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
    }

    internal void TrackDisplay(Window window)
    {
        if (!OperatingSystem.IsWindows() || MainWindowViewModel?.Settings is not { } settings) return;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        void ReadDisplay(object? sender, EventArgs e)
        {
            timer.Stop();
            if (window.IsVisible && window.WindowState != WindowState.Minimized)
                settings.DisplayRefreshRate = DisplayRefreshRate.Read(window);
        }
        void ScheduleRead(object? sender, EventArgs e)
        {
            timer.Stop();
            timer.Start();
        }

        timer.Tick += ReadDisplay;
        window.Opened += ReadDisplay;
        window.Activated += ReadDisplay;
        window.PositionChanged += ScheduleRead;
        window.SizeChanged += ScheduleRead;
        window.Screens.Changed += ScheduleRead;
        window.Closed += (_, _) =>
        {
            timer.Stop();
            window.Screens.Changed -= ScheduleRead;
        };
    }
}
