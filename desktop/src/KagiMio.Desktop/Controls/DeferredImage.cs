using Avalonia;
using KagiMio.Desktop.Services;

namespace KagiMio.Desktop.Controls;

/// <summary>Decodes a fixed bundled illustration only when its panel first needs layout.</summary>
public sealed class DeferredImage : WallpaperImage
{
    private bool _loading;

    public required string AssetUri { get; init; }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (OriginalSource is null && !_loading)
        {
            _ = LoadAsync();
        }

        return base.MeasureOverride(availableSize);
    }

    private async Task LoadAsync()
    {
        _loading = true;
        OriginalSource = await LauncherBitmapCache.Originals.LoadAsync(AssetUri);
        _loading = false;
    }
}
