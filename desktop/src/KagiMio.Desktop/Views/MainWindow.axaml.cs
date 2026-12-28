using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KagiMio.Desktop.Controls;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.ViewModels;

namespace KagiMio.Desktop.Views;

public sealed partial class MainWindow : Window
{
    private readonly DispatcherTimer _toastTimer;
    private MainWindowViewModel? _subscribedVm;

    public bool HideToTrayOnClose { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        (Application.Current as App)?.TrackDisplay(this);

        _toastTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(2400), DispatcherPriority.Normal, OnToastTimeout);
        PropertyChanged += OnWindowPropertyChanged;
        DataContextChanged += OnDataContextChanged;
        AddHandler(KeyDownEvent, OnGlobalPreviewKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (HideToTrayOnClose && e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
            AccountMenuOverlay.IsVisible = false;
            ScenePickerOverlay.IsVisible = false;
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _toastTimer.Stop();
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribedVm = null;
        }

        base.OnClosed(e);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _subscribedVm = DataContext as MainWindowViewModel;
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged += OnViewModelPropertyChanged;
            SyncVisualStyleClasses();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.ToastMessage)
            && _subscribedVm is not null
            && !string.IsNullOrEmpty(_subscribedVm.ToastMessage))
        {
            _toastTimer.Stop();
            _toastTimer.Start();
            UiMotion.PlayEnter(ToastBanner, offsetY: 12, startOpacity: 0.0, durationMs: 190);
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.ActiveNavSection) && _subscribedVm is not null)
        {
            Control activeView = _subscribedVm.ActiveNavSection switch
            {
                MainNavSection.Generator => GeneratorViewHost,
                MainNavSection.DesktopAutofill => DesktopAutofillViewHost,
                MainNavSection.Settings => SettingsViewHost,
                _ => VaultViewHost
            };
            UiMotion.PlayEnter(activeView, offsetY: 10, startOpacity: 0.15, durationMs: 200);
        }
        else if (e.PropertyName is nameof(MainWindowViewModel.IsGorgeousMode)
                 or nameof(MainWindowViewModel.IsLauncherMode)
                 or nameof(MainWindowViewModel.EnableMicroAnimations))
        {
            SyncVisualStyleClasses();
        }
    }

    private void SyncVisualStyleClasses()
    {
        bool gorgeous = _subscribedVm?.IsGorgeousMode ?? false;
        bool launcher = _subscribedVm?.IsLauncherMode ?? false;
        bool anim = _subscribedVm?.EnableMicroAnimations ?? false;
        Classes.Set("gorgeous", gorgeous);
        Classes.Set("launcher", launcher);
        Classes.Set("mio-anim", (gorgeous || launcher) && anim);
    }

    private void OnToastTimeout(object? sender, EventArgs e)
    {
        _toastTimer.Stop();
        _subscribedVm?.ClearToast();
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty)
        {
            bool isMaximized = WindowState == WindowState.Maximized;
            MaximizeIcon.IsVisible = !isMaximized;
            RestoreIcon.IsVisible = isMaximized;
        }
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnTitleBarDoubleTapped(object? sender, TappedEventArgs e)
    {
        ToggleMaximizeRestore();
    }

    private void OnMinimizeClicked(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaxRestoreClicked(object? sender, RoutedEventArgs e)
    {
        ToggleMaximizeRestore();
    }

    private void OnCloseClicked(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ToggleMaximizeRestore()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnAccountAvatarClicked(object? sender, RoutedEventArgs e)
    {
        ScenePickerOverlay.IsVisible = false;
        bool willOpen = !AccountMenuOverlay.IsVisible;
        AccountMenuOverlay.IsVisible = willOpen;
        if (willOpen)
        {
            UiMotion.PlayEnter(AccountMenuCard, offsetY: 10, startOpacity: 0.0, durationMs: 170);
        }
    }

    private void OnScenePickerClicked(object? sender, RoutedEventArgs e)
    {
        AccountMenuOverlay.IsVisible = false;
        bool willOpen = !ScenePickerOverlay.IsVisible;
        if (willOpen && DataContext is MainWindowViewModel vm)
        {
            foreach (LauncherSceneOptionItem item in vm.LauncherSceneOptions)
            {
                item.EnsureThumbnailLoaded();
            }
        }

        ScenePickerOverlay.IsVisible = willOpen;
        if (willOpen)
        {
            UiMotion.PlayEnter(ScenePickerCard, offsetY: -10, startOpacity: 0.0, durationMs: 180);
        }
    }

    private void OnScenePickerBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        ScenePickerOverlay.IsVisible = false;
    }

    private void OnScenePickerOptionClicked(object? sender, RoutedEventArgs e)
    {
        ScenePickerOverlay.IsVisible = false;
    }

    private void OnOpenSettingsFromScenePicker(object? sender, RoutedEventArgs e)
    {
        ScenePickerOverlay.IsVisible = false;
        if (DataContext is MainWindowViewModel vm)
        {
            vm.ActiveNavSection = MainNavSection.Settings;
            vm.Settings.ActiveGroup = SettingsGroup.General;
        }
    }

    private void OnAccountBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        AccountMenuOverlay.IsVisible = false;
    }

    private void OnAccountMenuItemClicked(object? sender, RoutedEventArgs e)
    {
        AccountMenuOverlay.IsVisible = false;
    }

    private void OnGlobalPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        // Do not hijack key combos while user is recording a new lock shortcut in Settings.
        if (vm.Settings.IsRecordingShortcut)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (ScenePickerOverlay.IsVisible)
            {
                ScenePickerOverlay.IsVisible = false;
                e.Handled = true;
                return;
            }

            if (AccountMenuOverlay.IsVisible)
            {
                AccountMenuOverlay.IsVisible = false;
                e.Handled = true;
                return;
            }

            if (VaultViewHost.DismissOpenPopups())
            {
                e.Handled = true;
                return;
            }

            if (SettingsViewHost.DismissOpenOverlays())
            {
                e.Handled = true;
                return;
            }
        }

        // Ctrl+K -> Switch to Vault and focus globally unique search box.
        if (e.Key == Key.K && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            vm.ActiveNavSection = MainNavSection.Vault;
            Dispatcher.UIThread.Post(() => VaultViewHost.FocusSearchBox(), DispatcherPriority.Input);
            return;
        }

        // Configured Global Lock Shortcut (default Ctrl+Shift+L).
        if (MatchesShortcut(vm.Settings.LockShortcut, e.Key, e.KeyModifiers))
        {
            e.Handled = true;
            vm.LockVaultCommand.Execute(null);
        }
    }

    private static bool MatchesShortcut(string? configured, Key key, KeyModifiers modifiers)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return false;
        }

        var parts = configured.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        var expectedModifiers = KeyModifiers.None;
        string? expectedKeyText = null;

        foreach (string part in parts)
        {
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || part.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                expectedModifiers |= KeyModifiers.Control;
            }
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                expectedModifiers |= KeyModifiers.Shift;
            }
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                expectedModifiers |= KeyModifiers.Alt;
            }
            else if (part.Equals("Win", StringComparison.OrdinalIgnoreCase) || part.Equals("Meta", StringComparison.OrdinalIgnoreCase))
            {
                expectedModifiers |= KeyModifiers.Meta;
            }
            else
            {
                expectedKeyText = part;
            }
        }

        if (expectedModifiers == KeyModifiers.None || modifiers != expectedModifiers || string.IsNullOrEmpty(expectedKeyText))
        {
            return false;
        }

        string actualKey = key.ToString();
        if (actualKey.Length == 2 && actualKey[0] == 'D' && char.IsDigit(actualKey[1]))
        {
            actualKey = actualKey[1].ToString();
        }

        return string.Equals(actualKey, expectedKeyText, StringComparison.OrdinalIgnoreCase);
    }
}
