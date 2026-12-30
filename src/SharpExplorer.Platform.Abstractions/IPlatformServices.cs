using SharpExplorer.Core.Listing;
using SharpExplorer.Core.Model;

namespace SharpExplorer.Platform.Abstractions;

public readonly record struct DirectoryEntryData(
    string Name,
    EntryFlags Flags,
    long Size,
    long ModifiedUtcTicks,
    long CreatedUtcTicks,
    SyncState Sync);

public sealed record ListingResult(
    bool Succeeded,
    string? ErrorMessage = null,
    bool TimedOut = false,
    bool NoMedia = false);

public interface IFileEnumerator
{
    Task<ListingResult> EnumerateDirectoryAsync(
        string directoryPath,
        Action<IReadOnlyList<DirectoryEntryData>> onBatch,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> CompleteDirectoriesAsync(
        string inputPath,
        int limit,
        bool includeHidden,
        CancellationToken cancellationToken);
}

public interface INetworkShareEnumerator
{
    /// <summary>
    /// Lists disk shares on `server` without calling `connect_ipc`, so typing in the address bar
    /// never pops up a Windows credential prompt.
    /// </summary>
    Task<IReadOnlyList<string>> ListDiskSharesAsync(string server, CancellationToken cancellationToken);
}

public interface IDriveProvider
{
    Task<IReadOnlyList<DriveModel>> GetDrivesAsync(CancellationToken cancellationToken);
}

public interface IShellLauncher
{
    bool OpenWithDefaultApp(string path, out string? error);
    bool EditFile(string path, out string? error);
    bool RunCommand(string fileName, string arguments, string workingDirectory, out string? error);
    bool ShowProperties(string path, nint ownerHwnd, out string? error);
    bool RevealInFileManager(string path, out string? error);
    bool OpenTerminal(string directoryPath, out string? error);
}

public interface IPlatformServices
{
    IFileEnumerator FileEnumerator { get; }
    INetworkShareEnumerator NetworkShares { get; }
    IDriveProvider Drives { get; }
    IShellLauncher Launcher { get; }
}
