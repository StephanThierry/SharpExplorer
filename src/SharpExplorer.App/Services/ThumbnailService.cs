using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SharpExplorer.Core.Cache;

namespace SharpExplorer.App.Services;

/// <summary>
/// Non-blocking, NativeAOT-safe image thumbnail loader backed by `ThumbnailCache`
/// (in-memory LRU + persistent FNV-1a disk cache in `%LocalAppData%\SharpExplorer\thumbs`).
/// Uses two progressive decode tiers (`240px` standard, `720px` high-res) so zooming the
/// Large Icon Grid up to 3.5x stays crisp with zero flicker.
/// </summary>
public sealed class ThumbnailService : IDisposable
{
    public const int StandardWidthPx = 240;
    public const int HighResWidthPx = 720;
    private const int MaxBitmaps = 320;
    private const long MaxSourceFileBytes = 64L * 1024 * 1024;

    private readonly ThumbnailCache _cache;
    private readonly VideoPreviewService? _videoPreview;
    private readonly SemaphoreSlim _limiter;
    private readonly Dictionary<ulong, LinkedListNode<BitmapEntry>> _bitmaps = [];
    private readonly LinkedList<BitmapEntry> _lru = new();
    private readonly HashSet<ulong> _inFlight = [];
    private readonly HashSet<ulong> _failed = [];

    private CancellationTokenSource _cts = new();
    private bool _disposed;

    private sealed record BitmapEntry(ulong Key, Bitmap Bitmap);

    public ThumbnailService(VideoPreviewService? videoPreview = null)
    {
        _videoPreview = videoPreview;
        string? diskDir = null;
        try
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localApp))
                diskDir = Path.Combine(localApp, "SharpExplorer", "thumbs");
        }
        catch
        {
            diskDir = null;
        }

        _cache = new ThumbnailCache(maxMemoryBytes: 64L * 1024 * 1024, diskCacheDir: diskDir);
        _limiter = new SemaphoreSlim(Math.Clamp(Environment.ProcessorCount / 2, 2, 4));
    }

    public void CancelPending()
    {
        if (_disposed) return;
        var prev = _cts;
        _cts = new CancellationTokenSource();
        prev.Cancel();
        prev.Dispose();
        _inFlight.Clear();
    }

    /// <summary>
    /// UI-thread lookup: returns the best cached bitmap immediately if available (using the
    /// `240px` standard preview as a progressive placeholder while a `720px` version decodes).
    /// </summary>
    public bool TryGetOrRequest(
        string fullPath,
        long modifiedUtcTicks,
        int requestedWidthPx,
        Action onReady,
        out Bitmap? bitmap)
    {
        bitmap = null;
        if (_disposed || string.IsNullOrWhiteSpace(fullPath))
            return false;

        int targetWidth = requestedWidthPx > StandardWidthPx ? HighResWidthPx : StandardWidthPx;
        ulong key = ThumbnailCache.ComputeKey(fullPath, modifiedUtcTicks, targetWidth);
        if (_bitmaps.TryGetValue(key, out var node))
        {
            _lru.Remove(node);
            _lru.AddFirst(node);
            bitmap = node.Value.Bitmap;
            return true;
        }

        // Progressive fallback: show cached 240px preview while crisp 720px version decodes
        bool hasFallback = false;
        if (targetWidth == HighResWidthPx)
        {
            ulong stdKey = ThumbnailCache.ComputeKey(fullPath, modifiedUtcTicks, StandardWidthPx);
            if (_bitmaps.TryGetValue(stdKey, out var stdNode))
            {
                bitmap = stdNode.Value.Bitmap;
                hasFallback = true;
            }
        }

        if (_failed.Contains(key) || !_inFlight.Add(key))
            return hasFallback;

        var ct = _cts.Token;
        _ = Task.Run(async () =>
        {
            bool acquired = false;
            Bitmap? decoded = null;
            try
            {
                await _limiter.WaitAsync(ct).ConfigureAwait(false);
                acquired = true;
                if (ct.IsCancellationRequested)
                    return;

                if (_cache.TryGet(key, out byte[] cachedBytes) && cachedBytes.Length > 0)
                {
                    using var ms = new MemoryStream(cachedBytes, writable: false);
                    decoded = new Bitmap(ms);
                }
                else
                {
                    bool isSvg = ThumbnailCache.IsSvgExtension(Path.GetExtension(fullPath));
                    bool isVideo = !isSvg && ThumbnailCache.IsSupportedVideoExtension(Path.GetExtension(fullPath));
                    if (isSvg)
                    {
                        if (!File.Exists(fullPath))
                        {
                            MarkFailedOnUi(key, ct);
                            return;
                        }

                        var svgBitmap = await Dispatcher.UIThread.InvokeAsync(() =>
                            SvgRasterizer.RenderFileToBitmap(fullPath, targetWidth, Avalonia.Media.Color.Parse("#60A5FA")));

                        if (svgBitmap is null)
                        {
                            MarkFailedOnUi(key, ct);
                            return;
                        }

                        if (ct.IsCancellationRequested)
                        {
                            svgBitmap.Dispose();
                            return;
                        }

                        decoded = svgBitmap;
                        try
                        {
                            using var saveMs = new MemoryStream();
                            decoded.Save(saveMs);
                            _cache.Put(key, saveMs.ToArray());
                        }
                        catch
                        {
                            // Keep in-memory bitmap even if disk cache write fails
                        }
                    }
                    else if (isVideo)
                    {
                        if (_videoPreview is null || !_videoPreview.IsAvailable || !File.Exists(fullPath))
                        {
                            MarkFailedOnUi(key, ct);
                            return;
                        }

                        byte[]? jpeg = await _videoPreview.ExtractGridThumbnailJpegAsync(fullPath, targetWidth, ct).ConfigureAwait(false);
                        if (ct.IsCancellationRequested)
                            return;

                        if (jpeg is null || jpeg.Length == 0)
                        {
                            MarkFailedOnUi(key, ct);
                            return;
                        }

                        using (var ms = new MemoryStream(jpeg, writable: false))
                            decoded = new Bitmap(ms);

                        try
                        {
                            _cache.Put(key, jpeg);
                        }
                        catch
                        {
                            // Keep in-memory bitmap even if disk cache write fails
                        }
                    }
                    else
                    {
                        var fi = new FileInfo(fullPath);
                        if (!fi.Exists || fi.Length <= 0 || fi.Length > MaxSourceFileBytes)
                        {
                            MarkFailedOnUi(key, ct);
                            return;
                        }

                        using var fs = new FileStream(
                            fullPath,
                            FileMode.Open,
                            FileAccess.Read,
                            FileShare.ReadWrite | FileShare.Delete,
                            bufferSize: 64 * 1024);

                        if (ct.IsCancellationRequested)
                            return;

                        decoded = Bitmap.DecodeToWidth(fs, targetWidth, BitmapInterpolationMode.MediumQuality);
                        if (decoded is null)
                        {
                            MarkFailedOnUi(key, ct);
                            return;
                        }

                        try
                        {
                            using var saveMs = new MemoryStream();
                            decoded.Save(saveMs);
                            _cache.Put(key, saveMs.ToArray());
                        }
                        catch
                        {
                            // Keep in-memory bitmap even if disk cache write fails
                        }
                    }
                }

                if (ct.IsCancellationRequested)
                {
                    decoded.Dispose();
                    return;
                }

                var readyBitmap = decoded;
                decoded = null;
                Dispatcher.UIThread.Post(() =>
                {
                    if (_disposed || ct.IsCancellationRequested)
                    {
                        readyBitmap.Dispose();
                        return;
                    }
                    _inFlight.Remove(key);
                    StoreBitmap(key, readyBitmap);
                    onReady();
                });
            }
            catch (OperationCanceledException)
            {
                decoded?.Dispose();
            }
            catch
            {
                decoded?.Dispose();
                MarkFailedOnUi(key, ct);
            }
            finally
            {
                if (acquired)
                    _limiter.Release();
                if (ct.IsCancellationRequested)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!_disposed)
                            _inFlight.Remove(key);
                    });
                }
            }
        }, CancellationToken.None);

        return hasFallback;
    }

    private void MarkFailedOnUi(ulong key, CancellationToken ct)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed) return;
            _inFlight.Remove(key);
            if (!ct.IsCancellationRequested)
                _failed.Add(key);
        });
    }

    private void StoreBitmap(ulong key, Bitmap bitmap)
    {
        if (_bitmaps.TryGetValue(key, out var existing))
        {
            _lru.Remove(existing);
            existing.Value.Bitmap.Dispose();
        }

        var entry = new LinkedListNode<BitmapEntry>(new BitmapEntry(key, bitmap));
        _lru.AddFirst(entry);
        _bitmaps[key] = entry;

        while (_bitmaps.Count > MaxBitmaps && _lru.Last is { } tail)
        {
            _bitmaps.Remove(tail.Value.Key);
            _lru.RemoveLast();
            tail.Value.Bitmap.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
        _limiter.Dispose();
        foreach (var node in _bitmaps.Values)
            node.Value.Bitmap.Dispose();
        _bitmaps.Clear();
        _lru.Clear();
        _inFlight.Clear();
        _failed.Clear();
    }
}
