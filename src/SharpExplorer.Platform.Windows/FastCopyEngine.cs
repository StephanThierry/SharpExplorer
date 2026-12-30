using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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
                bool dstExists = Directory.Exists(targetDir);
                ScanFolder(src, targetDir, dstExists, kind, dstVol, dirs, jobs, conflicts, blockedReadDirs, ref totalBytes, ref replacedBytes);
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

        // Pre-resolve conflicts in memory using already-scanned ConflictItem metadata so skipped
        // files (e.g. 257k unchanged files in a Sync Copy) never hit disk stats, journaling, or Parallel.ForEach.
        Dictionary<string, ConflictItem>? conflictByDst = null;
        if (plan.Conflicts.Count > 0)
        {
            conflictByDst = new Dictionary<string, ConflictItem>(plan.Conflicts.Count, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < plan.Conflicts.Count; i++)
                conflictByDst[plan.Conflicts[i].DestinationPath] = plan.Conflicts[i];
        }

        List<TransferJob> activeJobs;
        long skippedBytes = 0;
        int skippedFiles = 0;
        if (conflictByDst is not null && options.Kind == TransferKind.Copy && (conflictPolicy is not null || conflictChoices is not null))
        {
            activeJobs = new List<TransferJob>(plan.Jobs.Count);
            for (int i = 0; i < plan.Jobs.Count; i++)
            {
                var job = plan.Jobs[i];
                if (conflictByDst.TryGetValue(job.DestinationPath, out var ci)
                    && ShouldSkipConflictInMemory(ci, conflictChoices, conflictPolicy))
                {
                    skippedBytes += job.SizeBytes;
                    skippedFiles++;
                    continue;
                }
                activeJobs.Add(job);
            }
        }
        else
        {
            activeJobs = plan.Jobs as List<TransferJob> ?? [.. plan.Jobs];
        }

        // Phase 2: Optional crash-safe journal (only for active jobs that will actually run)
        TransferJournal? journal = null;
        if (!string.IsNullOrEmpty(options.JournalDirectory) && activeJobs.Count > 0)
        {
            var rec = new TransferJournalRecord
            {
                Kind = options.Kind,
                Verify = effectiveVerify,
                Sources = [.. plan.Sources],
                DestinationDirectory = plan.DestinationDirectory,
                PlannedJobs = activeJobs.Select(j => new JournalEntry(j.SourcePath, j.DestinationPath, j.SizeBytes)).ToList()
            };
            journal = new TransferJournal(options.JournalDirectory, rec);
        }

        var failed = new ConcurrentBag<string>();
        var completed = new ConcurrentBag<(string From, string To)>();
        int requiresElevationFlag = blockedWhole.Count > 0 ? 1 : 0;
        long bytesDone = skippedBytes;
        int filesDone = skippedFiles;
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

        if (skippedFiles > 0)
            onProgress?.Invoke(new CopyExecutionProgress(bytesDone, plan.TotalBytes, filesDone, totalFiles, activeJobs.Count > 0 ? Path.GetFileName(activeJobs[0].SourcePath) : ""));

        var rateLimiter = options.SpeedLimitBytesPerSec > 0
            ? new SharedRateLimiter(options.SpeedLimitBytesPerSec)
            : null;

        // Single shared unmanaged BOOL cancel flag for all CopyFile2 calls in this job (zero per-file ct.Register overhead)
        nint cancelFlagMem = Marshal.AllocHGlobal(sizeof(int));
        Marshal.WriteInt32(cancelFlagMem, cancellationToken.IsCancellationRequested ? 1 : 0);
        using var cancelReg = cancellationToken.Register(static state =>
        {
            unsafe { Volatile.Write(ref *(int*)(nint)state!, 1); }
        }, cancelFlagMem);

        try
        {
            var po = new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = cancellationToken };
            Parallel.ForEach(activeJobs, po, job =>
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

                ConflictItem? conflictItem = null;
                bool mayExist = conflictByDst is not null && conflictByDst.TryGetValue(job.DestinationPath, out conflictItem);
                bool skip = false;
                bool deleteSourceIfMove = false;
                string finalDst = mayExist
                    ? ResolveConflictDestination(job, conflictItem, conflictChoices, conflictCustomNames, conflictPolicy, out skip, out deleteSourceIfMove, onLog)
                    : job.DestinationPath;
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
                        ReportProgressThrottled(Interlocked.Read(ref bytesDone), Volatile.Read(ref filesDone), Path.GetFileName(job.SourcePath));
                        MoveFileWithParentRetry(job.SourcePath, finalDst);
                        Interlocked.Add(ref bytesDone, job.SizeBytes);
                    }
                    else
                    {
                        bool replaceExisting = mayExist && string.Equals(finalDst, job.DestinationPath, StringComparison.OrdinalIgnoreCase);
                        long fileBytesDone = 0;
                        long fileStartTick = Environment.TickCount64;
                        CopyFileFast(
                            job.SourcePath,
                            finalDst,
                            job.SizeBytes,
                            replaceExisting,
                            cancelFlagMem,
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
            Marshal.FreeHGlobal(cancelFlagMem);
        }
    }

    private static bool ShouldSkipConflictInMemory(
        ConflictItem ci,
        IReadOnlyDictionary<string, ConflictChoice>? choices,
        ConflictResolutionPolicy? policy)
    {
        if (policy is not null)
        {
            return policy.Rule switch
            {
                ConflictRule.Skip => true,
                ConflictRule.SkipIdentical when !policy.VerifyWithSha256 =>
                    TransferPlanner.IsLikelyIdentical(ci.SourceSize, ci.SourceModifiedUtc, ci.DestinationSize, ci.DestinationModifiedUtc),
                ConflictRule.ReplaceIfNewer =>
                    ci.SourceModifiedUtc - ci.DestinationModifiedUtc <= TransferPlanner.TimestampTolerance,
                ConflictRule.ReplaceIfDifferentSize =>
                    ci.SourceSize == ci.DestinationSize,
                ConflictRule.KeepOneUnique when !policy.VerifyWithSha256 =>
                    TransferPlanner.IsLikelyIdentical(ci.SourceSize, ci.SourceModifiedUtc, ci.DestinationSize, ci.DestinationModifiedUtc),
                _ => false,
            };
        }

        if (choices is not null && choices.TryGetValue(ci.DestinationPath, out var choice) && choice == ConflictChoice.Skip)
            return true;

        return false;
    }

    private static string ResolveConflictDestination(
        TransferJob job,
        ConflictItem? scannedConflict,
        IReadOnlyDictionary<string, ConflictChoice>? choices,
        IReadOnlyDictionary<string, string>? customNames,
        ConflictResolutionPolicy? policy,
        out bool skip,
        out bool deleteSourceIfMove,
        Action<string>? onLog = null)
    {
        skip = false;
        deleteSourceIfMove = false;
        if (scannedConflict is null && !File.Exists(job.DestinationPath))
            return job.DestinationPath;

        long srcLen = scannedConflict?.SourceSize ?? new FileInfo(job.SourcePath).Length;
        DateTimeOffset srcMod = scannedConflict?.SourceModifiedUtc ?? new FileInfo(job.SourcePath).LastWriteTimeUtc;
        long dstLen = scannedConflict?.DestinationSize ?? new FileInfo(job.DestinationPath).Length;
        DateTimeOffset dstMod = scannedConflict?.DestinationModifiedUtc ?? new FileInfo(job.DestinationPath).LastWriteTimeUtc;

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
                    bool match = policy.VerifyWithSha256
                        ? (srcLen == dstLen && TransferPlanner.VerifyFilesFull(job.SourcePath, job.DestinationPath))
                        : TransferPlanner.IsLikelyIdentical(srcLen, srcMod, dstLen, dstMod);
                    if (match)
                    {
                        skip = true;
                        return job.DestinationPath;
                    }
                    return job.DestinationPath;
                }
                case ConflictRule.ReplaceIfNewer:
                {
                    if (srcMod - dstMod > TransferPlanner.TimestampTolerance)
                        return job.DestinationPath;
                    skip = true;
                    return job.DestinationPath;
                }
                case ConflictRule.ReplaceIfDifferentSize:
                {
                    if (srcLen != dstLen)
                        return job.DestinationPath;
                    skip = true;
                    return job.DestinationPath;
                }
                case ConflictRule.KeepOneUnique:
                {
                    bool match = policy.VerifyWithSha256
                        ? (srcLen == dstLen && TransferPlanner.VerifyFilesFull(job.SourcePath, job.DestinationPath))
                        : TransferPlanner.IsLikelyIdentical(srcLen, srcMod, dstLen, dstMod);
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

    private const uint CopyFileFailIfExists = 0x00000001;
    private const uint CopyFile2CallbackChunkFinished = 2;
    private const int CopyFile2ProgressContinue = 0;
    private const int CopyFile2ProgressCancel = 1;
    private const int HrAccessDenied = unchecked((int)0x80070005);
    private const int HrFileExists = unchecked((int)0x80070050);
    private const int HrAlreadyExists = unchecked((int)0x800700B7);
    private const int HrPathNotFound = unchecked((int)0x80070003);
    private const int HrRequestAborted = unchecked((int)0x800704D3);
    private const int HrOperationAborted = unchecked((int)0x800703E3);
    private const long ProgressCallbackThresholdBytes = 256 * 1024; // 256 KiB: skip unmanaged callback overhead on small files

    [StructLayout(LayoutKind.Explicit, Size = 80)]
    private struct COPYFILE2_MESSAGE
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(72)] public ulong TotalBytesTransferred;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct COPYFILE2_EXTENDED_PARAMETERS
    {
        public uint dwSize;
        public uint dwCopyFlags;
        public int* pfCancel;
        public delegate* unmanaged[Stdcall]<COPYFILE2_MESSAGE*, nint, int> pProgressRoutine;
        public nint pvCallbackContext;
    }

    private sealed class Copy2CallbackState(
        Func<bool> isPaused,
        SharedRateLimiter? rateLimiter,
        Action<long> onBytes,
        CancellationToken ct)
    {
        public long SentBytes;
        public Func<bool> IsPaused { get; } = isPaused;
        public SharedRateLimiter? RateLimiter { get; } = rateLimiter;
        public Action<long> OnBytes { get; } = onBytes;
        public CancellationToken Ct { get; } = ct;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe int CopyFile2ProgressCallback(COPYFILE2_MESSAGE* pMessage, nint pvCallbackContext)
    {
        if (pvCallbackContext == 0 || pMessage is null)
            return CopyFile2ProgressContinue;

        var handle = GCHandle.FromIntPtr(pvCallbackContext);
        if (handle.Target is not Copy2CallbackState state)
            return CopyFile2ProgressContinue;

        if (pMessage->Type == CopyFile2CallbackChunkFinished)
        {
            long total = (long)pMessage->TotalBytesTransferred;
            long delta = total - state.SentBytes;
            if (delta > 0)
            {
                state.SentBytes = total;
                state.OnBytes(delta);
                if (state.RateLimiter is not null)
                {
                    try { state.RateLimiter.Wait((int)Math.Min(int.MaxValue, delta), state.Ct); }
                    catch (OperationCanceledException) { return CopyFile2ProgressCancel; }
                }
            }
        }

        while (state.IsPaused() && !state.Ct.IsCancellationRequested)
            Thread.Sleep(50);

        return state.Ct.IsCancellationRequested ? CopyFile2ProgressCancel : CopyFile2ProgressContinue;
    }

    [DllImport("kernelbase.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CopyFile2(
        string pwszExistingFileName,
        string pwszNewFileName,
        ref COPYFILE2_EXTENDED_PARAMETERS pExtendedParameters);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileExW(string lpExistingFileName, string lpNewFileName, uint dwFlags);

    private const uint MoveFileReplaceExisting = 0x00000001;

    private static string ToWin32Path(string path)
    {
        if (path.Length < 240 || path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return path;
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
            return @"\\?\UNC\" + path[2..];
        return @"\\?\" + path;
    }

    private static void MoveFileWithParentRetry(string src, string dst)
    {
        try
        {
            File.Move(src, dst, overwrite: true);
        }
        catch (DirectoryNotFoundException)
        {
            string? parent = Path.GetDirectoryName(dst);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            File.Move(src, dst, overwrite: true);
        }
    }

    private static void MoveIntoPlaceFast(string fromPath, string toPath)
    {
        string f = ToWin32Path(fromPath);
        string t = ToWin32Path(toPath);
        if (MoveFileExW(f, t, MoveFileReplaceExisting))
            return;

        int err = Marshal.GetLastWin32Error();
        if (err == 5) // Access denied: destination may be read-only
        {
            try
            {
                var attrs = File.GetAttributes(toPath);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(toPath, attrs & ~FileAttributes.ReadOnly);
                    if (MoveFileExW(f, t, MoveFileReplaceExisting))
                        return;
                    err = Marshal.GetLastWin32Error();
                }
            }
            catch { }
        }
        if (err == 5)
            throw new UnauthorizedAccessException($"Access denied replacing '{toPath}'.");
        throw new IOException($"Failed to move '{fromPath}' to '{toPath}' (Win32 error {err}).", unchecked((int)(0x80070000u | (uint)err)));
    }

    private static unsafe int InvokeCopyFile2(
        string srcPath,
        string dstPath,
        long sizeBytes,
        bool failIfExists,
        nint cancelFlagMem,
        SharedRateLimiter? rateLimiter,
        Func<bool> isPaused,
        Action<long> onBytes,
        CancellationToken ct,
        out long reportedBytes)
    {
        reportedBytes = 0;
        bool useCallback = rateLimiter is not null || sizeBytes >= ProgressCallbackThresholdBytes;
        Copy2CallbackState? state = null;
        GCHandle gcHandle = default;

        try
        {
            var p = new COPYFILE2_EXTENDED_PARAMETERS
            {
                dwSize = (uint)sizeof(COPYFILE2_EXTENDED_PARAMETERS),
                dwCopyFlags = failIfExists ? CopyFileFailIfExists : 0u,
                pfCancel = (int*)cancelFlagMem,
                pProgressRoutine = null,
                pvCallbackContext = 0
            };

            if (useCallback)
            {
                state = new Copy2CallbackState(isPaused, rateLimiter, onBytes, ct);
                gcHandle = GCHandle.Alloc(state);
                p.pProgressRoutine = &CopyFile2ProgressCallback;
                p.pvCallbackContext = GCHandle.ToIntPtr(gcHandle);
            }

            int hr = CopyFile2(ToWin32Path(srcPath), ToWin32Path(dstPath), ref p);
            if (state is not null)
                reportedBytes = state.SentBytes;
            return hr;
        }
        finally
        {
            if (gcHandle.IsAllocated)
                gcHandle.Free();
        }
    }

    private static void ThrowForCopyFile2Hr(int hr, string srcPath, string dstPath, CancellationToken ct)
    {
        if (ct.IsCancellationRequested || hr == HrRequestAborted || hr == HrOperationAborted)
            throw new OperationCanceledException(ct);
        if (hr == HrAccessDenied)
            throw new UnauthorizedAccessException($"Access denied copying '{srcPath}' to '{dstPath}'.");
        Marshal.ThrowExceptionForHR(hr);
    }

    private static void CopyFileFast(
        string srcPath,
        string dstPath,
        long sizeBytes,
        bool replaceExisting,
        nint cancelFlagMem,
        CopyVerifyMode verify,
        SharedRateLimiter? rateLimiter,
        bool stripWslZone,
        Func<bool> isPaused,
        Action<long> onBytes,
        CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
        {
            CopyAtomicWithVerifyFallback(srcPath, dstPath, verify, rateLimiter, stripWslZone, isPaused, onBytes, ct);
            return;
        }

        // Fast direct path for brand-new files (zero temp file, zero Hidden attr toggle, zero MoveFileEx,
        // and CopyFile2 preserves attributes, timestamps, and streams in one kernel operation).
        if (!replaceExisting)
        {
            int hr = InvokeCopyFile2(srcPath, dstPath, sizeBytes, failIfExists: true, cancelFlagMem, rateLimiter, isPaused, onBytes, ct, out long reported);
            if (hr == HrPathNotFound)
            {
                string? parent = Path.GetDirectoryName(dstPath);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                hr = InvokeCopyFile2(srcPath, dstPath, sizeBytes, failIfExists: true, cancelFlagMem, rateLimiter, isPaused, onBytes, ct, out reported);
            }

            if (hr == 0)
            {
                long remainder = sizeBytes - reported;
                if (remainder > 0) onBytes(remainder);

                if (verify == CopyVerifyMode.Quick && !TransferPlanner.VerifyFilesQuick(srcPath, dstPath))
                {
                    try { File.Delete(dstPath); } catch { }
                    throw new IOException("Quick verification failed (copied data did not match source).");
                }
                if (verify == CopyVerifyMode.Full && !TransferPlanner.VerifyFilesFull(srcPath, dstPath))
                {
                    try { File.Delete(dstPath); } catch { }
                    throw new IOException("Full SHA-256 verification failed (copied data did not match source).");
                }

                if (stripWslZone && TransferPlanner.IsWslDestination(dstPath))
                    TryRemoveZoneIdentifier(dstPath);
                return;
            }

            if (hr != HrFileExists && hr != HrAlreadyExists)
                ThrowForCopyFile2Hr(hr, srcPath, dstPath, ct);

            // File appeared concurrently at destination; fall through to atomic temp-replace below.
        }

        // Atomic temp-file replace path when overwriting an existing file (crash-safe: existing target
        // stays intact until the copy completes and passes verification).
        string tempPath = $"{dstPath}{TransferJournal.TempFileExtension}";
        try
        {
            int hr = InvokeCopyFile2(srcPath, tempPath, sizeBytes, failIfExists: false, cancelFlagMem, rateLimiter, isPaused, onBytes, ct, out long reported);
            if (hr == HrPathNotFound)
            {
                string? parent = Path.GetDirectoryName(dstPath);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                hr = InvokeCopyFile2(srcPath, tempPath, sizeBytes, failIfExists: false, cancelFlagMem, rateLimiter, isPaused, onBytes, ct, out reported);
            }
            if (hr != 0)
                ThrowForCopyFile2Hr(hr, srcPath, tempPath, ct);

            long remainder = sizeBytes - reported;
            if (remainder > 0) onBytes(remainder);

            if (verify == CopyVerifyMode.Quick && !TransferPlanner.VerifyFilesQuick(srcPath, tempPath))
                throw new IOException("Quick verification failed (copied data did not match source).");
            if (verify == CopyVerifyMode.Full && !TransferPlanner.VerifyFilesFull(srcPath, tempPath))
                throw new IOException("Full SHA-256 verification failed (copied data did not match source).");

            MoveIntoPlaceFast(tempPath, dstPath);

            if (stripWslZone && TransferPlanner.IsWslDestination(dstPath))
                TryRemoveZoneIdentifier(dstPath);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }

    private static void CopyAtomicWithVerifyFallback(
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

    private readonly record struct ScannedFsEntry(string Name, bool IsDirectory, long Length, DateTimeOffset LastWriteUtc);

    private static void ScanFolder(
        string srcDir,
        string dstDir,
        bool dstDirExists,
        TransferKind kind,
        string? dstVol,
        List<string> dirs,
        List<TransferJob> jobs,
        List<ConflictItem> conflicts,
        List<string> blockedReadDirs,
        ref long totalBytes,
        ref long replacedBytes)
    {
        List<ScannedFsEntry> entries;
        try
        {
            var opts = new EnumerationOptions
            {
                IgnoreInaccessible = false,
                RecurseSubdirectories = false,
                ReturnSpecialDirectories = false,
                AttributesToSkip = FileAttributes.None
            };
            var enumerable = new FileSystemEnumerable<ScannedFsEntry>(
                srcDir,
                static (ref FileSystemEntry e) => new ScannedFsEntry(
                    e.FileName.ToString(),
                    e.IsDirectory,
                    e.IsDirectory ? 0L : e.Length,
                    e.LastWriteTimeUtc),
                opts);

            entries = new List<ScannedFsEntry>();
            foreach (var item in enumerable)
                entries.Add(item);
        }
        catch (UnauthorizedAccessException)
        {
            blockedReadDirs.Add(srcDir);
            return;
        }

        // When merging into an existing destination folder, enumerate the destination folder ONCE
        // in a single FindFirstFileExW pass instead of calling File.Exists + FileInfo per file.
        Dictionary<string, ScannedFsEntry>? dstMap = null;
        if (dstDirExists)
        {
            try
            {
                var dstOpts = new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    RecurseSubdirectories = false,
                    ReturnSpecialDirectories = false,
                    AttributesToSkip = FileAttributes.None
                };
                var dstEnum = new FileSystemEnumerable<ScannedFsEntry>(
                    dstDir,
                    static (ref FileSystemEntry e) => new ScannedFsEntry(
                        e.FileName.ToString(),
                        e.IsDirectory,
                        e.IsDirectory ? 0L : e.Length,
                        e.LastWriteTimeUtc),
                    dstOpts);

                dstMap = new Dictionary<string, ScannedFsEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var dItem in dstEnum)
                    dstMap[dItem.Name] = dItem;
            }
            catch
            {
                dstMap = null;
            }
        }

        bool sameVol = string.Equals(Path.GetPathRoot(srcDir), dstVol, StringComparison.OrdinalIgnoreCase);

        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            string srcPath = Path.Combine(srcDir, entry.Name);
            string target = Path.Combine(dstDir, entry.Name);
            if (entry.IsDirectory)
            {
                dirs.Add(target);
                bool subDstExists = dstMap is not null
                    ? (dstMap.TryGetValue(entry.Name, out var dSub) && dSub.IsDirectory)
                    : (dstDirExists && Directory.Exists(target));
                ScanFolder(srcPath, target, subDstExists, kind, dstVol, dirs, jobs, conflicts, blockedReadDirs, ref totalBytes, ref replacedBytes);
            }
            else
            {
                if (dstMap is not null)
                {
                    if (dstMap.TryGetValue(entry.Name, out var dFile) && !dFile.IsDirectory)
                    {
                        conflicts.Add(new ConflictItem(srcPath, target, entry.Length, dFile.Length, entry.LastWriteUtc, dFile.LastWriteUtc));
                        replacedBytes += dFile.Length;
                    }
                }
                else if (dstDirExists && File.Exists(target))
                {
                    var dfi = new FileInfo(target);
                    conflicts.Add(new ConflictItem(srcPath, target, entry.Length, dfi.Length, entry.LastWriteUtc, dfi.LastWriteTimeUtc));
                    replacedBytes += dfi.Length;
                }
                jobs.Add(new TransferJob(srcPath, target, entry.Length, IsDirectory: false, SameVolumeMove: kind == TransferKind.Move && sameVol));
                totalBytes += entry.Length;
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
