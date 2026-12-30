using SharpExplorer.Core.Operations;
using SharpExplorer.Core.Rename;
using SharpExplorer.Core.Settings;
using SharpExplorer.Platform.Windows;
using Xunit;

namespace SharpExplorer.Core.Tests;

public sealed class TransferEngineTests
{
    [Fact]
    public void TransferPlanner_EnforcesMoveQuickVerifyAndDiskThreadScaling()
    {
        Assert.Equal(CopyVerifyMode.Quick, TransferPlanner.EffectiveVerifyMode(TransferKind.Move, CopyVerifyMode.Off));
        Assert.Equal(CopyVerifyMode.Full, TransferPlanner.EffectiveVerifyMode(TransferKind.Move, CopyVerifyMode.Full));
        Assert.Equal(CopyVerifyMode.Off, TransferPlanner.EffectiveVerifyMode(TransferKind.Copy, CopyVerifyMode.Off));

        Assert.Equal(1, TransferPlanner.RecommendedThreads(TransferKind.Move, sameVolume: true, DiskKind.NvmeSsd, 16));
        Assert.Equal(1, TransferPlanner.RecommendedThreads(TransferKind.Copy, sameVolume: false, DiskKind.Hdd, 16));
        Assert.Equal(1, TransferPlanner.RecommendedThreads(TransferKind.Copy, sameVolume: false, DiskKind.UsbStick, 16));
        Assert.Equal(1, TransferPlanner.RecommendedThreads(TransferKind.Copy, sameVolume: false, DiskKind.Network, 16));
        Assert.Equal(DiskKind.Network, TransferPlanner.BottleneckDiskKind(DiskKind.Network, DiskKind.NvmeSsd));
        Assert.Equal(DiskKind.UsbStick, TransferPlanner.BottleneckDiskKind(DiskKind.NvmeSsd, DiskKind.UsbStick));
        Assert.InRange(TransferPlanner.RecommendedThreads(TransferKind.Copy, sameVolume: false, DiskKind.SataSsd, 16), 4, 8);
        Assert.InRange(TransferPlanner.RecommendedThreads(TransferKind.Copy, sameVolume: false, DiskKind.NvmeSsd, 32), 4, 16);
    }

    [Fact]
    public void TransferPlanner_DetectsSelfIntoSelfAndOrdersBigFilesFirst()
    {
        Assert.True(TransferPlanner.IsSelfIntoSelf(@"C:\Work\Proj", @"C:\Work\Proj"));
        Assert.True(TransferPlanner.IsSelfIntoSelf(@"C:\Work\Proj", @"C:\Work\Proj\Sub"));
        Assert.False(TransferPlanner.IsSelfIntoSelf(@"C:\Work\Proj", @"C:\Work\Proj2"));

        var jobs = new[]
        {
            new TransferJob(@"C:\a\s1.txt", @"D:\d1\s1.txt", 100, false, false),
            new TransferJob(@"C:\a\s2.txt", @"D:\d1\s2.txt", 100, false, false),
            new TransferJob(@"C:\b\s3.txt", @"D:\d2\s3.txt", 100, false, false),
            new TransferJob(@"C:\c\big.iso", @"D:\d3\big.iso", 20L * 1024 * 1024, false, false),
        };
        var ordered = TransferPlanner.OrderJobs(jobs);
        Assert.Equal("big.iso", Path.GetFileName(ordered[0].SourcePath));
        // Round-robin alternates d1 / d2
        Assert.NotEqual(Path.GetDirectoryName(ordered[1].DestinationPath), Path.GetDirectoryName(ordered[2].DestinationPath));
    }

    [Fact]
    public void FastCopyEngine_CopiesWithFullVerifyResolvesConflictsAndSupportsUndoStack()
    {
        string root = Path.Combine(Path.GetTempPath(), $"se-copy-test-{Environment.ProcessId}-{Guid.NewGuid():N}");
        string srcDir = Path.Combine(root, "src");
        string dstDir = Path.Combine(root, "dst");
        string jrnDir = Path.Combine(root, "journals");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(dstDir);

        string srcFile = Path.Combine(srcDir, "alpha.txt");
        string existingDst = Path.Combine(dstDir, "alpha.txt");
        File.WriteAllText(srcFile, "NEW CONTENT 123456");
        File.WriteAllText(existingDst, "OLD");

        try
        {
            var engine = new FastCopyEngine();
            var plan = engine.BuildPlan(TransferKind.Copy, [srcFile], dstDir, out string? fatal);
            Assert.Null(fatal);
            Assert.Single(plan.Conflicts);

            // KeepBoth conflict resolution
            var choices = new Dictionary<string, ConflictChoice>(StringComparer.OrdinalIgnoreCase)
            {
                [existingDst] = ConflictChoice.KeepBoth
            };
            var res = engine.Execute(
                plan,
                new CopyExecutionOptions(TransferKind.Copy, CopyVerifyMode.Full, DiskKind.NvmeSsd, JournalDirectory: jrnDir),
                choices,
                null,
                () => false,
                null,
                CancellationToken.None);

            Assert.True(res.Succeeded, res.ErrorMessage);
            Assert.Equal("OLD", File.ReadAllText(existingDst));
            string keepBothFile = Path.Combine(dstDir, "alpha (1).txt");
            Assert.True(File.Exists(keepBothFile));
            Assert.Equal("NEW CONTENT 123456", File.ReadAllText(keepBothFile));
            Assert.Empty(Directory.GetFiles(jrnDir, "*.jrn")); // Deleted on clean finish

            // Skip conflict resolution leaves existing file intact
            var skipRes = engine.Execute(
                plan,
                new CopyExecutionOptions(TransferKind.Copy, CopyVerifyMode.Quick, DiskKind.NvmeSsd),
                new Dictionary<string, ConflictChoice>(StringComparer.OrdinalIgnoreCase) { [existingDst] = ConflictChoice.Skip },
                null,
                () => false,
                null,
                CancellationToken.None);
            Assert.True(skipRes.Succeeded);
            Assert.Equal("OLD", File.ReadAllText(existingDst));

            // Self-into-self rejection
            var selfPlan = engine.BuildPlan(TransferKind.Copy, [srcDir], Path.Combine(srcDir, "nested"), out string? selfErr);
            Assert.NotNull(selfErr);
            Assert.Empty(selfPlan.Jobs);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TransferJournal_DetectsInterruptedJobsAndUndoStackEnforcesMax50()
    {
        string jrnDir = Path.Combine(Path.GetTempPath(), $"se-jrn-test-{Environment.ProcessId}-{Guid.NewGuid():N}");
        try
        {
            using (var j = new TransferJournal(jrnDir, new TransferJournalRecord
            {
                Id = "test01",
                Kind = TransferKind.Copy,
                OwnerPid = Environment.ProcessId,
                DestinationDirectory = @"D:\Dst",
                PlannedJobs =
                [
                    new JournalEntry(@"C:\a.bin", @"D:\Dst\a.bin", 10),
                    new JournalEntry(@"C:\b.bin", @"D:\Dst\b.bin", 20),
                ]
            }))
            {
                j.MarkCompleted(@"C:\a.bin");
                j.FlushNow();
            }

            var interrupted = TransferJournal.FindInterrupted(jrnDir, currentPid: Environment.ProcessId);
            Assert.Single(interrupted);
            Assert.Single(interrupted[0].Record.CompletedSources);

            var undo = new UndoStack();
            for (ulong i = 1; i <= 55; i++)
                undo.Push(new UndoRecord(i, UndoActionKind.Transferred, $"op {i}", [], []));
            Assert.Equal(UndoStack.MaxDepth, undo.UndoCount);
            Assert.True(undo.CanUndoOperation(55));
            Assert.False(undo.CanUndoOperation(54));
            var popped = undo.PopUndo();
            Assert.Equal(55UL, popped?.OperationId);
            Assert.Equal(1, undo.RedoCount);
        }
        finally
        {
            if (Directory.Exists(jrnDir)) Directory.Delete(jrnDir, recursive: true);
        }
    }

    [Fact]
    public void FastCopyEngine_RenameMergeFolderHandlesEmptyAndNonEmpty()
    {
        string root = Path.Combine(Path.GetTempPath(), $"se-merge-test-{Environment.ProcessId}-{Guid.NewGuid():N}");
        string dirA = Path.Combine(root, "A");
        string dirB = Path.Combine(root, "B");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        File.WriteAllText(Path.Combine(dirA, "insideA.txt"), "hello");
        File.WriteAllText(Path.Combine(dirB, "insideB.txt"), "world");

        try
        {
            Assert.Equal(RenameClash.MergeFolders, RenameMergeClassifier.Classify(dirA, dirB, isRemote: false));

            var children = Directory.GetFileSystemEntries(dirA);
            var engine = new FastCopyEngine();
            var plan = engine.BuildPlan(TransferKind.Move, children, dirB, out string? err);
            Assert.Null(err);
            var res = engine.Execute(plan, new CopyExecutionOptions(TransferKind.Move, CopyVerifyMode.Quick, DiskKind.NvmeSsd), null, null, () => false, null, CancellationToken.None);
            Assert.True(res.Succeeded);
            Assert.True(File.Exists(Path.Combine(dirB, "insideA.txt")));
            Assert.True(File.Exists(Path.Combine(dirB, "insideB.txt")));

            Directory.Delete(dirA); // Now empty, safe to remove
            Assert.False(Directory.Exists(dirA));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TransferJournal_CleanupInterruptedTempFiles_RemovesOrphansAndJournal()
    {
        string root = Path.Combine(Path.GetTempPath(), $"se-orphan-test-{Environment.ProcessId}-{Guid.NewGuid():N}");
        string jrnDir = Path.Combine(root, "journals");
        string dstDir = Path.Combine(root, "dst");
        Directory.CreateDirectory(dstDir);

        string doneDst = Path.Combine(dstDir, "done.bin");
        string pendingDst = Path.Combine(dstDir, "pending.bin");
        string pendingTmp = pendingDst + TransferJournal.TempFileExtension;
        string legacyDst = Path.Combine(dstDir, "legacy.bin");
        string legacyTmp = legacyDst + TransferJournal.LegacyTempFileExtension;
        string doneTmp = doneDst + TransferJournal.TempFileExtension;

        try
        {
            File.WriteAllText(doneDst, "done");
            File.WriteAllText(doneTmp, "keep-not-orphan");
            File.WriteAllText(pendingTmp, "orphan-new");
            File.SetAttributes(pendingTmp, File.GetAttributes(pendingTmp) | FileAttributes.Hidden);
            File.WriteAllText(legacyTmp, "orphan-legacy");

            using (var j = new TransferJournal(jrnDir, new TransferJournalRecord
            {
                Id = "orphan01",
                Kind = TransferKind.Copy,
                OwnerPid = Environment.ProcessId,
                DestinationDirectory = dstDir,
                PlannedJobs =
                [
                    new JournalEntry(@"C:\src\done.bin", doneDst, 4),
                    new JournalEntry(@"C:\src\pending.bin", pendingDst, 10),
                    new JournalEntry(@"C:\src\legacy.bin", legacyDst, 13),
                ]
            }))
            {
                j.MarkCompleted(@"C:\src\done.bin");
                j.FlushNow();
            }

            int deleted = TransferJournal.CleanupInterruptedTempFiles(jrnDir, Environment.ProcessId);

            Assert.Equal(2, deleted);
            Assert.False(File.Exists(pendingTmp));
            Assert.False(File.Exists(legacyTmp));
            Assert.True(File.Exists(doneDst));
            Assert.True(File.Exists(doneTmp));
            Assert.Empty(Directory.GetFiles(jrnDir, "*.jrn"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
