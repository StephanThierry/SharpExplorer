using System.Text;

namespace SharpExplorer.Core.Cache;

/// <summary>
/// Two-tier thumbnail cache (in-memory LRU + atomic FNV-1a-keyed persistent disk cache)
/// matching PLAN.md. Tracks byte capacity and evicts least-recently-used items automatically.
/// </summary>
public sealed class ThumbnailCache
{
    private readonly long _maxMemoryBytes;
    private readonly string? _diskCacheDir;
    private readonly object _lock = new();
    private readonly Dictionary<ulong, LinkedListNode<CacheEntry>> _map = [];
    private readonly LinkedList<CacheEntry> _lru = new();
    private long _currentMemoryBytes;

    private sealed record CacheEntry(ulong Key, byte[] Data);

    public ThumbnailCache(long maxMemoryBytes = 32L * 1024 * 1024, string? diskCacheDir = null)
    {
        _maxMemoryBytes = Math.Max(1024, maxMemoryBytes);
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
        // FNV-1a 64-bit hash
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        ulong hash = offsetBasis;

        string norm = fullPath.Replace('/', '\\').ToLowerInvariant();
        foreach (byte b in Encoding.UTF8.GetBytes(norm))
        {
            hash ^= b;
            hash *= prime;
        }
        foreach (byte b in BitConverter.GetBytes(modifiedUtcTicks))
        {
            hash ^= b;
            hash *= prime;
        }
        foreach (byte b in BitConverter.GetBytes(pixelSize))
        {
            hash ^= b;
            hash *= prime;
        }
        return hash;
    }

    public bool TryGet(ulong key, out byte[] data)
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

        if (!string.IsNullOrEmpty(_diskCacheDir))
        {
            string file = Path.Combine(_diskCacheDir, $"{key:x16}.th");
            if (File.Exists(file))
            {
                try
                {
                    data = File.ReadAllBytes(file);
                    PutMemoryOnly(key, data);
                    return true;
                }
                catch
                {
                    // Treat corrupt/locked disk entry as miss
                }
            }
        }

        data = [];
        return false;
    }

    public void Put(ulong key, byte[] data)
    {
        PutMemoryOnly(key, data);
        if (!string.IsNullOrEmpty(_diskCacheDir))
        {
            try
            {
                string file = Path.Combine(_diskCacheDir, $"{key:x16}.th");
                string tmp = file + ".tmp";
                File.WriteAllBytes(tmp, data);
                File.Move(tmp, file, overwrite: true);
            }
            catch
            {
                // Best-effort disk cache write
            }
        }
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
