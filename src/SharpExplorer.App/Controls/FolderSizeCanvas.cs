using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using SharpExplorer.Core.Model;
using SharpExplorer.Core.Utilities;

namespace SharpExplorer.App.Controls;

/// <summary>
/// Virtualized GPU-drawn analyzer canvas displaying live folder sizes,
/// proportional warm-gold bars, hourglass icons for scanning subtrees, access-denied warnings,
/// and `% of Parent` progress bars.
/// </summary>
public sealed class FolderSizeCanvas : Control
{
    public const double HeaderHeight = 30.0;
    public const double RowHeight = 28.0;

    private readonly Typeface _typeface = new("Segoe UI");
    private readonly Typeface _typefaceBold = new("Segoe UI", FontStyle.Normal, FontWeight.SemiBold);
    private readonly Typeface _mono = new("Consolas");

    private IReadOnlyList<FolderSizeFlatRow> _rows = [];
    private int _selectedIndex = -1;
    private int _hoverIndex = -1;
    private double _scrollOffset;
    private bool _isDark = true;
    private FolderSizeSortColumn _sortColumn = FolderSizeSortColumn.Size;
    private bool _sortDescending = true;
    private bool _pendingRightClick;

    public event Action<FolderSizeNode?>? SelectionChanged;
    public event Action<FolderSizeNode>? RowToggled;
    public event Action<FolderSizeSortColumn, bool>? SortChanged;
    public event Action<FolderSizeNode?, Point>? ContextMenuRequested;
    public event Action<double, double, double>? ScrollStateChanged;

    public FolderSizeCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public bool IsDarkTheme
    {
        get => _isDark;
        set { _isDark = value; InvalidateVisual(); }
    }

    public FolderSizeSortColumn SortColumn => _sortColumn;
    public bool SortDescending => _sortDescending;

    public FolderSizeNode? SelectedNode =>
        _selectedIndex >= 0 && _selectedIndex < _rows.Count ? _rows[_selectedIndex].Node : null;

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

    public double GetExtentHeight() => _rows.Count * RowHeight;
    public double GetViewportHeight() => Math.Max(0, Bounds.Height - HeaderHeight);

    public void Bind(IReadOnlyList<FolderSizeFlatRow> rows, FolderSizeNode? preserveSelection = null)
    {
        _rows = rows;
        if (preserveSelection is not null)
        {
            int found = -1;
            for (int i = 0; i < _rows.Count; i++)
            {
                if (ReferenceEquals(_rows[i].Node, preserveSelection))
                {
                    found = i;
                    break;
                }
            }
            _selectedIndex = found;
        }
        else if (_selectedIndex >= _rows.Count)
        {
            _selectedIndex = _rows.Count - 1;
        }
        ScrollOffset = _scrollOffset;
        InvalidateVisual();
    }

    public void SelectIndex(int index, bool ensureVisible = true)
    {
        _selectedIndex = _rows.Count == 0 ? -1 : Math.Clamp(index, 0, _rows.Count - 1);
        if (ensureVisible && _selectedIndex >= 0)
        {
            double top = _selectedIndex * RowHeight;
            double bottom = top + RowHeight;
            double vp = GetViewportHeight();
            if (top < _scrollOffset) ScrollOffset = top;
            else if (bottom > _scrollOffset + vp) ScrollOffset = bottom - vp;
        }
        SelectionChanged?.Invoke(SelectedNode);
        InvalidateVisual();
    }

    private readonly record struct ColumnLayout(
        double XSize, double SizeW,
        double XAlloc, double AllocW,
        double XFiles, double FilesW,
        double XFolders, double FoldersW,
        double XPct, double PctW,
        double XMod, double ModW);

    private static ColumnLayout GetColumns(double w)
    {
        double modW = 96;
        double pctW = 104;
        double foldersW = 78;
        double filesW = 86;
        double allocW = 96;
        double sizeW = 96;

        double xMod = Math.Max(300, w - modW - 8);
        double xPct = xMod - pctW;
        double xFolders = xPct - foldersW;
        double xFiles = xFolders - filesW;
        double xAlloc = xFiles - allocW;
        double xSize = xAlloc - sizeW;
        return new ColumnLayout(xSize, sizeW, xAlloc, allocW, xFiles, filesW, xFolders, foldersW, xPct, pctW, xMod, modW);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(0, 0, Bounds.Width, Bounds.Height);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        var bg = Color.Parse(_isDark ? "#0E1116" : "#FFFFFF");
        var headerBg = Color.Parse(_isDark ? "#141A22" : "#F3F5F8");
        var borderCol = Color.Parse(_isDark ? "#252E3B" : "#DCE2EA");
        var textCol = Color.Parse(_isDark ? "#E6EDF3" : "#18202B");
        var mutedCol = Color.Parse(_isDark ? "#8B96A5" : "#5B6675");
        var accentCol = Color.Parse(_isDark ? "#60A5FA" : "#2563EB");
        var selBgCol = Color.Parse(_isDark ? "#1D3557" : "#DBEAFE");
        var hoverBgCol = Color.Parse(_isDark ? "#18202C" : "#F2F6FB");
        var folderCol = Color.Parse(_isDark ? "#F5B942" : "#D98A16");
        var driveCol = Color.Parse(_isDark ? "#60A5FA" : "#2563EB");

        var bgBrush = new SolidColorBrush(bg);
        var headerBrush = new SolidColorBrush(headerBg);
        var borderPen = new Pen(new SolidColorBrush(borderCol), 1);
        var textBrush = new SolidColorBrush(textCol);
        var mutedBrush = new SolidColorBrush(mutedCol);
        var accentBrush = new SolidColorBrush(accentCol);
        var selBrush = new SolidColorBrush(selBgCol);
        var hoverBrush = new SolidColorBrush(hoverBgCol);
        var folderBrush = new SolidColorBrush(folderCol);
        var driveBrush = new SolidColorBrush(driveCol);

        var barBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = _isDark
                ? [new GradientStop(Color.Parse("#443514"), 0), new GradientStop(Color.Parse("#8C6A1B"), 1)]
                : [new GradientStop(Color.Parse("#FEF3C7"), 0), new GradientStop(Color.Parse("#FCD34D"), 1)]
        };
        var pctTrackBrush = new SolidColorBrush(Color.Parse(_isDark ? "#1B2330" : "#E5E7EB"));
        var pctBorderPen = new Pen(new SolidColorBrush(Color.Parse(_isDark ? "#334155" : "#CBD5E1")), 1);
        var pctFillBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = _isDark
                ? [new GradientStop(Color.Parse("#3B4F8A"), 0), new GradientStop(Color.Parse("#6366F1"), 1)]
                : [new GradientStop(Color.Parse("#C7D2FE"), 0), new GradientStop(Color.Parse("#818CF8"), 1)]
        };

        context.FillRectangle(bgBrush, bounds);
        double w = bounds.Width;
        var col = GetColumns(w);

        // Header bar
        context.FillRectangle(headerBrush, new Rect(0, 0, w, HeaderHeight));
        context.DrawLine(borderPen, new Point(0, HeaderHeight - 0.5), new Point(w, HeaderHeight - 0.5));

        DrawHeader(context, "Name", 10, col.XSize - 10, FolderSizeSortColumn.Name, false, accentBrush, mutedBrush);
        DrawHeader(context, "Size", col.XSize, col.SizeW, FolderSizeSortColumn.Size, true, accentBrush, mutedBrush);
        DrawHeader(context, "Allocated", col.XAlloc, col.AllocW, FolderSizeSortColumn.Allocated, true, accentBrush, mutedBrush);
        DrawHeader(context, "Files", col.XFiles, col.FilesW, FolderSizeSortColumn.Files, true, accentBrush, mutedBrush);
        DrawHeader(context, "Folders", col.XFolders, col.FoldersW, FolderSizeSortColumn.Folders, true, accentBrush, mutedBrush);
        DrawHeader(context, "% of Parent", col.XPct, col.PctW, FolderSizeSortColumn.Percent, true, accentBrush, mutedBrush);
        DrawHeader(context, "Last Modified", col.XMod, col.ModW, FolderSizeSortColumn.Modified, true, accentBrush, mutedBrush);

        foreach (double x in new[] { col.XSize, col.XAlloc, col.XFiles, col.XFolders, col.XPct, col.XMod })
            context.DrawLine(borderPen, new Point(x, 6), new Point(x, HeaderHeight - 6));

        double vp = GetViewportHeight();
        int first = Math.Max(0, (int)(_scrollOffset / RowHeight));
        int last = Math.Min(_rows.Count - 1, (int)((_scrollOffset + vp) / RowHeight) + 1);

        using (context.PushClip(new Rect(0, HeaderHeight, w, vp)))
        {
            for (int i = first; i <= last; i++)
            {
                var flat = _rows[i];
                var node = flat.Node;
                double y = HeaderHeight + i * RowHeight - _scrollOffset;
                var rowRect = new Rect(0, y, w, RowHeight);

                if (i == _selectedIndex)
                    context.FillRectangle(selBrush, rowRect);
                else if (i == _hoverIndex)
                    context.FillRectangle(hoverBrush, rowRect);

                if (i == _selectedIndex)
                    context.FillRectangle(accentBrush, new Rect(0, y + 3, 3, RowHeight - 6));

                double cy = y + RowHeight / 2.0;
                double indentX = 10 + flat.Depth * 18;

                // Disclosure chevron
                if (flat.HasChildren)
                {
                    var chevPen = new Pen(mutedBrush, 1.4);
                    double cx = indentX + 6;
                    if (node.IsExpanded)
                    {
                        context.DrawLine(chevPen, new Point(cx - 3.5, cy - 1.5), new Point(cx, cy + 2));
                        context.DrawLine(chevPen, new Point(cx, cy + 2), new Point(cx + 3.5, cy - 1.5));
                    }
                    else
                    {
                        context.DrawLine(chevPen, new Point(cx - 1.5, cy - 3.5), new Point(cx + 2, cy));
                        context.DrawLine(chevPen, new Point(cx + 2, cy), new Point(cx - 1.5, cy + 3.5));
                    }
                }

                double iconCx = indentX + 23;
                double barStartX = indentX + 39;
                double maxBarW = Math.Max(0, col.XSize - barStartX - 6);
                double pct = node.PercentOfParent;

                // Proportional warm-gold bar in Name column
                if (pct > 0.05 && maxBarW > 4)
                {
                    double fillW = Math.Max(3, maxBarW * (pct / 100.0));
                    context.DrawRectangle(barBrush, null, new Rect(barStartX, y + 3, fillW, RowHeight - 6), 2, 2);
                }

                // Item icon
                if (node.IsDriveRoot)
                    DrawDriveIcon(context, iconCx, cy, 16, driveBrush);
                else if (node.IsFilesGroup || node.IsFile)
                    DrawFileIcon(context, iconCx, cy, 15, mutedBrush);
                else
                    DrawFolderIcon(context, iconCx, cy, 16, folderBrush, _isDark);

                // Overlay badges: Hourglass when scanning, Warning triangle when access denied
                if (node.IsScanning)
                    DrawHourglassBadge(context, iconCx + 5, cy + 2, _isDark);
                else if (node.AccessDenied)
                    DrawWarningBadge(context, iconCx + 5, cy + 2, _isDark);

                bool bold = flat.Depth == 0 || i == _selectedIndex || pct >= 50.0;
                var tf = bold ? _typefaceBold : _typeface;

                string sizeText = DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, node.LogicalBytes));
                string allocText = DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, node.AllocatedBytes));

                // Inline size + name text inside Name column
                double textX = barStartX + 6;
                double availNameW = Math.Max(20, col.XSize - textX - 8);
                var inlineFt = new FormattedText(
                    $"{sizeText}   {node.Name}",
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    tf,
                    12,
                    textBrush)
                {
                    MaxTextWidth = availNameW,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis
                };
                context.DrawText(inlineFt, new Point(textX, cy - inlineFt.Height / 2.0));

                // Numeric columns
                DrawRightText(context, sizeText, col.XSize, col.SizeW, cy, bold ? textBrush : mutedBrush, bold ? _typefaceBold : _typeface);
                DrawRightText(context, allocText, col.XAlloc, col.AllocW, cy, mutedBrush, _typeface);
                DrawRightText(context, node.FileCount.ToString("N0", CultureInfo.InvariantCulture), col.XFiles, col.FilesW, cy, bold ? textBrush : mutedBrush, bold ? _typefaceBold : _typeface);
                DrawRightText(context, node.FolderCount.ToString("N0", CultureInfo.InvariantCulture), col.XFolders, col.FoldersW, cy, bold ? textBrush : mutedBrush, bold ? _typefaceBold : _typeface);

                // % of Parent horizontal bar
                var pctRect = new Rect(col.XPct + 8, y + 5, Math.Max(24, col.PctW - 16), RowHeight - 10);
                context.DrawRectangle(pctTrackBrush, pctBorderPen, pctRect, 3, 3);
                if (pct > 0.05)
                {
                    double innerW = Math.Max(2, (pctRect.Width - 2) * (pct / 100.0));
                    context.DrawRectangle(pctFillBrush, null, new Rect(pctRect.X + 1, pctRect.Y + 1, innerW, pctRect.Height - 2), 2, 2);
                }
                var pctFt = new FormattedText(
                    $"{pct.ToString("0.0", CultureInfo.InvariantCulture)} %",
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    bold ? _typefaceBold : _typeface,
                    11,
                    _isDark || pct >= 55 ? Brushes.White : textBrush);
                context.DrawText(pctFt, new Point(pctRect.X + (pctRect.Width - pctFt.Width) / 2.0, cy - pctFt.Height / 2.0));

                // Modified date
                string modStr = node.LastModifiedUtcTicks > 0
                    ? new DateTime(node.LastModifiedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : "—";
                DrawRightText(context, modStr, col.XMod, col.ModW, cy, mutedBrush, _mono);
            }
        }

        if (_rows.Count == 0)
        {
            var empty = new FormattedText("Scanning folder sizes…", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 13, mutedBrush);
            context.DrawText(empty, new Point((w - empty.Width) / 2.0, HeaderHeight + 48));
        }
    }

    private void DrawHeader(DrawingContext ctx, string title, double x, double width, FolderSizeSortColumn col, bool alignRight, IBrush accent, IBrush muted)
    {
        bool active = _sortColumn == col;
        string suffix = active ? (_sortDescending ? " ▼" : " ▲") : "";
        var ft = new FormattedText(title + suffix, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, active ? _typefaceBold : _typeface, 11.5, active ? accent : muted);
        double tx = alignRight ? Math.Max(x + 4, x + width - ft.Width - 8) : x + 4;
        ctx.DrawText(ft, new Point(tx, (HeaderHeight - ft.Height) / 2.0));
    }

    private void DrawRightText(DrawingContext ctx, string text, double x, double width, double cy, IBrush brush, Typeface tf)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 11.5, brush);
        ctx.DrawText(ft, new Point(x + width - ft.Width - 8, cy - ft.Height / 2.0));
    }

    private static void DrawDriveIcon(DrawingContext ctx, double cx, double cy, double size, IBrush accent)
    {
        double r = size * 0.44;
        ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(40, 96, 165, 250)), new Pen(accent, 1.4), new Point(cx, cy), r, r);
        ctx.DrawEllipse(accent, null, new Point(cx, cy), r * 0.30, r * 0.30);
    }

    private static void DrawFolderIcon(DrawingContext ctx, double cx, double cy, double size, IBrush fill, bool isDark)
    {
        double fw = size * 0.94;
        double fh = size * 0.72;
        double x = cx - fw / 2.0;
        double y = cy - fh / 2.0;
        double r = 1.6;
        var tabBrush = new SolidColorBrush(isDark ? Color.Parse("#D69A2A") : Color.Parse("#B47612"));
        ctx.DrawRectangle(tabBrush, null, new Rect(x, y, fw * 0.42, fh * 0.30 + r), r, r);
        ctx.DrawRectangle(fill, null, new Rect(x, y + fh * 0.16, fw, fh * 0.84), r, r);
    }

    private static void DrawFileIcon(DrawingContext ctx, double cx, double cy, double size, IBrush muted)
    {
        double fw = size * 0.74;
        double fh = size * 0.92;
        var rect = new Rect(cx - fw / 2.0, cy - fh / 2.0, fw, fh);
        ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(30, 148, 163, 184)), new Pen(muted, 1.2), rect, 1.5, 1.5);
    }

    private static void DrawHourglassBadge(DrawingContext ctx, double cx, double cy, bool isDark)
    {
        // Clean sandglass overlay indicating active background subfolder scan
        var bg = new SolidColorBrush(isDark ? Color.Parse("#0F172A") : Color.Parse("#FFFFFF"));
        var framePen = new Pen(new SolidColorBrush(isDark ? Color.Parse("#E2E8F0") : Color.Parse("#334155")), 1.15);
        var sandBrush = new SolidColorBrush(Color.Parse("#38BDF8"));

        ctx.DrawEllipse(bg, null, new Point(cx, cy), 6.2, 6.2);

        double w = 3.8;
        double h = 4.4;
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
            g.BeginFigure(new Point(cx, cy - 5.2), true);
            g.LineTo(new Point(cx + 5.2, cy + 4.4));
            g.LineTo(new Point(cx - 5.2, cy + 4.4));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(bg, stroke, tri);
        var bang = new Pen(new SolidColorBrush(Color.Parse("#111827")), 1.4);
        ctx.DrawLine(bang, new Point(cx, cy - 2.2), new Point(cx, cy + 1.4));
        ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#111827")), null, new Point(cx, cy + 2.9), 0.7, 0.7);
    }

    private int HitTestRow(Point pt)
    {
        if (pt.Y < HeaderHeight) return -1;
        int idx = (int)((pt.Y - HeaderHeight + _scrollOffset) / RowHeight);
        return idx >= 0 && idx < _rows.Count ? idx : -1;
    }

    private FolderSizeSortColumn HitTestHeaderColumn(double x)
    {
        var col = GetColumns(Bounds.Width);
        if (x >= col.XMod) return FolderSizeSortColumn.Modified;
        if (x >= col.XPct) return FolderSizeSortColumn.Percent;
        if (x >= col.XFolders) return FolderSizeSortColumn.Folders;
        if (x >= col.XFiles) return FolderSizeSortColumn.Files;
        if (x >= col.XAlloc) return FolderSizeSortColumn.Allocated;
        if (x >= col.XSize) return FolderSizeSortColumn.Size;
        return FolderSizeSortColumn.Name;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        int next = HitTestRow(e.GetPosition(this));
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
        var props = e.GetCurrentPoint(this).Properties;

        if (props.IsRightButtonPressed)
        {
            if (pt.Y < HeaderHeight)
            {
                _pendingRightClick = false;
                e.Handled = true;
                return;
            }
            int rIdx = HitTestRow(pt);
            SelectIndex(rIdx, ensureVisible: false);
            _pendingRightClick = true;
            e.Handled = true;
            return;
        }

        if (!props.IsLeftButtonPressed)
            return;

        if (pt.Y < HeaderHeight)
        {
            var clickedCol = HitTestHeaderColumn(pt.X);
            if (clickedCol == _sortColumn)
                _sortDescending = !_sortDescending;
            else
            {
                _sortColumn = clickedCol;
                _sortDescending = clickedCol != FolderSizeSortColumn.Name;
            }
            SortChanged?.Invoke(_sortColumn, _sortDescending);
            InvalidateVisual();
            return;
        }

        int idx = HitTestRow(pt);
        if (idx >= 0)
        {
            SelectIndex(idx, ensureVisible: false);
            var flat = _rows[idx];
            double chevLeft = 10 + flat.Depth * 18 - 4;
            double chevRight = chevLeft + 22;
            if (flat.HasChildren && (e.ClickCount >= 2 || (pt.X >= chevLeft && pt.X <= chevRight)))
                RowToggled?.Invoke(flat.Node);
        }
        else
        {
            SelectIndex(-1, ensureVisible: false);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton == MouseButton.Right && _pendingRightClick)
        {
            _pendingRightClick = false;
            var pt = e.GetPosition(this);
            int idx = HitTestRow(pt);
            var node = idx >= 0 && idx < _rows.Count ? _rows[idx].Node : null;
            ContextMenuRequested?.Invoke(node, pt);
            e.Handled = true;
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        ScrollOffset -= e.Delta.Y * RowHeight * 3;
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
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
        else if ((e.Key == Key.Right || e.Key == Key.Enter) && SelectedNode is { HasExpandableChildren: true } nodeRight)
        {
            if (!nodeRight.IsExpanded || e.Key == Key.Enter)
                RowToggled?.Invoke(nodeRight);
            e.Handled = true;
        }
        else if (e.Key == Key.Left && SelectedNode is { } nodeLeft)
        {
            if (nodeLeft.IsExpanded && nodeLeft.HasExpandableChildren)
                RowToggled?.Invoke(nodeLeft);
            e.Handled = true;
        }
        else if (e.Key == Key.Apps || (e.Key == Key.F10 && e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
        {
            ContextMenuRequested?.Invoke(SelectedNode, new Point(-1, -1));
            e.Handled = true;
        }
    }
}
