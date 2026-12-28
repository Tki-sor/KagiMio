using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using KagiMio.Desktop.Controls;
using KagiMio.Desktop.Models;

namespace KagiMio.Desktop.Views;

public sealed partial class TrayMenuWindow : Window
{
    private Action? _onOpen;
    private Action? _onLock;
    private Action? _onExit;

    public TrayMenuWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) => Hide();
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
    }

    public void ShowAtCursor(
        int cursorScreenX,
        int cursorScreenY,
        VisualStyle visualStyle,
        string openText,
        string lockText,
        string exitText,
        bool canLock,
        Action onOpen,
        Action onLock,
        Action onExit)
    {
        _onOpen = onOpen;
        _onLock = onLock;
        _onExit = onExit;

        bool isGorgeous = visualStyle == VisualStyle.StarlightMio;
        bool isLauncher = visualStyle == VisualStyle.LauncherAstral;

        Classes.Set("gorgeous", isGorgeous);
        Classes.Set("launcher", isLauncher);

        LauncherTintLayer.IsVisible = isLauncher;
        LauncherEdge.IsVisible = isLauncher;
        GorgeousEdge.IsVisible = isGorgeous;
        SparkleGlyph.IsVisible = isLauncher || isGorgeous;

        OpenLabel.Text = openText;
        LockLabel.Text = lockText;
        ExitLabel.Text = exitText;
        LockButton.IsEnabled = canLock;
        LockButton.Opacity = canLock ? 1.0 : 0.45;

        double scaling = RenderScaling > 0 ? RenderScaling : 1.0;
        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();
        double widthPx = Math.Max(200, Bounds.Width) * scaling;
        double heightPx = Math.Max(150, Bounds.Height) * scaling;

        var screen = Screens.ScreenFromPoint(new PixelPoint(cursorScreenX, cursorScreenY)) ?? Screens.Primary;
        int x = cursorScreenX;
        int y = cursorScreenY - (int)Math.Ceiling(heightPx);

        if (screen is not null)
        {
            var wa = screen.WorkingArea;
            if (x + widthPx > wa.X + wa.Width)
            {
                x = (int)Math.Floor(wa.X + wa.Width - widthPx);
            }

            if (x < wa.X)
            {
                x = wa.X;
            }

            if (y < wa.Y)
            {
                y = cursorScreenY;
            }

            if (y + heightPx > wa.Y + wa.Height)
            {
                y = (int)Math.Floor(wa.Y + wa.Height - heightPx);
            }
        }

        Position = new PixelPoint(x, y);
        Activate();
        Focus();
        UiMotion.PlayEnter(RootCard, offsetY: 8, startOpacity: 0.0, durationMs: 145);
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Hide();
        }
    }

    private void OnOpenClicked(object? sender, RoutedEventArgs e)
    {
        Hide();
        _onOpen?.Invoke();
    }

    private void OnLockClicked(object? sender, RoutedEventArgs e)
    {
        Hide();
        _onLock?.Invoke();
    }

    private void OnExitClicked(object? sender, RoutedEventArgs e)
    {
        Hide();
        _onExit?.Invoke();
    }
}
