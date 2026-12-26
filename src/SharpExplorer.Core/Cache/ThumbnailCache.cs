using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace SharpExplorer.Core.Cache;

/// <summary>
/// Two-tier thumbnail cache (optional in-memory LRU + atomic FNV-1a-verified persistent disk cache)
/// with 16-byte integrity header (`"SETH"`, version, FNV-1a 64-bit checksum), zero-alloc `ComputeKey`,
/// and automatic 512 MB / 30-day disk quota eviction.
/// </summary>
public sealed class ThumbnailCache
{
    public const int DiskHeaderSize = 16;
    public const byte DiskFormatVersion = 2;

    private static ReadOnlySpan<byte> DiskMagic => "SETH"u8;

    private readonly long _maxMemoryBytes;
    private readonly long _maxDiskBytes;
    private readonly int _maxDiskAgeDays;
    private readonly bool _cacheInMemory;
    private readonly string? _diskCacheDir;
    private readonly object _lock = new();
    private readonly Dictionary<ulong, LinkedListNode<CacheEntry>> _map = [];
    private readonly LinkedList<CacheEntry> _lru = new();
    private long _currentMemoryBytes;
    private int _writesSinceQuotaCheck;

    private sealed record CacheEntry(ulong Key, byte[] Data);

    public ThumbnailCache(
        long maxMemoryBytes = 32L * 1024 * 1024,
        string? diskCacheDir = null,
        bool cacheInMemory = true,
        long maxDiskBytes = 512L * 1024 * 1024,
        int maxDiskAgeDays = 30)
    {
        _maxMemoryBytes = Math.Max(1024, maxMemoryBytes);
        _maxDiskBytes = Math.Max(1024 * 1024, maxDiskBytes);
        _maxDiskAgeDays = Math.Max(1, maxDiskAgeDays);
        _cacheInMemory = cacheInMemory;
        _diskCacheDir = diskCacheDir;
        if (!string.IsNullOrEmpty(_diskCacheDir))
            Directory.CreateDirectory(_diskCacheDir);
    }

    public int MemoryCount { get { lock (_lock) return _map.Count; } }
    public long CurrentMemoryBytes { get { lock (_lock) return _currentMemoryBytes; } }

    public static bool IsSupportedImageExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext)) return false;
        return ext.TrimStart('.').ToLowerInvariant() is
            "jpg" or "jpeg" or "png" or "webp" or "bmp" or "gif" or "ico" or "jfif";
    }

    public static bool IsSvgExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext)) return false;
        return ext.TrimStart('.').ToLowerInvariant() is "svg" or "svgz";
    }

    public static bool IsSupportedVideoExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext)) return false;
        return ext.TrimStart('.').ToLowerInvariant() is
            "mp4" or "mkv" or "mov" or "avi" or "webm" or "wmv" or "m4v"
            or "mpg" or "mpeg" or "ts" or "m2ts" or "mts" or "flv" or "3gp"
            or "ogv" or "vob" or "asf";
    }

    public static ulong ComputeKey(string fullPath, long modifiedUtcTicks, int pixelSize)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;

        ulong hash = offsetBasis;
        hash ^= DiskFormatVersion;
        hash *= prime;

        // Zero-alloc path normalization + UTF-8 FNV-1a via stackalloc (rent only for very long paths)
        int maxBytes = Encoding.UTF8.GetMaxByteCount(fullPath.Length);
        byte[]? rented = null;
        Span<byte> utf8Buf = maxBytes <= 512
            ? stackalloc byte[512]
            : (rented = ArrayPool<byte>.Shared.Rent(maxBytes));
        try
        {
            Span<char> charBuf = fullPath.Length <= 256 ? stackalloc char[fullPath.Length] : new char[fullPath.Length];
            for (int i = 0; i < fullPath.Length; i++)
            {
                char c = fullPath[i];
                if (c == '/') c = '\\';
                charBuf[i] = char.ToLowerInvariant(c);
            }

            int byteCount = Encoding.UTF8.GetBytes(charBuf, utf8Buf);
            for (int i = 0; i < byteCount; i++)
            {
                hash ^= utf8Buf[i];
                hash *= prime;
            }
        }
        finally
        {
            if (rented is not null)
                ArrayPool<byte>.Shared.Return(rented);
        }

        Span<byte> tail = stackalloc byte[12];
        BinaryPrimitives.WriteInt64LittleEndian(tail[..8], modifiedUtcTicks);
        BinaryPrimitives.WriteInt32LittleEndian(tail.Slice(8, 4), pixelSize);
        for (int i = 0; i < tail.Length; i++)
        {
            hash ^= tail[i];
            hash *= prime;
        }
        return hash;
    }

    public static ulong ComputePayloadChecksum(ReadOnlySpan<byte> payload)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        ulong hash = offsetBasis;
        for (int i = 0; i < payload.Length; i++)
        {
            hash ^= payload[i];
            hash *= prime;
        }
        return hash;
    }

    public bool TryGet(ulong key, out byte[] data)
    {
        if (_cacheInMemory)
        {
            lock (_lock)
            {
                if (_map.TryGetValue(key, out var node))
                {
                    _lru.Remove(node);
                    _lru.AddFirst(node);
                    data = node.Value.Data;
                    return true;
                }
            }
        }

        if (!string.IsNullOrEmpty(_diskCacheDir))
        {
            string file = Path.Combine(_diskCacheDir, $"{key:x16}.th");
            if (File.Exists(file))
            {
                try
                {
                    byte[] raw = File.ReadAllBytes(file);
                    if (TryUnwrapVerifiedDiskEntry(raw, out byte[] payload))
                    {
                        if (_cacheInMemory)
                            PutMemoryOnly(key, payload);
                        data = payload;
                        return true;
                    }

                    // Corrupt or outdated header: remove bad cache file so caller regenerates cleanly
                    try { File.Delete(file); } catch { }
                }
                catch
                {
                    // Treat locked/unreadable entry as miss
                }
            }
        }

        data = [];
        return false;
    }

    public void Put(ulong key, byte[] data)
    {
        if (_cacheInMemory)
            PutMemoryOnly(key, data);

        if (!string.IsNullOrEmpty(_diskCacheDir))
        {
            try
            {
                byte[] wrapped = WrapWithHeader(data);
                string file = Path.Combine(_diskCacheDir, $"{key:x16}.th");
                string tmp = file + ".tmp";
                File.WriteAllBytes(tmp, wrapped);
                File.Move(tmp, file, overwrite: true);

                if (Interlocked.Increment(ref _writesSinceQuotaCheck) % 64 == 0)
                    _ = Task.Run(EnforceDiskQuota);
            }
            catch
            {
                // Best-effort disk cache write
            }
        }
    }

    public static byte[] WrapWithHeader(ReadOnlySpan<byte> payload)
    {
        byte[] buf = new byte[DiskHeaderSize + payload.Length];
        DiskMagic.CopyTo(buf.AsSpan(0, 4));
        buf[4] = DiskFormatVersion;
        buf[5] = 0;
        buf[6] = 0;
        buf[7] = 0;
        ulong checksum = ComputePayloadChecksum(payload);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(8, 8), checksum);
        payload.CopyTo(buf.AsSpan(DiskHeaderSize));
        return buf;
    }

    public static bool TryUnwrapVerifiedDiskEntry(ReadOnlySpan<byte> raw, out byte[] payload)
    {
        payload = [];
        if (raw.Length <= DiskHeaderSize)
            return false;
        if (!raw[..4].SequenceEqual(DiskMagic) || raw[4] != DiskFormatVersion)
            return false;

        ulong expected = BinaryPrimitives.ReadUInt64LittleEndian(raw.Slice(8, 8));
        ReadOnlySpan<byte> body = raw[DiskHeaderSize..];
        if (ComputePayloadChecksum(body) != expected)
            return false;

        payload = body.ToArray();
        return true;
    }

    public void EnforceDiskQuota()
    {
        if (string.IsNullOrEmpty(_diskCacheDir) || !Directory.Exists(_diskCacheDir))
            return;

        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-_maxDiskAgeDays);
            var files = new List<(FileInfo Info, long Size, DateTime WriteUtc)>();
            long total = 0;

            foreach (string path in Directory.EnumerateFiles(_diskCacheDir, "*.th"))
            {
                try
                {
                    var fi = new FileInfo(path);
                    if (fi.LastWriteTimeUtc < cutoff)
                    {
                        fi.Delete();
                        continue;
                    }
                    files.Add((fi, fi.Length, fi.LastWriteTimeUtc));
                    total += fi.Length;
                }
                catch { }
            }

            if (total <= _maxDiskBytes)
                return;

            files.Sort((a, b) => a.WriteUtc.CompareTo(b.WriteUtc));
            for (int i = 0; i < files.Count && total > _maxDiskBytes; i++)
            {
                try
                {
                    files[i].Info.Delete();
                    total -= files[i].Size;
                }
                catch { }
            }
        }
        catch { }
    }

    public (int FileCount, long TotalBytes) GetDiskCacheStats()
    {
        if (string.IsNullOrEmpty(_diskCacheDir) || !Directory.Exists(_diskCacheDir))
            return (0, 0);

        int count = 0;
        long bytes = 0;
        try
        {
            foreach (string path in Directory.EnumerateFiles(_diskCacheDir, "*.th"))
            {
                try
                {
                    bytes += new FileInfo(path).Length;
                    count++;
                }
                catch { }
            }
        }
        catch { }
        return (count, bytes);
    }

    public void ClearDiskCache()
    {
        lock (_lock)
        {
            _map.Clear();
            _lru.Clear();
            _currentMemoryBytes = 0;
        }

        if (string.IsNullOrEmpty(_diskCacheDir) || !Directory.Exists(_diskCacheDir))
            return;

        try
        {
            foreach (string path in Directory.EnumerateFiles(_diskCacheDir, "*.th"))
            {
                try { File.Delete(path); } catch { }
            }
            foreach (string path in Directory.EnumerateFiles(_diskCacheDir, "*.th.tmp"))
            {
                try { File.Delete(path); } catch { }
            }
        }
        catch { }
    }

    private void PutMemoryOnly(ulong key, byte[] data)
    {
        lock (_lock)
        {
            if (_map.TryGetValue(key, out var existing))
            {
                _currentMemoryBytes -= existing.Value.Data.Length;
                _lru.Remove(existing);
            }

            var node = new LinkedListNode<CacheEntry>(new CacheEntry(key, data));
            _lru.AddFirst(node);
            _map[key] = node;
            _currentMemoryBytes += data.Length;

            while (_currentMemoryBytes > _maxMemoryBytes && _lru.Last is { } tail)
            {
                _currentMemoryBytes -= tail.Value.Data.Length;
                _map.Remove(tail.Value.Key);
                _lru.RemoveLast();
            }
        }
    }
}
