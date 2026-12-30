using System.Text.Json;
using System.Text.Json.Serialization;
using SharpExplorer.Core.Settings;

namespace SharpExplorer.Core.Operations;

public enum AdminWorkerState : byte
{
    Disabled = 0,
    Starting = 1,
    Running = 2,
    Stopping = 3,
    Error = 4,
}

public sealed record AdminConflictChoiceDto(string DestinationPath, ConflictChoice Choice);

public sealed record AdminConflictSummaryDto(
    int TotalCount,
    int IdenticalCount,
    int SourceNewerCount,
    int SourceOlderCount,
    int DifferentSizeCount,
    string? SingleFileName = null,
    long SingleSourceSize = 0,
    long SingleDestinationSize = 0,
    long? SingleSourceModifiedUtcTicks = null,
    long? SingleDestinationModifiedUtcTicks = null);

public sealed record AdminPairDto(string From, string To);

public sealed class AdminWorkerCommand
{
    public string Type { get; set; } = "";
    public string? Token { get; set; }
    public ulong OpId { get; set; }
    public TransferKind Kind { get; set; }
    public List<string> Sources { get; set; } = [];
    public string? DestinationDirectory { get; set; }
    public CopyVerifyMode Verify { get; set; }
    public DiskKind TargetDisk { get; set; }
    public bool StripWslZoneIdentifier { get; set; } = true;
    public string? JournalDirectory { get; set; }
    public ReadOnlyPolicy ReadOnlyMode { get; set; } = ReadOnlyPolicy.RemoveAttribute;
    public List<AdminConflictChoiceDto>? ConflictChoices { get; set; }
    public ConflictRule? ConflictRule { get; set; }
    public bool VerifyConflictsWithSha256 { get; set; }
    public bool ProceedConflicts { get; set; }
    public string? RemoveEmptySourceAfter { get; set; }
    public bool Paused { get; set; }
    public bool WaitForCurrent { get; set; }

    public const string TypeHello = "hello";
    public const string TypeCopyOrMove = "copy_or_move";
    public const string TypeDeletePermanent = "delete_permanent";
    public const string TypeResolveConflicts = "resolve_conflicts";
    public const string TypeSetPaused = "set_paused";
    public const string TypeCancel = "cancel";
    public const string TypeShutdown = "shutdown";
}

public sealed class AdminWorkerEvent
{
    public string Type { get; set; } = "";
    public int WorkerPid { get; set; }
    public ulong OpId { get; set; }
    public string? Message { get; set; }
    public long BytesDone { get; set; }
    public long BytesTotal { get; set; }
    public int FilesDone { get; set; }
    public int FilesTotal { get; set; }
    public string? CurrentItem { get; set; }
    public long CurrentFileBytesDone { get; set; }
    public long CurrentFileBytesTotal { get; set; }
    public long CurrentFileElapsedMs { get; set; }
    public bool Succeeded { get; set; }
    public bool Cancelled { get; set; }
    public int FilesCompleted { get; set; }
    public List<string> FailedItems { get; set; } = [];
    public List<AdminPairDto> CompletedPairs { get; set; } = [];
    public AdminConflictSummaryDto? ConflictSummary { get; set; }
    public string? ErrorMessage { get; set; }

    public const string TypeReady = "ready";
    public const string TypeLog = "log";
    public const string TypeProgress = "progress";
    public const string TypeCompleted = "completed";
    public const string TypeStats = "stats";
    public const string TypeNeedsConflicts = "needs_conflicts";
    public const string TypeRejected = "rejected";
}

[JsonSourceGenerationOptions(WriteIndented = false, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AdminWorkerCommand))]
[JsonSerializable(typeof(AdminWorkerEvent))]
[JsonSerializable(typeof(AdminConflictChoiceDto))]
[JsonSerializable(typeof(AdminConflictSummaryDto))]
[JsonSerializable(typeof(AdminPairDto))]
public sealed partial class AdminWorkerJsonContext : JsonSerializerContext;

public static class AdminWorkerSerializer
{
    public static string SerializeCommand(AdminWorkerCommand cmd)
        => JsonSerializer.Serialize(cmd, AdminWorkerJsonContext.Default.AdminWorkerCommand);

    public static AdminWorkerCommand? DeserializeCommand(string line)
        => JsonSerializer.Deserialize(line, AdminWorkerJsonContext.Default.AdminWorkerCommand);

    public static string SerializeEvent(AdminWorkerEvent ev)
        => JsonSerializer.Serialize(ev, AdminWorkerJsonContext.Default.AdminWorkerEvent);

    public static AdminWorkerEvent? DeserializeEvent(string line)
        => JsonSerializer.Deserialize(line, AdminWorkerJsonContext.Default.AdminWorkerEvent);
}
