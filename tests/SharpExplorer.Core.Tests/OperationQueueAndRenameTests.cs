using SharpExplorer.Core.Model;
using SharpExplorer.Core.Operations;
using SharpExplorer.Core.Rename;
using SharpExplorer.Core.Settings;
using Xunit;

namespace SharpExplorer.Core.Tests;

public sealed class OperationQueueAndRenameTests
{
    [Fact]
    public void OperationQueue_RunsFifoCancelsCleanlyAndSupportsRunNow()
    {
        var started = new List<ulong>();
        var q = new OperationQueue { QueueFileOps = true };

        var op1 = q.Enqueue(OpKind.Copy, "copy 1", [@"C:\a\1.bin"], @"D:\dst", onStart: () => started.Add(1));
        var op2 = q.Enqueue(OpKind.Copy, "copy 2", [@"C:\a\2.bin"], @"D:\dst", onStart: () => started.Add(2));
        var op3 = q.Enqueue(OpKind.Delete, "delete 3", [@"D:\dst\old.bin"], onStart: () => started.Add(3));
        var op4 = q.Enqueue(OpKind.Extract, "extract 4", [@"C:\a\pack.zip"], @"D:\dst", onStart: () => started.Add(4));

        Assert.Equal(OpPhase.Running, op1.Phase);
        Assert.Equal(OpPhase.Queued, op2.Phase);
        Assert.Equal(OpPhase.Queued, op3.Phase);
        Assert.Equal(OpPhase.Queued, op4.Phase);
        Assert.Equal([1UL], started);

        // Pending markers expose ghost arrival for queued copy & red tint for queued delete
        var markers = q.GetPendingMarkersForFolder(@"D:\dst");
        Assert.Contains(markers, m => m.Name == "1.bin" && m.Marker == PendingItemMarker.Arriving);
        Assert.Contains(markers, m => m.Name == "2.bin" && m.Marker == PendingItemMarker.QueuedArrival);
        Assert.Contains(markers, m => m.Name == "old.bin" && m.Marker == PendingItemMarker.QueuedDelete);

        // Cancelling a queued item never starts its worker
        Assert.True(q.Cancel(op3.Id));
        Assert.Equal(OpPhase.Cancelled, op3.Phase);
        Assert.DoesNotContain(3UL, started);

        // Run-now starts op4 out of order
        Assert.True(q.RunNow(op4.Id));
        Assert.Equal(OpPhase.Running, op4.Phase);
        Assert.Contains(4UL, started);

        // Completing op1 & op4 automatically starts remaining FIFO op2
        Assert.True(q.Complete(op1.Id));
        Assert.Equal(OpPhase.Queued, op2.Phase); // op4 is still running serial
        Assert.True(q.Complete(op4.Id));
        Assert.Equal(OpPhase.Running, op2.Phase);
        Assert.Contains(2UL, started);
    }

    [Fact]
    public void OperationQueue_NonSerialDoesNotBlockSerial_AndQueuedOnlyDoesNotTick()
    {
        var q = new OperationQueue { QueueFileOps = true };
        var bg = q.Enqueue(OpKind.Other, "download", [], serialOverride: false);
        Assert.Equal(OpPhase.Running, bg.Phase);
        Assert.False(q.HasRunningSerial);

        var copy = q.Enqueue(OpKind.Copy, "copy", [@"C:\x.txt"], @"D:\");
        Assert.Equal(OpPhase.Running, copy.Phase);
        Assert.True(q.HasRunningSerial);

        Assert.False(OperationQueue.ShouldNotifyOnFinish(OpPhase.Queued));
        Assert.False(OperationQueue.ShouldNotifyOnFinish(OpPhase.Running));
        Assert.False(OperationQueue.ShouldNotifyOnFinish(OpPhase.Cancelled));
        Assert.True(OperationQueue.ShouldNotifyOnFinish(OpPhase.Done));
        Assert.True(OperationQueue.ShouldNotifyOnFinish(OpPhase.Failed));
    }

    [Fact]
    public void BlockedMkdir_HandsTopLevelSourceWholeToShell()
    {
        string srcA = @"\\nas\software\ardour-win64";
        string srcB = @"\\nas\software\other";
        string dest = @"C:\Program Files";
        string[] blocked = [Path.Combine(dest, "ardour-win64"), Path.Combine(dest, @"ardour-win64\bin")];

        Assert.Equal(
            [srcA],
            BlockedDirectoryFallbackPlanner.WholeSourcesForBlockedDirs([srcA, srcB], dest, [], blocked));

        Assert.Equal(
            [srcA],
            BlockedDirectoryFallbackPlanner.WholeSourcesForBlockedDirs([srcA], dest, [srcA], blocked));

        Assert.Empty(
            BlockedDirectoryFallbackPlanner.WholeSourcesForBlockedDirs([srcA], dest, [], []));
    }

    [Fact]
    public void RenameMergeClassifier_SuggestsMergeOnlyForLocalRealFolders()
    {
        string root = Path.Combine(Path.GetTempPath(), $"se-rename-clash-{Environment.ProcessId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "dir_a"));
        Directory.CreateDirectory(Path.Combine(root, "dir_b"));
        File.WriteAllText(Path.Combine(root, "file_a.txt"), "a");
        File.WriteAllText(Path.Combine(root, "file_b.txt"), "b");

        try
        {
            Assert.Equal(RenameClash.None, RenameMergeClassifier.Classify(Path.Combine(root, "dir_a"), Path.Combine(root, "missing"), false));
            Assert.Equal(RenameClash.None, RenameMergeClassifier.Classify(Path.Combine(root, "dir_a"), Path.Combine(root, "DIR_A"), false));
            Assert.Equal(RenameClash.MergeFolders, RenameMergeClassifier.Classify(Path.Combine(root, "dir_a"), Path.Combine(root, "dir_b"), false));
            Assert.Equal(RenameClash.Blocked, RenameMergeClassifier.Classify(Path.Combine(root, "dir_a"), Path.Combine(root, "dir_b"), true));
            Assert.Equal(RenameClash.Blocked, RenameMergeClassifier.Classify(Path.Combine(root, "file_a.txt"), Path.Combine(root, "dir_b"), false));
            Assert.Equal(RenameClash.Blocked, RenameMergeClassifier.Classify(Path.Combine(root, "dir_a"), Path.Combine(root, "file_b.txt"), false));
            Assert.Equal(RenameClash.Blocked, RenameMergeClassifier.Classify(Path.Combine(root, "file_a.txt"), Path.Combine(root, "file_b.txt"), false));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BulkRenamePlanner_ExpandsTokensAndRejectsReservedNames()
    {
        var now = new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero);
        var inputs = new[]
        {
            new BulkRenameInput(@"C:\photos\imgA.jpg", now, now, false),
            new BulkRenameInput(@"C:\photos\imgB.jpg", now, now, false),
        };

        var plan = BulkRenamePlanner.Plan(inputs, new BulkRenameOptions(Pattern: "trip_{today}_{n:000}"), now);
        Assert.False(plan.HasErrors);
        Assert.Equal(@"C:\photos\trip_2026-12-25_001.jpg", plan.Steps[0].FinalPath);
        Assert.Equal(@"C:\photos\trip_2026-12-25_002.jpg", plan.Steps[1].FinalPath);

        var bad = BulkRenamePlanner.Plan(inputs, new BulkRenameOptions(Pattern: "CON"), now);
        Assert.True(bad.HasErrors);
        Assert.NotNull(bad.Steps[0].ValidationError);
    }

    [Fact]
    public void TreeDriveSpaceText_RespectsSettingsAndSkipsEmptyAndGoogleDrive()
    {
        var drives = new[]
        {
            new DriveModel('C', @"C:\", "Local Disk", "NTFS", 500UL * 1_073_741_824, 200UL * 1_073_741_824, DriveKind.Fixed),
            new DriveModel('D', @"D:\", "Empty", "", 0, 0, DriveKind.Optical, NoMedia: true),
            new DriveModel('G', @"G:\", "Google Drive", "FAT32", 100UL * 1_073_741_824, 50UL * 1_073_741_824, DriveKind.Network),
        };

        Assert.Null(DriveSpaceFormatter.FormatTreeDriveSpace(drives, @"C:\", showSpace: false, freeOfTotal: false));
        Assert.Equal("300 GB / 500 GB", DriveSpaceFormatter.FormatTreeDriveSpace(drives, @"C:\", showSpace: true, freeOfTotal: false));
        Assert.Equal("200 GB free / 500 GB", DriveSpaceFormatter.FormatTreeDriveSpace(drives, @"C:\", showSpace: true, freeOfTotal: true));
        Assert.Null(DriveSpaceFormatter.FormatTreeDriveSpace(drives, @"D:\", showSpace: true, freeOfTotal: false));
        Assert.Null(DriveSpaceFormatter.FormatTreeDriveSpace(drives, @"G:\", showSpace: true, freeOfTotal: false));
        Assert.Null(DriveSpaceFormatter.FormatTreeDriveSpace(drives, @"E:\", showSpace: true, freeOfTotal: false));
    }

    [Fact]
    public void SettingsStore_DefaultsAndCorruptBackupUseEnglishSuffix()
    {
        var defaults = new AppSettings();
        Assert.True(defaults.QueueFileOps);
        Assert.False(defaults.RunInBackground);
        Assert.True(defaults.SidebarDriveSpace);

        string dir = Path.Combine(Path.GetTempPath(), $"se-settings-{Environment.ProcessId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "settings.json");

        try
        {
            File.WriteAllText(file, "{ broken json");
            var loaded = SettingsStore.Load(file);
            Assert.True(loaded.QueueFileOps);
            Assert.Contains(Directory.GetFiles(dir), f => Path.GetFileName(f).StartsWith("settings.json.corrupt-"));

            loaded.SidebarDriveFree = true;
            SettingsStore.Save(file, loaded);
            var reloaded = SettingsStore.Load(file);
            Assert.True(reloaded.SidebarDriveFree);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
