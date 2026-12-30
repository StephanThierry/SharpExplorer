using System.Diagnostics;
using SharpExplorer.Core.Model;
using SharpExplorer.Platform.Abstractions;

namespace SharpExplorer.Platform.Posix;

public sealed class PosixFileEnumerator : IFileEnumerator
{
    private const int BatchSize = 256;

    public Task<ListingResult> EnumerateDirectoryAsync(
        string directoryPath,
        Action<IReadOnlyList<DirectoryEntryData>> onBatch,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            try
            {
                var di = new DirectoryInfo(directoryPath);
                if (!di.Exists)
                    return new ListingResult(false, $"Directory not found: {directoryPath}");

                var batch = new List<DirectoryEntryData>(BatchSize);
                foreach (var fsi in di.EnumerateFileSystemInfos())
                {
                    if (cancellationToken.IsCancellationRequested)
                        return new ListingResult(false, "Cancelled");

                    bool isDir = (fsi.Attributes & FileAttributes.Directory) != 0;
                    EntryFlags flags = isDir ? EntryFlags.Directory : EntryFlags.None;
                    if (fsi.Name.StartsWith('.')) flags |= EntryFlags.Hidden | EntryFlags.DotFile;
                    if ((fsi.Attributes & FileAttributes.ReparsePoint) != 0) flags |= EntryFlags.Symlink;

                    long size = (!isDir && fsi is FileInfo fi) ? fi.Length : 0;
                    batch.Add(new DirectoryEntryData(
                        fsi.Name,
                        flags,
                        size,
                        fsi.LastWriteTimeUtc.Ticks,
                        fsi.CreationTimeUtc.Ticks,
                        SyncState.None));

                    if (batch.Count >= BatchSize)
                    {
                        onBatch(batch);
                        batch = new List<DirectoryEntryData>(BatchSize);
                    }
                }

                if (batch.Count > 0)
                    onBatch(batch);

                return new ListingResult(true);
            }
            catch (Exception ex)
            {
                return new ListingResult(false, ex.Message);
            }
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

        int sep = inputPath.LastIndexOf('/');
        if (sep < 0) return [];
        string dir = sep == 0 ? "/" : inputPath[..sep];
        string prefix = inputPath[(sep + 1)..];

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
}

public sealed class PosixNetworkShareEnumerator : INetworkShareEnumerator
{
    public Task<IReadOnlyList<string>> ListDiskSharesAsync(string server, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<string>>([]);
}

public sealed class PosixDriveProvider : IDriveProvider
{
    public Task<IReadOnlyList<DriveModel>> GetDrivesAsync(CancellationToken cancellationToken)
    {
        var list = new List<DriveModel>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                list.Add(new DriveModel(
                    '/',
                    d.Name,
                    string.IsNullOrEmpty(d.VolumeLabel) ? d.Name : d.VolumeLabel,
                    d.DriveFormat,
                    (ulong)Math.Max(0, d.TotalSize),
                    (ulong)Math.Max(0, d.AvailableFreeSpace),
                    DriveKind.Fixed));
            }
            catch
            {
                // Skip inaccessible mount points
            }
        }
        return Task.FromResult<IReadOnlyList<DriveModel>>(list);
    }
}

public sealed class PosixShellLauncher : IShellLauncher
{
    public bool OpenWithDefaultApp(string path, out string? error)
    {
        string opener = OperatingSystem.IsMacOS() ? "open" : "xdg-open";
        return RunCommand(opener, $"\"{path}\"", Path.GetDirectoryName(path) ?? "/", out error);
    }

    public bool EditFile(string path, out string? error)
        => OpenWithDefaultApp(path, out error);

    public bool RunCommand(string fileName, string arguments, string workingDirectory, out string? error)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
            });
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool ShowProperties(string path, nint ownerHwnd, out string? error)
    {
        error = "Native OS properties sheet is not available on this platform.";
        return false;
    }

    public bool RevealInFileManager(string path, out string? error)
    {
        if (OperatingSystem.IsMacOS())
            return RunCommand("open", $"-R \"{path}\"", Path.GetDirectoryName(path) ?? "/", out error);

        string dir = Directory.Exists(path) ? path : (Path.GetDirectoryName(path) ?? "/");
        return RunCommand("xdg-open", $"\"{dir}\"", dir, out error);
    }

    public bool OpenTerminal(string directoryPath, out string? error)
    {
        if (OperatingSystem.IsMacOS())
            return RunCommand("open", $"-a Terminal \"{directoryPath}\"", directoryPath, out error);

        return RunCommand("x-terminal-emulator", "", directoryPath, out error);
    }
}

public sealed class PosixPlatformServices : IPlatformServices
{
    public IFileEnumerator FileEnumerator { get; } = new PosixFileEnumerator();
    public INetworkShareEnumerator NetworkShares { get; } = new PosixNetworkShareEnumerator();
    public IDriveProvider Drives { get; } = new PosixDriveProvider();
    public IShellLauncher Launcher { get; } = new PosixShellLauncher();
}

/// <summary>
/// FreeDesktop.org (Linux) and macOS Trash helper generating `.trashinfo` metadata records
/// and moving items with unique collision suffixes.
/// </summary>
public static class PosixTrashService
{
    public static string BuildTrashInfoContent(string originalPath, DateTimeOffset deletedUtc)
    {
        string encoded = string.Join('/',
            originalPath.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));
        return $"[Trash Info]\nPath={encoded}\nDeletionDate={deletedUtc.ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)}\n";
    }

    public static string MoveToTrashDirectory(string sourcePath, string trashRootDir, DateTimeOffset? deletedUtcOverride = null)
    {
        string filesDir = Path.Combine(trashRootDir, "files");
        string infoDir = Path.Combine(trashRootDir, "info");
        Directory.CreateDirectory(filesDir);
        Directory.CreateDirectory(infoDir);

        string baseName = Path.GetFileName(sourcePath.TrimEnd('/', '\\'));
        string stem = Path.GetFileNameWithoutExtension(baseName);
        string ext = Path.GetExtension(baseName);
        string targetName = baseName;
        int suffix = 1;
        while (Path.Exists(Path.Combine(filesDir, targetName)) || File.Exists(Path.Combine(infoDir, targetName + ".trashinfo")))
            targetName = $"{stem}.{suffix++}{ext}";

        string dstFile = Path.Combine(filesDir, targetName);
        string dstInfo = Path.Combine(infoDir, targetName + ".trashinfo");

        var deletedUtc = deletedUtcOverride ?? DateTimeOffset.UtcNow;
        File.WriteAllText(dstInfo, BuildTrashInfoContent(sourcePath, deletedUtc));

        if (Directory.Exists(sourcePath))
            Directory.Move(sourcePath, dstFile);
        else
            File.Move(sourcePath, dstFile);

        return dstFile;
    }
}
