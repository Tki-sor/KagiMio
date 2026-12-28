using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace KagiMio.Desktop.Controls;

public sealed partial class MioStatusArt : UserControl
{
    public static readonly StyledProperty<IImage?> SourceProperty =
        AvaloniaProperty.Register<MioStatusArt, IImage?>(nameof(Source));

    public static readonly StyledProperty<double> ArtworkWidthProperty =
        AvaloniaProperty.Register<MioStatusArt, double>(nameof(ArtworkWidth), 132.0);

    public static readonly StyledProperty<double> ArtworkHeightProperty =
        AvaloniaProperty.Register<MioStatusArt, double>(nameof(ArtworkHeight), 132.0);

    public static readonly StyledProperty<bool> ShowDecorationsProperty =
        AvaloniaProperty.Register<MioStatusArt, bool>(nameof(ShowDecorations), true);

    public static readonly StyledProperty<bool> EnableAnimationsProperty =
        AvaloniaProperty.Register<MioStatusArt, bool>(nameof(EnableAnimations), true);

    static MioStatusArt()
    {
        SourceProperty.Changed.AddClassHandler<MioStatusArt>((c, _) => c.ApplyVisuals());
        ArtworkWidthProperty.Changed.AddClassHandler<MioStatusArt>((c, _) => c.ApplyVisuals());
        ArtworkHeightProperty.Changed.AddClassHandler<MioStatusArt>((c, _) => c.ApplyVisuals());
        ShowDecorationsProperty.Changed.AddClassHandler<MioStatusArt>((c, _) => c.ApplyVisuals());
        EnableAnimationsProperty.Changed.AddClassHandler<MioStatusArt>((c, _) => c.ApplyVisuals());
    }

    public MioStatusArt()
    {
        InitializeComponent();
        ApplyVisuals();
    }

    public IImage? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public double ArtworkWidth
    {
        get => GetValue(ArtworkWidthProperty);
        set => SetValue(ArtworkWidthProperty, value);
    }

    public double ArtworkHeight
    {
        get => GetValue(ArtworkHeightProperty);
        set => SetValue(ArtworkHeightProperty, value);
    }

    public bool ShowDecorations
    {
        get => GetValue(ShowDecorationsProperty);
        set => SetValue(ShowDecorationsProperty, value);
    }

    public bool EnableAnimations
    {
        get => GetValue(EnableAnimationsProperty);
        set => SetValue(EnableAnimationsProperty, value);
    }

    private void ApplyVisuals()
    {
        if (ArtworkImage is not null)
        {
            ArtworkImage.Source = Source;
            ArtworkImage.Width = Math.Max(0.0, ArtworkWidth);
            ArtworkImage.Height = Math.Max(0.0, ArtworkHeight);
        }

        if (DecorationsLayer is not null)
        {
            DecorationsLayer.IsVisible = ShowDecorations;
            double haloSize = Math.Max(ArtworkWidth, ArtworkHeight) + 48.0;
            DecorationsLayer.RenderTransform = haloSize > 0
                ? new ScaleTransform(haloSize / 180.0, haloSize / 180.0)
                : null;
        }

        if (RootHost is not null)
        {
            RootHost.Classes.Set("mio-anim", EnableAnimations);
        }
    }
}
