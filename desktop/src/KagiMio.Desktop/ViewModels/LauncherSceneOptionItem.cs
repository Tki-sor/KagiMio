using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;

namespace KagiMio.Desktop.ViewModels;

public sealed partial class LauncherSceneOptionItem : ObservableObject
{
    private readonly LocalizationService _loc;
    private bool _isDarkPreview = true;
    private string? _requestedUri;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private Bitmap? _thumbnail;

    public LauncherSceneOptionItem(LauncherSceneDefinition definition, LocalizationService loc, bool isDarkPreview = true, bool loadThumbnailImmediately = false)
    {
        Definition = definition;
        _loc = loc;
        _isDarkPreview = isDarkPreview;
        if (loadThumbnailImmediately)
        {
            RefreshThumbnail();
        }
    }

    public void EnsureThumbnailLoaded()
    {
        if (_requestedUri is null)
        {
            RefreshThumbnail();
        }
    }

    public LauncherSceneDefinition Definition { get; }

    public string Id => Definition.Id;

    public string Title => _loc[Definition.TitleKey];

    public string Description => _loc[Definition.DescKey];

    public bool HasDedicatedAsset => Definition.HasAnyDedicatedAsset;

    public string StatusBadgeText => HasDedicatedAsset
        ? _loc["scene.dedicatedBadge"]
        : _loc["scene.pendingBadge"];

    public void UpdateTheme(bool isDarkPreview)
    {
        if (_isDarkPreview != isDarkPreview)
        {
            _isDarkPreview = isDarkPreview;
            if (_requestedUri is not null || Thumbnail is not null)
            {
                RefreshThumbnail();
            }
        }
    }

    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(StatusBadgeText));
    }

    private void RefreshThumbnail()
    {
        string uri = Definition.ResolvePreviewThumbnailUri(_isDarkPreview);
        if (_requestedUri != uri)
        {
            _requestedUri = uri;
            _ = LoadThumbnailAsync(uri);
        }
    }

    private async Task LoadThumbnailAsync(string uri)
    {
        var image = await LauncherBitmapCache.Thumbnails.LoadAsync(uri);
        if (_requestedUri != uri)
        {
            return;
        }

        if (image is null)
        {
            _requestedUri = null;
        }
        else
        {
            Thumbnail = image;
        }
    }
}
