using Avalonia;
using Avalonia.Controls;

namespace KagiMio.Desktop.Controls;

public sealed partial class MioCornerFiligree : UserControl
{
    public static readonly StyledProperty<double> CornerSizeProperty =
        AvaloniaProperty.Register<MioCornerFiligree, double>(nameof(CornerSize), 22.0);

    public static readonly StyledProperty<Thickness> CornerMarginProperty =
        AvaloniaProperty.Register<MioCornerFiligree, Thickness>(nameof(CornerMargin), new Thickness(6));

    public static readonly StyledProperty<bool> ShowSparklesProperty =
        AvaloniaProperty.Register<MioCornerFiligree, bool>(nameof(ShowSparkles), true);

    static MioCornerFiligree()
    {
        CornerSizeProperty.Changed.AddClassHandler<MioCornerFiligree>((c, _) => c.ApplyLayout());
        CornerMarginProperty.Changed.AddClassHandler<MioCornerFiligree>((c, _) => c.ApplyLayout());
        ShowSparklesProperty.Changed.AddClassHandler<MioCornerFiligree>((c, _) => c.ApplyLayout());
    }

    public MioCornerFiligree()
    {
        InitializeComponent();
        ApplyLayout();
    }

    public double CornerSize
    {
        get => GetValue(CornerSizeProperty);
        set => SetValue(CornerSizeProperty, value);
    }

    public Thickness CornerMargin
    {
        get => GetValue(CornerMarginProperty);
        set => SetValue(CornerMarginProperty, value);
    }

    public bool ShowSparkles
    {
        get => GetValue(ShowSparklesProperty);
        set => SetValue(ShowSparklesProperty, value);
    }

    private void ApplyLayout()
    {
        if (RootGrid is not null)
        {
            RootGrid.Margin = CornerMargin;
        }

        double size = Math.Max(8.0, CornerSize);
        SetCornerSize(TopLeftCorner, size);
        SetCornerSize(TopRightCorner, size);
        SetCornerSize(BottomLeftCorner, size);
        SetCornerSize(BottomRightCorner, size);

        bool showSparkles = ShowSparkles;
        if (SparkleTL is not null) SparkleTL.IsVisible = showSparkles;
        if (SparkleTR is not null) SparkleTR.IsVisible = showSparkles;
        if (SparkleBL is not null) SparkleBL.IsVisible = showSparkles;
        if (SparkleBR is not null) SparkleBR.IsVisible = showSparkles;
    }

    private static void SetCornerSize(Control? corner, double size)
    {
        if (corner is not null)
        {
            corner.Width = size;
            corner.Height = size;
        }
    }
}
