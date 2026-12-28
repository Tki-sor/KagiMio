using Avalonia;
using Avalonia.Controls;

namespace KagiMio.Desktop.Controls;

public sealed partial class MioSparkleDivider : UserControl
{
    public static readonly StyledProperty<double> SparkleSizeProperty =
        AvaloniaProperty.Register<MioSparkleDivider, double>(nameof(SparkleSize), 12.0);

    static MioSparkleDivider()
    {
        SparkleSizeProperty.Changed.AddClassHandler<MioSparkleDivider>((c, _) => c.ApplyVisuals());
    }

    public MioSparkleDivider()
    {
        InitializeComponent();
        ApplyVisuals();
    }

    public double SparkleSize
    {
        get => GetValue(SparkleSizeProperty);
        set => SetValue(SparkleSizeProperty, value);
    }

    private void ApplyVisuals()
    {
        if (CenterSparkle is not null)
        {
            double size = Math.Max(6.0, SparkleSize);
            CenterSparkle.Width = size;
            CenterSparkle.Height = size;
        }
    }
}
