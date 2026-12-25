using SharpExplorer.Archives;
using SharpExplorer.Core.Model;
using SharpExplorer.Core.Rename;
using SharpExplorer.Core.Utilities;
using SharpExplorer.Platform.Posix;
using Xunit;

namespace SharpExplorer.Core.Tests;

public sealed class Milestone4And5Tests
{
    [Fact]
    public void ArchiveBrowser_CreatesListsExtractsAndRejectsZipSlip()
    {
        string root = Path.Combine(Path.GetTempPath(), $"se-arc-test-{Environment.ProcessId}-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string dstDir = Path.Combine(root, "dst");
        string zipPath = Path.Combine(root, "pack.zip");
        Directory.CreateDirectory(Path.Combine(srcDir, "docs"));
        File.WriteAllText(Path.Combine(srcDir, "docs", "readme.txt"), "hello archive");
        File.WriteAllText(Path.Combine(srcDir, "top.txt"), "top");

        try
        {
            ArchiveBrowser.CreateZip([srcDir], zipPath);
            var top = ArchiveBrowser.ListEntries(zipPath, "");
            Assert.Single(top);
            Assert.True(top[0].IsDirectory);
            Assert.Equal("src", top[0].Name);

            var inner = ArchiveBrowser.ListEntries(zipPath, "src");
            Assert.Equal(2, inner.Count);

            int extracted = ArchiveBrowser.ExtractZipSafe(zipPath, dstDir);
            Assert.Equal(2, extracted);
            Assert.Equal("hello archive", File.ReadAllText(Path.Combine(dstDir, "src", "docs", "readme.txt")));

            // Zip-slip traversal MUST be rejected
            Assert.Throws<InvalidDataException>(() => ArchiveBrowser.ResolveSafeExtractPath(dstDir, "../../evil.exe"));
            Assert.Throws<InvalidDataException>(() => ArchiveBrowser.ResolveSafeExtractPath(dstDir, "/etc/passwd"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BulkRenameExecutor_SupportsCyclicSwapViaTwoPhaseTempRename()
    {
        string root = Path.Combine(Path.GetTempPath(), $"se-bulk-test-{Environment.ProcessId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string a = Path.Combine(root, "a.txt");
        string b = Path.Combine(root, "b.txt");
        File.WriteAllText(a, "content-A");
        File.WriteAllText(b, "content-B");

        try
        {
            var now = DateTimeOffset.UtcNow;
            var plan = new BulkRenamePlan(
            [
                new BulkRenameStep(a, Path.Combine(root, ".tmp1"), b, null),
                new BulkRenameStep(b, Path.Combine(root, ".tmp2"), a, null),
            ], HasErrors: false);

            var res = BulkRenameExecutor.Execute(plan);
            Assert.True(res.Succeeded, res.ErrorMessage);
            Assert.Equal("content-B", File.ReadAllText(a));
            Assert.Equal("content-A", File.ReadAllText(b));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TagAndPinStore_SupportsBooleanQueriesFollowsMovesDisambiguatesPinsAndValidatesAliases()
    {
        var store = new TagAndPinStore();
        store.AddTag(@"C:\work\a.pdf", "work");
        store.AddTag(@"C:\work\a.pdf", "urgent");
        Assert.True(store.MatchesTagQuery(@"C:\work\a.pdf", "tag:work AND urgent"));
        Assert.False(store.MatchesTagQuery(@"C:\work\a.pdf", "tag:work AND NOT urgent"));
        Assert.True(store.MatchesTagQuery(@"C:\work\a.pdf", "tag:photo OR urgent"));

        store.AddPin(@"C:\work\Reports");
        store.AddPin(@"D:\personal\Reports");
        var pins = store.GetDisambiguatedPins();
        Assert.Contains(pins, p => p.DisplayLabel == "Reports (work)");
        Assert.Contains(pins, p => p.DisplayLabel == "Reports (personal)");
        Assert.True(store.IsPinned(@"C:\work\Reports\"));
        Assert.True(store.RemovePin(@"C:\work\Reports"));
        Assert.False(store.IsPinned(@"C:\work\Reports"));
        Assert.False(store.RemovePin(@"C:\does\not\exist"));

        store.FollowMoveOrRename(@"C:\work\a.pdf", @"C:\archive\a.pdf");
        Assert.Contains("urgent", store.GetTags(@"C:\archive\a.pdf"));
        Assert.Empty(store.GetTags(@"C:\work\a.pdf"));

        Assert.Null(store.TryAddAlias("proj", @"D:\dev\proj"));
        Assert.NotNull(store.TryAddAlias("PROJ", @"D:\other"));
        Assert.NotNull(store.TryAddAlias("bad name", @"D:\other"));
    }

    [Fact]
    public void ExplorerUtilities_ComputesChecksumsComparesFoldersAndParsesGitStatus()
    {
        string root = Path.Combine(Path.GetTempPath(), $"se-util-test-{Environment.ProcessId}-{Guid.NewGuid():N}");
        string left = Path.Combine(root, "L");
        string right = Path.Combine(root, "R");
        Directory.CreateDirectory(left);
        Directory.CreateDirectory(right);
        File.WriteAllText(Path.Combine(left, "same.txt"), "hello");
        File.WriteAllText(Path.Combine(right, "same.txt"), "hello");
        File.WriteAllText(Path.Combine(left, "diff.txt"), "1111");
        File.WriteAllText(Path.Combine(right, "diff.txt"), "2222");
        File.WriteAllText(Path.Combine(left, "onlyL.txt"), "L");

        try
        {
            var sums = ExplorerUtilities.ComputeChecksums(Path.Combine(left, "same.txt"));
            Assert.Equal("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", sums.Sha256);
            Assert.Equal("3610a686", sums.Crc32Hex);

            var diffs = ExplorerUtilities.CompareFolders(left, right);
            Assert.Contains(diffs, d => d.RelativePath == "same.txt" && d.Status == "Identical");
            Assert.Contains(diffs, d => d.RelativePath == "diff.txt" && d.Status == "Content differs");
            Assert.Contains(diffs, d => d.RelativePath == "onlyL.txt" && d.Status == "Only in left");

            var git = ExplorerUtilities.ParseGitPorcelainStatus(" M src/a.cs\n?? new.txt\nA  added.cs\n");
            Assert.Equal(GitFileStatus.Modified, git[@"src\a.cs"]);
            Assert.Equal(GitFileStatus.Untracked, git["new.txt"]);
            Assert.Equal(GitFileStatus.Added, git["added.cs"]);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void PosixTrashService_GeneratesTrashInfoAndMovesWithCollisionSuffix()
    {
        string root = Path.Combine(Path.GetTempPath(), $"se-posix-trash-{Environment.ProcessId}-{Guid.NewGuid():N}");
        string trashDir = Path.Combine(root, "Trash");
        string f1 = Path.Combine(root, "note.txt");
        string f2 = Path.Combine(root, "sub", "note.txt");
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        File.WriteAllText(f1, "first");
        File.WriteAllText(f2, "second");

        try
        {
            var ts = new DateTimeOffset(2026, 12, 25, 16, 0, 0, TimeSpan.Zero);
            string moved1 = PosixTrashService.MoveToTrashDirectory(f1, trashDir, ts);
            string moved2 = PosixTrashService.MoveToTrashDirectory(f2, trashDir, ts);

            Assert.True(File.Exists(moved1));
            Assert.True(File.Exists(moved2));
            Assert.NotEqual(Path.GetFileName(moved1), Path.GetFileName(moved2));

            string info1 = File.ReadAllText(Path.Combine(trashDir, "info", Path.GetFileName(moved1) + ".trashinfo"));
            Assert.Contains("[Trash Info]", info1);
            Assert.Contains("DeletionDate=2026-12-25T16:00:00", info1);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
