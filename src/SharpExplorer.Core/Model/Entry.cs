namespace SharpExplorer.Core.Model;

[Flags]
public enum EntryFlags : ushort
{
    None = 0,
    Directory = 1 << 0,
    Hidden = 1 << 1,
    System = 1 << 2,
    ReadOnly = 1 << 3,
    Symlink = 1 << 4,
    Junction = 1 << 5,
    DotFile = 1 << 6,
    HasSubfolder = 1 << 7,
    CloudOnly = 1 << 8,
    CloudPinned = 1 << 9,
    Archive = 1 << 10,
}

public enum SyncState : byte
{
    None = 0,
    Synced = 1,
    CloudOnly = 2,
    Syncing = 3,
    Error = 4,
}

public enum PendingItemMarker : byte
{
    None = 0,
    Arriving = 1,
    QueuedArrival = 2,
    QueuedDelete = 3,
    Merging = 4,
    Renaming = 5,
    QueuedCopy = 6,
    QueuedMove = 7,
}

/// <summary>
/// Zero-reference-field value type stored in a flat array for cache-friendly, zero-GC sorting/rendering.
/// </summary>
public readonly struct Entry
{
    public readonly int NameOffset;
    public readonly int NameLength;
    public readonly int StemLength;
    public readonly ushort ExtensionId;
    public readonly EntryFlags Flags;
    public readonly SyncState Sync;
    public readonly PendingItemMarker PendingMarker;
    public readonly uint TagMask;
    public readonly long Size;
    public readonly long ModifiedUtcTicks;
    public readonly long CreatedUtcTicks;

    public Entry(
        int nameOffset,
        int nameLength,
        int stemLength,
        ushort extensionId,
        EntryFlags flags,
        long size,
        long modifiedUtcTicks,
        long createdUtcTicks,
        SyncState sync = SyncState.None,
        uint tagMask = 0,
        PendingItemMarker pendingMarker = PendingItemMarker.None)
    {
        NameOffset = nameOffset;
        NameLength = nameLength;
        StemLength = stemLength;
        ExtensionId = extensionId;
        Flags = flags;
        Size = size;
        ModifiedUtcTicks = modifiedUtcTicks;
        CreatedUtcTicks = createdUtcTicks;
        Sync = sync;
        TagMask = tagMask;
        PendingMarker = pendingMarker;
    }

    public bool IsDirectory => (Flags & EntryFlags.Directory) != 0;
    public bool IsHidden => (Flags & EntryFlags.Hidden) != 0;
    public bool IsSystem => (Flags & EntryFlags.System) != 0;
    public bool IsDotFile => (Flags & EntryFlags.DotFile) != 0;
    public bool IsReparseLink => (Flags & (EntryFlags.Symlink | EntryFlags.Junction)) != 0;
    public bool IsCloudPlaceholder => (Flags & EntryFlags.CloudOnly) != 0;

    public Entry WithPendingMarker(PendingItemMarker marker) => new(
        NameOffset, NameLength, StemLength, ExtensionId, Flags,
        Size, ModifiedUtcTicks, CreatedUtcTicks, Sync, TagMask, marker);
}
