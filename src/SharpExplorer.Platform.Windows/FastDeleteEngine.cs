using System.Collections.Concurrent;
using System.Text;
using SharpExplorer.Core.Model;

namespace SharpExplorer.Platform.Windows;

public sealed record RecycleMetadata(
    ulong Version,
    long OriginalSize,
    DateTimeOffset DeletedUtc,
    string OriginalPath);

public sealed record DeleteExecutionResult(
    bool Succeeded,
    int DeletedCount,
    IReadOnlyList<string> FailedItems,
    IReadOnlyList<string> FallbackForShell);

/// <summary>
/// Fast Windows delete & NTFS Recycle Bin engine matching PLAN.md:
/// - NTFS `$I` v2 metadata parser/builder (avoids 30-minute shell enumeration stalls on huge bins).
/// - Cloud-placeholder / non-NTFS / reparse-point safety guards (hands unsafe items to shell fallback).
/// - Parallel link-safe permanent delete clearing read-only flags and prefixing `\\?\` for device names (`nul`, `con`, `aux`).
/// </summary>
public static class FastDeleteEngine
{
    private const uint FILE_ATTRIBUTE_OFFLINE = 0x00001000;
    private const uint FILE_ATTRIBUTE_RECALL_ON_OPEN = 0x00040000;
    private const uint FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS = 0x00400000;

    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>Builds a Windows 10/11 Recycle Bin `$I` v2 metadata record.</summary>
    public static byte[] BuildRecycleInfoV2(string originalPath, long originalSize, DateTimeOffset deletedUtc)
    {
        byte[] pathBytes = Encoding.Unicode.GetBytes(originalPath + "\0");
        uint charCountWithNull = (uint)(originalPath.Length + 1);
        var buf = new byte[28 + pathBytes.Length];
        BitConverter.TryWriteBytes(buf.AsSpan(0, 8), 2UL); // Version 2
        BitConverter.TryWriteBytes(buf.AsSpan(8, 8), originalSize);
        BitConverter.TryWriteBytes(buf.AsSpan(16, 8), deletedUtc.ToFileTime());
        BitConverter.TryWriteBytes(buf.AsSpan(24, 4), charCountWithNull);
        pathBytes.CopyTo(buf, 28);
        return buf;
    }

    /// <summary>Parses a Windows Vista/7 (`v1`) or Windows 10/11 (`v2`) Recycle Bin `$I` file payload.</summary>
    public static RecycleMetadata? ParseRecycleInfo(ReadOnlySpan<byte> data)
    {
        if (data.Length < 28) return null;
        ulong version = BitConverter.ToUInt64(data[..8]);
        long size = BitConverter.ToInt64(data.Slice(8, 8));
        long fileTime = BitConverter.ToInt64(data.Slice(16, 8));

        DateTimeOffset deletedUtc;
        try { deletedUtc = DateTimeOffset.FromFileTime(fileTime).ToUniversalTime(); }
        catch { deletedUtc = DateTimeOffset.MinValue; }

        if (version == 2)
        {
            uint chars = BitConverter.ToUInt32(data.Slice(24, 4));
            int byteLen = (int)Math.Min((long)chars * 2, data.Length - 28);
            if (byteLen < 2) return null;
            string path = Encoding.Unicode.GetString(data.Slice(28, byteLen)).TrimEnd('\0');
            return new RecycleMetadata(2, size, deletedUtc, path);
        }
        if (version == 1)
        {
            // v1 fixed 520-byte UTF-16 path starting at offset 24
            int byteLen = Math.Min(520, data.Length - 24);
            string path = Encoding.Unicode.GetString(data.Slice(24, byteLen)).TrimEnd('\0');
            return new RecycleMetadata(1, size, deletedUtc, path);
        }
        return null;
    }

    public static bool RequiresShellRecycleFallback(string path)
    {
        try
        {
            if (path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal))
                return true; // Network share

            var attrs = File.GetAttributes(path);
            uint raw = (uint)attrs;
            if ((raw & (FILE_ATTRIBUTE_OFFLINE | FILE_ATTRIBUTE_RECALL_ON_OPEN | FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS)) != 0)
                return true; // Cloud-only placeholder: never trigger unintended download

            string? root = Path.GetPathRoot(path);
            if (!string.IsNullOrEmpty(root))
            {
                var di = new DriveInfo(root);
                if (di.DriveType != DriveType.Fixed || !di.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
        catch
        {
            return true;
        }
    }

    public static string ToExtendedDeletePath(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return path;

        string full = Path.GetFullPath(path);
        string stem = Path.GetFileNameWithoutExtension(full);
        if (full.Length >= 240 || DeviceNames.Contains(stem))
        {
            return full.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + full[2..]
                : @"\\?\" + full;
        }
        return full;
    }

    /// <summary>
    /// Fast parallel permanent delete: clears read-only flags, handles Windows reserved device names via `\\?\`,
    /// and deletes symlinks/junctions without descending into their targets.
    /// </summary>
    public static DeleteExecutionResult DeletePermanentlyParallel(
        IReadOnlyList<string> paths,
        int maxDegreeOfParallelism = 0,
        CancellationToken cancellationToken = default)
    {
        int threads = maxDegreeOfParallelism > 0 ? maxDegreeOfParallelism : Math.Clamp(Environment.ProcessorCount, 2, 8);
        int deleted = 0;
        var failed = new ConcurrentBag<string>();
        var fallback = new ConcurrentBag<string>();

        Parallel.ForEach(paths, new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = cancellationToken }, raw =>
        {
            string extPath = ToExtendedDeletePath(raw);
            try
            {
                if (!Path.Exists(extPath))
                    return;

                var attrs = File.GetAttributes(extPath);
                bool isDir = (attrs & FileAttributes.Directory) != 0;
                bool isLink = (attrs & FileAttributes.ReparsePoint) != 0;

                if (isLink)
                {
                    if (isDir) Directory.Delete(extPath, recursive: false); // Never follow symlink/junction target!
                    else File.Delete(extPath);
                    Interlocked.Increment(ref deleted);
                    return;
                }

                if (isDir)
                {
                    ClearReadOnlyAndDeleteTree(extPath, cancellationToken, ref deleted);
                }
                else
                {
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(extPath, attrs & ~FileAttributes.ReadOnly);
                    File.Delete(extPath);
                    Interlocked.Increment(ref deleted);
                }
            }
            catch (UnauthorizedAccessException)
            {
                fallback.Add(raw);
            }
            catch (Exception ex)
            {
                failed.Add($"{raw}: {ex.Message}");
            }
        });

        return new DeleteExecutionResult(failed.IsEmpty, deleted, [.. failed], [.. fallback]);
    }

    private static void ClearReadOnlyAndDeleteTree(string dir, CancellationToken ct, ref int deleted)
    {
        ct.ThrowIfCancellationRequested();
        foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
        {
            ct.ThrowIfCancellationRequested();
            var attrs = File.GetAttributes(entry);
            bool isDir = (attrs & FileAttributes.Directory) != 0;
            bool isLink = (attrs & FileAttributes.ReparsePoint) != 0;

            if (isLink)
            {
                if (isDir) Directory.Delete(entry, recursive: false);
                else File.Delete(entry);
                Interlocked.Increment(ref deleted);
            }
            else if (isDir)
            {
                ClearReadOnlyAndDeleteTree(entry, ct, ref deleted);
            }
            else
            {
                if ((attrs & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(entry, attrs & ~FileAttributes.ReadOnly);
                File.Delete(entry);
                Interlocked.Increment(ref deleted);
            }
        }

        var dirAttrs = File.GetAttributes(dir);
        if ((dirAttrs & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(dir, dirAttrs & ~FileAttributes.ReadOnly);
        Directory.Delete(dir, recursive: false);
        Interlocked.Increment(ref deleted);
    }
}
