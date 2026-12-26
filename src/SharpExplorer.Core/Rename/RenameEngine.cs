using System.Globalization;
using System.Text.RegularExpressions;

namespace SharpExplorer.Core.Rename;

public enum RenameClash : byte
{
    /// <summary>No clash (or case-only rename of the same item).</summary>
    None = 0,
    /// <summary>Both source and destination are real local folders (not symlinks/junctions/remote).</summary>
    MergeFolders = 1,
    /// <summary>Another item holds the target name and cannot be merged.</summary>
    Blocked = 2,
}

public static class RenameMergeClassifier
{
    public static RenameClash Classify(string sourcePath, string destinationPath, bool isRemote)
    {
        if (string.Equals(sourcePath, destinationPath, StringComparison.OrdinalIgnoreCase))
            return RenameClash.None;

        var dstInfo = GetLinkSafeInfo(destinationPath);
        if (dstInfo is null)
            return RenameClash.None;

        if (isRemote)
            return RenameClash.Blocked;

        var srcInfo = GetLinkSafeInfo(sourcePath);
        if (srcInfo is null)
            return RenameClash.Blocked;

        bool dstIsRealDir = dstInfo.Value.IsDirectory && !dstInfo.Value.IsReparsePoint;
        bool srcIsRealDir = srcInfo.Value.IsDirectory && !srcInfo.Value.IsReparsePoint;
        return dstIsRealDir && srcIsRealDir ? RenameClash.MergeFolders : RenameClash.Blocked;
    }

    private static (bool IsDirectory, bool IsReparsePoint)? GetLinkSafeInfo(string path)
    {
        try
        {
            if (!Path.Exists(path)) return null;
            var attrs = File.GetAttributes(path);
            return ((attrs & FileAttributes.Directory) != 0, (attrs & FileAttributes.ReparsePoint) != 0);
        }
        catch
        {
            return null;
        }
    }
}

public enum RenameCaseMode : byte
{
    Unchanged = 0,
    Lower = 1,
    Upper = 2,
    Title = 3,
}

public sealed record BulkRenameOptions(
    string? Find = null,
    string? Replace = null,
    bool UseRegex = false,
    string? Pattern = null,
    string? Prefix = null,
    string? Suffix = null,
    RenameCaseMode CaseMode = RenameCaseMode.Unchanged,
    bool IncludeExtension = false,
    int StartIndex = 1);

public sealed record BulkRenameInput(string FullPath, DateTimeOffset ModifiedUtc, DateTimeOffset CreatedUtc, bool IsDirectory);

public sealed record BulkRenameStep(string SourcePath, string TempPath, string FinalPath, string? ValidationError);

public sealed record BulkRenamePlan(IReadOnlyList<BulkRenameStep> Steps, bool HasErrors);

/// <summary>
/// Two-phase bulk rename planner (temp-name swap to support cyclic renames like a->b, b->a with rollback),
/// pattern tokens (`{name}`, `{ext}`, `{date}`, `{created}`, `{today}`, `{n}`, `{n:03}`), and Windows reserved-name checks.
/// </summary>
public static partial class BulkRenamePlanner
{
    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    [GeneratedRegex(@"\{n(?::(?<fmt>[0#]+))?\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CounterTokenRegex();

    public static BulkRenamePlan Plan(IReadOnlyList<BulkRenameInput> items, BulkRenameOptions opts, DateTimeOffset? todayOverride = null)
    {
        var today = todayOverride ?? DateTimeOffset.UtcNow;
        var steps = new List<BulkRenameStep>(items.Count);
        var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool hasErrors = false;

        Regex? findRegex = null;
        if (!string.IsNullOrEmpty(opts.Find) && opts.UseRegex)
        {
            try { findRegex = new Regex(opts.Find, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)); }
            catch (ArgumentException) { hasErrors = true; }
        }

        string tag = Guid.NewGuid().ToString("N")[..8];

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            string parent = Path.GetDirectoryName(item.FullPath) ?? "";
            string fileName = Path.GetFileName(item.FullPath);
            string ext = item.IsDirectory ? "" : Path.GetExtension(fileName);
            string stem = item.IsDirectory || string.IsNullOrEmpty(ext) ? fileName : fileName[..^ext.Length];

            int number = opts.StartIndex + i;
            string targetBase = opts.IncludeExtension ? fileName : stem;

            if (!string.IsNullOrEmpty(opts.Pattern))
            {
                string extNoDot = ext.TrimStart('.');
                string expanded = opts.Pattern
                    .Replace("{name}", stem, StringComparison.OrdinalIgnoreCase)
                    .Replace("{ext}", extNoDot, StringComparison.OrdinalIgnoreCase)
                    .Replace("{date}", item.ModifiedUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
                    .Replace("{created}", item.CreatedUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
                    .Replace("{today}", today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);

                targetBase = CounterTokenRegex().Replace(expanded, m =>
                {
                    var fmt = m.Groups["fmt"];
                    return fmt.Success ? number.ToString(fmt.Value, CultureInfo.InvariantCulture) : number.ToString(CultureInfo.InvariantCulture);
                });
            }

            if (!string.IsNullOrEmpty(opts.Find))
            {
                string repl = opts.Replace ?? "";
                targetBase = findRegex is not null
                    ? findRegex.Replace(targetBase, repl)
                    : targetBase.Replace(opts.Find, repl, StringComparison.OrdinalIgnoreCase);
            }

            if (!string.IsNullOrEmpty(opts.Prefix)) targetBase = opts.Prefix + targetBase;
            if (!string.IsNullOrEmpty(opts.Suffix)) targetBase += opts.Suffix;

            targetBase = opts.CaseMode switch
            {
                RenameCaseMode.Lower => targetBase.ToLowerInvariant(),
                RenameCaseMode.Upper => targetBase.ToUpperInvariant(),
                RenameCaseMode.Title => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(targetBase.ToLowerInvariant()),
                _ => targetBase
            };

            string finalName = opts.IncludeExtension ? targetBase : targetBase + ext;
            string? err = ValidateFileName(finalName);
            string finalPath = Path.Combine(parent, finalName);

            if (err is null && !seenTargets.Add(finalPath))
                err = $"Duplicate target name '{finalName}'.";

            if (err is not null) hasErrors = true;
            string tempPath = Path.Combine(parent, $".se-rename-{tag}-{i}.tmp");
            steps.Add(new BulkRenameStep(item.FullPath, tempPath, finalPath, err));
        }

        return new BulkRenamePlan(steps, hasErrors);
    }

    public static string? ValidateFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Name cannot be empty.";
        if (name is "." or "..") return "Name cannot be '.' or '..'.";
        if (name.EndsWith(' ') || name.EndsWith('.')) return "Windows names cannot end with a space or period.";
        if (name.IndexOfAny(['<', '>', ':', '"', '/', '\\', '|', '?', '*']) >= 0)
            return "Name contains invalid filename characters.";

        string stem = Path.GetFileNameWithoutExtension(name);
        if (ReservedWindowsNames.Contains(stem))
            return $"'{stem}' is a reserved Windows device name.";

        return null;
    }
}

/// <summary>
/// Tracks Windows Explorer-style "slow double-click" (click a sole selected item's name again
/// while the canvas already has focus, release without dragging, wait just past OS double-click time)
/// to trigger inline rename.
/// </summary>
public sealed class SlowRenameController
{
    public const int DefaultMinDelayMs = 450;
    public const int DefaultMaxDelayMs = 550;

    private readonly int _delayMs;
    private int _armedIndex = -1;
    private int _pendingIndex = -1;
    private int _generation;

    public SlowRenameController(int delayMs = DefaultMaxDelayMs)
    {
        _delayMs = Math.Clamp(delayMs, 200, 1500);
    }

    public int DelayMs => _delayMs;
    public int ArmedIndex => _armedIndex;
    public int PendingIndex => _pendingIndex;

    public int? OnPointerPressed(
        int hitIndex,
        int clickCount,
        bool wasCanvasFocused,
        bool wasSoleSelectedItem,
        bool modifiersHeld,
        bool inNameHitArea)
    {
        Cancel();
        if (clickCount == 1
            && wasCanvasFocused
            && wasSoleSelectedItem
            && !modifiersHeld
            && inNameHitArea
            && hitIndex >= 0)
        {
            _armedIndex = hitIndex;
        }
        else
        {
            _armedIndex = -1;
        }
        return null;
    }

    public bool OnPointerReleased(int releaseIndex, bool dragStarted, bool modifiersHeld, out int generation)
    {
        int armed = _armedIndex;
        _armedIndex = -1;
        if (!dragStarted && !modifiersHeld && armed >= 0 && releaseIndex == armed)
        {
            _pendingIndex = armed;
            unchecked { _generation++; }
            generation = _generation;
            return true;
        }
        generation = 0;
        return false;
    }

    public bool TryConsumeTimer(
        int generation,
        int currentSelectedIndex,
        int currentSelectedCount,
        bool isCanvasFocused,
        bool isDragging,
        out int indexToRename)
    {
        int pending = _pendingIndex;
        _pendingIndex = -1;
        if (generation == _generation
            && pending >= 0
            && !isDragging
            && isCanvasFocused
            && currentSelectedCount == 1
            && currentSelectedIndex == pending)
        {
            indexToRename = pending;
            return true;
        }
        indexToRename = -1;
        return false;
    }

    public void Cancel()
    {
        _armedIndex = -1;
        _pendingIndex = -1;
        unchecked { _generation++; }
    }
}
