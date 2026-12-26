using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SharpExplorer.Core.Settings;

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
public sealed partial class StaDispatcher : IDisposable
{
    [LibraryImport("ole32.dll")]
    private static partial int OleInitialize(nint pvReserved);

    [LibraryImport("ole32.dll")]
    private static partial void OleUninitialize();

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Msg
    {
        public nint Hwnd;
        public uint Message;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int PtX;
        public int PtY;
    }

    private const uint QS_ALLINPUT = 0x04FF;
    private const uint MWMO_INPUTAVAILABLE = 0x0004;
    private const uint PM_REMOVE = 0x0001;
    private const uint WM_QUIT = 0x0012;
    private const uint WAIT_OBJECT_0 = 0;

    [LibraryImport("user32.dll")]
    private static unsafe partial uint MsgWaitForMultipleObjectsEx(
        uint nCount,
        nint* pHandles,
        uint dwMilliseconds,
        uint dwWakeMask,
        uint dwFlags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PeekMessageW(
        out Win32Msg lpMsg,
        nint hWnd,
        uint wMsgFilterMin,
        uint wMsgFilterMax,
        uint wRemoveMsg);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TranslateMessage(in Win32Msg lpMsg);

    [LibraryImport("user32.dll")]
    private static partial nint DispatchMessageW(in Win32Msg lpMsg);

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
                if (t.IsFaulted && t.Exception?.InnerException is TimeoutException)
                {
                    if (lane == StaLane.Menu)
                    {
                        ReplaceHungMenuLane(worker);
                        tcs.TrySetException(new TimeoutException("Shell context menu handler hung and was isolated on a leaked STA thread."));
                    }
                    else
                    {
                        tcs.TrySetException(new TimeoutException($"STA lane '{lane}' operation timed out after {effectiveTimeout.TotalMilliseconds:0} ms."));
                    }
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

        private static void PumpPendingMessages()
        {
            while (PeekMessageW(out var msg, nint.Zero, 0, 0, PM_REMOVE))
            {
                if (msg.Message == WM_QUIT)
                    break;
                TranslateMessage(in msg);
                DispatchMessageW(in msg);
            }
        }

        private unsafe void RunLoop()
        {
            CurrentLane.Value = _lane;
            int oleHr = OleInitialize(nint.Zero);
            bool addedRef = false;
            try
            {
                _signal.SafeWaitHandle.DangerousAddRef(ref addedRef);
                nint waitHandle = _signal.SafeWaitHandle.DangerousGetHandle();
                while (!_stop)
                {
                    if (_urgent.TryDequeue(out var act) || _normal.TryDequeue(out act))
                    {
                        act();
                        PumpPendingMessages();
                    }
                    else
                    {
                        uint wait = MsgWaitForMultipleObjectsEx(1, &waitHandle, 100, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
                        if (wait == WAIT_OBJECT_0 + 1 || wait == WAIT_OBJECT_0)
                            PumpPendingMessages();
                    }
                }
            }
            finally
            {
                if (addedRef)
                    _signal.SafeWaitHandle.DangerousRelease();
                if (oleHr >= 0)
                    OleUninitialize();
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
    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static bool AreSameVolume(string pathA, string pathB)
    {
        if (string.IsNullOrWhiteSpace(pathA) || string.IsNullOrWhiteSpace(pathB))
            return false;

        try
        {
            string rootA = Path.GetPathRoot(Path.GetFullPath(pathA)) ?? "";
            string rootB = Path.GetPathRoot(Path.GetFullPath(pathB)) ?? "";
            return rootA.Length > 0 && string.Equals(rootA.TrimEnd('\\', '/'), rootB.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            string rootA = Path.GetPathRoot(pathA) ?? "";
            string rootB = Path.GetPathRoot(pathB) ?? "";
            return rootA.Length > 0 && string.Equals(rootA.TrimEnd('\\', '/'), rootB.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
    }

    public static bool IsRemotePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        string trimmed = path.Trim();
        return trimmed.StartsWith(@"\\", StringComparison.Ordinal)
            || trimmed.StartsWith("//", StringComparison.Ordinal)
            || trimmed.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("sftp://", StringComparison.OrdinalIgnoreCase);
    }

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

    public static DragDropAllowedEffects ResolveLeftDragAction(
        IReadOnlyList<string> sources,
        string destDir,
        bool ctrl,
        bool shift,
        bool alt,
        PlainDragMode plainDrag,
        bool copyOnly,
        DragDropAllowedEffects allowed)
    {
        bool isRemote = IsRemotePath(destDir);
        if ((alt || (ctrl && shift)) && !isRemote && (allowed & DragDropAllowedEffects.Link) != 0)
            return DragDropAllowedEffects.Link;

        if (copyOnly)
            return (allowed & DragDropAllowedEffects.Copy) != 0 ? DragDropAllowedEffects.Copy : DragDropAllowedEffects.None;

        if (ctrl)
            return (allowed & DragDropAllowedEffects.Copy) != 0 ? DragDropAllowedEffects.Copy : DragDropAllowedEffects.None;

        if (shift)
        {
            if ((allowed & DragDropAllowedEffects.Move) != 0)
                return DragDropAllowedEffects.Move;
            return (allowed & DragDropAllowedEffects.Copy) != 0 ? DragDropAllowedEffects.Copy : DragDropAllowedEffects.None;
        }

        if (plainDrag == PlainDragMode.AlwaysCopy)
            return (allowed & DragDropAllowedEffects.Copy) != 0 ? DragDropAllowedEffects.Copy : DragDropAllowedEffects.None;

        if (plainDrag == PlainDragMode.AlwaysMove)
        {
            if ((allowed & DragDropAllowedEffects.Move) != 0)
                return DragDropAllowedEffects.Move;
            return (allowed & DragDropAllowedEffects.Copy) != 0 ? DragDropAllowedEffects.Copy : DragDropAllowedEffects.None;
        }

        bool sameVol = sources.Count > 0 && AreSameVolume(sources[0], destDir);
        return ResolveLeftDragDefault(sameVol, isRemote, copyOnly, allowed);
    }

    public static bool IsInvalidDrop(IReadOnlyList<string> sources, string destDir, DragDropAllowedEffects action)
    {
        if (sources.Count == 0 || string.IsNullOrWhiteSpace(destDir))
            return true;

        string normDest = destDir.Replace('/', '\\').TrimEnd('\\');
        bool allSameParent = true;

        foreach (var src in sources)
        {
            if (string.IsNullOrWhiteSpace(src))
                continue;

            string normSrc = src.Replace('/', '\\').TrimEnd('\\');
            if (string.Equals(normSrc, normDest, StringComparison.OrdinalIgnoreCase))
                return true;

            if (normDest.StartsWith(normSrc + "\\", StringComparison.OrdinalIgnoreCase))
                return true;

            string? srcParent = Path.GetDirectoryName(normSrc)?.Replace('/', '\\').TrimEnd('\\');
            if (!string.Equals(srcParent, normDest, StringComparison.OrdinalIgnoreCase))
                allSameParent = false;
        }

        if (action == DragDropAllowedEffects.Move && allSameParent)
            return true;

        return false;
    }

    public static bool AreAllInSameParent(IReadOnlyList<string> sources, string destDir)
    {
        if (sources.Count == 0 || string.IsNullOrWhiteSpace(destDir))
            return false;

        string normDest = destDir.Replace('/', '\\').TrimEnd('\\');
        bool any = false;
        foreach (var src in sources)
        {
            if (string.IsNullOrWhiteSpace(src))
                continue;
            any = true;
            string normSrc = src.Replace('/', '\\').TrimEnd('\\');
            string? srcParent = Path.GetDirectoryName(normSrc)?.Replace('/', '\\').TrimEnd('\\');
            if (!string.Equals(srcParent, normDest, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return any;
    }

    public static List<RightDragMenuOption> BuildRightDragMenu(
        bool sameVolume,
        bool isRemoteDest,
        bool copyOnly,
        DragDropAllowedEffects allowed)
        => BuildRightDragMenu(sameVolume, isRemoteDest, copyOnly, allowed, PlainDragMode.OsDefault, allSameParent: false);

    public static List<RightDragMenuOption> BuildRightDragMenu(
        bool sameVolume,
        bool isRemoteDest,
        bool copyOnly,
        DragDropAllowedEffects allowed,
        PlainDragMode plainDrag)
        => BuildRightDragMenu(sameVolume, isRemoteDest, copyOnly, allowed, plainDrag, allSameParent: false);

    public static List<RightDragMenuOption> BuildRightDragMenu(
        bool sameVolume,
        bool isRemoteDest,
        bool copyOnly,
        DragDropAllowedEffects allowed,
        PlainDragMode plainDrag,
        bool allSameParent)
    {
        bool canMove = !copyOnly && !allSameParent && (allowed & DragDropAllowedEffects.Move) != 0;
        bool canCopy = (allowed & DragDropAllowedEffects.Copy) != 0;

        DragDropAllowedEffects def = allSameParent
            ? (canCopy ? DragDropAllowedEffects.Copy : DragDropAllowedEffects.None)
            : plainDrag switch
            {
                PlainDragMode.AlwaysCopy when canCopy => DragDropAllowedEffects.Copy,
                PlainDragMode.AlwaysMove when canMove => DragDropAllowedEffects.Move,
                _ => ResolveLeftDragDefault(sameVolume, isRemoteDest, copyOnly, allowed),
            };

        var items = new List<RightDragMenuOption>(4);

        if (canCopy)
            items.Add(new RightDragMenuOption("Copy here", DragDropAllowedEffects.Copy, def == DragDropAllowedEffects.Copy));
        if (canMove)
            items.Add(new RightDragMenuOption("Move here", DragDropAllowedEffects.Move, def == DragDropAllowedEffects.Move));
        if (!isRemoteDest && (allowed & DragDropAllowedEffects.Link) != 0)
            items.Add(new RightDragMenuOption("Create shortcut(s) here", DragDropAllowedEffects.Link, false));
        items.Add(new RightDragMenuOption("Cancel", DragDropAllowedEffects.None, false));

        return items;
    }

    /// <summary>Sanitizes virtual clipboard/drag filenames against zip-slip (`..`), rooted paths, reserved names, and bad chars.</summary>
    public static string SanitizeVirtualFileName(string rawName)
    {
        string cleaned = rawName.Replace('/', '\\');
        int lastSep = cleaned.LastIndexOf('\\');
        if (lastSep >= 0) cleaned = cleaned[(lastSep + 1)..];
        cleaned = cleaned.Replace("..", "_");
        foreach (char bad in Path.GetInvalidFileNameChars())
            cleaned = cleaned.Replace(bad, '_');
        cleaned = cleaned.Trim().TrimEnd('.', ' ');
        if (string.IsNullOrEmpty(cleaned))
            return "virtual-file.bin";

        string stem = Path.GetFileNameWithoutExtension(cleaned);
        if (ReservedDeviceNames.Contains(stem) || ReservedDeviceNames.Contains(cleaned))
            cleaned = "_" + cleaned;

        return cleaned;
    }
}
