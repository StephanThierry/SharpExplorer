using SharpExplorer.Core.Utilities;
using Xunit;

namespace SharpExplorer.Core.Tests;

public sealed class FolderSizeScannerTests
{
    [Fact]
    public async Task ScanAsync_ComputesAccurateSizesCountsFilesGroupAndClearsPending()
    {
        string rootDir = Path.Combine(Path.GetTempPath(), $"se-foldersize-{Environment.ProcessId}-{Guid.NewGuid():N}");
        string subA = Path.Combine(rootDir, "Alpha");
        string subB = Path.Combine(rootDir, "Beta");
        Directory.CreateDirectory(subA);
        Directory.CreateDirectory(subB);
        File.WriteAllBytes(Path.Combine(rootDir, "root1.bin"), new byte[100]);
        File.WriteAllBytes(Path.Combine(rootDir, "root2.bin"), new byte[5000]);
        File.WriteAllBytes(Path.Combine(subA, "a.bin"), new byte[9000]);

        try
        {
            var root = FolderSizeScanner.CreateRoot(rootDir);
            await FolderSizeScanner.ScanAsync(root, CancellationToken.None, maxConcurrency: 2);

            Assert.False(root.IsScanning);
            Assert.Equal(14_100, root.LogicalBytes);
            // 4096-byte cluster allocation: 100 -> 4096, 5000 -> 8192, 9000 -> 12288 => 24576
            Assert.Equal(24_576, root.AllocatedBytes);
            Assert.Equal(3, root.FileCount);
            Assert.Equal(2, root.FolderCount);

            var rows = FolderSizeScanner.FlattenVisible(root, FolderSizeSortColumn.Size, descending: true);
            Assert.Equal(4, rows.Count); // root + Alpha + [2 Files] + Beta
            Assert.Equal("Alpha", rows[1].Node.Name);
            Assert.True(rows[2].Node.IsFilesGroup);
            Assert.Equal("[2 Files]", rows[2].Node.Name);
            Assert.Equal("Beta", rows[3].Node.Name);
            Assert.True(rows[1].Node.PercentOfParent > 60.0);

            // Expand [2 Files] group and confirm direct files are shown
            rows[2].Node.IsExpanded = true;
            var expanded = FolderSizeScanner.FlattenVisible(root, FolderSizeSortColumn.Name, descending: false);
            Assert.Equal(6, expanded.Count);
            Assert.Contains(expanded, r => r.Node.IsFile && r.Node.Name == "root1.bin");
            Assert.Contains(expanded, r => r.Node.IsFile && r.Node.Name == "root2.bin");
        }
        finally
        {
            Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public void CreateDemoFixture_IncludesScanningHourglassAndAccessDeniedNodes()
    {
        var root = FolderSizeScanner.CreateDemoFixture();
        var rows = FolderSizeScanner.FlattenVisible(root, FolderSizeSortColumn.Size, descending: true);

        Assert.True(rows.Count >= 12);
        Assert.Contains(rows, r => r.Node.Name == "Windows" && r.Node.IsScanning);
        Assert.Contains(rows, r => r.Node.Name == "System Volume Information" && r.Node.AccessDenied);
        Assert.Contains(rows, r => r.Node.IsFilesGroup && r.Node.Name == "[6 Files]");
    }

    [Fact]
    public void FolderCatalog_AppliesFolderSizesAndSortsByAllocatedAndPercent()
    {
        var catalog = new SharpExplorer.Core.Listing.FolderCatalog();
        catalog.Add("SmallDir", SharpExplorer.Core.Model.EntryFlags.Directory, 0, 100, 100);
        catalog.Add("HugeDir", SharpExplorer.Core.Model.EntryFlags.Directory, 0, 100, 100);
        catalog.Add("note.txt", SharpExplorer.Core.Model.EntryFlags.None, 500, 100, 100);

        catalog.ApplyFolderSizes(new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
        {
            ["SmallDir"] = 2_000,
            ["HugeDir"] = 5_000_000,
        });

        var spec = new SharpExplorer.Core.Listing.SortSpec();
        spec.SetPrimary(SharpExplorer.Core.Listing.SortKey.Allocated, descending: true);
        catalog.Sort(spec);
        catalog.ApplyFilter(new SharpExplorer.Core.Listing.FilterOptions(), recompile: true);

        Assert.Equal("HugeDir", catalog.GetNameString(in catalog.GetVisibleEntry(0)));
        Assert.Equal("SmallDir", catalog.GetNameString(in catalog.GetVisibleEntry(1)));
        Assert.Equal(5_000_000, catalog.GetVisibleEntry(0).Size);

        var settings = new SharpExplorer.Core.Settings.AppSettings();
        Assert.False(settings.ShowFolderSizeColumns);
        settings.ShowFolderSizeColumns = true;
        Assert.True(settings.Clone().ShowFolderSizeColumns);
    }
}
