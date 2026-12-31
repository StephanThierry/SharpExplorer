using System.Text.Json;
using System.Text.Json.Serialization;
using SharpExplorer.Core.Model;

namespace SharpExplorer.Core.Settings;

public enum CopyVerifyMode : byte
{
    Off = 0,
    Quick = 1,
    Full = 2,
}

public enum PlainDragMode : byte
{
    OsDefault = 0,
    AlwaysMove = 1,
    AlwaysCopy = 2,
}

public enum ThemePreference : byte
{
    System = 0,
    Light = 1,
    Dark = 2,
}

public enum ViewMode : byte
{
    Details = 0,
    Columns = 1,
    GridTiles = 2,
    GridCards = 3,
    GridList = 4,
    GridPhotos = 5,
}

public enum NavAnimMode : byte
{
    Auto = 0,
    SubtleSlide = 1,
    Off = 2,
}

public enum StartupFolderMode : byte
{
    FirstPinned = 0,
    FirstFolder = 1,
    RestoreTabs = 2,
}

public sealed class AppSettings
{
    public bool QueueFileOps { get; set; } = true;
    public bool SaveQueueOnExit { get; set; } = false;
    public bool RunInBackground { get; set; } = false;
    public bool FastFileOps { get; set; } = true;
    public bool FastRecycle { get; set; } = true;
    public CopyVerifyMode CopyVerify { get; set; } = CopyVerifyMode.Off;
    public PlainDragMode PlainDrag { get; set; } = PlainDragMode.OsDefault;
    public bool ShowHidden { get; set; } = true;
    public bool ShowSystemFiles { get; set; } = false;
    public bool ShowDotFiles { get; set; } = true;
    public bool ShowExtensions { get; set; } = true;
    public bool ShowTypeColumn { get; set; } = true;
    public bool ShowSizeColumn { get; set; } = true;
    public bool ShowModifiedColumn { get; set; } = true;
    public bool ShowExtensionColumn { get; set; } = false;
    public bool ShowCreatedColumn { get; set; } = false;
    public bool ShowDurationColumn { get; set; } = false;
    public bool ShowResolutionColumn { get; set; } = false;
    public bool ShowCodecColumn { get; set; } = false;
    public bool ShowBitrateColumn { get; set; } = false;
    public bool ShowExifDateTakenColumn { get; set; } = false;
    public bool ShowExifCameraColumn { get; set; } = false;
    public bool SidebarDriveSpace { get; set; } = true;
    public bool SidebarDriveFree { get; set; } = false;
    public bool SidebarFolderTree { get; set; } = true;
    public bool SidebarIconRail { get; set; } = false;
    public bool ShowQuickAccess { get; set; } = true;
    public bool ShowQuickAccessHome { get; set; } = true;
    public bool ShowQuickAccessDesktop { get; set; } = true;
    public bool ShowQuickAccessDocuments { get; set; } = true;
    public bool ShowQuickAccessDownloads { get; set; } = true;
    public bool ShowQuickAccessRecycleBin { get; set; } = true;
    public bool ShowSidebarCloud { get; set; } = true;
    public bool ShowSidebarWsl { get; set; } = true;
    public bool ShowSidebarLibraries { get; set; } = true;
    public bool ShowSidebarDevices { get; set; } = true;
    public bool ShowSidebarGroups { get; set; } = true;
    public List<SidebarGroup> SidebarGroups { get; set; } = [];
    public List<string> CollapsedSidebarSections { get; set; } = [];
    public List<string> DisabledPreviewPlugins { get; set; } = [];
    [JsonIgnore]
    public bool ShowFolderSizeColumns { get; set; } = false;
    public bool ShowPreviewPane { get; set; } = false;
    public bool AddressCommands { get; set; } = true;
    public bool SpringLoadedFolders { get; set; } = true;
    public NavAnimMode NavAnimation { get; set; } = NavAnimMode.Auto;
    public bool OpenFoldersInNewTab { get; set; } = false;
    public bool TcKeys { get; set; } = false;
    public bool TcConfirmOps { get; set; } = true;
    public bool FixNameCharacters { get; set; } = false;
    public bool WarnExtensionChange { get; set; } = true;
    public bool AlwaysMergeRenamedFolders { get; set; } = false;
    public bool WslStripZoneIdentifier { get; set; } = true;
    public int DetailsRowHeight { get; set; } = 28;
    public double LargeThumbnailScale { get; set; } = 1.0;
    public bool LargeVideoFourFrameGallery { get; set; } = false;
    public int ThumbnailCacheSizeMb { get; set; } = 1024;
    public string CustomIconsDirectory { get; set; } = "";
    public bool DismissedFfmpegPrompt { get; set; } = false;
    public double SidebarWidth { get; set; } = 264.0;
    public double WindowWidth { get; set; } = 1240.0;
    public double WindowHeight { get; set; } = 760.0;
    public bool WindowMaximized { get; set; } = false;
    public ThemePreference Theme { get; set; } = ThemePreference.System;
    public StartupFolderMode DefaultFolder { get; set; } = StartupFolderMode.RestoreTabs;
    public List<string> SavedTabs { get; set; } = [];
    public List<string> SavedTabFilters { get; set; } = [];
    public List<int> SavedTabViewModes { get; set; } = [];
    public List<int> SavedTabThumbSizes { get; set; } = [];
    public List<bool> SavedTabDualPanes { get; set; } = [];
    public List<string> SavedTabSecondaryPaths { get; set; } = [];
    public int SavedActiveTabIndex { get; set; } = 0;
    public List<string> AddressHistory { get; set; } = [];
    public ViewMode DefaultView { get; set; } = ViewMode.Details;
    public Dictionary<string, string> Aliases { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> CopyDiskKinds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> PinnedFolders { get; set; } = [];

    public AppSettings Clone() => new()
    {
        QueueFileOps = QueueFileOps,
        SaveQueueOnExit = SaveQueueOnExit,
        RunInBackground = RunInBackground,
        FastFileOps = FastFileOps,
        FastRecycle = FastRecycle,
        CopyVerify = CopyVerify,
        PlainDrag = PlainDrag,
        ShowHidden = ShowHidden,
        ShowSystemFiles = ShowSystemFiles,
        ShowDotFiles = ShowDotFiles,
        ShowExtensions = ShowExtensions,
        ShowTypeColumn = ShowTypeColumn,
        ShowSizeColumn = ShowSizeColumn,
        ShowModifiedColumn = ShowModifiedColumn,
        ShowExtensionColumn = ShowExtensionColumn,
        ShowCreatedColumn = ShowCreatedColumn,
        ShowDurationColumn = ShowDurationColumn,
        ShowResolutionColumn = ShowResolutionColumn,
        ShowCodecColumn = ShowCodecColumn,
        ShowBitrateColumn = ShowBitrateColumn,
        ShowExifDateTakenColumn = ShowExifDateTakenColumn,
        ShowExifCameraColumn = ShowExifCameraColumn,
        SidebarDriveSpace = SidebarDriveSpace,
        SidebarDriveFree = SidebarDriveFree,
        SidebarFolderTree = SidebarFolderTree,
        SidebarIconRail = SidebarIconRail,
        ShowQuickAccess = ShowQuickAccess,
        ShowQuickAccessHome = ShowQuickAccessHome,
        ShowQuickAccessDesktop = ShowQuickAccessDesktop,
        ShowQuickAccessDocuments = ShowQuickAccessDocuments,
        ShowQuickAccessDownloads = ShowQuickAccessDownloads,
        ShowQuickAccessRecycleBin = ShowQuickAccessRecycleBin,
        ShowSidebarCloud = ShowSidebarCloud,
        ShowSidebarWsl = ShowSidebarWsl,
        ShowSidebarLibraries = ShowSidebarLibraries,
        ShowSidebarDevices = ShowSidebarDevices,
        ShowSidebarGroups = ShowSidebarGroups,
        SidebarGroups = SidebarGroups.Select(g => g.Clone()).ToList(),
        CollapsedSidebarSections = [.. CollapsedSidebarSections],
        ShowFolderSizeColumns = ShowFolderSizeColumns,
        ShowPreviewPane = ShowPreviewPane,
        AddressCommands = AddressCommands,
        SpringLoadedFolders = SpringLoadedFolders,
        NavAnimation = NavAnimation,
        OpenFoldersInNewTab = OpenFoldersInNewTab,
        TcKeys = TcKeys,
        TcConfirmOps = TcConfirmOps,
        FixNameCharacters = FixNameCharacters,
        WarnExtensionChange = WarnExtensionChange,
        AlwaysMergeRenamedFolders = AlwaysMergeRenamedFolders,
        WslStripZoneIdentifier = WslStripZoneIdentifier,
        DetailsRowHeight = DetailsRowHeight,
        LargeThumbnailScale = LargeThumbnailScale,
        LargeVideoFourFrameGallery = LargeVideoFourFrameGallery,
        ThumbnailCacheSizeMb = ThumbnailCacheSizeMb,
        CustomIconsDirectory = CustomIconsDirectory,
        DismissedFfmpegPrompt = DismissedFfmpegPrompt,
        SidebarWidth = SidebarWidth,
        WindowWidth = WindowWidth,
        WindowHeight = WindowHeight,
        WindowMaximized = WindowMaximized,
        Theme = Theme,
        DefaultFolder = DefaultFolder,
        SavedTabs = [.. SavedTabs],
        SavedTabFilters = [.. SavedTabFilters],
        SavedTabViewModes = [.. SavedTabViewModes],
        SavedTabThumbSizes = [.. SavedTabThumbSizes],
        SavedTabDualPanes = [.. SavedTabDualPanes],
        SavedTabSecondaryPaths = [.. SavedTabSecondaryPaths],
        SavedActiveTabIndex = SavedActiveTabIndex,
        AddressHistory = [.. AddressHistory],
        DefaultView = DefaultView,
        Aliases = new Dictionary<string, string>(Aliases, StringComparer.OrdinalIgnoreCase),
        CopyDiskKinds = new Dictionary<string, string>(CopyDiskKinds, StringComparer.OrdinalIgnoreCase),
        PinnedFolders = [.. PinnedFolders],
    };
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AppSettings))]
public sealed partial class AppSettingsJsonContext : JsonSerializerContext;

/// <summary>
/// Atomic settings persistence with English-only `.corrupt-<ms>` backup on malformed files
/// and transient-lock retry.
/// </summary>
public static class SettingsStore
{
    public static AppSettings Load(string path)
    {
        if (!File.Exists(path))
            return new AppSettings();

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings) ?? new AppSettings();
        }
        catch (JsonException)
        {
            TryBackupCorrupt(path);
            return new AppSettings();
        }
    }

    public static void Save(string path, AppSettings settings)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        string json = JsonSerializer.Serialize(settings, AppSettingsJsonContext.Default.AppSettings);
        string tmp = $"{path}.{Environment.ProcessId}.tmp";

        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                File.WriteAllText(tmp, json);
                File.Move(tmp, path, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < 3)
            {
                Thread.Sleep(25 * (attempt + 1));
            }
        }
    }

    private static void TryBackupCorrupt(string path)
    {
        try
        {
            long ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string backup = $"{path}.corrupt-{ms}";
            File.Copy(path, backup, overwrite: true);
        }
        catch
        {
            // Best-effort backup; never crash startup
        }
    }
}
