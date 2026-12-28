using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace KagiMio.Desktop.Services;

/// <summary>
/// Shares in-flight decodes and finished images for the fixed, bundled scene catalog.
/// Separate queues keep a batch of preview requests from blocking the active wallpaper.
/// </summary>
internal sealed class LauncherBitmapCache(int? decodeWidth, bool newestFirst = false)
{
    public static LauncherBitmapCache Backgrounds { get; } = new(1600, newestFirst: true);
    public static LauncherBitmapCache Thumbnails { get; } = new(400);
    public static LauncherBitmapCache Originals { get; } = new(null);

    private readonly Dictionary<string, TaskCompletionSource<Bitmap?>> _images = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _pending = new();
    private bool _running;

    public Task<Bitmap?> LoadAsync(string assetUri)
    {
        lock (_images)
        {
            if (!_images.TryGetValue(assetUri, out var request))
            {
                request = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _images.Add(assetUri, request);
                _pending.AddLast(assetUri);
                if (!_running)
                {
                    _running = true;
                    _ = Task.Run(DecodePending);
                }
            }
            else if (newestFirst && !request.Task.IsCompleted && _pending.Remove(assetUri))
            {
                // A rapid switch back to a queued wallpaper promotes that existing request.
                _pending.AddLast(assetUri);
            }

            return request.Task;
        }
    }

    private void DecodePending()
    {
        while (true)
        {
            string assetUri;
            TaskCompletionSource<Bitmap?> request;
            lock (_images)
            {
                var next = newestFirst ? _pending.Last : _pending.First;
                if (next is null)
                {
                    _running = false;
                    return;
                }

                _pending.Remove(next);
                assetUri = next.Value;
                request = _images[assetUri];
            }

            Bitmap? bitmap;
            try
            {
                using var stream = AssetLoader.Open(new Uri(assetUri, UriKind.Absolute));
                bitmap = decodeWidth is int width ? Bitmap.DecodeToWidth(stream, width) : new Bitmap(stream);
            }
            catch (Exception error)
            {
                // Keep the current image on failure. A future visit may retry the resource.
                lock (_images)
                {
                    _images.Remove(assetUri);
                }

                System.Diagnostics.Debug.WriteLine($"Unable to load scene {assetUri}: {error.Message}");
                bitmap = null;
            }

            request.SetResult(bitmap);
        }
    }
}
