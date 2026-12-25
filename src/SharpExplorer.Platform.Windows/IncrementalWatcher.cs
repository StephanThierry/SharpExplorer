using System.Collections.Concurrent;

namespace SharpExplorer.Platform.Windows;

/// <summary>
/// Off-thread live directory watcher with burst debouncing (`max_wait = debounce * 5`),
/// `MaxIncrementalNames = 256` full-rescan fallback, and `\\?\` long-path prefix handling.
/// </summary>
public sealed class IncrementalWatcher : IDisposable
{
    public const int MaxIncrementalNames = 256;
    private readonly TimeSpan _debounce;
    private readonly TimeSpan _maxWait;
    private readonly Action<IReadOnlyList<string>?, bool> _onChanges; // (changedNames, needsFullRescan)

    private readonly FileSystemWatcher _watcher;
    private readonly ConcurrentDictionary<string, byte> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer _timer;
    private long _burstStartTick;
    private bool _needsRescan;
    private bool _disposed;

    public IncrementalWatcher(
        string directoryPath,
        Action<IReadOnlyList<string>?, bool> onChanges,
        TimeSpan? debounce = null)
    {
        _onChanges = onChanges;
        _debounce = debounce ?? TimeSpan.FromMilliseconds(120);
        _maxWait = TimeSpan.FromTicks(_debounce.Ticks * 5);

        string watchPath = directoryPath.Length >= 240 && !directoryPath.StartsWith(@"\\?\", StringComparison.Ordinal)
            ? @"\\?\" + directoryPath
            : directoryPath;

        _timer = new Timer(Flush, null, Timeout.Infinite, Timeout.Infinite);
        _watcher = new FileSystemWatcher(watchPath)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            InternalBufferSize = 64 * 1024
        };
        _watcher.Created += (_, e) => Enqueue(e.Name);
        _watcher.Changed += (_, e) => Enqueue(e.Name);
        _watcher.Deleted += (_, e) => Enqueue(e.Name);
        _watcher.Renamed += (_, e) =>
        {
            Enqueue(e.OldName);
            Enqueue(e.Name);
        };
        _watcher.Error += (_, _) =>
        {
            _needsRescan = true;
            ScheduleFlush();
        };
        _watcher.EnableRaisingEvents = true;
    }

    private void Enqueue(string? name)
    {
        if (_disposed) return;
        if (string.IsNullOrEmpty(name))
        {
            _needsRescan = true;
        }
        else if (_pending.Count >= MaxIncrementalNames)
        {
            _needsRescan = true;
        }
        else
        {
            _pending[name] = 0;
        }
        ScheduleFlush();
    }

    private void ScheduleFlush()
    {
        long now = Environment.TickCount64;
        long start = Interlocked.CompareExchange(ref _burstStartTick, now, 0);
        if (start != 0 && now - start >= _maxWait.TotalMilliseconds)
        {
            _timer.Change(0, Timeout.Infinite);
        }
        else
        {
            _timer.Change(_debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void Flush(object? state)
    {
        if (_disposed) return;
        Interlocked.Exchange(ref _burstStartTick, 0);

        if (_needsRescan)
        {
            _needsRescan = false;
            _pending.Clear();
            _onChanges(null, true);
            return;
        }

        if (_pending.IsEmpty) return;
        var names = new List<string>(_pending.Keys);
        _pending.Clear();
        _onChanges(names, false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
        _timer.Dispose();
    }
}
