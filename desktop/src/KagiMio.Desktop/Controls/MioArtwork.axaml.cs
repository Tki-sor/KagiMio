using Avalonia;
using Avalonia.Controls;

namespace KagiMio.Desktop.Controls;

public enum MioArtworkVariant
{
    Watermark,
    Charm
}

public sealed partial class MioArtwork : UserControl
{
    public static readonly StyledProperty<MioArtworkVariant> VariantProperty =
        AvaloniaProperty.Register<MioArtwork, MioArtworkVariant>(nameof(Variant), MioArtworkVariant.Watermark);

    static MioArtwork()
    {
        VariantProperty.Changed.AddClassHandler<MioArtwork>((control, _) => control.UpdateVariantVisual());
    }

    public MioArtwork()
    {
        InitializeComponent();
        UpdateVariantVisual();
    }

    public MioArtworkVariant Variant
    {
        get => GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    private void UpdateVariantVisual()
    {
        if (WatermarkVisual is not null)
        {
            WatermarkVisual.IsVisible = Variant == MioArtworkVariant.Watermark;
        }

        if (CharmVisual is not null)
        {
            CharmVisual.IsVisible = Variant == MioArtworkVariant.Charm;
        }
    }
}
