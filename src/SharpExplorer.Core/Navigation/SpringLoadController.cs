namespace SharpExplorer.Core.Navigation;

public enum NavSlideDirection : byte
{
    None = 0,
    DrillIn = 1,
    BackOrUp = 2,
    TabSwitch = 3,
}

public readonly record struct SpringLoadTick(
    bool IsArmed,
    bool ShouldOpenNow,
    int TargetIndex,
    string? TargetPath,
    double Progress);

/// <summary>
/// Pure, zero-allocation state machine for Finder-style spring-loaded folders during drag-and-drop.
/// - 700 ms dwell delay with 50 ms cue grace before progress ring appears.
/// - 6 px movement slop resets the dwell timer so sweeping past folders never opens them accidentally.
/// - Cycle guard blocks opening any folder that equals or is a descendant of a dragged source.
/// </summary>
public sealed class SpringLoadController
{
    public const int DefaultDwellMs = 700;
    public const int CueDelayMs = 50;
    public const double DefaultSlopPx = 6.0;

    private readonly int _dwellMs;
    private readonly double _slopSq;

    private bool _armed;
    private bool _fired;
    private int _targetIndex = -1;
    private string? _targetPath;
    private double _anchorX;
    private double _anchorY;
    private long _armStartMs;

    public SpringLoadController(int dwellMs = DefaultDwellMs, double slopPx = DefaultSlopPx)
    {
        _dwellMs = Math.Max(CueDelayMs + 50, dwellMs);
        double slop = Math.Max(0.0, slopPx);
        _slopSq = slop * slop;
    }

    public bool IsArmed => _armed && !_fired;

    /// <summary>
    /// Returns true if dragging `draggedSources` over `targetFolderPath` is allowed to spring-open the target.
    /// Blocks opening a source folder itself or any descendant inside it (allows dragging back to origin parent).
    /// </summary>
    public static bool CanSpringOpen(IReadOnlyList<string> draggedSources, string targetFolderPath)
    {
        if (string.IsNullOrWhiteSpace(targetFolderPath))
            return false;

        string normTarget = NormalizeForComparison(targetFolderPath);
        if (normTarget.Length == 0)
            return false;

        for (int i = 0; i < draggedSources.Count; i++)
        {
            string? src = draggedSources[i];
            if (string.IsNullOrWhiteSpace(src))
                continue;

            string normSrc = NormalizeForComparison(src);
            if (normSrc.Length == 0)
                continue;

            if (string.Equals(normTarget, normSrc, StringComparison.OrdinalIgnoreCase))
                return false;

            if (normTarget.StartsWith(normSrc + "\\", StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    public SpringLoadTick UpdateHover(
        int targetIndex,
        string? targetFolderPath,
        double x,
        double y,
        long nowMs,
        IReadOnlyList<string> draggedSources,
        bool enabled)
    {
        if (!enabled || targetIndex < 0 || string.IsNullOrWhiteSpace(targetFolderPath) || !CanSpringOpen(draggedSources, targetFolderPath))
        {
            Reset();
            return default;
        }

        bool sameTarget = _armed
            && _targetIndex == targetIndex
            && string.Equals(_targetPath, targetFolderPath, StringComparison.OrdinalIgnoreCase);

        if (!sameTarget)
        {
            _armed = true;
            _fired = false;
            _targetIndex = targetIndex;
            _targetPath = targetFolderPath;
            _anchorX = x;
            _anchorY = y;
            _armStartMs = nowMs;
            return new SpringLoadTick(IsArmed: true, ShouldOpenNow: false, targetIndex, targetFolderPath, Progress: 0.0);
        }

        if (_fired)
            return new SpringLoadTick(IsArmed: false, ShouldOpenNow: false, _targetIndex, _targetPath, Progress: 0.0);

        double dx = x - _anchorX;
        double dy = y - _anchorY;
        if (dx * dx + dy * dy > _slopSq)
        {
            _anchorX = x;
            _anchorY = y;
            _armStartMs = nowMs;
            return new SpringLoadTick(IsArmed: true, ShouldOpenNow: false, _targetIndex, _targetPath, Progress: 0.0);
        }

        return Evaluate(nowMs);
    }

    public SpringLoadTick Poll(long nowMs)
    {
        if (!_armed || _fired)
            return default;

        return Evaluate(nowMs);
    }

    public void Reset()
    {
        _armed = false;
        _fired = false;
        _targetIndex = -1;
        _targetPath = null;
        _anchorX = 0;
        _anchorY = 0;
        _armStartMs = 0;
    }

    private SpringLoadTick Evaluate(long nowMs)
    {
        long elapsed = nowMs - _armStartMs;
        if (elapsed < 0) elapsed = 0;

        if (elapsed >= _dwellMs)
        {
            _fired = true;
            string? path = _targetPath;
            int idx = _targetIndex;
            return new SpringLoadTick(IsArmed: false, ShouldOpenNow: true, idx, path, Progress: 1.0);
        }

        if (elapsed < CueDelayMs)
            return new SpringLoadTick(IsArmed: true, ShouldOpenNow: false, _targetIndex, _targetPath, Progress: 0.0);

        double span = Math.Max(1.0, _dwellMs - CueDelayMs);
        double progress = Math.Clamp((elapsed - CueDelayMs) / span, 0.0, 1.0);
        return new SpringLoadTick(IsArmed: true, ShouldOpenNow: false, _targetIndex, _targetPath, progress);
    }

    private static string NormalizeForComparison(string path)
        => path.Replace('/', '\\').TrimEnd('\\');
}
