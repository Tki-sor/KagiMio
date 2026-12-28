using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KagiMio.Desktop.Controls;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.ViewModels;

namespace KagiMio.Desktop.Views;

public sealed partial class VaultView : UserControl
{
    private readonly DispatcherTimer _totpTimer;
    private VaultViewModel? _subscribedVm;

    public VaultView()
    {
        InitializeComponent();
        _totpTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _totpTimer.Tick += OnTotpTick;
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
            {
                UpdateTotpTimer();
            }
        };
    }

    public void FocusSearchBox()
    {
        VaultSearchBox.Focus();
        VaultSearchBox.SelectAll();
    }

    public bool DismissOpenPopups()
    {
        if (MoreActionsOverlay.IsVisible)
        {
            MoreActionsOverlay.IsVisible = false;
            return true;
        }

        if (DataContext is VaultViewModel vm && vm.DismissOpenModals())
        {
            return true;
        }

        return false;
    }

    private void OnMoreActionsClicked(object? sender, RoutedEventArgs e)
    {
        if (MoreActionsOverlay.IsVisible)
        {
            MoreActionsOverlay.IsVisible = false;
            return;
        }

        const double menuWidth = 216;
        Point? anchor = MoreActionsButton.TranslatePoint(
            new Point(MoreActionsButton.Bounds.Width, MoreActionsButton.Bounds.Height + 6),
            VaultRoot);

        if (anchor is Point p)
        {
            double left = Math.Max(8, Math.Min(p.X - menuWidth, VaultRoot.Bounds.Width - menuWidth - 8));
            double top = Math.Max(8, p.Y);
            Canvas.SetLeft(MoreActionsCard, left);
            Canvas.SetTop(MoreActionsCard, top);
        }

        MoreActionsOverlay.IsVisible = true;
        UiMotion.PlayEnter(MoreActionsCard, offsetY: -6, startOpacity: 0.0, durationMs: 145);
    }

    private void OnMoreActionsBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        MoreActionsOverlay.IsVisible = false;
    }

    private void OnMoreMenuItemClicked(object? sender, RoutedEventArgs e)
    {
        MoreActionsOverlay.IsVisible = false;
    }

    private void OnFolderMoreClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Control control
            && control.Tag is VaultFolderTreeNode node
            && DataContext is VaultViewModel vm)
        {
            PositionTreeContextMenu(control);
            vm.OpenFolderContextMenu(node);
            UiMotion.PlayEnter(TreeContextMenuCard, offsetY: -6, startOpacity: 0.0, durationMs: 145);
            e.Handled = true;
        }
    }

    private void OnFolderRowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed
            && sender is Control control
            && control.Tag is VaultFolderTreeNode node
            && DataContext is VaultViewModel vm)
        {
            PositionTreeContextMenuAtPoint(e.GetPosition(VaultRoot));
            vm.OpenFolderContextMenu(node);
            UiMotion.PlayEnter(TreeContextMenuCard, offsetY: -6, startOpacity: 0.0, durationMs: 145);
            e.Handled = true;
        }
    }

    private void OnCollectionMoreClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Control control
            && control.Tag is VaultCollectionTreeNode node
            && DataContext is VaultViewModel vm)
        {
            PositionTreeContextMenu(control);
            vm.OpenCollectionContextMenu(node);
            UiMotion.PlayEnter(TreeContextMenuCard, offsetY: -6, startOpacity: 0.0, durationMs: 145);
            e.Handled = true;
        }
    }

    private void OnCollectionRowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed
            && sender is Control control
            && control.Tag is VaultCollectionTreeNode node
            && DataContext is VaultViewModel vm)
        {
            PositionTreeContextMenuAtPoint(e.GetPosition(VaultRoot));
            vm.OpenCollectionContextMenu(node);
            UiMotion.PlayEnter(TreeContextMenuCard, offsetY: -6, startOpacity: 0.0, durationMs: 145);
            e.Handled = true;
        }
    }

    private void OnTreeContextBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is VaultViewModel vm)
        {
            vm.CloseTreeContextMenuCommand.Execute(null);
        }
    }

    private void PositionTreeContextMenu(Control anchorControl)
    {
        Point? anchor = anchorControl.TranslatePoint(
            new Point(anchorControl.Bounds.Width, anchorControl.Bounds.Height + 4),
            VaultRoot);
        if (anchor is Point p)
        {
            PositionTreeContextMenuAtPoint(new Point(p.X - 18, p.Y));
        }
    }

    private void PositionTreeContextMenuAtPoint(Point targetPoint)
    {
        const double menuWidth = 226;
        const double estimatedHeight = 240;
        double maxLeft = Math.Max(8, VaultRoot.Bounds.Width - menuWidth - 8);
        double maxTop = Math.Max(8, VaultRoot.Bounds.Height - estimatedHeight - 8);
        double left = Math.Clamp(targetPoint.X, 8, maxLeft);
        double top = Math.Clamp(targetPoint.Y, 8, maxTop);
        Canvas.SetLeft(TreeContextMenuCard, left);
        Canvas.SetTop(TreeContextMenuCard, top);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= OnVaultVmPropertyChanged;
            _subscribedVm = null;
        }

        if (DataContext is VaultViewModel vm)
        {
            _subscribedVm = vm;
            _subscribedVm.PropertyChanged += OnVaultVmPropertyChanged;
        }

        UpdateTotpTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= OnVaultVmPropertyChanged;
            _subscribedVm = null;
        }

        _totpTimer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnVaultVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VaultViewModel.ShowSelectedItemTotp))
        {
            // The selection or detail update already refreshed the code in the view model.
            UpdateTotpTimer(refresh: false);
        }

        if (e.PropertyName == nameof(VaultViewModel.SelectedItem) && _subscribedVm?.SelectedItem is not null)
        {
            UiMotion.PlayEnter(DetailPaneScroll, offsetY: 5, startOpacity: 0.55, durationMs: 135);
        }
        else if (e.PropertyName == nameof(VaultViewModel.IsEditorOpen) && _subscribedVm?.IsEditorOpen == true)
        {
            UiMotion.PlayEnter(ItemEditorDrawer, offsetY: 8, startOpacity: 0.2, durationMs: 185);
        }
        else if (e.PropertyName == nameof(VaultViewModel.IsFolderDialogOpen) && _subscribedVm?.IsFolderDialogOpen == true)
        {
            UiMotion.PlayEnter(FolderDialogCard, offsetY: 8, startOpacity: 0.15, durationMs: 170);
        }
        else if (e.PropertyName == nameof(VaultViewModel.IsTransferDialogOpen) && _subscribedVm?.IsTransferDialogOpen == true)
        {
            UiMotion.PlayEnter(TransferWizardCard, offsetY: 8, startOpacity: 0.15, durationMs: 170);
        }
        else if (e.PropertyName == nameof(VaultViewModel.IsCollectionAdminOpen) && _subscribedVm?.IsCollectionAdminOpen == true)
        {
            UiMotion.PlayEnter(CollectionAdminCard, offsetY: 8, startOpacity: 0.15, durationMs: 170);
        }
    }

    private void UpdateTotpTimer(bool refresh = true)
    {
        if (!IsVisible || _subscribedVm?.ShowSelectedItemTotp != true)
        {
            _totpTimer.Stop();
            return;
        }

        if (refresh)
        {
            _subscribedVm.RefreshTotp();
        }
        _totpTimer.Start();
    }

    private void OnTotpTick(object? sender, EventArgs e)
    {
        if (IsEffectivelyVisible && TopLevel.GetTopLevel(this) is not Window { WindowState: WindowState.Minimized })
        {
            _subscribedVm?.RefreshTotp();
        }
    }

    private async void OnCopyUsernameClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is VaultViewModel vm && vm.SelectedItem is not null)
        {
            if (!vm.CopyUsername())
            {
                await CopyFallbackAsync(vm, vm.SelectedItem.Username);
            }
        }
    }

    private async void OnCopyPasswordClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not VaultViewModel vm || vm.SelectedItem is null)
        {
            return;
        }

        if (!vm.SelectedItem.CanViewPassword)
        {
            vm.NotifyToast(vm.Loc["perm.hiddenPwNotice"]);
            return;
        }

        if (vm.CopyPassword())
        {
            return;
        }

        string? secret = vm.RevealedPassword;
        if (string.IsNullOrEmpty(secret))
        {
            bool wasRevealed = vm.IsPasswordRevealed;
            vm.ToggleRevealPasswordCommand.Execute(null);
            secret = vm.RevealedPassword;
            if (!wasRevealed && vm.IsPasswordRevealed)
            {
                vm.ToggleRevealPasswordCommand.Execute(null);
            }
        }

        if (!string.IsNullOrEmpty(secret))
        {
            await CopyFallbackAsync(vm, secret);
        }
    }

    private async void OnCopyTotpClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is VaultViewModel vm && vm.SelectedItem is not null)
        {
            if (!vm.SelectedItem.CanViewPassword)
            {
                vm.NotifyToast(vm.Loc["perm.hiddenPwNotice"]);
                return;
            }

            if (!string.IsNullOrWhiteSpace(vm.CurrentTotpCode) && !vm.CopyTotp())
            {
                await CopyFallbackAsync(vm, vm.CurrentTotpCode);
            }
        }
    }

    private async void OnCopyCardHolderClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is VaultViewModel vm && !string.IsNullOrWhiteSpace(vm.SelectedItem?.CardHolder))
        {
            if (!vm.CopyCardHolder())
            {
                await CopyFallbackAsync(vm, vm.SelectedItem.CardHolder);
            }
        }
    }

    private async void OnCopyCardNumberClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is VaultViewModel vm && vm.SelectedItem is not null)
        {
            if (!vm.SelectedItem.CanViewPassword)
            {
                vm.NotifyToast(vm.Loc["perm.hiddenPwNotice"]);
                return;
            }

            if (!string.IsNullOrWhiteSpace(vm.SelectedItem.CardNumber) && !vm.CopyCardNumber())
            {
                await CopyFallbackAsync(vm, vm.SelectedItem.CardNumber);
            }
        }
    }

    private async void OnCopyCardCvvClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is VaultViewModel vm && vm.SelectedItem is not null)
        {
            if (!vm.SelectedItem.CanViewPassword)
            {
                vm.NotifyToast(vm.Loc["perm.hiddenPwNotice"]);
                return;
            }

            if (!string.IsNullOrWhiteSpace(vm.SelectedItem.CardCvv) && !vm.CopyCardCvv())
            {
                await CopyFallbackAsync(vm, vm.SelectedItem.CardCvv);
            }
        }
    }

    private async void OnCopyUriClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url } && DataContext is VaultViewModel vm && !string.IsNullOrWhiteSpace(url))
        {
            if (!vm.CopyUri(url))
            {
                await CopyFallbackAsync(vm, url);
            }
        }
    }

    private void OnOpenUriClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string raw } && DataContext is VaultViewModel vm)
        {
            if (Uri.TryCreate(raw, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                }
                catch
                {
                    // Ignore shell launch failures in restricted environments.
                }
            }

            vm.NotifyToast(vm.Loc["common.openedLink"]);
        }
    }

    private async Task CopyFallbackAsync(VaultViewModel vm, string text)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
        {
            try
            {
                await clipboard.SetTextAsync(text);
            }
            catch
            {
                // Ignore clipboard contention errors.
            }
        }

        vm.NotifyToast(vm.Loc["common.copied"]);
    }
}
