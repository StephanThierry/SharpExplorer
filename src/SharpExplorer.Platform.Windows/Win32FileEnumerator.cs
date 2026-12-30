using System.Net.Sockets;
using System.Runtime.InteropServices;
using SharpExplorer.Core.Model;
using SharpExplorer.Core.Navigation;
using SharpExplorer.Platform.Abstractions;

namespace SharpExplorer.Platform.Windows;

/// <summary>
/// High-speed Windows directory enumerator using direct `FindFirstFileExW` (`FindExInfoBasic` +
/// `FIND_FIRST_EX_LARGE_FETCH`) with `FindExInfoStandard` fallback, `\\?\` long-path support,
/// Cloud Files reparse tag detection, and ~2 s SMB timeout protection.
/// </summary>
public sealed partial class Win32FileEnumerator : IFileEnumerator
{
    private const int BatchSize = 256;
    private const int SmbProbeTimeoutMs = 5000;

    private static readonly nint InvalidHandleValue = new(-1);

    private const uint FILE_ATTRIBUTE_READONLY = 0x00000001;
    private const uint FILE_ATTRIBUTE_HIDDEN = 0x00000002;
    private const uint FILE_ATTRIBUTE_SYSTEM = 0x00000004;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
    private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x00000400;
    private const uint FILE_ATTRIBUTE_OFFLINE = 0x00001000;
    private const uint FILE_ATTRIBUTE_PINNED = 0x00080000;
    private const uint FILE_ATTRIBUTE_RECALL_ON_OPEN = 0x00040000;
    private const uint FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS = 0x00400000;

    private const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;
    private const uint IO_REPARSE_TAG_SYMLINK = 0xA000000C;
    private const uint IO_REPARSE_TAG_CLOUD_MASK = 0xFFFF0000;
    private const uint IO_REPARSE_TAG_CLOUD_PREFIX = 0x90000000;

    private const uint FIND_FIRST_EX_LARGE_FETCH = 0x00000002;
    private const int ERROR_FILE_NOT_FOUND = 2;
    private const int ERROR_NO_MORE_FILES = 18;
    private const int ERROR_NOT_READY = 21;
    private const int ERROR_NOT_SUPPORTED = 50;
    private const int ERROR_INVALID_PARAMETER = 87;

    private readonly INetworkShareEnumerator _shareEnumerator;

    public Win32FileEnumerator(INetworkShareEnumerator shareEnumerator)
    {
        _shareEnumerator = shareEnumerator;
    }

    public Task<ListingResult> EnumerateDirectoryAsync(
        string directoryPath,
        Action<IReadOnlyList<DirectoryEntryData>> onBatch,
        CancellationToken cancellationToken)
    {
        return Task.Run(async () =>
        {
            if (cancellationToken.IsCancellationRequested)
                return new ListingResult(false, "Cancelled");

            string normalized = AddressBarEngine.NormalizePath(directoryPath);

            // UNC server root (`\\server` or `\\server\`): enumerate shares instead of FindFirstFileExW
            string? uncServer = AddressBarEngine.TryGetUncServerRoot(normalized);
            if (uncServer is not null)
            {
                bool reachable = await ProbeSmbServerAsync(uncServer, cancellationToken).ConfigureAwait(false);
                if (!reachable)
                    return new ListingResult(false, $"Network server '{uncServer}' did not respond within {SmbProbeTimeoutMs} ms.", TimedOut: true);

                var shares = await _shareEnumerator.ListDiskSharesAsync(uncServer, cancellationToken).ConfigureAwait(false);
                var shareEntries = new List<DirectoryEntryData>(shares.Count);
                foreach (var sh in shares)
                    shareEntries.Add(new DirectoryEntryData(sh, EntryFlags.Directory, 0, 0, 0, SyncState.None));
                if (shareEntries.Count > 0)
                    onBatch(shareEntries);
                return new ListingResult(true);
            }

            // For UNC share paths, probe port 445 with a 2 s cap to avoid Windows' 21 s hang on dead hosts
            if (normalized.StartsWith(@"\\", StringComparison.Ordinal) && !normalized.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                string[] segs = normalized[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
                if (segs.Length >= 1)
                {
                    bool reachable = await ProbeSmbServerAsync(segs[0], cancellationToken).ConfigureAwait(false);
                    if (!reachable)
                        return new ListingResult(false, $"Network server '{segs[0]}' is unreachable (timed out after {SmbProbeTimeoutMs} ms).", TimedOut: true);
                }
            }
            else if (OperatingSystem.IsWindows() && normalized.Length >= 2 && char.IsAsciiLetter(normalized[0]) && normalized[1] == ':')
            {
                if (Win32DriveProvider.TryGetMappedNetworkShare(normalized[0], out string? mappedUnc, out _))
                {
                    if (Win32DriveProvider.TryExtractSmbServer(mappedUnc) is { } mappedServer)
                    {
                        bool reachable = await ProbeSmbServerAsync(mappedServer, cancellationToken).ConfigureAwait(false);
                        if (!reachable)
                            return new ListingResult(false, $"Network drive '{char.ToUpperInvariant(normalized[0])}:' ({mappedUnc}) is offline or unreachable.", TimedOut: true);
                    }
                }
            }

            return EnumerateNative(normalized, onBatch, cancellationToken);
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<string>> CompleteDirectoriesAsync(
        string inputPath,
        int limit,
        bool includeHidden,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(inputPath) || limit <= 0)
            return [];

        string input = inputPath.Trim();
        if (input.Length == 2 && char.IsAsciiLetter(input[0]) && input[1] == ':')
            input += @"\";

        var split = SplitDirAndPrefix(input);
        if (split is null) return [];
        var (dir, prefix) = split.Value;

        // `\\server\` or `\\server\soft` -> disk shares only without connect_ipc
        string? server = AddressBarEngine.TryGetUncServerRoot(dir);
        if (server is not null)
        {
            var shares = await _shareEnumerator.ListDiskSharesAsync(server, cancellationToken).ConfigureAwait(false);
            var outList = new List<string>(Math.Min(limit, shares.Count));
            foreach (var sh in shares)
            {
                if (sh.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    outList.Add($@"\\{server}\{sh}");
                    if (outList.Count >= limit) break;
                }
            }
            return outList;
        }

        if (!Path.IsPathRooted(dir) && !dir.StartsWith(@"\\", StringComparison.Ordinal))
            return [];

        var matches = new List<string>(limit);
        await EnumerateDirectoryAsync(dir, batch =>
        {
            for (int i = 0; i < batch.Count && matches.Count < limit; i++)
            {
                var item = batch[i];
                if ((item.Flags & EntryFlags.Directory) == 0) continue;
                if (!includeHidden && (item.Flags & EntryFlags.Hidden) != 0) continue;
                if (item.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    matches.Add(Path.Combine(dir, item.Name));
            }
        }, cancellationToken).ConfigureAwait(false);

        return matches;
    }

    public static string FormatWin32Error(int errorCode, string dirPath) => errorCode switch
    {
        3 or 67 => $"Folder does not exist: '{dirPath}'",
        53 => $"Network path not found: '{dirPath}'",
        55 => $"Network resource is no longer available: '{dirPath}'",
        5 => $"Access denied: '{dirPath}'",
        21 => "Device is not ready (no media).",
        123 => $"Invalid folder path: '{dirPath}'",
        86 or 1219 or 1326 => $"Network authentication failed for '{dirPath}'.",
        1222 => $"Network is not present or offline: '{dirPath}'",
        1225 => $"Remote host refused connection: '{dirPath}'",
        1231 => $"Network location cannot be reached: '{dirPath}'",
        1232 => $"Remote host cannot be reached: '{dirPath}'",
        _ => $"Could not open '{dirPath}' (Win32 error {errorCode}).",
    };

    private static ListingResult EnumerateNative(
        string dirPath,
        Action<IReadOnlyList<DirectoryEntryData>> onBatch,
        CancellationToken cancellationToken)
    {
        string searchPattern = ToSearchPattern(dirPath);
        nint handle = FindFirstFileExW(
            searchPattern,
            FINDEX_INFO_LEVELS.FindExInfoBasic,
            out WIN32_FIND_DATAW data,
            FINDEX_SEARCH_OPS.FindExSearchNameMatch,
            nint.Zero,
            FIND_FIRST_EX_LARGE_FETCH);

        if (handle == InvalidHandleValue)
        {
            int err = Marshal.GetLastPInvokeError();
            if (err is ERROR_INVALID_PARAMETER or ERROR_NOT_SUPPORTED)
            {
                // Fallback to FindExInfoStandard on quirky filesystems
                handle = FindFirstFileExW(
                    searchPattern,
                    FINDEX_INFO_LEVELS.FindExInfoStandard,
                    out data,
                    FINDEX_SEARCH_OPS.FindExSearchNameMatch,
                    nint.Zero,
                    0);
                if (handle == InvalidHandleValue)
                    err = Marshal.GetLastPInvokeError();
            }

            if (handle == InvalidHandleValue)
            {
                if (err == ERROR_FILE_NOT_FOUND)
                {
                    if (Directory.Exists(dirPath))
                        return new ListingResult(true);
                    return new ListingResult(false, $"Folder does not exist: {dirPath}");
                }
                if (err == ERROR_NOT_READY)
                    return new ListingResult(false, FormatWin32Error(err, dirPath), NoMedia: true);
                return new ListingResult(false, FormatWin32Error(err, dirPath));
            }
        }

        var batch = new List<DirectoryEntryData>(BatchSize);
        try
        {
            do
            {
                if (cancellationToken.IsCancellationRequested)
                    return new ListingResult(false, "Cancelled");

                string name = ExtractName(in data);
                if (name is not ("." or ".."))
                {
                    batch.Add(ConvertEntry(name, in data));
                    if (batch.Count >= BatchSize)
                    {
                        onBatch(batch);
                        batch = new List<DirectoryEntryData>(BatchSize);
                    }
                }
            }
            while (FindNextFileW(handle, out data));

            int endErr = Marshal.GetLastPInvokeError();
            if (batch.Count > 0)
                onBatch(batch);

            if (endErr != 0 && endErr != ERROR_NO_MORE_FILES)
                return new ListingResult(false, $"Enumeration interrupted (Win32 error {endErr}).");

            return new ListingResult(true);
        }
        finally
        {
            FindClose(handle);
        }
    }

    private static DirectoryEntryData ConvertEntry(string name, in WIN32_FIND_DATAW d)
    {
        uint attrs = d.dwFileAttributes;
        EntryFlags flags = EntryFlags.None;
        SyncState sync = SyncState.None;

        if ((attrs & FILE_ATTRIBUTE_DIRECTORY) != 0) flags |= EntryFlags.Directory;
        if ((attrs & FILE_ATTRIBUTE_HIDDEN) != 0) flags |= EntryFlags.Hidden;
        if ((attrs & FILE_ATTRIBUTE_SYSTEM) != 0) flags |= EntryFlags.System;
        if ((attrs & FILE_ATTRIBUTE_READONLY) != 0) flags |= EntryFlags.ReadOnly;

        bool isReparse = (attrs & FILE_ATTRIBUTE_REPARSE_POINT) != 0;
        if (isReparse)
        {
            uint tag = d.dwReserved0;
            if (tag == IO_REPARSE_TAG_SYMLINK) flags |= EntryFlags.Symlink;
            else if (tag == IO_REPARSE_TAG_MOUNT_POINT) flags |= EntryFlags.Junction;
            else if ((tag & IO_REPARSE_TAG_CLOUD_MASK) == IO_REPARSE_TAG_CLOUD_PREFIX)
            {
                if ((attrs & (FILE_ATTRIBUTE_OFFLINE | FILE_ATTRIBUTE_RECALL_ON_OPEN | FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS)) != 0)
                {
                    flags |= EntryFlags.CloudOnly;
                    sync = SyncState.CloudOnly;
                }
                else if ((attrs & FILE_ATTRIBUTE_PINNED) != 0)
                {
                    flags |= EntryFlags.CloudPinned;
                    sync = SyncState.Synced;
                }
                else
                {
                    sync = SyncState.Synced;
                }
            }
        }
        else if ((attrs & (FILE_ATTRIBUTE_OFFLINE | FILE_ATTRIBUTE_RECALL_ON_OPEN | FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS)) != 0)
        {
            flags |= EntryFlags.CloudOnly;
            sync = SyncState.CloudOnly;
        }

        long size = (flags & EntryFlags.Directory) != 0
            ? 0
            : ((long)d.nFileSizeHigh << 32) | d.nFileSizeLow;

        long modTicks = FileTimeToUtcTicks(d.ftLastWriteTimeLow, d.ftLastWriteTimeHigh);
        long creTicks = FileTimeToUtcTicks(d.ftCreationTimeLow, d.ftCreationTimeHigh);

        return new DirectoryEntryData(name, flags, size, modTicks, creTicks, sync);
    }

    private static long FileTimeToUtcTicks(uint low, uint high)
    {
        long ft = ((long)high << 32) | low;
        if (ft <= 0) return 0;
        try { return DateTime.FromFileTimeUtc(ft).Ticks; }
        catch { return 0; }
    }

    private static string ToSearchPattern(string dirPath)
    {
        string p = dirPath.Replace('/', '\\').TrimEnd('\\');
        if (p.Length == 2 && p[1] == ':') p += @"\";

        if (p.Length >= 240 && !p.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            p = p.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + p[2..]
                : @"\\?\" + p;
        }

        return p.EndsWith('\\') ? p + "*" : p + @"\*";
    }

    private static (string Dir, string Prefix)? SplitDirAndPrefix(string input)
    {
        string norm = input.Replace('/', '\\');
        int sep = norm.LastIndexOf('\\');
        if (sep < 0) return null;
        if (sep == 0) return null; // single leading '\' handled by history suggestions
        if (sep == 1 && norm.StartsWith(@"\\", StringComparison.Ordinal)) return null; // '\\' or '\\nas'
        string dir = sep == 2 && norm[1] == ':' ? norm[..3] : norm[..(sep + 1)];
        string prefix = norm[(sep + 1)..];
        return (dir, prefix);
    }

    private static async Task<bool> ProbeSmbServerAsync(string host, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(SmbProbeTimeoutMs);
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, 445, cts.Token).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static unsafe string ExtractName(in WIN32_FIND_DATAW data)
    {
        fixed (char* ptr = data.cFileName)
        {
            int len = 0;
            while (len < 260 && ptr[len] != '\0') len++;
            return new string(ptr, 0, len);
        }
    }

    private enum FINDEX_INFO_LEVELS : uint
    {
        FindExInfoStandard = 0,
        FindExInfoBasic = 1,
    }

    private enum FINDEX_SEARCH_OPS : uint
    {
        FindExSearchNameMatch = 0,
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct WIN32_FIND_DATAW
    {
        public uint dwFileAttributes;
        public uint ftCreationTimeLow;
        public uint ftCreationTimeHigh;
        public uint ftLastAccessTimeLow;
        public uint ftLastAccessTimeHigh;
        public uint ftLastWriteTimeLow;
        public uint ftLastWriteTimeHigh;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint dwReserved0;
        public uint dwReserved1;
        public fixed char cFileName[260];
        public fixed char cAlternateFileName[14];
    }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindFirstFileExW(
        string lpFileName,
        FINDEX_INFO_LEVELS fInfoLevelId,
        out WIN32_FIND_DATAW lpFindFileData,
        FINDEX_SEARCH_OPS fSearchOp,
        nint lpSearchFilter,
        uint dwAdditionalFlags);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FindNextFileW(nint hFindFile, out WIN32_FIND_DATAW lpFindFileData);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FindClose(nint hFindFile);
}
