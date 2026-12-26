namespace SharpExplorer.Core.Model;

public sealed record PinEntry(string Path, string? CustomLabel = null)
{
    public string BaseName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(CustomLabel))
                return CustomLabel;
            string trimmed = Path.TrimEnd('\\', '/');
            string fileName = System.IO.Path.GetFileName(trimmed);
            if (!string.IsNullOrEmpty(fileName))
                return fileName;
            if (trimmed.Length == 2 && trimmed[1] == ':')
                return trimmed + "\\";
            return string.IsNullOrEmpty(trimmed) ? Path : trimmed;
        }
    }
}

/// <summary>
/// Tags, Pins, and `@alias` manager matching PLAN.md:
/// - Tags follow renames/moves and support boolean `AND`/`OR`/`NOT` queries.
/// - Pins disambiguate duplicate names with `(Parent)` and follow folder renames/merges.
/// - `@alias` validation rejects invalid chars and case-insensitive duplicates.
/// </summary>
public sealed class TagAndPinStore
{
    private readonly Dictionary<string, HashSet<string>> _tagsByPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PinEntry> _pins = [];
    private readonly Dictionary<string, string> _aliases = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<PinEntry> Pins => _pins;
    public IReadOnlyDictionary<string, string> Aliases => _aliases;

    public void AddTag(string path, string tag)
    {
        string key = Normalize(path);
        if (!_tagsByPath.TryGetValue(key, out var set))
        {
            set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _tagsByPath[key] = set;
        }
        set.Add(tag.Trim());
    }

    public IReadOnlyCollection<string> GetTags(string path)
        => _tagsByPath.TryGetValue(Normalize(path), out var set) ? set : [];

    public void FollowMoveOrRename(string oldPath, string newPath)
    {
        string oldKey = Normalize(oldPath);
        string newKey = Normalize(newPath);

        if (_tagsByPath.Remove(oldKey, out var tags))
            _tagsByPath[newKey] = tags;

        string oldPrefix = oldKey + "\\";
        var childMoves = new List<(string OldKey, string NewKey, HashSet<string> Tags)>();
        foreach (var kv in _tagsByPath)
        {
            if (kv.Key.StartsWith(oldPrefix, StringComparison.OrdinalIgnoreCase))
                childMoves.Add((kv.Key, newKey + kv.Key[oldKey.Length..], kv.Value));
        }
        foreach (var move in childMoves)
        {
            _tagsByPath.Remove(move.OldKey);
            _tagsByPath[move.NewKey] = move.Tags;
        }

        for (int i = 0; i < _pins.Count; i++)
        {
            string pk = Normalize(_pins[i].Path);
            if (pk.Equals(oldKey, StringComparison.OrdinalIgnoreCase))
            {
                _pins[i] = _pins[i] with { Path = newPath };
            }
            else if (pk.StartsWith(oldKey + "\\", StringComparison.OrdinalIgnoreCase))
            {
                _pins[i] = _pins[i] with { Path = newPath + _pins[i].Path[oldKey.Length..] };
            }
        }
    }

    /// <summary>Evaluates boolean tag queries such as `work AND urgent`, `photo OR video`, or `NOT temp`.</summary>
    public bool MatchesTagQuery(string path, string query)
    {
        var tags = GetTags(path);
        string q = query.Trim();
        if (q.StartsWith("tag:", StringComparison.OrdinalIgnoreCase)) q = q[4..].Trim();
        if (string.IsNullOrEmpty(q)) return true;

        var orGroups = q.Split([" OR ", " or "], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var group in orGroups)
        {
            var andTerms = group.Split([" AND ", " and "], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            bool groupOk = true;
            foreach (var rawTerm in andTerms)
            {
                string term = rawTerm.Trim();
                if (term.StartsWith("NOT ", StringComparison.OrdinalIgnoreCase))
                {
                    string neg = term[4..].Trim();
                    if (tags.Contains(neg)) { groupOk = false; break; }
                }
                else if (term.StartsWith('-'))
                {
                    if (tags.Contains(term[1..].Trim())) { groupOk = false; break; }
                }
                else if (!tags.Contains(term))
                {
                    groupOk = false;
                    break;
                }
            }
            if (groupOk) return true;
        }
        return false;
    }

    public void AddPin(string path, string? customLabel = null)
    {
        string norm = Normalize(path);
        if (_pins.Any(p => Normalize(p.Path).Equals(norm, StringComparison.OrdinalIgnoreCase))) return;
        _pins.Add(new PinEntry(path, customLabel));
    }

    public bool IsPinned(string path)
    {
        string norm = Normalize(path);
        return _pins.Any(p => Normalize(p.Path).Equals(norm, StringComparison.OrdinalIgnoreCase));
    }

    public bool RemovePin(string path)
    {
        string norm = Normalize(path);
        for (int i = 0; i < _pins.Count; i++)
        {
            if (Normalize(_pins[i].Path).Equals(norm, StringComparison.OrdinalIgnoreCase))
            {
                _pins.RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    /// <summary>Returns display labels for pins, appending `(Parent)` whenever two pins share a base name.</summary>
    public List<(string Path, string DisplayLabel)> GetDisambiguatedPins()
    {
        var counts = _pins
            .GroupBy(p => p.BaseName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var result = new List<(string, string)>(_pins.Count);
        foreach (var p in _pins)
        {
            string label = p.BaseName;
            if (counts.TryGetValue(label, out int c) && c > 1)
            {
                string? parent = System.IO.Path.GetDirectoryName(p.Path.TrimEnd('\\', '/'));
                string parentName = string.IsNullOrEmpty(parent) ? "" : System.IO.Path.GetFileName(parent.TrimEnd('\\', '/'));
                if (string.IsNullOrEmpty(parentName) && !string.IsNullOrEmpty(parent))
                    parentName = parent.TrimEnd('\\', '/');
                if (!string.IsNullOrEmpty(parentName))
                    label = $"{label} ({parentName})";
            }
            result.Add((p.Path, label));
        }
        return result;
    }

    public string? TryAddAlias(string aliasName, string targetPath)
    {
        string name = aliasName.Trim().TrimStart('@');
        if (string.IsNullOrEmpty(name)) return "Alias name cannot be empty.";
        if (name.IndexOfAny(['\\', '/', ' ', ':', '"', '<', '>', '|', '?', '*']) >= 0)
            return "Alias name contains invalid characters.";
        if (_aliases.ContainsKey(name))
            return $"Alias '@{name}' already exists.";
        _aliases[name] = targetPath;
        return null;
    }

    private static string Normalize(string p) => p.Replace('/', '\\').TrimEnd('\\');
}
