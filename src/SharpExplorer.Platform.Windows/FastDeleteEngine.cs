using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using SharpExplorer.Core.Operations;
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
public static partial class FastDeleteEngine
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    private const uint TOKEN_QUERY = 0x0008;
    private const int TokenUser = 1;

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

    public static string ToExtendedDeletePath(string path, bool forceExtended = false)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return path;

        // Wine/Proton symlinks (e.g. `dosdevices\c:`) or trailing dots/spaces must bypass Win32 path normalization.
        bool hasColonInName = path.Length >= 3 && path.IndexOf(':', 2) >= 0;
        bool hasTrailingDotOrSpace = path.EndsWith('.') || path.EndsWith(' ');
        if (forceExtended || hasColonInName || hasTrailingDotOrSpace)
        {
            return path.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + path[2..]
                : @"\\?\" + path;
        }

        string full = Path.GetFullPath(path);
        string stem = Path.GetFileNameWithoutExtension(full);
        if (full.Length >= 240 || DeviceNames.Contains(stem) || full.IndexOf(':', 2) >= 0 || full.EndsWith('.') || full.EndsWith(' '))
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
        CancellationToken cancellationToken = default,
        Func<bool>? isPaused = null,
        Func<ReadOnlyPolicy>? readOnlyMode = null,
        Action<long, int, string>? onProgress = null)
    {
        int threads = maxDegreeOfParallelism > 0 ? maxDegreeOfParallelism : Math.Clamp(Environment.ProcessorCount, 2, 8);
        int deleted = 0;
        long bytesDeleted = 0;
        long lastProgressTick = 0;
        var failed = new ConcurrentBag<string>();
        var fallback = new ConcurrentBag<string>();

        void ReportProgress(long deltaBytes, string itemName)
        {
            long totalB = deltaBytes > 0 ? Interlocked.Add(ref bytesDeleted, deltaBytes) : Volatile.Read(ref bytesDeleted);
            int totalF = Volatile.Read(ref deleted);
            if (onProgress is null) return;
            long now = Environment.TickCount64;
            long prev = Interlocked.Read(ref lastProgressTick);
            if (now - prev < 50 || Interlocked.CompareExchange(ref lastProgressTick, now, prev) != prev)
                return;
            onProgress(totalB, totalF, itemName);
        }

        void WaitIfPaused()
        {
            if (isPaused is null) return;
            while (isPaused() && !cancellationToken.IsCancellationRequested)
                Thread.Sleep(50);
        }

        try
        {
            Parallel.ForEach(paths, new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = cancellationToken }, raw =>
            {
                WaitIfPaused();
                if (cancellationToken.IsCancellationRequested) return;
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
                        ReportProgress(0, Path.GetFileName(raw));
                        return;
                    }

                    if (isDir)
                    {
                        ClearReadOnlyAndDeleteTree(extPath, threads, cancellationToken, WaitIfPaused, readOnlyMode, ref deleted, ReportProgress, failed, fallback);
                    }
                    else
                    {
                        bool isRo = (attrs & FileAttributes.ReadOnly) != 0;
                        if (isRo && (readOnlyMode?.Invoke() ?? ReadOnlyPolicy.RemoveAttribute) == ReadOnlyPolicy.Skip)
                            return;
                        long fileLen = 0;
                        try { fileLen = new FileInfo(extPath).Length; } catch { }
                        if (isRo)
                            File.SetAttributes(extPath, attrs & ~FileAttributes.ReadOnly);
                        File.Delete(extPath);
                        Interlocked.Increment(ref deleted);
                        ReportProgress(fileLen, Path.GetFileName(raw));
                    }
                }
                catch (OperationCanceledException)
                {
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
        }
        catch (OperationCanceledException)
        {
        }

        onProgress?.Invoke(Volatile.Read(ref bytesDeleted), Volatile.Read(ref deleted), "");
        return new DeleteExecutionResult(failed.IsEmpty && fallback.IsEmpty && !cancellationToken.IsCancellationRequested, deleted, [.. failed], [.. fallback]);
    }

    /// <summary>
    /// Moves items to the Windows Recycle Bin safely:
    /// - Fast O(1) NTFS `$R`/`$I` v2 rename directly into `X:\$Recycle.Bin\&lt;SID&gt;\` for local non-cloud items.
    /// - Falls back to `SHFileOperationW(FO_DELETE | FOF_ALLOWUNDO)` for non-NTFS/USB/cloud/refused items.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static DeleteExecutionResult RecycleToBin(
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        int recycled = 0;
        var failed = new List<string>();
        var shellFallback = new List<string>();
        string? currentSid = TryGetCurrentUserSid();

        foreach (var raw in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Path.Exists(raw)) continue;

            if (currentSid is not null && !RequiresShellRecycleFallback(raw))
            {
                if (TryRecycleNtfsDirect(raw, currentSid))
                {
                    recycled++;
                    continue;
                }
            }
            shellFallback.Add(raw);
        }

        if (shellFallback.Count > 0)
        {
            int hr = TryRecycleViaShell(shellFallback);
            if (hr == 0)
            {
                recycled += shellFallback.Count;
                shellFallback.Clear();
            }
            else
            {
                foreach (var p in shellFallback)
                    failed.Add($"{p}: Recycle Bin shell operation failed (0x{hr:X8}).");
            }
        }

        return new DeleteExecutionResult(failed.Count == 0, recycled, failed, shellFallback);
    }

    private static bool TryRecycleNtfsDirect(string path, string userSid)
    {
        try
        {
            string full = Path.GetFullPath(path);
            string? root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return false;

            string binDir = Path.Combine(root, "$Recycle.Bin", userSid);
            if (!Directory.Exists(binDir)) return false;

            bool isDir = Directory.Exists(full);
            long size = isDir ? 0 : new FileInfo(full).Length;
            string ext = isDir ? "" : Path.GetExtension(full);

            for (int attempt = 0; attempt < 8; attempt++)
            {
                string id = GenerateRecycleId();
                string infoPath = Path.Combine(binDir, $"$I{id}{ext}");
                string dataPath = Path.Combine(binDir, $"$R{id}{ext}");
                if (Path.Exists(infoPath) || Path.Exists(dataPath)) continue;

                byte[] infoBytes = BuildRecycleInfoV2(full, size, DateTimeOffset.UtcNow);
                File.WriteAllBytes(infoPath, infoBytes);
                try
                {
                    if (isDir) Directory.Move(full, dataPath);
                    else File.Move(full, dataPath);
                    return true;
                }
                catch
                {
                    try { if (File.Exists(infoPath)) File.Delete(infoPath); } catch { }
                    return false;
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static string GenerateRecycleId()
    {
        const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        Span<byte> rand = stackalloc byte[6];
        System.Security.Cryptography.RandomNumberGenerator.Fill(rand);
        Span<char> id = stackalloc char[6];
        for (int i = 0; i < 6; i++)
            id[i] = chars[rand[i] % chars.Length];
        return new string(id);
    }

    [SupportedOSPlatform("windows")]
    private static unsafe int TryRecycleViaShell(IReadOnlyList<string> paths)
    {
        string doubleNullList = string.Join('\0', paths) + "\0\0";
        fixed (char* pFrom = doubleNullList)
        {
            var op = new SHFILEOPSTRUCTW
            {
                hwnd = nint.Zero,
                wFunc = FO_DELETE,
                pFrom = pFrom,
                pTo = null,
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT,
                fAnyOperationsAborted = 0,
                hNameMappings = nint.Zero,
                lpszProgressTitle = null,
            };
            return SHFileOperationW(&op);
        }
    }

    [SupportedOSPlatform("windows")]
    private static unsafe string? TryGetCurrentUserSid()
    {
        nint token = nint.Zero;
        if (OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token) == 0 || token == nint.Zero)
            return null;
        try
        {
            uint needed = 0;
            GetTokenInformation(token, TokenUser, nint.Zero, 0, &needed);
            if (needed == 0 || needed > 4096) return null;

            byte* buf = stackalloc byte[(int)needed];
            if (GetTokenInformation(token, TokenUser, (nint)buf, needed, &needed) == 0)
                return null;

            nint sidPtr = *(nint*)buf;
            char* strSid = null;
            if (ConvertSidToStringSidW(sidPtr, &strSid) == 0 || strSid is null)
                return null;
            try
            {
                return Marshal.PtrToStringUni((nint)strSid);
            }
            finally
            {
                LocalFree((nint)strSid);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct SHFILEOPSTRUCTW
    {
        public nint hwnd;
        public uint wFunc;
        public char* pFrom;
        public char* pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public nint hNameMappings;
        public char* lpszProgressTitle;
    }

    [LibraryImport("shell32.dll")]
    private static unsafe partial int SHFileOperationW(SHFILEOPSTRUCTW* lpFileOp);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll")]
    private static partial int CloseHandle(nint hObject);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint hMem);

    [LibraryImport("advapi32.dll")]
    private static unsafe partial int OpenProcessToken(nint processHandle, uint desiredAccess, nint* tokenHandle);

    [LibraryImport("advapi32.dll")]
    private static unsafe partial int GetTokenInformation(nint tokenHandle, int tokenInformationClass, nint tokenInformation, uint tokenInformationLength, uint* returnLength);

    [LibraryImport("advapi32.dll")]
    private static unsafe partial int ConvertSidToStringSidW(nint sid, char** stringSid);

    private readonly record struct DeleteEntryInfo(string Name, string FullPath, FileAttributes Attributes, long Length);

    private static void ClearReadOnlyAndDeleteTree(
        string dir,
        int threads,
        CancellationToken ct,
        Action waitIfPaused,
        Func<ReadOnlyPolicy>? readOnlyMode,
        ref int deleted,
        Action<long, string> reportProgress,
        ConcurrentBag<string> failed,
        ConcurrentBag<string> fallback)
    {
        ct.ThrowIfCancellationRequested();
        waitIfPaused();
        string extDir = ToExtendedDeletePath(dir, forceExtended: true);

        var files = new List<DeleteEntryInfo>();
        var subDirs = new List<DeleteEntryInfo>();
        var opts = new EnumerationOptions
        {
            IgnoreInaccessible = false,
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
            AttributesToSkip = FileAttributes.None
        };
        var enumerable = new FileSystemEnumerable<DeleteEntryInfo>(
            extDir,
            static (ref FileSystemEntry e) => new DeleteEntryInfo(
                e.FileName.ToString(),
                e.ToFullPath(),
                e.Attributes,
                e.IsDirectory ? 0L : e.Length),
            opts);

        foreach (var item in enumerable)
        {
            if ((item.Attributes & FileAttributes.Directory) != 0)
                subDirs.Add(item);
            else
                files.Add(item);
        }

        bool anySkipped = false;
        int localDeleted = 0;

        void DeleteSingleFile(DeleteEntryInfo f)
        {
            waitIfPaused();
            if (ct.IsCancellationRequested) return;
            string entry = ToExtendedDeletePath(f.FullPath, forceExtended: true);
            bool isLink = (f.Attributes & FileAttributes.ReparsePoint) != 0;
            bool isRo = (f.Attributes & FileAttributes.ReadOnly) != 0;
            if (!isLink && isRo && (readOnlyMode?.Invoke() ?? ReadOnlyPolicy.RemoveAttribute) == ReadOnlyPolicy.Skip)
            {
                anySkipped = true;
                return;
            }
            try
            {
                if (!isLink && isRo)
                    File.SetAttributes(entry, f.Attributes & ~FileAttributes.ReadOnly);
                File.Delete(entry);
                Interlocked.Increment(ref localDeleted);
                reportProgress(f.Length, f.Name);
            }
            catch (UnauthorizedAccessException)
            {
                fallback.Add(f.FullPath);
            }
            catch (Exception ex)
            {
                failed.Add($"{f.FullPath}: {ex.Message}");
            }
        }

        if (files.Count >= 32 && threads > 1)
        {
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = ct }, DeleteSingleFile);
        }
        else
        {
            for (int i = 0; i < files.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                DeleteSingleFile(files[i]);
            }
        }
        if (localDeleted > 0)
            Interlocked.Add(ref deleted, localDeleted);

        for (int i = 0; i < subDirs.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            waitIfPaused();
            var sd = subDirs[i];
            string entry = ToExtendedDeletePath(sd.FullPath, forceExtended: true);
            if ((sd.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                try
                {
                    Directory.Delete(entry, recursive: false);
                    Interlocked.Increment(ref deleted);
                }
                catch (UnauthorizedAccessException) { fallback.Add(sd.FullPath); }
                catch (Exception ex) { failed.Add($"{sd.FullPath}: {ex.Message}"); }
            }
            else
            {
                ClearReadOnlyAndDeleteTree(entry, threads, ct, waitIfPaused, readOnlyMode, ref deleted, reportProgress, failed, fallback);
            }
        }

        if (ct.IsCancellationRequested || anySkipped)
            return;

        try
        {
            var dirAttrs = File.GetAttributes(extDir);
            if ((dirAttrs & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(extDir, dirAttrs & ~FileAttributes.ReadOnly);
            Directory.Delete(extDir, recursive: false);
            Interlocked.Increment(ref deleted);
        }
        catch (IOException) when (anySkipped || !failed.IsEmpty || !fallback.IsEmpty)
        {
            // Parent folder cannot be removed if a child was skipped or failed
        }
    }
}
