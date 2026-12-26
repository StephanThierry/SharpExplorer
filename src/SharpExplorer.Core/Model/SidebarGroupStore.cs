namespace SharpExplorer.Core.Model;

public sealed class SidebarGroup
{
    public string Name { get; set; } = "";
    public List<string> Paths { get; set; } = [];
    public bool Collapsed { get; set; } = false;

    public SidebarGroup Clone() => new()
    {
        Name = Name,
        Paths = [.. Paths],
        Collapsed = Collapsed,
    };
}

/// <summary>
/// Manages user-defined custom sidebar folder groups (OneCommander / rustyfiles style),
/// including rename/move path tracking so group entries stay valid after renames.
/// </summary>
public sealed class SidebarGroupStore
{
    private readonly List<SidebarGroup> _groups = [];

    public IReadOnlyList<SidebarGroup> Groups => _groups;

    public void LoadFrom(IEnumerable<SidebarGroup>? groups)
    {
        _groups.Clear();
        if (groups is null) return;
        foreach (var g in groups)
        {
            if (g is not null && !string.IsNullOrWhiteSpace(g.Name))
                _groups.Add(g.Clone());
        }
    }

    public List<SidebarGroup> Export()
    {
        var list = new List<SidebarGroup>(_groups.Count);
        for (int i = 0; i < _groups.Count; i++)
            list.Add(_groups[i].Clone());
        return list;
    }

    public SidebarGroup? AddGroup(string name)
    {
        string trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) return null;
        var existing = Find(trimmed);
        if (existing is not null) return existing;
        var g = new SidebarGroup { Name = trimmed };
        _groups.Add(g);
        return g;
    }

    public bool RemoveGroup(string name)
    {
        int idx = FindIndex(name);
        if (idx < 0) return false;
        _groups.RemoveAt(idx);
        return true;
    }

    public bool RenameGroup(string oldName, string newName)
    {
        string trimmed = (newName ?? "").Trim();
        if (trimmed.Length == 0) return false;
        int idx = FindIndex(oldName);
        if (idx < 0) return false;
        int clash = FindIndex(trimmed);
        if (clash >= 0 && clash != idx) return false;
        _groups[idx].Name = trimmed;
        return true;
    }

    public bool AddPath(string groupName, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var g = Find(groupName) ?? AddGroup(groupName);
        if (g is null) return false;

        string norm = Normalize(path);
        for (int i = 0; i < g.Paths.Count; i++)
        {
            if (string.Equals(Normalize(g.Paths[i]), norm, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        g.Paths.Add(path.Trim());
        return true;
    }

    public bool RemovePath(string groupName, string path)
    {
        var g = Find(groupName);
        if (g is null) return false;
        string norm = Normalize(path);
        for (int i = 0; i < g.Paths.Count; i++)
        {
            if (string.Equals(Normalize(g.Paths[i]), norm, StringComparison.OrdinalIgnoreCase))
            {
                g.Paths.RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    public bool ToggleCollapsed(string groupName)
    {
        var g = Find(groupName);
        if (g is null) return false;
        g.Collapsed = !g.Collapsed;
        return g.Collapsed;
    }

    public int FollowMoveOrRename(string oldPath, string newPath)
    {
        if (string.IsNullOrWhiteSpace(oldPath) || string.IsNullOrWhiteSpace(newPath))
            return 0;

        string oldNorm = Normalize(oldPath);
        string oldPrefix = oldNorm + "\\";
        int updated = 0;

        for (int g = 0; g < _groups.Count; g++)
        {
            var paths = _groups[g].Paths;
            for (int i = 0; i < paths.Count; i++)
            {
                string curNorm = Normalize(paths[i]);
                if (string.Equals(curNorm, oldNorm, StringComparison.OrdinalIgnoreCase))
                {
                    paths[i] = newPath;
                    updated++;
                }
                else if (curNorm.StartsWith(oldPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    paths[i] = newPath.TrimEnd('\\', '/') + curNorm[oldNorm.Length..];
                    updated++;
                }
            }
        }

        return updated;
    }

    private SidebarGroup? Find(string name)
    {
        int idx = FindIndex(name);
        return idx >= 0 ? _groups[idx] : null;
    }

    private int FindIndex(string name)
    {
        string trimmed = (name ?? "").Trim();
        for (int i = 0; i < _groups.Count; i++)
        {
            if (string.Equals(_groups[i].Name, trimmed, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private static string Normalize(string path) => path.Trim().Replace('/', '\\').TrimEnd('\\');
}
