using Avalonia.Controls;
using Avalonia.Interactivity;
using KagiMio.Desktop.ViewModels;

namespace KagiMio.Desktop.Views;

public sealed partial class GeneratorView : UserControl
{
    public GeneratorView()
    {
        InitializeComponent();
    }

    private async void OnCopyCurrentClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is GeneratorViewModel vm && !string.IsNullOrEmpty(vm.CurrentPassword))
        {
            if (!vm.CopyProtectedPassword(vm.CurrentPassword))
            {
                await CopyFallbackAsync(vm, vm.CurrentPassword);
            }
        }
    }

    private async void OnCopyHistoryClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string value } && DataContext is GeneratorViewModel vm && !string.IsNullOrEmpty(value))
        {
            if (!vm.CopyProtectedPassword(value))
            {
                await CopyFallbackAsync(vm, value);
            }
        }
    }

    private async Task CopyFallbackAsync(GeneratorViewModel vm, string text)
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
                // Ignore transient clipboard lock errors.
            }
        }

        vm.NotifyToast(vm.Loc["common.copied"]);
    }
}
