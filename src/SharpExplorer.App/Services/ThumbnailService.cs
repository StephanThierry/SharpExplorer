using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SharpExplorer.Core.Cache;
using SharpExplorer.Platform.Windows;
using SkiaSharp;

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

public readonly record struct BackgroundWarmCandidate(
    string FullPath,
    long ModifiedUtcTicks,
    bool IsVideo,
    bool IsSvg,
    bool IsShortcut);

public sealed class BackgroundWarmTabBucket
{
    public string TabKey { get; }
    public BackgroundWarmCandidate[] FileCandidates { get; }
    public string[] SubfolderCandidates { get; }
    public int FileCursor { get; set; }
    public int FolderCursor { get; set; }

    public BackgroundWarmTabBucket(
        string tabKey,
        IReadOnlyList<BackgroundWarmCandidate> fileCandidates,
        IReadOnlyList<string> subfolderCandidates)
    {
        TabKey = tabKey;
        FileCandidates = fileCandidates.Count == 0 ? [] : [.. fileCandidates];
        SubfolderCandidates = subfolderCandidates.Count == 0 ? [] : [.. subfolderCandidates];
    }

    public bool HasPendingFiles => FileCursor < FileCandidates.Length;
    public bool HasPendingFolders => FolderCursor < SubfolderCandidates.Length;
}

public sealed class ThumbnailService : IDisposable
{
    public const int StandardWidthPx = 240;
    public const int HighResWidthPx = 720;
    public const int FolderCellWidthPx = 180;
    public const long MaxDiskCacheBytes = 1024L * 1024 * 1024;
    public const int MaxDiskCacheAgeDays = 30;
    private const int MaxBitmaps = 320;
    private const int MaxFolderPreviews = 128;
    private const int MaxFolderScanFiles = 64;
    private const long MaxSourceFileBytes = 64L * 1024 * 1024;
    private const FileAttributes CloudRecallAttrs = (FileAttributes)0x00400000 | (FileAttributes)0x00040000;

    private readonly ThumbnailCache _cache;
    private readonly VideoPreviewService? _videoPreview;
    private readonly StaDispatcher? _staDispatcher;
    private PreviewPluginHost? _previewPlugins;
    private Func<IReadOnlyCollection<string>>? _getDisabledPlugins;
    private readonly ThumbnailPriorityQueue _scheduler = new();
    private readonly ConcurrentDictionary<ulong, CancellationTokenSource> _activeJobCts = new();
    private readonly SemaphoreSlim _workSignal = new(0);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly Dictionary<ulong, LinkedListNode<BitmapEntry>> _bitmaps = [];
    private readonly LinkedList<BitmapEntry> _lru = new();
    private readonly Dictionary<ulong, LinkedListNode<FolderPreviewEntry>> _folderPreviews = [];
    private readonly LinkedList<FolderPreviewEntry> _folderLru = new();
    private readonly Dictionary<ulong, LinkedListNode<VideoFourFrameEntry>> _videoFourFrames = [];
    private readonly LinkedList<VideoFourFrameEntry> _videoFourLru = [];
    private readonly HashSet<ulong> _videoFourMisses = [];
    private const int MaxVideoFourFrames = 96;
    private readonly HashSet<ulong> _failed = [];

    private CancellationTokenSource _cts = new();
    private bool _disposed;

    // Single low-priority round-robin background warmer for inactive tabs (3s slices per tab)
    private const long BackgroundWarmSliceMs = 3000;
    private readonly object _bgWarmLock = new();
    private BackgroundWarmTabBucket[] _bgWarmBuckets = [];
    private int _bgWarmBucketIdx;
    private Func<string, bool>? _bgShouldPausePath;
    private readonly SemaphoreSlim _bgWarmSignal = new(0);
    private CancellationTokenSource _bgWarmCts = new();
    private long _lastActiveWorkTick;

    // Outward-expanding background 4-frame video gallery extractor
    private readonly object _vfLock = new();
    private (string FullPath, long ModifiedUtcTicks)[] _vfQueue = [];
    private int _vfIndex;
    private Action? _vfOnCaptured;
    private readonly SemaphoreSlim _vfSignal = new(0);
    private CancellationTokenSource _vfCts = new();

    private sealed record BitmapEntry(ulong Key, Bitmap Bitmap);
    private sealed record FolderPreviewEntry(ulong Key, FolderPreviewResult Result);
    private sealed record VideoFourFrameEntry(ulong Key, Bitmap[] Frames);

    public string? DiskCacheDirectory { get; }
    public long CurrentMaxDiskCacheBytes { get; private set; }

    public void SetPreviewPluginHost(PreviewPluginHost host, Func<IReadOnlyCollection<string>> getDisabled)
    {
        _previewPlugins = host;
        _getDisabledPlugins = getDisabled;
    }

    public bool HasPluginThumbnail(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension) || _previewPlugins is null)
            return false;
        return _previewPlugins.FindImagePlugin(extension, _getDisabledPlugins?.Invoke()) is not null;
    }

    public ThumbnailService(VideoPreviewService? videoPreview = null, StaDispatcher? staDispatcher = null, long maxDiskCacheBytes = MaxDiskCacheBytes)
    {
        _videoPreview = videoPreview;
        _staDispatcher = staDispatcher;
        CurrentMaxDiskCacheBytes = Math.Max(16L * 1024 * 1024, maxDiskCacheBytes);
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
            maxDiskBytes: CurrentMaxDiskCacheBytes,
            maxDiskAgeDays: MaxDiskCacheAgeDays);
        int workerCount = Math.Clamp(Environment.ProcessorCount / 2, 2, 4);
        var disposeCt = _disposeCts.Token;
        for (int i = 0; i < workerCount; i++)
            _ = Task.Run(() => WorkerLoopAsync(disposeCt));

        _ = Task.Factory.StartNew(
            () => BackgroundWarmLoopAsync(disposeCt).GetAwaiter().GetResult(),
            disposeCt,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        _ = Task.Factory.StartNew(
            () => VideoFourFrameLoopAsync(disposeCt).GetAwaiter().GetResult(),
            disposeCt,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    /// <summary>
    /// Fast UI-thread lookup for a video's 4 pre-captured frames (in-memory LRU or disk cache).
    /// Returns true ONLY when all 4 frames are already captured.
    /// </summary>
    public bool TryGetCachedVideoFourFrames(string fullPath, long modifiedUtcTicks, out Bitmap[]? frames)
    {
        frames = null;
        if (_disposed || _videoPreview is null || string.IsNullOrWhiteSpace(fullPath))
            return false;

        ulong key = ThumbnailCache.ComputeKey(fullPath + "#vf4", modifiedUtcTicks, VideoPreviewService.FourFrameWidthPx);
        if (_videoFourFrames.TryGetValue(key, out var node))
        {
            _videoFourLru.Remove(node);
            _videoFourLru.AddFirst(node);
            frames = node.Value.Frames;
            return true;
        }

        if (_videoFourMisses.Contains(key))
            return false;

        if (!_videoPreview.TryGetCachedFourFrames(fullPath, modifiedUtcTicks, out byte[][] rawFrames))
        {
            _videoFourMisses.Add(key);
            return false;
        }

        var decoded = new Bitmap[4];
        try
        {
            for (int i = 0; i < 4; i++)
            {
                using var ms = new MemoryStream(rawFrames[i], writable: false);
                decoded[i] = new Bitmap(ms);
            }
            StoreVideoFourFrames(key, decoded);
            frames = decoded;
            return true;
        }
        catch
        {
            for (int i = 0; i < decoded.Length; i++)
                decoded[i]?.Dispose();
            _videoFourMisses.Add(key);
            return false;
        }
    }

    public void SetVideoFourFrameQueue(
        IReadOnlyList<(string FullPath, long ModifiedUtcTicks)> orderedVideos,
        Action? onCaptured = null)
    {
        if (_disposed) return;
        CancellationTokenSource old;
        lock (_vfLock)
        {
            _vfQueue = orderedVideos.Count == 0 ? [] : [.. orderedVideos];
            _vfIndex = 0;
            _vfOnCaptured = onCaptured;
            old = _vfCts;
            _vfCts = new CancellationTokenSource();
        }
        try { old.Cancel(); } catch { }
        old.Dispose();

        if (orderedVideos.Count > 0)
        {
            try { _vfSignal.Release(); }
            catch (ObjectDisposedException) { }
        }
    }

    private void StoreVideoFourFrames(ulong key, Bitmap[] frames)
    {
        _videoFourMisses.Remove(key);
        if (_videoFourFrames.TryGetValue(key, out var existing))
        {
            _videoFourLru.Remove(existing);
            DisposeBitmaps(existing.Value.Frames);
        }

        var node = new LinkedListNode<VideoFourFrameEntry>(new VideoFourFrameEntry(key, frames));
        _videoFourLru.AddFirst(node);
        _videoFourFrames[key] = node;

        while (_videoFourFrames.Count > MaxVideoFourFrames && _videoFourLru.Last is { } tail)
        {
            _videoFourFrames.Remove(tail.Value.Key);
            _videoFourLru.RemoveLast();
            DisposeBitmaps(tail.Value.Frames);
        }
    }

    private async Task VideoFourFrameLoopAsync(CancellationToken disposeCt)
    {
        try { Thread.CurrentThread.Priority = ThreadPriority.BelowNormal; } catch { }
        try
        {
            while (!disposeCt.IsCancellationRequested)
            {
                await _vfSignal.WaitAsync(disposeCt).ConfigureAwait(false);

                while (!disposeCt.IsCancellationRequested)
                {
                    if (_scheduler.PendingCount > 0 || !_activeJobCts.IsEmpty)
                    {
                        await Task.Delay(120, disposeCt).ConfigureAwait(false);
                        continue;
                    }

                    (string FullPath, long ModifiedUtcTicks) item;
                    Action? onCaptured;
                    CancellationToken passCt;
                    lock (_vfLock)
                    {
                        if (_vfIndex >= _vfQueue.Length)
                            break;
                        item = _vfQueue[_vfIndex++];
                        onCaptured = _vfOnCaptured;
                        passCt = _vfCts.Token;
                    }

                    if (_videoPreview is not { IsAvailable: true } || passCt.IsCancellationRequested)
                        break;

                    try
                    {
                        var attrs = File.GetAttributes(item.FullPath);
                        if ((attrs & (FileAttributes.Offline | CloudRecallAttrs)) != 0)
                            continue;
                    }
                    catch { continue; }

                    if (_videoPreview.TryGetCachedFourFrames(item.FullPath, item.ModifiedUtcTicks, out _))
                        continue;

                    try
                    {
                        using var linked = CancellationTokenSource.CreateLinkedTokenSource(disposeCt, passCt);
                        bool ok = await _videoPreview.ExtractFourFramesAsync(item.FullPath, item.ModifiedUtcTicks, linked.Token).ConfigureAwait(false);
                        if (ok && !linked.IsCancellationRequested)
                        {
                            ulong key = ThumbnailCache.ComputeKey(item.FullPath + "#vf4", item.ModifiedUtcTicks, VideoPreviewService.FourFrameWidthPx);
                            ulong stdKey = ThumbnailCache.ComputeKey(item.FullPath + "#vf15", item.ModifiedUtcTicks, StandardWidthPx);
                            ulong hiKey = ThumbnailCache.ComputeKey(item.FullPath + "#vf15", item.ModifiedUtcTicks, HighResWidthPx);
                            Dispatcher.UIThread.Post(() =>
                            {
                                if (_disposed) return;
                                _videoFourMisses.Remove(key);
                                _failed.Remove(stdKey);
                                _failed.Remove(hiKey);
                                onCaptured?.Invoke();
                            });
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch { }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    /// <summary>
    /// Updates the per-tab inactive buckets to pre-warm into the disk cache using a single
    /// BelowNormal-priority thread in 3-second round-robin slices:
    /// Phase 1: all direct file thumbnails across all inactive tabs.
    /// Phase 2: subfolder mini-galleries across all inactive tabs (including network shares for images).
    /// </summary>
    public void SetBackgroundWarmBuckets(
        IReadOnlyList<BackgroundWarmTabBucket> buckets,
        Func<string, bool>? shouldPausePath = null)
    {
        if (_disposed) return;
        bool hasWork = false;
        lock (_bgWarmLock)
        {
            _bgWarmBuckets = buckets.Count == 0 ? [] : [.. buckets];
            _bgWarmBucketIdx = 0;
            _bgShouldPausePath = shouldPausePath;
            for (int i = 0; i < _bgWarmBuckets.Length; i++)
            {
                if (_bgWarmBuckets[i].HasPendingFiles || _bgWarmBuckets[i].HasPendingFolders)
                {
                    hasWork = true;
                    break;
                }
            }
        }
        PreemptBackgroundWarm();
        if (hasWork)
        {
            try { _bgWarmSignal.Release(); }
            catch (ObjectDisposedException) { }
        }
    }

    private void PreemptBackgroundWarm()
    {
        CancellationTokenSource old;
        lock (_bgWarmLock)
        {
            old = _bgWarmCts;
            _bgWarmCts = new CancellationTokenSource();
        }
        try { old.Cancel(); } catch { }
        old.Dispose();
    }

    public (int FileCount, long TotalBytes) GetDiskCacheStats() => _cache.GetDiskCacheStats();

    public void SetMaxDiskCacheBytes(long maxDiskBytes)
    {
        long clamped = Math.Max(16L * 1024 * 1024, maxDiskBytes);
        CurrentMaxDiskCacheBytes = clamped;
        _cache.SetMaxDiskBytes(clamped);
    }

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
            foreach (var node in _videoFourFrames.Values)
                DisposeBitmaps(node.Value.Frames);
            _videoFourFrames.Clear();
            _videoFourLru.Clear();
            _videoFourMisses.Clear();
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
        bool isShortcut = ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".url", StringComparison.OrdinalIgnoreCase);
        string cacheId = isVideo ? fullPath + "#vf15" : (isShortcut ? fullPath + "#sc5" : fullPath);

        int targetWidth = (!isShortcut && requestedWidthPx > StandardWidthPx) ? HighResWidthPx : StandardWidthPx;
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
            Volatile.Write(ref _lastActiveWorkTick, Environment.TickCount64);
            PreemptBackgroundWarm();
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
            Volatile.Write(ref _lastActiveWorkTick, Environment.TickCount64);
            PreemptBackgroundWarm();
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
            else if (_previewPlugins?.FindImagePlugin(Path.GetExtension(job.FullPath), _getDisabledPlugins?.Invoke()) is { } imgPlugin)
            {
                string ext = Path.GetExtension(job.FullPath);
                var pRes = await imgPlugin.LoadAsync(job.FullPath, ext, 0, pageNumber: 1, maxWidthPx: Math.Max(240, job.TargetWidth), ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested)
                    return;

                if (pRes?.ImageBytes is not { Length: > 0 } imgBytes)
                {
                    MarkFailedOnUi(job.Key, ct);
                    return;
                }

                using (var ms = new MemoryStream(imgBytes, writable: false))
                    decoded = new Bitmap(ms);

                try
                {
                    _cache.Put(job.Key, imgBytes);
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

                TrySaveToCache(job.Key, decoded, preferLossy: true);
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
            string childCacheId = cand.IsVideo ? cand.Path + "#vf15" : cand.Path;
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

            TrySaveToCache(childKey, decoded, preferLossy: true);
            return decoded;
        }
        catch
        {
            return null;
        }
    }

    private const int CacheJpegQuality = 82;

    /// <summary>
    /// Saves a thumbnail to the persistent disk cache.
    /// Uses fast lossy JPEG (q82) via SkiaSharp for opaque photographic images (~10x smaller and much faster
    /// than PNG), automatically falling back to lossless PNG when any pixel has transparency or for icons/SVGs.
    /// </summary>
    private void TrySaveToCache(ulong key, Bitmap bitmap, bool preferLossy = false)
    {
        try
        {
            if (preferLossy && TryEncodeOpaqueJpeg(bitmap, CacheJpegQuality, out byte[] jpegBytes))
            {
                _cache.Put(key, jpegBytes);
                return;
            }

            using var saveMs = new MemoryStream();
            bitmap.Save(saveMs);
            _cache.Put(key, saveMs.ToArray());
        }
        catch
        {
            // Keep in-memory bitmap even if disk cache write fails
        }
    }

    private static bool TryEncodeOpaqueJpeg(Bitmap bitmap, int quality, out byte[] jpegBytes)
    {
        jpegBytes = [];
        int w = bitmap.PixelSize.Width;
        int h = bitmap.PixelSize.Height;
        if (w <= 0 || h <= 0)
            return false;

        int stride = w * 4;
        var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var skBmp = new SKBitmap(info);
        nint pixelsPtr = skBmp.GetPixels();
        if (pixelsPtr == nint.Zero)
            return false;

        bitmap.CopyPixels(new PixelRect(0, 0, w, h), pixelsPtr, stride * h, stride);

        // Preserve lossless PNG for images that actually use alpha transparency
        var span = skBmp.GetPixelSpan();
        for (int i = 3; i < span.Length; i += 4)
        {
            if (span[i] < 250)
                return false;
        }

        using var data = skBmp.Encode(SKEncodedImageFormat.Jpeg, quality);
        if (data is null || data.Size <= 0)
            return false;

        jpegBytes = data.ToArray();
        return true;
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

    private async Task BackgroundWarmLoopAsync(CancellationToken disposeCt)
    {
        try
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        }
        catch { }

        try
        {
            while (!disposeCt.IsCancellationRequested)
            {
                await _bgWarmSignal.WaitAsync(disposeCt).ConfigureAwait(false);

                while (!disposeCt.IsCancellationRequested)
                {
                    // Wait until the active tab(s) have zero pending/active thumbnail work (+ brief quiet window)
                    if (_scheduler.PendingCount > 0
                        || !_activeJobCts.IsEmpty
                        || Environment.TickCount64 - Volatile.Read(ref _lastActiveWorkTick) < 350)
                    {
                        await Task.Delay(150, disposeCt).ConfigureAwait(false);
                        continue;
                    }

                    BackgroundWarmTabBucket? bucket = null;
                    bool isFolderPhase = false;
                    Func<string, bool>? pauseCheck;
                    CancellationToken warmCt;

                    lock (_bgWarmLock)
                    {
                        pauseCheck = _bgShouldPausePath;
                        warmCt = _bgWarmCts.Token;
                        int count = _bgWarmBuckets.Length;
                        if (count == 0)
                            break;

                        // Priority 1: find next bucket with pending direct file thumbnails
                        for (int offset = 0; offset < count; offset++)
                        {
                            int idx = (_bgWarmBucketIdx + offset) % count;
                            var b = _bgWarmBuckets[idx];
                            if (!b.HasPendingFiles) continue;
                            if (pauseCheck is not null && pauseCheck(b.TabKey)) continue;
                            bucket = b;
                            isFolderPhase = false;
                            _bgWarmBucketIdx = (idx + 1) % count;
                            break;
                        }

                        // Priority 2: only after Phase 1 is complete (or paused by transfers), warm subfolder galleries
                        if (bucket is null)
                        {
                            for (int offset = 0; offset < count; offset++)
                            {
                                int idx = (_bgWarmBucketIdx + offset) % count;
                                var b = _bgWarmBuckets[idx];
                                if (!b.HasPendingFolders) continue;
                                if (pauseCheck is not null && pauseCheck(b.TabKey)) continue;
                                bucket = b;
                                isFolderPhase = true;
                                _bgWarmBucketIdx = (idx + 1) % count;
                                break;
                            }
                        }
                    }

                    if (bucket is null)
                        break;

                    long sliceStart = Environment.TickCount64;
                    bool preempted = false;

                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(disposeCt, warmCt);
                    while (!disposeCt.IsCancellationRequested
                           && !linked.IsCancellationRequested
                           && Environment.TickCount64 - sliceStart < BackgroundWarmSliceMs)
                    {
                        // Immediately yield if active tab requests work or a Copy/Move targets this tab
                        if (_scheduler.PendingCount > 0 || !_activeJobCts.IsEmpty)
                        {
                            preempted = true;
                            break;
                        }
                        if (pauseCheck is not null && pauseCheck(bucket.TabKey))
                            break;

                        if (!isFolderPhase)
                        {
                            if (!bucket.HasPendingFiles)
                                break;
                            var cand = bucket.FileCandidates[bucket.FileCursor++];
                            try
                            {
                                await WarmSingleCandidateAsync(cand, linked.Token).ConfigureAwait(false);
                            }
                            catch (OperationCanceledException)
                            {
                                preempted = true;
                                break;
                            }
                            catch
                            {
                                // Best-effort warming; ignore individual file failures
                            }
                        }
                        else
                        {
                            if (!bucket.HasPendingFolders)
                                break;
                            string subfolder = bucket.SubfolderCandidates[bucket.FolderCursor++];
                            try
                            {
                                await WarmSubfolderGalleryAsync(subfolder, sliceStart, pauseCheck, linked.Token).ConfigureAwait(false);
                            }
                            catch (OperationCanceledException)
                            {
                                preempted = true;
                                break;
                            }
                            catch
                            {
                                // Best-effort warming; ignore individual folder failures
                            }
                        }
                    }

                    if (preempted && warmCt.IsCancellationRequested)
                        break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    private async Task WarmSubfolderGalleryAsync(
        string folderPath,
        long sliceStart,
        Func<string, bool>? pauseCheck,
        CancellationToken ct)
    {
        if (ct.IsCancellationRequested || string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return;

        bool isNetwork = folderPath.StartsWith(@"\\", StringComparison.Ordinal);
        List<FolderCandidate> picks = new(16);
        int scanned = 0;

        try
        {
            foreach (string filePath in Directory.EnumerateFiles(folderPath))
            {
                if (ct.IsCancellationRequested || Environment.TickCount64 - sliceStart >= BackgroundWarmSliceMs)
                    break;
                if (pauseCheck is not null && pauseCheck(folderPath))
                    return;

                scanned++;
                if (scanned > MaxFolderScanFiles || picks.Count >= 16)
                    break;

                string ext = Path.GetExtension(filePath);
                bool isSvg = ThumbnailCache.IsSvgExtension(ext);
                bool isImage = !isSvg && ThumbnailCache.IsSupportedImageExtension(ext);
                bool isVideo = !isSvg && !isImage && ThumbnailCache.IsSupportedVideoExtension(ext);
                if (!isSvg && !isImage && !isVideo)
                    continue;
                if (isVideo && (isNetwork || _videoPreview is not { IsAvailable: true }))
                    continue;

                try
                {
                    var fi = new FileInfo(filePath);
                    if (!fi.Exists || fi.Length <= 0) continue;
                    if ((fi.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.Offline | CloudRecallAttrs)) != 0)
                        continue;
                    if (!isVideo && fi.Length > MaxSourceFileBytes)
                        continue;
                    picks.Add(new FolderCandidate(filePath, fi.LastWriteTimeUtc.Ticks, isSvg, isVideo));
                }
                catch { }
            }
        }
        catch { return; }

        for (int i = 0; i < picks.Count; i++)
        {
            if (ct.IsCancellationRequested || Environment.TickCount64 - sliceStart >= BackgroundWarmSliceMs)
                return;
            if (_scheduler.PendingCount > 0 || !_activeJobCts.IsEmpty)
                return;
            if (pauseCheck is not null && pauseCheck(folderPath))
                return;

            var cand = picks[i];
            string childCacheId = cand.IsVideo ? cand.Path + "#vf15" : cand.Path;
            ulong childKey = ThumbnailCache.ComputeKey(childCacheId, cand.ModifiedTicks, FolderCellWidthPx);
            if (_cache.TryGet(childKey, out _))
                continue;

            using var bmp = await DecodeFolderCandidateAsync(cand, ct).ConfigureAwait(false);
        }
    }

    private async Task WarmSingleCandidateAsync(BackgroundWarmCandidate cand, CancellationToken ct)
    {
        if (ct.IsCancellationRequested || string.IsNullOrWhiteSpace(cand.FullPath))
            return;

        // Skip cloud placeholders so inactive tabs never trigger cloud downloads
        try
        {
            var attrs = File.GetAttributes(cand.FullPath);
            if ((attrs & (FileAttributes.Offline | CloudRecallAttrs)) != 0)
                return;
        }
        catch
        {
            return;
        }

        string cacheId = cand.IsVideo ? cand.FullPath + "#vf15" : (cand.IsShortcut ? cand.FullPath + "#sc5" : cand.FullPath);
        ulong key = ThumbnailCache.ComputeKey(cacheId, cand.ModifiedUtcTicks, StandardWidthPx);

        // Skip if already present in persistent disk cache
        if (_cache.TryGet(key, out _))
            return;

        if (ct.IsCancellationRequested)
            return;

        if (cand.IsSvg)
        {
            var svgBitmap = await Dispatcher.UIThread.InvokeAsync(() =>
                SvgRasterizer.RenderFileToBitmap(cand.FullPath, StandardWidthPx, Avalonia.Media.Color.Parse("#60A5FA")));
            if (svgBitmap is null) return;
            try
            {
                if (!ct.IsCancellationRequested)
                    TrySaveToCache(key, svgBitmap);
            }
            finally
            {
                svgBitmap.Dispose();
            }
            return;
        }

        if (cand.IsVideo)
        {
            if (_videoPreview is null || !_videoPreview.IsAvailable)
                return;
            // Avoid spawning ffmpeg on network shares in the background warmer
            if (cand.FullPath.StartsWith(@"\\", StringComparison.Ordinal))
                return;
            byte[]? jpeg = await _videoPreview.ExtractGridThumbnailJpegAsync(cand.FullPath, StandardWidthPx, ct).ConfigureAwait(false);
            if (!ct.IsCancellationRequested && jpeg is { Length: > 0 })
                _cache.Put(key, jpeg);
            return;
        }

        if (OperatingSystem.IsWindows() && ShellThumbnailProvider.IsShellThumbnailExtension(Path.GetExtension(cand.FullPath)))
        {
            ShellThumbnailBitmap? shellThumb = _staDispatcher is not null
                ? await _staDispatcher.InvokeAsync(StaLane.Preview, () =>
                    ShellThumbnailProvider.TryExtractThumbnail(cand.FullPath, StandardWidthPx)).ConfigureAwait(false)
                : ShellThumbnailProvider.TryExtractThumbnail(cand.FullPath, StandardWidthPx);
            if (ct.IsCancellationRequested || shellThumb is not { Width: > 0, Height: > 0 } st)
                return;

            using var wb = new WriteableBitmap(new PixelSize(st.Width, st.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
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
            TrySaveToCache(key, wb);
            return;
        }

        var fi = new FileInfo(cand.FullPath);
        if (!fi.Exists || fi.Length <= 0 || fi.Length > MaxSourceFileBytes)
            return;

        using var fs = new FileStream(
            cand.FullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 64 * 1024);
        if (ct.IsCancellationRequested)
            return;

        using Bitmap? decoded = ImageDecodeHelper.DecodeOrientedToWidth(fs, StandardWidthPx, BitmapInterpolationMode.MediumQuality);
        if (decoded is not null && !ct.IsCancellationRequested)
            TrySaveToCache(key, decoded, preferLossy: true);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _scheduler.ClearAll();
        try { _disposeCts.Cancel(); } catch { }
        try { _cts.Cancel(); } catch { }
        PreemptBackgroundWarm();
        foreach (var cts in _activeJobCts.Values)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        _activeJobCts.Clear();
        _disposeCts.Dispose();
        _cts.Dispose();
        _bgWarmSignal.Dispose();
        lock (_bgWarmLock) { _bgWarmCts.Dispose(); }
        _vfSignal.Dispose();
        lock (_vfLock) { _vfCts.Dispose(); }
        _workSignal.Dispose();
        foreach (var node in _bitmaps.Values)
            node.Value.Bitmap.Dispose();
        _bitmaps.Clear();
        _lru.Clear();
        foreach (var node in _folderPreviews.Values)
            DisposeBitmaps(node.Value.Result.Bitmaps);
        _folderPreviews.Clear();
        _folderLru.Clear();
        foreach (var node in _videoFourFrames.Values)
            DisposeBitmaps(node.Value.Frames);
        _videoFourFrames.Clear();
        _videoFourLru.Clear();
        _videoFourMisses.Clear();
        _failed.Clear();
    }
}
