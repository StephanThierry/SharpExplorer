using SharpExplorer.Core.Listing;
using SharpExplorer.Core.Model;
using Xunit;

namespace SharpExplorer.Core.Tests;

public sealed class FolderCatalogTests
{
    [Fact]
    public void NaturalSort_OrdersNumericRunsAndFoldersFirst()
    {
        var catalog = new FolderCatalog();
        catalog.Add("file10.txt", EntryFlags.None, 100, 10, 10);
        catalog.Add("file2.txt", EntryFlags.None, 200, 20, 20);
        catalog.Add("file1.txt", EntryFlags.None, 300, 30, 30);
        catalog.Add("Beta", EntryFlags.Directory, 0, 5, 5);
        catalog.Add("Alpha", EntryFlags.Directory, 0, 5, 5);

        var spec = new SortSpec { FolderOrder = FolderOrder.FoldersFirst };
        catalog.Sort(spec);
        catalog.ApplyFilter(new FilterOptions());

        var names = Enumerable.Range(0, catalog.VisibleCount)
            .Select(i => catalog.GetNameString(in catalog.GetVisibleEntry(i)))
            .ToArray();

        Assert.Equal(["Alpha", "Beta", "file1.txt", "file2.txt", "file10.txt"], names);
    }

    [Fact]
    public void Filter_SupportsExtListsNegationGlobRegexAndDotfiles()
    {
        var catalog = new FolderCatalog();
        catalog.Add("photo.jpg", EntryFlags.None, 500, 1, 1);
        catalog.Add("icon.PNG", EntryFlags.None, 400, 1, 1);
        catalog.Add("anim.gif", EntryFlags.None, 300, 1, 1);
        catalog.Add("doc.pdf", EntryFlags.None, 200, 1, 1);
        catalog.Add(".gitignore", EntryFlags.None, 100, 1, 1);
        catalog.Add("ext:literal.txt", EntryFlags.None, 100, 1, 1);
        catalog.Add("secret.txt", EntryFlags.Hidden, 100, 1, 1);
        catalog.Add("SubDir", EntryFlags.Directory, 0, 1, 1);

        catalog.Sort(new SortSpec());

        // Multi-separator ext list
        catalog.ApplyFilter(new FilterOptions { Query = "ext:jpg,png;gif" });
        Assert.Equal(3, catalog.VisibleCount);

        // ext:=pdf syntax
        catalog.ApplyFilter(new FilterOptions { Query = "ext:=pdf" });
        Assert.Equal(1, catalog.VisibleCount);
        Assert.Equal("doc.pdf", catalog.GetNameString(in catalog.GetVisibleEntry(0)));

        // -ext excludes matching files while preserving folders & dotfiles
        catalog.ApplyFilter(new FilterOptions { Query = "-ext:jpg,png,gif" });
        var negNames = Enumerable.Range(0, catalog.VisibleCount)
            .Select(i => catalog.GetNameString(in catalog.GetVisibleEntry(i)))
            .ToHashSet();
        Assert.Contains("SubDir", negNames);
        Assert.Contains(".gitignore", negNames);
        Assert.DoesNotContain("photo.jpg", negNames);

        // Dotfile has no extension
        catalog.ApplyFilter(new FilterOptions { Query = "ext:gitignore" });
        Assert.Equal(0, catalog.VisibleCount);

        // Bare "ext:" treated as literal text
        catalog.ApplyFilter(new FilterOptions { Query = "ext:" });
        Assert.Equal(1, catalog.VisibleCount);
        Assert.Equal("ext:literal.txt", catalog.GetNameString(in catalog.GetVisibleEntry(0)));

        // Glob matching
        catalog.ApplyFilter(new FilterOptions { Query = "*.p??" });
        Assert.Equal(2, catalog.VisibleCount); // icon.PNG, doc.pdf

        // Regex matching
        catalog.ApplyFilter(new FilterOptions { Query = "re:^doc\\.pdf$" });
        Assert.Equal(1, catalog.VisibleCount);

        // Hidden file visibility
        catalog.ApplyFilter(new FilterOptions { Query = "secret", ShowHidden = false });
        Assert.Equal(0, catalog.VisibleCount);
        catalog.ApplyFilter(new FilterOptions { Query = "secret", ShowHidden = true });
        Assert.Equal(1, catalog.VisibleCount);
    }

    [Fact]
    public void Grouping_SupportsAll12Modes()
    {
        var now = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        var catalog = new FolderCatalog();
        catalog.Add("FolderA", EntryFlags.Directory, 0, now.UtcTicks, now.UtcTicks);
        catalog.Add("alpha.txt", EntryFlags.None, 1024, now.UtcTicks, now.UtcTicks, tagMask: 1);
        catalog.Add("beta.pdf", EntryFlags.CloudOnly, 2_000_000, now.AddDays(-10).UtcTicks, now.AddDays(-10).UtcTicks);
        catalog.Sort(new SortSpec());
        catalog.ApplyFilter(new FilterOptions());

        foreach (GroupByMode mode in Enum.GetValues<GroupByMode>())
        {
            var groups = catalog.ComputeGroups(mode, now);
            if (mode == GroupByMode.None)
                Assert.Empty(groups);
            else
                Assert.Equal(catalog.VisibleCount, groups.Sum(g => g.Count));
        }
    }

    [Fact]
    public void SteadyState_FilterAndSort_ZeroGcAllocationBudget()
    {
        var catalog = new FolderCatalog(2048);
        for (int i = 0; i < 2000; i++)
            catalog.Add($"document_{i}_report.pdf", EntryFlags.None, i * 1024L, i, i);

        var spec = new SortSpec();
        var opts = new FilterOptions { Query = "report" };

        // Warmup JIT & precompile filter once
        catalog.Sort(spec);
        catalog.ApplyFilter(opts, recompile: true);

        long beforeFilter = GC.GetAllocatedBytesForCurrentThread();
        catalog.ApplyFilter(opts, recompile: false);
        long filterAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeFilter;

        long beforeSort = GC.GetAllocatedBytesForCurrentThread();
        catalog.Sort(spec);
        long sortAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeSort;

        Assert.Equal(2000, catalog.VisibleCount);
        Assert.Equal(0, filterAlloc);
        Assert.Equal(0, sortAlloc);
    }
}
