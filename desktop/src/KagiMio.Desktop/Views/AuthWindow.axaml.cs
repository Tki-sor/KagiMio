using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using KagiMio.Desktop.ViewModels;

namespace KagiMio.Desktop.Views;

public sealed partial class AuthWindow : Window
{
    private const double PureWidth = 420;
    private const double PureMinHeight = 270;
    private const double PureMaxHeight = 620;
    private const double GorgeousWidth = 760;
    private const double GorgeousHeight = 470;
    private const double LauncherWidth = 880;
    private const double LauncherHeight = 520;

    private AuthViewModel? _subscribedVm;
    private Models.VisualStyle? _lastAppliedStyle;

    public AuthWindow()
    {
        InitializeComponent();
        (Application.Current as App)?.TrackDisplay(this);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        UnsubscribeViewModel();

        if (DataContext is AuthViewModel vm)
        {
            _subscribedVm = vm;
            _subscribedVm.PropertyChanged += OnViewModelPropertyChanged;
            ApplyVisualStyleAndSize(recenter: IsVisible);
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (DataContext is AuthViewModel vm)
        {
            vm.OwnerWindowHandleProvider = () => TryGetPlatformHandle()?.Handle ?? 0;
            ApplyVisualStyleAndSize(recenter: true);
            _ = vm.RefreshHelloAvailabilityAsync();
            if (vm.IsUnlockMode)
            {
                UnlockPasswordBox.Focus();
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        UnsubscribeViewModel();
        if (DataContext is AuthViewModel vm)
        {
            vm.OwnerWindowHandleProvider = null;
            vm.ResetSensitiveInputs();
        }

        base.OnClosed(e);
    }

    private void UnsubscribeViewModel()
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribedVm = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AuthViewModel.IsGorgeousMode)
            or nameof(AuthViewModel.IsLauncherMode)
            or nameof(AuthViewModel.IsPureFluentMode)
            or nameof(AuthViewModel.EnableMicroAnimations))
        {
            ApplyVisualStyleAndSize(recenter: IsVisible);
        }
    }

    private void ApplyVisualStyleAndSize(bool recenter)
    {
        if (DataContext is not AuthViewModel vm)
        {
            return;
        }

        bool isGorgeous = vm.IsGorgeousMode;
        bool isLauncher = vm.IsLauncherMode;
        bool enableAnim = vm.EnableMicroAnimations;

        Models.VisualStyle style = isLauncher
            ? Models.VisualStyle.LauncherAstral
            : isGorgeous
                ? Models.VisualStyle.StarlightMio
                : Models.VisualStyle.Fluent;

        Classes.Set("gorgeous", isGorgeous);
        Classes.Set("launcher", isLauncher);
        Classes.Set("mio-anim", enableAnim);

        if (_lastAppliedStyle == style)
        {
            return;
        }

        bool hadPreviousMode = _lastAppliedStyle.HasValue;
        double oldWidth = Bounds.Width > 0 ? Bounds.Width : Width;
        double oldHeight = Bounds.Height > 0 ? Bounds.Height : (Height > 0 ? Height : 380);
        PixelPoint oldPos = Position;
        double scaling = RenderScaling > 0 ? RenderScaling : 1.0;

        _lastAppliedStyle = style;

        double targetWidth;
        double targetHeight;

        if (isLauncher)
        {
            MinHeight = LauncherHeight;
            MaxHeight = LauncherHeight;
            SizeToContent = SizeToContent.Manual;
            Width = LauncherWidth;
            Height = LauncherHeight;
            targetWidth = LauncherWidth;
            targetHeight = LauncherHeight;
        }
        else if (isGorgeous)
        {
            MinHeight = GorgeousHeight;
            MaxHeight = GorgeousHeight;
            SizeToContent = SizeToContent.Manual;
            Width = GorgeousWidth;
            Height = GorgeousHeight;
            targetWidth = GorgeousWidth;
            targetHeight = GorgeousHeight;
        }
        else
        {
            MinHeight = PureMinHeight;
            MaxHeight = PureMaxHeight;
            Width = PureWidth;
            SizeToContent = SizeToContent.Height;
            targetWidth = PureWidth;
            targetHeight = Math.Clamp(Bounds.Height > 0 ? Bounds.Height : 380, PureMinHeight, PureMaxHeight);
        }

        if (recenter && IsVisible && WindowState == WindowState.Normal)
        {
            double centerX = oldPos.X + (oldWidth * scaling * 0.5);
            double centerY = oldPos.Y + (oldHeight * scaling * 0.5);

            var screen = Screens.ScreenFromPoint(new PixelPoint((int)Math.Round(centerX), (int)Math.Round(centerY)))
                ?? Screens.Primary;

            if (!hadPreviousMode && screen is not null)
            {
                var wa = screen.WorkingArea;
                centerX = wa.X + wa.Width * 0.5;
                centerY = wa.Y + wa.Height * 0.5;
            }

            int nextX = (int)Math.Round(centerX - (targetWidth * scaling * 0.5));
            int nextY = (int)Math.Round(centerY - (targetHeight * scaling * 0.5));

            if (screen is not null)
            {
                var wa = screen.WorkingArea;
                int pw = (int)Math.Ceiling(targetWidth * scaling);
                int ph = (int)Math.Ceiling(targetHeight * scaling);
                int maxX = Math.Max(wa.X, wa.X + wa.Width - pw);
                int maxY = Math.Max(wa.Y, wa.Y + wa.Height - ph);
                nextX = Math.Clamp(nextX, wa.X, maxX);
                nextY = Math.Clamp(nextY, wa.Y, maxY);
            }

            Position = new PixelPoint(nextX, nextY);
        }
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnMinimizeClicked(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnCloseClicked(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnUnlockPasswordKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is AuthViewModel vm && vm.UnlockWithPasswordCommand.CanExecute(null))
        {
            e.Handled = true;
            vm.UnlockWithPasswordCommand.Execute(null);
        }
    }

    private void OnLoginSubmitKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is AuthViewModel vm && vm.LoginAndSyncCommand.CanExecute(null))
        {
            e.Handled = true;
            vm.LoginAndSyncCommand.Execute(null);
        }
    }
}
