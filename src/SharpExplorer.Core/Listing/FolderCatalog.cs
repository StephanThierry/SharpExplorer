using System.Text;
using System.Text.RegularExpressions;
using SharpExplorer.Core.Model;

namespace SharpExplorer.Core.Listing;

public enum SortKey : byte
{
    Name = 0,
    Modified = 1,
    Created = 2,
    Size = 3,
    Type = 4,
    Tag = 5,
    Path = 6,
    Sync = 7,
    Allocated = 8,
    Percent = 9,
}

public enum FolderOrder : byte
{
    FoldersFirst = 0,
    FilesFirst = 1,
    Mixed = 2,
}

public enum GroupByMode : byte
{
    None = 0,
    Name = 1,
    Type = 2,
    Modified = 3,
    Size = 4,
    Created = 5,
    Year = 6,
    Month = 7,
    Day = 8,
    Tag = 9,
    Folder = 10,
    Property = 11,
}

public readonly record struct SortColumn(SortKey Key, bool Descending);

public sealed class SortSpec
{
    public const int MaxSecondaryColumns = 3;

    public SortColumn Primary { get; set; } = new(SortKey.Name, false);
    public FolderOrder FolderOrder { get; set; } = FolderOrder.FoldersFirst;
    public bool MixFoldersWhenSortingBySize { get; set; }
    private readonly SortColumn[] _secondary = new SortColumn[MaxSecondaryColumns];
    public int SecondaryCount { get; private set; }

    public ReadOnlySpan<SortColumn> Secondary => _secondary.AsSpan(0, SecondaryCount);

    public void SetPrimary(SortKey key, bool descending)
    {
        Primary = new SortColumn(key, descending);
        SecondaryCount = 0;
    }

    public void AddOrToggleSecondary(SortKey key)
    {
        if (Primary.Key == key)
        {
            Primary = Primary with { Descending = !Primary.Descending };
            return;
        }
        for (int i = 0; i < SecondaryCount; i++)
        {
            if (_secondary[i].Key == key)
            {
                _secondary[i] = _secondary[i] with { Descending = !_secondary[i].Descending };
                return;
            }
        }
        if (SecondaryCount < MaxSecondaryColumns)
            _secondary[SecondaryCount++] = new SortColumn(key, false);
    }
}

public sealed class FilterOptions
{
    public string Query { get; set; } = "";
    public bool ShowHidden { get; set; } = false;
    public bool ShowSystem { get; set; } = false;
    public bool ShowDotFiles { get; set; } = true;
}

/// <summary>
/// Parsed filter expression supporting plain substring (zero-alloc ASCII fast path),
/// `re:` regex, `*`/`?` globs, and `ext:` / `-ext:` lists (`,` / `;`, `ext:=pdf`).
/// Bare `ext:` / `-ext:` is treated as literal text; dotfiles are extensionless.
/// </summary>
public sealed class CompiledFilter
{
    private enum Mode : byte { None, SubstringAscii, SubstringUnicode, Glob, Regex, ExtInclude, ExtExclude }

    private Mode _mode;
    private string _pattern = "";
    private Regex? _regex;
    private ushort[] _extIds = [];

    public bool IsEmpty => _mode == Mode.None;

    public void Compile(string? rawQuery, ExtensionTable extensions)
    {
        _regex = null;
        _extIds = [];
        _pattern = "";
        _mode = Mode.None;

        if (string.IsNullOrWhiteSpace(rawQuery))
            return;

        string q = rawQuery.Trim();

        if (q.StartsWith("re:", StringComparison.OrdinalIgnoreCase) && q.Length > 3)
        {
            try
            {
                _regex = new Regex(q[3..], RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(150));
                _mode = Mode.Regex;
                return;
            }
            catch (ArgumentException)
            {
                // Invalid regex degrades gracefully to literal substring match
            }
        }

        if ((q.StartsWith("ext:", StringComparison.OrdinalIgnoreCase) && q.Length > 4)
            || (q.StartsWith("-ext:", StringComparison.OrdinalIgnoreCase) && q.Length > 5))
        {
            bool exclude = q[0] == '-';
            string body = q[(exclude ? 5 : 4)..];
            string[] parts = body.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length > 0)
            {
                var ids = new List<ushort>(parts.Length);
                foreach (var p in parts)
                {
                    string clean = p.TrimStart('=', '.');
                    if (clean.Length == 0) continue;
                    ushort id = extensions.TryFind(clean.AsSpan());
                    if (id != ExtensionTable.NoneId)
                        ids.Add(id);
                }
                _extIds = ids.ToArray();
                _mode = exclude ? Mode.ExtExclude : Mode.ExtInclude;
                return;
            }
        }

        if (q.Contains('*') || q.Contains('?'))
        {
            _pattern = q;
            _mode = Mode.Glob;
            return;
        }

        _pattern = q.Normalize(NormalizationForm.FormC);
        bool allAscii = true;
        for (int i = 0; i < _pattern.Length; i++)
        {
            if (_pattern[i] >= 0x80) { allAscii = false; break; }
        }
        _mode = allAscii ? Mode.SubstringAscii : Mode.SubstringUnicode;
    }

    public bool Matches(in Entry entry, ReadOnlySpan<char> name, bool showHidden, bool showSystem, bool showDotFiles)
    {
        if (entry.IsSystem && !showSystem) return false;
        if (entry.IsHidden && !showHidden) return false;
        if (entry.IsDotFile && !showDotFiles) return false;

        return _mode switch
        {
            Mode.None => true,
            Mode.SubstringAscii => ContainsAsciiIgnoreCase(name, _pattern.AsSpan()),
            Mode.SubstringUnicode => ContainsUnicodeFolded(name, _pattern.AsSpan()),
            Mode.Glob => GlobMatches(name, _pattern.AsSpan()),
            Mode.Regex => _regex!.IsMatch(name),
            Mode.ExtInclude => !entry.IsDirectory && entry.ExtensionId != ExtensionTable.NoneId && ContainsExt(entry.ExtensionId),
            Mode.ExtExclude => entry.IsDirectory || entry.ExtensionId == ExtensionTable.NoneId || !ContainsExt(entry.ExtensionId),
            _ => true
        };
    }

    private bool ContainsExt(ushort id)
    {
        for (int i = 0; i < _extIds.Length; i++)
            if (_extIds[i] == id) return true;
        return false;
    }

    private static bool ContainsAsciiIgnoreCase(ReadOnlySpan<char> haystack, ReadOnlySpan<char> needle)
    {
        if (needle.IsEmpty) return true;
        if (needle.Length > haystack.Length) return false;
        int limit = haystack.Length - needle.Length;
        for (int i = 0; i <= limit; i++)
        {
            int j = 0;
            while (j < needle.Length && FoldAscii(haystack[i + j]) == FoldAscii(needle[j])) j++;
            if (j == needle.Length) return true;
        }
        return false;
    }

    private static char FoldAscii(char c) => c is >= 'A' and <= 'Z' ? (char)(c + 32) : c;

    private static bool ContainsUnicodeFolded(ReadOnlySpan<char> haystack, ReadOnlySpan<char> needle)
    {
        if (needle.IsEmpty) return true;
        if (needle.Length > haystack.Length) return false;
        int limit = haystack.Length - needle.Length;
        for (int i = 0; i <= limit; i++)
        {
            int j = 0;
            while (j < needle.Length && FoldUnicode(haystack[i + j]) == FoldUnicode(needle[j])) j++;
            if (j == needle.Length) return true;
        }
        return false;
    }

    private static char FoldUnicode(char c) => c == 'İ' ? 'i' : char.ToLowerInvariant(c);

    private static bool GlobMatches(ReadOnlySpan<char> text, ReadOnlySpan<char> pattern)
    {
        int ti = 0, pi = 0, starIdx = -1, matchIdx = 0;
        while (ti < text.Length)
        {
            if (pi < pattern.Length && (pattern[pi] == '?' || FoldUnicode(pattern[pi]) == FoldUnicode(text[ti])))
            {
                ti++; pi++;
            }
            else if (pi < pattern.Length && pattern[pi] == '*')
            {
                starIdx = pi++;
                matchIdx = ti;
            }
            else if (starIdx >= 0)
            {
                pi = starIdx + 1;
                ti = ++matchIdx;
            }
            else
            {
                return false;
            }
        }
        while (pi < pattern.Length && pattern[pi] == '*') pi++;
        return pi == pattern.Length;
    }
}

public readonly record struct GroupHeader(string Label, int StartVisibleIndex, int Count);

/// <summary>
/// High-speed folder snapshot separating raw `Entries` + `NameArena` + `NameKeys` from
/// `SortedIndices` and `VisibleIndices` so typing in the filter box never re-sorts.
/// </summary>
public sealed class FolderCatalog
{
    private Entry[] _entries;
    private int _count;
    private int[] _sorted;
    private int _sortedCount;
    private int[] _visible;
    private int _visibleCount;

    private readonly EntryIndexComparer _comparer;
    private readonly Comparison<int> _compareDelegate;

    public NameArena Arena { get; } = new();
    public ExtensionTable Extensions { get; } = new();
    public NameKeys Keys { get; } = new();
    public CompiledFilter Filter { get; } = new();

    public FolderCatalog(int initialCapacity = 256)
    {
        int cap = Math.Max(64, initialCapacity);
        _entries = new Entry[cap];
        _sorted = new int[cap];
        _visible = new int[cap];
        _comparer = new EntryIndexComparer(this);
        _compareDelegate = _comparer.Compare;
    }

    public int TotalCount => _sortedCount;
    public int TombstoneCount => _count - _sortedCount;
    public int VisibleCount => _visibleCount;
    public ReadOnlySpan<int> SortedIndices => _sorted.AsSpan(0, _sortedCount);
    public ReadOnlySpan<int> VisibleIndices => _visible.AsSpan(0, _visibleCount);

    public ref readonly Entry GetEntry(int rawIndex) => ref _entries[rawIndex];
    public ref readonly Entry GetVisibleEntry(int visiblePosition) => ref _entries[_visible[visiblePosition]];
    public ReadOnlySpan<char> GetNameSpan(in Entry entry) => Arena.GetSpan(entry.NameOffset, entry.NameLength);
    public string GetNameString(in Entry entry) => Arena.GetString(entry.NameOffset, entry.NameLength);

    /// <summary>
    /// Case-insensitive wrap-around prefix search across visible items for incremental type-to-select.
    /// Zero allocations.
    /// </summary>
    public int FindPrefixMatch(ReadOnlySpan<char> prefix, int startVisibleIndex = 0)
    {
        if (prefix.IsEmpty || _visibleCount == 0)
            return -1;

        int start = ((startVisibleIndex % _visibleCount) + _visibleCount) % _visibleCount;
        for (int offset = 0; offset < _visibleCount; offset++)
        {
            int idx = (start + offset) % _visibleCount;
            var name = GetNameSpan(in GetVisibleEntry(idx));
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return idx;
        }
        return -1;
    }

    public void Clear()
    {
        _count = 0;
        _sortedCount = 0;
        _visibleCount = 0;
        Arena.Clear();
        Extensions.Clear();
        Keys.Clear();
    }

    public int Add(
        ReadOnlySpan<char> name,
        EntryFlags flags,
        long size,
        long modifiedUtcTicks,
        long createdUtcTicks,
        SyncState sync = SyncState.None,
        uint tagMask = 0,
        PendingItemMarker pendingMarker = PendingItemMarker.None)
    {
        if (_count >= _entries.Length)
        {
            int next = _entries.Length * 2;
            Array.Resize(ref _entries, next);
            Array.Resize(ref _sorted, next);
            Array.Resize(ref _visible, next);
        }

        bool isDir = (flags & EntryFlags.Directory) != 0;
        if (!name.IsEmpty && name[0] == '.')
            flags |= EntryFlags.DotFile;

        var (offset, length) = Arena.Append(name);
        var (stemLen, extId) = Extensions.InternFromName(name, isDir);
        Keys.Append(name);

        int idx = _count++;
        _entries[idx] = new Entry(offset, length, stemLen, extId, flags, size, modifiedUtcTicks, createdUtcTicks, sync, tagMask, pendingMarker);
        _sorted[_sortedCount++] = idx;
        return idx;
    }

    private int FindSortedPosition(ReadOnlySpan<char> name)
    {
        for (int i = 0; i < _sortedCount; i++)
        {
            ref readonly var e = ref _entries[_sorted[i]];
            if (Arena.GetSpan(e.NameOffset, e.NameLength).Equals(name, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    /// <summary>
    /// Removes a live entry by name from `_sorted` without invalidating arena/key offsets.
    /// Returns true if found and removed.
    /// </summary>
    public bool RemoveEntry(ReadOnlySpan<char> name)
    {
        int pos = FindSortedPosition(name);
        if (pos < 0) return false;
        int tail = _sortedCount - pos - 1;
        if (tail > 0)
            Array.Copy(_sorted, pos + 1, _sorted, pos, tail);
        _sortedCount--;
        return true;
    }

    /// <summary>
    /// Incrementally inserts or updates an entry and places it into `_sorted` via binary search
    /// without re-enumerating or re-sorting the entire catalog.
    /// </summary>
    public int UpsertEntry(
        ReadOnlySpan<char> name,
        EntryFlags flags,
        long size,
        long modifiedUtcTicks,
        long createdUtcTicks,
        SortSpec spec,
        SyncState sync = SyncState.None,
        uint tagMask = 0,
        PendingItemMarker pendingMarker = PendingItemMarker.None)
    {
        bool isDir = (flags & EntryFlags.Directory) != 0;
        if (!name.IsEmpty && name[0] == '.')
            flags |= EntryFlags.DotFile;

        int existingPos = FindSortedPosition(name);
        int rawIdx;
        if (existingPos >= 0)
        {
            rawIdx = _sorted[existingPos];
            int tail = _sortedCount - existingPos - 1;
            if (tail > 0)
                Array.Copy(_sorted, existingPos + 1, _sorted, existingPos, tail);
            _sortedCount--;

            var prev = _entries[rawIdx];
            int stemLen = prev.StemLength;
            ushort extId = prev.ExtensionId;
            if (prev.IsDirectory != isDir)
                (stemLen, extId) = Extensions.InternFromName(name, isDir);

            _entries[rawIdx] = new Entry(
                prev.NameOffset, prev.NameLength, stemLen, extId,
                flags, size, modifiedUtcTicks, createdUtcTicks,
                sync, tagMask, pendingMarker);
        }
        else
        {
            rawIdx = Add(name, flags, size, modifiedUtcTicks, createdUtcTicks, sync, tagMask, pendingMarker);
            _sortedCount--; // Remove appended tail slot before binary-search insertion
        }

        _comparer.SetSpec(spec);
        int lo = 0, hi = _sortedCount;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (_comparer.Compare(_sorted[mid], rawIdx) < 0)
                lo = mid + 1;
            else
                hi = mid;
        }

        if (lo < _sortedCount)
            Array.Copy(_sorted, lo, _sorted, lo + 1, _sortedCount - lo);
        _sorted[lo] = rawIdx;
        _sortedCount++;
        return rawIdx;
    }

    public void ApplyFolderSizes(IReadOnlyDictionary<string, long> folderSizes)
    {
        for (int i = 0; i < _sortedCount; i++)
        {
            int raw = _sorted[i];
            if (!_entries[raw].IsDirectory) continue;
            string name = Arena.GetString(_entries[raw].NameOffset, _entries[raw].NameLength);
            if (folderSizes.TryGetValue(name, out long sz))
            {
                var cur = _entries[raw];
                _entries[raw] = new Entry(
                    cur.NameOffset, cur.NameLength, cur.StemLength, cur.ExtensionId,
                    cur.Flags, sz, cur.ModifiedUtcTicks, cur.CreatedUtcTicks,
                    cur.Sync, cur.TagMask, cur.PendingMarker);
            }
        }
    }

    public void Sort(SortSpec spec)
    {
        if (_sortedCount == _count)
        {
            for (int i = 0; i < _count; i++) _sorted[i] = i;
        }
        if (_sortedCount <= 1) return;

        _comparer.SetSpec(spec);
        _sorted.AsSpan(0, _sortedCount).Sort(_compareDelegate);
    }

    /// <summary>
    /// Recomputes `VisibleIndices` from `SortedIndices` without re-sorting. Zero allocations in steady state.
    /// </summary>
    public void ApplyFilter(FilterOptions options, bool recompile = true)
    {
        if (recompile)
            Filter.Compile(options.Query, Extensions);

        int vis = 0;
        for (int i = 0; i < _sortedCount; i++)
        {
            int raw = _sorted[i];
            ref readonly var entry = ref _entries[raw];
            var name = Arena.GetSpan(entry.NameOffset, entry.NameLength);
            if (Filter.Matches(in entry, name, options.ShowHidden, options.ShowSystem, options.ShowDotFiles))
                _visible[vis++] = raw;
        }
        _visibleCount = vis;
    }

    /// <summary>
    /// Computes group headers over the currently visible items for any of the 12 GroupBy modes.
    /// </summary>
    public List<GroupHeader> ComputeGroups(GroupByMode mode, DateTimeOffset? nowOverride = null)
    {
        var headers = new List<GroupHeader>();
        if (mode == GroupByMode.None || _visibleCount == 0)
            return headers;

        var now = nowOverride ?? DateTimeOffset.UtcNow;
        string? currentLabel = null;
        int start = 0;

        if (mode == GroupByMode.None)
            return headers;

        if (_visibleCount > 1)
        {
            // Stably bucket visible indices by group label so each group is one contiguous range
            var buckets = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            var order = new List<string>();
            for (int i = 0; i < _visibleCount; i++)
            {
                int entryIdx = _visible[i];
                string label = GetGroupLabel(in _entries[entryIdx], mode, now);
                if (!buckets.TryGetValue(label, out var list))
                {
                    list = [];
                    buckets[label] = list;
                    order.Add(label);
                }
                list.Add(entryIdx);
            }

            int pos = 0;
            foreach (var label in order)
            {
                var list = buckets[label];
                int groupStart = pos;
                for (int j = 0; j < list.Count; j++)
                    _visible[pos++] = list[j];
                headers.Add(new GroupHeader(label, groupStart, list.Count));
            }
            return headers;
        }

        for (int i = 0; i < _visibleCount; i++)
        {
            ref readonly var e = ref _entries[_visible[i]];
            string label = GetGroupLabel(in e, mode, now);
            if (currentLabel is null)
            {
                currentLabel = label;
                start = i;
            }
            else if (!string.Equals(currentLabel, label, StringComparison.Ordinal))
            {
                headers.Add(new GroupHeader(currentLabel, start, i - start));
                currentLabel = label;
                start = i;
            }
        }
        if (currentLabel is not null)
            headers.Add(new GroupHeader(currentLabel, start, _visibleCount - start));

        return headers;
    }

    public string GetGroupLabel(in Entry e, GroupByMode mode, DateTimeOffset now)
    {
        return mode switch
        {
            GroupByMode.Name => GetNameBucket(Arena.GetSpan(e.NameOffset, e.NameLength)),
            GroupByMode.Type => e.IsDirectory ? "Folders" : (e.ExtensionId == 0 ? "Files" : Extensions.GetExtension(e.ExtensionId).ToUpperInvariant()),
            GroupByMode.Size => GetSizeBucket(e.IsDirectory, e.Size),
            GroupByMode.Modified => GetDateBucket(e.ModifiedUtcTicks, now),
            GroupByMode.Created => GetDateBucket(e.CreatedUtcTicks, now),
            GroupByMode.Year => e.ModifiedUtcTicks > 0 ? new DateTime(e.ModifiedUtcTicks, DateTimeKind.Utc).Year.ToString() : "Unknown",
            GroupByMode.Month => e.ModifiedUtcTicks > 0 ? new DateTime(e.ModifiedUtcTicks, DateTimeKind.Utc).ToString("yyyy-MM") : "Unknown",
            GroupByMode.Day => e.ModifiedUtcTicks > 0 ? new DateTime(e.ModifiedUtcTicks, DateTimeKind.Utc).ToString("yyyy-MM-dd") : "Unknown",
            GroupByMode.Tag => e.TagMask == 0 ? "Untagged" : $"Tag #{System.Numerics.BitOperations.TrailingZeroCount(e.TagMask) + 1}",
            GroupByMode.Folder => e.IsDirectory ? "Folders" : "Files",
            GroupByMode.Property => e.IsCloudPlaceholder ? "Cloud-only" : (e.IsHidden ? "Hidden" : "Local"),
            _ => "All"
        };
    }

    private static string GetNameBucket(ReadOnlySpan<char> name)
    {
        if (name.IsEmpty) return "#";
        char c = char.ToUpperInvariant(name[0]);
        if (c is >= 'A' and <= 'Z') return c.ToString();
        if (c is >= '0' and <= '9') return "0-9";
        return "#";
    }

    private static string GetSizeBucket(bool isDir, long size)
    {
        if (isDir) return "Folders";
        if (size == 0) return "Empty (0 B)";
        if (size < 16 * 1024) return "Tiny (< 16 KB)";
        if (size < 1024 * 1024) return "Small (< 1 MB)";
        if (size < 128 * 1024 * 1024) return "Medium (< 128 MB)";
        if (size < 1024L * 1024 * 1024) return "Large (< 1 GB)";
        return "Huge (1 GB+)";
    }

    private static string GetDateBucket(long utcTicks, DateTimeOffset now)
    {
        if (utcTicks <= 0) return "No date";
        var dt = new DateTimeOffset(utcTicks, TimeSpan.Zero);
        var age = now.Date - dt.Date;
        if (age.TotalDays <= 0) return "Today";
        if (age.TotalDays <= 1) return "Yesterday";
        if (age.TotalDays <= 7) return "Earlier this week";
        if (age.TotalDays <= 30) return "Earlier this month";
        if (dt.Year == now.Year) return "Earlier this year";
        return "A long time ago";
    }

    private sealed class EntryIndexComparer(FolderCatalog catalog) : IComparer<int>
    {
        private SortSpec _spec = new();

        public void SetSpec(SortSpec spec) => _spec = spec;

        public int Compare(int a, int b)
        {
            ref readonly var ea = ref catalog._entries[a];
            ref readonly var eb = ref catalog._entries[b];

            bool effectiveMixed = _spec.FolderOrder == FolderOrder.Mixed
                || (_spec.MixFoldersWhenSortingBySize && _spec.Primary.Key is SortKey.Size or SortKey.Allocated or SortKey.Percent);
            if (!effectiveMixed && ea.IsDirectory != eb.IsDirectory)
            {
                bool aFirst = _spec.FolderOrder == FolderOrder.FoldersFirst ? ea.IsDirectory : !ea.IsDirectory;
                return aFirst ? -1 : 1;
            }

            int cmp = CompareByColumn(a, b, in ea, in eb, _spec.Primary);
            if (cmp != 0) return cmp;

            var sec = _spec.Secondary;
            for (int i = 0; i < sec.Length; i++)
            {
                cmp = CompareByColumn(a, b, in ea, in eb, sec[i]);
                if (cmp != 0) return cmp;
            }

            // Deterministic final tie-breaker by natural name
            return catalog.Keys.Compare(a, b);
        }

        private int CompareByColumn(int a, int b, in Entry ea, in Entry eb, SortColumn col)
        {
            int cmp = col.Key switch
            {
                SortKey.Name => catalog.Keys.Compare(a, b),
                SortKey.Modified => ea.ModifiedUtcTicks.CompareTo(eb.ModifiedUtcTicks),
                SortKey.Created => ea.CreatedUtcTicks.CompareTo(eb.CreatedUtcTicks),
                SortKey.Size => ea.Size.CompareTo(eb.Size),
                SortKey.Allocated => SharpExplorer.Core.Utilities.FolderSizeNode.ComputeAllocatedBytes(ea.Size).CompareTo(SharpExplorer.Core.Utilities.FolderSizeNode.ComputeAllocatedBytes(eb.Size)),
                SortKey.Percent => ea.Size.CompareTo(eb.Size),
                SortKey.Type => string.CompareOrdinal(catalog.Extensions.GetExtension(ea.ExtensionId), catalog.Extensions.GetExtension(eb.ExtensionId)),
                SortKey.Tag => ea.TagMask.CompareTo(eb.TagMask),
                SortKey.Sync => ea.Sync.CompareTo(eb.Sync),
                SortKey.Path => CompareParentPath(
                    catalog.Arena.GetSpan(ea.NameOffset, ea.NameLength),
                    catalog.Arena.GetSpan(eb.NameOffset, eb.NameLength)),
                _ => 0
            };
            return col.Descending ? -cmp : cmp;
        }

        private static ReadOnlySpan<char> GetParentPathSpan(ReadOnlySpan<char> path)
        {
            int idx = path.LastIndexOfAny('\\', '/');
            return idx <= 0 ? ReadOnlySpan<char>.Empty : path[..idx];
        }

        private static ReadOnlySpan<char> GetFileNameSpan(ReadOnlySpan<char> path)
        {
            int idx = path.LastIndexOfAny('\\', '/');
            return idx < 0 ? path : path[(idx + 1)..];
        }

        private static int CompareParentPath(ReadOnlySpan<char> nameA, ReadOnlySpan<char> nameB)
        {
            var pa = GetParentPathSpan(nameA);
            var pb = GetParentPathSpan(nameB);
            int minLen = Math.Min(pa.Length, pb.Length);
            for (int i = 0; i < minLen; i++)
            {
                char ca = pa[i] == '/' ? '\\' : char.ToLowerInvariant(pa[i]);
                char cb = pb[i] == '/' ? '\\' : char.ToLowerInvariant(pb[i]);
                if (ca != cb) return ca < cb ? -1 : 1;
            }
            int dirCmp = pa.Length.CompareTo(pb.Length);
            if (dirCmp != 0) return dirCmp;

            return GetFileNameSpan(nameA).CompareTo(GetFileNameSpan(nameB), StringComparison.OrdinalIgnoreCase);
        }
    }
}
