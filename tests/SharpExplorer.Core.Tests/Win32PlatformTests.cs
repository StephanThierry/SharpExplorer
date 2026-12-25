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
}
