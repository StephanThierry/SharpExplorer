using SharpExplorer.Core.Model;
using SharpExplorer.Platform.Abstractions;
using SharpExplorer.Platform.Windows;
using Xunit;

namespace SharpExplorer.Core.Tests;

public sealed class Win32PlatformTests
{
    [Fact]
    public async Task Win32FileEnumerator_ListsFilesDirectoriesAndCompletesPrefixes()
    {
        if (!OperatingSystem.IsWindows())
            return;

        string root = Path.Combine(Path.GetTempPath(), $"se-win32-enum-{Environment.ProcessId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "AlphaFolder"));
        Directory.CreateDirectory(Path.Combine(root, "ArchiveDir"));
        File.WriteAllText(Path.Combine(root, "hello.txt"), "hello world");

        try
        {
            var platform = new WindowsPlatformServices();
            var entries = new List<DirectoryEntryData>();

            var res = await platform.FileEnumerator.EnumerateDirectoryAsync(root, batch => entries.AddRange(batch), CancellationToken.None);
            Assert.True(res.Succeeded, res.ErrorMessage);
            Assert.Equal(3, entries.Count);
            Assert.Contains(entries, e => e.Name == "AlphaFolder" && (e.Flags & EntryFlags.Directory) != 0);
            Assert.Contains(entries, e => e.Name == "hello.txt" && (e.Flags & EntryFlags.Directory) == 0 && e.Size == 11);

            var completions = await platform.FileEnumerator.CompleteDirectoriesAsync(Path.Combine(root, "Al"), 8, includeHidden: false, CancellationToken.None);
            Assert.Single(completions);
            Assert.EndsWith("AlphaFolder", completions[0], StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Win32DriveProvider_FormatsNetworkShareLabels()
    {
        Assert.Equal(@"software (\\nas.protek.dk)", Win32DriveProvider.FormatNetworkShareLabel(@"\\nas.protek.dk\software"));
        Assert.Equal(@"Archive (\\nas.protek.dk)", Win32DriveProvider.FormatNetworkShareLabel(@"\\nas.protek.dk\Archive\"));
        Assert.Equal(@"\\nas.protek.dk", Win32DriveProvider.FormatNetworkShareLabel(@"\\nas.protek.dk"));
    }

    [Fact]
    public void ShellLaunchers_ExposePropertiesFallbackAndValidateNewItemNames()
    {
        IShellLauncher win = new Win32ShellLauncher();
        IShellLauncher posix = new SharpExplorer.Platform.Posix.PosixShellLauncher();
        Assert.NotNull(win);
        Assert.False(posix.ShowProperties("/tmp", nint.Zero, out string? posixErr));
        Assert.False(string.IsNullOrWhiteSpace(posixErr));

        Assert.Null(SharpExplorer.Core.Rename.BulkRenamePlanner.ValidateFileName("New Folder"));
        Assert.Null(SharpExplorer.Core.Rename.BulkRenamePlanner.ValidateFileName("notes.txt"));
        Assert.NotNull(SharpExplorer.Core.Rename.BulkRenamePlanner.ValidateFileName("bad:name.txt"));
        Assert.NotNull(SharpExplorer.Core.Rename.BulkRenamePlanner.ValidateFileName("CON"));
    }
}
