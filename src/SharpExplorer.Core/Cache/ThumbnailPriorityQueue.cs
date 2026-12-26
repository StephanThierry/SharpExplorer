namespace SharpExplorer.Core.Cache;

public readonly record struct ThumbnailWorkItem(
    ulong Key,
    string FullPath,
    int TargetWidth,
    long Generation,
    int VisualOrder,
    object Owner,
    Action OnReady,
    bool IsVideo,
    bool IsSvg,
    bool IsFolder = false);

/// <summary>
/// Thread-safe, viewport-aware thumbnail work scheduler.
/// Guarantees that items visible in the most recent render pass (highest Generation,
/// lowest VisualOrder) are always dequeued first, while scrolled-past pending items
/// are pruned immediately and off-screen active video extractions are flagged for cancellation.
/// </summary>
public sealed class ThumbnailPriorityQueue
{
    private readonly object _gate = new();
    private readonly Dictionary<object, HashSet<ulong>> _buildingVisible = [];
    private readonly Dictionary<object, HashSet<ulong>> _committedVisible = [];
    private readonly Dictionary<ulong, ThumbnailWorkItem> _pending = [];
    private readonly Dictionary<ulong, ThumbnailWorkItem> _active = [];
    private long _generation;

    public int PendingCount
    {
        get
        {
            lock (_gate)
                return _pending.Count;
        }
    }

    public long BeginViewportPass(object owner)
    {
        lock (_gate)
        {
            _generation++;
            if (_buildingVisible.TryGetValue(owner, out var set))
                set.Clear();
            else
                _buildingVisible[owner] = [];
            return _generation;
        }
    }

    /// <summary>
    /// Marks <paramref name="item"/> visible for its owner's in-progress pass and enqueues or
    /// promotes it. Returns <c>true</c> only when a new pending item was added (so the caller
    /// should signal a worker).
    /// </summary>
    public bool MarkVisibleAndEnqueue(ThumbnailWorkItem item)
    {
        lock (_gate)
        {
            if (!_buildingVisible.TryGetValue(item.Owner, out var set))
            {
                set = [];
                _buildingVisible[item.Owner] = set;
            }
            set.Add(item.Key);

            if (_active.ContainsKey(item.Key))
                return false;

            if (_pending.ContainsKey(item.Key))
            {
                _pending[item.Key] = item;
                return false;
            }

            _pending[item.Key] = item;
            return true;
        }
    }

    /// <summary>
    /// Commits the owner's visible set, drops scrolled-past pending items that are no longer
    /// visible in any pane, and returns active off-screen video keys that should be cancelled.
    /// </summary>
    public IReadOnlyList<ulong> EndViewportPass(object owner)
    {
        lock (_gate)
        {
            if (_buildingVisible.Remove(owner, out var built))
                _committedVisible[owner] = built;
            else
                _committedVisible.Remove(owner);

            PrunePendingLocked();

            List<ulong>? cancelVideoKeys = null;
            foreach (var kv in _active)
            {
                if ((kv.Value.IsVideo || kv.Value.IsFolder) && !IsVisibleAnywhereLocked(kv.Key))
                {
                    cancelVideoKeys ??= [];
                    cancelVideoKeys.Add(kv.Key);
                }
            }
            return cancelVideoKeys ?? (IReadOnlyList<ulong>)[];
        }
    }

    public IReadOnlyList<ulong> ClearOwner(object owner)
    {
        lock (_gate)
        {
            _buildingVisible.Remove(owner);
            _committedVisible.Remove(owner);
            PrunePendingLocked();

            List<ulong>? cancelKeys = null;
            foreach (var kv in _active)
            {
                if (ReferenceEquals(kv.Value.Owner, owner) && !IsVisibleAnywhereLocked(kv.Key))
                {
                    cancelKeys ??= [];
                    cancelKeys.Add(kv.Key);
                }
            }
            return cancelKeys ?? (IReadOnlyList<ulong>)[];
        }
    }

    public bool TryDequeueNext(out ThumbnailWorkItem item)
    {
        lock (_gate)
        {
            if (_pending.Count == 0)
            {
                item = default;
                return false;
            }

            bool found = false;
            ThumbnailWorkItem best = default;
            foreach (var candidate in _pending.Values)
            {
                if (!found
                    || candidate.Generation > best.Generation
                    || (candidate.Generation == best.Generation && candidate.VisualOrder < best.VisualOrder))
                {
                    best = candidate;
                    found = true;
                }
            }

            _pending.Remove(best.Key);
            _active[best.Key] = best;
            item = best;
            return true;
        }
    }

    public void MarkCompleted(ulong key)
    {
        lock (_gate)
            _active.Remove(key);
    }

    public IReadOnlyList<ulong> ClearAll()
    {
        lock (_gate)
        {
            _buildingVisible.Clear();
            _committedVisible.Clear();
            _pending.Clear();
            if (_active.Count == 0)
                return [];
            var keys = new List<ulong>(_active.Keys);
            _active.Clear();
            return keys;
        }
    }

    private void PrunePendingLocked()
    {
        if (_pending.Count == 0) return;

        List<ulong>? remove = null;
        foreach (ulong key in _pending.Keys)
        {
            if (!IsVisibleAnywhereLocked(key))
            {
                remove ??= [];
                remove.Add(key);
            }
        }
        if (remove is not null)
        {
            for (int i = 0; i < remove.Count; i++)
                _pending.Remove(remove[i]);
        }
    }

    private bool IsVisibleAnywhereLocked(ulong key)
    {
        foreach (var set in _committedVisible.Values)
        {
            if (set.Contains(key))
                return true;
        }
        return false;
    }
}
