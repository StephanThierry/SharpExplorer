using SharpExplorer.Core.Model;

namespace SharpExplorer.Core.Operations;

public enum OpKind : byte
{
    Copy = 0,
    Move = 1,
    Delete = 2,
    Extract = 3,
    Other = 4,
}

public enum OpPhase : byte
{
    Queued = 0,
    Running = 1,
    Done = 2,
    Cancelled = 3,
    Failed = 4,
}

public sealed class TrackedOperation
{
    public ulong Id { get; }
    public OpKind Kind { get; }
    public string Title { get; }
    public bool Serial { get; }
    public IReadOnlyList<string> Sources { get; }
    public string? DestinationDirectory { get; }
    public OpPhase Phase { get; internal set; }
    public bool Paused { get; set; }
    public long BytesDone { get; set; }
    public long BytesTotal { get; set; }
    public string? CurrentItem { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTimeOffset CreatedUtc { get; }
    public DateTimeOffset? StartedUtc { get; internal set; }
    public DateTimeOffset? EndedUtc { get; internal set; }

    internal Action? StartCallback { get; set; }

    public TrackedOperation(
        ulong id,
        OpKind kind,
        string title,
        bool serial,
        IReadOnlyList<string> sources,
        string? destinationDirectory,
        OpPhase initialPhase,
        DateTimeOffset nowUtc,
        Action? startCallback = null)
    {
        Id = id;
        Kind = kind;
        Title = title;
        Serial = serial;
        Sources = sources;
        DestinationDirectory = destinationDirectory;
        Phase = initialPhase;
        CreatedUtc = nowUtc;
        StartedUtc = initialPhase == OpPhase.Running ? nowUtc : null;
        StartCallback = startCallback;
    }
}

public readonly record struct PendingListItem(string Name, string FullPath, PendingItemMarker Marker, ulong OperationId);

/// <summary>
/// Default-on FIFO serial file-operation queue matching PLAN.md & rustyfiles semantics:
/// - Copy, Move, Delete, and Extract participate in the serial queue when `QueueFileOps` is enabled.
/// - Non-serial operations never block the serial queue.
/// - Supports `RunNow(id)` (starts out-of-order immediately) and clean `Cancel(id)` (never spawns queued worker).
/// - Bounded history (`HistoryLimit = 30`) never evicts `Running` or `Queued` items.
/// - Exposes in-list pending markers (ghost+clock for queued copy/move arrivals; red-tint+clock for queued deletes).
/// </summary>
public sealed class OperationQueue
{
    public const int HistoryLimit = 30;

    private readonly List<TrackedOperation> _ops = [];
    private readonly LinkedList<ulong> _fifo = new();
    private ulong _nextId = 1;

    public bool QueueFileOps { get; set; } = true;
    public IReadOnlyList<TrackedOperation> Operations => _ops;
    public int QueuedCount => _fifo.Count;

    public int RunningCount
    {
        get
        {
            int c = 0;
            for (int i = 0; i < _ops.Count; i++)
                if (_ops[i].Phase == OpPhase.Running) c++;
            return c;
        }
    }

    public bool HasRunningSerial
    {
        get
        {
            for (int i = 0; i < _ops.Count; i++)
                if (_ops[i].Serial && _ops[i].Phase == OpPhase.Running) return true;
            return false;
        }
    }

    /// <summary>Queued operations do NOT keep the tick loop or wake lock active on their own.</summary>
    public bool WantsTick => RunningCount > 0;
    public bool WantsWakeLock => RunningCount > 0;

    public static bool ShouldNotifyOnFinish(OpPhase phase) => phase is OpPhase.Done or OpPhase.Failed;

    public TrackedOperation Enqueue(
        OpKind kind,
        string title,
        IReadOnlyList<string> sources,
        string? destinationDirectory = null,
        bool? serialOverride = null,
        Action? onStart = null,
        DateTimeOffset? nowOverride = null)
    {
        var now = nowOverride ?? DateTimeOffset.UtcNow;
        bool serial = serialOverride ?? (kind is OpKind.Copy or OpKind.Move or OpKind.Delete or OpKind.Extract);
        bool shouldQueue = serial && QueueFileOps && HasRunningSerial;

        ulong id = _nextId++;
        var op = new TrackedOperation(
            id, kind, title, serial, sources, destinationDirectory,
            shouldQueue ? OpPhase.Queued : OpPhase.Running,
            now,
            shouldQueue ? onStart : null);

        _ops.Add(op);
        PruneHistory();

        if (shouldQueue)
        {
            _fifo.AddLast(id);
        }
        else
        {
            onStart?.Invoke();
        }

        return op;
    }

    /// <summary>Starts a specific queued operation immediately out of FIFO order.</summary>
    public bool RunNow(ulong id, DateTimeOffset? nowOverride = null)
    {
        var node = _fifo.Find(id);
        if (node is null) return false;

        var op = Find(id);
        if (op is null || op.Phase != OpPhase.Queued)
        {
            _fifo.Remove(node);
            return false;
        }

        _fifo.Remove(node);
        op.Phase = OpPhase.Running;
        op.StartedUtc = nowOverride ?? DateTimeOffset.UtcNow;
        var cb = op.StartCallback;
        op.StartCallback = null;
        cb?.Invoke();
        return true;
    }

    /// <summary>Cancels a running or queued operation; queued items never spawn their worker.</summary>
    public bool Cancel(ulong id, DateTimeOffset? nowOverride = null)
    {
        var op = Find(id);
        if (op is null || op.Phase is not (OpPhase.Queued or OpPhase.Running))
            return false;

        bool wasQueued = op.Phase == OpPhase.Queued;
        op.Phase = OpPhase.Cancelled;
        op.EndedUtc = nowOverride ?? DateTimeOffset.UtcNow;
        op.StartCallback = null;

        if (wasQueued)
        {
            var node = _fifo.Find(id);
            if (node is not null) _fifo.Remove(node);
        }
        else if (op.Serial && !HasRunningSerial)
        {
            StartNextQueued(nowOverride);
        }

        PruneHistory();
        return true;
    }

    public bool Complete(ulong id, bool succeeded = true, string? error = null, DateTimeOffset? nowOverride = null)
    {
        var op = Find(id);
        if (op is null || op.Phase != OpPhase.Running) return false;

        op.Phase = succeeded ? OpPhase.Done : OpPhase.Failed;
        op.ErrorMessage = succeeded ? null : error;
        op.EndedUtc = nowOverride ?? DateTimeOffset.UtcNow;

        if (op.Serial && !HasRunningSerial)
            StartNextQueued(nowOverride);

        PruneHistory();
        return true;
    }

    public void ClearFinished()
    {
        for (int i = _ops.Count - 1; i >= 0; i--)
        {
            if (_ops[i].Phase is not (OpPhase.Running or OpPhase.Queued))
                _ops.RemoveAt(i);
        }
    }

    /// <summary>
    /// Computes SharpExplorer's in-list pending overlays for a given folder:
    /// - Queued copy/move -> `QueuedArrival` (greyed out + clock icon in destination folder)
    /// - Running copy/move -> `Arriving` (arriving indicator in destination folder)
    /// - Queued delete -> `QueuedDelete` (subtle red background tint + clock icon in source folder)
    /// </summary>
    public List<PendingListItem> GetPendingMarkersForFolder(string folderPath)
    {
        var result = new List<PendingListItem>();
        if (string.IsNullOrWhiteSpace(folderPath)) return result;

        string normFolder = NormalizeDir(folderPath);
        for (int i = 0; i < _ops.Count; i++)
        {
            var op = _ops[i];
            if (op.Phase is not (OpPhase.Queued or OpPhase.Running)) continue;

            if (op.Kind is OpKind.Copy or OpKind.Move && !string.IsNullOrEmpty(op.DestinationDirectory))
            {
                if (string.Equals(NormalizeDir(op.DestinationDirectory), normFolder, StringComparison.OrdinalIgnoreCase))
                {
                    var marker = op.Phase == OpPhase.Queued ? PendingItemMarker.QueuedArrival : PendingItemMarker.Arriving;
                    for (int s = 0; s < op.Sources.Count; s++)
                    {
                        string name = Path.GetFileName(op.Sources[s].TrimEnd('\\', '/'));
                        if (name.Length > 0)
                            result.Add(new PendingListItem(name, Path.Combine(folderPath, name), marker, op.Id));
                    }
                }
            }
            else if (op.Kind == OpKind.Delete && op.Phase == OpPhase.Queued)
            {
                for (int s = 0; s < op.Sources.Count; s++)
                {
                    string src = op.Sources[s].TrimEnd('\\', '/');
                    string? parent = Path.GetDirectoryName(src);
                    if (!string.IsNullOrEmpty(parent) && string.Equals(NormalizeDir(parent), normFolder, StringComparison.OrdinalIgnoreCase))
                    {
                        string name = Path.GetFileName(src);
                        if (name.Length > 0)
                            result.Add(new PendingListItem(name, src, PendingItemMarker.QueuedDelete, op.Id));
                    }
                }
            }
        }
        return result;
    }

    private void StartNextQueued(DateTimeOffset? nowOverride)
    {
        while (_fifo.First is { } first)
        {
            ulong nextId = first.Value;
            _fifo.RemoveFirst();

            var op = Find(nextId);
            if (op is null || op.Phase != OpPhase.Queued)
                continue;

            op.Phase = OpPhase.Running;
            op.StartedUtc = nowOverride ?? DateTimeOffset.UtcNow;
            var cb = op.StartCallback;
            op.StartCallback = null;
            cb?.Invoke();
            return;
        }
    }

    private void PruneHistory()
    {
        while (_ops.Count > HistoryLimit)
        {
            int removeIdx = -1;
            for (int i = 0; i < _ops.Count; i++)
            {
                if (_ops[i].Phase is not (OpPhase.Running or OpPhase.Queued))
                {
                    removeIdx = i;
                    break;
                }
            }
            if (removeIdx < 0) break;
            _ops.RemoveAt(removeIdx);
        }
    }

    private TrackedOperation? Find(ulong id)
    {
        for (int i = 0; i < _ops.Count; i++)
            if (_ops[i].Id == id) return _ops[i];
        return null;
    }

    private static string NormalizeDir(string p) => p.Replace('/', '\\').TrimEnd('\\');
}

/// <summary>
/// Determines which top-level sources must be handed whole to Windows Shell (`IFileOperation`)
/// when creating their destination folder fails (e.g. `AccessDenied` under `C:\Program Files`),
/// preventing per-file `0x80070002` failures and enabling UAC elevation.
/// </summary>
public static class BlockedDirectoryFallbackPlanner
{
    public static List<string> WholeSourcesForBlockedDirs(
        IReadOnlyList<string> sources,
        string destinationDirectory,
        IReadOnlyList<string> existingWhole,
        IReadOnlyList<string> blockedDirs)
    {
        var result = new List<string>(existingWhole);
        if (blockedDirs.Count == 0)
            return result;

        for (int i = 0; i < sources.Count; i++)
        {
            string src = sources[i];
            string name = Path.GetFileName(src.TrimEnd('\\', '/'));
            if (string.IsNullOrEmpty(name)) continue;

            string rootDst = Path.Combine(destinationDirectory, name);
            if (IsAnyUnderRoot(blockedDirs, rootDst) && !ContainsPath(result, src))
                result.Add(src);
        }

        return result;
    }

    public static bool IsUnderAnyRoot(string path, IReadOnlyList<string> roots)
    {
        string normPath = path.Replace('/', '\\').TrimEnd('\\');
        for (int i = 0; i < roots.Count; i++)
        {
            string normRoot = roots[i].Replace('/', '\\').TrimEnd('\\');
            if (normPath.Equals(normRoot, StringComparison.OrdinalIgnoreCase)
                || (normPath.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase)
                    && normPath.Length > normRoot.Length
                    && normPath[normRoot.Length] == '\\'))
                return true;
        }
        return false;
    }

    private static bool IsAnyUnderRoot(IReadOnlyList<string> dirs, string rootDst)
    {
        string normRoot = rootDst.Replace('/', '\\').TrimEnd('\\');
        for (int i = 0; i < dirs.Count; i++)
        {
            string normDir = dirs[i].Replace('/', '\\').TrimEnd('\\');
            if (normDir.Equals(normRoot, StringComparison.OrdinalIgnoreCase)
                || (normDir.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase)
                    && normDir.Length > normRoot.Length
                    && normDir[normRoot.Length] == '\\'))
                return true;
        }
        return false;
    }

    private static bool ContainsPath(IReadOnlyList<string> list, string value)
    {
        for (int i = 0; i < list.Count; i++)
            if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
