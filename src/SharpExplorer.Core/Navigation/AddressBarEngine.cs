namespace SharpExplorer.Core.Navigation;

public sealed record FolderVisit(string Path, long LastVisitedMs, uint VisitCount);

public enum AddressResolutionKind : byte
{
    Empty = 0,
    PlainPlace = 1,
    PotentialFile = 2,
    CommandOrRelative = 3,
    AliasLookup = 4,
}

public readonly record struct BreadcrumbSegment(string Label, string FullPath);

public readonly record struct AddressResolution(
    AddressResolutionKind Kind,
    string NormalizedPath,
    bool CanProbeFileOrCommand);

/// <summary>
/// Smart Address Bar engine implementing:
/// - Lexical path normalization (`e:/a//b` -> `E:\a\b`, `//nas/s` -> `\\nas\s`, preserving `\\?\`)
/// - Visited-folder prefix suggestions (next-segment first, recency, visit count, case-insensitive dedup, cap 8)
/// - UNC & `@alias` file-open eligibility (excluding UNC server/share roots & trailing separators)
/// - Fixed `EXEC_EXTS` (`com`, `exe`, `bat`, `cmd`) security boundary (never launching scripts on typos)
/// </summary>
public static class AddressBarEngine
{
    public const int MaxSuggestions = 8;
    public static readonly TimeSpan DiskProbeLimit = TimeSpan.FromMilliseconds(1500);

    private static readonly HashSet<string> ExecExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".com", ".exe", ".bat", ".cmd"
    };

    public static bool IsAllowedCommandExtension(string pathOrName)
    {
        string ext = Path.GetExtension(pathOrName);
        return !string.IsNullOrEmpty(ext) && ExecExts.Contains(ext);
    }

    /// <summary>
    /// Splits a drive, UNC, or POSIX path into clickable breadcrumb segments
    /// (e.g., `C:\dev\MyProj` -> `C:` | `dev` | `MyProj`).
    /// </summary>
    public static List<BreadcrumbSegment> BuildBreadcrumbs(string? path)
    {
        var list = new List<BreadcrumbSegment>();
        if (string.IsNullOrWhiteSpace(path))
            return list;

        string raw = path.Trim().Trim('"');
        if (raw.Length == 0)
            return list;

        // POSIX absolute path (starts with single `/` and not `//server`)
        if (raw.StartsWith('/') && !raw.StartsWith("//", StringComparison.Ordinal))
        {
            list.Add(new BreadcrumbSegment("/", "/"));
            string[] parts = raw.Split('/', StringSplitOptions.RemoveEmptyEntries);
            string acc = "";
            for (int i = 0; i < parts.Length; i++)
            {
                acc += "/" + parts[i];
                list.Add(new BreadcrumbSegment(parts[i], acc));
            }
            return list;
        }

        string norm = NormalizePath(raw);
        if (norm.StartsWith(@"\\", StringComparison.Ordinal))
        {
            string[] parts = norm[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return list;
            string acc = @"\\" + parts[0];
            list.Add(new BreadcrumbSegment(acc, acc));
            for (int i = 1; i < parts.Length; i++)
            {
                acc += "\\" + parts[i];
                list.Add(new BreadcrumbSegment(parts[i], acc));
            }
            return list;
        }

        if (norm.Length >= 2 && char.IsAsciiLetter(norm[0]) && norm[1] == ':')
        {
            char drive = char.ToUpperInvariant(norm[0]);
            string root = $"{drive}:\\";
            list.Add(new BreadcrumbSegment($"{drive}:", root));
            string rest = norm.Length > 2 ? norm[2..].Trim('\\') : "";
            if (rest.Length > 0)
            {
                string[] parts = rest.Split('\\', StringSplitOptions.RemoveEmptyEntries);
                string acc = root.TrimEnd('\\');
                for (int i = 0; i < parts.Length; i++)
                {
                    acc += "\\" + parts[i];
                    list.Add(new BreadcrumbSegment(parts[i], acc));
                }
            }
            return list;
        }

        list.Add(new BreadcrumbSegment(norm, norm));
        return list;
    }

    /// <summary>
    /// True if `input` looks like something address-bar completion can work on:
    /// absolute path, drive root (`C:`), or leading `\` / `/`.
    /// </summary>
    public static bool IsCompletable(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return false;
        string p = input.Trim();
        if (p.StartsWith('\\') || p.StartsWith('/')) return true;
        if (p.Length == 2 && char.IsAsciiLetter(p[0]) && p[1] == ':') return true;
        if (p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && (p[2] == '\\' || p[2] == '/')) return true;
        return false;
    }

    /// <summary>
    /// Expands surrounding quotes, `file://` URIs, `%ENV%` variables, and leading `~` home paths.
    /// </summary>
    public static string ExpandPathTokens(string rawText)
    {
        string s = rawText.Trim().Trim('"');
        if (s.Length == 0) return s;

        if (s.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(s, UriKind.Absolute, out var uri)
            && uri.IsFile)
        {
            s = uri.LocalPath;
        }

        if (s.Contains('%'))
            s = Environment.ExpandEnvironmentVariables(s);

        if (s == "~" || s.StartsWith("~/", StringComparison.Ordinal) || s.StartsWith("~\\", StringComparison.Ordinal))
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home))
                s = s.Length == 1 ? home : Path.Combine(home, s[2..]);
        }

        return s.Trim().Trim('"');
    }

    /// <summary>
    /// Resolves any user-entered file or folder path (quoted, `file://` URI, `%ENV%`, `~`,
    /// `@alias`, UNC, bare drive `D:`, or relative to `currentDirectory`) to a normalized full path.
    /// </summary>
    public static string ResolveCandidatePath(
        string rawText,
        string? currentDirectory,
        IReadOnlyDictionary<string, string>? aliases)
    {
        string expanded = ExpandPathTokens(rawText);
        if (expanded.Length == 0) return "";

        string resolved = expanded;
        if (expanded.StartsWith('@'))
        {
            int sep = expanded.IndexOfAny(['\\', '/']);
            string aliasName = sep < 0 ? expanded[1..] : expanded[1..sep];
            if (aliases is not null && aliases.TryGetValue(aliasName, out string? target))
                resolved = sep < 0 ? target : Path.Combine(target, expanded[(sep + 1)..]);
        }

        string norm = NormalizePath(resolved);
        if (!IsPlainPlace(norm) && !string.IsNullOrWhiteSpace(currentDirectory))
        {
            try
            {
                return Path.GetFullPath(Path.Combine(currentDirectory, norm));
            }
            catch
            {
                return norm;
            }
        }

        return norm;
    }

    /// <summary>
    /// Lexical normalization preserving verbatim `\\?\` paths.
    /// </summary>
    public static string NormalizePath(string input, char defaultDrive = 'C')
    {
        string s = input.Trim().Trim('"');
        if (s.Length == 0) return s;

        // Preserve verbatim paths untouched
        if (s.StartsWith(@"\\?\", StringComparison.Ordinal))
            return s;

        bool isUnc = s.StartsWith(@"\\", StringComparison.Ordinal) || s.StartsWith("//", StringComparison.Ordinal);
        string slashed = s.Replace('/', '\\');

        if (isUnc)
        {
            string rest = slashed[2..];
            while (rest.Contains(@"\\", StringComparison.Ordinal))
                rest = rest.Replace(@"\\", @"\", StringComparison.Ordinal);
            return @"\\" + rest;
        }

        // Single leading backslash like `\Users\me` resolves against default drive root
        if (slashed.StartsWith('\\') && !slashed.StartsWith(@"\\", StringComparison.Ordinal))
            slashed = $"{char.ToUpperInvariant(defaultDrive)}:{slashed}";

        // Collapse duplicate slashes after drive prefix; bare drive `D:` -> `D:\`
        if (slashed.Length >= 2 && char.IsAsciiLetter(slashed[0]) && slashed[1] == ':')
        {
            char drive = char.ToUpperInvariant(slashed[0]);
            if (slashed.Length == 2)
                return $"{drive}:\\";
            string rest = slashed[2..];
            while (rest.Contains(@"\\", StringComparison.Ordinal))
                rest = rest.Replace(@"\\", @"\", StringComparison.Ordinal);
            return $"{drive}:{rest}";
        }

        return slashed;
    }

    /// <summary>
    /// Extracts the server name if `path` is a UNC server root (`\\server` or `\\server\`), otherwise null.
    /// </summary>
    public static string? TryGetUncServerRoot(string path)
    {
        string p = path.Replace('/', '\\');
        if (!p.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        string body = p[2..].TrimEnd('\\');
        if (body.Length == 0 || body.Contains('\\')) return null;
        return body;
    }

    public static bool HasTrailingSeparator(string rawText)
    {
        string t = rawText.Trim().Trim('"');
        return t.EndsWith('\\') || t.EndsWith('/');
    }

    /// <summary>
    /// True when a path skipped by plain-place heuristics (UNC below share root or resolved `@alias\sub`)
    /// could still point to a file that should open in its default app instead of failing as an invalid folder.
    /// </summary>
    public static bool PlainPlaceMayBeFile(string resolvedPath, string rawText)
    {
        if (HasTrailingSeparator(rawText))
            return false;

        string t = rawText.Trim().Trim('"');
        if (t.StartsWith('@'))
        {
            // Must resolve to an absolute path with a parent directory
            string norm = NormalizePath(resolvedPath);
            bool isAbs = norm.StartsWith(@"\\", StringComparison.Ordinal)
                || (norm.Length >= 3 && char.IsAsciiLetter(norm[0]) && norm[1] == ':' && norm[2] == '\\');
            if (!isAbs) return false;
            string trimmed = norm.TrimEnd('\\');
            int lastSep = trimmed.LastIndexOf('\\');
            return lastSep > 2;
        }

        if (t.StartsWith(@"\\", StringComparison.Ordinal) || t.StartsWith("//", StringComparison.Ordinal))
        {
            string norm = NormalizePath(resolvedPath);
            if (TryGetUncServerRoot(norm) is not null) return false;
            // Count segments after `\\`: server (1), share (2), item below share (> 2)
            string[] segs = norm[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            return segs.Length > 2;
        }

        return false;
    }

    /// <summary>
    /// Classifies user-submitted address bar input respecting strict security boundaries:
    /// `fromCompletion` and `pickerOpen` NEVER allow launching files/commands.
    /// </summary>
    public static AddressResolution ClassifyInput(
        string rawText,
        IReadOnlyDictionary<string, string>? aliases,
        bool fromCompletion,
        bool pickerOpen,
        bool addressCommandsEnabled,
        bool hasOpenDirectory)
    {
        string trimmed = rawText.Trim();
        if (trimmed.Length == 0)
            return new AddressResolution(AddressResolutionKind.Empty, "", false);

        string resolved = trimmed;
        if (trimmed.StartsWith('@'))
        {
            int sep = trimmed.IndexOfAny(['\\', '/']);
            string aliasName = sep < 0 ? trimmed[1..] : trimmed[1..sep];
            if (aliases is not null && aliases.TryGetValue(aliasName, out string? target))
            {
                resolved = sep < 0 ? target : Path.Combine(target, trimmed[(sep + 1)..]);
            }
            else if (sep < 0)
            {
                return new AddressResolution(AddressResolutionKind.AliasLookup, trimmed, false);
            }
        }

        string norm = NormalizePath(resolved);
        bool isPlainPlace = IsPlainPlace(norm);

        if (fromCompletion || pickerOpen)
            return new AddressResolution(AddressResolutionKind.PlainPlace, norm, false);

        if (PlainPlaceMayBeFile(norm, rawText))
            return new AddressResolution(AddressResolutionKind.PotentialFile, norm, true);

        if (isPlainPlace)
        {
            // Local absolute file path without trailing slash may also open a file
            if (!HasTrailingSeparator(rawText) && norm.Length > 3 && norm[1] == ':' && !norm.StartsWith(@"\\", StringComparison.Ordinal))
                return new AddressResolution(AddressResolutionKind.PotentialFile, norm, true);
            return new AddressResolution(AddressResolutionKind.PlainPlace, norm, false);
        }

        bool cmdAllowed = addressCommandsEnabled && (hasOpenDirectory || !isPlainPlace);
        return new AddressResolution(AddressResolutionKind.CommandOrRelative, norm, cmdAllowed);
    }

    public static bool IsPlainPlace(string normalizedPath)
    {
        if (string.IsNullOrEmpty(normalizedPath)) return false;
        if (normalizedPath.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        if (normalizedPath.Length >= 2 && char.IsAsciiLetter(normalizedPath[0]) && normalizedPath[1] == ':') return true;
        return false;
    }

    /// <summary>
    /// Prefix suggestions for the address bar from visited folders:
    /// for `\` or `\\nas`, yields the next segment (`\\nas.protek.dk`) as well as the full visited path.
    /// Ranked: next-segment hints first, then recency (`LastVisitedMs`), then `VisitCount`.
    /// Deduplicated case-insensitively without trailing separators.
    /// </summary>
    public static List<string> SuggestPrefixes(IReadOnlyList<FolderVisit> visits, string query, int limit = MaxSuggestions)
    {
        string q = query.Trim().Replace('/', '\\').ToLowerInvariant();
        if (q.Length == 0 || limit <= 0)
            return [];

        string qTrimmed = q.TrimEnd('\\');
        var ranked = new List<(bool IsNext, long LastMs, uint Count, string Path)>();

        void Push(bool isNext, FolderVisit visit, string candidate)
        {
            string k = Key(candidate);
            if (k.Length == 0) return;

            for (int i = 0; i < ranked.Count; i++)
            {
                if (Key(ranked[i].Path) == k)
                {
                    var ex = ranked[i];
                    ranked[i] = (ex.IsNext || isNext, Math.Max(ex.LastMs, visit.LastVisitedMs), Math.Max(ex.Count, visit.VisitCount), ex.Path);
                    return;
                }
            }
            ranked.Add((isNext, visit.LastVisitedMs, visit.VisitCount, candidate));
        }

        for (int i = 0; i < visits.Count; i++)
        {
            var v = visits[i];
            string full = v.Path.Replace('/', '\\');
            string fullTrimmed = full.TrimEnd('\\');
            string fullLower = fullTrimmed.ToLowerInvariant();

            if (!fullLower.StartsWith(q, StringComparison.Ordinal))
                continue;

            int searchFrom = fullLower.StartsWith(@"\\", StringComparison.Ordinal) && q.Length <= 2 ? 2 : q.Length;
            if (searchFrom < fullTrimmed.Length)
            {
                int rel = fullTrimmed.IndexOf('\\', searchFrom);
                if (rel >= 0)
                {
                    string nextSeg = fullTrimmed[..rel];
                    if (nextSeg.Length > 0 && nextSeg.Length > qTrimmed.Length)
                        Push(true, v, nextSeg);
                }
            }

            if (fullTrimmed.Length > qTrimmed.Length || q.EndsWith('\\'))
                Push(false, v, v.Path);
        }

        ranked.Sort((a, b) =>
        {
            int c = b.IsNext.CompareTo(a.IsNext);
            if (c != 0) return c;
            c = b.LastMs.CompareTo(a.LastMs);
            if (c != 0) return c;
            return b.Count.CompareTo(a.Count);
        });

        int take = Math.Min(limit, ranked.Count);
        var result = new List<string>(take);
        for (int i = 0; i < take; i++)
            result.Add(ranked[i].Path);
        return result;
    }

    /// <summary>
    /// Merges history prefix suggestions with live filesystem/UNC share results, deduplicated case-insensitively.
    /// </summary>
    public static List<string> MergeSuggestions(IReadOnlyList<string> history, IReadOnlyList<string> live, int limit = MaxSuggestions)
    {
        var merged = new List<string>(Math.Min(limit, history.Count + live.Count));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Append(IReadOnlyList<string> src)
        {
            for (int i = 0; i < src.Count && merged.Count < limit; i++)
            {
                string key = Key(src[i]);
                if (key.Length > 0 && seen.Add(key))
                    merged.Add(src[i]);
            }
        }

        Append(history);
        Append(live);
        return merged;
    }

    private static string Key(string path) => path.Replace('/', '\\').TrimEnd('\\').ToLowerInvariant();
}
