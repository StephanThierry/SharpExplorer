using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SharpExplorer.App.Services;
using SharpExplorer.Core.Cache;
using SharpExplorer.Core.Listing;
using SharpExplorer.Core.Model;
using SharpExplorer.Core.Navigation;
using SharpExplorer.Core.Operations;
using SharpExplorer.Core.Rename;
using SharpExplorer.Core.Settings;
using SharpExplorer.Core.Utilities;
using SharpExplorer.Platform.Windows;
using SortKey = SharpExplorer.Core.Listing.SortKey;

namespace SharpExplorer.App.Controls;

public enum ThumbnailSize : byte
{
    Small = 0,
    Medium = 1,
    Large = 2,
}

public readonly record struct OverlayRow(string Name, bool IsDirectory, string Subtitle, PendingItemMarker Marker);

public readonly record struct FolderSizeOverlay(long LogicalBytes, long AllocatedBytes, bool IsScanning, bool AccessDenied);

public readonly record struct FileDropRequest(
    IReadOnlyList<string> SourcePaths,
    string? SubfolderName,
    DragDropAllowedEffects ResolvedAction,
    DragDropAllowedEffects AllowedEffects,
    bool IsRightDrag,
    bool IsCopyOnly,
    Point DropPoint);

internal static class InternalDragSession
{
    public static bool IsActive { get; private set; }
    public static bool IsRightButton { get; private set; }
    public static bool IsCopyOnly { get; private set; }
    public static bool WasDroppedInternally { get; private set; }
    public static string? OriginDirectory { get; private set; }
    public static IReadOnlyList<string> Sources { get; private set; } = [];

    public static void Begin(IReadOnlyList<string> sources, string originDir, bool isRightButton, bool isCopyOnly = false)
    {
        Sources = sources;
        OriginDirectory = originDir;
        IsRightButton = isRightButton;
        IsCopyOnly = isCopyOnly;
        WasDroppedInternally = false;
        IsActive = true;
    }

    public static void MarkDroppedInternally() => WasDroppedInternally = true;

    public static void End()
    {
        IsActive = false;
        IsRightButton = false;
        IsCopyOnly = false;
        WasDroppedInternally = false;
        OriginDirectory = null;
        Sources = [];
    }
}

/// <summary>
/// Custom virtualized GPU-drawn file list control using Avalonia's Skia `DrawingContext`.
/// Renders only visible rows with zero per-frame retained visual-tree elements.
/// </summary>
public enum CompareRowStatus : byte
{
    None = 0,
    OnlyHere = 1,
    Newer = 2,
    Different = 3,
    Identical = 4,
}

public sealed class FileCanvas : Control
{
    public const double HeaderHeight = 30.0;

    private FolderCatalog _catalog = new();
    private SortSpec _sortSpec = new();
    private IReadOnlyList<OverlayRow> _queuedArrivals = [];
    private Dictionary<string, PendingItemMarker> _nameMarkers = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string>? _clipboardPaths;
    private bool _clipboardIsCut;
    private IReadOnlyDictionary<string, GitFileStatus>? _gitStatuses;
    private IReadOnlyDictionary<string, CompareRowStatus>? _compareStatuses;
    private readonly List<(Rect Rect, GitFileStatus Status, bool IsDirectory)> _gitBadgeHitRects = [];
    private string? _activeGitToolTip;
    private bool _showFolderSizeColumns;
    private bool _showTypeColumn = true;
    private bool _showSizeColumn = true;
    private bool _showModifiedColumn = true;
    private bool _showExtensionColumn;
    private bool _showCreatedColumn;
    private bool _showDurationColumn;
    private bool _showResolutionColumn;
    private bool _showCodecColumn;
    private bool _showBitrateColumn;
    private bool _showExifDateTakenColumn;
    private bool _showExifCameraColumn;
    private IReadOnlyDictionary<string, ExtraColumnMetadata>? _extraColMeta;
    private IReadOnlyDictionary<string, FolderSizeOverlay>? _folderSizes;
    private long _parentTotalBytes;
    private bool _isLoading;
    private string? _errorMessage;

    public string CurrentDirectory { get; set; } = "";
    public PlainDragMode PlainDragMode { get; set; } = PlainDragMode.OsDefault;
    public bool SpringLoadedFoldersEnabled { get; set; } = true;
    public ThumbnailService? Thumbnails { get; set; }

    private int _selectedIndex = -1;
    private int _selectionAnchor = -1;
    private readonly HashSet<int> _selectedIndices = [];
    private int _hoverIndex = -1;
    private double _scrollOffset;
    private double _rowHeight = 28.0;
    private bool _isDark = true;
    private Color? _accentOverride;
    private Color? _selectionBgOverride;
    private ViewMode _viewMode = ViewMode.Details;
    private ThumbnailSize _gridThumbnailSize = ThumbnailSize.Large;
    private double _largeThumbnailScale = 1.0;
    private GroupByMode _groupBy = GroupByMode.None;
    private List<GroupHeader> _groups = [];
    private readonly HashSet<string> _collapsedGroupLabels = new(StringComparer.OrdinalIgnoreCase);
    private readonly GroupedLayoutMap _groupMap = new();
    private int _hoverGroupIndex = -1;
    private double _lastGroupWidth = -1;
    private int _lastGroupCols = -1;

    private double _colTypeWidth = 110;
    private double _colSizeWidth = 100;
    private double _colAllocWidth = 94;
    private double _colPercentWidth = 104;
    private double _colModifiedWidth = 152;
    private int _hoverDivider;
    private int _resizeDivider;
    private double _resizeStartX;
    private double _resizeStartTypeW;
    private double _resizeStartSizeW;
    private double _resizeStartAllocW;
    private double _resizeStartPctW;
    private double _resizeStartModW;
    private bool _pendingRightClick;
    private int _pendingRightClickIndex = -1;
    private bool _dragCandidate;
    private bool _rightDragCandidate;
    private Point _dragStartPoint;
    private int _dragCandidateIndex = -1;
    private bool _dragInProgress;
    private bool _leftDragStartedThisPress;
    private bool _marqueeCandidate;
    private bool _marqueeActive;
    private Point _marqueeStart;
    private Point _marqueeCurrent;
    private HashSet<int>? _marqueeBaseSelection;
    private const double DetailsLeftGutterWidth = 14.0;
    private readonly SlowRenameController _slowRename = new();
    private DispatcherTimer? _slowRenameTimer;
    private int _slowRenameTimerGen;
    private bool _dragOverActive;
    private bool _dragOverWasRightButton;
    private DragDropAllowedEffects _dragOverAction = DragDropAllowedEffects.None;
    private string? _dragOverBadgeText;
    private IReadOnlyList<string>? _externalDragSources;
    private int _dropTargetIndex = -1;
    private readonly SpringLoadController _springLoad = new();
    private DispatcherTimer? _springLoadTimer;
    private int _springTargetIndex = -1;
    private double _springProgress;
    private readonly Cursor _resizeCursor = new(StandardCursorType.SizeWestEast);

    private readonly Typeface _typeface = new("Segoe UI");
    private readonly Typeface _typefaceBold = new("Segoe UI", FontStyle.Normal, FontWeight.SemiBold);
    private readonly Typeface _mono = new("Consolas");

    private const long TypeAheadTimeoutMs = 900;
    private string _typeAheadBuffer = "";
    private long _typeAheadLastTickMs;

    public event Action<int>? SelectionChanged;
    public event Action<int>? ItemActivated;
    public event Action<int>? SlowRenameRequested;
    public event Action<int, Point>? ContextMenuRequested;
    public event Action<int, Point>? HoverChanged;
    public event Action<string>? TypeAheadChanged;
    public event Action<SortKey, bool>? ColumnHeaderClicked;
    public event Action<Point>? ColumnHeaderContextMenuRequested;

    public Point LastHoverPoint { get; private set; }
    public bool VideoFourFrameGallery { get; set; }
    public int LastFirstVisibleIndex { get; private set; }
    public int LastLastVisibleIndex { get; private set; }
    public bool IsTypeAheadActive =>
        _typeAheadBuffer.Length > 0 && Environment.TickCount64 - _typeAheadLastTickMs <= TypeAheadTimeoutMs;

    public void ResetTypeAhead()
    {
        _typeAheadBuffer = "";
        _typeAheadLastTickMs = 0;
    }

    public void CancelSlowRename()
    {
        _slowRename.Cancel();
        _slowRenameTimer?.Stop();
    }

    private void StartSlowRenameTimer(int generation)
    {
        if (_slowRenameTimer is null)
        {
            _slowRenameTimer = new DispatcherTimer();
            _slowRenameTimer.Tick += (_, _) =>
            {
                _slowRenameTimer.Stop();
                if (_slowRename.TryConsumeTimer(_slowRenameTimerGen, _selectedIndex, _selectedIndices.Count, IsFocused, _dragInProgress, out int idx))
                    SlowRenameRequested?.Invoke(idx);
            };
        }
        _slowRenameTimer.Stop();
        _slowRenameTimerGen = generation;
        int delayMs = OperatingSystem.IsWindows() ? Win32DragDropHelper.GetSlowRenameDelayMs() : SlowRenameController.DefaultMaxDelayMs;
        _slowRenameTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _slowRenameTimer.Start();
    }

    private bool IsInSlowRenameHitArea(Point pt)
    {
        if (IsGridMode || IsListMode) return true;
        var col = GetDetailsColumnLayout(Bounds.Width);
        double nameRight = col.Compact ? col.XSize : col.XType;
        return pt.X >= 8 && pt.X <= nameRight;
    }
    public event Action? NavigateUpRequested;
    public event Action<ThumbnailSize>? ThumbnailSizeChanged;
    public event Action<double>? LargeThumbnailScaleChanged;
    public event Action<double, double, double>? ScrollStateChanged; // offset, viewport, extent
    public event Action<FileDropRequest>? FilesDropped;
    public event Action? ExternalMoveCompleted;
    public event Action<string>? SpringLoadRequested;

    public FileCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    public int SelectedIndex => _selectedIndex;
    public double RowHeight
    {
        get => _rowHeight;
        set { _rowHeight = Math.Clamp(value, 22, 48); InvalidateVisual(); }
    }

    public bool IsDarkTheme
    {
        get => _isDark;
        set { _isDark = value; InvalidateVisual(); }
    }

    public Color? AccentOverride
    {
        get => _accentOverride;
        set { _accentOverride = value; InvalidateVisual(); }
    }

    public Color? SelectionBgOverride
    {
        get => _selectionBgOverride;
        set { _selectionBgOverride = value; InvalidateVisual(); }
    }

    public ViewMode ViewMode
    {
        get => _viewMode;
        set
        {
            _viewMode = value;
            ScrollOffset = _scrollOffset;
            InvalidateVisual();
        }
    }

    public ThumbnailSize GridThumbnailSize
    {
        get => _gridThumbnailSize;
        set
        {
            if (_gridThumbnailSize == value) return;
            _gridThumbnailSize = value;
            ScrollOffset = _scrollOffset;
            ThumbnailSizeChanged?.Invoke(_gridThumbnailSize);
            InvalidateVisual();
        }
    }

    public double LargeThumbnailScale
    {
        get => _largeThumbnailScale;
        set
        {
            double clamped = Math.Clamp(value, 1.0, 3.5);
            if (Math.Abs(_largeThumbnailScale - clamped) < 0.005) return;
            _largeThumbnailScale = clamped;
            ScrollOffset = _scrollOffset;
            LargeThumbnailScaleChanged?.Invoke(_largeThumbnailScale);
            InvalidateVisual();
        }
    }

    private bool IsGridMode => _viewMode is ViewMode.GridTiles or ViewMode.GridCards or ViewMode.GridPhotos;
    private bool IsListMode => _viewMode == ViewMode.GridList;

    private (double ColW, double RowH, int Cols, double Pad, double ColGap) GetListMetrics(double availWidth)
    {
        double pad = 10;
        double colGap = 8;
        double minColW = 228;
        double rowH = Math.Max(26, _rowHeight);
        int cols = Math.Max(1, (int)((availWidth - pad * 2 + colGap) / (minColW + colGap)));
        double colW = (availWidth - pad * 2 - Math.Max(0, cols - 1) * colGap) / cols;
        return (Math.Max(120, colW), rowH, cols, pad, colGap);
    }

    private (double TileW, double TileH, double ThumbAreaH, double IconSize, int Cols, double Pad, double Gap) GetGridMetrics(double availWidth)
    {
        bool isLarge = _gridThumbnailSize == ThumbnailSize.Large;
        double pad = isLarge ? 12.0 : 16.0;
        double gap = isLarge ? 10.0 : 12.0;
        var (tileW, tileH, thumbAreaH, iconSize) = _gridThumbnailSize switch
        {
            ThumbnailSize.Small => (112.0, 108.0, 56.0, 46.0),
            ThumbnailSize.Medium => (152.0, 162.0, 84.0, 70.0),
            _ => (
                Math.Min(216.0 * _largeThumbnailScale, Math.Max(216.0, availWidth - pad * 2)),
                Math.Round(154.0 * _largeThumbnailScale) + 44.0 + 8.0,
                Math.Round(154.0 * _largeThumbnailScale),
                Math.Min(Math.Round(154.0 * _largeThumbnailScale) - 18.0, 96.0 * Math.Min(_largeThumbnailScale, 2.0))),
        };
        if (_viewMode == ViewMode.GridPhotos)
        {
            tileW *= 1.15;
            tileH *= 1.10;
            thumbAreaH *= 1.12;
            iconSize = Math.Min(thumbAreaH - 12, iconSize * 1.12);
        }
        int cols = Math.Max(1, (int)((availWidth - pad * 2 + gap) / (tileW + gap)));
        return (tileW, tileH, thumbAreaH, iconSize, cols, pad, gap);
    }

    public bool IsGrouped => _groupBy != GroupByMode.None && _groups.Count > 0;

    public GroupByMode GroupBy
    {
        get => _groupBy;
        set
        {
            if (_groupBy == value) return;
            _groupBy = value;
            _collapsedGroupLabels.Clear();
            RebuildGroupsAndLayout();
            ScrollOffset = 0;
            InvalidateVisual();
        }
    }

    public bool AreAllGroupsCollapsed
    {
        get
        {
            if (_groups.Count == 0) return false;
            for (int i = 0; i < _groups.Count; i++)
            {
                if (!_collapsedGroupLabels.Contains(_groups[i].Label))
                    return false;
            }
            return true;
        }
    }

    public void ToggleGroupCollapsed(int groupIndex)
    {
        if (groupIndex < 0 || groupIndex >= _groups.Count) return;
        string label = _groups[groupIndex].Label;
        if (!_collapsedGroupLabels.Remove(label))
            _collapsedGroupLabels.Add(label);
        RebuildGroupMapOnly();
        ScrollOffset = _scrollOffset;
        InvalidateVisual();
    }

    public void ToggleAllGroupsCollapsed()
    {
        if (_groups.Count == 0) return;
        if (AreAllGroupsCollapsed)
        {
            _collapsedGroupLabels.Clear();
        }
        else
        {
            for (int i = 0; i < _groups.Count; i++)
                _collapsedGroupLabels.Add(_groups[i].Label);
        }
        RebuildGroupMapOnly();
        ScrollOffset = _scrollOffset;
        InvalidateVisual();
    }

    public void SelectGroup(int groupIndex)
    {
        if (groupIndex < 0 || groupIndex >= _groups.Count) return;
        var grp = _groups[groupIndex];
        if (grp.Count <= 0) return;
        _selectedIndices.Clear();
        for (int i = 0; i < grp.Count; i++)
        {
            int idx = grp.StartVisibleIndex + i;
            if (idx >= 0 && idx < _catalog.VisibleCount)
                _selectedIndices.Add(idx);
        }
        _selectedIndex = grp.StartVisibleIndex;
        _selectionAnchor = grp.StartVisibleIndex;
        SelectionChanged?.Invoke(_selectedIndex);
        InvalidateVisual();
    }

    private void RebuildGroupsAndLayout()
    {
        _groups = _groupBy == GroupByMode.None ? [] : _catalog.ComputeGroups(_groupBy);
        RebuildGroupMapOnly();
    }

    private void RebuildGroupMapOnly()
    {
        if (!IsGrouped)
        {
            _groupMap.Clear();
            return;
        }
        double w = Math.Max(1, Bounds.Width);
        if (IsGridMode)
        {
            var m = GetGridMetrics(w);
            _lastGroupWidth = w;
            _lastGroupCols = m.Cols;
            _groupMap.RebuildGrid(_groups, _collapsedGroupLabels, m.Cols, m.Pad, m.TileH, m.Gap, _queuedArrivals.Count);
        }
        else
        {
            _lastGroupWidth = w;
            _lastGroupCols = 1;
            _groupMap.RebuildDetails(_groups, _collapsedGroupLabels, _rowHeight, _queuedArrivals.Count);
        }
    }

    private void EnsureGroupLayoutCurrent(double width)
    {
        if (!IsGrouped) return;
        if (IsGridMode)
        {
            int cols = GetGridMetrics(width).Cols;
            if (Math.Abs(_lastGroupWidth - width) > 0.5 || _lastGroupCols != cols || _groupMap.GridBands.Count == 0)
                RebuildGroupMapOnly();
        }
        else if (_groupMap.DetailsRows.Count == 0)
        {
            RebuildGroupMapOnly();
        }
    }

    public int TotalDisplayRows => _catalog.VisibleCount + _queuedArrivals.Count;

    public double ScrollOffset
    {
        get => _scrollOffset;
        set
        {
            double max = Math.Max(0, GetExtentHeight() - GetViewportHeight());
            _scrollOffset = Math.Clamp(value, 0, max);
            InvalidateVisual();
            ScrollStateChanged?.Invoke(_scrollOffset, GetViewportHeight(), GetExtentHeight());
        }
    }

    public void Bind(
        FolderCatalog catalog,
        SortSpec sortSpec,
        IReadOnlyList<PendingListItem>? pendingMarkers = null)
    {
        if (!ReferenceEquals(_catalog, catalog))
        {
            CancelSlowRename();
            ResetSpringLoad();
        }
        _catalog = catalog;
        _sortSpec = sortSpec;

        var arrivals = new List<OverlayRow>();
        var markers = new Dictionary<string, PendingItemMarker>(StringComparer.OrdinalIgnoreCase);

        if (pendingMarkers is not null)
        {
            for (int i = 0; i < pendingMarkers.Count; i++)
            {
                var pm = pendingMarkers[i];
                markers[pm.Name] = pm.Marker;
                if (pm.Marker is PendingItemMarker.QueuedArrival or PendingItemMarker.Arriving)
                {
                    bool exists = false;
                    for (int j = 0; j < _catalog.VisibleCount; j++)
                    {
                        ref readonly var e = ref _catalog.GetVisibleEntry(j);
                        if (_catalog.GetNameSpan(in e).Equals(pm.Name.AsSpan(), StringComparison.OrdinalIgnoreCase))
                        {
                            exists = true;
                            break;
                        }
                    }
                    if (!exists)
                    {
                        string sub = pm.Marker == PendingItemMarker.QueuedArrival ? "Queued arrival" : "Arriving...";
                        arrivals.Add(new OverlayRow(pm.Name, false, sub, pm.Marker));
                    }
                }
            }
        }

        _queuedArrivals = arrivals;
        _nameMarkers = markers;
        RebuildGroupsAndLayout();

        if (_selectedIndex >= TotalDisplayRows)
            _selectedIndex = TotalDisplayRows - 1;
        if (_selectedIndices.Count > 0)
            _selectedIndices.RemoveWhere(idx => idx < 0 || idx >= TotalDisplayRows);
        if (_selectionAnchor >= TotalDisplayRows)
            _selectionAnchor = TotalDisplayRows - 1;

        ScrollOffset = _scrollOffset; // clamp & notify
        InvalidateVisual();
    }

    public int SelectedCount => _selectedIndices.Count > 0
        ? _selectedIndices.Count
        : (_selectedIndex >= 0 && _selectedIndex < _catalog.VisibleCount ? 1 : 0);

    public bool IsIndexSelected(int index) => index >= 0 && (_selectedIndices.Contains(index) || index == _selectedIndex);

    public List<int> GetSelectedIndices()
    {
        var list = new List<int>(_selectedIndices.Count > 0 ? _selectedIndices.Count : 1);
        if (_selectedIndices.Count > 0)
        {
            foreach (int idx in _selectedIndices)
                if (idx >= 0 && idx < TotalDisplayRows)
                    list.Add(idx);
            list.Sort();
        }
        else if (_selectedIndex >= 0 && _selectedIndex < TotalDisplayRows)
        {
            list.Add(_selectedIndex);
        }
        return list;
    }

    public List<string> GetSelectedNames()
    {
        var indices = GetSelectedIndices();
        var names = new List<string>(indices.Count);
        for (int i = 0; i < indices.Count; i++)
        {
            int idx = indices[i];
            if (idx >= 0 && idx < _catalog.VisibleCount)
                names.Add(_catalog.GetNameString(in _catalog.GetVisibleEntry(idx)));
        }
        return names;
    }

    public void SelectAll()
    {
        int count = _catalog.VisibleCount;
        _selectedIndices.Clear();
        if (count == 0)
        {
            _selectedIndex = -1;
            _selectionAnchor = -1;
        }
        else
        {
            for (int i = 0; i < count; i++)
                _selectedIndices.Add(i);
            _selectedIndex = 0;
            _selectionAnchor = 0;
        }
        SelectionChanged?.Invoke(_selectedIndex);
        InvalidateVisual();
    }

    public void ClearSelection()
    {
        CancelSlowRename();
        _selectedIndices.Clear();
        _selectedIndex = -1;
        _selectionAnchor = -1;
        SelectionChanged?.Invoke(-1);
        InvalidateVisual();
    }

    public void SelectIndex(int index, bool ensureVisible = true)
    {
        int count = TotalDisplayRows;
        _selectedIndices.Clear();
        if (index < 0 || count == 0)
        {
            _selectedIndex = -1;
            _selectionAnchor = -1;
        }
        else
        {
            _selectedIndex = Math.Clamp(index, 0, count - 1);
            _selectionAnchor = _selectedIndex;
            _selectedIndices.Add(_selectedIndex);
            if (ensureVisible)
                EnsureVisible(_selectedIndex);
        }
        SelectionChanged?.Invoke(_selectedIndex);
        InvalidateVisual();
    }

    public void RestoreSelectionByNames(IReadOnlyList<string> names, string? primaryName, bool ensureVisible = true)
    {
        CancelSlowRename();
        _selectedIndices.Clear();
        _selectedIndex = -1;
        _selectionAnchor = -1;

        if (names.Count > 0 && _catalog.VisibleCount > 0)
        {
            var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            int primaryIdx = -1;
            int firstIdx = -1;
            for (int i = 0; i < _catalog.VisibleCount; i++)
            {
                ref readonly var entry = ref _catalog.GetVisibleEntry(i);
                string entryName = _catalog.GetNameString(in entry);
                if (!wanted.Contains(entryName))
                    continue;
                _selectedIndices.Add(i);
                if (firstIdx < 0) firstIdx = i;
                if (primaryIdx < 0 && primaryName is not null && entryName.Equals(primaryName, StringComparison.OrdinalIgnoreCase))
                    primaryIdx = i;
            }
            _selectedIndex = primaryIdx >= 0 ? primaryIdx : firstIdx;
            _selectionAnchor = _selectedIndex;
            if (ensureVisible && _selectedIndex >= 0)
                EnsureVisible(_selectedIndex);
        }

        SelectionChanged?.Invoke(_selectedIndex);
        InvalidateVisual();
    }

    public void SelectIndexWithModifiers(int index, bool ctrlHeld, bool shiftHeld, bool ensureVisible = true)
    {
        int count = TotalDisplayRows;
        if (index < 0 || count == 0)
        {
            if (!ctrlHeld && !shiftHeld)
                ClearSelection();
            return;
        }

        int target = Math.Clamp(index, 0, count - 1);
        if (shiftHeld)
        {
            int anchor = _selectionAnchor >= 0 ? Math.Clamp(_selectionAnchor, 0, count - 1) : target;
            _selectionAnchor = anchor;
            if (!ctrlHeld)
                _selectedIndices.Clear();
            int lo = Math.Min(anchor, target);
            int hi = Math.Max(anchor, target);
            for (int i = lo; i <= hi; i++)
                _selectedIndices.Add(i);
            _selectedIndex = target;
        }
        else if (ctrlHeld)
        {
            if (!_selectedIndices.Add(target))
            {
                _selectedIndices.Remove(target);
                _selectedIndex = _selectedIndices.Count > 0 ? _selectedIndices.First() : -1;
            }
            else
            {
                _selectedIndex = target;
            }
            _selectionAnchor = target;
        }
        else
        {
            _selectedIndices.Clear();
            _selectedIndices.Add(target);
            _selectedIndex = target;
            _selectionAnchor = target;
        }

        if (ensureVisible && _selectedIndex >= 0)
            EnsureVisible(_selectedIndex);
        SelectionChanged?.Invoke(_selectedIndex);
        InvalidateVisual();
    }

    public string? GetSelectedName()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _catalog.VisibleCount) return null;
        return _catalog.GetNameString(in _catalog.GetVisibleEntry(_selectedIndex));
    }

    public bool TryGetSelectedEntry(out Entry entry, out string name)
    {
        if (_selectedIndex >= 0 && _selectedIndex < _catalog.VisibleCount)
        {
            entry = _catalog.GetVisibleEntry(_selectedIndex);
            name = _catalog.GetNameString(in entry);
            return true;
        }
        entry = default;
        name = "";
        return false;
    }

    public void SetGitStatuses(IReadOnlyDictionary<string, GitFileStatus>? statuses)
    {
        _gitStatuses = statuses;
        InvalidateVisual();
    }

    public void SetCompareStatuses(IReadOnlyDictionary<string, CompareRowStatus>? statuses)
    {
        _compareStatuses = statuses;
        InvalidateVisual();
    }

    public int SelectByCompareStatuses(bool includeOnlyHere = true, bool includeDifferent = true)
    {
        if (_catalog is null || _compareStatuses is null) return 0;
        _selectedIndices.Clear();
        int first = -1;
        for (int i = 0; i < _catalog.VisibleCount; i++)
        {
            ref readonly var entry = ref _catalog.GetVisibleEntry(i);
            string name = _catalog.GetNameString(in entry);
            if (!_compareStatuses.TryGetValue(name, out var st)) continue;
            bool match = (includeOnlyHere && st == CompareRowStatus.OnlyHere)
                || (includeDifferent && st is CompareRowStatus.Newer or CompareRowStatus.Different);
            if (match)
            {
                _selectedIndices.Add(i);
                if (first < 0) first = i;
            }
        }
        _selectedIndex = first;
        _selectionAnchor = first;
        if (first >= 0) EnsureVisible(first);
        InvalidateVisual();
        SelectionChanged?.Invoke(_selectedIndex);
        return _selectedIndices.Count;
    }

    public bool ShowFolderSizeColumns
    {
        get => _showFolderSizeColumns;
        set
        {
            if (_showFolderSizeColumns == value) return;
            _showFolderSizeColumns = value;
            InvalidateVisual();
        }
    }

    public bool ShowTypeColumn
    {
        get => _showTypeColumn;
        set
        {
            if (_showTypeColumn == value) return;
            _showTypeColumn = value;
            InvalidateVisual();
        }
    }

    public bool ShowSizeColumn
    {
        get => _showSizeColumn;
        set
        {
            if (_showSizeColumn == value) return;
            _showSizeColumn = value;
            InvalidateVisual();
        }
    }

    public bool ShowModifiedColumn
    {
        get => _showModifiedColumn;
        set
        {
            if (_showModifiedColumn == value) return;
            _showModifiedColumn = value;
            InvalidateVisual();
        }
    }

    public bool ShowExtensionColumn { get => _showExtensionColumn; set { if (_showExtensionColumn == value) return; _showExtensionColumn = value; InvalidateVisual(); } }
    public bool ShowCreatedColumn { get => _showCreatedColumn; set { if (_showCreatedColumn == value) return; _showCreatedColumn = value; InvalidateVisual(); } }
    public bool ShowDurationColumn { get => _showDurationColumn; set { if (_showDurationColumn == value) return; _showDurationColumn = value; InvalidateVisual(); } }
    public bool ShowResolutionColumn { get => _showResolutionColumn; set { if (_showResolutionColumn == value) return; _showResolutionColumn = value; InvalidateVisual(); } }
    public bool ShowCodecColumn { get => _showCodecColumn; set { if (_showCodecColumn == value) return; _showCodecColumn = value; InvalidateVisual(); } }
    public bool ShowBitrateColumn { get => _showBitrateColumn; set { if (_showBitrateColumn == value) return; _showBitrateColumn = value; InvalidateVisual(); } }
    public bool ShowExifDateTakenColumn { get => _showExifDateTakenColumn; set { if (_showExifDateTakenColumn == value) return; _showExifDateTakenColumn = value; InvalidateVisual(); } }
    public bool ShowExifCameraColumn { get => _showExifCameraColumn; set { if (_showExifCameraColumn == value) return; _showExifCameraColumn = value; InvalidateVisual(); } }

    public void SetExtraColumnMetadata(IReadOnlyDictionary<string, ExtraColumnMetadata>? metadata)
    {
        _extraColMeta = metadata;
        InvalidateVisual();
    }

    public void SetFolderSizes(IReadOnlyDictionary<string, FolderSizeOverlay>? sizes, long parentTotalBytes)
    {
        _folderSizes = sizes;
        _parentTotalBytes = Math.Max(0, parentTotalBytes);
        InvalidateVisual();
    }

    public bool TryGetFolderSizeOverlay(string name, out FolderSizeOverlay overlay)
    {
        if (_folderSizes is not null && _folderSizes.TryGetValue(name, out overlay))
            return true;
        overlay = default;
        return false;
    }

    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            if (_isLoading == value) return;
            _isLoading = value;
            InvalidateVisual();
        }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set
        {
            if (string.Equals(_errorMessage, value, StringComparison.Ordinal)) return;
            _errorMessage = value;
            InvalidateVisual();
        }
    }

    private void DrawEmptyStateMessage(DrawingContext context, double width, double yOffset, IBrush mutedBrush)
    {
        string message = _isLoading
            ? "Loading…"
            : !string.IsNullOrEmpty(_errorMessage)
                ? _errorMessage
                : (_catalog.TotalCount > 0 && _catalog.VisibleCount == 0
                    ? "No items match the current filter."
                    : "This folder is empty.");

        var ft = new FormattedText(message, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 13, mutedBrush);
        context.DrawText(ft, new Point((width - ft.Width) / 2.0, yOffset));
    }

    public double GetExtentHeight()
    {
        if (IsGrouped && (IsGridMode || !IsListMode))
        {
            EnsureGroupLayoutCurrent(Math.Max(1, Bounds.Width));
            return _groupMap.TotalHeight;
        }
        if (IsGridMode)
        {
            var m = GetGridMetrics(Bounds.Width);
            int rows = (TotalDisplayRows + m.Cols - 1) / m.Cols;
            return rows == 0 ? 0 : m.Pad * 2 + rows * m.TileH + Math.Max(0, rows - 1) * m.Gap;
        }
        if (IsListMode)
        {
            var lm = GetListMetrics(Bounds.Width);
            int rows = (TotalDisplayRows + lm.Cols - 1) / lm.Cols;
            return rows == 0 ? 0 : lm.Pad * 2 + rows * lm.RowH;
        }
        return TotalDisplayRows * _rowHeight;
    }

    public void ScrollSelectedToTop()
    {
        if (_selectedIndex < 0 || _selectedIndex >= TotalDisplayRows)
            return;

        if (IsGridMode)
        {
            var m = GetGridMetrics(Math.Max(1, Bounds.Width));
            double top;
            if (IsGrouped)
            {
                EnsureGroupLayoutCurrent(Math.Max(1, Bounds.Width));
                if (_groupMap.GetGridItemPosition(_selectedIndex, m.Cols, m.Pad, m.TileW, m.TileH, m.Gap) is not { } pos)
                    return;
                top = pos.Y;
            }
            else
            {
                int row = _selectedIndex / m.Cols;
                top = m.Pad + row * (m.TileH + m.Gap);
            }
            ScrollOffset = top - m.Pad;
            return;
        }
        if (IsListMode)
        {
            var lm = GetListMetrics(Math.Max(1, Bounds.Width));
            int row = _selectedIndex / lm.Cols;
            ScrollOffset = row * lm.RowH;
            return;
        }
        if (IsGrouped)
        {
            EnsureGroupLayoutCurrent(Math.Max(1, Bounds.Width));
            if (_groupMap.GetDetailsItemY(_selectedIndex) is { } gy)
                ScrollOffset = gy;
            return;
        }
        ScrollOffset = _selectedIndex * _rowHeight;
    }

    public double GetViewportHeight() => Math.Max(0, Bounds.Height - HeaderHeight);

    public double GetScrollSmallChange()
    {
        if (IsGridMode)
        {
            var m = GetGridMetrics(Math.Max(1, Bounds.Width));
            double factor = _gridThumbnailSize == ThumbnailSize.Large ? 0.5 : 0.75;
            return Math.Max(16, (m.TileH + m.Gap) * factor);
        }
        if (IsListMode)
            return Math.Max(16, GetListMetrics(Math.Max(1, Bounds.Width)).RowH);
        return Math.Max(16, _rowHeight);
    }

    public Rect? GetItemNameRect(int visibleIndex)
    {
        if (visibleIndex < 0 || visibleIndex >= _catalog.VisibleCount)
            return null;

        double w = Math.Max(1, Bounds.Width);
        if (IsGridMode)
        {
            var m = GetGridMetrics(w);
            double x;
            double y;
            if (IsGrouped)
            {
                EnsureGroupLayoutCurrent(w);
                if (_groupMap.GetGridItemPosition(visibleIndex, m.Cols, m.Pad, m.TileW, m.TileH, m.Gap) is not { } pos)
                    return null;
                x = pos.X;
                y = pos.Y - _scrollOffset;
            }
            else
            {
                int row = visibleIndex / m.Cols;
                int col = visibleIndex % m.Cols;
                x = m.Pad + col * (m.TileW + m.Gap);
                y = m.Pad + row * (m.TileH + m.Gap) - _scrollOffset;
            }
            bool isSmall = _gridThumbnailSize == ThumbnailSize.Small;
            bool isLarge = _gridThumbnailSize == ThumbnailSize.Large;
            double stagePadTop = isLarge ? 4 : (isSmall ? 5 : 8);
            double nameGap = isLarge ? 5 : (isSmall ? 5 : 7);
            return new Rect(x + 6, HeaderHeight + y + stagePadTop + m.ThumbAreaH + nameGap, Math.Max(90, m.TileW - 12), 24);
        }

        if (IsListMode)
        {
            var lm = GetListMetrics(w);
            int row = visibleIndex / lm.Cols;
            int col = visibleIndex % lm.Cols;
            double x = lm.Pad + col * (lm.ColW + lm.ColGap);
            double y = lm.Pad + row * lm.RowH - _scrollOffset;
            return new Rect(x + 28, HeaderHeight + y + 1, Math.Max(100, lm.ColW - 36), Math.Max(22, lm.RowH - 2));
        }

        double rowIconSize = Math.Clamp(_rowHeight * 0.60, 14, 24);
        double nameX = 16 + rowIconSize + 10;
        double rowY;
        if (IsGrouped)
        {
            EnsureGroupLayoutCurrent(w);
            if (_groupMap.GetDetailsItemY(visibleIndex) is not { } gy)
                return null;
            rowY = HeaderHeight + gy - _scrollOffset;
        }
        else
        {
            rowY = HeaderHeight + visibleIndex * _rowHeight - _scrollOffset;
        }
        double boxW = Math.Clamp(GetDetailsNameColWidth(w) - nameX, 160, Math.Max(160, w - nameX - 16));
        return new Rect(nameX - 2, rowY + 1, boxW, Math.Max(22, _rowHeight - 2));
    }

    private double GetDetailsNameColWidth(double w)
        => w < 560 ? w * 0.56 : w * 0.42;

    private void EnsureVisible(int index)
    {
        if (IsGridMode)
        {
            var m = GetGridMetrics(Bounds.Width);
            double top;
            if (IsGrouped)
            {
                EnsureGroupLayoutCurrent(Bounds.Width);
                if (_groupMap.GetGridItemPosition(index, m.Cols, m.Pad, m.TileW, m.TileH, m.Gap) is not { } pos)
                    return;
                top = pos.Y;
            }
            else
            {
                int row = index / m.Cols;
                top = m.Pad + row * (m.TileH + m.Gap);
            }
            double bottom = top + m.TileH;
            double vp = GetViewportHeight();
            if (top < _scrollOffset)
                ScrollOffset = top - m.Pad;
            else if (bottom > _scrollOffset + vp)
                ScrollOffset = bottom - vp + m.Pad;
            return;
        }
        if (IsListMode)
        {
            var lm = GetListMetrics(Bounds.Width);
            int row = index / lm.Cols;
            double top = lm.Pad + row * lm.RowH;
            double bottom = top + lm.RowH;
            double vp = GetViewportHeight();
            if (top < _scrollOffset)
                ScrollOffset = top - lm.Pad;
            else if (bottom > _scrollOffset + vp)
                ScrollOffset = bottom - vp + lm.Pad;
            return;
        }
        double rTop;
        if (IsGrouped)
        {
            EnsureGroupLayoutCurrent(Bounds.Width);
            if (_groupMap.GetDetailsItemY(index) is not { } gy)
                return;
            rTop = gy;
        }
        else
        {
            rTop = index * _rowHeight;
        }
        double rBottom = rTop + _rowHeight;
        double rVp = GetViewportHeight();
        if (rTop < _scrollOffset)
            ScrollOffset = rTop;
        else if (rBottom > _scrollOffset + rVp)
            ScrollOffset = rBottom - rVp;
    }

    public void SetClipboardState(IReadOnlyCollection<string>? paths, bool isCut)
    {
        if (paths is null || paths.Count == 0)
        {
            _clipboardPaths = null;
            _clipboardIsCut = false;
        }
        else
        {
            var set = new HashSet<string>(paths.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var p in paths)
            {
                if (!string.IsNullOrWhiteSpace(p))
                    set.Add(p.TrimEnd('\\', '/'));
            }
            _clipboardPaths = set.Count > 0 ? set : null;
            _clipboardIsCut = isCut && _clipboardPaths is not null;
        }
        InvalidateVisual();
    }

    private bool TryGetClipboardMark(string name, out bool isCut)
    {
        isCut = false;
        if (_clipboardPaths is null || _clipboardPaths.Count == 0 || string.IsNullOrEmpty(CurrentDirectory))
            return false;
        string full = Path.Combine(CurrentDirectory, name).TrimEnd('\\', '/');
        if (_clipboardPaths.Contains(full))
        {
            isCut = _clipboardIsCut;
            return true;
        }
        return false;
    }

    private void DrawClipboardPill(DrawingContext context, Rect rect, bool isCut, double fontSize = 9.5, string? labelOverride = null)
    {
        string label = labelOverride ?? (isCut ? "CUT" : "COPY");
        var pillBg = new SolidColorBrush(Color.Parse(isCut
            ? (_isDark ? "#452E0D" : "#FEF3C7")
            : (_isDark ? "#123420" : "#DCFCE7")));
        var pillBorder = new Pen(new SolidColorBrush(Color.Parse(isCut
            ? (_isDark ? "#D97706" : "#F59E0B")
            : (_isDark ? "#16A34A" : "#22C55E"))), 1);
        var pillFg = new SolidColorBrush(Color.Parse(isCut
            ? (_isDark ? "#FBBF24" : "#92400E")
            : (_isDark ? "#4ADE80" : "#166534")));
        context.DrawRectangle(pillBg, pillBorder, rect, 4, 4);
        var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typefaceBold, fontSize, pillFg);
        context.DrawText(ft, new Point(rect.X + (rect.Width - ft.Width) / 2.0, rect.Y + (rect.Height - ft.Height) / 2.0));
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(0, 0, Bounds.Width, Bounds.Height);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        _gitBadgeHitRects.Clear();

        // Palette (original Steel-Blue / Slate identity)
        var bg = Color.Parse(_isDark ? "#0E1116" : "#FFFFFF");
        var headerBg = Color.Parse(_isDark ? "#141A22" : "#F3F5F8");
        var border = Color.Parse(_isDark ? "#252E3B" : "#DCE2EA");
        var text = Color.Parse(_isDark ? "#E6EDF3" : "#18202B");
        var muted = Color.Parse(_isDark ? "#8B96A5" : "#5B6675");
        var accent = _accentOverride ?? Color.Parse(_isDark ? "#60A5FA" : "#2563EB");
        var selBg = _selectionBgOverride ?? Color.Parse(_isDark ? "#1D3557" : "#DBEAFE");
        var hoverBg = Color.Parse(_isDark ? "#18202C" : "#F0F4FA");
        var altRow = Color.Parse(_isDark ? "#11161D" : "#FAFBFC");
        var deleteTint = Color.Parse(_isDark ? "#3A1E24" : "#FEECEC");
        var arrivingTint = Color.Parse(_isDark ? "#18283B" : "#EFF6FF");
        var mergeTint = Color.Parse(_isDark ? "#281D3D" : "#F3EEFF");
        var mergeAccent = Color.Parse(_isDark ? "#A78BFA" : "#7C3AED");
        var copyTint = Color.Parse(_isDark ? "#132A1C" : "#E8F8EE");
        var cutTint = Color.Parse(_isDark ? "#2F2211" : "#FEF5E7");
        var copyAccent = Color.Parse(_isDark ? "#22C55E" : "#16A34A");
        var cutAccent = Color.Parse(_isDark ? "#F59E0B" : "#D97706");
        var folderColor = Color.Parse(_isDark ? "#F5B942" : "#D98A16");
        var fileColor = Color.Parse(_isDark ? "#7CA5D6" : "#4A6FA5");
        var dangerColor = Color.Parse(_isDark ? "#F87171" : "#DC2626");

        var bgBrush = new SolidColorBrush(bg);
        var headerBrush = new SolidColorBrush(headerBg);
        var borderPen = new Pen(new SolidColorBrush(border), 1);
        var textBrush = new SolidColorBrush(text);
        var mutedBrush = new SolidColorBrush(muted);
        var accentBrush = new SolidColorBrush(accent);
        var selBrush = new SolidColorBrush(selBg);
        var hoverBrush = new SolidColorBrush(hoverBg);
        var altBrush = new SolidColorBrush(altRow);
        var deleteBrush = new SolidColorBrush(deleteTint);
        var arrivingBrush = new SolidColorBrush(arrivingTint);
        var mergeBrush = new SolidColorBrush(mergeTint);
        var mergeAccentBrush = new SolidColorBrush(mergeAccent);
        var copyBrush = new SolidColorBrush(copyTint);
        var cutBrush = new SolidColorBrush(cutTint);
        var copyAccentBrush = new SolidColorBrush(copyAccent);
        var cutAccentBrush = new SolidColorBrush(cutAccent);
        var folderBrush = new SolidColorBrush(folderColor);
        var fileBrush = new SolidColorBrush(fileColor);
        var dangerBrush = new SolidColorBrush(dangerColor);
        var queuedBrush = new SolidColorBrush(Color.FromArgb(145, text.R, text.G, text.B));
        var cutTextBrush = new SolidColorBrush(Color.FromArgb(185, text.R, text.G, text.B));

        context.FillRectangle(bgBrush, bounds);

        // Column X boundaries (responsive for narrow Dual Pane mode & optional Integrated Folder Size columns)
        double w = bounds.Width;
        var col = GetDetailsColumnLayout(w);
        bool compact = col.Compact;
        bool showType = col.ShowType;
        bool showSize = col.ShowSize;
        bool showMod = col.ShowMod;
        bool showSizes = col.ShowSizeCols;
        double typeW = col.TypeW;
        double sizeW = col.SizeW;
        double allocW = col.AllocW;
        double pctW = col.PctW;
        double modW = col.ModW;
        double xType = col.XType;
        double xSize = col.XSize;
        double xAlloc = col.XAlloc;
        double xPct = col.XPct;
        double xMod = col.XMod;

        LinearGradientBrush? nameBarBrush = null;
        IBrush? pctTrackBrush = null;
        Pen? pctBorderPen = null;
        LinearGradientBrush? pctFillBrush = null;
        if (showSizes)
        {
            nameBarBrush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = _isDark
                    ? [new GradientStop(Color.FromArgb(110, 120, 88, 22), 0), new GradientStop(Color.FromArgb(150, 168, 122, 24), 1)]
                    : [new GradientStop(Color.FromArgb(145, 254, 243, 199), 0), new GradientStop(Color.FromArgb(185, 252, 211, 77), 1)]
            };
            pctTrackBrush = new SolidColorBrush(Color.Parse(_isDark ? "#1B2330" : "#E5E7EB"));
            pctBorderPen = new Pen(new SolidColorBrush(Color.Parse(_isDark ? "#334155" : "#CBD5E1")), 1);
            pctFillBrush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = _isDark
                    ? [new GradientStop(Color.Parse("#3B4F8A"), 0), new GradientStop(Color.Parse("#6366F1"), 1)]
                    : [new GradientStop(Color.Parse("#C7D2FE"), 0), new GradientStop(Color.Parse("#818CF8"), 1)]
            };
        }

        // Grid Tiles View Mode
        if (IsGridMode)
        {
            context.FillRectangle(bgBrush, bounds);
            var contentRect = new Rect(0, HeaderHeight, w, Math.Max(0, bounds.Height - HeaderHeight));
            using (context.PushClip(contentRect))
            using (context.PushTransform(Matrix.CreateTranslation(0, HeaderHeight)))
            {
                RenderGridMode(context, new Rect(0, 0, w, Math.Max(0, bounds.Height - HeaderHeight)), bgBrush, cardBrush: headerBrush, borderPen, textBrush, mutedBrush, accentBrush, selBrush, hoverBrush, deleteBrush, arrivingBrush, folderBrush, fileBrush, dangerBrush, queuedBrush, copyBrush, cutBrush, copyAccentBrush, cutAccentBrush, cutTextBrush, mergeBrush, mergeAccentBrush);
            }
            DrawSortHeaderBar(context, w, headerBrush, borderPen, textBrush, accentBrush, mutedBrush, showType, showSize, showSizes, showMod, xType, xSize, xAlloc, xPct, xMod);
            return;
        }

        Thumbnails?.ClearOwner(this);

        // Compact Multi-Column List View Mode
        if (IsListMode)
        {
            context.FillRectangle(bgBrush, bounds);
            var contentRect = new Rect(0, HeaderHeight, w, Math.Max(0, bounds.Height - HeaderHeight));
            using (context.PushClip(contentRect))
            using (context.PushTransform(Matrix.CreateTranslation(0, HeaderHeight)))
            {
                RenderListMode(context, new Rect(0, 0, w, Math.Max(0, bounds.Height - HeaderHeight)), bgBrush, borderPen, textBrush, mutedBrush, accentBrush, selBrush, hoverBrush, deleteBrush, arrivingBrush, folderBrush, fileBrush, dangerBrush, queuedBrush, copyBrush, cutBrush, copyAccentBrush, cutAccentBrush, cutTextBrush, mergeBrush, mergeAccentBrush);
            }
            DrawSortHeaderBar(context, w, headerBrush, borderPen, textBrush, accentBrush, mutedBrush, showType, showSize, showSizes, showMod, xType, xSize, xAlloc, xPct, xMod);
            return;
        }

        // Header bar
        double rowIconSize = Math.Clamp(_rowHeight * 0.60, 14, 24);
        double iconCx = 14 + rowIconSize / 2.0;
        double nameStartX = 14 + rowIconSize + 10;

        context.FillRectangle(headerBrush, new Rect(0, 0, w, HeaderHeight));
        context.DrawLine(borderPen, new Point(0, HeaderHeight - 0.5), new Point(w, HeaderHeight - 0.5));

        DrawHeaderText(context, "Name", nameStartX, SortKey.Name, textBrush, accentBrush, mutedBrush);
        if (showType) DrawHeaderText(context, "Type", xType + 8, SortKey.Type, textBrush, accentBrush, mutedBrush);
        if (showSize) DrawHeaderText(context, "Size", xSize + 8, SortKey.Size, textBrush, accentBrush, mutedBrush);
        if (showSizes)
        {
            DrawHeaderText(context, "Allocated", xAlloc + 8, SortKey.Allocated, textBrush, accentBrush, mutedBrush);
            DrawHeaderText(context, "% of Parent", xPct + 8, SortKey.Percent, textBrush, accentBrush, mutedBrush);
        }
        if (showMod) DrawHeaderText(context, "Modified", xMod + 8, SortKey.Modified, textBrush, accentBrush, mutedBrush);

        // Draggable column header dividers
        void DrawDivider(double x, int id)
        {
            bool active = _resizeDivider == id || _hoverDivider == id;
            var pen = active ? new Pen(accentBrush, 2.0) : borderPen;
            context.DrawLine(pen, new Point(x, 6), new Point(x, HeaderHeight - 6));
        }
        if (showType) DrawDivider(xType, 1);
        if (showSize) DrawDivider(xSize, 2);
        if (showSizes)
        {
            DrawDivider(xAlloc, 4);
            DrawDivider(xPct, 5);
        }
        if (showMod) DrawDivider(xMod, 3);

        // Optional extra columns placed leftward from the standard columns
        double extraRight = showType ? xType : (showSize ? xSize : (showSizes ? xAlloc : (showMod ? xMod : w - 6)));
        double exCreatedX = 0, exCreatedW = _showCreatedColumn ? 132 : 0;
        double exCamX = 0, exCamW = _showExifCameraColumn ? 128 : 0;
        double exTakenX = 0, exTakenW = _showExifDateTakenColumn ? 128 : 0;
        double exBitrateX = 0, exBitrateW = _showBitrateColumn ? 78 : 0;
        double exCodecX = 0, exCodecW = _showCodecColumn ? 76 : 0;
        double exResX = 0, exResW = _showResolutionColumn ? 92 : 0;
        double exDurX = 0, exDurW = _showDurationColumn ? 72 : 0;
        double exExtX = 0, exExtW = _showExtensionColumn ? 64 : 0;
        double extraLeft = extraRight;
        void PlaceExtra(ref double x, double cw, string label, SortKey? sortKey = null)
        {
            if (cw <= 0) return;
            extraLeft -= cw;
            x = extraLeft;
            if (sortKey is { } sk)
                DrawHeaderText(context, label, x + 8, sk, textBrush, accentBrush, mutedBrush);
            else
            {
                var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typefaceBold, 11.5, mutedBrush);
                context.DrawText(ft, new Point(x + 8, (HeaderHeight - ft.Height) / 2.0));
            }
            context.DrawLine(borderPen, new Point(x, 6), new Point(x, HeaderHeight - 6));
        }
        PlaceExtra(ref exCreatedX, exCreatedW, "Created", SortKey.Created);
        PlaceExtra(ref exTakenX, exTakenW, "Date Taken");
        PlaceExtra(ref exCamX, exCamW, "Camera");
        PlaceExtra(ref exBitrateX, exBitrateW, "Bitrate");
        PlaceExtra(ref exCodecX, exCodecW, "Codec");
        PlaceExtra(ref exResX, exResW, "Resolution");
        PlaceExtra(ref exDurX, exDurW, "Duration");
        PlaceExtra(ref exExtX, exExtW, "Ext", SortKey.Type);
        double computedNameRight = Math.Max(nameStartX + 40, extraLeft);

        // Virtualized row window
        double vp = GetViewportHeight();
        int totalRows = TotalDisplayRows;
        if (IsGrouped)
            EnsureGroupLayoutCurrent(w);

        int firstRow = IsGrouped
            ? _groupMap.FindFirstDetailsRow(_scrollOffset)
            : Math.Max(0, (int)(_scrollOffset / _rowHeight));
        int lastRow = IsGrouped
            ? _groupMap.FindLastDetailsRow(_scrollOffset, vp)
            : Math.Min(totalRows - 1, (int)((_scrollOffset + vp) / _rowHeight) + 1);

        using (context.PushClip(new Rect(0, HeaderHeight, w, vp)))
        {
            for (int iter = firstRow; iter <= lastRow; iter++)
            {
                int r = iter;
                double y;
                if (IsGrouped)
                {
                    var grow = _groupMap.DetailsRows[iter];
                    y = HeaderHeight + grow.YTop - _scrollOffset;
                    if (grow.IsHeader)
                    {
                        bool collapsed = _collapsedGroupLabels.Contains(grow.Label);
                        DrawGroupHeaderRow(context, new Rect(0, y, w, grow.Height), grow.GroupIndex, grow.Label, grow.ItemCount, collapsed, textBrush, mutedBrush, accentBrush, borderPen);
                        continue;
                    }
                    r = grow.VisibleIndex;
                }
                else
                {
                    y = HeaderHeight + r * _rowHeight - _scrollOffset;
                }
                var rowRect = new Rect(0, y, w, _rowHeight);

                if (r < _catalog.VisibleCount)
                {
                    ref readonly var entry = ref _catalog.GetVisibleEntry(r);
                    string name = _catalog.GetNameString(in entry);
                    string ext = entry.ExtensionId == 0 ? "" : _catalog.Extensions.GetExtension(entry.ExtensionId);
                    _nameMarkers.TryGetValue(name, out var marker);
                    CompareRowStatus compareStatus = CompareRowStatus.None;
                    if (_compareStatuses is not null)
                        _compareStatuses.TryGetValue(name, out compareStatus);
                    bool isPendingTransferSrc = marker is PendingItemMarker.QueuedCopy or PendingItemMarker.QueuedMove;
                    bool isClipMarked = TryGetClipboardMark(name, out bool isCutMark);
                    bool showTransferBadge = isPendingTransferSrc || isClipMarked;
                    bool badgeIsCutOrMove = isPendingTransferSrc ? marker == PendingItemMarker.QueuedMove : isCutMark;
                    string? badgeLabel = isPendingTransferSrc ? (marker == PendingItemMarker.QueuedMove ? "MOVE" : "COPY") : null;

                    // Row background
                    bool isSelected = IsIndexSelected(r);
                    if (isSelected)
                        context.FillRectangle(selBrush, rowRect);
                    else if (marker == PendingItemMarker.QueuedDelete)
                        context.FillRectangle(deleteBrush, rowRect);
                    else if (marker == PendingItemMarker.Merging)
                        context.FillRectangle(mergeBrush, rowRect);
                    else if (marker == PendingItemMarker.Arriving)
                        context.FillRectangle(arrivingBrush, rowRect);
                    else if (showTransferBadge)
                        context.FillRectangle(badgeIsCutOrMove ? cutBrush : copyBrush, rowRect);
                    else if (compareStatus == CompareRowStatus.OnlyHere)
                        context.FillRectangle(new SolidColorBrush(Color.Parse(_isDark ? "#132E27" : "#ECFDF5")), rowRect);
                    else if (compareStatus is CompareRowStatus.Newer or CompareRowStatus.Different)
                        context.FillRectangle(new SolidColorBrush(Color.Parse(_isDark ? "#312612" : "#FFFBEB")), rowRect);
                    else if (r == _hoverIndex)
                        context.FillRectangle(hoverBrush, rowRect);
                    else if ((r & 1) == 1)
                        context.FillRectangle(altBrush, rowRect);

                    if (isSelected)
                        context.FillRectangle(accentBrush, new Rect(0, y + 3, 3, _rowHeight - 6));
                    else if (marker == PendingItemMarker.Merging)
                        context.FillRectangle(mergeAccentBrush, new Rect(0, y + 3, 3, _rowHeight - 6));
                    else if (showTransferBadge)
                        context.FillRectangle(badgeIsCutOrMove ? cutAccentBrush : copyAccentBrush, new Rect(0, y + 3, 3, _rowHeight - 6));
                    else if (compareStatus == CompareRowStatus.OnlyHere)
                        context.FillRectangle(new SolidColorBrush(Color.Parse(_isDark ? "#10B981" : "#059669")), new Rect(0, y + 3, 3, _rowHeight - 6));
                    else if (compareStatus is CompareRowStatus.Newer or CompareRowStatus.Different)
                        context.FillRectangle(new SolidColorBrush(Color.Parse(_isDark ? "#F59E0B" : "#D97706")), new Rect(0, y + 3, 3, _rowHeight - 6));

                    double cy = y + _rowHeight / 2.0;
                    double nameColRight = computedNameRight;

                    bool hasFolderSize = false;
                    long logicalBytes = Math.Max(0, entry.Size);
                    long allocBytes = entry.IsDirectory ? 0 : FolderSizeNode.ComputeAllocatedBytes(logicalBytes);
                    bool isScanningSize = false;
                    bool sizeDenied = false;
                    if (showSizes && entry.IsDirectory && _folderSizes is not null && _folderSizes.TryGetValue(name, out var fsOverlay))
                    {
                        hasFolderSize = true;
                        logicalBytes = Math.Max(0, fsOverlay.LogicalBytes);
                        allocBytes = Math.Max(0, fsOverlay.AllocatedBytes);
                        isScanningSize = fsOverlay.IsScanning;
                        sizeDenied = fsOverlay.AccessDenied;
                    }
                    double pctOfParent = showSizes && _parentTotalBytes > 0
                        ? Math.Clamp(logicalBytes * 100.0 / _parentTotalBytes, 0.0, 100.0)
                        : 0.0;

                    if (showSizes && nameBarBrush is not null && pctOfParent > 0.05)
                    {
                        double maxBarW = Math.Max(0, nameColRight - nameStartX - 6);
                        double fillW = Math.Max(3, maxBarW * (pctOfParent / 100.0));
                        context.DrawRectangle(nameBarBrush, null, new Rect(nameStartX - 4, y + 3, fillW, _rowHeight - 6), 2, 2);
                    }

                    // Proportional icon glyph scaled to row height
                    if (marker == PendingItemMarker.QueuedDelete)
                        DrawClockIcon(context, iconCx, cy, rowIconSize, dangerBrush);
                    else if (marker == PendingItemMarker.Merging)
                        DrawClockIcon(context, iconCx, cy, rowIconSize, mergeAccentBrush);
                    else if (marker == PendingItemMarker.Renaming)
                        DrawHourglassBadge(context, iconCx, cy, _isDark);
                    else if (marker == PendingItemMarker.QueuedArrival)
                        DrawClockIcon(context, iconCx, cy, rowIconSize, mutedBrush);
                    else if (entry.IsDirectory)
                        DrawFolderIcon(context, iconCx, cy, rowIconSize, folderBrush, _isDark);
                    else
                        DrawFileIcon(context, iconCx, cy, rowIconSize, ext, fileBrush, borderPen, _isDark);

                    if (showSizes && entry.IsDirectory && marker == PendingItemMarker.None)
                    {
                        if (isScanningSize)
                            DrawHourglassBadge(context, iconCx + 5, cy + 2, _isDark);
                        else if (sizeDenied)
                            DrawWarningBadge(context, iconCx + 5, cy + 2, _isDark);
                    }

                    var nameBrush = marker == PendingItemMarker.QueuedArrival
                        ? queuedBrush
                        : (isClipMarked && isCutMark
                            ? cutTextBrush
                            : (compareStatus == CompareRowStatus.Identical ? mutedBrush : textBrush));
                    var typeStr = entry.IsDirectory
                        ? "Folder"
                        : (entry.ExtensionId == 0 ? "File" : ext.ToUpperInvariant() + " File");
                    var sizeStr = entry.IsDirectory
                        ? (!showSizes ? "—" : (hasFolderSize && (logicalBytes > 0 || !isScanningSize) ? DriveSpaceFormatter.FormatCompactBytes((ulong)logicalBytes) : "…"))
                        : DriveSpaceFormatter.FormatCompactBytes((ulong)logicalBytes);
                    var allocStr = entry.IsDirectory
                        ? (hasFolderSize && (allocBytes > 0 || !isScanningSize) ? DriveSpaceFormatter.FormatCompactBytes((ulong)allocBytes) : "…")
                        : DriveSpaceFormatter.FormatCompactBytes((ulong)allocBytes);
                    var modStr = marker == PendingItemMarker.QueuedDelete
                        ? "Queued delete"
                        : (marker == PendingItemMarker.Merging
                            ? "Merging…"
                            : (marker == PendingItemMarker.Renaming
                                ? "Renaming…"
                                : (entry.ModifiedUtcTicks > 0
                                    ? new DateTime(entry.ModifiedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                                    : "—")));

                    GitFileStatus gitStatus = GitFileStatus.Clean;
                    bool hasGitBadge = _gitStatuses is not null
                        && _gitStatuses.TryGetValue(name, out gitStatus)
                        && gitStatus != GitFileStatus.Clean;
                    bool hasCompareBadge = compareStatus is CompareRowStatus.OnlyHere or CompareRowStatus.Newer or CompareRowStatus.Different;
                    double compareBadgeW = compareStatus == CompareRowStatus.Newer ? 46 : (hasCompareBadge ? 38 : 0);
                    double compareBadgeReserve = hasCompareBadge ? compareBadgeW + 6 : 0;
                    double clipBadgeW = showTransferBadge ? (badgeLabel == "MOVE" ? 42 : (badgeIsCutOrMove ? 34 : 42)) : 0;
                    double clipBadgeReserve = showTransferBadge ? clipBadgeW + 6 : 0;
                    double maxNameW = Math.Max(40, nameColRight - nameStartX - 6 - (hasGitBadge ? 28 : 0) - clipBadgeReserve - compareBadgeReserve);
                    DrawCellText(context, name, nameStartX, y, maxNameW, nameBrush, entry.IsDirectory ? _typefaceBold : _typeface);
                    double rightCursor = nameColRight - (hasGitBadge ? 28 : 6);
                    if (hasCompareBadge)
                    {
                        var (cLabel, cBgHex, cFgHex) = compareStatus switch
                        {
                            CompareRowStatus.OnlyHere => ("ONLY", _isDark ? "#134E4A" : "#D1FAE5", _isDark ? "#34D399" : "#047857"),
                            CompareRowStatus.Newer => ("NEWER", _isDark ? "#452D0C" : "#FEF3C7", _isDark ? "#FBBF24" : "#B45309"),
                            _ => ("DIFF", _isDark ? "#431E0C" : "#FFEDD5", _isDark ? "#FB923C" : "#C2410C"),
                        };
                        rightCursor -= compareBadgeW;
                        var cRect = new Rect(rightCursor, cy - 8, compareBadgeW, 16);
                        context.DrawRectangle(new SolidColorBrush(Color.Parse(cBgHex)), null, cRect, 4, 4);
                        var cFt = new FormattedText(cLabel, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typefaceBold, 9.5, new SolidColorBrush(Color.Parse(cFgHex)));
                        context.DrawText(cFt, new Point(cRect.X + (cRect.Width - cFt.Width) / 2.0, cRect.Y + (cRect.Height - cFt.Height) / 2.0));
                        rightCursor -= 6;
                    }
                    if (showTransferBadge)
                    {
                        double bx = rightCursor - clipBadgeW;
                        DrawClipboardPill(context, new Rect(bx, cy - 8, clipBadgeW, 16), badgeIsCutOrMove, labelOverride: badgeLabel);
                    }
                    if (hasGitBadge)
                    {
                        var (glyph, bgHex, fgHex) = gitStatus switch
                        {
                            GitFileStatus.Modified => ("M", _isDark ? "#3D2E14" : "#FEF3C7", _isDark ? "#F59E0B" : "#B45309"),
                            GitFileStatus.Added => ("A", _isDark ? "#143322" : "#DCFCE7", _isDark ? "#22C55E" : "#15803D"),
                            GitFileStatus.Deleted => ("D", _isDark ? "#3B181C" : "#FEE2E2", _isDark ? "#EF4444" : "#B91C1C"),
                            _ => ("?", _isDark ? "#252E3B" : "#E2E8F0", _isDark ? "#94A3B8" : "#475569"),
                        };
                        var pillRect = new Rect(nameColRight - 28, cy - 8, 18, 16);
                        _gitBadgeHitRects.Add((pillRect, gitStatus, entry.IsDirectory));
                        context.DrawRectangle(new SolidColorBrush(Color.Parse(bgHex)), null, pillRect, 4, 4);
                        var ft = new FormattedText(glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typefaceBold, 10.5, new SolidColorBrush(Color.Parse(fgHex)));
                        context.DrawText(ft, new Point(pillRect.X + (pillRect.Width - ft.Width) / 2.0, pillRect.Y + (pillRect.Height - ft.Height) / 2.0));
                    }
                    if (exExtW > 0) DrawCellText(context, entry.IsDirectory ? "" : ext.ToLowerInvariant(), exExtX + 8, y, exExtW - 10, mutedBrush, _mono);
                    if (_extraColMeta is not null && _extraColMeta.TryGetValue(name, out var xm))
                    {
                        if (exDurW > 0 && xm.Duration.Length > 0) DrawCellText(context, xm.Duration, exDurX + 8, y, exDurW - 10, mutedBrush, _mono);
                        if (exResW > 0 && xm.Resolution.Length > 0) DrawCellText(context, xm.Resolution, exResX + 8, y, exResW - 10, mutedBrush, _mono);
                        if (exCodecW > 0 && xm.Codec.Length > 0) DrawCellText(context, xm.Codec, exCodecX + 8, y, exCodecW - 10, mutedBrush, _mono);
                        if (exBitrateW > 0 && xm.Bitrate.Length > 0) DrawCellText(context, xm.Bitrate, exBitrateX + 8, y, exBitrateW - 10, mutedBrush, _mono);
                        if (exTakenW > 0 && xm.ExifDateTaken.Length > 0) DrawCellText(context, xm.ExifDateTaken, exTakenX + 8, y, exTakenW - 10, mutedBrush, _mono);
                        if (exCamW > 0 && xm.ExifCamera.Length > 0) DrawCellText(context, xm.ExifCamera, exCamX + 8, y, exCamW - 10, mutedBrush, _typeface);
                    }
                    if (exCreatedW > 0)
                    {
                        string createdStr = entry.CreatedUtcTicks > 0
                            ? new DateTime(entry.CreatedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                            : "—";
                        DrawCellText(context, createdStr, exCreatedX + 8, y, exCreatedW - 10, mutedBrush, _typeface);
                    }
                    if (showType) DrawCellText(context, typeStr, xType + 8, y, typeW - 12, mutedBrush, _typeface);
                    if (showSize) DrawCellText(context, sizeStr, xSize + 8, y, sizeW - 10, showSizes && entry.IsDirectory ? textBrush : mutedBrush, _mono);
                    if (showSizes && pctTrackBrush is not null && pctBorderPen is not null && pctFillBrush is not null)
                    {
                        DrawCellText(context, allocStr, xAlloc + 8, y, allocW - 10, mutedBrush, _mono);

                        var pctRect = new Rect(xPct + 8, y + 5, Math.Max(24, pctW - 16), _rowHeight - 10);
                        context.DrawRectangle(pctTrackBrush, pctBorderPen, pctRect, 3, 3);
                        if (pctOfParent > 0.05)
                        {
                            double innerW = Math.Max(2, (pctRect.Width - 2) * (pctOfParent / 100.0));
                            context.DrawRectangle(pctFillBrush, null, new Rect(pctRect.X + 1, pctRect.Y + 1, innerW, pctRect.Height - 2), 2, 2);
                        }
                        var pctFt = new FormattedText(
                            $"{pctOfParent.ToString("0.0", CultureInfo.InvariantCulture)} %",
                            CultureInfo.InvariantCulture,
                            FlowDirection.LeftToRight,
                            pctOfParent >= 50.0 ? _typefaceBold : _typeface,
                            10.8,
                            _isDark || pctOfParent >= 55 ? Brushes.White : textBrush);
                        context.DrawText(pctFt, new Point(pctRect.X + (pctRect.Width - pctFt.Width) / 2.0, cy - pctFt.Height / 2.0));
                    }
                    if (showMod) DrawCellText(context, modStr, xMod + 8, y, modW - 8,
                        marker == PendingItemMarker.QueuedDelete ? dangerBrush : (marker == PendingItemMarker.Merging ? mergeAccentBrush : mutedBrush), _typeface);
                }
                else
                {
                    // Ghost placeholder row for queued/arriving copy or move destination item
                    var ghost = _queuedArrivals[r - _catalog.VisibleCount];
                    if (r == _selectedIndex)
                        context.FillRectangle(selBrush, rowRect);
                    else if (ghost.Marker == PendingItemMarker.Arriving)
                        context.FillRectangle(arrivingBrush, rowRect);
                    else if ((r & 1) == 1)
                        context.FillRectangle(altBrush, rowRect);

                    double cy = y + _rowHeight / 2.0;
                    DrawClockIcon(context, iconCx, cy, rowIconSize, ghost.Marker == PendingItemMarker.Arriving ? accentBrush : mutedBrush);

                    var labelBrush = ghost.Marker == PendingItemMarker.Arriving ? accentBrush : queuedBrush;
                    DrawCellText(context, ghost.Name, nameStartX, y, Math.Max(40, (compact ? xSize : xType) - nameStartX - 6), labelBrush, _typeface);
                    if (!compact) DrawCellText(context, ghost.Subtitle, xType + 8, y, typeW - 12, labelBrush, _typeface);
                    DrawCellText(context, "—", xSize + 8, y, sizeW - 10, mutedBrush, _mono);
                    DrawCellText(context, ghost.Marker == PendingItemMarker.QueuedArrival ? "Waiting in queue" : "In progress",
                        xMod + 8, y, modW - 8, labelBrush, _typeface);
                }
            }
        }

        if (totalRows == 0)
            DrawEmptyStateMessage(context, w, HeaderHeight + 48, mutedBrush);
        DrawDropTargetHighlight(context, accentBrush);
        DrawMarqueeSelection(context, accent);
    }

    private void RenderListMode(
        DrawingContext context, Rect bounds, IBrush bgBrush, Pen borderPen,
        IBrush textBrush, IBrush mutedBrush, IBrush accentBrush, IBrush selBrush, IBrush hoverBrush,
        IBrush deleteBrush, IBrush arrivingBrush, IBrush folderBrush, IBrush fileBrush, IBrush dangerBrush, IBrush queuedBrush,
        IBrush copyBrush, IBrush cutBrush, IBrush copyAccentBrush, IBrush cutAccentBrush, IBrush cutTextBrush,
        IBrush mergeBrush, IBrush mergeAccentBrush)
    {
        context.FillRectangle(bgBrush, bounds);
        var lm = GetListMetrics(bounds.Width);
        double iconSize = 16.0;
        int total = TotalDisplayRows;

        for (int i = 0; i < total; i++)
        {
            int col = i % lm.Cols;
            int row = i / lm.Cols;
            double x = lm.Pad + col * (lm.ColW + lm.ColGap);
            double y = lm.Pad + row * lm.RowH - _scrollOffset;
            if (y + lm.RowH < 0 || y > bounds.Height) continue;

            var rect = new Rect(x, y, lm.ColW, lm.RowH - 2);
            double cy = rect.Center.Y;
            double iconCx = x + 16;
            double nameX = x + 31;

            if (i < _catalog.VisibleCount)
            {
                ref readonly var entry = ref _catalog.GetVisibleEntry(i);
                string name = _catalog.GetNameString(in entry);
                string ext = entry.ExtensionId == 0 ? "" : _catalog.Extensions.GetExtension(entry.ExtensionId);
                _nameMarkers.TryGetValue(name, out var marker);
                bool isPendingTransferSrc = marker is PendingItemMarker.QueuedCopy or PendingItemMarker.QueuedMove;
                bool isClipMarked = TryGetClipboardMark(name, out bool isCutMark);
                bool showTransferBadge = isPendingTransferSrc || isClipMarked;
                bool badgeIsCutOrMove = isPendingTransferSrc ? marker == PendingItemMarker.QueuedMove : isCutMark;
                string? badgeLabel = isPendingTransferSrc ? (marker == PendingItemMarker.QueuedMove ? "MOVE" : "COPY") : null;

                bool isSelected = IsIndexSelected(i);
                IBrush? fill = isSelected ? selBrush
                    : marker == PendingItemMarker.QueuedDelete ? deleteBrush
                    : marker == PendingItemMarker.Merging ? mergeBrush
                    : marker == PendingItemMarker.Arriving ? arrivingBrush
                    : showTransferBadge ? (badgeIsCutOrMove ? cutBrush : copyBrush)
                    : i == _hoverIndex ? hoverBrush : null;

                if (fill is not null)
                    context.DrawRectangle(fill, null, rect, 5, 5);
                if (isSelected)
                    context.FillRectangle(accentBrush, new Rect(x, y + 4, 3, lm.RowH - 10));
                else if (marker == PendingItemMarker.Merging)
                    context.FillRectangle(mergeAccentBrush, new Rect(x, y + 4, 3, lm.RowH - 10));
                else if (showTransferBadge)
                    context.FillRectangle(badgeIsCutOrMove ? cutAccentBrush : copyAccentBrush, new Rect(x, y + 4, 3, lm.RowH - 10));

                if (marker == PendingItemMarker.QueuedDelete)
                    DrawClockIcon(context, iconCx, cy, iconSize, dangerBrush);
                else if (marker == PendingItemMarker.Merging)
                    DrawClockIcon(context, iconCx, cy, iconSize, mergeAccentBrush);
                else if (marker == PendingItemMarker.Renaming)
                    DrawHourglassBadge(context, iconCx, cy, _isDark);
                else if (entry.IsDirectory)
                    DrawFolderIcon(context, iconCx, cy, iconSize, folderBrush, _isDark);
                else
                    DrawFileIcon(context, iconCx, cy, iconSize, ext, fileBrush, borderPen, _isDark);

                string rightText = marker == PendingItemMarker.QueuedDelete ? "Delete"
                    : marker == PendingItemMarker.Merging ? "Merge"
                    : marker == PendingItemMarker.Renaming ? "…"
                    : entry.IsDirectory ? ""
                    : DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, entry.Size));
                double clipBadgeW = showTransferBadge ? (badgeLabel == "MOVE" ? 40 : (badgeIsCutOrMove ? 32 : 40)) : 0;
                double rightReserve = (string.IsNullOrEmpty(rightText) ? 8 : 66) + (showTransferBadge ? clipBadgeW + 6 : 0);
                double maxNameW = Math.Max(40, lm.ColW - 31 - rightReserve);

                var nft = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, entry.IsDirectory ? _typefaceBold : _typeface, 12.2, showTransferBadge && badgeIsCutOrMove ? cutTextBrush : textBrush)
                {
                    MaxTextWidth = maxNameW,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis
                };
                context.DrawText(nft, new Point(nameX, cy - nft.Height / 2.0));

                if (showTransferBadge)
                {
                    double bx = rect.Right - (string.IsNullOrEmpty(rightText) ? 8 : 66) - clipBadgeW;
                    DrawClipboardPill(context, new Rect(bx, cy - 8, clipBadgeW, 16), badgeIsCutOrMove, fontSize: 9.0, labelOverride: badgeLabel);
                }

                if (!string.IsNullOrEmpty(rightText))
                {
                    var sft = new FormattedText(rightText, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _mono, 10.5,
                        marker == PendingItemMarker.QueuedDelete ? dangerBrush : (marker == PendingItemMarker.Merging ? mergeAccentBrush : mutedBrush));
                    context.DrawText(sft, new Point(rect.Right - sft.Width - 8, cy - sft.Height / 2.0));
                }
            }
            else
            {
                var ghost = _queuedArrivals[i - _catalog.VisibleCount];
                bool isArriving = ghost.Marker == PendingItemMarker.Arriving;
                IBrush? fill = i == _selectedIndex ? selBrush : (isArriving ? arrivingBrush : (i == _hoverIndex ? hoverBrush : null));
                if (fill is not null)
                    context.DrawRectangle(fill, null, rect, 5, 5);
                DrawClockIcon(context, iconCx, cy, iconSize, isArriving ? accentBrush : mutedBrush);

                string rightText = isArriving ? "Arriving" : "Waiting";
                var labelBrush = isArriving ? accentBrush : queuedBrush;
                var nft = new FormattedText(ghost.Name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 12.2, labelBrush)
                {
                    MaxTextWidth = Math.Max(40, lm.ColW - 31 - 66),
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis
                };
                context.DrawText(nft, new Point(nameX, cy - nft.Height / 2.0));

                var sft = new FormattedText(rightText, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 10.5, labelBrush);
                context.DrawText(sft, new Point(rect.Right - sft.Width - 8, cy - sft.Height / 2.0));
            }
        }

        if (total == 0)
            DrawEmptyStateMessage(context, bounds.Width, 48, mutedBrush);
        DrawDropTargetHighlight(context, accentBrush);
    }

    private void RenderGridMode(
        DrawingContext context, Rect bounds, IBrush bgBrush, IBrush cardBrush, Pen borderPen,
        IBrush textBrush, IBrush mutedBrush, IBrush accentBrush, IBrush selBrush, IBrush hoverBrush,
        IBrush deleteBrush, IBrush arrivingBrush, IBrush folderBrush, IBrush fileBrush, IBrush dangerBrush, IBrush queuedBrush,
        IBrush copyBrush, IBrush cutBrush, IBrush copyAccentBrush, IBrush cutAccentBrush, IBrush cutTextBrush,
        IBrush mergeBrush, IBrush mergeAccentBrush)
    {
        context.FillRectangle(bgBrush, bounds);
        var m = GetGridMetrics(bounds.Width);
        double tileW = m.TileW, tileH = m.TileH, thumbAreaH = m.ThumbAreaH, iconSize = m.IconSize, pad = m.Pad, gap = m.Gap;
        int cols = m.Cols;
        bool isSmall = _gridThumbnailSize == ThumbnailSize.Small;
        bool isLarge = _gridThumbnailSize == ThumbnailSize.Large;

        var stageFill = new SolidColorBrush(_isDark ? Color.FromArgb(46, 255, 255, 255) : Color.FromArgb(14, 15, 23, 42));
        var nameFontSize = isSmall ? 10.5 : (isLarge ? 12.2 : 11.5);
        var subFontSize = isSmall ? 9.5 : 10.5;
        var badgeBg = new SolidColorBrush(_isDark ? Color.Parse("#11161D") : Color.Parse("#FFFFFF"));

        int total = TotalDisplayRows;
        if (total > 0 && cols > 0)
        {
            double rowStrideCalc = tileH + gap;
            int firstRow = Math.Max(0, (int)Math.Floor(_scrollOffset / Math.Max(1, rowStrideCalc)));
            int lastRow = (int)Math.Ceiling((_scrollOffset + bounds.Height) / Math.Max(1, rowStrideCalc));
            LastFirstVisibleIndex = Math.Clamp(firstRow * cols, 0, Math.Max(0, total - 1));
            LastLastVisibleIndex = Math.Clamp((lastRow + 1) * cols - 1, 0, Math.Max(0, total - 1));
        }
        else
        {
            LastFirstVisibleIndex = 0;
            LastLastVisibleIndex = -1;
        }
        long thumbGen = Thumbnails?.BeginRenderPass(this) ?? 0;
        try
        {
            if (total > 0)
            {
                double rowStride = tileH + gap;
                int visualOrder = 0;

                void RenderTile(int i, double x, double y)
                {
                    if (y + tileH < 0 || y > bounds.Height) return;

            var rect = new Rect(x, y, tileW, tileH);
            double stagePadX = isLarge ? 4 : (isSmall ? 6 : 8);
            double stagePadTop = isLarge ? 4 : (isSmall ? 5 : 8);
            var stageRect = new Rect(x + stagePadX, y + stagePadTop, tileW - stagePadX * 2, thumbAreaH);
            double iconCx = stageRect.Center.X;
            double iconCy = stageRect.Center.Y;
            double cornerBadgeSize = Math.Max(16, iconSize * 0.34);
            double cornerX = iconCx + iconSize * 0.30;
            double cornerY = iconCy + iconSize * 0.28;

            if (i < _catalog.VisibleCount)
            {
                ref readonly var entry = ref _catalog.GetVisibleEntry(i);
                string name = _catalog.GetNameString(in entry);
                string ext = entry.ExtensionId == 0 ? "" : _catalog.Extensions.GetExtension(entry.ExtensionId);
                _nameMarkers.TryGetValue(name, out var marker);
                bool isPendingTransferSrc = marker is PendingItemMarker.QueuedCopy or PendingItemMarker.QueuedMove;
                bool isClipMarked = TryGetClipboardMark(name, out bool isCutMark);
                bool showTransferBadge = isPendingTransferSrc || isClipMarked;
                bool badgeIsCutOrMove = isPendingTransferSrc ? marker == PendingItemMarker.QueuedMove : isCutMark;
                string? badgeLabel = isPendingTransferSrc ? (marker == PendingItemMarker.QueuedMove ? "MOVE" : "COPY") : null;

                bool isSelected = IsIndexSelected(i);
                IBrush fill = isSelected ? selBrush
                    : marker == PendingItemMarker.QueuedDelete ? deleteBrush
                    : marker == PendingItemMarker.Merging ? mergeBrush
                    : marker == PendingItemMarker.Arriving ? arrivingBrush
                    : showTransferBadge ? (badgeIsCutOrMove ? cutBrush : copyBrush)
                    : i == _hoverIndex ? hoverBrush : cardBrush;

                Pen tilePen = isSelected ? new Pen(accentBrush, 1.8)
                    : marker == PendingItemMarker.Merging ? new Pen(mergeAccentBrush, 1.4)
                    : showTransferBadge ? new Pen(badgeIsCutOrMove ? cutAccentBrush : copyAccentBrush, 1.4)
                    : borderPen;
                context.DrawRectangle(fill, tilePen, rect, 9, 9);
                context.DrawRectangle(stageFill, null, stageRect, 6, 6);

                FolderPreviewResult? folderPreview = null;
                if (entry.IsDirectory)
                {
                    bool drewFolderGallery = false;
                    if (isLarge
                        && !entry.IsCloudPlaceholder
                        && Thumbnails is not null
                        && !string.IsNullOrEmpty(CurrentDirectory))
                    {
                        string folderPath = Path.Combine(CurrentDirectory, name);
                        if (Thumbnails.TryGetOrRequestFolderPreview(
                                folderPath,
                                entry.ModifiedUtcTicks,
                                () => InvalidateVisual(),
                                out folderPreview,
                                owner: this,
                                renderGeneration: thumbGen,
                                visualOrder: visualOrder++)
                            && folderPreview is { HasMedia: true, Bitmaps.Length: > 0 })
                        {
                            DrawFolderMiniGallery(context, stageRect, folderPreview, folderBrush, borderPen, _isDark);
                            drewFolderGallery = true;
                        }
                    }

                    if (!drewFolderGallery)
                        DrawFolderIcon(context, iconCx, iconCy, iconSize, folderBrush, _isDark);
                }
                else
                {
                    bool drewThumb = false;
                    bool isImage = ThumbnailCache.IsSupportedImageExtension(ext) || ThumbnailCache.IsSvgExtension(ext);
                    bool isVideo = !isImage && ThumbnailCache.IsSupportedVideoExtension(ext);
                    bool isShellThumb = !isImage && !isVideo && OperatingSystem.IsWindows() && ShellThumbnailProvider.IsShellThumbnailExtension(ext);
                    bool isPluginThumb = !isImage && !isVideo && !isShellThumb && Thumbnails is not null && Thumbnails.HasPluginThumbnail(ext);
                    if (!entry.IsCloudPlaceholder
                        && Thumbnails is not null
                        && !string.IsNullOrEmpty(CurrentDirectory)
                        && (isImage || isVideo || isShellThumb || isPluginThumb))
                    {
                        string fullPath = Path.Combine(CurrentDirectory, name);
                        if (isLarge && VideoFourFrameGallery && isVideo
                            && Thumbnails.TryGetCachedVideoFourFrames(fullPath, entry.ModifiedUtcTicks, out var vfFrames)
                            && vfFrames is { Length: 4 })
                        {
                            DrawVideoFourFrameGallery(context, stageRect, vfFrames, borderPen, _isDark);
                            drewThumb = true;
                        }
                        else
                        {
                            int requestedW = (int)Math.Ceiling(stageRect.Width);
                            if (Thumbnails.TryGetOrRequest(
                                    fullPath,
                                    entry.ModifiedUtcTicks,
                                    requestedW,
                                    () => InvalidateVisual(),
                                    out var thumb,
                                    owner: this,
                                    renderGeneration: thumbGen,
                                    visualOrder: visualOrder++)
                                && thumb is not null
                                && thumb.PixelSize.Width > 0
                                && thumb.PixelSize.Height > 0)
                            {
                                var fitArea = stageRect.Deflate(isLarge ? 1.5 : 4);
                                double srcW = thumb.PixelSize.Width;
                                double srcH = thumb.PixelSize.Height;
                                double scale = Math.Min(fitArea.Width / srcW, fitArea.Height / srcH);
                                double dw = Math.Max(1, srcW * scale);
                                double dh = Math.Max(1, srcH * scale);
                                var dest = new Rect(
                                    fitArea.X + (fitArea.Width - dw) / 2.0,
                                    fitArea.Y + (fitArea.Height - dh) / 2.0,
                                    dw,
                                    dh);
                                context.DrawImage(thumb, new Rect(0, 0, srcW, srcH), dest);
                                bool isShortcutIcon = ext.TrimStart('.').ToLowerInvariant() is "lnk" or "url";
                                if (!isShortcutIcon)
                                    context.DrawRectangle(null, borderPen, dest, 3, 3);
                                if (isVideo)
                                    DrawPlayOverlay(context, dest);
                                drewThumb = true;
                            }
                        }
                    }

                    if (!drewThumb)
                        DrawFileIcon(context, iconCx, iconCy, iconSize, ext, fileBrush, borderPen, _isDark);
                }

                if (marker == PendingItemMarker.QueuedDelete)
                    DrawClockIcon(context, cornerX, cornerY, cornerBadgeSize, dangerBrush, drawBackdrop: true, backdropBrush: badgeBg);
                else if (marker == PendingItemMarker.Merging)
                    DrawClockIcon(context, cornerX, cornerY, cornerBadgeSize, mergeAccentBrush, drawBackdrop: true, backdropBrush: badgeBg);
                else if (marker == PendingItemMarker.Renaming)
                    DrawHourglassBadge(context, cornerX, cornerY, _isDark);

                if (showTransferBadge)
                {
                    double pillW = badgeLabel == "MOVE" ? 40 : (badgeIsCutOrMove ? 32 : 40);
                    DrawClipboardPill(context, new Rect(rect.Right - pillW - 6, rect.Y + 6, pillW, 16), badgeIsCutOrMove, fontSize: 9.0, labelOverride: badgeLabel);
                }

                var ft = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, entry.IsDirectory ? _typefaceBold : _typeface, nameFontSize, showTransferBadge && badgeIsCutOrMove ? cutTextBrush : textBrush)
                {
                    MaxTextWidth = tileW - 14,
                    MaxLineCount = (isSmall || isLarge) ? 1 : 2,
                    Trimming = TextTrimming.CharacterEllipsis,
                    TextAlignment = TextAlignment.Center
                };
                double nameTop = stageRect.Bottom + (isLarge ? 5 : (isSmall ? 6 : 8));
                context.DrawText(ft, new Point(x + 7, nameTop));

                string sub = marker == PendingItemMarker.QueuedDelete ? "Queued delete"
                    : marker == PendingItemMarker.Merging ? "Merging…"
                    : marker == PendingItemMarker.Renaming ? "Renaming…"
                    : entry.IsDirectory
                        ? (folderPreview is { HasMedia: true, TotalMediaCount: > 0 }
                            ? $"Folder · {folderPreview.TotalMediaCount}{(folderPreview.HasMore ? "+" : "")} media"
                            : "Folder")
                    : DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, entry.Size));
                var sft = new FormattedText(sub, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, subFontSize,
                    marker == PendingItemMarker.QueuedDelete ? dangerBrush : (marker == PendingItemMarker.Merging ? mergeAccentBrush : mutedBrush));
                double subY = isLarge
                    ? nameTop + ft.Height + 2
                    : Math.Max(nameTop + ft.Height + 3, y + tileH - (isSmall ? 18 : 22));
                context.DrawText(sft, new Point(x + (tileW - sft.Width) / 2.0, Math.Min(subY, y + tileH - sft.Height - 4)));
            }
            else
            {
                var ghost = _queuedArrivals[i - _catalog.VisibleCount];
                string gExt = Path.GetExtension(ghost.Name).TrimStart('.');
                bool isArriving = ghost.Marker == PendingItemMarker.Arriving;
                var gFill = i == _selectedIndex ? selBrush : (isArriving ? arrivingBrush : cardBrush);
                var gPen = i == _selectedIndex ? new Pen(accentBrush, 1.8) : borderPen;

                context.DrawRectangle(gFill, gPen, rect, 9, 9);
                context.DrawRectangle(stageFill, null, stageRect, 6, 6);

                using (context.PushOpacity(isArriving ? 0.90 : 0.48))
                {
                    DrawFileIcon(context, iconCx, iconCy, iconSize, gExt, isArriving ? accentBrush : mutedBrush, borderPen, _isDark);
                }
                DrawClockIcon(context, cornerX, cornerY, cornerBadgeSize, isArriving ? accentBrush : mutedBrush, drawBackdrop: true, backdropBrush: badgeBg);

                var ft = new FormattedText(ghost.Name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, nameFontSize, isArriving ? accentBrush : queuedBrush)
                {
                    MaxTextWidth = tileW - 14,
                    MaxLineCount = (isSmall || isLarge) ? 1 : 2,
                    Trimming = TextTrimming.CharacterEllipsis,
                    TextAlignment = TextAlignment.Center
                };
                double nameTop = stageRect.Bottom + (isLarge ? 5 : (isSmall ? 6 : 8));
                context.DrawText(ft, new Point(x + 7, nameTop));
                var sft = new FormattedText(ghost.Subtitle, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, subFontSize, isArriving ? accentBrush : mutedBrush);
                double subY = isLarge
                    ? nameTop + ft.Height + 2
                    : Math.Max(nameTop + ft.Height + 3, y + tileH - (isSmall ? 18 : 22));
                context.DrawText(sft, new Point(x + (tileW - sft.Width) / 2.0, Math.Min(subY, y + tileH - sft.Height - 4)));
            }
                }

                if (IsGrouped)
                {
                    EnsureGroupLayoutCurrent(bounds.Width);
                    var bands = _groupMap.GridBands;
                    for (int b = 0; b < bands.Count; b++)
                    {
                        var band = bands[b];
                        double hy = band.HeaderY - _scrollOffset;
                        if (hy + GroupedLayoutMap.GroupHeaderHeight >= 0 && hy <= bounds.Height)
                            DrawGroupHeaderRow(context, new Rect(pad, hy, Math.Max(40, bounds.Width - pad * 2), GroupedLayoutMap.GroupHeaderHeight), band.GroupIndex, band.Label, band.Count, band.Collapsed, textBrush, mutedBrush, accentBrush, borderPen);

                        if (band.Collapsed) continue;
                        double itemsEnd = band.ItemsStartY + band.GridRows * rowStride - _scrollOffset;
                        if (itemsEnd < 0 || band.ItemsStartY - _scrollOffset > bounds.Height) continue;

                        int firstBandRow = Math.Max(0, (int)Math.Floor((_scrollOffset - band.ItemsStartY) / rowStride));
                        int lastBandRow = Math.Min(band.GridRows - 1, (int)Math.Ceiling((_scrollOffset + bounds.Height - band.ItemsStartY) / rowStride));
                        for (int r = firstBandRow; r <= lastBandRow; r++)
                        {
                            for (int c = 0; c < cols; c++)
                            {
                                int local = r * cols + c;
                                if (local >= band.Count) break;
                                double tx = pad + c * (tileW + gap);
                                double ty = band.ItemsStartY + r * rowStride - _scrollOffset;
                                RenderTile(band.StartVisibleIndex + local, tx, ty);
                            }
                        }
                    }
                }
                else
                {
                    int totalRows = (total + cols - 1) / cols;
                    int firstRow = Math.Max(0, (int)Math.Floor((_scrollOffset - pad) / rowStride));
                    int lastRow = Math.Min(totalRows - 1, (int)Math.Ceiling((_scrollOffset + bounds.Height - pad) / rowStride));
                    int firstIdx = firstRow * cols;
                    int lastIdx = Math.Min(total - 1, (lastRow + 1) * cols - 1);

                    for (int i = firstIdx; i <= lastIdx; i++)
                    {
                        int col = i % cols;
                        int row = i / cols;
                        double x = pad + col * (tileW + gap);
                        double y = pad + row * rowStride - _scrollOffset;
                        RenderTile(i, x, y);
                    }
                }
            }
        }
        finally
        {
            Thumbnails?.EndRenderPass(this);
        }

        if (total == 0)
            DrawEmptyStateMessage(context, bounds.Width, 48, mutedBrush);
        DrawDropTargetHighlight(context, accentBrush);
    }

    private void DrawSortHeaderBar(
        DrawingContext context,
        double w,
        IBrush headerBrush,
        Pen borderPen,
        IBrush textBrush,
        IBrush accentBrush,
        IBrush mutedBrush,
        bool showType,
        bool showSize,
        bool showSizes,
        bool showMod,
        double xType,
        double xSize,
        double xAlloc,
        double xPct,
        double xMod)
    {
        context.FillRectangle(headerBrush, new Rect(0, 0, w, HeaderHeight));
        context.DrawLine(borderPen, new Point(0, HeaderHeight - 0.5), new Point(w, HeaderHeight - 0.5));

        DrawHeaderText(context, "Name", 14, SortKey.Name, textBrush, accentBrush, mutedBrush);
        if (showType) DrawHeaderText(context, "Type", xType + 8, SortKey.Type, textBrush, accentBrush, mutedBrush);
        if (showSize) DrawHeaderText(context, "Size", xSize + 8, SortKey.Size, textBrush, accentBrush, mutedBrush);
        if (showSizes)
        {
            DrawHeaderText(context, "Allocated", xAlloc + 8, SortKey.Allocated, textBrush, accentBrush, mutedBrush);
            DrawHeaderText(context, "% of Parent", xPct + 8, SortKey.Percent, textBrush, accentBrush, mutedBrush);
        }
        if (showMod) DrawHeaderText(context, "Modified", xMod + 8, SortKey.Modified, textBrush, accentBrush, mutedBrush);

        if (showType) context.DrawLine(borderPen, new Point(xType, 6), new Point(xType, HeaderHeight - 6));
        if (showSize) context.DrawLine(borderPen, new Point(xSize, 6), new Point(xSize, HeaderHeight - 6));
        if (showSizes)
        {
            context.DrawLine(borderPen, new Point(xAlloc, 6), new Point(xAlloc, HeaderHeight - 6));
            context.DrawLine(borderPen, new Point(xPct, 6), new Point(xPct, HeaderHeight - 6));
        }
        if (showMod) context.DrawLine(borderPen, new Point(xMod, 6), new Point(xMod, HeaderHeight - 6));

        double extraRight = showType ? xType : (showSize ? xSize : (showSizes ? xAlloc : (showMod ? xMod : w - 6)));
        double extraLeft = extraRight;
        void PlaceExtra(double cw, string label, SortKey? sortKey = null)
        {
            if (cw <= 0) return;
            extraLeft -= cw;
            if (sortKey is { } sk)
                DrawHeaderText(context, label, extraLeft + 8, sk, textBrush, accentBrush, mutedBrush);
            else
            {
                var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typefaceBold, 11.5, mutedBrush);
                context.DrawText(ft, new Point(extraLeft + 8, (HeaderHeight - ft.Height) / 2.0));
            }
            context.DrawLine(borderPen, new Point(extraLeft, 6), new Point(extraLeft, HeaderHeight - 6));
        }
        PlaceExtra(_showCreatedColumn ? 132 : 0, "Created", SortKey.Created);
        PlaceExtra(_showExifDateTakenColumn ? 128 : 0, "Date Taken");
        PlaceExtra(_showExifCameraColumn ? 128 : 0, "Camera");
        PlaceExtra(_showBitrateColumn ? 78 : 0, "Bitrate");
        PlaceExtra(_showCodecColumn ? 76 : 0, "Codec");
        PlaceExtra(_showResolutionColumn ? 92 : 0, "Resolution");
        PlaceExtra(_showDurationColumn ? 72 : 0, "Duration");
        PlaceExtra(_showExtensionColumn ? 64 : 0, "Ext", SortKey.Type);
    }

    private void DrawHeaderText(DrawingContext ctx, string title, double x, SortKey key, IBrush textBrush, IBrush accentBrush, IBrush mutedBrush)
    {
        bool isPrimary = _sortSpec.Primary.Key == key;
        string suffix = isPrimary ? (_sortSpec.Primary.Descending ? " ▼" : " ▲") : "";
        var ft = new FormattedText(
            title + suffix,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            isPrimary ? _typefaceBold : _typeface,
            12,
            isPrimary ? accentBrush : mutedBrush);
        ctx.DrawText(ft, new Point(x, (HeaderHeight - ft.Height) / 2.0));
    }

    private void DrawCellText(DrawingContext ctx, string text, double x, double rowY, double maxWidth, IBrush brush, Typeface tf)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 12.5, brush)
        {
            MaxTextWidth = Math.Max(10, maxWidth),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis
        };
        ctx.DrawText(ft, new Point(x, rowY + (_rowHeight - ft.Height) / 2.0));
    }

    private static Color GetExtensionAccentColor(string? ext)
    {
        return (ext ?? "").TrimStart('.').ToLowerInvariant() switch
        {
            "pdf" => Color.Parse("#EF4444"),
            "png" or "jpg" or "jpeg" or "gif" or "webp" or "svg" or "bmp" => Color.Parse("#10B981"),
            "zip" or "7z" or "rar" or "tar" or "gz" or "xz" or "zst" => Color.Parse("#F59E0B"),
            "md" or "txt" or "rtf" or "doc" or "docx" => Color.Parse("#38BDF8"),
            "cs" or "slnx" or "csproj" or "props" or "json" or "xml" or "axaml" => Color.Parse("#818CF8"),
            "iso" or "img" or "mp4" or "mkv" or "mov" or "lrf" => Color.Parse("#A855F7"),
            _ => Color.Parse("#64748B"),
        };
    }

    private static void DrawFolderIcon(DrawingContext ctx, double cx, double cy, double size, IBrush fill, bool isDark)
    {
        double fw = size * 0.94;
        double fh = size * 0.74;
        double x = cx - fw / 2.0;
        double y = cy - fh / 2.0;
        double r = Math.Max(1.6, size * 0.08);
        double tabW = fw * 0.40;
        double tabH = fh * 0.24;

        var tabBrush = new SolidColorBrush(Color.FromRgb(
            (byte)(isDark ? 214 : 186),
            (byte)(isDark ? 154 : 114),
            (byte)(isDark ? 42 : 12)));
        ctx.DrawRectangle(tabBrush, null, new Rect(x, y, tabW, tabH + r), r, r);
        ctx.DrawRectangle(fill, null, new Rect(x, y + tabH * 0.65, fw, fh - tabH * 0.65), r, r);

        if (size >= 32)
        {
            double hlH = Math.Max(2, fh * 0.09);
            var hlBrush = new SolidColorBrush(Color.FromArgb(isDark ? (byte)56 : (byte)70, 255, 255, 255));
            ctx.DrawRectangle(hlBrush, null, new Rect(x + r * 0.4, y + tabH * 0.72, fw - r * 0.8, hlH), hlH / 2.0, hlH / 2.0);
        }
    }

    private void DrawFileIcon(DrawingContext ctx, double cx, double cy, double size, string? ext, IBrush defaultAccent, Pen borderPen, bool isDark)
    {
        double fw = size * 0.76;
        double fh = size * 0.92;
        double x = cx - fw / 2.0;
        double y = cy - fh / 2.0;
        double r = Math.Max(1.5, size * 0.075);

        string cleanExt = (ext ?? "").TrimStart('.').ToUpperInvariant();
        Color accentCol = string.IsNullOrEmpty(cleanExt) && defaultAccent is SolidColorBrush scb
            ? scb.Color
            : GetExtensionAccentColor(cleanExt);
        var accentBrush = new SolidColorBrush(accentCol);
        var bodyFill = new SolidColorBrush(isDark ? Color.Parse("#1B2330") : Color.Parse("#FFFFFF"));
        var outlinePen = new Pen(new SolidColorBrush(Color.FromArgb(isDark ? (byte)155 : (byte)130, accentCol.R, accentCol.G, accentCol.B)), Math.Max(1.0, size * 0.032));

        ctx.DrawRectangle(bodyFill, outlinePen, new Rect(x, y, fw, fh), r, r);

        // Top-right folded corner motif on medium/large icons
        if (size >= 24)
        {
            double fold = fw * 0.28;
            var foldBrush = new SolidColorBrush(Color.FromArgb(isDark ? (byte)72 : (byte)52, accentCol.R, accentCol.G, accentCol.B));
            ctx.DrawRectangle(foldBrush, null, new Rect(x + fw - fold, y, fold, fold), r * 0.6, r * 0.6);
        }

        // Content motif / lines scaled proportionally
        double lineStroke = Math.Max(1.1, size * 0.042);
        var linePen = new Pen(new SolidColorBrush(Color.FromArgb(isDark ? (byte)120 : (byte)95, accentCol.R, accentCol.G, accentCol.B)), lineStroke);
        double lx = x + fw * 0.16;
        double lw = fw * 0.68;

        if (size >= 36 && !string.IsNullOrEmpty(cleanExt))
        {
            // Clean extension badge centered inside medium/large file icon
            string badge = cleanExt.Length > 4 ? cleanExt[..4] : cleanExt;
            double pillH = Math.Max(14, fh * 0.27);
            double pillW = fw * 0.80;
            var pillRect = new Rect(cx - pillW / 2.0, y + fh * 0.56, pillW, pillH);
            ctx.DrawRectangle(accentBrush, null, pillRect, Math.Max(3, size * 0.06), Math.Max(3, size * 0.06));
            var badgeText = new FormattedText(badge, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typefaceBold, Math.Clamp(size * 0.18, 8.5, 16), Brushes.White);
            ctx.DrawText(badgeText, new Point(pillRect.X + (pillRect.Width - badgeText.Width) / 2.0, pillRect.Y + (pillRect.Height - badgeText.Height) / 2.0));

            ctx.DrawLine(linePen, new Point(lx, y + fh * 0.24), new Point(lx + lw * 0.62, y + fh * 0.24));
            ctx.DrawLine(linePen, new Point(lx, y + fh * 0.37), new Point(lx + lw, y + fh * 0.37));
        }
        else
        {
            ctx.DrawLine(linePen, new Point(lx, y + fh * 0.38), new Point(lx + lw, y + fh * 0.38));
            ctx.DrawLine(linePen, new Point(lx, y + fh * 0.60), new Point(lx + lw * 0.72, y + fh * 0.60));
            if (size >= 22)
                ctx.DrawLine(linePen, new Point(lx, y + fh * 0.78), new Point(lx + lw * 0.52, y + fh * 0.78));
        }
    }

    private static void DrawPlayOverlay(DrawingContext context, Rect dest, bool center = false)
    {
        double radius = center
            ? Math.Clamp(Math.Min(dest.Width, dest.Height) * 0.20, 10.0, 26.0)
            : Math.Clamp(Math.Min(dest.Width, dest.Height) * 0.14, 9.0, 20.0);
        double pad = Math.Max(6.0, radius * 0.45);
        double cx = center ? dest.X + dest.Width / 2.0 : dest.Right - radius - pad;
        double cy = center ? dest.Y + dest.Height / 2.0 : dest.Bottom - radius - pad;

        var badgeBg = new SolidColorBrush(Color.FromArgb(95, 11, 16, 24));
        var badgeBorder = new Pen(new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)), 1.4);
        context.DrawEllipse(badgeBg, badgeBorder, new Point(cx, cy), radius, radius);

        double triH = radius * 0.88;
        double triW = triH * 0.86;
        double offsetX = radius * 0.10;

        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(cx - triW * 0.45 + offsetX, cy - triH / 2.0), isFilled: true);
            g.LineTo(new Point(cx + triW * 0.55 + offsetX, cy));
            g.LineTo(new Point(cx - triW * 0.45 + offsetX, cy + triH / 2.0));
            g.EndFigure(isClosed: true);
        }
        context.DrawGeometry(Brushes.White, null, geo);
    }

    private void DrawVideoFourFrameGallery(
        DrawingContext context,
        Rect stageRect,
        Avalonia.Media.Imaging.Bitmap[] frames,
        Pen borderPen,
        bool isDark)
    {
        var outer = stageRect.Deflate(1.5);
        double gap = 2.0;
        double cellW = Math.Max(4, (outer.Width - gap) / 2.0);
        double cellH = Math.Max(4, (outer.Height - gap) / 2.0);
        var cellBg = new SolidColorBrush(isDark ? Color.Parse("#0F141B") : Color.Parse("#1E242E"));

        for (int idx = 0; idx < 4; idx++)
        {
            int col = idx % 2;
            int row = idx / 2;
            var cell = new Rect(
                outer.X + col * (cellW + gap),
                outer.Y + row * (cellH + gap),
                cellW,
                cellH);

            context.DrawRectangle(cellBg, null, cell, 2.5, 2.5);
            var bmp = frames[idx];
            if (bmp.PixelSize.Width <= 0 || bmp.PixelSize.Height <= 0)
                continue;

            // Center-crop fill into each quadrant for a seamless 2x2 storyboard
            double sw = bmp.PixelSize.Width;
            double sh = bmp.PixelSize.Height;
            double targetAspect = cell.Width / cell.Height;
            double srcAspect = sw / sh;
            Rect srcRect;
            if (srcAspect > targetAspect)
            {
                double cropW = sh * targetAspect;
                srcRect = new Rect((sw - cropW) / 2.0, 0, cropW, sh);
            }
            else
            {
                double cropH = sw / targetAspect;
                srcRect = new Rect(0, (sh - cropH) / 2.0, sw, cropH);
            }

            context.DrawImage(bmp, srcRect, cell);
        }

        context.DrawRectangle(null, borderPen, outer, 4, 4);
        DrawPlayOverlay(context, outer, center: true);
    }

    private void DrawFolderMiniGallery(
        DrawingContext context,
        Rect stageRect,
        FolderPreviewResult preview,
        IBrush folderBrush,
        Pen borderPen,
        bool isDark)
    {
        // Designed for 3.5x (up to 16 crisp overlapping photos in a 4x4 mosaic),
        // gracefully scaling down to 3x3 (9), 3x2 (6), or 2x2 (4) on smaller tiles.
        var outerRect = new Rect(
            stageRect.X + 1.0,
            stageRect.Y + 1.0,
            Math.Max(16, stageRect.Width - 2.0),
            Math.Max(16, stageRect.Height - 2.0));

        int available = preview.Bitmaps.Length;
        int maxForTile = outerRect.Width >= 460 ? 16
            : outerRect.Width >= 300 ? 9
            : outerRect.Width >= 195 ? 6
            : 4;
        int count = Math.Min(available, maxForTile);

        var cardShadow = new SolidColorBrush(Color.FromArgb(isDark ? (byte)110 : (byte)48, 0, 0, 0));
        var cardFramePen = new Pen(new SolidColorBrush(isDark ? Color.FromArgb(140, 255, 255, 255) : Color.FromArgb(225, 255, 255, 255)), 1.4);
        var cellBg = new SolidColorBrush(isDark ? Color.Parse("#0F141B") : Color.Parse("#1E242E"));

        var rects = new Rect[count];
        double pad = 6.0;
        double usableW = Math.Max(20, outerRect.Width - pad * 2.0);
        double usableH = Math.Max(20, outerRect.Height - pad * 2.0);
        const double maxNativeW = 180.0;
        const double maxNativeH = 135.0;

        if (count == 1)
        {
            double cw = Math.Min(usableW * 0.80, Math.Min(maxNativeW, Math.Max(40, preview.Bitmaps[0].PixelSize.Width)));
            double ch = Math.Min(usableH * 0.82, Math.Min(maxNativeH, Math.Max(32, preview.Bitmaps[0].PixelSize.Height)));
            rects[0] = new Rect(outerRect.Center.X - cw / 2.0, outerRect.Center.Y - ch / 2.0, cw, ch);
        }
        else if (count == 2)
        {
            double cw = Math.Min(usableW * 0.62, maxNativeW);
            double ch = Math.Min(usableH * 0.68, maxNativeH);
            double stepX = cw * 0.62;
            double stepY = ch * 0.42;
            double startX = outerRect.Center.X - (cw + stepX) / 2.0;
            double startY = outerRect.Center.Y - (ch + stepY) / 2.0;
            rects[0] = new Rect(startX, startY, cw, ch);
            rects[1] = new Rect(startX + stepX, startY + stepY, cw, ch);
        }
        else if (count == 3)
        {
            double cw = Math.Min(usableW * 0.56, maxNativeW);
            double ch = Math.Min(usableH * 0.60, maxNativeH);
            double stepX = cw * 0.68;
            double stepY = ch * 0.52;
            double startX = outerRect.Center.X - (cw + stepX) / 2.0;
            double startY = outerRect.Center.Y - (ch + stepY) / 2.0;
            rects[0] = new Rect(startX, startY, cw, ch);
            rects[1] = new Rect(startX + stepX, startY + stepY * 0.25, cw, ch);
            rects[2] = new Rect(outerRect.Center.X - cw / 2.0, startY + stepY, cw, ch);
        }
        else
        {
            // Grid-adaptive overlapping stack: 2x2 (4), 3x2 (5-6), 3x3 (7-9), 4x4 (10-16)
            int cols = count >= 10 ? 4 : (count >= 5 ? 3 : 2);
            int rows = (int)Math.Ceiling((double)count / cols);
            double stepFracX = cols >= 4 ? 0.86 : 0.82;
            double stepFracY = rows >= 4 ? 0.82 : 0.78;
            double maxCwForCols = usableW / (1.0 + (cols - 1) * stepFracX);
            double maxChForRows = usableH / (1.0 + (rows - 1) * stepFracY);
            double cw = Math.Min(maxCwForCols, maxNativeW);
            double ch = Math.Min(maxChForRows, Math.Min(maxNativeH, cw * 0.75));
            cw = Math.Min(cw, ch / 0.75);

            double stepX = cw * stepFracX;
            double stepY = ch * stepFracY;
            double clusterH = ch + (rows - 1) * stepY;
            double startY = outerRect.Center.Y - clusterH / 2.0;

            int idxPlaced = 0;
            for (int r = 0; r < rows && idxPlaced < count; r++)
            {
                int inRow = Math.Min(cols, count - idxPlaced);
                double rowW = cw + (inRow - 1) * stepX;
                double rowStartX = outerRect.Center.X - rowW / 2.0;
                double y = startY + r * stepY;
                for (int c = 0; c < inRow; c++)
                {
                    double yJitter = ((r + c) % 2 == 1) ? 2.5 : -1.5;
                    rects[idxPlaced++] = new Rect(rowStartX + c * stepX, y + yJitter, cw, ch);
                }
            }
        }

        for (int idx = 0; idx < count; idx++)
        {
            var bmp = preview.Bitmaps[idx];
            if (bmp.PixelSize.Width <= 0 || bmp.PixelSize.Height <= 0)
                continue;

            var cellRect = rects[idx];
            // Soft drop shadow for clean overlapping depth
            context.DrawRectangle(cardShadow, null, new Rect(cellRect.X + 1.5, cellRect.Y + 2.5, cellRect.Width, cellRect.Height), 5.0, 5.0);

            var crop = FolderGalleryLayout.ComputeCenterCropSourceRect(
                bmp.PixelSize.Width,
                bmp.PixelSize.Height,
                cellRect.Width,
                cellRect.Height);

            using (context.PushClip(new RoundedRect(cellRect, 4.5)))
            {
                context.FillRectangle(cellBg, cellRect);
                context.DrawImage(bmp, new Rect(crop.X, crop.Y, crop.Width, crop.Height), cellRect);
            }
            context.DrawRectangle(null, cardFramePen, cellRect, 4.5, 4.5);

            if (idx < preview.IsVideo.Length && preview.IsVideo[idx])
            {
                double radius = Math.Clamp(Math.Min(cellRect.Width, cellRect.Height) * 0.16, 6.0, 11.0);
                double cx = cellRect.Center.X;
                double cy = cellRect.Center.Y;
                context.DrawEllipse(
                    new SolidColorBrush(Color.FromArgb(175, 15, 23, 42)),
                    new Pen(new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)), 1.0),
                    new Point(cx, cy),
                    radius,
                    radius);
                double triH = radius * 0.80;
                double triW = triH * 0.84;
                double ox = radius * 0.11;
                var tri = new StreamGeometry();
                using (var g = tri.Open())
                {
                    g.BeginFigure(new Point(cx - triW * 0.45 + ox, cy - triH / 2.0), isFilled: true);
                    g.LineTo(new Point(cx + triW * 0.55 + ox, cy));
                    g.LineTo(new Point(cx - triW * 0.45 + ox, cy + triH / 2.0));
                    g.EndFigure(isClosed: true);
                }
                context.DrawGeometry(Brushes.White, null, tri);
            }
        }

        // Crisp translucent folder badge in top-left corner (matching the bottom-right +N pill style)
        var badgeRect = new Rect(outerRect.X + 4, outerRect.Y + 4, 22, 18);
        context.DrawRectangle(
            new SolidColorBrush(Color.FromArgb(190, 11, 16, 24)),
            new Pen(new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), 0.8),
            badgeRect,
            5,
            5);
        DrawFolderIcon(context, badgeRect.Center.X, badgeRect.Center.Y, 12.0, folderBrush, isDark: true);

        var inner = outerRect;

        int overflow = preview.TotalMediaCount - count;
        if (overflow > 0)
        {
            string label = $"+{overflow}{(preview.HasMore ? "+" : "")}";
            var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typefaceBold, 9.8, Brushes.White);
            double pillW = Math.Max(22, ft.Width + 10);
            double pillH = 16;
            var pillRect = new Rect(inner.Right - pillW - 3, inner.Bottom - pillH - 3, pillW, pillH);
            context.DrawRectangle(
                new SolidColorBrush(Color.FromArgb(205, 11, 16, 24)),
                new Pen(new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), 0.8),
                pillRect,
                8,
                8);
            context.DrawText(ft, new Point(pillRect.X + (pillRect.Width - ft.Width) / 2.0, pillRect.Y + (pillRect.Height - ft.Height) / 2.0));
        }
    }

    private static void DrawClockIcon(DrawingContext ctx, double cx, double cy, double size, IBrush brush, bool drawBackdrop = false, IBrush? backdropBrush = null)
    {
        double radius = size * 0.42;
        double stroke = Math.Max(1.4, size * 0.09);
        var pen = new Pen(brush, stroke);
        if (drawBackdrop)
            ctx.DrawEllipse(backdropBrush ?? Brushes.Black, null, new Point(cx, cy), radius + stroke * 1.4, radius + stroke * 1.4);
        ctx.DrawEllipse(null, pen, new Point(cx, cy), radius, radius);
        ctx.DrawLine(pen, new Point(cx, cy), new Point(cx, cy - radius * 0.56));
        ctx.DrawLine(pen, new Point(cx, cy), new Point(cx + radius * 0.42, cy + radius * 0.22));
    }

    private static void DrawHourglassBadge(DrawingContext ctx, double cx, double cy, bool isDark)
    {
        var bg = new SolidColorBrush(isDark ? Color.Parse("#0F172A") : Color.Parse("#FFFFFF"));
        var framePen = new Pen(new SolidColorBrush(isDark ? Color.Parse("#E2E8F0") : Color.Parse("#334155")), 1.1);
        var sandBrush = new SolidColorBrush(Color.Parse("#38BDF8"));

        ctx.DrawEllipse(bg, null, new Point(cx, cy), 5.8, 5.8);

        double w = 3.5;
        double h = 4.0;
        var topTri = new StreamGeometry();
        using (var g = topTri.Open())
        {
            g.BeginFigure(new Point(cx - w, cy - h), true);
            g.LineTo(new Point(cx + w, cy - h));
            g.LineTo(new Point(cx, cy));
            g.EndFigure(true);
        }
        var botTri = new StreamGeometry();
        using (var g = botTri.Open())
        {
            g.BeginFigure(new Point(cx, cy), true);
            g.LineTo(new Point(cx + w, cy + h));
            g.LineTo(new Point(cx - w, cy + h));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(new SolidColorBrush(Color.FromArgb(95, 56, 189, 248)), framePen, topTri);
        ctx.DrawGeometry(sandBrush, framePen, botTri);
        ctx.DrawLine(framePen, new Point(cx - w - 0.5, cy - h), new Point(cx + w + 0.5, cy - h));
        ctx.DrawLine(framePen, new Point(cx - w - 0.5, cy + h), new Point(cx + w + 0.5, cy + h));
    }

    private static void DrawWarningBadge(DrawingContext ctx, double cx, double cy, bool isDark)
    {
        var bg = new SolidColorBrush(Color.Parse("#F59E0B"));
        var stroke = new Pen(new SolidColorBrush(isDark ? Color.Parse("#0E1116") : Color.Parse("#78350F")), 1.0);
        var tri = new StreamGeometry();
        using (var g = tri.Open())
        {
            g.BeginFigure(new Point(cx, cy - 4.8), true);
            g.LineTo(new Point(cx + 4.8, cy + 4.1));
            g.LineTo(new Point(cx - 4.8, cy + 4.1));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(bg, stroke, tri);
        var bang = new Pen(new SolidColorBrush(Color.Parse("#111827")), 1.3);
        ctx.DrawLine(bang, new Point(cx, cy - 2.0), new Point(cx, cy + 1.2));
        ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#111827")), null, new Point(cx, cy + 2.7), 0.65, 0.65);
    }

    private void DrawGroupHeaderRow(
        DrawingContext context,
        Rect rect,
        int groupIndex,
        string label,
        int itemCount,
        bool collapsed,
        IBrush textBrush,
        IBrush mutedBrush,
        IBrush accentBrush,
        Pen borderPen)
    {
        if (groupIndex == _hoverGroupIndex)
        {
            var hoverFill = new SolidColorBrush(_isDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(14, 15, 23, 42));
            context.FillRectangle(hoverFill, rect, 4);
        }

        string chevron = collapsed ? "▸" : "▾";
        var chevronFt = new FormattedText(chevron, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typefaceBold, 11.5, accentBrush);
        context.DrawText(chevronFt, new Point(rect.X + 10, rect.Y + (rect.Height - chevronFt.Height) / 2.0));

        var titleFt = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typefaceBold, 12.0, textBrush);
        context.DrawText(titleFt, new Point(rect.X + 28, rect.Y + (rect.Height - titleFt.Height) / 2.0));

        string countStr = itemCount.ToString(CultureInfo.InvariantCulture);
        var countFt = new FormattedText(countStr, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 10.5, mutedBrush);
        double pillW = Math.Max(22, countFt.Width + 14);
        double pillH = 18;
        var pillRect = new Rect(rect.Right - pillW - 10, rect.Y + (rect.Height - pillH) / 2.0, pillW, pillH);
        var pillBg = new SolidColorBrush(_isDark ? Color.FromArgb(44, 148, 163, 184) : Color.FromArgb(28, 71, 85, 105));
        context.DrawRectangle(pillBg, null, pillRect, 9, 9);
        context.DrawText(countFt, new Point(pillRect.X + (pillRect.Width - countFt.Width) / 2.0, pillRect.Y + (pillRect.Height - countFt.Height) / 2.0));

        context.DrawLine(borderPen, new Point(rect.X + 8, rect.Bottom - 0.5), new Point(rect.Right - 8, rect.Bottom - 0.5));
    }

    private int HitTestGroupHeader(Point pt)
    {
        if (!IsGrouped || pt.Y < HeaderHeight) return -1;
        EnsureGroupLayoutCurrent(Math.Max(1, Bounds.Width));
        if (IsGridMode)
        {
            var m = GetGridMetrics(Bounds.Width);
            _groupMap.HitTestGrid(pt.X, pt.Y - HeaderHeight + _scrollOffset, m.Cols, m.Pad, m.TileW, m.TileH, m.Gap, out int grpHit, out _);
            return grpHit;
        }
        if (IsListMode) return -1;
        int rowIdx = _groupMap.FindDetailsRowIndexAtY(pt.Y - HeaderHeight + _scrollOffset);
        if (rowIdx >= 0 && _groupMap.DetailsRows[rowIdx].IsHeader)
            return _groupMap.DetailsRows[rowIdx].GroupIndex;
        return -1;
    }

    private int HitTestGridIndex(Point pt)
    {
        if (pt.Y < HeaderHeight) return -1;
        var m = GetGridMetrics(Bounds.Width);
        if (IsGrouped)
        {
            EnsureGroupLayoutCurrent(Math.Max(1, Bounds.Width));
            _groupMap.HitTestGrid(pt.X, pt.Y - HeaderHeight + _scrollOffset, m.Cols, m.Pad, m.TileW, m.TileH, m.Gap, out _, out int itemHit);
            return itemHit >= 0 && itemHit < TotalDisplayRows ? itemHit : -1;
        }
        double py = pt.Y - HeaderHeight + _scrollOffset - m.Pad;
        double px = pt.X - m.Pad;
        if (px < 0 || py < 0) return -1;
        double cellW = m.TileW + m.Gap;
        double cellH = m.TileH + m.Gap;
        int col = (int)(px / cellW);
        int row = (int)(py / cellH);
        if (col >= m.Cols) return -1;
        if (px - col * cellW > m.TileW || py - row * cellH > m.TileH) return -1;
        int idx = row * m.Cols + col;
        return idx >= 0 && idx < TotalDisplayRows ? idx : -1;
    }

    private int HitTestListIndex(Point pt)
    {
        if (pt.Y < HeaderHeight) return -1;
        var lm = GetListMetrics(Bounds.Width);
        double py = pt.Y - HeaderHeight + _scrollOffset - lm.Pad;
        double px = pt.X - lm.Pad;
        if (px < 0 || py < 0) return -1;
        double cellW = lm.ColW + lm.ColGap;
        int col = (int)(px / cellW);
        int row = (int)(py / lm.RowH);
        if (col >= lm.Cols) return -1;
        if (px - col * cellW > lm.ColW) return -1;
        int idx = row * lm.Cols + col;
        return idx >= 0 && idx < TotalDisplayRows ? idx : -1;
    }

    private readonly record struct DetailsColumnLayout(
        bool Compact,
        bool ShowType,
        bool ShowSize,
        bool ShowMod,
        bool ShowSizeCols,
        double XType,
        double XSize,
        double XAlloc,
        double XPct,
        double XMod,
        double TypeW,
        double SizeW,
        double AllocW,
        double PctW,
        double ModW);

    private DetailsColumnLayout GetDetailsColumnLayout(double w)
    {
        bool showSizes = _showFolderSizeColumns && w >= 620;
        bool compact = showSizes ? w < 820 : w < 580;
        bool showType = _showTypeColumn && !compact;
        bool showSize = _showSizeColumn;
        bool showMod = _showModifiedColumn;
        double modW = showMod ? (compact ? 118 : _colModifiedWidth) : 0;
        double pctW = showSizes ? _colPercentWidth : 0;
        double allocW = showSizes ? _colAllocWidth : 0;
        double sizeW = showSize ? (compact ? 80 : _colSizeWidth) : 0;
        double typeW = showType ? _colTypeWidth : 0;
        double xMod = Math.Max(220, w - modW - (showMod ? 10 : 6));
        double xPct = Math.Max(170, xMod - pctW);
        double xAlloc = Math.Max(140, xPct - allocW);
        double xSize = Math.Max(110, xAlloc - sizeW);
        double xType = Math.Max(80, xSize - typeW);
        return new DetailsColumnLayout(compact, showType, showSize, showMod, showSizes, xType, xSize, xAlloc, xPct, xMod, typeW, sizeW, allocW, pctW, modW);
    }

    private int HitTestHeaderDivider(Point pt)
    {
        if (IsGridMode || IsListMode || pt.Y < 0 || pt.Y > HeaderHeight) return 0;
        var col = GetDetailsColumnLayout(Bounds.Width);
        if (col.ShowType && Math.Abs(pt.X - col.XType) <= 6) return 1;
        if (col.ShowSize && Math.Abs(pt.X - col.XSize) <= 6) return 2;
        if (col.ShowSizeCols && Math.Abs(pt.X - col.XAlloc) <= 6) return 4;
        if (col.ShowSizeCols && Math.Abs(pt.X - col.XPct) <= 6) return 5;
        if (col.ShowMod && Math.Abs(pt.X - col.XMod) <= 6) return 3;
        return 0;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pt = e.GetPosition(this);
        LastHoverPoint = pt;

        if (_resizeDivider != 0)
        {
            double dx = pt.X - _resizeStartX;
            double maxTotal = Math.Max(260, Bounds.Width - 150);
            if (_resizeDivider == 1)
            {
                double maxType = Math.Max(60, maxTotal - _resizeStartSizeW - _resizeStartAllocW - _resizeStartPctW - _resizeStartModW);
                _colTypeWidth = Math.Clamp(_resizeStartTypeW - dx, 60, maxType);
            }
            else if (_resizeDivider == 2)
            {
                double maxSize = Math.Max(60, maxTotal - _resizeStartTypeW - _resizeStartAllocW - _resizeStartPctW - _resizeStartModW);
                _colSizeWidth = Math.Clamp(_resizeStartSizeW - dx, 60, maxSize);
            }
            else if (_resizeDivider == 4)
            {
                double maxAlloc = Math.Max(70, maxTotal - _resizeStartTypeW - _resizeStartSizeW - _resizeStartPctW - _resizeStartModW);
                _colAllocWidth = Math.Clamp(_resizeStartAllocW - dx, 70, maxAlloc);
            }
            else if (_resizeDivider == 5)
            {
                double maxPct = Math.Max(84, maxTotal - _resizeStartTypeW - _resizeStartSizeW - _resizeStartAllocW - _resizeStartModW);
                _colPercentWidth = Math.Clamp(_resizeStartPctW - dx, 84, maxPct);
            }
            else if (_resizeDivider == 3)
            {
                double maxMod = Math.Max(90, maxTotal - _resizeStartTypeW - _resizeStartSizeW - _resizeStartAllocW - _resizeStartPctW);
                _colModifiedWidth = Math.Clamp(_resizeStartModW - dx, 90, maxMod);
            }
            Cursor = _resizeCursor;
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        var moveProps = e.GetCurrentPoint(this).Properties;
        if (_marqueeCandidate || _marqueeActive)
        {
            if (moveProps.IsLeftButtonPressed)
            {
                _marqueeCurrent = pt;
                double mdx = pt.X - _marqueeStart.X;
                double mdy = pt.Y - _marqueeStart.Y;
                if (!_marqueeActive && mdx * mdx + mdy * mdy >= 16.0)
                {
                    _marqueeActive = true;
                    e.Pointer.Capture(this);
                }
                if (_marqueeActive)
                {
                    ApplyMarqueeSelection();
                    e.Handled = true;
                    return;
                }
            }
            else
            {
                _marqueeCandidate = false;
                _marqueeActive = false;
                _marqueeBaseSelection = null;
                InvalidateVisual();
            }
        }

        int div = HitTestHeaderDivider(pt);
        bool leftDrag = _dragCandidate && !_dragInProgress && moveProps.IsLeftButtonPressed;
        bool rightHeld = moveProps.IsRightButtonPressed
            || (OperatingSystem.IsWindows() && Win32DragDropHelper.IsLogicalRightMouseButtonDown());
        bool rightDrag = _rightDragCandidate && !_dragInProgress && rightHeld;
        if (leftDrag || rightDrag)
        {
            double dx = pt.X - _dragStartPoint.X;
            double dy = pt.Y - _dragStartPoint.Y;
            if (dx * dx + dy * dy >= 36.0)
            {
                bool isRight = rightDrag;
                if (leftDrag) _leftDragStartedThisPress = true;
                CancelSlowRename();
                _dragCandidate = false;
                _rightDragCandidate = false;
                _pendingRightClick = false;
                _ = BeginDragAsync(e, isRight);
                return;
            }
        }
        if (div != _hoverDivider)
        {
            _hoverDivider = div;
            Cursor = div != 0 ? _resizeCursor : Cursor.Default;
            InvalidateVisual();
        }

        int hoverGrp = HitTestGroupHeader(pt);
        int next;
        if (hoverGrp >= 0)
        {
            next = -1;
        }
        else if (IsGridMode)
        {
            next = HitTestGridIndex(pt);
        }
        else if (IsListMode)
        {
            next = HitTestListIndex(pt);
        }
        else if (IsGrouped)
        {
            if (pt.X < DetailsLeftGutterWidth || pt.Y < HeaderHeight)
                next = -1;
            else
            {
                EnsureGroupLayoutCurrent(Math.Max(1, Bounds.Width));
                int rowIdx = _groupMap.FindDetailsRowIndexAtY(pt.Y - HeaderHeight + _scrollOffset);
                next = rowIdx >= 0 && !_groupMap.DetailsRows[rowIdx].IsHeader ? _groupMap.DetailsRows[rowIdx].VisibleIndex : -1;
                if (next >= TotalDisplayRows) next = -1;
            }
        }
        else
        {
            next = pt.Y < HeaderHeight || pt.X < DetailsLeftGutterWidth ? -1 : (int)((pt.Y - HeaderHeight + _scrollOffset) / _rowHeight);
            if (next >= TotalDisplayRows) next = -1;
        }
        if (hoverGrp != _hoverGroupIndex || next != _hoverIndex)
        {
            _hoverGroupIndex = hoverGrp;
            _hoverIndex = next;
            HoverChanged?.Invoke(_hoverIndex, pt);
            InvalidateVisual();
        }

        UpdateGitBadgeToolTip(pt);
    }

    private void UpdateGitBadgeToolTip(Point pt)
    {
        string? nextTip = null;
        for (int i = 0; i < _gitBadgeHitRects.Count; i++)
        {
            var hit = _gitBadgeHitRects[i];
            if (hit.Rect.Contains(pt))
            {
                nextTip = FormatGitStatusToolTip(hit.Status, hit.IsDirectory);
                break;
            }
        }

        if (!string.Equals(nextTip, _activeGitToolTip, StringComparison.Ordinal))
        {
            _activeGitToolTip = nextTip;
            ToolTip.SetShowDelay(this, 180);
            ToolTip.SetTip(this, nextTip);
            ToolTip.SetIsOpen(this, nextTip is not null);
        }
    }

    private static string FormatGitStatusToolTip(GitFileStatus status, bool isDirectory) => status switch
    {
        GitFileStatus.Modified => isDirectory
            ? "Git: Modified (contains uncommitted changes)"
            : "Git: Modified (uncommitted changes)",
        GitFileStatus.Added => isDirectory
            ? "Git: Added (contains staged new files)"
            : "Git: Added (staged new file)",
        GitFileStatus.Deleted => isDirectory
            ? "Git: Deleted (contains deleted files)"
            : "Git: Deleted",
        _ => isDirectory
            ? "Git: Untracked (not tracked by Git)"
            : "Git: Untracked (new file, not added to Git)",
    };

    private int HitTestItemIndex(Point pt)
    {
        if (IsGridMode) return HitTestGridIndex(pt);
        if (IsListMode) return HitTestListIndex(pt);
        if (pt.Y < HeaderHeight || pt.X < DetailsLeftGutterWidth) return -1;
        if (IsGrouped)
        {
            EnsureGroupLayoutCurrent(Math.Max(1, Bounds.Width));
            int rowIdx = _groupMap.FindDetailsRowIndexAtY(pt.Y - HeaderHeight + _scrollOffset);
            if (rowIdx < 0 || _groupMap.DetailsRows[rowIdx].IsHeader) return -1;
            int visIdx = _groupMap.DetailsRows[rowIdx].VisibleIndex;
            return visIdx >= 0 && visIdx < TotalDisplayRows ? visIdx : -1;
        }
        int idx = (int)((pt.Y - HeaderHeight + _scrollOffset) / _rowHeight);
        return idx >= 0 && idx < TotalDisplayRows ? idx : -1;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton == MouseButton.Left)
        {
            if (_marqueeCandidate || _marqueeActive)
            {
                bool wasMarquee = _marqueeActive;
                _marqueeCandidate = false;
                _marqueeActive = false;
                _marqueeBaseSelection = null;
                if (wasMarquee)
                {
                    e.Pointer.Capture(null);
                    InvalidateVisual();
                    e.Handled = true;
                    return;
                }
            }
            var relPt = e.GetPosition(this);
            bool ctrlHeld = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            bool shiftHeld = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            bool dragged = _leftDragStartedThisPress;
            _leftDragStartedThisPress = false;
            if (_dragCandidate)
            {
                int releaseIdx = _dragCandidateIndex;
                _dragCandidate = false;
                _dragCandidateIndex = -1;
                if (!ctrlHeld && !shiftHeld && releaseIdx >= 0 && _selectedIndices.Count > 1 && IsIndexSelected(releaseIdx))
                    SelectIndex(releaseIdx, ensureVisible: false);
            }
            int relHit = HitTestItemIndex(relPt);
            if (_slowRename.OnPointerReleased(relHit, dragged, ctrlHeld || shiftHeld, out int srGen))
                StartSlowRenameTimer(srGen);
        }
        if (e.InitialPressMouseButton == MouseButton.Right)
        {
            _rightDragCandidate = false;
            if (_pendingRightClick)
            {
                _pendingRightClick = false;
                var pt = e.GetPosition(this);
                int idx = HitTestItemIndex(pt);
                if (idx != _pendingRightClickIndex)
                    SelectIndex(idx, ensureVisible: false);
                ContextMenuRequested?.Invoke(idx, pt);
                e.Handled = true;
                return;
            }
        }
        if (_resizeDivider != 0)
        {
            _resizeDivider = 0;
            e.Pointer.Capture(null);
            _hoverDivider = HitTestHeaderDivider(e.GetPosition(this));
            Cursor = _hoverDivider != 0 ? _resizeCursor : Cursor.Default;
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        CancelSlowRename();
        if (_resizeDivider != 0)
        {
            _resizeDivider = 0;
            _hoverDivider = 0;
            Cursor = Cursor.Default;
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        bool dirty = false;
        if (_hoverIndex != -1)
        {
            _hoverIndex = -1;
            HoverChanged?.Invoke(-1, default);
            dirty = true;
        }
        if (_resizeDivider == 0 && _hoverDivider != 0)
        {
            _hoverDivider = 0;
            Cursor = Cursor.Default;
            dirty = true;
        }
        if (dirty) InvalidateVisual();
    }

    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        CancelSlowRename();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        bool wasFocused = IsFocused;
        Focus();
        HoverChanged?.Invoke(-1, default);
        var pt = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;

        if (props.IsRightButtonPressed)
        {
            CancelSlowRename();
            if (pt.Y < HeaderHeight)
            {
                _pendingRightClick = false;
                _rightDragCandidate = false;
                ColumnHeaderContextMenuRequested?.Invoke(pt);
                e.Handled = true;
                return;
            }
            int rIdx = HitTestItemIndex(pt);
            if (rIdx >= 0)
            {
                if (!IsIndexSelected(rIdx))
                    SelectIndex(rIdx, ensureVisible: false);
                _rightDragCandidate = true;
                _dragStartPoint = pt;
                _dragCandidateIndex = rIdx;
            }
            else
            {
                ClearSelection();
                _rightDragCandidate = false;
            }
            _pendingRightClick = true;
            _pendingRightClickIndex = rIdx;
            e.Handled = true;
            return;
        }

        if (!props.IsLeftButtonPressed)
            return;

        bool ctrlHeld = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool shiftHeld = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (pt.Y < HeaderHeight)
        {
            CancelSlowRename();
            if (!IsGridMode && !IsListMode)
            {
                int div = HitTestHeaderDivider(pt);
                if (div != 0)
                {
                    _resizeDivider = div;
                    _resizeStartX = pt.X;
                    _resizeStartTypeW = _colTypeWidth;
                    _resizeStartSizeW = _colSizeWidth;
                    _resizeStartAllocW = _colAllocWidth;
                    _resizeStartPctW = _colPercentWidth;
                    _resizeStartModW = _colModifiedWidth;
                    e.Pointer.Capture(this);
                    Cursor = _resizeCursor;
                    InvalidateVisual();
                    e.Handled = true;
                    return;
                }
            }

            var col = GetDetailsColumnLayout(Bounds.Width);
            SortKey? hitKey = null;

            if (col.ShowMod && pt.X >= col.XMod) hitKey = SortKey.Modified;
            else if (col.ShowSizeCols && pt.X >= col.XPct) hitKey = SortKey.Percent;
            else if (col.ShowSizeCols && pt.X >= col.XAlloc) hitKey = SortKey.Allocated;
            else if (col.ShowSize && pt.X >= col.XSize) hitKey = SortKey.Size;
            else if (col.ShowType && pt.X >= col.XType) hitKey = SortKey.Type;
            else
            {
                double extraRight = col.ShowType ? col.XType : (col.ShowSize ? col.XSize : (col.ShowSizeCols ? col.XAlloc : (col.ShowMod ? col.XMod : Bounds.Width - 6)));
                double cursorX = extraRight;
                bool TryHitExtra(double cw, SortKey? sk, out SortKey? matched)
                {
                    matched = null;
                    if (cw <= 0) return false;
                    cursorX -= cw;
                    if (pt.X >= cursorX && pt.X < cursorX + cw)
                    {
                        matched = sk;
                        return true;
                    }
                    return false;
                }

                if (TryHitExtra(_showCreatedColumn ? 132 : 0, SortKey.Created, out var mCreated)) hitKey = mCreated;
                else if (TryHitExtra(_showExifDateTakenColumn ? 128 : 0, null, out _)) return;
                else if (TryHitExtra(_showExifCameraColumn ? 128 : 0, null, out _)) return;
                else if (TryHitExtra(_showBitrateColumn ? 78 : 0, null, out _)) return;
                else if (TryHitExtra(_showCodecColumn ? 76 : 0, null, out _)) return;
                else if (TryHitExtra(_showResolutionColumn ? 92 : 0, null, out _)) return;
                else if (TryHitExtra(_showDurationColumn ? 72 : 0, null, out _)) return;
                else if (TryHitExtra(_showExtensionColumn ? 64 : 0, SortKey.Type, out var mExt)) hitKey = mExt;
                else hitKey = SortKey.Name;
            }

            if (hitKey is { } key)
                ColumnHeaderClicked?.Invoke(key, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            return;
        }

        if (IsGridMode || IsListMode)
        {
            if (IsGridMode)
            {
                int grpHit = HitTestGroupHeader(pt);
                if (grpHit >= 0)
                {
                    CancelSlowRename();
                    _dragCandidate = false;
                    if (shiftHeld || pt.X >= Bounds.Width - 64)
                        SelectGroup(grpHit);
                    else
                        ToggleGroupCollapsed(grpHit);
                    e.Handled = true;
                    return;
                }
            }
            int gIdx = IsGridMode ? HitTestGridIndex(pt) : HitTestListIndex(pt);
            if (gIdx >= 0)
            {
                bool wasSoleSelected = _selectedIndices.Count == 1 && _selectedIndex == gIdx;
                _leftDragStartedThisPress = false;
                if (!ctrlHeld && !shiftHeld && e.ClickCount == 1 && IsIndexSelected(gIdx) && _selectedIndices.Count > 1)
                {
                    _dragCandidate = true;
                    _dragStartPoint = pt;
                    _dragCandidateIndex = gIdx;
                }
                else
                {
                    SelectIndexWithModifiers(gIdx, ctrlHeld, shiftHeld, ensureVisible: false);
                    if (e.ClickCount == 1 && !ctrlHeld && !shiftHeld)
                    {
                        _dragCandidate = true;
                        _dragStartPoint = pt;
                        _dragCandidateIndex = gIdx;
                    }
                    else
                    {
                        _dragCandidate = false;
                    }
                }
                if (e.ClickCount >= 2 && !ctrlHeld && !shiftHeld)
                {
                    CancelSlowRename();
                    ItemActivated?.Invoke(gIdx);
                }
                else
                {
                    _slowRename.OnPointerPressed(gIdx, e.ClickCount, wasFocused, wasSoleSelected, ctrlHeld || shiftHeld, IsInSlowRenameHitArea(pt));
                }
            }
            else if (!ctrlHeld && !shiftHeld)
            {
                CancelSlowRename();
                _dragCandidate = false;
                ClearSelection();
            }
            else
            {
                CancelSlowRename();
            }
            return;
        }

        int grpHitDetails = HitTestGroupHeader(pt);
        if (grpHitDetails >= 0)
        {
            CancelSlowRename();
            _dragCandidate = false;
            if (shiftHeld || pt.X >= Bounds.Width - 64)
                SelectGroup(grpHitDetails);
            else
                ToggleGroupCollapsed(grpHitDetails);
            e.Handled = true;
            return;
        }

        int idx = HitTestItemIndex(pt);
        if (idx >= 0 && idx < TotalDisplayRows)
        {
            bool wasSoleSelected = _selectedIndices.Count == 1 && _selectedIndex == idx;
            _leftDragStartedThisPress = false;
            if (!ctrlHeld && !shiftHeld && e.ClickCount == 1 && IsIndexSelected(idx) && _selectedIndices.Count > 1)
            {
                _dragCandidate = true;
                _dragStartPoint = pt;
                _dragCandidateIndex = idx;
            }
            else
            {
                SelectIndexWithModifiers(idx, ctrlHeld, shiftHeld, ensureVisible: false);
                if (e.ClickCount == 1 && !ctrlHeld && !shiftHeld)
                {
                    _dragCandidate = true;
                    _dragStartPoint = pt;
                    _dragCandidateIndex = idx;
                }
                else
                {
                    _dragCandidate = false;
                }
            }
            if (e.ClickCount >= 2 && !ctrlHeld && !shiftHeld)
            {
                CancelSlowRename();
                ItemActivated?.Invoke(idx);
            }
            else
            {
                _slowRename.OnPointerPressed(idx, e.ClickCount, wasFocused, wasSoleSelected, ctrlHeld || shiftHeld, IsInSlowRenameHitArea(pt));
            }
        }
        else
        {
            CancelSlowRename();
            _dragCandidate = false;
            if (!ctrlHeld && !shiftHeld)
            {
                ClearSelection();
                _marqueeBaseSelection = null;
            }
            else
            {
                _marqueeBaseSelection = new HashSet<int>(_selectedIndices);
            }
            _marqueeCandidate = true;
            _marqueeActive = false;
            _marqueeStart = pt;
            _marqueeCurrent = pt;
        }
    }

    private Rect GetMarqueeRect()
    {
        double x = Math.Min(_marqueeStart.X, _marqueeCurrent.X);
        double y = Math.Min(_marqueeStart.Y, _marqueeCurrent.Y);
        double w = Math.Abs(_marqueeCurrent.X - _marqueeStart.X);
        double h = Math.Abs(_marqueeCurrent.Y - _marqueeStart.Y);
        return new Rect(x, y, w, h);
    }

    private void ApplyMarqueeSelection()
    {
        var marquee = GetMarqueeRect();
        _selectedIndices.Clear();
        if (_marqueeBaseSelection is not null)
        {
            foreach (var b in _marqueeBaseSelection)
                _selectedIndices.Add(b);
        }

        int lastHit = -1;
        if (IsGridMode || IsListMode)
        {
            for (int i = 0; i < _catalog.VisibleCount; i++)
            {
                if (GetItemBounds(i) is { } r && r.Intersects(marquee))
                {
                    _selectedIndices.Add(i);
                    lastHit = i;
                }
            }
        }
        else if (IsGrouped)
        {
            EnsureGroupLayoutCurrent(Math.Max(1, Bounds.Width));
            for (int rowIdx = 0; rowIdx < _groupMap.DetailsRows.Count; rowIdx++)
            {
                var grow = _groupMap.DetailsRows[rowIdx];
                if (grow.IsHeader || grow.VisibleIndex >= _catalog.VisibleCount) continue;
                double ry = HeaderHeight + grow.YTop - _scrollOffset;
                var rowRect = new Rect(DetailsLeftGutterWidth, ry, Math.Max(1, Bounds.Width - DetailsLeftGutterWidth), _rowHeight);
                if (rowRect.Intersects(marquee))
                {
                    _selectedIndices.Add(grow.VisibleIndex);
                    lastHit = grow.VisibleIndex;
                }
            }
        }
        else
        {
            double contentTop = Math.Max(HeaderHeight, marquee.Top);
            double contentBottom = marquee.Bottom;
            if (contentBottom > HeaderHeight && marquee.Right >= 0)
            {
                int first = Math.Max(0, (int)Math.Floor((contentTop - HeaderHeight + _scrollOffset) / _rowHeight));
                int last = Math.Min(_catalog.VisibleCount - 1, (int)Math.Floor((contentBottom - HeaderHeight + _scrollOffset) / _rowHeight));
                for (int i = first; i <= last; i++)
                {
                    _selectedIndices.Add(i);
                    lastHit = i;
                }
            }
        }

        if (lastHit >= 0)
        {
            _selectedIndex = lastHit;
            _selectionAnchor = lastHit;
        }
        else if (_selectedIndices.Count == 0)
        {
            _selectedIndex = -1;
        }
        SelectionChanged?.Invoke(_selectedIndex);
        InvalidateVisual();
    }

    private void DrawMarqueeSelection(DrawingContext context, Color accent)
    {
        if (!_marqueeActive) return;
        var rect = GetMarqueeRect();
        if (rect.Width < 1 && rect.Height < 1) return;
        var fill = new SolidColorBrush(Color.FromArgb(46, accent.R, accent.G, accent.B));
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(200, accent.R, accent.G, accent.B)), 1);
        context.FillRectangle(fill, rect);
        context.DrawRectangle(null, pen, rect);
    }

    private Rect? GetItemBounds(int visibleIndex)
    {
        if (visibleIndex < 0 || visibleIndex >= _catalog.VisibleCount)
            return null;

        double w = Math.Max(1, Bounds.Width);
        if (IsGridMode)
        {
            var m = GetGridMetrics(w);
            if (IsGrouped)
            {
                EnsureGroupLayoutCurrent(w);
                if (_groupMap.GetGridItemPosition(visibleIndex, m.Cols, m.Pad, m.TileW, m.TileH, m.Gap) is not { } pos)
                    return null;
                return new Rect(pos.X, pos.Y - _scrollOffset, m.TileW, m.TileH);
            }
            int row = visibleIndex / m.Cols;
            int col = visibleIndex % m.Cols;
            double x = m.Pad + col * (m.TileW + m.Gap);
            double y = m.Pad + row * (m.TileH + m.Gap) - _scrollOffset;
            return new Rect(x, y, m.TileW, m.TileH);
        }

        if (IsListMode)
        {
            var lm = GetListMetrics(w);
            int row = visibleIndex / lm.Cols;
            int col = visibleIndex % lm.Cols;
            double x = lm.Pad + col * (lm.ColW + lm.ColGap);
            double y = lm.Pad + row * lm.RowH - _scrollOffset;
            return new Rect(x, y, lm.ColW, lm.RowH);
        }

        double rowY = HeaderHeight + visibleIndex * _rowHeight - _scrollOffset;
        return new Rect(2, rowY, Math.Max(20, w - 4), _rowHeight);
    }

    private void DrawDropTargetHighlight(DrawingContext context, IBrush accentBrush)
    {
        var accentColor = accentBrush is ISolidColorBrush sb ? sb.Color : Color.Parse("#3B82F6");

        if (_dropTargetIndex >= 0 && _dropTargetIndex < _catalog.VisibleCount && GetItemBounds(_dropTargetIndex) is { } r)
        {
            var fill = new SolidColorBrush(Color.FromArgb(34, accentColor.R, accentColor.G, accentColor.B));
            var pen = new Pen(new SolidColorBrush(accentColor), 2);
            double rad = IsGridMode ? 8 : 4;
            context.DrawRectangle(fill, pen, r, rad, rad);

            if (_springTargetIndex == _dropTargetIndex && _springProgress > 0.01)
                DrawSpringDwellRing(context, r, accentColor, _springProgress);
        }
        else if (_dragOverActive && _dragOverAction != DragDropAllowedEffects.None)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(190, accentColor.R, accentColor.G, accentColor.B)), 2);
            var vp = new Rect(2, 2, Math.Max(4, Bounds.Width - 4), Math.Max(4, Bounds.Height - 4));
            context.DrawRectangle(null, pen, vp, 6, 6);
        }

        if (_dragOverActive && !string.IsNullOrEmpty(_dragOverBadgeText))
        {
            var ft = new FormattedText(
                _dragOverBadgeText,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                _typefaceBold,
                12,
                Brushes.White);
            double padX = 12;
            double padY = 5;
            double pillW = ft.Width + padX * 2;
            double pillH = ft.Height + padY * 2;
            double px = Math.Max(8, (Bounds.Width - pillW) / 2.0);
            double py = Math.Max(HeaderHeight + 6, Bounds.Height - pillH - 14);
            var pillBg = new SolidColorBrush(Color.FromArgb(230, accentColor.R, accentColor.G, accentColor.B));
            context.DrawRectangle(pillBg, null, new Rect(px, py, pillW, pillH), pillH / 2.0, pillH / 2.0);
            context.DrawText(ft, new Point(px + padX, py + padY));
        }
    }

    private void DrawSpringDwellRing(DrawingContext context, Rect itemRect, Color accentColor, double progress)
    {
        double radius = IsGridMode ? 11.0 : Math.Clamp(_rowHeight * 0.36, 8.5, 11.5);
        Point center = IsGridMode
            ? new Point(itemRect.Right - radius - 8, itemRect.Top + radius + 8)
            : new Point(itemRect.Left + 14 + radius, itemRect.Top + itemRect.Height / 2.0);

        var trackBg = new SolidColorBrush(Color.FromArgb(215, 12, 17, 24));
        var trackPen = new Pen(new SolidColorBrush(Color.FromArgb(80, accentColor.R, accentColor.G, accentColor.B)), 2.2);
        context.DrawEllipse(IsGridMode ? trackBg : null, trackPen, center, radius, radius);

        double clamped = Math.Clamp(progress, 0.0, 0.999);
        double startRad = -Math.PI / 2.0;
        double endRad = startRad + clamped * Math.PI * 2.0;
        var startPt = new Point(center.X + Math.Cos(startRad) * radius, center.Y + Math.Sin(startRad) * radius);
        var endPt = new Point(center.X + Math.Cos(endRad) * radius, center.Y + Math.Sin(endRad) * radius);

        var geom = new StreamGeometry();
        using (var gc = geom.Open())
        {
            gc.BeginFigure(startPt, isFilled: false);
            gc.ArcTo(endPt, new Size(radius, radius), 0, clamped > 0.5, SweepDirection.Clockwise);
        }
        var arcPen = new Pen(new SolidColorBrush(accentColor), 2.4, lineCap: PenLineCap.Round);
        context.DrawGeometry(null, arcPen, geom);
    }

    private void EnsureSpringLoadTimer()
    {
        if (_springLoadTimer is not null) return;
        _springLoadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _springLoadTimer.Tick += (_, _) =>
        {
            if (!_dragOverActive || !_springLoad.IsArmed)
            {
                _springLoadTimer.Stop();
                return;
            }
            var tick = _springLoad.Poll(Environment.TickCount64);
            if (tick.ShouldOpenNow && !string.IsNullOrEmpty(tick.TargetPath))
            {
                string path = tick.TargetPath;
                ResetSpringLoad();
                InvalidateVisual();
                SpringLoadRequested?.Invoke(path);
                return;
            }
            if (Math.Abs(tick.Progress - _springProgress) > 0.005)
            {
                _springProgress = tick.Progress;
                InvalidateVisual();
            }
        };
    }

    private void ResetSpringLoad()
    {
        _springLoad.Reset();
        _springLoadTimer?.Stop();
        _springTargetIndex = -1;
        _springProgress = 0;
    }

    private async Task BeginDragAsync(PointerEventArgs triggerEvent, bool isRightButton)
    {
        if (_dragInProgress || string.IsNullOrWhiteSpace(CurrentDirectory))
            return;

        var names = GetSelectedNames();
        if (names.Count == 0) return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider is not { } provider)
            return;

        _dragInProgress = true;
        DragDropEffects dropResult = DragDropEffects.None;
        bool droppedInternally = false;
        try
        {
            var fullPaths = new List<string>(names.Count);
            var storageItems = new List<IStorageItem>(names.Count);
            foreach (var name in names)
            {
                string full = Path.Combine(CurrentDirectory, name);
                IStorageItem? item = Directory.Exists(full)
                    ? await provider.TryGetFolderFromPathAsync(full)
                    : await provider.TryGetFileFromPathAsync(full);
                if (item is not null)
                {
                    fullPaths.Add(full);
                    storageItems.Add(item);
                }
            }

            if (storageItems.Count == 0)
                return;

            InternalDragSession.Begin(fullPaths, CurrentDirectory, isRightButton, isCopyOnly: false);
            var pathsCopy = fullPaths;
            bool darkSnapshot = _isDark;
            Dispatcher.UIThread.Post(() =>
            {
                if (InternalDragSession.IsActive)
                    DragCursorOverlay.Begin(pathsCopy, darkSnapshot, isRightButton);
            }, DispatcherPriority.Input);
            var data = new DataObject();
            data.Set(DataFormats.Files, storageItems);
            dropResult = await DragDrop.DoDragDrop(triggerEvent, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            droppedInternally = InternalDragSession.WasDroppedInternally;
        }
        catch
        {
            // Ignore cancelled or rejected drags
        }
        finally
        {
            InternalDragSession.End();
            DragCursorOverlay.End();
            _dragInProgress = false;
            _dragCandidate = false;
            _rightDragCandidate = false;
            _pendingRightClick = false;
            _dragCandidateIndex = -1;
            if (OperatingSystem.IsWindows())
                Win32DragDropHelper.SweepOrphanedDragImages();
        }

        if (dropResult == DragDropEffects.Move && !droppedInternally)
            ExternalMoveCompleted?.Invoke();
    }

    private IReadOnlyList<string> ExtractDragSources(DragEventArgs e)
    {
        if (InternalDragSession.IsActive && InternalDragSession.Sources.Count > 0)
            return InternalDragSession.Sources;

        if (_externalDragSources is not null)
            return _externalDragSources;

        var files = e.Data.GetFiles();
        if (files is null) return [];

        var paths = new List<string>();
        foreach (var item in files)
        {
            string? local = item.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(local))
                paths.Add(local);
        }
        _externalDragSources = paths;
        return paths;
    }

    private static DragDropAllowedEffects ToAllowedEffects(DragDropEffects fx)
    {
        if (fx == DragDropEffects.None)
            return DragDropAllowedEffects.Copy | DragDropAllowedEffects.Move | DragDropAllowedEffects.Link;

        DragDropAllowedEffects allowed = DragDropAllowedEffects.None;
        if (fx.HasFlag(DragDropEffects.Copy)) allowed |= DragDropAllowedEffects.Copy;
        if (fx.HasFlag(DragDropEffects.Move)) allowed |= DragDropAllowedEffects.Move;
        if (fx.HasFlag(DragDropEffects.Link)) allowed |= DragDropAllowedEffects.Link;
        return allowed == DragDropAllowedEffects.None
            ? DragDropAllowedEffects.Copy | DragDropAllowedEffects.Move | DragDropAllowedEffects.Link
            : allowed;
    }

    private static DragDropEffects ToAvaloniaEffect(DragDropAllowedEffects action) => action switch
    {
        DragDropAllowedEffects.Copy => DragDropEffects.Copy,
        DragDropAllowedEffects.Move => DragDropEffects.Move,
        DragDropAllowedEffects.Link => DragDropEffects.Link,
        _ => DragDropEffects.None,
    };

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        _externalDragSources = null;
        _dragOverWasRightButton = InternalDragSession.IsRightButton
            || (OperatingSystem.IsWindows() && Win32DragDropHelper.IsLogicalRightMouseButtonDown());
        OnDragOver(sender, e);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (!e.Data.Contains(DataFormats.Files) || string.IsNullOrWhiteSpace(CurrentDirectory))
        {
            e.DragEffects = DragDropEffects.None;
            ResetDragOverVisuals();
            return;
        }

        if (InternalDragSession.IsRightButton || (OperatingSystem.IsWindows() && Win32DragDropHelper.IsLogicalRightMouseButtonDown()))
            _dragOverWasRightButton = true;

        var pt = e.GetPosition(this);
        double topEdge = IsGridMode || IsListMode ? 28 : HeaderHeight + 24;
        if (pt.Y >= 0 && pt.Y < topEdge)
            ScrollOffset -= 14;
        else if (pt.Y > Bounds.Height - 28 && pt.Y <= Bounds.Height)
            ScrollOffset += 14;

        var sources = ExtractDragSources(e);
        if (sources.Count == 0)
        {
            e.DragEffects = DragDropEffects.None;
            ResetDragOverVisuals();
            return;
        }

        int hit = HitTestItemIndex(pt);
        int nextTarget = -1;
        string? subfolderName = null;
        if (hit >= 0 && hit < _catalog.VisibleCount)
        {
            ref readonly var ve = ref _catalog.GetVisibleEntry(hit);
            if (ve.IsDirectory)
            {
                nextTarget = hit;
                subfolderName = _catalog.GetNameString(in ve);
            }
        }

        string destDir = subfolderName is not null ? Path.Combine(CurrentDirectory, subfolderName) : CurrentDirectory;
        string targetLabel = subfolderName ?? Path.GetFileName(CurrentDirectory.TrimEnd('\\', '/'));
        if (string.IsNullOrEmpty(targetLabel)) targetLabel = CurrentDirectory;

        bool copyOnly = InternalDragSession.IsActive && InternalDragSession.IsCopyOnly;
        var allowed = (InternalDragSession.IsActive && !copyOnly)
            ? (DragDropAllowedEffects.Copy | DragDropAllowedEffects.Move | DragDropAllowedEffects.Link)
            : ToAllowedEffects(e.DragEffects);
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        DragDropAllowedEffects resolved;
        string? badge;
        if (_dragOverWasRightButton)
        {
            if (DragDropPolicy.IsInvalidDrop(sources, destDir, DragDropAllowedEffects.Copy))
            {
                e.DragEffects = DragDropEffects.None;
                ResetDragOverVisuals();
                return;
            }
            bool sameParent = DragDropPolicy.AreAllInSameParent(sources, destDir);
            resolved = sameParent
                ? DragDropAllowedEffects.Copy
                : DragDropPolicy.ResolveLeftDragAction(sources, destDir, false, false, false, PlainDragMode, copyOnly, allowed);
            if (resolved == DragDropAllowedEffects.None && (allowed & DragDropAllowedEffects.Copy) != 0)
                resolved = DragDropAllowedEffects.Copy;
            string defVerb = resolved == DragDropAllowedEffects.Move ? "Move" : "Copy";
            badge = $"Drop menu ({defVerb}) → {targetLabel}";
        }
        else
        {
            resolved = DragDropPolicy.ResolveLeftDragAction(sources, destDir, ctrl, shift, alt, PlainDragMode, copyOnly, allowed);
            if (resolved == DragDropAllowedEffects.None || DragDropPolicy.IsInvalidDrop(sources, destDir, resolved))
            {
                e.DragEffects = DragDropEffects.None;
                ResetDragOverVisuals();
                return;
            }
            string verb = resolved switch
            {
                DragDropAllowedEffects.Copy => "Copy",
                DragDropAllowedEffects.Move => "Move",
                DragDropAllowedEffects.Link => "Create shortcut",
                _ => "Drop",
            };
            string countLabel = sources.Count == 1 ? "item" : $"{sources.Count} items";
            badge = $"{verb} {countLabel} → {targetLabel}";
        }

        bool dirty = !_dragOverActive || nextTarget != _dropTargetIndex || _dragOverAction != resolved || _dragOverBadgeText != badge;
        _dragOverActive = true;
        _dropTargetIndex = nextTarget;
        _dragOverAction = resolved;
        _dragOverBadgeText = badge;

        if (nextTarget >= 0 && subfolderName is not null)
        {
            var springTick = _springLoad.UpdateHover(
                nextTarget,
                destDir,
                pt.X,
                pt.Y,
                Environment.TickCount64,
                sources,
                SpringLoadedFoldersEnabled);
            if (springTick.ShouldOpenNow && !string.IsNullOrEmpty(springTick.TargetPath))
            {
                string openPath = springTick.TargetPath;
                ResetSpringLoad();
                InvalidateVisual();
                SpringLoadRequested?.Invoke(openPath);
                e.DragEffects = ToAvaloniaEffect(resolved);
                e.Handled = true;
                return;
            }
            if (springTick.IsArmed)
            {
                if (_springTargetIndex != springTick.TargetIndex || Math.Abs(_springProgress - springTick.Progress) > 0.005)
                    dirty = true;
                _springTargetIndex = springTick.TargetIndex;
                _springProgress = springTick.Progress;
                EnsureSpringLoadTimer();
                if (!_springLoadTimer!.IsEnabled)
                    _springLoadTimer.Start();
            }
            else if (_springTargetIndex != -1 || _springProgress > 0)
            {
                ResetSpringLoad();
                dirty = true;
            }
        }
        else if (_springTargetIndex != -1 || _springProgress > 0 || _springLoad.IsArmed)
        {
            ResetSpringLoad();
            dirty = true;
        }

        if (dirty) InvalidateVisual();

        DragCursorOverlay.UpdateAction(resolved, _dragOverWasRightButton);
        e.DragEffects = ToAvaloniaEffect(resolved);
        e.Handled = true;
    }

    private void ResetDragOverVisuals()
    {
        DragCursorOverlay.UpdateAction(DragDropAllowedEffects.None, _dragOverWasRightButton);
        bool hadSpring = _springTargetIndex != -1 || _springProgress > 0 || _springLoad.IsArmed;
        ResetSpringLoad();
        if (_dragOverActive || _dropTargetIndex != -1 || _dragOverBadgeText is not null || hadSpring)
        {
            _dragOverActive = false;
            _dropTargetIndex = -1;
            _dragOverAction = DragDropAllowedEffects.None;
            _dragOverBadgeText = null;
            InvalidateVisual();
        }
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        _externalDragSources = null;
        _dragOverWasRightButton = false;
        ResetDragOverVisuals();
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        bool isRightDrag = _dragOverWasRightButton || InternalDragSession.IsRightButton;
        bool copyOnly = InternalDragSession.IsActive && InternalDragSession.IsCopyOnly;
        int targetIdx = _dropTargetIndex;
        var allowed = (InternalDragSession.IsActive && !copyOnly)
            ? (DragDropAllowedEffects.Copy | DragDropAllowedEffects.Move | DragDropAllowedEffects.Link)
            : ToAllowedEffects(e.DragEffects);
        var sources = ExtractDragSources(e).ToList();
        var pt = e.GetPosition(this);

        _externalDragSources = null;
        _dragOverWasRightButton = false;
        ResetDragOverVisuals();

        if (sources.Count == 0 || string.IsNullOrWhiteSpace(CurrentDirectory))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        string? subfolderName = null;
        if (targetIdx >= 0 && targetIdx < _catalog.VisibleCount)
        {
            ref readonly var ve = ref _catalog.GetVisibleEntry(targetIdx);
            if (ve.IsDirectory)
                subfolderName = _catalog.GetNameString(in ve);
        }

        string destDir = subfolderName is not null ? Path.Combine(CurrentDirectory, subfolderName) : CurrentDirectory;
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        if (InternalDragSession.IsActive)
            InternalDragSession.MarkDroppedInternally();

        bool sameParent = DragDropPolicy.AreAllInSameParent(sources, destDir);
        var resolved = isRightDrag
            ? (sameParent
                ? DragDropAllowedEffects.Copy
                : DragDropPolicy.ResolveLeftDragAction(sources, destDir, false, false, false, PlainDragMode, copyOnly, allowed))
            : DragDropPolicy.ResolveLeftDragAction(sources, destDir, ctrl, shift, alt, PlainDragMode, copyOnly, allowed);

        if (isRightDrag)
        {
            if (resolved == DragDropAllowedEffects.None && (allowed & DragDropAllowedEffects.Copy) != 0)
                resolved = DragDropAllowedEffects.Copy;
            // Return None so external sources (e.g. Windows Explorer) do NOT delete files before the user picks from the menu
            e.DragEffects = DragDropEffects.None;
            FilesDropped?.Invoke(new FileDropRequest(sources, subfolderName, resolved, allowed, IsRightDrag: true, copyOnly, pt));
            e.Handled = true;
            return;
        }

        if (resolved == DragDropAllowedEffects.None || DragDropPolicy.IsInvalidDrop(sources, destDir, resolved))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        // Report Copy/Link to external drag sources because SharpExplorer executes the Move/Copy/Link directly
        e.DragEffects = resolved == DragDropAllowedEffects.Link ? DragDropEffects.Link : DragDropEffects.Copy;
        FilesDropped?.Invoke(new FileDropRequest(sources, subfolderName, resolved, allowed, IsRightDrag: false, copyOnly, pt));
        e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        CancelSlowRename();
        HoverChanged?.Invoke(-1, default);
        if (IsGridMode && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (_gridThumbnailSize == ThumbnailSize.Large)
            {
                if (e.Delta.Y > 0)
                {
                    LargeThumbnailScale = Math.Round(_largeThumbnailScale + 0.25, 2);
                }
                else if (_largeThumbnailScale > 1.01)
                {
                    LargeThumbnailScale = Math.Round(_largeThumbnailScale - 0.25, 2);
                }
                else
                {
                    GridThumbnailSize = ThumbnailSize.Medium;
                }
            }
            else
            {
                int cur = (int)_gridThumbnailSize + (e.Delta.Y > 0 ? 1 : -1);
                GridThumbnailSize = (ThumbnailSize)Math.Clamp(cur, 0, 2);
            }
            e.Handled = true;
            return;
        }
        double step = IsGridMode ? GetGridMetrics(Bounds.Width).TileH * 0.65 : _rowHeight * 3;
        ScrollOffset -= e.Delta.Y * step;
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        CancelSlowRename();
        HoverChanged?.Invoke(-1, default);
        int count = TotalDisplayRows;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.A && count > 0)
        {
            SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            int step = IsGridMode ? Math.Max(1, GetGridMetrics(Bounds.Width).Cols) : 1;
            int next = _selectedIndex < 0 ? 0
                : (IsGrouped ? _groupMap.StepVisibleItem(_selectedIndex, step, count)
                    : Math.Min(Math.Max(0, count - 1), _selectedIndex + step));
            if (shift) SelectIndexWithModifiers(next, ctrlHeld: false, shiftHeld: true);
            else SelectIndex(next);
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            int step = IsGridMode ? Math.Max(1, GetGridMetrics(Bounds.Width).Cols) : 1;
            int next = _selectedIndex < 0 ? 0
                : (IsGrouped ? _groupMap.StepVisibleItem(_selectedIndex, -step, count)
                    : Math.Max(0, _selectedIndex - step));
            if (shift) SelectIndexWithModifiers(next, ctrlHeld: false, shiftHeld: true);
            else SelectIndex(next);
            e.Handled = true;
        }
        else if (e.Key == Key.Right && (IsGridMode || IsListMode) && count > 0)
        {
            int next = _selectedIndex < 0 ? 0 : Math.Min(count - 1, _selectedIndex + 1);
            if (shift) SelectIndexWithModifiers(next, ctrlHeld: false, shiftHeld: true);
            else SelectIndex(next);
            e.Handled = true;
        }
        else if (e.Key == Key.Left && (IsGridMode || IsListMode) && count > 0)
        {
            int next = _selectedIndex < 0 ? 0 : Math.Max(0, _selectedIndex - 1);
            if (shift) SelectIndexWithModifiers(next, ctrlHeld: false, shiftHeld: true);
            else SelectIndex(next);
            e.Handled = true;
        }
        else if (e.Key == Key.Home && count > 0)
        {
            SelectIndex(0);
            e.Handled = true;
        }
        else if (e.Key == Key.End && count > 0)
        {
            SelectIndex(count - 1);
            e.Handled = true;
        }
        else if (e.Key == Key.PageDown && count > 0)
        {
            int step = Math.Max(1, (int)(GetViewportHeight() / _rowHeight));
            SelectIndex(Math.Max(0, _selectedIndex) + step);
            e.Handled = true;
        }
        else if (e.Key == Key.PageUp && count > 0)
        {
            int step = Math.Max(1, (int)(GetViewportHeight() / _rowHeight));
            SelectIndex(Math.Max(0, _selectedIndex) - step);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _selectedIndex >= 0 && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            ItemActivated?.Invoke(_selectedIndex);
            e.Handled = true;
        }
        else if (e.Key == Key.Back)
        {
            NavigateUpRequested?.Invoke();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ResetTypeAhead();
        }
        else if (e.Key == Key.Apps || (e.Key == Key.F10 && e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
        {
            ContextMenuRequested?.Invoke(_selectedIndex, new Point(-1, -1));
            e.Handled = true;
        }
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (string.IsNullOrEmpty(e.Text) || _catalog.VisibleCount == 0)
            return;

        for (int i = 0; i < e.Text.Length; i++)
        {
            if (char.IsControl(e.Text[i]))
                return;
        }

        long now = Environment.TickCount64;
        if (now - _typeAheadLastTickMs > TypeAheadTimeoutMs)
            _typeAheadBuffer = "";

        // Let bare Spacebar trigger Quick Preview instead of starting a type-ahead query
        if (_typeAheadBuffer.Length == 0 && e.Text == " ")
            return;

        HoverChanged?.Invoke(-1, default);
        _typeAheadLastTickMs = now;

        string candidate = _typeAheadBuffer + e.Text;
        int hit;
        if (candidate.Length == 1)
        {
            int start = _selectedIndex >= 0 ? _selectedIndex + 1 : 0;
            hit = _catalog.FindPrefixMatch(candidate.AsSpan(), start);
        }
        else
        {
            int start = Math.Max(0, _selectedIndex);
            hit = _catalog.FindPrefixMatch(candidate.AsSpan(), start);

            // Repeated single-letter press (e.g. R, R, R) cycles through items starting with R when no "RR*" match exists
            if (hit < 0 && e.Text.Length == 1)
            {
                char targetChar = char.ToUpperInvariant(e.Text[0]);
                bool allSame = true;
                for (int i = 0; i < candidate.Length; i++)
                {
                    if (char.ToUpperInvariant(candidate[i]) != targetChar)
                    {
                        allSame = false;
                        break;
                    }
                }
                if (allSame)
                {
                    candidate = e.Text;
                    int nextStart = _selectedIndex >= 0 ? _selectedIndex + 1 : 0;
                    hit = _catalog.FindPrefixMatch(candidate.AsSpan(), nextStart);
                }
            }
        }

        _typeAheadBuffer = candidate;
        if (hit >= 0)
        {
            SelectIndex(hit, ensureVisible: true);
            TypeAheadChanged?.Invoke(_typeAheadBuffer);
        }
        e.Handled = true;
    }
}
