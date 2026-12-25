namespace SharpExplorer.Core.Listing;

/// <summary>
/// Precomputed flat byte-weight arena for ultra-fast, zero-allocation natural sorting across 100k+ entries.
/// Encodes ASCII/Unicode folded characters and big-endian numeric runs so natural comparison is a single
/// Span.SequenceCompareTo call (single source of order — never mixing collators).
/// </summary>
public sealed class NameKeys
{
    private byte[] _arena;
    private int _arenaLength;
    private int[] _offsets;
    private int[] _lengths;
    private int _count;

    public NameKeys(int initialEntries = 256, int initialBytes = 8192)
    {
        _arena = new byte[Math.Max(1024, initialBytes)];
        _offsets = new int[Math.Max(64, initialEntries)];
        _lengths = new int[Math.Max(64, initialEntries)];
    }

    public int Count => _count;

    public void Clear()
    {
        _arenaLength = 0;
        _count = 0;
    }

    public int Append(ReadOnlySpan<char> name)
    {
        int index = _count;
        EnsureEntryCapacity(index + 1);

        int start = _arenaLength;
        int i = 0;
        while (i < name.Length)
        {
            char ch = name[i];
            if (ch is >= '0' and <= '9')
            {
                // Natural number run: tag 0x02 + length-bucket + significant digits
                int runStart = i;
                while (i < name.Length && name[i] is >= '0' and <= '9') i++;
                int sigStart = runStart;
                while (sigStart < i - 1 && name[sigStart] == '0') sigStart++;
                int sigLen = i - sigStart;

                // Marker 0x02 sorts digits before letters (0x03+)
                WriteByte(0x02);
                // Length prefix (up to 255 digits in one byte, larger clamped safely)
                int lenHeader = Math.Min(sigLen, 255);
                WriteByte((byte)lenHeader);
                for (int d = sigStart; d < i; d++)
                    WriteByte((byte)name[d]);
                // Tie-breaker on leading-zero count (fewer leading zeros first)
                WriteByte(0x01);
                WriteByte((byte)Math.Min(sigStart - runStart, 255));
            }
            else
            {
                char folded = FoldChar(ch);
                if (folded < 0x80)
                {
                    WriteByte(0x03);
                    WriteByte((byte)folded);
                }
                else
                {
                    WriteByte(0x04);
                    WriteByte((byte)(folded >> 8));
                    WriteByte((byte)(folded & 0xFF));
                }
                i++;
            }
        }

        _offsets[index] = start;
        _lengths[index] = _arenaLength - start;
        _count = index + 1;
        return index;
    }

    public ReadOnlySpan<byte> GetKey(int index) => _arena.AsSpan(_offsets[index], _lengths[index]);

    public int Compare(int a, int b)
    {
        var ka = _arena.AsSpan(_offsets[a], _lengths[a]);
        var kb = _arena.AsSpan(_offsets[b], _lengths[b]);
        return ka.SequenceCompareTo(kb);
    }

    private static char FoldChar(char c)
    {
        if (c is >= 'A' and <= 'Z') return (char)(c + 32);
        // Turkish dotted/dotless I normalization for consistent locale-safe collation
        if (c == 'İ') return 'i';
        if (c == 'I') return 'i';
        return char.ToLowerInvariant(c);
    }

    private void WriteByte(byte value)
    {
        if (_arenaLength >= _arena.Length)
            Array.Resize(ref _arena, _arena.Length * 2);
        _arena[_arenaLength++] = value;
    }

    private void EnsureEntryCapacity(int required)
    {
        if (required <= _offsets.Length) return;
        int next = _offsets.Length * 2;
        while (next < required) next *= 2;
        Array.Resize(ref _offsets, next);
        Array.Resize(ref _lengths, next);
    }
}
