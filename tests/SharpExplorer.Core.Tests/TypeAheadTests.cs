using SharpExplorer.Core.Listing;
using SharpExplorer.Core.Model;
using Xunit;

namespace SharpExplorer.Core.Tests;

public sealed class TypeAheadTests
{
    [Fact]
    public void FindPrefixMatch_JumpsIncrementallyAndCyclesRepeatedLetters()
    {
        var catalog = new FolderCatalog();
        catalog.Add("alpha.txt", EntryFlags.None, 10, 1, 1);
        catalog.Add("report-2.pdf", EntryFlags.None, 20, 1, 1);
        catalog.Add("report-10.pdf", EntryFlags.None, 30, 1, 1);
        catalog.Add("README.md", EntryFlags.None, 40, 1, 1);
        catalog.Add("notes.txt", EntryFlags.None, 50, 1, 1);

        var spec = new SortSpec();
        spec.SetPrimary(SortKey.Name, descending: false);
        catalog.Sort(spec);
        catalog.ApplyFilter(new FilterOptions(), recompile: true);

        // Sorted visible order: alpha.txt (0), notes.txt (1), README.md (2), report-2.pdf (3), report-10.pdf (4)
        int hitR = catalog.FindPrefixMatch("r", 0);
        Assert.Equal("README.md", catalog.GetNameString(in catalog.GetVisibleEntry(hitR)));

        // Typing "re" -> still README.md; typing "rea" -> README.md
        int hitRe = catalog.FindPrefixMatch("re", hitR);
        Assert.Equal("README.md", catalog.GetNameString(in catalog.GetVisibleEntry(hitRe)));
        int hitRea = catalog.FindPrefixMatch("rea", hitRe);
        Assert.Equal("README.md", catalog.GetNameString(in catalog.GetVisibleEntry(hitRea)));

        // Typing "rep" jumps to report-2.pdf
        int hitRep = catalog.FindPrefixMatch("rep", hitRea);
        Assert.Equal("report-2.pdf", catalog.GetNameString(in catalog.GetVisibleEntry(hitRep)));

        // Repeated single letter "r" cycles README.md -> report-2.pdf -> report-10.pdf -> wraps to README.md
        int cycle1 = catalog.FindPrefixMatch("r", hitR + 1);
        Assert.Equal("report-2.pdf", catalog.GetNameString(in catalog.GetVisibleEntry(cycle1)));
        int cycle2 = catalog.FindPrefixMatch("r", cycle1 + 1);
        Assert.Equal("report-10.pdf", catalog.GetNameString(in catalog.GetVisibleEntry(cycle2)));
        int cycleWrap = catalog.FindPrefixMatch("r", cycle2 + 1);
        Assert.Equal("README.md", catalog.GetNameString(in catalog.GetVisibleEntry(cycleWrap)));

        // No match returns -1
        Assert.Equal(-1, catalog.FindPrefixMatch("zzz", 0));
    }

    [Fact]
    public void TagAndPinStore_FormatsDriveRootsAndDisambiguatesRootParents()
    {
        var store = new TagAndPinStore();
        store.AddPin(@"D:\");
        store.AddPin(@"C:\Users\MSI");
        store.AddPin(@"C:\Temp");
        store.AddPin(@"D:\Temp");

        var pins = store.GetDisambiguatedPins();
        Assert.Equal(@"D:\", pins[0].DisplayLabel);
        Assert.Equal("MSI", pins[1].DisplayLabel);
        Assert.Equal("Temp (C:)", pins[2].DisplayLabel);
        Assert.Equal("Temp (D:)", pins[3].DisplayLabel);
    }
}
