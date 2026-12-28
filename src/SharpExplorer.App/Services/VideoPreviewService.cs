using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using SharpExplorer.Core.Cache;

namespace SharpExplorer.App.Services;

/// <summary>
/// Non-blocking, NativeAOT-safe video metadata probe and progressive screenshot extractor
/// backed by `ffprobe`/`ffmpeg` and a persistent FNV-1a cache in `%LocalAppData%\SharpExplorer\video-thumbs`.
/// </summary>
public sealed class VideoPreviewService : IDisposable
{
    public const int FrameWidthPx = 640;
    private const string WindowsFfmpegDownloadUrl = "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip";

    private string? _ffmpegPath;
    private string? _ffprobePath;
    private readonly ThumbnailCache _cache;
    public double GridThumbnailSeekSeconds { get; set; } = VideoPreviewHelper.GridThumbnailSeekSeconds;
    private readonly SemaphoreSlim _frameLimiter = new(2);
    private bool _disposed;

    public string? DiskCacheDirectory { get; }

    public static string LocalFfmpegDirectory
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SharpExplorer", "ffmpeg");

    public void RefreshToolPaths()
    {
        _ffmpegPath = ResolveToolPath("ffmpeg");
        _ffprobePath = ResolveToolPath("ffprobe");
    }

    public static async Task<(bool Succeeded, string Message)> DownloadAndInstallFfmpegAsync(
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows())
            return (false, "Automatic FFmpeg download is currently supported on Windows only. Please install ffmpeg via your package manager.");

        string targetDir = LocalFfmpegDirectory;
        string tempZip = Path.Combine(targetDir, $"ffmpeg-download-{Environment.ProcessId}.zip");
        try
        {
            Directory.CreateDirectory(targetDir);
            progress?.Report("Downloading FFmpeg…");

            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            using var resp = await http.GetAsync(WindowsFfmpegDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            long total = resp.Content.Headers.ContentLength ?? -1;
            long received = 0;
            int lastPct = -1;

            await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buf = new byte[81920];
                int read;
                while ((read = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
                    received += read;
                    if (total > 0)
                    {
                        int pct = (int)(received * 100 / total);
                        if (pct != lastPct && pct % 2 == 0)
                        {
                            lastPct = pct;
                            progress?.Report($"Downloading FFmpeg… {pct}%");
                        }
                    }
                }
            }

            progress?.Report("Extracting FFmpeg…");
            bool gotFfmpeg = false;
            using (var zip = ZipFile.OpenRead(tempZip))
            {
                foreach (var entry in zip.Entries)
                {
                    string fileName = Path.GetFileName(entry.FullName);
                    if (!fileName.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase)
                        && !fileName.Equals("ffprobe.exe", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string outPath = Path.Combine(targetDir, fileName);
                    entry.ExtractToFile(outPath, overwrite: true);
                    if (fileName.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
                        gotFfmpeg = true;
                }
            }

            if (!gotFfmpeg)
                return (false, "Downloaded archive did not contain ffmpeg.exe.");

            return (true, "FFmpeg installed successfully.");
        }
        catch (OperationCanceledException)
        {
            return (false, "FFmpeg download cancelled.");
        }
        catch (Exception ex)
        {
            return (false, $"FFmpeg download failed: {ex.Message}");
        }
        finally
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
        }
    }

    public VideoPreviewService()
    {
        _ffmpegPath = ResolveToolPath("ffmpeg");
        _ffprobePath = ResolveToolPath("ffprobe");

        string? diskDir = null;
        try
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localApp))
                diskDir = Path.Combine(localApp, "SharpExplorer", "video-thumbs");
        }
        catch
        {
            diskDir = null;
        }
        DiskCacheDirectory = diskDir;

        _cache = new ThumbnailCache(maxMemoryBytes: 32L * 1024 * 1024, diskCacheDir: diskDir);
    }

    public (int FileCount, long TotalBytes) GetDiskCacheStats() => _cache.GetDiskCacheStats();

    public void ClearCache()
    {
        if (!_disposed)
            _cache.ClearDiskCache();
    }

    public bool IsAvailable => !_disposed && !string.IsNullOrEmpty(_ffmpegPath);

    public async Task<VideoMetadata?> ProbeMetadataAsync(string fullPath, CancellationToken ct)
    {
        if (_disposed || string.IsNullOrEmpty(_ffprobePath) || ct.IsCancellationRequested)
            return null;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _ffprobePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-v");
            psi.ArgumentList.Add("error");
            psi.ArgumentList.Add("-select_streams");
            psi.ArgumentList.Add("v:0");
            psi.ArgumentList.Add("-show_entries");
            psi.ArgumentList.Add("format=duration:stream=width,height,codec_name");
            psi.ArgumentList.Add("-of");
            psi.ArgumentList.Add("default=noprint_wrappers=1");
            psi.ArgumentList.Add(fullPath);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));
            var linkedCt = timeoutCts.Token;

            using var proc = Process.Start(psi);
            if (proc is null) return null;

            using var killReg = linkedCt.Register(() => TryKill(proc));

            var outTask = proc.StandardOutput.ReadToEndAsync(linkedCt);
            var errTask = proc.StandardError.ReadToEndAsync(linkedCt);
            await proc.WaitForExitAsync(linkedCt).ConfigureAwait(false);
            string stdout = await outTask.ConfigureAwait(false);
            _ = await errTask.ConfigureAwait(false);

            if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
                return null;

            return VideoPreviewHelper.ParseFfprobeKeyValue(stdout);
        }
        catch
        {
            return null;
        }
    }

    public async Task<byte[]?> ExtractFrameJpegAsync(
        string fullPath,
        long modifiedUtcTicks,
        int percent,
        double timestampSeconds,
        CancellationToken ct)
    {
        if (_disposed || string.IsNullOrEmpty(_ffmpegPath) || ct.IsCancellationRequested)
            return null;

        ulong key = ThumbnailCache.ComputeKey($"{fullPath}#vf{percent}", modifiedUtcTicks, FrameWidthPx);
        if (_cache.TryGet(key, out byte[] cached) && cached.Length > 0)
            return cached;

        bool acquired = false;
        try
        {
            await _frameLimiter.WaitAsync(ct).ConfigureAwait(false);
            acquired = true;
            if (ct.IsCancellationRequested) return null;

            // Re-check cache after waiting on semaphore
            if (_cache.TryGet(key, out cached) && cached.Length > 0)
                return cached;

            byte[]? jpeg = await RunFfmpegFrameAsync(fullPath, timestampSeconds, FrameWidthPx, ct).ConfigureAwait(false);
            if ((jpeg is null || jpeg.Length == 0) && timestampSeconds > 0 && !ct.IsCancellationRequested)
                jpeg = await RunFfmpegFrameAsync(fullPath, 0.0, FrameWidthPx, ct).ConfigureAwait(false);

            if (jpeg is { Length: > 0 } && !ct.IsCancellationRequested)
            {
                _cache.Put(key, jpeg);
                return jpeg;
            }
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (acquired && !_disposed)
            {
                try { _frameLimiter.Release(); } catch (ObjectDisposedException) { }
            }
        }
    }

    public async Task<byte[]?> ExtractGridThumbnailJpegAsync(string fullPath, int maxWidthPx, CancellationToken ct)
    {
        if (_disposed || string.IsNullOrEmpty(_ffmpegPath) || ct.IsCancellationRequested)
            return null;

        bool acquired = false;
        try
        {
            await _frameLimiter.WaitAsync(ct).ConfigureAwait(false);
            acquired = true;
            if (ct.IsCancellationRequested) return null;

            int width = Math.Clamp(maxWidthPx, 120, 1280);
            double duration = 0;
            try
            {
                if (!MediaDurationReader.TryReadDurationSeconds(fullPath, out duration))
                    duration = 0;
            }
            catch
            {
                duration = 0;
            }

            double seekSec = VideoPreviewHelper.ComputeGridThumbnailTimestamp(duration, GridThumbnailSeekSeconds);
            byte[]? jpeg = await RunFfmpegFrameAsync(fullPath, seekSec, width, ct).ConfigureAwait(false);
            if ((jpeg is null || jpeg.Length == 0) && seekSec > 2.0 && !ct.IsCancellationRequested)
                jpeg = await RunFfmpegFrameAsync(fullPath, 2.0, width, ct).ConfigureAwait(false);
            if ((jpeg is null || jpeg.Length == 0) && seekSec > 0.0 && !ct.IsCancellationRequested)
                jpeg = await RunFfmpegFrameAsync(fullPath, 0.0, width, ct).ConfigureAwait(false);

            return jpeg is { Length: > 0 } ? jpeg : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (acquired && !_disposed)
            {
                try { _frameLimiter.Release(); } catch (ObjectDisposedException) { }
            }
        }
    }

    private async Task<byte[]?> RunFfmpegFrameAsync(string fullPath, double timestampSeconds, int maxWidthPx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(_ffmpegPath)) return null;

        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-nostdin");
        psi.ArgumentList.Add("-ss");
        psi.ArgumentList.Add(timestampSeconds.ToString("0.###", CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(fullPath);
        psi.ArgumentList.Add("-frames:v");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-vf");
        psi.ArgumentList.Add($"scale='min({maxWidthPx},iw)':-2");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("image2pipe");
        psi.ArgumentList.Add("-vcodec");
        psi.ArgumentList.Add("mjpeg");
        psi.ArgumentList.Add("-q:v");
        psi.ArgumentList.Add("4");
        psi.ArgumentList.Add("pipe:1");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(12));
        var linkedCt = timeoutCts.Token;

        using var proc = Process.Start(psi);
        if (proc is null) return null;

        using var killReg = linkedCt.Register(() => TryKill(proc));

        using var ms = new MemoryStream(32 * 1024);
        var copyTask = proc.StandardOutput.BaseStream.CopyToAsync(ms, linkedCt);
        var errTask = proc.StandardError.ReadToEndAsync(linkedCt);

        await Task.WhenAll(copyTask, proc.WaitForExitAsync(linkedCt)).ConfigureAwait(false);
        _ = await errTask.ConfigureAwait(false);

        return proc.ExitCode == 0 && ms.Length > 0 ? ms.ToArray() : null;
    }

    private static void TryKill(Process proc)
    {
        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch
        {
            // Process may already have exited
        }
    }

    private static string? ResolveToolPath(string toolName)
    {
        string exeName = OperatingSystem.IsWindows() ? $"{toolName}.exe" : toolName;

        // 1. Check PATH
        try
        {
            string? pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrWhiteSpace(pathEnv))
            {
                foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    string candidate = Path.Combine(dir.Trim(), exeName);
                    if (File.Exists(candidate))
                        return candidate;
                }
            }
        }
        catch { }

        if (!OperatingSystem.IsWindows())
            return null;

        // 2. Check SharpExplorer's local downloaded FFmpeg folder
        try
        {
            string localTool = Path.Combine(LocalFfmpegDirectory, exeName);
            if (File.Exists(localTool))
                return localTool;
        }
        catch { }

        // 3. Check WinGet Gyan.FFmpeg packages folder
        try
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string wingetPkgs = Path.Combine(localApp, "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(wingetPkgs))
            {
                foreach (string pkgDir in Directory.EnumerateDirectories(wingetPkgs, "Gyan.FFmpeg*"))
                {
                    foreach (string match in Directory.EnumerateFiles(pkgDir, exeName, SearchOption.AllDirectories))
                        return match;
                }
            }
        }
        catch { }

        // 3. Common static install paths
        string[] fallbacks =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ffmpeg", "bin", exeName),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FFmpeg", "bin", exeName),
        ];
        foreach (string f in fallbacks)
        {
            try
            {
                if (File.Exists(f))
                    return f;
            }
            catch { }
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _frameLimiter.Dispose();
    }
}
