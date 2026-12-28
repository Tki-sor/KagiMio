using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using KagiMio.Desktop.Controls;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.ViewModels;

namespace KagiMio.Desktop.Views;

public sealed partial class SettingsView : UserControl
{
    private SettingsViewModel? _subscribedVm;

    public SettingsView()
    {
        InitializeComponent();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
            {
                LoadVisibleThumbnails();
            }
        };
    }

    public bool DismissOpenOverlays()
    {
        return DataContext is SettingsViewModel vm && vm.DismissOpenOverlays();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= OnSettingsVmPropertyChanged;
            _subscribedVm = null;
        }

        if (DataContext is SettingsViewModel vm)
        {
            _subscribedVm = vm;
            _subscribedVm.PropertyChanged += OnSettingsVmPropertyChanged;
            vm.OwnerWindowHandleProvider = () => TopLevel.GetTopLevel(this)?.TryGetPlatformHandle()?.Handle ?? 0;
            LoadVisibleThumbnails();
        }
    }

    private void LoadVisibleThumbnails()
    {
        if (!IsVisible || _subscribedVm is not { IsLauncherMode: true, ActiveGroup: SettingsGroup.General } vm)
        {
            return;
        }

        foreach (var item in vm.LauncherSceneOptions)
        {
            item.EnsureThumbnailLoaded();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= OnSettingsVmPropertyChanged;
            _subscribedVm = null;
        }

        if (DataContext is SettingsViewModel vm)
        {
            vm.OwnerWindowHandleProvider = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void OnSettingsVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SettingsViewModel.IsLauncherMode) or nameof(SettingsViewModel.ActiveGroup))
        {
            LoadVisibleThumbnails();
        }

        if (e.PropertyName == nameof(SettingsViewModel.ActiveGroup) && _subscribedVm is not null)
        {
            Control panel = _subscribedVm.ActiveGroup switch
            {
                SettingsGroup.Security => GroupSecurityPanel,
                SettingsGroup.Sync => GroupSyncPanel,
                SettingsGroup.About => GroupAboutPanel,
                _ => GroupGeneralPanel
            };
            UiMotion.PlayEnter(panel, offsetY: 8, startOpacity: 0.15, durationMs: 180);
        }
    }

    private void OnHelloEnrollPasswordKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is SettingsViewModel vm && vm.ConfirmHelloEnrollCommand.CanExecute(null))
        {
            e.Handled = true;
            vm.ConfirmHelloEnrollCommand.Execute(null);
        }
        else if (e.Key == Key.Escape && DataContext is SettingsViewModel vmEsc)
        {
            e.Handled = true;
            vmEsc.CancelHelloEnrollCommand.Execute(null);
        }
    }

    private void OnHotkeyRecorderKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm || !vm.IsRecordingShortcut)
        {
            return;
        }

        e.Handled = true;

        if (e.Key == Key.Escape)
        {
            vm.CancelRecordShortcut();
            return;
        }

        if (IsModifierOnlyKey(e.Key))
        {
            return;
        }

        var parts = new List<string>(4);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Meta))
        {
            parts.Add("Win");
        }

        // Require at least one modifier key for a global lock shortcut.
        if (parts.Count == 0)
        {
            return;
        }

        parts.Add(FormatKeyName(e.Key));
        vm.RecordShortcut(string.Join('+', parts));
    }

    private void OnHotkeyRecorderLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm && vm.IsRecordingShortcut)
        {
            vm.CancelRecordShortcut();
        }
    }

    private static bool IsModifierOnlyKey(Key key)
    {
        return key is Key.LeftCtrl or Key.RightCtrl
            or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin;
    }

    private static string FormatKeyName(Key key)
    {
        string raw = key.ToString();
        if (raw.Length == 2 && raw[0] == 'D' && char.IsDigit(raw[1]))
        {
            return raw[1].ToString();
        }

        return raw;
    }
}
