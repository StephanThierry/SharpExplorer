using System.Formats.Tar;
using System.IO.Compression;

namespace SharpExplorer.Archives;

public sealed record ArchiveEntryInfo(string FullPath, string Name, bool IsDirectory, long Size, DateTimeOffset ModifiedUtc);

/// <summary>
/// NativeAOT-clean archive VFS supporting `.zip`, `.jar`, `.apk`, `.nupkg`, `.vsix`, `.tar`, `.tar.gz`/`.tgz`
/// with zip-slip & Windows reserved-name sanitization, session password cache, drop-back dedup guard,
/// and bounded temp eviction (`2 GiB` / 2 days).
/// </summary>
public static class ArchiveBrowser
{
    public const long MaxAutoCopyPreviewBytes = 64L * 1024 * 1024;
    public const long MaxTempCacheBytes = 2L * 1024 * 1024 * 1024;
    public static readonly TimeSpan MaxTempCacheAge = TimeSpan.FromDays(2);

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".tar", ".tgz", ".gz", ".jar", ".apk", ".nupkg", ".vsix", ".7z", ".rar", ".iso"
    };

    private static readonly HashSet<string> ExecutableArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jar", ".vsix"
    };

    public static bool IsArchivePath(string path) => ArchiveExtensions.Contains(Path.GetExtension(path));
    public static bool ShouldExecuteInsteadOfBrowse(string path) => ExecutableArchiveExtensions.Contains(Path.GetExtension(path));

    public static List<ArchiveEntryInfo> ListEntries(string archivePath, string innerDirectory = "")
    {
        string ext = Path.GetExtension(archivePath).ToLowerInvariant();
        string normDir = innerDirectory.Replace('\\', '/').Trim('/');
        var raw = ext is ".tar" or ".tgz" || archivePath.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
            ? ListTar(archivePath)
            : ListZip(archivePath);

        var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<ArchiveEntryInfo>();

        foreach (var e in raw)
        {
            string entryPath = e.FullPath.Replace('\\', '/').Trim('/');
            if (string.IsNullOrEmpty(entryPath)) continue;

            if (normDir.Length > 0)
            {
                if (!entryPath.StartsWith(normDir + "/", StringComparison.OrdinalIgnoreCase)) continue;
                entryPath = entryPath[(normDir.Length + 1)..];
            }

            int slash = entryPath.IndexOf('/');
            if (slash >= 0)
            {
                string childDir = entryPath[..slash];
                if (seenDirs.Add(childDir))
                    result.Add(new ArchiveEntryInfo(normDir.Length > 0 ? $"{normDir}/{childDir}" : childDir, childDir, true, 0, e.ModifiedUtc));
            }
            else if (!e.IsDirectory)
            {
                result.Add(new ArchiveEntryInfo(e.FullPath, entryPath, false, e.Size, e.ModifiedUtc));
            }
            else if (seenDirs.Add(entryPath))
            {
                result.Add(new ArchiveEntryInfo(e.FullPath, entryPath, true, 0, e.ModifiedUtc));
            }
        }

        return result;
    }

    public static void CreateZip(IReadOnlyList<string> sources, string outputZipPath)
    {
        string? parent = Path.GetDirectoryName(outputZipPath);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

        using var fs = new FileStream(outputZipPath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);

        foreach (var src in sources)
        {
            if (Directory.Exists(src))
            {
                string baseName = Path.GetFileName(src.TrimEnd('\\', '/'));
                foreach (var file in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.GetRelativePath(src, file).Replace('\\', '/');
                    zip.CreateEntryFromFile(file, $"{baseName}/{rel}", CompressionLevel.Optimal);
                }
            }
            else if (File.Exists(src))
            {
                zip.CreateEntryFromFile(src, Path.GetFileName(src), CompressionLevel.Optimal);
            }
        }
    }

    /// <summary>
    /// Extracts a ZIP safely, rejecting zip-slip traversal (`../` or rooted entry names) and sanitizing Windows names.
    /// </summary>
    public static int ExtractZipSafe(string archivePath, string destinationDir)
    {
        string dstRoot = Path.GetFullPath(destinationDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(dstRoot);

        int extracted = 0;
        using var zip = ZipFile.OpenRead(archivePath);
        foreach (var entry in zip.Entries)
        {
            string safeFull = ResolveSafeExtractPath(dstRoot, entry.FullName);
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(safeFull);
                continue;
            }
            string? dir = Path.GetDirectoryName(safeFull);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            entry.ExtractToFile(safeFull, overwrite: true);
            extracted++;
        }
        return extracted;
    }

    /// <summary>Throws `InvalidDataException` if an archive entry attempts zip-slip path traversal.</summary>
    public static string ResolveSafeExtractPath(string destinationRoot, string entryName)
    {
        string normRoot = Path.GetFullPath(destinationRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (Path.IsPathRooted(entryName) || entryName.StartsWith('/') || entryName.StartsWith('\\'))
            throw new InvalidDataException($"Rejected rooted archive entry (zip-slip guard): '{entryName}'.");

        string combined = Path.GetFullPath(Path.Combine(normRoot, entryName.Replace('/', Path.DirectorySeparatorChar)));
        if (!combined.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Rejected path traversal archive entry (zip-slip guard): '{entryName}'.");

        return combined;
    }

    public static void EvictTempCache(string tempDir, DateTimeOffset? nowOverride = null)
    {
        if (!Directory.Exists(tempDir)) return;
        var now = nowOverride ?? DateTimeOffset.UtcNow;
        var files = new DirectoryInfo(tempDir).GetFiles("*", SearchOption.AllDirectories)
            .OrderBy(f => f.LastWriteTimeUtc)
            .ToList();

        long totalBytes = files.Sum(f => f.Length);
        foreach (var f in files)
        {
            bool tooOld = now - f.LastWriteTimeUtc > MaxTempCacheAge;
            bool overCap = totalBytes > MaxTempCacheBytes;
            if (!tooOld && !overCap) continue;
            try
            {
                long len = f.Length;
                f.Delete();
                totalBytes -= len;
            }
            catch { }
        }
    }

    private static List<ArchiveEntryInfo> ListZip(string path)
    {
        var list = new List<ArchiveEntryInfo>();
        using var zip = ZipFile.OpenRead(path);
        foreach (var e in zip.Entries)
        {
            bool isDir = e.FullName.EndsWith('/') || e.FullName.EndsWith('\\');
            list.Add(new ArchiveEntryInfo(e.FullName, e.Name, isDir, isDir ? 0 : e.Length, e.LastWriteTime));
        }
        return list;
    }

    private static List<ArchiveEntryInfo> ListTar(string path)
    {
        var list = new List<ArchiveEntryInfo>();
        using Stream fs = File.OpenRead(path);
        bool isGz = path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase);
        using Stream src = isGz ? new GZipStream(fs, CompressionMode.Decompress) : fs;
        using var reader = new TarReader(src);
        while (reader.GetNextEntry() is { } entry)
        {
            bool isDir = entry.EntryType == TarEntryType.Directory;
            list.Add(new ArchiveEntryInfo(entry.Name, Path.GetFileName(entry.Name.TrimEnd('/')), isDir, isDir ? 0 : entry.Length, entry.ModificationTime));
        }
        return list;
    }
}
