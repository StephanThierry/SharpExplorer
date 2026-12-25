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

    [Fact]
    public void Win32FileEnumerator_FormatsHumanReadableErrorMessages()
    {
        Assert.Equal(@"Folder does not exist: '\\nas\media\Photos'", Win32FileEnumerator.FormatWin32Error(67, @"\\nas\media\Photos"));
        Assert.Equal(@"Folder does not exist: 'C:\Missing'", Win32FileEnumerator.FormatWin32Error(3, @"C:\Missing"));
        Assert.Equal(@"Network path not found: '\\dead\share'", Win32FileEnumerator.FormatWin32Error(53, @"\\dead\share"));
        Assert.Equal(@"Access denied: 'C:\Secret'", Win32FileEnumerator.FormatWin32Error(5, @"C:\Secret"));
        Assert.Equal(@"Invalid folder path: 'C:\bad*path'", Win32FileEnumerator.FormatWin32Error(123, @"C:\bad*path"));
    }

    [Fact]
    public void ThumbnailCache_RecognizesSupportedImageExtensions()
    {
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension("jpg"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension(".JPEG"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension("png"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension(".webp"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension("bmp"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension("gif"));
        Assert.False(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension("pdf"));
        Assert.False(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension("zip"));
        Assert.False(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension(""));
    }

    [Fact]
    public void AppSettings_LargeThumbnailScaleDefaultsAndClones()
    {
        var s = new SharpExplorer.Core.Settings.AppSettings();
        Assert.Equal(1.0, s.LargeThumbnailScale);
        s.LargeThumbnailScale = 3.0;
        Assert.Equal(3.0, s.Clone().LargeThumbnailScale);
    }

    [Fact]
    public void AppSettings_ShowPreviewPaneDefaultsAndClones()
    {
        var s = new SharpExplorer.Core.Settings.AppSettings();
        Assert.False(s.ShowPreviewPane);
        s.ShowPreviewPane = true;
        Assert.True(s.Clone().ShowPreviewPane);
    }
}
