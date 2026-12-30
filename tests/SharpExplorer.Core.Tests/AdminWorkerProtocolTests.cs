using SharpExplorer.Core.Operations;
using SharpExplorer.Core.Settings;
using Xunit;

namespace SharpExplorer.Core.Tests;

public sealed class AdminWorkerProtocolTests
{
    [Fact]
    public void CommandRoundTrip_CopyOrMove()
    {
        var cmd = new AdminWorkerCommand
        {
            Type = AdminWorkerCommand.TypeCopyOrMove,
            OpId = 42,
            Kind = TransferKind.Copy,
            Sources = [@"C:\Program Files\Foo"],
            DestinationDirectory = @"D:\Backup",
            Verify = CopyVerifyMode.Quick,
            TargetDisk = DiskKind.NvmeSsd,
            StripWslZoneIdentifier = true,
            JournalDirectory = @"C:\Temp\jrn",
            ReadOnlyMode = ReadOnlyPolicy.CopyKeepSource,
            ConflictChoices = [new AdminConflictChoiceDto(@"D:\Backup\Foo\a.txt", ConflictChoice.KeepBoth)],
        };

        string json = AdminWorkerSerializer.SerializeCommand(cmd);
        var roundTrip = AdminWorkerSerializer.DeserializeCommand(json);

        Assert.NotNull(roundTrip);
        Assert.Equal(AdminWorkerCommand.TypeCopyOrMove, roundTrip!.Type);
        Assert.Equal(42UL, roundTrip.OpId);
        Assert.Equal(TransferKind.Copy, roundTrip.Kind);
        Assert.Equal([@"C:\Program Files\Foo"], roundTrip.Sources);
        Assert.Equal(@"D:\Backup", roundTrip.DestinationDirectory);
        Assert.Equal(CopyVerifyMode.Quick, roundTrip.Verify);
        Assert.Equal(DiskKind.NvmeSsd, roundTrip.TargetDisk);
        Assert.Equal(ReadOnlyPolicy.CopyKeepSource, roundTrip.ReadOnlyMode);
        Assert.Single(roundTrip.ConflictChoices!);
        Assert.Equal(ConflictChoice.KeepBoth, roundTrip.ConflictChoices![0].Choice);
    }

    [Fact]
    public void EventRoundTrip_Completed()
    {
        var ev = new AdminWorkerEvent
        {
            Type = AdminWorkerEvent.TypeCompleted,
            OpId = 7,
            Succeeded = false,
            FilesCompleted = 3,
            FailedItems = [@"C:\Program Files\locked.dll: Access denied"],
            CompletedPairs = [new AdminPairDto(@"C:\src\a.txt", @"D:\dst\a.txt")],
            ErrorMessage = "1 item(s) failed."
        };

        string json = AdminWorkerSerializer.SerializeEvent(ev);
        var roundTrip = AdminWorkerSerializer.DeserializeEvent(json);

        Assert.NotNull(roundTrip);
        Assert.Equal(AdminWorkerEvent.TypeCompleted, roundTrip!.Type);
        Assert.Equal(7UL, roundTrip.OpId);
        Assert.False(roundTrip.Succeeded);
        Assert.Equal(3, roundTrip.FilesCompleted);
        Assert.Single(roundTrip.FailedItems);
        Assert.Single(roundTrip.CompletedPairs);
        Assert.Equal(@"D:\dst\a.txt", roundTrip.CompletedPairs[0].To);
    }

    [Fact]
    public void EventRoundTrip_NeedsConflictsSummary()
    {
        var ev = new AdminWorkerEvent
        {
            Type = AdminWorkerEvent.TypeNeedsConflicts,
            OpId = 11,
            ConflictSummary = new AdminConflictSummaryDto(
                TotalCount: 100_000,
                IdenticalCount: 99_500,
                SourceNewerCount: 300,
                SourceOlderCount: 200,
                DifferentSizeCount: 150)
        };

        string json = AdminWorkerSerializer.SerializeEvent(ev);
        var roundTrip = AdminWorkerSerializer.DeserializeEvent(json);

        Assert.NotNull(roundTrip);
        Assert.Equal(AdminWorkerEvent.TypeNeedsConflicts, roundTrip!.Type);
        Assert.Equal(11UL, roundTrip.OpId);
        Assert.NotNull(roundTrip.ConflictSummary);
        Assert.Equal(100_000, roundTrip.ConflictSummary!.TotalCount);
        Assert.Equal(99_500, roundTrip.ConflictSummary.IdenticalCount);
        Assert.Equal(300, roundTrip.ConflictSummary.SourceNewerCount);
        Assert.Equal(200, roundTrip.ConflictSummary.SourceOlderCount);
        Assert.Equal(150, roundTrip.ConflictSummary.DifferentSizeCount);
    }

    [Fact]
    public void CommandRoundTrip_ResolveConflictsRule()
    {
        var cmd = new AdminWorkerCommand
        {
            Type = AdminWorkerCommand.TypeResolveConflicts,
            OpId = 11,
            ProceedConflicts = true,
            ConflictRule = ConflictRule.SkipIdentical,
            VerifyConflictsWithSha256 = true
        };

        string json = AdminWorkerSerializer.SerializeCommand(cmd);
        var roundTrip = AdminWorkerSerializer.DeserializeCommand(json);

        Assert.NotNull(roundTrip);
        Assert.Equal(AdminWorkerCommand.TypeResolveConflicts, roundTrip!.Type);
        Assert.True(roundTrip.ProceedConflicts);
        Assert.Equal(ConflictRule.SkipIdentical, roundTrip.ConflictRule);
        Assert.True(roundTrip.VerifyConflictsWithSha256);
    }

    [Fact]
    public void SummarizeConflicts_UsesTwoSecondTolerance()
    {
        var baseTime = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
        var conflicts = new List<ConflictItem>
        {
            new(@"C:\a\1.txt", @"D:\b\1.txt", 100, 100, baseTime, baseTime.AddSeconds(1)),
            new(@"C:\a\2.txt", @"D:\b\2.txt", 100, 100, baseTime.AddSeconds(10), baseTime),
            new(@"C:\a\3.txt", @"D:\b\3.txt", 100, 100, baseTime.AddSeconds(-10), baseTime),
            new(@"C:\a\4.txt", @"D:\b\4.txt", 250, 100, baseTime, baseTime),
        };

        var summary = TransferPlanner.SummarizeConflicts(conflicts);

        Assert.Equal(4, summary.TotalCount);
        Assert.Equal(1, summary.IdenticalCount);
        Assert.Equal(1, summary.SourceNewerCount);
        Assert.Equal(1, summary.SourceOlderCount);
        Assert.Equal(1, summary.DifferentSizeCount);
    }
}
