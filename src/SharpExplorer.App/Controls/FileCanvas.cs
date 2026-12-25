using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using SharpExplorer.Core.Listing;
using SharpExplorer.Core.Model;
using SharpExplorer.Core.Operations;
using SharpExplorer.Core.Settings;
using SharpExplorer.Core.Utilities;
using SortKey = SharpExplorer.Core.Listing.SortKey;

namespace SharpExplorer.App.Controls;

public readonly record struct OverlayRow(string Name, bool IsDirectory, string Subtitle, PendingItemMarker Marker);

/// <summary>
/// Custom virtualized GPU-drawn file list control using Avalonia's Skia `DrawingContext`.
/// Renders only visible rows with zero per-frame retained visual-tree elements.
/// </summary>
public sealed class FileCanvas : Control
{
    public const double HeaderHeight = 30.0;

    private FolderCatalog _catalog = new();
    private SortSpec _sortSpec = new();
    private IReadOnlyList<OverlayRow> _queuedArrivals = [];
    private Dictionary<string, PendingItemMarker> _nameMarkers = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, GitFileStatus>? _gitStatuses;

    private int _selectedIndex = -1;
    private int _hoverIndex = -1;
    private double _scrollOffset;
    private double _rowHeight = 28.0;
    private bool _isDark = true;
    private Color? _accentOverride;
    private Color? _selectionBgOverride;
    private ViewMode _viewMode = ViewMode.Details;
    private GroupByMode _groupBy = GroupByMode.None;
    private List<GroupHeader> _groups = [];

    private double _colTypeWidth = 110;
    private double _colSizeWidth = 100;
    private double _colModifiedWidth = 152;

    private readonly Typeface _typeface = new("Segoe UI");
    private readonly Typeface _typefaceBold = new("Segoe UI", FontStyle.Normal, FontWeight.SemiBold);
    private readonly Typeface _mono = new("Consolas");

    public event Action<int>? SelectionChanged;
    public event Action<int>? ItemActivated;
    public event Action<SortKey, bool>? ColumnHeaderClicked;
    public event Action? NavigateUpRequested;
    public event Action<double, double, double>? ScrollStateChanged; // offset, viewport, extent

    public FileCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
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
        set { _viewMode = value; InvalidateVisual(); }
    }

    public GroupByMode GroupBy
    {
        get => _groupBy;
        set
        {
            _groupBy = value;
            _groups = _groupBy == GroupByMode.None ? [] : _catalog.ComputeGroups(_groupBy);
            InvalidateVisual();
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

        if (_selectedIndex >= TotalDisplayRows)
            _selectedIndex = TotalDisplayRows - 1;

        ScrollOffset = _scrollOffset; // clamp & notify
        InvalidateVisual();
    }

    public void SelectIndex(int index, bool ensureVisible = true)
    {
        int count = TotalDisplayRows;
        _selectedIndex = count == 0 ? -1 : Math.Clamp(index, 0, count - 1);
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

    public double GetExtentHeight() => TotalDisplayRows * _rowHeight;
    public double GetViewportHeight() => Math.Max(0, Bounds.Height - HeaderHeight);

    private void EnsureVisible(int index)
    {
        double top = index * _rowHeight;
        double bottom = top + _rowHeight;
        double vp = GetViewportHeight();
        if (top < _scrollOffset)
            ScrollOffset = top;
        else if (bottom > _scrollOffset + vp)
            ScrollOffset = bottom - vp;
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(0, 0, Bounds.Width, Bounds.Height);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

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
        var folderBrush = new SolidColorBrush(folderColor);
        var fileBrush = new SolidColorBrush(fileColor);
        var dangerBrush = new SolidColorBrush(dangerColor);
        var queuedBrush = new SolidColorBrush(Color.FromArgb(145, text.R, text.G, text.B));

        context.FillRectangle(bgBrush, bounds);

        // Column X boundaries (responsive for narrow Dual Pane mode)
        double w = bounds.Width;
        bool compact = w < 580;
        double modW = compact ? 118 : _colModifiedWidth;
        double sizeW = compact ? 76 : _colSizeWidth;
        double typeW = compact ? 0 : _colTypeWidth;
        double xMod = Math.Max(180, w - modW - 10);
        double xSize = Math.Max(120, xMod - sizeW);
        double xType = Math.Max(80, xSize - typeW);

        // Grid Tiles View Mode
        if (_viewMode is ViewMode.GridTiles or ViewMode.GridCards or ViewMode.GridPhotos)
        {
            RenderGridMode(context, bounds, bgBrush, cardBrush: headerBrush, borderPen, textBrush, mutedBrush, accentBrush, selBrush, hoverBrush, deleteBrush, arrivingBrush, folderBrush, fileBrush, dangerBrush, queuedBrush);
            return;
        }

        // Header bar
        context.FillRectangle(headerBrush, new Rect(0, 0, w, HeaderHeight));
        context.DrawLine(borderPen, new Point(0, HeaderHeight - 0.5), new Point(w, HeaderHeight - 0.5));

        DrawHeaderText(context, "Name", 34, SortKey.Name, textBrush, accentBrush, mutedBrush);
        if (!compact) DrawHeaderText(context, "Type", xType + 8, SortKey.Type, textBrush, accentBrush, mutedBrush);
        DrawHeaderText(context, "Size", xSize + 8, SortKey.Size, textBrush, accentBrush, mutedBrush);
        DrawHeaderText(context, "Modified", xMod + 8, SortKey.Modified, textBrush, accentBrush, mutedBrush);

        // Virtualized row window
        double vp = GetViewportHeight();
        int totalRows = TotalDisplayRows;
        int firstRow = Math.Max(0, (int)(_scrollOffset / _rowHeight));
        int lastRow = Math.Min(totalRows - 1, (int)((_scrollOffset + vp) / _rowHeight) + 1);

        using (context.PushClip(new Rect(0, HeaderHeight, w, vp)))
        {
            for (int r = firstRow; r <= lastRow; r++)
            {
                double y = HeaderHeight + r * _rowHeight - _scrollOffset;
                var rowRect = new Rect(0, y, w, _rowHeight);

                if (r < _catalog.VisibleCount)
                {
                    ref readonly var entry = ref _catalog.GetVisibleEntry(r);
                    string name = _catalog.GetNameString(in entry);
                    _nameMarkers.TryGetValue(name, out var marker);

                    // Row background
                    if (r == _selectedIndex)
                        context.FillRectangle(selBrush, rowRect);
                    else if (marker == PendingItemMarker.QueuedDelete)
                        context.FillRectangle(deleteBrush, rowRect);
                    else if (marker == PendingItemMarker.Arriving)
                        context.FillRectangle(arrivingBrush, rowRect);
                    else if (r == _hoverIndex)
                        context.FillRectangle(hoverBrush, rowRect);
                    else if ((r & 1) == 1)
                        context.FillRectangle(altBrush, rowRect);

                    if (r == _selectedIndex)
                        context.FillRectangle(accentBrush, new Rect(0, y + 3, 3, _rowHeight - 6));

                    double cy = y + _rowHeight / 2.0;

                    // Icon glyph (folder / file / clock for queued delete)
                    if (marker == PendingItemMarker.QueuedDelete)
                        DrawClockIcon(context, 16, cy, dangerBrush);
                    else if (marker == PendingItemMarker.QueuedArrival)
                        DrawClockIcon(context, 16, cy, mutedBrush);
                    else if (entry.IsDirectory)
                        DrawFolderIcon(context, 10, cy - 5.5, folderBrush);
                    else
                        DrawFileIcon(context, 12, cy - 6, fileBrush, borderPen);

                    var nameBrush = marker == PendingItemMarker.QueuedArrival ? queuedBrush : textBrush;
                    var typeStr = entry.IsDirectory
                        ? "Folder"
                        : (entry.ExtensionId == 0 ? "File" : _catalog.Extensions.GetExtension(entry.ExtensionId).ToUpperInvariant() + " File");
                    var sizeStr = entry.IsDirectory ? "—" : DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, entry.Size));
                    var modStr = marker == PendingItemMarker.QueuedDelete
                        ? "Queued delete"
                        : (entry.ModifiedUtcTicks > 0
                            ? new DateTime(entry.ModifiedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                            : "—");

                    GitFileStatus gitStatus = GitFileStatus.Clean;
                    bool hasGitBadge = _gitStatuses is not null
                        && _gitStatuses.TryGetValue(name, out gitStatus)
                        && gitStatus != GitFileStatus.Clean;
                    double nameColRight = compact ? xSize : xType;
                    double maxNameW = Math.Max(40, nameColRight - 40 - (hasGitBadge ? 28 : 0));
                    DrawCellText(context, name, 34, y, maxNameW, nameBrush, entry.IsDirectory ? _typefaceBold : _typeface);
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
                        context.DrawRectangle(new SolidColorBrush(Color.Parse(bgHex)), null, pillRect, 4, 4);
                        var ft = new FormattedText(glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typefaceBold, 10.5, new SolidColorBrush(Color.Parse(fgHex)));
                        context.DrawText(ft, new Point(pillRect.X + (pillRect.Width - ft.Width) / 2.0, pillRect.Y + (pillRect.Height - ft.Height) / 2.0));
                    }
                    if (!compact) DrawCellText(context, typeStr, xType + 8, y, typeW - 12, mutedBrush, _typeface);
                    DrawCellText(context, sizeStr, xSize + 8, y, sizeW - 10, mutedBrush, _mono);
                    DrawCellText(context, modStr, xMod + 8, y, modW - 8,
                        marker == PendingItemMarker.QueuedDelete ? dangerBrush : mutedBrush, _typeface);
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
                    DrawClockIcon(context, 16, cy, ghost.Marker == PendingItemMarker.Arriving ? accentBrush : mutedBrush);

                    var labelBrush = ghost.Marker == PendingItemMarker.Arriving ? accentBrush : queuedBrush;
                    DrawCellText(context, ghost.Name, 34, y, Math.Max(40, (compact ? xSize : xType) - 40), labelBrush, _typeface);
                    if (!compact) DrawCellText(context, ghost.Subtitle, xType + 8, y, typeW - 12, labelBrush, _typeface);
                    DrawCellText(context, "—", xSize + 8, y, sizeW - 10, mutedBrush, _mono);
                    DrawCellText(context, ghost.Marker == PendingItemMarker.QueuedArrival ? "Waiting in queue" : "In progress",
                        xMod + 8, y, modW - 8, labelBrush, _typeface);
                }
            }
        }

        if (totalRows == 0)
        {
            var empty = new FormattedText("This folder is empty.", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 13, mutedBrush);
            context.DrawText(empty, new Point((w - empty.Width) / 2.0, HeaderHeight + 48));
        }
    }

    private void RenderGridMode(
        DrawingContext context, Rect bounds, IBrush bgBrush, IBrush cardBrush, Pen borderPen,
        IBrush textBrush, IBrush mutedBrush, IBrush accentBrush, IBrush selBrush, IBrush hoverBrush,
        IBrush deleteBrush, IBrush arrivingBrush, IBrush folderBrush, IBrush fileBrush, IBrush dangerBrush, IBrush queuedBrush)
    {
        context.FillRectangle(bgBrush, bounds);
        double pad = 16;
        double gap = 12;
        double tileW = _viewMode == ViewMode.GridPhotos ? 196 : 168;
        double tileH = _viewMode == ViewMode.GridPhotos ? 128 : 112;
        int cols = Math.Max(1, (int)((bounds.Width - pad * 2 + gap) / (tileW + gap)));

        int total = TotalDisplayRows;
        for (int i = 0; i < total; i++)
        {
            int col = i % cols;
            int row = i / cols;
            double x = pad + col * (tileW + gap);
            double y = pad + row * (tileH + gap) - _scrollOffset;
            if (y + tileH < 0 || y > bounds.Height) continue;

            var rect = new Rect(x, y, tileW, tileH);
            if (i < _catalog.VisibleCount)
            {
                ref readonly var entry = ref _catalog.GetVisibleEntry(i);
                string name = _catalog.GetNameString(in entry);
                _nameMarkers.TryGetValue(name, out var marker);

                IBrush fill = i == _selectedIndex ? selBrush
                    : marker == PendingItemMarker.QueuedDelete ? deleteBrush
                    : marker == PendingItemMarker.Arriving ? arrivingBrush
                    : i == _hoverIndex ? hoverBrush : cardBrush;

                context.DrawRectangle(fill, i == _selectedIndex ? new Pen(accentBrush, 1.5) : borderPen, rect, 8, 8);
                double cx = x + tileW / 2.0;
                if (marker == PendingItemMarker.QueuedDelete)
                    DrawClockIcon(context, cx, y + 36, dangerBrush);
                else if (entry.IsDirectory)
                    DrawFolderIcon(context, cx - 10, y + 28, folderBrush);
                else
                    DrawFileIcon(context, cx - 6, y + 28, fileBrush, borderPen);

                var ft = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, entry.IsDirectory ? _typefaceBold : _typeface, 12, textBrush)
                {
                    MaxTextWidth = tileW - 18,
                    MaxLineCount = 2,
                    Trimming = TextTrimming.CharacterEllipsis,
                    TextAlignment = TextAlignment.Center
                };
                context.DrawText(ft, new Point(x + 9, y + 60));

                string sub = marker == PendingItemMarker.QueuedDelete ? "Queued delete"
                    : entry.IsDirectory ? "Folder"
                    : DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, entry.Size));
                var sft = new FormattedText(sub, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 10.5, marker == PendingItemMarker.QueuedDelete ? dangerBrush : mutedBrush);
                context.DrawText(sft, new Point(x + (tileW - sft.Width) / 2.0, y + tileH - 22));
            }
            else
            {
                var ghost = _queuedArrivals[i - _catalog.VisibleCount];
                context.DrawRectangle(ghost.Marker == PendingItemMarker.Arriving ? arrivingBrush : cardBrush, borderPen, rect, 8, 8);
                DrawClockIcon(context, x + tileW / 2.0, y + 36, ghost.Marker == PendingItemMarker.Arriving ? accentBrush : mutedBrush);
                var ft = new FormattedText(ghost.Name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 12, ghost.Marker == PendingItemMarker.Arriving ? accentBrush : queuedBrush)
                {
                    MaxTextWidth = tileW - 18,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis
                };
                context.DrawText(ft, new Point(x + (tileW - ft.Width) / 2.0, y + 62));
                var sft = new FormattedText(ghost.Subtitle, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 10.5, mutedBrush);
                context.DrawText(sft, new Point(x + (tileW - sft.Width) / 2.0, y + tileH - 22));
            }
        }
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

    private static void DrawFolderIcon(DrawingContext ctx, double x, double y, IBrush fill)
    {
        ctx.DrawRectangle(fill, null, new Rect(x, y, 6.5, 3), 1, 1);
        ctx.DrawRectangle(fill, null, new Rect(x, y + 2, 15, 10), 1.8, 1.8);
    }

    private static void DrawFileIcon(DrawingContext ctx, double x, double y, IBrush accent, Pen borderPen)
    {
        var rect = new Rect(x, y, 11, 13);
        ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, 124, 165, 214)), borderPen, rect, 1.5, 1.5);
        ctx.DrawLine(new Pen(accent, 1.2), new Point(x + 2.5, y + 5), new Point(x + 8.5, y + 5));
        ctx.DrawLine(new Pen(accent, 1.2), new Point(x + 2.5, y + 8), new Point(x + 7.5, y + 8));
    }

    private static void DrawClockIcon(DrawingContext ctx, double cx, double cy, IBrush brush)
    {
        var pen = new Pen(brush, 1.4);
        ctx.DrawEllipse(null, pen, new Point(cx, cy), 6, 6);
        ctx.DrawLine(pen, new Point(cx, cy), new Point(cx, cy - 3.2));
        ctx.DrawLine(pen, new Point(cx, cy), new Point(cx + 2.5, cy + 1.2));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pt = e.GetPosition(this);
        int next = pt.Y < HeaderHeight ? -1 : (int)((pt.Y - HeaderHeight + _scrollOffset) / _rowHeight);
        if (next >= TotalDisplayRows) next = -1;
        if (next != _hoverIndex)
        {
            _hoverIndex = next;
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hoverIndex != -1)
        {
            _hoverIndex = -1;
            InvalidateVisual();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var pt = e.GetPosition(this);

        if (pt.Y < HeaderHeight)
        {
            double w = Bounds.Width;
            double xMod = Math.Max(220, w - _colModifiedWidth - 12);
            double xSize = Math.Max(160, xMod - _colSizeWidth);
            double xType = Math.Max(100, xSize - _colTypeWidth);

            SortKey key = pt.X >= xMod ? SortKey.Modified
                : pt.X >= xSize ? SortKey.Size
                : pt.X >= xType ? SortKey.Type
                : SortKey.Name;
            ColumnHeaderClicked?.Invoke(key, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            return;
        }

        int idx = (int)((pt.Y - HeaderHeight + _scrollOffset) / _rowHeight);
        if (idx >= 0 && idx < TotalDisplayRows)
        {
            SelectIndex(idx, ensureVisible: false);
            if (e.ClickCount >= 2)
                ItemActivated?.Invoke(idx);
        }
        else
        {
            SelectIndex(-1, ensureVisible: false);
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        ScrollOffset -= e.Delta.Y * _rowHeight * 3;
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int count = TotalDisplayRows;
        if (e.Key == Key.Down)
        {
            SelectIndex(_selectedIndex < 0 ? 0 : _selectedIndex + 1);
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            SelectIndex(_selectedIndex < 0 ? 0 : _selectedIndex - 1);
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
        else if (e.Key == Key.Enter && _selectedIndex >= 0)
        {
            ItemActivated?.Invoke(_selectedIndex);
            e.Handled = true;
        }
        else if (e.Key == Key.Back)
        {
            NavigateUpRequested?.Invoke();
            e.Handled = true;
        }
    }
}
