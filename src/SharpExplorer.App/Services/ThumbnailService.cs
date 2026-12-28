using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SharpExplorer.Core.Cache;
using SharpExplorer.Platform.Windows;

namespace SharpExplorer.App.Services;

/// <summary>
/// Non-blocking, NativeAOT-safe, viewport-prioritized image/video/SVG thumbnail loader backed by
/// `ThumbnailCache` (in-memory LRU + persistent FNV-1a disk cache in `%LocalAppData%\SharpExplorer\thumbs`).
/// Uses two progressive decode tiers (`240px` standard, `720px` high-res) and a fixed worker pool
/// that always pulls the most recent render pass's visible items first.
/// </summary>
public sealed record FolderPreviewResult(
    Bitmap[] Bitmaps,
    bool[] IsVideo,
    int TotalMediaCount,
    bool HasMore,
    bool HasMedia);

public sealed class ThumbnailService : IDisposable
{
    public const int StandardWidthPx = 240;
    public const int HighResWidthPx = 720;
    public const int FolderCellWidthPx = 180;
    public const long MaxDiskCacheBytes = 512L * 1024 * 1024;
    public const int MaxDiskCacheAgeDays = 30;
    private const int MaxBitmaps = 320;
    private const int MaxFolderPreviews = 128;
    private const int MaxFolderScanFiles = 64;
    private const long MaxSourceFileBytes = 64L * 1024 * 1024;
    private const FileAttributes CloudRecallAttrs = (FileAttributes)0x00400000 | (FileAttributes)0x00040000;

    private readonly ThumbnailCache _cache;
    private readonly VideoPreviewService? _videoPreview;
    private readonly StaDispatcher? _staDispatcher;
    private readonly ThumbnailPriorityQueue _scheduler = new();
    private readonly ConcurrentDictionary<ulong, CancellationTokenSource> _activeJobCts = new();
    private readonly SemaphoreSlim _workSignal = new(0);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly Dictionary<ulong, LinkedListNode<BitmapEntry>> _bitmaps = [];
    private readonly LinkedList<BitmapEntry> _lru = new();
    private readonly Dictionary<ulong, LinkedListNode<FolderPreviewEntry>> _folderPreviews = [];
    private readonly LinkedList<FolderPreviewEntry> _folderLru = new();
    private readonly HashSet<ulong> _failed = [];

    private CancellationTokenSource _cts = new();
    private bool _disposed;

    private sealed record BitmapEntry(ulong Key, Bitmap Bitmap);
    private sealed record FolderPreviewEntry(ulong Key, FolderPreviewResult Result);

    public string? DiskCacheDirectory { get; }

    public ThumbnailService(VideoPreviewService? videoPreview = null, StaDispatcher? staDispatcher = null)
    {
        _videoPreview = videoPreview;
        _staDispatcher = staDispatcher;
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
        DiskCacheDirectory = diskDir;

        _cache = new ThumbnailCache(
            maxMemoryBytes: 8L * 1024 * 1024,
            diskCacheDir: diskDir,
            cacheInMemory: false,
            maxDiskBytes: MaxDiskCacheBytes,
            maxDiskAgeDays: MaxDiskCacheAgeDays);
        int workerCount = Math.Clamp(Environment.ProcessorCount / 2, 2, 4);
        var disposeCt = _disposeCts.Token;
        for (int i = 0; i < workerCount; i++)
            _ = Task.Run(() => WorkerLoopAsync(disposeCt));
    }

    public (int FileCount, long TotalBytes) GetDiskCacheStats() => _cache.GetDiskCacheStats();

    public void ClearCache()
    {
        if (_disposed) return;
        CancelPending();
        _cache.ClearDiskCache();
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed) return;
            foreach (var node in _bitmaps.Values)
                node.Value.Bitmap.Dispose();
            _bitmaps.Clear();
            _lru.Clear();
            foreach (var node in _folderPreviews.Values)
                DisposeBitmaps(node.Value.Result.Bitmaps);
            _folderPreviews.Clear();
            _folderLru.Clear();
            _failed.Clear();
        });
    }

    public long BeginRenderPass(object owner) => _disposed ? 0 : _scheduler.BeginViewportPass(owner);

    public void EndRenderPass(object owner)
    {
        if (_disposed) return;
        CancelActiveJobs(_scheduler.EndViewportPass(owner));
    }

    public void ClearOwner(object owner)
    {
        if (_disposed) return;
        CancelActiveJobs(_scheduler.ClearOwner(owner));
    }

    public void CancelPending()
    {
        if (_disposed) return;
        var prev = _cts;
        _cts = new CancellationTokenSource();
        CancelActiveJobs(_scheduler.ClearAll());
        try { prev.Cancel(); } catch { }
        prev.Dispose();
    }

    private void CancelActiveJobs(IReadOnlyList<ulong> keys)
    {
        for (int i = 0; i < keys.Count; i++)
        {
            if (_activeJobCts.TryGetValue(keys[i], out var cts))
            {
                try { cts.Cancel(); }
                catch (ObjectDisposedException) { }
            }
        }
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
        out Bitmap? bitmap,
        object? owner = null,
        long renderGeneration = 0,
        int visualOrder = 0)
    {
        bitmap = null;
        if (_disposed || string.IsNullOrWhiteSpace(fullPath))
            return false;

        string ext = Path.GetExtension(fullPath);
        bool isSvg = ThumbnailCache.IsSvgExtension(ext);
        bool isVideo = !isSvg && ThumbnailCache.IsSupportedVideoExtension(ext);
        string cacheId = isVideo ? fullPath + "#v10s" : fullPath;

        int targetWidth = requestedWidthPx > StandardWidthPx ? HighResWidthPx : StandardWidthPx;
        ulong key = ThumbnailCache.ComputeKey(cacheId, modifiedUtcTicks, targetWidth);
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
            ulong stdKey = ThumbnailCache.ComputeKey(cacheId, modifiedUtcTicks, StandardWidthPx);
            if (_bitmaps.TryGetValue(stdKey, out var stdNode))
            {
                bitmap = stdNode.Value.Bitmap;
                hasFallback = true;
            }
        }

        if (_failed.Contains(key))
            return hasFallback;

        var workItem = new ThumbnailWorkItem(
            key,
            fullPath,
            targetWidth,
            renderGeneration,
            visualOrder,
            owner ?? this,
            onReady,
            isVideo,
            isSvg);

        if (_scheduler.MarkVisibleAndEnqueue(workItem))
        {
            try { _workSignal.Release(); }
            catch (ObjectDisposedException) { }
        }

        return hasFallback;
    }

    /// <summary>
    /// UI-thread lookup for a Large-Icon folder mini-gallery preview (up to 4 images/SVGs/videos).
    /// Returns <c>true</c> only when a cached preview containing media is ready. Non-media folders
    /// are negatively cached so they are never repeatedly scanned.
    /// </summary>
    public bool TryGetOrRequestFolderPreview(
        string folderPath,
        long modifiedUtcTicks,
        Action onReady,
        out FolderPreviewResult? preview,
        object? owner = null,
        long renderGeneration = 0,
        int visualOrder = 0)
    {
        preview = null;
        if (_disposed || string.IsNullOrWhiteSpace(folderPath))
            return false;

        ulong key = ThumbnailCache.ComputeKey("folder:" + folderPath, modifiedUtcTicks, FolderCellWidthPx);
        if (_folderPreviews.TryGetValue(key, out var node))
        {
            _folderLru.Remove(node);
            _folderLru.AddFirst(node);
            preview = node.Value.Result;
            return preview.HasMedia;
        }

        var workItem = new ThumbnailWorkItem(
            key,
            folderPath,
            FolderCellWidthPx,
            renderGeneration,
            visualOrder,
            owner ?? this,
            onReady,
            IsVideo: false,
            IsSvg: false,
            IsFolder: true);

        if (_scheduler.MarkVisibleAndEnqueue(workItem))
        {
            try { _workSignal.Release(); }
            catch (ObjectDisposedException) { }
        }

        return false;
    }

    private async Task WorkerLoopAsync(CancellationToken disposeCt)
    {
        try
        {
            while (!disposeCt.IsCancellationRequested)
            {
                await _workSignal.WaitAsync(disposeCt).ConfigureAwait(false);

                while (!disposeCt.IsCancellationRequested && _scheduler.TryDequeueNext(out var job))
                {
                    CancellationTokenSource epochCts;
                    try
                    {
                        epochCts = Volatile.Read(ref _cts);
                        using var jobCts = CancellationTokenSource.CreateLinkedTokenSource(epochCts.Token, disposeCt);
                        _activeJobCts[job.Key] = jobCts;
                        try
                        {
                            await ProcessJobAsync(job, jobCts.Token).ConfigureAwait(false);
                        }
                        finally
                        {
                            _activeJobCts.TryRemove(job.Key, out _);
                            _scheduler.MarkCompleted(job.Key);
                        }
                    }
                    catch (ObjectDisposedException)
                    {
                        _scheduler.MarkCompleted(job.Key);
                    }
                    catch (OperationCanceledException)
                    {
                        _scheduler.MarkCompleted(job.Key);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    private async Task ProcessJobAsync(ThumbnailWorkItem job, CancellationToken ct)
    {
        if (job.IsFolder)
        {
            await ProcessFolderPreviewJobAsync(job, ct).ConfigureAwait(false);
            return;
        }

        Bitmap? decoded = null;
        try
        {
            if (ct.IsCancellationRequested)
                return;

            if (_cache.TryGet(job.Key, out byte[] cachedBytes) && cachedBytes.Length > 0)
            {
                using var ms = new MemoryStream(cachedBytes, writable: false);
                decoded = new Bitmap(ms);
            }
            else if (job.IsSvg)
            {
                if (!File.Exists(job.FullPath))
                {
                    MarkFailedOnUi(job.Key, ct);
                    return;
                }

                var svgBitmap = await Dispatcher.UIThread.InvokeAsync(() =>
                    SvgRasterizer.RenderFileToBitmap(job.FullPath, job.TargetWidth, Avalonia.Media.Color.Parse("#60A5FA")));

                if (svgBitmap is null)
                {
                    MarkFailedOnUi(job.Key, ct);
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
                    _cache.Put(job.Key, saveMs.ToArray());
                }
                catch
                {
                    // Keep in-memory bitmap even if disk cache write fails
                }
            }
            else if (job.IsVideo)
            {
                if (_videoPreview is null || !_videoPreview.IsAvailable || !File.Exists(job.FullPath))
                {
                    MarkFailedOnUi(job.Key, ct);
                    return;
                }

                byte[]? jpeg = await _videoPreview.ExtractGridThumbnailJpegAsync(job.FullPath, job.TargetWidth, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested)
                    return;

                if (jpeg is null || jpeg.Length == 0)
                {
                    MarkFailedOnUi(job.Key, ct);
                    return;
                }

                using (var ms = new MemoryStream(jpeg, writable: false))
                    decoded = new Bitmap(ms);

                try
                {
                    _cache.Put(job.Key, jpeg);
                }
                catch
                {
                    // Keep in-memory bitmap even if disk cache write fails
                }
            }
            else if (OperatingSystem.IsWindows() && ShellThumbnailProvider.IsShellThumbnailExtension(Path.GetExtension(job.FullPath)))
            {
                ShellThumbnailBitmap? shellThumb = _staDispatcher is not null
                    ? await _staDispatcher.InvokeAsync(StaLane.Preview, () =>
                        ShellThumbnailProvider.TryExtractThumbnail(job.FullPath, job.TargetWidth)).ConfigureAwait(false)
                    : ShellThumbnailProvider.TryExtractThumbnail(job.FullPath, job.TargetWidth);

                if (ct.IsCancellationRequested)
                    return;

                if (shellThumb is not { Width: > 0, Height: > 0 } st)
                {
                    MarkFailedOnUi(job.Key, ct);
                    return;
                }

                var wb = new WriteableBitmap(new PixelSize(st.Width, st.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
                using (var fb = wb.Lock())
                {
                    int rowBytes = st.Width * 4;
                    if (fb.RowBytes == rowBytes)
                    {
                        Marshal.Copy(st.BgraPixels, 0, fb.Address, st.BgraPixels.Length);
                    }
                    else
                    {
                        for (int y = 0; y < st.Height; y++)
                            Marshal.Copy(st.BgraPixels, y * rowBytes, fb.Address + y * fb.RowBytes, rowBytes);
                    }
                }
                decoded = wb;
                try
                {
                    using var saveMs = new MemoryStream();
                    decoded.Save(saveMs);
                    _cache.Put(job.Key, saveMs.ToArray());
                }
                catch { }
            }
            else
            {
                var fi = new FileInfo(job.FullPath);
                if (!fi.Exists || fi.Length <= 0 || fi.Length > MaxSourceFileBytes)
                {
                    MarkFailedOnUi(job.Key, ct);
                    return;
                }

                using var fs = new FileStream(
                    job.FullPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    bufferSize: 64 * 1024);

                if (ct.IsCancellationRequested)
                    return;

                decoded = ImageDecodeHelper.DecodeOrientedToWidth(fs, job.TargetWidth, BitmapInterpolationMode.MediumQuality);
                if (decoded is null)
                {
                    MarkFailedOnUi(job.Key, ct);
                    return;
                }

                try
                {
                    using var saveMs = new MemoryStream();
                    decoded.Save(saveMs);
                    _cache.Put(job.Key, saveMs.ToArray());
                }
                catch
                {
                    // Keep in-memory bitmap even if disk cache write fails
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
                StoreBitmap(job.Key, readyBitmap);
                job.OnReady();
            });
        }
        catch (OperationCanceledException)
        {
            decoded?.Dispose();
        }
        catch
        {
            decoded?.Dispose();
            if (!ct.IsCancellationRequested)
                MarkFailedOnUi(job.Key, ct);
        }
    }

    private readonly record struct FolderCandidate(string Path, long ModifiedTicks, bool IsSvg, bool IsVideo);

    private async Task ProcessFolderPreviewJobAsync(ThumbnailWorkItem job, CancellationToken ct)
    {
        List<FolderCandidate> imageCandidates = new(4);
        List<FolderCandidate> videoCandidates = new(4);
        int totalMediaCount = 0;
        bool hasMore = false;

        try
        {
            if (ct.IsCancellationRequested || !Directory.Exists(job.FullPath))
                return;

            int scanned = 0;
            foreach (string filePath in Directory.EnumerateFiles(job.FullPath))
            {
                if (ct.IsCancellationRequested)
                    return;

                scanned++;
                if (scanned > MaxFolderScanFiles)
                {
                    hasMore = true;
                    break;
                }

                string ext = Path.GetExtension(filePath);
                bool isSvg = ThumbnailCache.IsSvgExtension(ext);
                bool isImage = !isSvg && ThumbnailCache.IsSupportedImageExtension(ext);
                bool isVideo = !isSvg && !isImage && ThumbnailCache.IsSupportedVideoExtension(ext);
                if (!isSvg && !isImage && !isVideo)
                    continue;

                FileInfo fi;
                try
                {
                    fi = new FileInfo(filePath);
                    if (!fi.Exists || fi.Length <= 0)
                        continue;
                    if ((fi.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.Offline | CloudRecallAttrs)) != 0)
                        continue;
                    if (!isVideo && fi.Length > MaxSourceFileBytes)
                        continue;
                }
                catch
                {
                    continue;
                }

                totalMediaCount++;
                if ((isImage || isSvg) && imageCandidates.Count < 16)
                    imageCandidates.Add(new FolderCandidate(filePath, fi.LastWriteTimeUtc.Ticks, isSvg, IsVideo: false));
                else if (isVideo && videoCandidates.Count < 16)
                    videoCandidates.Add(new FolderCandidate(filePath, fi.LastWriteTimeUtc.Ticks, IsSvg: false, IsVideo: true));
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (UnauthorizedAccessException)
        {
            PostNegativeFolderPreview(job.Key, ct);
            return;
        }
        catch (DirectoryNotFoundException)
        {
            PostNegativeFolderPreview(job.Key, ct);
            return;
        }
        catch (IOException)
        {
            PostNegativeFolderPreview(job.Key, ct);
            return;
        }
        catch
        {
            PostNegativeFolderPreview(job.Key, ct);
            return;
        }

        if (ct.IsCancellationRequested)
            return;

        List<FolderCandidate> picks = new(16);
        for (int i = 0; i < imageCandidates.Count && picks.Count < 16; i++)
            picks.Add(imageCandidates[i]);
        if (_videoPreview is { IsAvailable: true })
        {
            for (int i = 0; i < videoCandidates.Count && picks.Count < 16; i++)
                picks.Add(videoCandidates[i]);
        }

        if (picks.Count == 0)
        {
            PostNegativeFolderPreview(job.Key, ct);
            return;
        }

        List<Bitmap> bitmaps = new(picks.Count);
        List<bool> isVideoFlags = new(picks.Count);
        bool handedOff = false;

        try
        {
            for (int i = 0; i < picks.Count; i++)
            {
                if (ct.IsCancellationRequested)
                    return;

                var cand = picks[i];
                Bitmap? bmp = await DecodeFolderCandidateAsync(cand, ct).ConfigureAwait(false);
                if (bmp is null)
                    continue;

                if (ct.IsCancellationRequested)
                {
                    bmp.Dispose();
                    return;
                }

                bitmaps.Add(bmp);
                isVideoFlags.Add(cand.IsVideo);
            }

            if (ct.IsCancellationRequested)
                return;

            if (bitmaps.Count == 0)
            {
                PostNegativeFolderPreview(job.Key, ct);
                return;
            }

            var result = new FolderPreviewResult(
                bitmaps.ToArray(),
                isVideoFlags.ToArray(),
                totalMediaCount,
                hasMore,
                HasMedia: true);

            handedOff = true;
            Dispatcher.UIThread.Post(() =>
            {
                if (_disposed || ct.IsCancellationRequested)
                {
                    DisposeBitmaps(result.Bitmaps);
                    return;
                }
                StoreFolderPreview(job.Key, result);
                job.OnReady();
            });
        }
        finally
        {
            if (!handedOff)
            {
                for (int i = 0; i < bitmaps.Count; i++)
                    bitmaps[i].Dispose();
            }
        }
    }

    private async Task<Bitmap?> DecodeFolderCandidateAsync(FolderCandidate cand, CancellationToken ct)
    {
        try
        {
            string childCacheId = cand.IsVideo ? cand.Path + "#v10s" : cand.Path;
            ulong childKey = ThumbnailCache.ComputeKey(childCacheId, cand.ModifiedTicks, FolderCellWidthPx);
            if (_cache.TryGet(childKey, out byte[] cachedBytes) && cachedBytes.Length > 0)
            {
                using var ms = new MemoryStream(cachedBytes, writable: false);
                return new Bitmap(ms);
            }

            if (cand.IsSvg)
            {
                var svgBitmap = await Dispatcher.UIThread.InvokeAsync(() =>
                    SvgRasterizer.RenderFileToBitmap(cand.Path, FolderCellWidthPx, Avalonia.Media.Color.Parse("#60A5FA")));
                if (svgBitmap is null)
                    return null;
                if (ct.IsCancellationRequested)
                {
                    svgBitmap.Dispose();
                    return null;
                }
                TrySaveToCache(childKey, svgBitmap);
                return svgBitmap;
            }

            if (cand.IsVideo)
            {
                if (_videoPreview is null || !_videoPreview.IsAvailable)
                    return null;
                byte[]? jpeg = await _videoPreview.ExtractGridThumbnailJpegAsync(cand.Path, FolderCellWidthPx, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || jpeg is null || jpeg.Length == 0)
                    return null;
                using var ms = new MemoryStream(jpeg, writable: false);
                var vidBmp = new Bitmap(ms);
                try { _cache.Put(childKey, jpeg); } catch { }
                return vidBmp;
            }

            using var fs = new FileStream(
                cand.Path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 64 * 1024);

            if (ct.IsCancellationRequested)
                return null;

            Bitmap? decoded = ImageDecodeHelper.DecodeOrientedToWidth(fs, FolderCellWidthPx, BitmapInterpolationMode.MediumQuality);
            if (decoded is null)
                return null;

            TrySaveToCache(childKey, decoded);
            return decoded;
        }
        catch
        {
            return null;
        }
    }

    private void TrySaveToCache(ulong key, Bitmap bitmap)
    {
        try
        {
            using var saveMs = new MemoryStream();
            bitmap.Save(saveMs);
            _cache.Put(key, saveMs.ToArray());
        }
        catch
        {
            // Keep in-memory bitmap even if disk cache write fails
        }
    }

    private void PostNegativeFolderPreview(ulong key, CancellationToken ct)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || ct.IsCancellationRequested)
                return;
            StoreFolderPreview(key, new FolderPreviewResult([], [], 0, HasMore: false, HasMedia: false));
        });
    }

    private void StoreFolderPreview(ulong key, FolderPreviewResult result)
    {
        if (_folderPreviews.TryGetValue(key, out var existing))
        {
            _folderLru.Remove(existing);
            DisposeBitmaps(existing.Value.Result.Bitmaps);
        }

        var entry = new LinkedListNode<FolderPreviewEntry>(new FolderPreviewEntry(key, result));
        _folderLru.AddFirst(entry);
        _folderPreviews[key] = entry;

        while (_folderPreviews.Count > MaxFolderPreviews && _folderLru.Last is { } tail)
        {
            _folderPreviews.Remove(tail.Value.Key);
            _folderLru.RemoveLast();
            DisposeBitmaps(tail.Value.Result.Bitmaps);
        }
    }

    private static void DisposeBitmaps(Bitmap[] bitmaps)
    {
        for (int i = 0; i < bitmaps.Length; i++)
            bitmaps[i].Dispose();
    }

    private void MarkFailedOnUi(ulong key, CancellationToken ct)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed && !ct.IsCancellationRequested)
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
        _scheduler.ClearAll();
        try { _disposeCts.Cancel(); } catch { }
        try { _cts.Cancel(); } catch { }
        foreach (var cts in _activeJobCts.Values)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        _activeJobCts.Clear();
        _disposeCts.Dispose();
        _cts.Dispose();
        _workSignal.Dispose();
        foreach (var node in _bitmaps.Values)
            node.Value.Bitmap.Dispose();
        _bitmaps.Clear();
        _lru.Clear();
        foreach (var node in _folderPreviews.Values)
            DisposeBitmaps(node.Value.Result.Bitmaps);
        _folderPreviews.Clear();
        _folderLru.Clear();
        _failed.Clear();
    }
}
