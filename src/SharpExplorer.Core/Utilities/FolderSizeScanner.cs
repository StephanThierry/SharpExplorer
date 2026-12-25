using System.Collections.Concurrent;

namespace SharpExplorer.Core.Utilities;

public enum TreeSizeSortColumn : byte
{
    Name = 0,
    Size = 1,
    Allocated = 2,
    Files = 3,
    Folders = 4,
    Percent = 5,
    Modified = 6,
}

public readonly record struct TreeSizeFlatRow(FolderSizeNode Node, int Depth, bool HasChildren);

/// <summary>
/// Thread-safe hierarchical node representing a drive, folder, virtual `[N Files]` group,
/// or individual file in the TreeSize-style Folder Size Analyzer.
/// </summary>
public sealed class FolderSizeNode
{
    public const int MaxIndividualFilesPerGroup = 2000;

    private readonly object _sync = new();
    private readonly List<FolderSizeNode> _subfolders = [];
    private FolderSizeNode? _filesGroup;
    private readonly List<FolderSizeNode> _directFileNodes = [];

    private long _logicalBytes;
    private long _allocatedBytes;
    private long _fileCount;
    private long _folderCount;
    private long _lastModifiedUtcTicks;
    private int _pendingWork;
    private int _accessDenied;

    public FolderSizeNode(
        string name,
        string fullPath,
        FolderSizeNode? parent = null,
        bool isFilesGroup = false,
        bool isFile = false,
        bool isDriveRoot = false)
    {
        Name = name;
        FullPath = fullPath;
        Parent = parent;
        IsFilesGroup = isFilesGroup;
        IsFile = isFile;
        IsDriveRoot = isDriveRoot;
    }

    public string Name { get; private set; }
    public string FullPath { get; }
    public FolderSizeNode? Parent { get; }
    public bool IsFilesGroup { get; }
    public bool IsFile { get; }
    public bool IsDriveRoot { get; }
    public bool IsExpanded { get; set; }

    public long LogicalBytes => Volatile.Read(ref _logicalBytes);
    public long AllocatedBytes => Volatile.Read(ref _allocatedBytes);
    public long FileCount => Volatile.Read(ref _fileCount);
    public long FolderCount => Volatile.Read(ref _folderCount);
    public long LastModifiedUtcTicks => Volatile.Read(ref _lastModifiedUtcTicks);
    public bool IsScanning => Volatile.Read(ref _pendingWork) > 0;
    public bool AccessDenied => Volatile.Read(ref _accessDenied) != 0;

    public double PercentOfParent
    {
        get
        {
            var p = Parent;
            if (p is null) return 100.0;
            long parentSize = p.LogicalBytes;
            if (parentSize <= 0) return 0.0;
            return Math.Clamp(LogicalBytes * 100.0 / parentSize, 0.0, 100.0);
        }
    }

    public static long ComputeAllocatedBytes(long logicalBytes, long clusterSize = 4096)
    {
        if (logicalBytes <= 0) return 0;
        if (clusterSize <= 1) return logicalBytes;
        return ((logicalBytes + clusterSize - 1) / clusterSize) * clusterSize;
    }

    public void IncrementPendingSubtree()
    {
        for (FolderSizeNode? cur = this; cur is not null; cur = cur.Parent)
            Interlocked.Increment(ref cur._pendingWork);
    }

    public void DecrementPendingSubtree()
    {
        for (FolderSizeNode? cur = this; cur is not null; cur = cur.Parent)
        {
            while (true)
            {
                int v = Volatile.Read(ref cur._pendingWork);
                if (v <= 0) break;
                if (Interlocked.CompareExchange(ref cur._pendingWork, v - 1, v) == v) break;
            }
        }
    }

    public void ClearPendingRecursive()
    {
        Volatile.Write(ref _pendingWork, 0);
        FolderSizeNode[] children;
        lock (_sync)
            children = [.. _subfolders];
        for (int i = 0; i < children.Length; i++)
            children[i].ClearPendingRecursive();
    }

    public void MarkAccessDenied() => Volatile.Write(ref _accessDenied, 1);

    public void UpdateLastModified(long utcTicks)
    {
        if (utcTicks <= 0) return;
        for (FolderSizeNode? cur = this; cur is not null; cur = cur.Parent)
        {
            while (true)
            {
                long prev = Volatile.Read(ref cur._lastModifiedUtcTicks);
                if (utcTicks <= prev) break;
                if (Interlocked.CompareExchange(ref cur._lastModifiedUtcTicks, utcTicks, prev) == prev) break;
            }
        }
    }

    public FolderSizeNode AddSubfolder(string name, string fullPath, long modifiedUtcTicks = 0)
    {
        var child = new FolderSizeNode(name, fullPath, parent: this);
        if (modifiedUtcTicks > 0)
            Volatile.Write(ref child._lastModifiedUtcTicks, modifiedUtcTicks);

        lock (_sync)
            _subfolders.Add(child);

        for (FolderSizeNode? cur = this; cur is not null; cur = cur.Parent)
            Interlocked.Increment(ref cur._folderCount);

        if (modifiedUtcTicks > 0)
            UpdateLastModified(modifiedUtcTicks);

        return child;
    }

    public void AddDirectFile(string name, string fullPath, long logicalBytes, long allocatedBytes, long modifiedUtcTicks)
    {
        if (logicalBytes < 0) logicalBytes = 0;
        if (allocatedBytes < 0) allocatedBytes = 0;

        lock (_sync)
        {
            if (_filesGroup is null)
            {
                _filesGroup = new FolderSizeNode("[1 File]", FullPath, parent: this, isFilesGroup: true);
            }

            Interlocked.Add(ref _filesGroup._logicalBytes, logicalBytes);
            Interlocked.Add(ref _filesGroup._allocatedBytes, allocatedBytes);
            long directCount = Interlocked.Increment(ref _filesGroup._fileCount);
            _filesGroup.Name = directCount == 1 ? "[1 File]" : $"[{directCount:N0} Files]";
            if (modifiedUtcTicks > Volatile.Read(ref _filesGroup._lastModifiedUtcTicks))
                Volatile.Write(ref _filesGroup._lastModifiedUtcTicks, modifiedUtcTicks);

            if (_directFileNodes.Count < MaxIndividualFilesPerGroup)
            {
                var fileNode = new FolderSizeNode(name, fullPath, parent: _filesGroup, isFile: true);
                Volatile.Write(ref fileNode._logicalBytes, logicalBytes);
                Volatile.Write(ref fileNode._allocatedBytes, allocatedBytes);
                Volatile.Write(ref fileNode._fileCount, 1);
                Volatile.Write(ref fileNode._lastModifiedUtcTicks, modifiedUtcTicks);
                _directFileNodes.Add(fileNode);
            }
            else if (logicalBytes > 0)
            {
                int minIdx = 0;
                long minSize = _directFileNodes[0].LogicalBytes;
                for (int i = 1; i < _directFileNodes.Count; i++)
                {
                    long sz = _directFileNodes[i].LogicalBytes;
                    if (sz < minSize)
                    {
                        minSize = sz;
                        minIdx = i;
                    }
                }
                if (logicalBytes > minSize)
                {
                    var fileNode = new FolderSizeNode(name, fullPath, parent: _filesGroup, isFile: true);
                    Volatile.Write(ref fileNode._logicalBytes, logicalBytes);
                    Volatile.Write(ref fileNode._allocatedBytes, allocatedBytes);
                    Volatile.Write(ref fileNode._fileCount, 1);
                    Volatile.Write(ref fileNode._lastModifiedUtcTicks, modifiedUtcTicks);
                    _directFileNodes[minIdx] = fileNode;
                }
            }
        }

        for (FolderSizeNode? cur = this; cur is not null; cur = cur.Parent)
        {
            Interlocked.Add(ref cur._logicalBytes, logicalBytes);
            Interlocked.Add(ref cur._allocatedBytes, allocatedBytes);
            Interlocked.Increment(ref cur._fileCount);
        }

        if (modifiedUtcTicks > 0)
            UpdateLastModified(modifiedUtcTicks);
    }

    public bool HasChildren
    {
        get
        {
            lock (_sync)
            {
                if (IsFilesGroup)
                    return false;
                if (IsFile)
                    return false;
                return _subfolders.Count > 0 || _filesGroup is not null;
            }
        }
    }

    public bool HasExpandableChildren
    {
        get
        {
            lock (_sync)
            {
                if (IsFile) return false;
                if (IsFilesGroup) return Parent is not null && Parent._directFileNodes.Count > 0;
                return _subfolders.Count > 0 || _filesGroup is not null;
            }
        }
    }

    public List<FolderSizeNode> GetChildrenSnapshot()
    {
        lock (_sync)
        {
            if (IsFile) return [];
            if (IsFilesGroup)
                return Parent is null ? [] : [.. Parent._directFileNodes];

            var list = new List<FolderSizeNode>(_subfolders.Count + (_filesGroup is null ? 0 : 1));
            list.AddRange(_subfolders);
            if (_filesGroup is not null)
                list.Add(_filesGroup);
            return list;
        }
    }

    public void AttachDemoChild(FolderSizeNode child)
    {
        lock (_sync)
        {
            if (child.IsFile && IsFilesGroup && Parent is not null)
            {
                Parent._directFileNodes.Add(child);
                return;
            }
            if (child.IsFilesGroup)
                _filesGroup = child;
            else
                _subfolders.Add(child);
        }
    }

    public void SetDemoMetrics(
        long logicalBytes,
        long allocatedBytes,
        long fileCount,
        long folderCount,
        long lastModifiedUtcTicks,
        bool isScanning = false,
        bool accessDenied = false)
    {
        Volatile.Write(ref _logicalBytes, logicalBytes);
        Volatile.Write(ref _allocatedBytes, allocatedBytes);
        Volatile.Write(ref _fileCount, fileCount);
        Volatile.Write(ref _folderCount, folderCount);
        Volatile.Write(ref _lastModifiedUtcTicks, lastModifiedUtcTicks);
        Volatile.Write(ref _pendingWork, isScanning ? 1 : 0);
        Volatile.Write(ref _accessDenied, accessDenied ? 1 : 0);
    }
}

/// <summary>
/// Concurrent non-blocking directory size analyzer matching TreeSize-style inspection.
/// Skips reparse points to avoid junction/symlink cycles and tracks per-subtree pending work
/// so the UI can show live hourglass badges on folders still being processed.
/// </summary>
public static class FolderSizeScanner
{
    public static FolderSizeNode CreateRoot(string rootPath)
    {
        string normalized = Path.GetFullPath(rootPath);
        string? pathRoot = Path.GetPathRoot(normalized);
        bool isDriveRoot = !string.IsNullOrEmpty(pathRoot)
            && string.Equals(normalized.TrimEnd('\\', '/'), pathRoot.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

        string name = isDriveRoot
            ? normalized
            : Path.GetFileName(normalized.TrimEnd('\\', '/'));
        if (string.IsNullOrEmpty(name))
            name = normalized;

        return new FolderSizeNode(name, normalized, parent: null, isDriveRoot: isDriveRoot)
        {
            IsExpanded = true
        };
    }

    public static async Task ScanAsync(FolderSizeNode root, CancellationToken ct, int maxConcurrency = 0)
    {
        int workers = maxConcurrency > 0 ? maxConcurrency : Math.Clamp(Environment.ProcessorCount, 2, 8);
        var queue = new ConcurrentQueue<FolderSizeNode>();
        using var signal = new SemaphoreSlim(0);
        int pendingFolders = 0;

        void Enqueue(FolderSizeNode node)
        {
            node.IncrementPendingSubtree();
            Interlocked.Increment(ref pendingFolders);
            queue.Enqueue(node);
            signal.Release();
        }

        Enqueue(root);

        var tasks = new Task[workers];
        for (int w = 0; w < workers; w++)
        {
            tasks[w] = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    if (!queue.TryDequeue(out var node))
                    {
                        if (Volatile.Read(ref pendingFolders) <= 0)
                            break;
                        try
                        {
                            await signal.WaitAsync(50, ct).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                        continue;
                    }

                    try
                    {
                        ProcessFolder(node, Enqueue, ct);
                    }
                    finally
                    {
                        node.DecrementPendingSubtree();
                        if (Interlocked.Decrement(ref pendingFolders) == 0)
                            signal.Release(workers);
                    }
                }
            }, CancellationToken.None);
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);

        if (ct.IsCancellationRequested)
            root.ClearPendingRecursive();
    }

    private static void ProcessFolder(FolderSizeNode node, Action<FolderSizeNode> enqueue, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;

        DirectoryInfo di;
        try
        {
            di = new DirectoryInfo(node.FullPath);
            if (!di.Exists)
            {
                node.MarkAccessDenied();
                return;
            }
            node.UpdateLastModified(di.LastWriteTimeUtc.Ticks);
        }
        catch (UnauthorizedAccessException)
        {
            node.MarkAccessDenied();
            return;
        }
        catch (IOException)
        {
            node.MarkAccessDenied();
            return;
        }

        try
        {
            foreach (var fsi in di.EnumerateFileSystemInfos())
            {
                if (ct.IsCancellationRequested) return;

                FileAttributes attrs;
                try
                {
                    attrs = fsi.Attributes;
                }
                catch
                {
                    continue;
                }

                // Skip junctions, symlinks, and mount points to prevent infinite cycles
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                    continue;

                if ((attrs & FileAttributes.Directory) != 0)
                {
                    long modTicks = 0;
                    try { modTicks = fsi.LastWriteTimeUtc.Ticks; } catch { }
                    var child = node.AddSubfolder(fsi.Name, fsi.FullName, modTicks);
                    enqueue(child);
                }
                else
                {
                    try
                    {
                        long len = fsi is FileInfo fi ? fi.Length : 0;
                        long alloc = FolderSizeNode.ComputeAllocatedBytes(len);
                        long modTicks = fsi.LastWriteTimeUtc.Ticks;
                        node.AddDirectFile(fsi.Name, fsi.FullName, len, alloc, modTicks);
                    }
                    catch
                    {
                        // Ignore transiently locked or inaccessible files
                    }
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            node.MarkAccessDenied();
        }
        catch (IOException)
        {
            node.MarkAccessDenied();
        }
    }

    public static List<TreeSizeFlatRow> FlattenVisible(
        FolderSizeNode root,
        TreeSizeSortColumn sortColumn = TreeSizeSortColumn.Size,
        bool descending = true)
    {
        var rows = new List<TreeSizeFlatRow>(64);
        FlattenRecursive(root, 0, sortColumn, descending, rows);
        return rows;
    }

    private static void FlattenRecursive(
        FolderSizeNode node,
        int depth,
        TreeSizeSortColumn sortColumn,
        bool descending,
        List<TreeSizeFlatRow> output)
    {
        bool hasChildren = node.HasExpandableChildren;
        output.Add(new TreeSizeFlatRow(node, depth, hasChildren));

        if (!node.IsExpanded || !hasChildren)
            return;

        var children = node.GetChildrenSnapshot();
        children.Sort((a, b) => CompareNodes(a, b, sortColumn, descending));

        for (int i = 0; i < children.Count; i++)
            FlattenRecursive(children[i], depth + 1, sortColumn, descending, output);
    }

    public static int CompareNodes(FolderSizeNode a, FolderSizeNode b, TreeSizeSortColumn col, bool descending)
    {
        int cmp = col switch
        {
            TreeSizeSortColumn.Name => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name),
            TreeSizeSortColumn.Size => a.LogicalBytes.CompareTo(b.LogicalBytes),
            TreeSizeSortColumn.Allocated => a.AllocatedBytes.CompareTo(b.AllocatedBytes),
            TreeSizeSortColumn.Files => a.FileCount.CompareTo(b.FileCount),
            TreeSizeSortColumn.Folders => a.FolderCount.CompareTo(b.FolderCount),
            TreeSizeSortColumn.Percent => a.PercentOfParent.CompareTo(b.PercentOfParent),
            TreeSizeSortColumn.Modified => a.LastModifiedUtcTicks.CompareTo(b.LastModifiedUtcTicks),
            _ => a.LogicalBytes.CompareTo(b.LogicalBytes),
        };

        if (cmp == 0)
            cmp = StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);

        return descending ? -cmp : cmp;
    }

    /// <summary>
    /// Creates a deterministic TreeSize showcase fixture illustrating live hourglass badges,
    /// access-denied warning triangles, proportional gold bars, and `[N Files]` grouping.
    /// </summary>
    public static FolderSizeNode CreateDemoFixture()
    {
        const long KB = 1024L;
        const long MB = 1024L * KB;
        const long GB = 1024L * MB;

        var now = new DateTime(2026, 12, 25, 17, 15, 0, DateTimeKind.Utc);
        var root = new FolderSizeNode(@"C:\", @"C:\", parent: null, isDriveRoot: true) { IsExpanded = true };
        root.SetDemoMetrics((long)(443.5 * GB), (long)(443.3 * GB), 1_118_263, 270_177, now.Ticks, isScanning: true);

        void AddDir(string name, double logicalGb, double allocGb, long files, long folders, DateTime mod, bool scanning = false, bool denied = false, bool withDummyChild = true)
        {
            var d = new FolderSizeNode(name, Path.Combine(@"C:\", name), root);
            d.SetDemoMetrics((long)(logicalGb * GB), (long)(allocGb * GB), files, folders, mod.Ticks, isScanning: scanning, accessDenied: denied);
            if (withDummyChild)
            {
                var sub = new FolderSizeNode("...", Path.Combine(@"C:\", name, "..."), d);
                sub.SetDemoMetrics(0, 0, 0, 0, mod.Ticks);
                d.AttachDemoChild(sub);
            }
            root.AttachDemoChild(d);
        }

        AddDir("Users", 294.1, 293.1, 731_268, 121_422, now);
        AddDir("Windows", 61.2, 61.4, 167_031, 105_310, now, scanning: true);
        AddDir("Program Files (x86)", 33.4, 34.6, 95_040, 10_397, now);
        AddDir("Program Files", 30.8, 30.7, 96_445, 16_107, now, scanning: true);
        AddDir("ProgramData", 21.6, 21.6, 28_439, 16_911, now, scanning: true);
        AddDir("$WinREAgent", 1.6, 1.6, 8, 4, new DateTime(2026, 12, 11, 10, 0, 0, DateTimeKind.Utc), scanning: true);

        var filesGroup = new FolderSizeNode("[6 Files]", @"C:\", root, isFilesGroup: true);
        filesGroup.SetDemoMetrics((long)(528.0 * MB), (long)(528.0 * MB), 6, 0, now.Ticks);
        var sampleFile = new FolderSizeNode("pagefile.sys", @"C:\pagefile.sys", filesGroup, isFile: true);
        sampleFile.SetDemoMetrics((long)(512.0 * MB), (long)(512.0 * MB), 1, 0, now.Ticks);
        filesGroup.AttachDemoChild(sampleFile);
        root.AttachDemoChild(filesGroup);

        AddDir("$Recycle.Bin", 0.000002, 0.0, 14, 3, now, scanning: true);
        AddDir("Recovery", 0.000004, 0.000001, 1, 0, new DateTime(2026, 5, 13, 8, 0, 0, DateTimeKind.Utc), withDummyChild: false);
        AddDir("$WINDOWS.~BT", 0.0, 0.0, 1, 3, new DateTime(2026, 11, 22, 14, 0, 0, DateTimeKind.Utc), scanning: true);
        AddDir("Intel", 0.0, 0.0, 10, 13, new DateTime(2026, 7, 4, 12, 0, 0, DateTimeKind.Utc));
        AddDir("System Volume Information", 0.0, 0.0, 0, 0, now, denied: true, withDummyChild: false);
        AddDir("tmp", 0.0, 0.0, 0, 0, new DateTime(2026, 8, 22, 9, 0, 0, DateTimeKind.Utc), withDummyChild: false);

        return root;
    }
}
