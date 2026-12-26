namespace SharpExplorer.Core.Listing;

public readonly record struct GroupedRow(
    bool IsHeader,
    int GroupIndex,
    int VisibleIndex,
    string Label,
    int ItemCount,
    double YTop,
    double Height);

public readonly record struct GridGroupBand(
    int GroupIndex,
    string Label,
    int StartVisibleIndex,
    int Count,
    bool Collapsed,
    double HeaderY,
    double ItemsStartY,
    int GridRows);

/// <summary>
/// Precomputed flat virtualized offset map for collapsible GroupBy headers in both Details
/// and Grid views. Enables O(log N) scroll-to-row lookup and zero per-frame allocations.
/// </summary>
public sealed class GroupedLayoutMap
{
    public const double GroupHeaderHeight = 30.0;

    private readonly List<GroupedRow> _detailsRows = [];
    private readonly List<GridGroupBand> _gridBands = [];
    private readonly Dictionary<int, int> _itemToDetailsRow = [];
    private readonly Dictionary<int, int> _itemToBand = [];
    private double _totalHeight;

    public IReadOnlyList<GroupedRow> DetailsRows => _detailsRows;
    public IReadOnlyList<GridGroupBand> GridBands => _gridBands;
    public double TotalHeight => _totalHeight;

    public void Clear()
    {
        _detailsRows.Clear();
        _gridBands.Clear();
        _itemToDetailsRow.Clear();
        _itemToBand.Clear();
        _totalHeight = 0;
    }

    public void RebuildDetails(
        IReadOnlyList<GroupHeader> groups,
        HashSet<string> collapsedLabels,
        double rowHeight,
        int queuedArrivalCount)
    {
        _detailsRows.Clear();
        _gridBands.Clear();
        _itemToDetailsRow.Clear();
        _itemToBand.Clear();

        double y = 0;
        for (int g = 0; g < groups.Count; g++)
        {
            var grp = groups[g];
            _detailsRows.Add(new GroupedRow(true, g, -1, grp.Label, grp.Count, y, GroupHeaderHeight));
            y += GroupHeaderHeight;

            if (collapsedLabels.Contains(grp.Label))
                continue;

            for (int k = 0; k < grp.Count; k++)
            {
                int visIdx = grp.StartVisibleIndex + k;
                _itemToDetailsRow[visIdx] = _detailsRows.Count;
                _detailsRows.Add(new GroupedRow(false, g, visIdx, grp.Label, grp.Count, y, rowHeight));
                y += rowHeight;
            }
        }

        if (queuedArrivalCount > 0)
        {
            int arrivalsBase = 0;
            for (int g = 0; g < groups.Count; g++)
                arrivalsBase = Math.Max(arrivalsBase, groups[g].StartVisibleIndex + groups[g].Count);

            _detailsRows.Add(new GroupedRow(true, groups.Count, -1, "Arriving", queuedArrivalCount, y, GroupHeaderHeight));
            y += GroupHeaderHeight;
            for (int k = 0; k < queuedArrivalCount; k++)
            {
                int visIdx = arrivalsBase + k;
                _itemToDetailsRow[visIdx] = _detailsRows.Count;
                _detailsRows.Add(new GroupedRow(false, groups.Count, visIdx, "Arriving", queuedArrivalCount, y, rowHeight));
                y += rowHeight;
            }
        }

        _totalHeight = y;
    }

    public void RebuildGrid(
        IReadOnlyList<GroupHeader> groups,
        HashSet<string> collapsedLabels,
        int cols,
        double pad,
        double tileH,
        double gap,
        int queuedArrivalCount)
    {
        _detailsRows.Clear();
        _gridBands.Clear();
        _itemToDetailsRow.Clear();
        _itemToBand.Clear();

        cols = Math.Max(1, cols);
        double rowStride = tileH + gap;
        double y = pad;

        for (int g = 0; g < groups.Count; g++)
        {
            var grp = groups[g];
            bool collapsed = collapsedLabels.Contains(grp.Label);
            double headerY = y;
            y += GroupHeaderHeight + (collapsed ? 4 : 6);
            double itemsStartY = y;
            int rows = collapsed ? 0 : (grp.Count + cols - 1) / cols;

            _gridBands.Add(new GridGroupBand(g, grp.Label, grp.StartVisibleIndex, grp.Count, collapsed, headerY, itemsStartY, rows));
            if (!collapsed)
            {
                for (int k = 0; k < grp.Count; k++)
                    _itemToBand[grp.StartVisibleIndex + k] = g;
                y += rows * rowStride + 4;
            }
        }

        if (queuedArrivalCount > 0)
        {
            int arrivalsBase = 0;
            for (int g = 0; g < groups.Count; g++)
                arrivalsBase = Math.Max(arrivalsBase, groups[g].StartVisibleIndex + groups[g].Count);

            int gIdx = groups.Count;
            double headerY = y;
            y += GroupHeaderHeight + 6;
            double itemsStartY = y;
            int rows = (queuedArrivalCount + cols - 1) / cols;
            _gridBands.Add(new GridGroupBand(gIdx, "Arriving", arrivalsBase, queuedArrivalCount, Collapsed: false, headerY, itemsStartY, rows));
            for (int k = 0; k < queuedArrivalCount; k++)
                _itemToBand[arrivalsBase + k] = gIdx;
            y += rows * rowStride + 4;
        }

        _totalHeight = y + pad;
    }

    public int FindDetailsRowIndexAtY(double contentY)
    {
        int count = _detailsRows.Count;
        if (count == 0 || contentY < 0) return -1;

        int lo = 0, hi = count - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            var row = _detailsRows[mid];
            if (contentY < row.YTop)
                hi = mid - 1;
            else if (contentY >= row.YTop + row.Height)
                lo = mid + 1;
            else
                return mid;
        }
        return -1;
    }

    public int FindFirstDetailsRow(double scrollOffset)
    {
        if (_detailsRows.Count == 0) return 0;
        int idx = FindDetailsRowIndexAtY(Math.Max(0, scrollOffset));
        return idx >= 0 ? idx : 0;
    }

    public int FindLastDetailsRow(double scrollOffset, double viewportHeight)
    {
        if (_detailsRows.Count == 0) return -1;
        double bottom = Math.Max(0, scrollOffset + viewportHeight);
        int idx = FindDetailsRowIndexAtY(bottom);
        return idx >= 0 ? idx : _detailsRows.Count - 1;
    }

    public double? GetDetailsItemY(int visibleIndex)
    {
        if (_itemToDetailsRow.TryGetValue(visibleIndex, out int rowIdx) && rowIdx >= 0 && rowIdx < _detailsRows.Count)
            return _detailsRows[rowIdx].YTop;
        return null;
    }

    public (double X, double Y)? GetGridItemPosition(
        int visibleIndex,
        int cols,
        double pad,
        double tileW,
        double tileH,
        double gap)
    {
        if (!_itemToBand.TryGetValue(visibleIndex, out int bandIdx) || bandIdx < 0 || bandIdx >= _gridBands.Count)
            return null;

        var band = _gridBands[bandIdx];
        if (band.Collapsed)
            return null;

        int local = visibleIndex - band.StartVisibleIndex;
        if (local < 0 || local >= band.Count)
            return null;

        cols = Math.Max(1, cols);
        int col = local % cols;
        int row = local / cols;
        return (pad + col * (tileW + gap), band.ItemsStartY + row * (tileH + gap));
    }

    public void HitTestGrid(
        double x,
        double contentY,
        int cols,
        double pad,
        double tileW,
        double tileH,
        double gap,
        out int groupHeaderHit,
        out int visibleItemHit)
    {
        groupHeaderHit = -1;
        visibleItemHit = -1;
        cols = Math.Max(1, cols);
        double rowStride = tileH + gap;

        for (int i = 0; i < _gridBands.Count; i++)
        {
            var band = _gridBands[i];
            if (contentY >= band.HeaderY && contentY < band.HeaderY + GroupHeaderHeight)
            {
                groupHeaderHit = band.GroupIndex;
                return;
            }
            if (band.Collapsed) continue;
            double itemsEndY = band.ItemsStartY + band.GridRows * rowStride;
            if (contentY >= band.ItemsStartY && contentY < itemsEndY)
            {
                double relY = contentY - band.ItemsStartY;
                int row = (int)(relY / rowStride);
                if (relY - row * rowStride > tileH) return;
                double relX = x - pad;
                if (relX < 0) return;
                int col = (int)(relX / (tileW + gap));
                if (col < 0 || col >= cols || relX - col * (tileW + gap) > tileW) return;
                int local = row * cols + col;
                if (local >= 0 && local < band.Count)
                    visibleItemHit = band.StartVisibleIndex + local;
                return;
            }
        }
    }

    public int StepVisibleItem(int currentVisibleIndex, int delta, int totalVisible)
    {
        if (totalVisible <= 0) return -1;

        if (_detailsRows.Count > 0)
        {
            if (!_itemToDetailsRow.TryGetValue(currentVisibleIndex, out int curRow))
            {
                for (int r = delta >= 0 ? 0 : _detailsRows.Count - 1; r >= 0 && r < _detailsRows.Count; r += delta >= 0 ? 1 : -1)
                {
                    if (!_detailsRows[r].IsHeader && _detailsRows[r].VisibleIndex < totalVisible)
                        return _detailsRows[r].VisibleIndex;
                }
                return -1;
            }

            int remaining = Math.Abs(delta);
            int step = delta >= 0 ? 1 : -1;
            int lastValid = currentVisibleIndex;
            for (int r = curRow + step; r >= 0 && r < _detailsRows.Count && remaining > 0; r += step)
            {
                var row = _detailsRows[r];
                if (!row.IsHeader && row.VisibleIndex >= 0 && row.VisibleIndex < totalVisible)
                {
                    lastValid = row.VisibleIndex;
                    remaining--;
                }
            }
            return lastValid;
        }

        if (_gridBands.Count > 0)
        {
            int cur = Math.Clamp(currentVisibleIndex, 0, totalVisible - 1);
            int step = delta >= 0 ? 1 : -1;
            int remaining = Math.Abs(delta);
            int lastValid = cur;
            for (int i = cur + step; i >= 0 && i < totalVisible && remaining > 0; i += step)
            {
                if (_itemToBand.ContainsKey(i))
                {
                    lastValid = i;
                    remaining--;
                }
            }
            return lastValid;
        }

        return Math.Clamp(currentVisibleIndex + delta, 0, totalVisible - 1);
    }
}
