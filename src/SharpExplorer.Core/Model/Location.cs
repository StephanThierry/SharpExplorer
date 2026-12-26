using System.Globalization;

namespace SharpExplorer.Core.Model;

public enum LocationKind : byte
{
    Path = 0,
    Home = 1,
    ThisPc = 2,
    RecycleBin = 3,
    Archive = 4,
    Remote = 5,
}

public readonly record struct Location(LocationKind Kind, string Value, string? InnerPath = null)
{
    public static Location ForPath(string path) => new(LocationKind.Path, path);
    public static Location Home => new(LocationKind.Home, "home");
    public static Location ThisPc => new(LocationKind.ThisPc, "this-pc");
    public static Location RecycleBin => new(LocationKind.RecycleBin, "recycle-bin");
    public static Location ForArchive(string archivePath, string innerPath = "") => new(LocationKind.Archive, archivePath, innerPath);

    public bool IsUnc => Kind == LocationKind.Path && (Value.StartsWith(@"\\", StringComparison.Ordinal) || Value.StartsWith("//", StringComparison.Ordinal));
}

public enum DriveKind : byte
{
    Unknown = 0,
    Fixed = 1,
    Removable = 2,
    External = 3,
    Network = 4,
    Optical = 5,
    RamDisk = 6,
}

public sealed record DriveModel(
    char Letter,
    string RootPath,
    string Label,
    string FileSystem,
    ulong TotalBytes,
    ulong FreeBytes,
    DriveKind Kind,
    bool IsExternal = false,
    bool NoMedia = false,
    bool IsGoogleDriveMount = false,
    bool? IsHdd = null,
    bool IsOffline = false);

/// <summary>
/// Formats drive space for sidebar folder tree rows, matching the rules from PLAN.md:
/// respects showSpace & freeOfTotal settings, skips total == 0 (e.g., empty optical drives) and Google Drive mounts.
/// </summary>
public static class DriveSpaceFormatter
{
    public static string? FormatTreeDriveSpace(
        IReadOnlyList<DriveModel> drives,
        string rootPath,
        bool showSpace,
        bool freeOfTotal)
    {
        if (!showSpace || string.IsNullOrEmpty(rootPath))
            return null;

        DriveModel? drive = null;
        for (int i = 0; i < drives.Count; i++)
        {
            if (string.Equals(drives[i].RootPath, rootPath, StringComparison.OrdinalIgnoreCase))
            {
                drive = drives[i];
                break;
            }
        }

        if (drive is null || drive.IsOffline || drive.TotalBytes == 0 || drive.IsGoogleDriveMount || IsLikelyGoogleDriveMount(drive))
            return null;

        return FormatSpaceText(drive.TotalBytes, drive.FreeBytes, freeOfTotal);
    }

    public static bool IsLikelyGoogleDriveMount(DriveModel drive)
    {
        if (drive.IsGoogleDriveMount) return true;
        return drive.FileSystem.Equals("FAT32", StringComparison.OrdinalIgnoreCase)
            && drive.Label.Contains("Google Drive", StringComparison.OrdinalIgnoreCase);
    }

    public static string FormatSpaceText(ulong totalBytes, ulong freeBytes, bool freeOfTotal)
    {
        if (freeOfTotal)
            return $"{FormatCompactBytes(freeBytes)} free / {FormatCompactBytes(totalBytes)}";

        ulong used = totalBytes >= freeBytes ? totalBytes - freeBytes : 0;
        return $"{FormatCompactBytes(used)} / {FormatCompactBytes(totalBytes)}";
    }

    public static string FormatCompactBytes(ulong bytes)
    {
        const double KB = 1024.0;
        const double MB = KB * 1024.0;
        const double GB = MB * 1024.0;
        const double TB = GB * 1024.0;

        if (bytes >= TB) return string.Create(CultureInfo.InvariantCulture, $"{bytes / TB:0.#} TB");
        if (bytes >= GB) return string.Create(CultureInfo.InvariantCulture, $"{bytes / GB:0.#} GB");
        if (bytes >= MB) return string.Create(CultureInfo.InvariantCulture, $"{bytes / MB:0.#} MB");
        if (bytes >= KB) return string.Create(CultureInfo.InvariantCulture, $"{bytes / KB:0.#} KB");
        return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
    }
}
