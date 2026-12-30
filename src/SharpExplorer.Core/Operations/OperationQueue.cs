using System.Text.Json;
using System.Text.Json.Serialization;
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

public enum ReadOnlyPolicy
{
    CopyKeepSource = 0,
    RemoveAttribute = 1,
    Skip = 2,
}

public sealed record LockedFileProcess(int Pid, string ProcessName, string AppName, string LockedPath);

public sealed class TrackedOperation
{
    public ulong Id { get; }
    public OpKind Kind { get; }
    public string Title { get; }
    public bool Serial { get; }
    public IReadOnlyList<string> Sources { get; }
    public string? DestinationDirectory { get; }
    public string? MergeSourceFolder { get; set; }
    public OpPhase Phase { get; internal set; }
    public bool Paused { get; set; }
    public long BytesDone { get; set; }
    public long BytesTotal { get; set; }
    public int FileCount { get; set; }
    public bool StatsScanned { get; set; }
    public int ReadOnlyCount { get; set; }
    public ReadOnlyPolicy ReadOnlyMode { get; set; } = ReadOnlyPolicy.RemoveAttribute;
    public bool IsPermanentDelete { get; set; }
    public bool IsElevated { get; set; }
    public bool RequiresElevation { get; set; }
    public double BytesPerSecond { get; set; }
    public string? CurrentItem { get; set; }
    public long CurrentFileBytesDone { get; set; }
    public long CurrentFileBytesTotal { get; set; }
    public long CurrentFileElapsedMs { get; set; }
    public string? ErrorMessage { get; set; }
    public IReadOnlyList<string> FailedItems { get; set; } = [];
    public IReadOnlyList<LockedFileProcess> LockingProcesses { get; set; } = [];
    public DateTimeOffset CreatedUtc { get; }
    public DateTimeOffset? StartedUtc { get; internal set; }
    public DateTimeOffset? EndedUtc { get; internal set; }

    private readonly object _logLock = new();
    private readonly List<string> _logs = [];
    internal Action<TrackedOperation, string>? LogSink { get; set; }
    private const int MaxOpLogEntries = 1000;

    public void AddLog(string message)
    {
        if (string.IsNullOrEmpty(message)) return;
        string line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";
        lock (_logLock)
        {
            if (_logs.Count >= MaxOpLogEntries)
                _logs.RemoveAt(0);
            _logs.Add(line);
        }
        LogSink?.Invoke(this, message);
    }

    public IReadOnlyList<string> GetLogSnapshot()
    {
        lock (_logLock)
            return [.. _logs];
    }

    internal Action? StartCallback { get; set; }
    public Action? CancelCallback { get; set; }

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
    private readonly object _globalLogLock = new();
    private readonly List<string> _globalLogs = [];
    private const int MaxGlobalLogEntries = 5000;
    private ulong _nextId = 1;

    public void LogMessage(string message)
    {
        if (string.IsNullOrEmpty(message)) return;
        string line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";
        lock (_globalLogLock)
        {
            if (_globalLogs.Count >= MaxGlobalLogEntries)
                _globalLogs.RemoveAt(0);
            _globalLogs.Add(line);
        }
    }

    public void LogOperation(TrackedOperation op, string message)
    {
        if (string.IsNullOrEmpty(message)) return;
        string kindTag = !string.IsNullOrEmpty(op.MergeSourceFolder) ? "MERGE" : op.Kind.ToString().ToUpperInvariant();
        LogMessage($"[#{op.Id} {kindTag} {op.Title}] {message}");
    }

    public string GetGlobalLogText()
    {
        lock (_globalLogLock)
            return _globalLogs.Count == 0 ? "No task log entries yet." : string.Join(Environment.NewLine, _globalLogs);
    }

    public void ClearGlobalLog()
    {
        lock (_globalLogLock)
            _globalLogs.Clear();
    }

    private void AttachLogSink(TrackedOperation op) => op.LogSink = LogOperation;

    public bool QueueFileOps { get; set; } = true;
    public IReadOnlyList<TrackedOperation> Operations => _ops;
    public int QueuedCount => _fifo.Count;

    public List<ulong> GetQueuedOrder() => [.. _fifo];

    /// <summary>Moves a queued operation to the back of the FIFO queue.</summary>
    public bool Requeue(ulong id)
    {
        var node = _fifo.Find(id);
        if (node is null) return false;
        if (_fifo.Last == node) return false;
        _fifo.Remove(node);
        _fifo.AddLast(node);
        return true;
    }

    /// <summary>Stops a running operation and places it back at the end of the FIFO queue.</summary>
    public bool ReturnToQueue(ulong id, Action? newStartCallback)
    {
        var op = Find(id);
        if (op is null || op.Phase != OpPhase.Running) return false;

        var cancel = op.CancelCallback;
        op.CancelCallback = null;
        op.Phase = OpPhase.Queued;
        op.Paused = false;
        op.BytesPerSecond = 0;
        op.CurrentItem = "Waiting in queue";
        op.StartedUtc = null;
        op.StartCallback = newStartCallback;
        if (_fifo.Find(id) is null)
            _fifo.AddLast(id);

        op.AddLog("Returned to queue");
        cancel?.Invoke();
        return true;
    }

    /// <summary>Reorders a queued operation relative to another queued operation.</summary>
    public bool MoveQueued(ulong draggedId, ulong targetId)
    {
        if (draggedId == targetId) return false;
        var draggedNode = _fifo.Find(draggedId);
        var targetNode = _fifo.Find(targetId);
        if (draggedNode is null || targetNode is null) return false;

        bool draggedBeforeTarget = false;
        for (var cur = draggedNode.Next; cur is not null; cur = cur.Next)
        {
            if (cur == targetNode)
            {
                draggedBeforeTarget = true;
                break;
            }
        }

        _fifo.Remove(draggedNode);
        if (draggedBeforeTarget)
            _fifo.AddAfter(targetNode, draggedNode);
        else
            _fifo.AddBefore(targetNode, draggedNode);
        return true;
    }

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
        AttachLogSink(op);

        _ops.Add(op);
        PruneHistory();

        op.AddLog(shouldQueue
            ? $"Queued (sources={sources.Count}, dest={destinationDirectory ?? "-"})"
            : $"Started (sources={sources.Count}, dest={destinationDirectory ?? "-"})");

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

    public TrackedOperation EnqueuePaused(
        OpKind kind,
        string title,
        IReadOnlyList<string> sources,
        string? destinationDirectory = null,
        Action? onStart = null,
        long bytesTotal = 0,
        int fileCount = 0,
        bool statsScanned = false,
        int readOnlyCount = 0,
        ReadOnlyPolicy readOnlyMode = ReadOnlyPolicy.RemoveAttribute,
        DateTimeOffset? nowOverride = null)
    {
        var now = nowOverride ?? DateTimeOffset.UtcNow;
        ulong id = _nextId++;
        var op = new TrackedOperation(
            id, kind, title, serial: true, sources, destinationDirectory,
            OpPhase.Queued, now, onStart)
        {
            Paused = false,
            BytesTotal = bytesTotal,
            FileCount = fileCount,
            StatsScanned = statsScanned,
            ReadOnlyCount = readOnlyCount,
            ReadOnlyMode = readOnlyMode,
            CurrentItem = "Saved from previous session — click Start queue"
        };
        AttachLogSink(op);
        _ops.Add(op);
        _fifo.AddLast(id);
        PruneHistory();
        op.AddLog($"Restored paused from previous session (sources={sources.Count}, dest={destinationDirectory ?? "-"})");
        return op;
    }

    public List<SavedQueueItem> GetPendingForPersistence()
    {
        var result = new List<SavedQueueItem>();
        static bool IsPersistable(TrackedOperation op)
            => op.Sources.Count > 0
               && ((op.Kind is OpKind.Copy or OpKind.Move && !string.IsNullOrEmpty(op.DestinationDirectory))
                   || op.Kind == OpKind.Delete);

        for (int i = 0; i < _ops.Count; i++)
        {
            var op = _ops[i];
            if (op.Phase == OpPhase.Running && IsPersistable(op))
                result.Add(new SavedQueueItem(op.Kind, op.Title, [.. op.Sources], op.DestinationDirectory, op.BytesTotal, op.FileCount, op.StatsScanned, op.IsPermanentDelete, op.ReadOnlyCount, op.ReadOnlyMode != ReadOnlyPolicy.RemoveAttribute, op.ReadOnlyMode, op.MergeSourceFolder));
        }
        var byId = new Dictionary<ulong, TrackedOperation>(_ops.Count);
        for (int i = 0; i < _ops.Count; i++)
            byId[_ops[i].Id] = _ops[i];
        foreach (var qid in _fifo)
        {
            if (byId.TryGetValue(qid, out var op) && op.Phase == OpPhase.Queued && IsPersistable(op))
                result.Add(new SavedQueueItem(op.Kind, op.Title, [.. op.Sources], op.DestinationDirectory, op.BytesTotal, op.FileCount, op.StatsScanned, op.IsPermanentDelete, op.ReadOnlyCount, op.ReadOnlyMode != ReadOnlyPolicy.RemoveAttribute, op.ReadOnlyMode, op.MergeSourceFolder));
        }
        return result;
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
        op.AddLog("RunNow started");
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
        op.AddLog(wasQueued ? "Cancelled while queued" : "Cancellation requested");

        if (wasQueued)
        {
            var node = _fifo.Find(id);
            if (node is not null) _fifo.Remove(node);
        }
        else
        {
            op.CancelCallback?.Invoke();
            op.CancelCallback = null;
            if (op.Serial && !HasRunningSerial)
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
        op.AddLog(succeeded ? "Completed successfully" : $"Failed: {error ?? "Unknown error"}");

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

    public bool Remove(ulong id)
    {
        for (int i = 0; i < _ops.Count; i++)
        {
            if (_ops[i].Id == id && _ops[i].Phase is not (OpPhase.Running or OpPhase.Queued))
            {
                _ops.RemoveAt(i);
                return true;
            }
        }
        return false;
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
                if (!string.IsNullOrEmpty(op.MergeSourceFolder))
                {
                    string mSrc = op.MergeSourceFolder.TrimEnd('\\', '/');
                    string? mSrcParent = Path.GetDirectoryName(mSrc);
                    if (!string.IsNullOrEmpty(mSrcParent) && string.Equals(NormalizeDir(mSrcParent), normFolder, StringComparison.OrdinalIgnoreCase))
                    {
                        string name = Path.GetFileName(mSrc);
                        if (name.Length > 0)
                            result.Add(new PendingListItem(name, mSrc, PendingItemMarker.Merging, op.Id));
                    }

                    string mDst = op.DestinationDirectory.TrimEnd('\\', '/');
                    string? mDstParent = Path.GetDirectoryName(mDst);
                    if (!string.IsNullOrEmpty(mDstParent) && string.Equals(NormalizeDir(mDstParent), normFolder, StringComparison.OrdinalIgnoreCase))
                    {
                        string name = Path.GetFileName(mDst);
                        if (name.Length > 0)
                            result.Add(new PendingListItem(name, mDst, PendingItemMarker.Merging, op.Id));
                    }
                }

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

                // Mark source items in their parent folder as COPY / MOVE while queued or running
                if (string.IsNullOrEmpty(op.MergeSourceFolder))
                {
                    var srcMarker = op.Kind == OpKind.Move ? PendingItemMarker.QueuedMove : PendingItemMarker.QueuedCopy;
                    for (int s = 0; s < op.Sources.Count; s++)
                    {
                        string src = op.Sources[s].TrimEnd('\\', '/');
                        string? parent = Path.GetDirectoryName(src);
                        if (!string.IsNullOrEmpty(parent) && string.Equals(NormalizeDir(parent), normFolder, StringComparison.OrdinalIgnoreCase))
                        {
                            string name = Path.GetFileName(src);
                            if (name.Length > 0)
                                result.Add(new PendingListItem(name, src, srcMarker, op.Id));
                        }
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
        var node = _fifo.First;
        while (node is not null)
        {
            var nextNode = node.Next;
            ulong nextId = node.Value;
            var op = Find(nextId);
            if (op is null || op.Phase != OpPhase.Queued)
            {
                _fifo.Remove(node);
                node = nextNode;
                continue;
            }
            if (op.Paused)
            {
                node = nextNode;
                continue;
            }

            _fifo.Remove(node);
            op.Phase = OpPhase.Running;
            op.StartedUtc = nowOverride ?? DateTimeOffset.UtcNow;
            var cb = op.StartCallback;
            op.StartCallback = null;
            op.AddLog("Dequeued and started");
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

public sealed record SavedQueueItem(
    OpKind Kind,
    string Title,
    List<string> Sources,
    string? DestinationDirectory,
    long BytesTotal,
    int FileCount,
    bool StatsScanned,
    bool IsPermanentDelete = false,
    int ReadOnlyCount = 0,
    bool SkipReadOnly = true,
    ReadOnlyPolicy? ReadOnlyMode = null,
    string? MergeSourceFolder = null);

public sealed class SavedQueueFile
{
    public List<SavedQueueItem> Items { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SavedQueueFile))]
public sealed partial class SavedQueueJsonContext : JsonSerializerContext;

public static class SavedQueueStore
{
    public static void Save(string path, List<SavedQueueItem> items)
    {
        try
        {
            if (items.Count == 0)
            {
                Delete(path);
                return;
            }
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(new SavedQueueFile { Items = items }, SavedQueueJsonContext.Default.SavedQueueFile);
            string tmp = $"{path}.{Environment.ProcessId}.tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // Best-effort persistence on exit
        }
    }

    public static List<SavedQueueItem> Load(string path)
    {
        if (!File.Exists(path)) return [];
        try
        {
            string json = File.ReadAllText(path);
            var data = JsonSerializer.Deserialize(json, SavedQueueJsonContext.Default.SavedQueueFile);
            return data?.Items ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static List<SavedQueueItem> LoadAndDelete(string path)
    {
        if (!File.Exists(path)) return [];
        try
        {
            string json = File.ReadAllText(path);
            var data = JsonSerializer.Deserialize(json, SavedQueueJsonContext.Default.SavedQueueFile);
            Delete(path);
            return data?.Items ?? [];
        }
        catch
        {
            Delete(path);
            return [];
        }
    }

    public static void Delete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Ignore cleanup failure
        }
    }
}
