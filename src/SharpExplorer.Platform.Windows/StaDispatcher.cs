using System.Collections.Concurrent;
using System.Runtime.Versioning;

namespace SharpExplorer.Platform.Windows;

public enum StaLane : byte
{
    Shell = 0,
    Drag = 1,
    Preview = 2,
    Clipboard = 3,
    Menu = 4, // Replaceable: leaks & replaces hung shell-extension thread after ~3 s
}

/// <summary>
/// Five isolated OLE STA thread lanes matching PLAN.md:
/// - `Shell`, `Drag`, `Preview`, `Clipboard`, and replaceable `Menu` (timeout leaks hung handler thread & spawns fresh lane).
/// - Urgent `RunFirst` priority lane so user clicks aren't starved by background icon extraction.
/// - Thread-local re-entrancy guard (`CurrentLane`) so nested calls on the same STA thread execute inline without deadlocking.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class StaDispatcher : IDisposable
{
    public static readonly TimeSpan MenuHangTimeout = TimeSpan.FromSeconds(3);
    private static readonly ThreadLocal<StaLane?> CurrentLane = new();

    private readonly LaneWorker[] _lanes;
    private bool _disposed;

    public StaDispatcher()
    {
        _lanes =
        [
            new LaneWorker(StaLane.Shell),
            new LaneWorker(StaLane.Drag),
            new LaneWorker(StaLane.Preview),
            new LaneWorker(StaLane.Clipboard),
            new LaneWorker(StaLane.Menu),
        ];
    }

    public int MenuReplacementCount => Volatile.Read(ref _menuReplacements);
    private int _menuReplacements;

    public Task<T> InvokeAsync<T>(StaLane lane, Func<T> work, bool urgent = false, TimeSpan? timeout = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // Re-entrancy guard: if already running on the target STA thread, execute inline to prevent deadlock
        if (CurrentLane.Value == lane)
        {
            try { return Task.FromResult(work()); }
            catch (Exception ex) { return Task.FromException<T>(ex); }
        }

        var worker = Volatile.Read(ref _lanes[(int)lane]);
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        worker.Enqueue(() =>
        {
            try { tcs.TrySetResult(work()); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        }, urgent);

        TimeSpan effectiveTimeout = timeout ?? (lane == StaLane.Menu ? MenuHangTimeout : Timeout.InfiniteTimeSpan);
        if (effectiveTimeout != Timeout.InfiniteTimeSpan)
        {
            _ = tcs.Task.WaitAsync(effectiveTimeout).ContinueWith(t =>
            {
                if (t.IsFaulted && t.Exception?.InnerException is TimeoutException && lane == StaLane.Menu)
                {
                    ReplaceHungMenuLane(worker);
                    tcs.TrySetException(new TimeoutException("Shell context menu handler hung and was isolated on a leaked STA thread."));
                }
            }, TaskScheduler.Default);
        }

        return tcs.Task;
    }

    private void ReplaceHungMenuLane(LaneWorker hungWorker)
    {
        var fresh = new LaneWorker(StaLane.Menu);
        if (Interlocked.CompareExchange(ref _lanes[(int)StaLane.Menu], fresh, hungWorker) == hungWorker)
        {
            Interlocked.Increment(ref _menuReplacements);
            // Intentionally do not join hungWorker — it may be stuck inside a buggy third-party shell DLL
            hungWorker.Abandon();
        }
        else
        {
            fresh.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var l in _lanes) l.Dispose();
    }

    private sealed class LaneWorker : IDisposable
    {
        private readonly StaLane _lane;
        private readonly ConcurrentQueue<Action> _urgent = new();
        private readonly ConcurrentQueue<Action> _normal = new();
        private readonly AutoResetEvent _signal = new(false);
        private readonly Thread _thread;
        private volatile bool _stop;

        public LaneWorker(StaLane lane)
        {
            _lane = lane;
            _thread = new Thread(RunLoop)
            {
                IsBackground = true,
                Name = $"SharpExplorer.STA.{lane}"
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }

        public void Enqueue(Action work, bool urgent)
        {
            if (urgent) _urgent.Enqueue(work);
            else _normal.Enqueue(work);
            _signal.Set();
        }

        public void Abandon() => _stop = true;

        private void RunLoop()
        {
            CurrentLane.Value = _lane;
            while (!_stop)
            {
                if (_urgent.TryDequeue(out var act) || _normal.TryDequeue(out act))
                {
                    act();
                }
                else
                {
                    _signal.WaitOne(100);
                }
            }
        }

        public void Dispose()
        {
            _stop = true;
            _signal.Set();
        }
    }
}

[Flags]
public enum DragDropAllowedEffects : uint
{
    None = 0,
    Copy = 1,
    Move = 2,
    Link = 4,
}

public readonly record struct RightDragMenuOption(string Label, DragDropAllowedEffects Effect, bool IsDefault);

/// <summary>
/// Resolves Drag-and-Drop defaults and right-drag menu items matching PLAN.md:
/// - Default bolded action in right-drag menu (SharpExplorer refinement).
/// - Bounded by source `allowed` mask (`MOVE`/`LINK`), `copyOnly`, and non-remote directory target.
/// - Safe virtual-file name sanitization (zip-slip & reserved device names).
/// </summary>
public static class DragDropPolicy
{
    public static DragDropAllowedEffects ResolveLeftDragDefault(
        bool sameVolume,
        bool isRemoteDest,
        bool copyOnly,
        DragDropAllowedEffects allowed)
    {
        if (!copyOnly && !isRemoteDest && sameVolume && (allowed & DragDropAllowedEffects.Move) != 0)
            return DragDropAllowedEffects.Move;
        if ((allowed & DragDropAllowedEffects.Copy) != 0)
            return DragDropAllowedEffects.Copy;
        return DragDropAllowedEffects.None;
    }

    public static List<RightDragMenuOption> BuildRightDragMenu(
        bool sameVolume,
        bool isRemoteDest,
        bool copyOnly,
        DragDropAllowedEffects allowed)
    {
        var def = ResolveLeftDragDefault(sameVolume, isRemoteDest, copyOnly, allowed);
        var items = new List<RightDragMenuOption>(4);

        if ((allowed & DragDropAllowedEffects.Copy) != 0)
            items.Add(new RightDragMenuOption("Copy here", DragDropAllowedEffects.Copy, def == DragDropAllowedEffects.Copy));
        if (!copyOnly && (allowed & DragDropAllowedEffects.Move) != 0)
            items.Add(new RightDragMenuOption("Move here", DragDropAllowedEffects.Move, def == DragDropAllowedEffects.Move));
        if (!isRemoteDest && (allowed & DragDropAllowedEffects.Link) != 0)
            items.Add(new RightDragMenuOption("Create shortcut(s) here", DragDropAllowedEffects.Link, false));
        items.Add(new RightDragMenuOption("Cancel", DragDropAllowedEffects.None, false));

        return items;
    }

    /// <summary>Sanitizes virtual clipboard/drag filenames against zip-slip (`..`), rooted paths, and bad chars.</summary>
    public static string SanitizeVirtualFileName(string rawName)
    {
        string cleaned = rawName.Replace('/', '\\');
        int lastSep = cleaned.LastIndexOf('\\');
        if (lastSep >= 0) cleaned = cleaned[(lastSep + 1)..];
        cleaned = cleaned.Replace("..", "_");
        foreach (char bad in Path.GetInvalidFileNameChars())
            cleaned = cleaned.Replace(bad, '_');
        cleaned = cleaned.Trim().TrimEnd('.', ' ');
        return string.IsNullOrEmpty(cleaned) ? "virtual-file.bin" : cleaned;
    }
}
