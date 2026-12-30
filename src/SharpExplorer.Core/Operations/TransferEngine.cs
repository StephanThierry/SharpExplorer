using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using SharpExplorer.Core.Model;
using SharpExplorer.Core.Settings;

namespace SharpExplorer.Core.Operations;

public enum TransferKind : byte
{
    Copy = 0,
    Move = 1,
}

public enum DiskKind : byte
{
    Unknown = 0,
    Hdd = 1,
    UsbStick = 2,
    Network = 3,
    SataSsd = 4,
    NvmeSsd = 5,
}

public enum ConflictChoice : byte
{
    Unresolved = 0,
    Replace = 1,
    Skip = 2,
    KeepBoth = 3,
    Rename = 4,
    RenameNumbered = 5,
    KeepOneUnique = 6,
}

public enum ConflictRule : byte
{
    Skip = 0,
    SkipIdentical = 1,
    Replace = 2,
    ReplaceIfNewer = 3,
    ReplaceIfDifferentSize = 4,
    KeepBoth = 5,
    KeepOneUnique = 6,
}

public sealed record ConflictResolutionPolicy(
    ConflictRule Rule = ConflictRule.SkipIdentical,
    bool VerifyWithSha256 = false);

public sealed record ConflictSummary(
    int TotalCount,
    int IdenticalCount,
    int SourceNewerCount,
    int SourceOlderCount,
    int DifferentSizeCount,
    string? SingleFileName = null,
    long SingleSourceSize = 0,
    long SingleDestinationSize = 0,
    DateTimeOffset? SingleSourceModifiedUtc = null,
    DateTimeOffset? SingleDestinationModifiedUtc = null);

public sealed record ConflictItem(
    string SourcePath,
    string DestinationPath,
    long SourceSize,
    long DestinationSize,
    DateTimeOffset SourceModifiedUtc,
    DateTimeOffset DestinationModifiedUtc,
    ConflictChoice Choice = ConflictChoice.Unresolved,
    string? CustomName = null);

public sealed record TransferJob(
    string SourcePath,
    string DestinationPath,
    long SizeBytes,
    bool IsDirectory,
    bool SameVolumeMove);

public sealed record TransferPlan(
    TransferKind Kind,
    IReadOnlyList<string> Sources,
    string DestinationDirectory,
    IReadOnlyList<string> DirectoriesToCreate,
    IReadOnlyList<TransferJob> Jobs,
    IReadOnlyList<ConflictItem> Conflicts,
    long TotalBytes,
    long ReplacedBytes);

/// <summary>
/// Adaptive copy/move planning matching PLAN.md:
/// - Thread count tuned by storage type (1 for same-volume rename / HDD / USB stick; 2 network/unknown;
///   4..8 SATA SSD; 4..16 NVMe SSD; respects manual CopyDiskKinds overrides).
/// - Big files (>= 8 MiB) scheduled first; small files round-robin across destination folders.
/// - Self-into-self loop guard using both lexical and canonical path checks.
/// - Mandatory Quick verification for moves (Quick/Full for copies).
/// </summary>
public static class TransferPlanner
{
    public const long BigFileThresholdBytes = 8L * 1024 * 1024;
    public const long SourceLockThresholdBytes = 1024 * 1024;
    public const long RestartableCopyThresholdBytes = 2L * 1024 * 1024 * 1024;
    public static readonly TimeSpan TimestampTolerance = TimeSpan.FromSeconds(2);

    public static bool IsLikelyIdentical(long sourceSize, DateTimeOffset sourceModifiedUtc, long destSize, DateTimeOffset destModifiedUtc)
    {
        if (sourceSize != destSize) return false;
        return (sourceModifiedUtc - destModifiedUtc).Duration() <= TimestampTolerance;
    }

    public static ConflictSummary SummarizeConflicts(IReadOnlyList<ConflictItem> conflicts)
    {
        int identical = 0, newer = 0, older = 0, diffSize = 0;
        for (int i = 0; i < conflicts.Count; i++)
        {
            var c = conflicts[i];
            if (c.SourceSize != c.DestinationSize)
                diffSize++;

            var diff = c.SourceModifiedUtc - c.DestinationModifiedUtc;
            if (c.SourceSize == c.DestinationSize && diff.Duration() <= TimestampTolerance)
                identical++;
            else if (diff > TimestampTolerance)
                newer++;
            else if (diff < -TimestampTolerance)
                older++;
        }

        if (conflicts.Count == 1)
        {
            var s = conflicts[0];
            return new ConflictSummary(
                TotalCount: 1,
                IdenticalCount: identical,
                SourceNewerCount: newer,
                SourceOlderCount: older,
                DifferentSizeCount: diffSize,
                SingleFileName: Path.GetFileName(s.DestinationPath),
                SingleSourceSize: s.SourceSize,
                SingleDestinationSize: s.DestinationSize,
                SingleSourceModifiedUtc: s.SourceModifiedUtc,
                SingleDestinationModifiedUtc: s.DestinationModifiedUtc);
        }

        return new ConflictSummary(conflicts.Count, identical, newer, older, diffSize);
    }

    public static CopyVerifyMode EffectiveVerifyMode(TransferKind kind, CopyVerifyMode requested)
    {
        if (kind == TransferKind.Move && requested == CopyVerifyMode.Off)
            return CopyVerifyMode.Quick;
        return requested;
    }

    public static DiskKind BottleneckDiskKind(DiskKind sourceDisk, DiskKind targetDisk)
    {
        static int Rank(DiskKind k) => k switch
        {
            DiskKind.Hdd => 1,
            DiskKind.UsbStick => 1,
            DiskKind.Network => 1,
            DiskKind.Unknown => 2,
            DiskKind.SataSsd => 3,
            DiskKind.NvmeSsd => 4,
            _ => 2,
        };
        return Rank(sourceDisk) <= Rank(targetDisk) ? sourceDisk : targetDisk;
    }

    public static int RecommendedThreads(
        TransferKind kind,
        bool sameVolume,
        DiskKind targetDisk,
        int logicalCores = 0)
    {
        if (kind == TransferKind.Move && sameVolume)
            return 1; // Avoid NTFS lock contention on same-volume renames

        int cores = logicalCores > 0 ? logicalCores : Math.Max(1, Environment.ProcessorCount);
        return targetDisk switch
        {
            DiskKind.Hdd or DiskKind.UsbStick or DiskKind.Network => 1,
            DiskKind.Unknown => 2,
            DiskKind.SataSsd => Math.Clamp(cores, 4, 8),
            DiskKind.NvmeSsd => Math.Clamp(cores, 4, 16),
            _ => 2,
        };
    }

    public static bool IsSelfIntoSelf(string sourceDir, string destinationDir)
    {
        if (string.IsNullOrWhiteSpace(sourceDir) || string.IsNullOrWhiteSpace(destinationDir))
            return false;

        string srcLex = NormalizeDir(sourceDir);
        string dstLex = NormalizeDir(destinationDir);
        if (IsEqualOrDescendant(dstLex, srcLex))
            return true;

        try
        {
            string srcFull = NormalizeDir(Path.GetFullPath(sourceDir));
            string dstFull = NormalizeDir(Path.GetFullPath(destinationDir));
            if (IsEqualOrDescendant(dstFull, srcFull))
                return true;

            // Follow symlinks/junctions to catch alias loops
            string? srcTarget = Directory.ResolveLinkTarget(sourceDir, returnFinalTarget: true)?.FullName;
            string? dstTarget = Directory.ResolveLinkTarget(destinationDir, returnFinalTarget: true)?.FullName;
            if (srcTarget is not null || dstTarget is not null)
            {
                string sr = NormalizeDir(srcTarget ?? srcFull);
                string dr = NormalizeDir(dstTarget ?? dstFull);
                if (IsEqualOrDescendant(dr, sr))
                    return true;
            }
        }
        catch
        {
            // Keep lexical result if canonical resolution fails
        }
        return false;
    }

    /// <summary>
    /// Orders jobs so files >= 8 MiB start first (descending), then smaller files round-robin across destination folders.
    /// </summary>
    public static List<TransferJob> OrderJobs(IReadOnlyList<TransferJob> jobs)
    {
        var big = new List<TransferJob>();
        var byFolder = new Dictionary<string, Queue<TransferJob>>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < jobs.Count; i++)
        {
            var j = jobs[i];
            if (j.SizeBytes >= BigFileThresholdBytes)
            {
                big.Add(j);
            }
            else
            {
                string parent = Path.GetDirectoryName(j.DestinationPath) ?? "";
                if (!byFolder.TryGetValue(parent, out var q))
                {
                    q = new Queue<TransferJob>();
                    byFolder[parent] = q;
                }
                q.Enqueue(j);
            }
        }

        big.Sort((a, b) => b.SizeBytes.CompareTo(a.SizeBytes));
        var ordered = new List<TransferJob>(jobs.Count);
        ordered.AddRange(big);

        var queues = byFolder.Values.ToList();
        bool added;
        do
        {
            added = false;
            for (int i = 0; i < queues.Count; i++)
            {
                if (queues[i].Count > 0)
                {
                    ordered.Add(queues[i].Dequeue());
                    added = true;
                }
            }
        }
        while (added);

        return ordered;
    }

    public static string MakeKeepBothPath(string destinationPath, bool isDirectory = false)
    {
        string trimmed = destinationPath.TrimEnd('\\', '/');
        string dir = Path.GetDirectoryName(trimmed) ?? "";
        string name = isDirectory ? Path.GetFileName(trimmed) : Path.GetFileNameWithoutExtension(trimmed);
        string ext = isDirectory ? "" : Path.GetExtension(trimmed);
        for (int i = 1; i < 10_000; i++)
        {
            string candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!Path.Exists(candidate))
                return candidate;
        }
        return Path.Combine(dir, $"{name} ({Guid.NewGuid():N}){ext}");
    }

    public static string MakeNumberedPath(string destinationPath, bool isDirectory = false)
    {
        string trimmed = destinationPath.TrimEnd('\\', '/');
        string dir = Path.GetDirectoryName(trimmed) ?? "";
        string name = isDirectory ? Path.GetFileName(trimmed) : Path.GetFileNameWithoutExtension(trimmed);
        string ext = isDirectory ? "" : Path.GetExtension(trimmed);
        for (int i = 1; i < 10_000; i++)
        {
            string candidate = Path.Combine(dir, $"{name}_{i:00}{ext}");
            if (!Path.Exists(candidate))
                return candidate;
        }
        return Path.Combine(dir, $"{name}_{Guid.NewGuid():N}{ext}");
    }

    public static bool IsWslDestination(string path)
    {
        string p = path.Replace('/', '\\');
        return p.StartsWith(@"\\wsl$\", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(@"\\wsl.localhost\", StringComparison.OrdinalIgnoreCase);
    }

    public static bool VerifyFilesQuick(string sourcePath, string destPath)
    {
        using var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var dst = new FileStream(destPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (src.Length != dst.Length) return false;
        if (src.Length == 0) return true;

        const int sampleSize = 64 * 1024;
        byte[] a = new byte[sampleSize];
        byte[] b = new byte[sampleSize];

        long[] offsets = src.Length <= sampleSize
            ? [0]
            : src.Length <= sampleSize * 3
                ? [0, src.Length - sampleSize]
                : [0, src.Length / 2 - sampleSize / 2, src.Length - sampleSize];

        foreach (long off in offsets)
        {
            src.Position = off;
            dst.Position = off;
            int count = (int)Math.Min(sampleSize, src.Length - off);
            if (!ReadExact(src, a.AsSpan(0, count)) || !ReadExact(dst, b.AsSpan(0, count)))
                return false;
            if (!a.AsSpan(0, count).SequenceEqual(b.AsSpan(0, count)))
                return false;
        }
        return true;
    }

    public static bool VerifyFilesFull(string sourcePath, string destPath)
    {
        using var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var dst = new FileStream(destPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (src.Length != dst.Length) return false;
        byte[] h1 = SHA256.HashData(src);
        byte[] h2 = SHA256.HashData(dst);
        return CryptographicOperations.FixedTimeEquals(h1, h2);
    }

    private static bool ReadExact(Stream s, Span<byte> buffer)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int n = s.Read(buffer[total..]);
            if (n <= 0) return false;
            total += n;
        }
        return true;
    }

    private static bool IsEqualOrDescendant(string candidate, string ancestor)
    {
        if (candidate.Equals(ancestor, StringComparison.OrdinalIgnoreCase))
            return true;
        return candidate.StartsWith(ancestor, StringComparison.OrdinalIgnoreCase)
            && candidate.Length > ancestor.Length
            && candidate[ancestor.Length] == '\\';
    }

    private static string NormalizeDir(string path) => path.Replace('/', '\\').TrimEnd('\\');
}

public sealed record JournalEntry(string SourcePath, string DestinationPath, long SizeBytes);

public sealed class TransferJournalRecord
{
    public string Id { get; set; } = "";
    public TransferKind Kind { get; set; }
    public CopyVerifyMode Verify { get; set; }
    public List<string> Sources { get; set; } = [];
    public string DestinationDirectory { get; set; } = "";
    public List<JournalEntry> PlannedJobs { get; set; } = [];
    public HashSet<string> CompletedSources { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public int OwnerPid { get; set; } = Environment.ProcessId;
}

[JsonSourceGenerationOptions(WriteIndented = false, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TransferJournalRecord))]
public sealed partial class TransferJournalJsonContext : JsonSerializerContext;

/// <summary>
/// Crash-safe `.jrn` transfer journal supporting atomic creation, batched completion flushes (~250 ms),
/// and startup detection of interrupted journals.
/// </summary>
public sealed class TransferJournal : IDisposable
{
    public const string TempFileExtension = ".sharpexplorer.tmp";
    public const string LegacyTempFileExtension = ".rfpart";

    private readonly string _path;
    private readonly TransferJournalRecord _record;
    private readonly object _lock = new();
    private readonly TimeSpan _flushInterval;
    private DateTimeOffset _lastFlush = DateTimeOffset.UtcNow;
    private bool _dirty;
    private bool _deleted;

    public string FilePath => _path;
    public TransferJournalRecord Record => _record;

    public TransferJournal(string journalDir, TransferJournalRecord record)
    {
        Directory.CreateDirectory(journalDir);
        _record = record;
        if (string.IsNullOrEmpty(_record.Id))
            _record.Id = Guid.NewGuid().ToString("N")[..12];
        _flushInterval = _record.PlannedJobs.Count > 25_000
            ? TimeSpan.FromSeconds(10)
            : _record.PlannedJobs.Count > 2_000
                ? TimeSpan.FromSeconds(2)
                : TimeSpan.FromMilliseconds(250);
        _path = Path.Combine(journalDir, $"transfer-{_record.Id}.jrn");
        FlushNow();
    }

    public void MarkCompleted(string sourcePath)
    {
        lock (_lock)
        {
            _record.CompletedSources.Add(sourcePath);
            _dirty = true;
            if ((DateTimeOffset.UtcNow - _lastFlush) >= _flushInterval)
                FlushNowUnsafe();
        }
    }

    public void FlushNow()
    {
        lock (_lock)
            FlushNowUnsafe();
    }

    public void DeleteOnFinish()
    {
        lock (_lock)
        {
            _dirty = false;
            _deleted = true;
            try
            {
                if (File.Exists(_path)) File.Delete(_path);
            }
            catch
            {
                // Ignore cleanup failure
            }
        }
    }

    public static List<(string Path, TransferJournalRecord Record)> FindInterrupted(string journalDir, int currentPid)
    {
        var found = new List<(string, TransferJournalRecord)>();
        if (!Directory.Exists(journalDir)) return found;

        foreach (var file in Directory.GetFiles(journalDir, "*.jrn"))
        {
            try
            {
                string json = File.ReadAllText(file);
                var rec = JsonSerializer.Deserialize(json, TransferJournalJsonContext.Default.TransferJournalRecord);
                if (rec is null) continue;
                if (rec.OwnerPid != currentPid && IsProcessAlive(rec.OwnerPid))
                    continue; // Active in another SharpExplorer window
                if (rec.CompletedSources.Count < rec.PlannedJobs.Count)
                    found.Add((file, rec));
            }
            catch
            {
                // Skip unreadable/locked journal
            }
        }
        return found;
    }

    public static int CleanupInterruptedTempFiles(string journalDir, int currentPid)
    {
        int deletedCount = 0;
        foreach (var (journalPath, rec) in FindInterrupted(journalDir, currentPid))
        {
            foreach (var entry in rec.PlannedJobs)
            {
                if (rec.CompletedSources.Contains(entry.SourcePath))
                    continue;

                if (TryDeleteFile(entry.DestinationPath + TempFileExtension))
                    deletedCount++;
                if (TryDeleteFile(entry.DestinationPath + LegacyTempFileExtension))
                    deletedCount++;
            }

            TryDeleteFile(journalPath);
        }
        return deletedCount;
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            try
            {
                var attrs = File.GetAttributes(path);
                if ((attrs & (FileAttributes.Hidden | FileAttributes.ReadOnly)) != 0)
                    File.SetAttributes(path, attrs & ~(FileAttributes.Hidden | FileAttributes.ReadOnly));
            }
            catch
            {
                // Best effort before delete
            }
            File.Delete(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private void FlushNowUnsafe()
    {
        string tmp = _path + ".tmp";
        string json = JsonSerializer.Serialize(_record, TransferJournalJsonContext.Default.TransferJournalRecord);
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var sw = new StreamWriter(fs))
        {
            sw.Write(json);
            sw.Flush();
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, _path, overwrite: true);
        _lastFlush = DateTimeOffset.UtcNow;
        _dirty = false;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_dirty && !_deleted) FlushNowUnsafe();
        }
    }
}

public enum UndoActionKind : byte
{
    Renamed = 0,
    Transferred = 1,
    Recycled = 2,
    Created = 3,
    Flattened = 4,
}

public sealed record UndoRecord(
    ulong OperationId,
    UndoActionKind Kind,
    string Description,
    IReadOnlyList<(string From, string To)> Pairs,
    IReadOnlyList<string> RecreateDirsOnUndo,
    bool CanRedo = true);

/// <summary>
/// In-memory Undo/Redo stack (`MaxDepth = 50`) with card-top Undo guard and recreated merge-source dirs.
/// </summary>
public sealed class UndoStack
{
    public const int MaxDepth = 50;
    private readonly List<UndoRecord> _undo = [];
    private readonly List<UndoRecord> _redo = [];

    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;
    public UndoRecord? TopUndo => _undo.Count > 0 ? _undo[^1] : null;
    public UndoRecord? TopRedo => _redo.Count > 0 ? _redo[^1] : null;

    public bool CanUndoOperation(ulong operationId) => TopUndo?.OperationId == operationId;

    public void Push(UndoRecord record)
    {
        _undo.Add(record);
        if (_undo.Count > MaxDepth)
            _undo.RemoveAt(0);
        _redo.Clear();
    }

    public UndoRecord? PopUndo()
    {
        if (_undo.Count == 0) return null;
        var rec = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        if (rec.CanRedo)
            _redo.Add(rec);
        return rec;
    }

    public UndoRecord? PopRedo()
    {
        if (_redo.Count == 0) return null;
        var rec = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(rec);
        return rec;
    }
}
