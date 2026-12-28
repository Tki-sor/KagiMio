using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services.Autofill;
using KagiMio.Desktop.ViewModels;

namespace KagiMio.Desktop.Views;

public sealed partial class AutofillPopupWindow : Window
{
    public AutofillPopupWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnPopupKeyDown, RoutingStrategies.Tunnel);
    }

    public bool IsStandalonePreview { get; set; }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (!IsStandalonePreview)
        {
            nint hwnd = TryGetPlatformHandle()?.Handle ?? 0;
            if (hwnd != 0)
            {
                WindowsPopupHelper.ApplyNoActivateStyle(hwnd);
            }
        }
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (IsStandalonePreview && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnCandidateClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: AutofillCandidateModel candidate } && DataContext is AutofillPopupViewModel vm)
        {
            vm.SelectCandidateCommand.Execute(candidate);
        }
    }

    private void OnSuggestedCandidateClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: AutofillCandidateModel candidate } && DataContext is AutofillPopupViewModel vm)
        {
            vm.BindSuggestedCandidateCommand.Execute(candidate);
        }
    }

    private void OnPopupKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not AutofillPopupViewModel vm)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Up:
                e.Handled = true;
                vm.MoveUpCommand.Execute(null);
                break;

            case Key.Down:
                e.Handled = true;
                vm.MoveDownCommand.Execute(null);
                break;

            case Key.Enter:
                e.Handled = true;
                vm.ConfirmSelectionCommand.Execute(null);
                break;

            case Key.Escape:
                e.Handled = true;
                vm.CancelCommand.Execute(null);
                if (IsStandalonePreview)
                {
                    Close();
                }
                else
                {
                    Hide();
                }

                break;
        }
    }
}
