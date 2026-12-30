using System.Buffers;
using System.Collections.Concurrent;
using SharpExplorer.Core.Operations;
using SharpExplorer.Core.Settings;

namespace SharpExplorer.Platform.Windows;

public sealed record CopyExecutionOptions(
    TransferKind Kind,
    CopyVerifyMode RequestedVerify,
    DiskKind TargetDisk,
    long SpeedLimitBytesPerSec = 0,
    bool StripWslZoneIdentifier = true,
    string? JournalDirectory = null,
    int MaxThreadsOverride = 0,
    Func<ReadOnlyPolicy>? ReadOnlyMode = null);

public sealed record CopyExecutionProgress(
    long BytesDone,
    long BytesTotal,
    int FilesDone,
    int FilesTotal,
    string CurrentItem,
    long CurrentFileBytesDone = 0,
    long CurrentFileBytesTotal = 0,
    long CurrentFileElapsedMs = 0);

public sealed record CopyExecutionResult(
    bool Succeeded,
    bool Cancelled,
    int FilesCompleted,
    IReadOnlyList<string> FailedItems,
    IReadOnlyList<string> BlockedWholeSourcesForShell,
    IReadOnlyList<(string From, string To)> CompletedPairs,
    string? ErrorMessage = null,
    bool RequiresElevation = false);

/// <summary>
/// Adaptive Windows copy/move engine implementing PLAN.md:
/// - Storage-aware thread scaling (1 for same-volume rename / HDD / USB; 2 network; 4..8 SATA SSD; 4..16 NVMe).
/// - Big-first (>= 8 MiB) + small-file round-robin ordering.
/// - Atomic `.sharpexplorer.tmp` hidden temp replacement on copy/cross-volume move.
/// - Mandatory Quick verification on moves (`Quick`/`Full` on copies).
/// - Optional speed limiting and WSL `:Zone.Identifier` cleanup.
/// - Blocked-`mkdir` whole-folder shell fallback (hands top-level sources whole to `IFileOperation` instead
///   of failing per-file with `0x80070002` when destination mkdir fails with `AccessDenied`).
/// - Crash-safe `.jrn` journal recording.
/// </summary>
public sealed class FastCopyEngine
{
    private const int CopyBufferSize = 1024 * 1024; // 1 MiB pooled buffer (zero LOH churn)

    public TransferPlan BuildPlan(
        TransferKind kind,
        IReadOnlyList<string> sources,
        string destinationDirectory,
        out string? fatalError)
        => BuildPlan(kind, sources, destinationDirectory, out fatalError, out _);

    public TransferPlan BuildPlan(
        TransferKind kind,
        IReadOnlyList<string> sources,
        string destinationDirectory,
        out string? fatalError,
        out List<string> blockedReadDirs)
    {
        fatalError = null;
        blockedReadDirs = new List<string>();
        var dirs = new List<string>();
        var jobs = new List<TransferJob>();
        var conflicts = new List<ConflictItem>();
        long totalBytes = 0;
        long replacedBytes = 0;

        string dstRoot = Path.GetFullPath(destinationDirectory);
        string? dstVol = Path.GetPathRoot(dstRoot);

        foreach (var rawSrc in sources)
        {
            string src = Path.GetFullPath(rawSrc);
            string name = Path.GetFileName(src.TrimEnd('\\', '/'));
            if (string.IsNullOrEmpty(name)) continue;

            if (Directory.Exists(src))
            {
                if (TransferPlanner.IsSelfIntoSelf(src, dstRoot))
                {
                    fatalError = $"Cannot {kind.ToString().ToLowerInvariant()} folder '{name}' into itself or one of its subfolders.";
                    return new TransferPlan(kind, sources, dstRoot, dirs, jobs, conflicts, 0, 0);
                }

                string targetDir = Path.Combine(dstRoot, name);
                if (kind == TransferKind.Copy &&
                    string.Equals(Path.GetFullPath(targetDir).TrimEnd('\\', '/'), src.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                {
                    targetDir = TransferPlanner.MakeKeepBothPath(targetDir, isDirectory: true);
                }
                dirs.Add(targetDir);
                ScanFolder(src, targetDir, kind, dstVol, dirs, jobs, conflicts, blockedReadDirs, ref totalBytes, ref replacedBytes);
            }
            else if (File.Exists(src))
            {
                var fi = new FileInfo(src);
                string dstFile = Path.Combine(dstRoot, name);
                bool sameVol = string.Equals(Path.GetPathRoot(src), dstVol, StringComparison.OrdinalIgnoreCase);

                if (kind == TransferKind.Copy &&
                    string.Equals(Path.GetFullPath(dstFile), src, StringComparison.OrdinalIgnoreCase))
                {
                    dstFile = TransferPlanner.MakeKeepBothPath(dstFile, isDirectory: false);
                }
                else if (File.Exists(dstFile))
                {
                    var dfi = new FileInfo(dstFile);
                    conflicts.Add(new ConflictItem(src, dstFile, fi.Length, dfi.Length, fi.LastWriteTimeUtc, dfi.LastWriteTimeUtc));
                    replacedBytes += dfi.Length;
                }

                jobs.Add(new TransferJob(src, dstFile, fi.Length, IsDirectory: false, SameVolumeMove: kind == TransferKind.Move && sameVol));
                totalBytes += fi.Length;
            }
        }

        var ordered = TransferPlanner.OrderJobs(jobs);
        return new TransferPlan(kind, sources, dstRoot, dirs, ordered, conflicts, totalBytes, replacedBytes);
    }

    public CopyExecutionResult Execute(
        TransferPlan plan,
        CopyExecutionOptions options,
        IReadOnlyDictionary<string, ConflictChoice>? conflictChoices,
        IReadOnlyDictionary<string, string>? conflictCustomNames,
        Func<bool> isPaused,
        Action<CopyExecutionProgress>? onProgress,
        CancellationToken cancellationToken,
        Action<string>? onLog = null,
        ConflictResolutionPolicy? conflictPolicy = null)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var effectiveVerify = TransferPlanner.EffectiveVerifyMode(options.Kind, options.RequestedVerify);
        bool allSameVolMove = plan.Jobs.Count > 0 && plan.Jobs.All(j => j.SameVolumeMove);
        int threads = options.MaxThreadsOverride > 0
            ? options.MaxThreadsOverride
            : TransferPlanner.RecommendedThreads(options.Kind, allSameVolMove, options.TargetDisk);

        onLog?.Invoke($"Execute started: kind={options.Kind}, verify={effectiveVerify}, disk={options.TargetDisk}, threads={threads}, sameVolMove={allSameVolMove}, dirs={plan.DirectoriesToCreate.Count}, jobs={plan.Jobs.Count}, bytes={plan.TotalBytes}");

        // Phase 1: Create planned directories, tracking blocked roots for whole-folder shell elevation fallback
        var blockedDirs = new List<string>();
        foreach (var dir in plan.DirectoriesToCreate)
        {
            if (BlockedDirectoryFallbackPlanner.IsUnderAnyRoot(dir, blockedDirs))
                continue;
            try
            {
                Directory.CreateDirectory(dir);
            }
            catch (Exception ex) when (!Directory.Exists(dir))
            {
                blockedDirs.Add(dir);
                onLog?.Invoke($"Blocked dir: {dir} ({ex.Message})");
            }
        }
        onLog?.Invoke($"Phase 1 done in {sw.ElapsedMilliseconds}ms (blockedDirs={blockedDirs.Count})");

        var blockedWhole = BlockedDirectoryFallbackPlanner.WholeSourcesForBlockedDirs(
            plan.Sources, plan.DestinationDirectory, [], blockedDirs);
        var blockedRoots = blockedWhole
            .Select(s => Path.GetFileName(s.TrimEnd('\\', '/')))
            .Where(n => !string.IsNullOrEmpty(n))
            .Select(n => Path.Combine(plan.DestinationDirectory, n))
            .ToList();

        if (blockedRoots.Count > 0 && plan.Jobs.All(j => BlockedDirectoryFallbackPlanner.IsUnderAnyRoot(j.DestinationPath, blockedRoots)))
        {
            return new CopyExecutionResult(
                Succeeded: false,
                Cancelled: false,
                FilesCompleted: 0,
                FailedItems: [],
                BlockedWholeSourcesForShell: blockedWhole,
                CompletedPairs: [],
                ErrorMessage: "Requires Admin privileges to write to the destination folder.",
                RequiresElevation: true);
        }

        // Phase 2: Optional crash-safe journal
        TransferJournal? journal = null;
        if (!string.IsNullOrEmpty(options.JournalDirectory))
        {
            var rec = new TransferJournalRecord
            {
                Kind = options.Kind,
                Verify = effectiveVerify,
                Sources = [.. plan.Sources],
                DestinationDirectory = plan.DestinationDirectory,
                PlannedJobs = plan.Jobs.Select(j => new JournalEntry(j.SourcePath, j.DestinationPath, j.SizeBytes)).ToList()
            };
            journal = new TransferJournal(options.JournalDirectory, rec);
        }

        var failed = new ConcurrentBag<string>();
        var completed = new ConcurrentBag<(string From, string To)>();
        int requiresElevationFlag = blockedWhole.Count > 0 ? 1 : 0;
        long bytesDone = 0;
        int filesDone = 0;
        int totalFiles = plan.Jobs.Count;
        long lastProgressTick = 0;
        void ReportProgressThrottled(long totalBytes, int fd, string item, long fDone = 0, long fTotal = 0, long fElapsedMs = 0)
        {
            if (onProgress is null) return;
            long now = Environment.TickCount64;
            long prev = Interlocked.Read(ref lastProgressTick);
            if (fd < totalFiles && (now - prev < 50 || Interlocked.CompareExchange(ref lastProgressTick, now, prev) != prev))
                return;
            onProgress(new CopyExecutionProgress(totalBytes, plan.TotalBytes, fd, totalFiles, item, fDone, fTotal, fElapsedMs));
        }

        var rateLimiter = options.SpeedLimitBytesPerSec > 0
            ? new SharedRateLimiter(options.SpeedLimitBytesPerSec)
            : null;

        try
        {
            var po = new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = cancellationToken };
            Parallel.ForEach(plan.Jobs, po, job =>
            {
                while (isPaused() && !cancellationToken.IsCancellationRequested)
                    Thread.Sleep(50);

                if (cancellationToken.IsCancellationRequested)
                    return;

                if (blockedRoots.Count > 0 && BlockedDirectoryFallbackPlanner.IsUnderAnyRoot(job.DestinationPath, blockedRoots))
                    return;

                bool isReadOnly = options.Kind == TransferKind.Move && IsReadOnlyFile(job.SourcePath);
                var roPolicy = isReadOnly
                    ? (options.ReadOnlyMode?.Invoke() ?? ReadOnlyPolicy.RemoveAttribute)
                    : ReadOnlyPolicy.RemoveAttribute;

                if (roPolicy == ReadOnlyPolicy.Skip)
                {
                    long total = Interlocked.Add(ref bytesDone, job.SizeBytes);
                    int fd = Interlocked.Increment(ref filesDone);
                    journal?.MarkCompleted(job.SourcePath);
                    ReportProgressThrottled(total, fd, Path.GetFileName(job.SourcePath));
                    return;
                }

                bool keepReadOnlySource = roPolicy == ReadOnlyPolicy.CopyKeepSource;

                string finalDst = ResolveConflictDestination(job, conflictChoices, conflictCustomNames, conflictPolicy, out bool skip, out bool deleteSourceIfMove, onLog);
                if (skip)
                {
                    if (deleteSourceIfMove && options.Kind == TransferKind.Move && !keepReadOnlySource)
                    {
                        try
                        {
                            DeleteSourceFileSafe(job.SourcePath);
                        }
                        catch (Exception ex)
                        {
                            failed.Add($"{job.SourcePath}: {ex.Message}");
                            onLog?.Invoke($"FAILED delete source after skip: {job.SourcePath} ({ex.Message})");
                            return;
                        }
                    }
                    long totalSkip = Interlocked.Add(ref bytesDone, job.SizeBytes);
                    int fdSkip = Interlocked.Increment(ref filesDone);
                    journal?.MarkCompleted(job.SourcePath);
                    ReportProgressThrottled(totalSkip, fdSkip, Path.GetFileName(job.SourcePath));
                    return;
                }

                try
                {
                    if (job.SameVolumeMove && !keepReadOnlySource && string.Equals(Path.GetPathRoot(job.SourcePath), Path.GetPathRoot(finalDst), StringComparison.OrdinalIgnoreCase))
                    {
                        string? parent = Path.GetDirectoryName(finalDst);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                        ReportProgressThrottled(Interlocked.Read(ref bytesDone), Volatile.Read(ref filesDone), Path.GetFileName(job.SourcePath));
                        File.Move(job.SourcePath, finalDst, overwrite: true);
                        Interlocked.Add(ref bytesDone, job.SizeBytes);
                    }
                    else
                    {
                        long fileBytesDone = 0;
                        long fileStartTick = Environment.TickCount64;
                        CopyAtomicWithVerify(
                            job.SourcePath,
                            finalDst,
                            effectiveVerify,
                            rateLimiter,
                            options.StripWslZoneIdentifier,
                            isPaused,
                            b =>
                            {
                                fileBytesDone += b;
                                long total = Interlocked.Add(ref bytesDone, b);
                                ReportProgressThrottled(total, Volatile.Read(ref filesDone), Path.GetFileName(job.SourcePath), fileBytesDone, job.SizeBytes, Environment.TickCount64 - fileStartTick);
                            },
                            cancellationToken);

                        if (options.Kind == TransferKind.Move && !keepReadOnlySource)
                            DeleteSourceFileSafe(job.SourcePath);
                    }

                    completed.Add((job.SourcePath, finalDst));
                    journal?.MarkCompleted(job.SourcePath);
                    int fd = Interlocked.Increment(ref filesDone);
                    ReportProgressThrottled(Interlocked.Read(ref bytesDone), fd, Path.GetFileName(job.SourcePath), job.SizeBytes, job.SizeBytes, 0);
                }
                catch (OperationCanceledException)
                {
                    // Handled below
                }
                catch (UnauthorizedAccessException ex)
                {
                    Interlocked.Exchange(ref requiresElevationFlag, 1);
                    failed.Add($"{job.SourcePath}: {ex.Message}");
                    onLog?.Invoke($"ACCESS DENIED: {job.SourcePath} -> {finalDst} ({ex.Message})");
                }
                catch (Exception ex)
                {
                    failed.Add($"{job.SourcePath}: {ex.Message}");
                    onLog?.Invoke($"FAILED: {job.SourcePath} -> {finalDst} ({ex.Message})");
                }
            });

            if (cancellationToken.IsCancellationRequested)
            {
                journal?.FlushNow();
                onLog?.Invoke($"Execute cancelled after {sw.ElapsedMilliseconds}ms (filesDone={filesDone}, failed={failed.Count})");
                return new CopyExecutionResult(false, true, filesDone, [.. failed], blockedWhole, [.. completed]);
            }

            // Clean up empty source folders after a Move (leaves non-empty folders untouched)
            if (options.Kind == TransferKind.Move)
            {
                onLog?.Invoke($"Cleaning up empty source folders ({plan.Sources.Count} roots)...");
                foreach (var src in plan.Sources)
                {
                    if (Directory.Exists(src) && !blockedWhole.Contains(src, StringComparer.OrdinalIgnoreCase))
                        TryRemoveEmptyTree(src);
                }
            }

            journal?.DeleteOnFinish();
            bool needsElevation = Volatile.Read(ref requiresElevationFlag) != 0;
            bool ok = failed.IsEmpty && blockedWhole.Count == 0;
            onLog?.Invoke($"Execute finished in {sw.ElapsedMilliseconds}ms (filesDone={filesDone}, failed={failed.Count}, requiresElevation={needsElevation})");
            return new CopyExecutionResult(
                ok,
                false,
                filesDone,
                [.. failed],
                blockedWhole,
                [.. completed],
                ok ? null : (needsElevation ? "Requires Admin privileges for one or more items." : $"{failed.Count} item(s) failed."),
                RequiresElevation: needsElevation);
        }
        catch (OperationCanceledException)
        {
            journal?.FlushNow();
            return new CopyExecutionResult(false, true, filesDone, [.. failed], blockedWhole, [.. completed]);
        }
        finally
        {
            journal?.Dispose();
        }
    }

    private static string ResolveConflictDestination(
        TransferJob job,
        IReadOnlyDictionary<string, ConflictChoice>? choices,
        IReadOnlyDictionary<string, string>? customNames,
        ConflictResolutionPolicy? policy,
        out bool skip,
        out bool deleteSourceIfMove,
        Action<string>? onLog = null)
    {
        skip = false;
        deleteSourceIfMove = false;
        if (!File.Exists(job.DestinationPath))
            return job.DestinationPath;

        if (policy is not null)
        {
            switch (policy.Rule)
            {
                case ConflictRule.Skip:
                    skip = true;
                    return job.DestinationPath;
                case ConflictRule.Replace:
                    return job.DestinationPath;
                case ConflictRule.KeepBoth:
                    return TransferPlanner.MakeKeepBothPath(job.DestinationPath);
                case ConflictRule.SkipIdentical:
                {
                    var srcInfo = new FileInfo(job.SourcePath);
                    var dstInfo = new FileInfo(job.DestinationPath);
                    bool match = policy.VerifyWithSha256
                        ? (srcInfo.Length == dstInfo.Length && TransferPlanner.VerifyFilesFull(job.SourcePath, job.DestinationPath))
                        : TransferPlanner.IsLikelyIdentical(srcInfo.Length, srcInfo.LastWriteTimeUtc, dstInfo.Length, dstInfo.LastWriteTimeUtc);
                    if (match)
                    {
                        skip = true;
                        return job.DestinationPath;
                    }
                    return job.DestinationPath;
                }
                case ConflictRule.ReplaceIfNewer:
                {
                    var srcInfo = new FileInfo(job.SourcePath);
                    var dstInfo = new FileInfo(job.DestinationPath);
                    if (srcInfo.LastWriteTimeUtc - dstInfo.LastWriteTimeUtc > TransferPlanner.TimestampTolerance)
                        return job.DestinationPath;
                    skip = true;
                    return job.DestinationPath;
                }
                case ConflictRule.ReplaceIfDifferentSize:
                {
                    var srcInfo = new FileInfo(job.SourcePath);
                    var dstInfo = new FileInfo(job.DestinationPath);
                    if (srcInfo.Length != dstInfo.Length)
                        return job.DestinationPath;
                    skip = true;
                    return job.DestinationPath;
                }
                case ConflictRule.KeepOneUnique:
                {
                    var srcInfo = new FileInfo(job.SourcePath);
                    var dstInfo = new FileInfo(job.DestinationPath);
                    bool match = policy.VerifyWithSha256
                        ? (srcInfo.Length == dstInfo.Length && TransferPlanner.VerifyFilesFull(job.SourcePath, job.DestinationPath))
                        : TransferPlanner.IsLikelyIdentical(srcInfo.Length, srcInfo.LastWriteTimeUtc, dstInfo.Length, dstInfo.LastWriteTimeUtc);
                    if (match)
                    {
                        skip = true;
                        deleteSourceIfMove = true;
                        return job.DestinationPath;
                    }
                    return TransferPlanner.MakeNumberedPath(job.DestinationPath);
                }
            }
        }

        var choice = ConflictChoice.Replace;
        if (choices is not null && choices.TryGetValue(job.DestinationPath, out var c))
            choice = c;

        switch (choice)
        {
            case ConflictChoice.Skip:
                skip = true;
                return job.DestinationPath;
            case ConflictChoice.KeepBoth:
                return TransferPlanner.MakeKeepBothPath(job.DestinationPath);
            case ConflictChoice.RenameNumbered:
                return TransferPlanner.MakeNumberedPath(job.DestinationPath);
            case ConflictChoice.KeepOneUnique:
                onLog?.Invoke($"KeepOneUnique SHA-256 compare: {job.SourcePath} vs {job.DestinationPath}");
                if (TransferPlanner.VerifyFilesFull(job.SourcePath, job.DestinationPath))
                {
                    skip = true;
                    deleteSourceIfMove = true;
                    return job.DestinationPath;
                }
                return TransferPlanner.MakeNumberedPath(job.DestinationPath);
            case ConflictChoice.Rename when customNames is not null && customNames.TryGetValue(job.DestinationPath, out var custom) && !string.IsNullOrWhiteSpace(custom):
                return Path.Combine(Path.GetDirectoryName(job.DestinationPath) ?? "", custom);
            default:
                return job.DestinationPath;
        }
    }

    private sealed class SharedRateLimiter(long bytesPerSecond)
    {
        private readonly object _gate = new();
        private long _windowBytes;
        private long _windowStart = Environment.TickCount64;

        public void Wait(int bytesWritten, CancellationToken ct)
        {
            if (bytesPerSecond <= 0 || bytesWritten <= 0) return;
            int sleepMs = 0;
            lock (_gate)
            {
                _windowBytes += bytesWritten;
                long elapsedMs = Math.Max(1, Environment.TickCount64 - _windowStart);
                long expectedMs = _windowBytes * 1000L / bytesPerSecond;
                if (expectedMs > elapsedMs)
                    sleepMs = (int)Math.Min(250, expectedMs - elapsedMs);
                if (elapsedMs >= 1000 && sleepMs == 0)
                {
                    _windowBytes = 0;
                    _windowStart = Environment.TickCount64;
                }
            }
            if (sleepMs > 0)
            {
                ct.ThrowIfCancellationRequested();
                Thread.Sleep(sleepMs);
            }
        }
    }

    private static void CopyAtomicWithVerify(
        string srcPath,
        string dstPath,
        CopyVerifyMode verify,
        SharedRateLimiter? rateLimiter,
        bool stripWslZone,
        Func<bool> isPaused,
        Action<long> onBytes,
        CancellationToken ct)
    {
        string? parent = Path.GetDirectoryName(dstPath);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

        string tempPath = $"{dstPath}{TransferJournal.TempFileExtension}";
        var srcInfo = new FileInfo(srcPath);
        var srcShare = srcInfo.Length >= TransferPlanner.SourceLockThresholdBytes ? FileShare.Read : FileShare.ReadWrite;

        byte[] buffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
        try
        {
            using (var src = new FileStream(srcPath, FileMode.Open, FileAccess.Read, srcShare, CopyBufferSize, FileOptions.SequentialScan))
            using (var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, CopyBufferSize))
            {
                try
                {
                    File.SetAttributes(tempPath, File.GetAttributes(tempPath) | FileAttributes.Hidden);
                }
                catch
                {
                    // Best effort on filesystems/shares that reject attribute updates
                }

                int read;
                while ((read = src.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    while (isPaused())
                    {
                        ct.ThrowIfCancellationRequested();
                        Thread.Sleep(50);
                    }

                    dst.Write(buffer, 0, read);
                    onBytes(read);
                    rateLimiter?.Wait(read, ct);
                }
                dst.Flush(flushToDisk: false);
            }

            if (verify == CopyVerifyMode.Quick && !TransferPlanner.VerifyFilesQuick(srcPath, tempPath))
                throw new IOException("Quick verification failed (copied data did not match source).");
            if (verify == CopyVerifyMode.Full && !TransferPlanner.VerifyFilesFull(srcPath, tempPath))
                throw new IOException("Full SHA-256 verification failed (copied data did not match source).");

            try
            {
                var attrs = File.GetAttributes(tempPath);
                if ((attrs & FileAttributes.Hidden) != 0)
                    File.SetAttributes(tempPath, attrs & ~FileAttributes.Hidden);
            }
            catch
            {
                // Best effort
            }

            File.Move(tempPath, dstPath, overwrite: true);
            try
            {
                File.SetLastWriteTimeUtc(dstPath, srcInfo.LastWriteTimeUtc);
            }
            catch
            {
                // Best effort: never abort a completed move if destination rejects timestamp updates
            }

            if (stripWslZone && TransferPlanner.IsWslDestination(dstPath))
                TryRemoveZoneIdentifier(dstPath);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static int CountReadOnlySources(TransferPlan plan)
    {
        int count = 0;
        for (int i = 0; i < plan.Jobs.Count; i++)
        {
            if (IsReadOnlyFile(plan.Jobs[i].SourcePath))
                count++;
        }
        return count;
    }

    private static bool IsReadOnlyFile(string path)
    {
        try
        {
            return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0;
        }
        catch
        {
            return false;
        }
    }

    private static void DeleteSourceFileSafe(string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
        }
        catch
        {
            // Best effort before delete
        }
        File.Delete(path);
    }

    private static void ScanFolder(
        string srcDir,
        string dstDir,
        TransferKind kind,
        string? dstVol,
        List<string> dirs,
        List<TransferJob> jobs,
        List<ConflictItem> conflicts,
        List<string> blockedReadDirs,
        ref long totalBytes,
        ref long replacedBytes)
    {
        IEnumerable<string> entries;
        try
        {
            entries = Directory.EnumerateFileSystemEntries(srcDir);
        }
        catch (UnauthorizedAccessException)
        {
            blockedReadDirs.Add(srcDir);
            return;
        }

        foreach (var entry in entries)
        {
            string name = Path.GetFileName(entry);
            string target = Path.Combine(dstDir, name);
            if (Directory.Exists(entry))
            {
                dirs.Add(target);
                ScanFolder(entry, target, kind, dstVol, dirs, jobs, conflicts, blockedReadDirs, ref totalBytes, ref replacedBytes);
            }
            else if (File.Exists(entry))
            {
                try
                {
                    var fi = new FileInfo(entry);
                    bool sameVol = string.Equals(Path.GetPathRoot(entry), dstVol, StringComparison.OrdinalIgnoreCase);
                    if (File.Exists(target))
                    {
                        var dfi = new FileInfo(target);
                        conflicts.Add(new ConflictItem(entry, target, fi.Length, dfi.Length, fi.LastWriteTimeUtc, dfi.LastWriteTimeUtc));
                        replacedBytes += dfi.Length;
                    }
                    jobs.Add(new TransferJob(entry, target, fi.Length, IsDirectory: false, SameVolumeMove: kind == TransferKind.Move && sameVol));
                    totalBytes += fi.Length;
                }
                catch (UnauthorizedAccessException)
                {
                    blockedReadDirs.Add(entry);
                }
            }
        }
    }

    private static void TryRemoveZoneIdentifier(string dstPath)
    {
        try
        {
            string ads = dstPath + ":Zone.Identifier";
            if (File.Exists(ads)) File.Delete(ads);
        }
        catch
        {
            // Optional best-effort cleanup
        }
    }

    private static void TryRemoveEmptyTree(string dir)
    {
        try
        {
            foreach (var sub in Directory.GetDirectories(dir))
                TryRemoveEmptyTree(sub);
            if (!Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
        catch
        {
            // Keep folder if non-empty or locked
        }
    }
}
