using System.Buffers;

namespace SharpExplorer.Core.Model;

/// <summary>
/// Contiguous UTF-16 character arena holding entry names with zero per-entry string allocations
/// in hot listing, sorting, filtering, and rendering loops.
/// </summary>
public sealed class NameArena
{
    private char[] _buffer;
    private int _length;

    public NameArena(int initialCapacity = 4096)
    {
        _buffer = new char[Math.Max(256, initialCapacity)];
    }

    public int Length => _length;

    public void Clear() => _length = 0;

    public (int Offset, int Length) Append(ReadOnlySpan<char> name)
    {
        int len = name.Length;
        EnsureCapacity(_length + len);
        int offset = _length;
        name.CopyTo(_buffer.AsSpan(offset, len));
        _length += len;
        return (offset, len);
    }

    public ReadOnlySpan<char> GetSpan(int offset, int length) => _buffer.AsSpan(offset, length);

    public string GetString(int offset, int length) => new(_buffer, offset, length);

    private void EnsureCapacity(int required)
    {
        if (required <= _buffer.Length) return;
        int next = _buffer.Length;
        while (next < required) next *= 2;
        Array.Resize(ref _buffer, next);
    }
}

/// <summary>
/// Capped, case-insensitive extension intern table (ID 0 = no extension / folder / dotfile).
/// </summary>
public sealed class ExtensionTable
{
    public const ushort NoneId = 0;
    private const int MaxInterned = 4096;

    private readonly List<string> _values = [""];
    private readonly Dictionary<string, ushort> _lookup = new(StringComparer.OrdinalIgnoreCase);

    public int Count => _values.Count;

    public void Clear()
    {
        _values.Clear();
        _values.Add("");
        _lookup.Clear();
    }

    /// <summary>
    /// Computes Unicode-safe stem length (dotfiles like ".gitignore" are treated as extensionless)
    /// and interns the lowercase extension without leading dot.
    /// </summary>
    public (int StemLength, ushort ExtensionId) InternFromName(ReadOnlySpan<char> name, bool isDirectory)
    {
        if (isDirectory || name.IsEmpty)
            return (name.Length, NoneId);

        int dot = name.LastIndexOf('.');
        // Leading dot only (e.g., ".gitignore") or trailing dot ("foo.") has no extension
        if (dot <= 0 || dot == name.Length - 1)
            return (name.Length, NoneId);

        ReadOnlySpan<char> extSpan = name[(dot + 1)..];
        ushort id = InternExtension(extSpan);
        return (dot, id);
    }

    public ushort InternExtension(ReadOnlySpan<char> extNoDot)
    {
        if (extNoDot.IsEmpty || extNoDot.Length > 32)
            return NoneId;

        Span<char> lower = stackalloc char[extNoDot.Length];
        for (int i = 0; i < extNoDot.Length; i++)
            lower[i] = char.ToLowerInvariant(extNoDot[i]);

        // Use alternate lookup to avoid allocating a string when already interned
        var alt = _lookup.GetAlternateLookup<ReadOnlySpan<char>>();
        if (alt.TryGetValue(lower, out ushort existing))
            return existing;

        if (_values.Count >= MaxInterned)
            return NoneId;

        string extStr = new(lower);
        ushort id = (ushort)_values.Count;
        _values.Add(extStr);
        _lookup[extStr] = id;
        return id;
    }

    public ushort TryFind(ReadOnlySpan<char> extNoDot)
    {
        if (extNoDot.IsEmpty) return NoneId;
        var alt = _lookup.GetAlternateLookup<ReadOnlySpan<char>>();
        return alt.TryGetValue(extNoDot, out ushort id) ? id : NoneId;
    }

    public string GetExtension(ushort id) => id < _values.Count ? _values[id] : "";
}
