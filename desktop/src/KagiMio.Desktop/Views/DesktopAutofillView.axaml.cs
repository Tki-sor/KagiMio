using Avalonia.Controls;
using Avalonia.Interactivity;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.ViewModels;

namespace KagiMio.Desktop.Views;

public sealed partial class DesktopAutofillView : UserControl
{
    public DesktopAutofillView()
    {
        InitializeComponent();
    }

    private void OnAppRowClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DesktopAppRuleModel app } && DataContext is DesktopAutofillViewModel vm)
        {
            vm.SelectedApp = app;
        }
    }
}
