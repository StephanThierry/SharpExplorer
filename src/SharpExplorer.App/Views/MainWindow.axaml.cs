using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SharpExplorer.App.Controls;
using SharpExplorer.App.Dialogs;
using SharpExplorer.App.Services;
using SharpExplorer.Archives;
using SharpExplorer.Core.Listing;
using SharpExplorer.Core.Model;
using SharpExplorer.Core.Navigation;
using SharpExplorer.Core.Operations;
using SharpExplorer.Core.Rename;
using SharpExplorer.Core.Settings;
using SharpExplorer.Core.Utilities;
using SharpExplorer.Platform.Abstractions;
using SharpExplorer.Platform.Windows;
using SortKey = SharpExplorer.Core.Listing.SortKey;

namespace SharpExplorer.App.Views;

public sealed partial class MainWindow : Window
{
    private readonly IPlatformServices _platform;
    private readonly AppSettings _settings;
    private readonly bool _demoMode;

    private readonly List<TabState> _tabs = [];
    private int _activeTabIndex;
    private readonly List<FolderVisit> _history = [];
    private IReadOnlyList<DriveModel> _drives = [];
    private readonly OperationQueue _queue = new();
    private readonly UndoStack _undo = new();
    private readonly TagAndPinStore _pins = new();
    private readonly HashSet<string> _expandedTreePaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<(string Name, string FullPath)>> _treeChildrenCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _treeLoadingPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly FastCopyEngine _copyEngine = new();
    private readonly AdminWorkerClient _adminWorker = new();
    private readonly StaDispatcher? _staDispatcher = OperatingSystem.IsWindows() ? new StaDispatcher() : null;
    private readonly TabState _fallbackSecondaryTab = new() { Title = "Secondary" };
    private TabState _secondaryTab
    {
        get
        {
            if (_tabs.Count == 0) return _fallbackSecondaryTab;
            var tab = ActiveTab;
            if (tab.SecondaryTab is null)
            {
                tab.SecondaryTab = new TabState
                {
                    Title = "Secondary",
                    Filter =
                    {
                        ShowHidden = _settings.ShowHidden,
                        ShowSystem = _settings.ShowSystemFiles,
                        ShowDotFiles = _settings.ShowDotFiles
                    }
                };
            }
            return tab.SecondaryTab;
        }
    }
    private bool _dualPaneOpen
    {
        get => _tabs.Count > 0 && ActiveTab.DualPaneOpen;
        set { if (_tabs.Count > 0) ActiveTab.DualPaneOpen = value; }
    }
    private bool _secondaryActive
    {
        get => _tabs.Count > 0 && ActiveTab.SecondaryActive;
        set { if (_tabs.Count > 0) ActiveTab.SecondaryActive = value; }
    }
    private bool _previewPaneOpen;
    private CancellationTokenSource? _previewPaneCts;
    private Bitmap? _previewPaneBitmap;
    private CancellationTokenSource? _quickPreviewCts;
    private Bitmap? _quickPreviewBitmap;
    private CancellationTokenSource? _durationCts;
    private CancellationTokenSource? _dualCompareCts;
    private readonly Dictionary<string, (long Size, long ModTicks, double? Duration)> _durationCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly VideoPreviewService _videoPreview = new();
    private PreviewPluginHost? _previewPlugins;
    private readonly List<Bitmap> _previewPaneVideoBitmaps = [];
    private readonly List<Image> _previewPaneVideoImages = [];
    private readonly List<Bitmap> _previewMarkdownBitmaps = [];
    private readonly List<Bitmap> _previewPdfPageBitmaps = [];
    private EventHandler<ScrollChangedEventArgs>? _pdfScrollHandler;
    private Action<int>? _pdfGotoHandler;
    private bool _markdownRawMode;
    private (List<string> Paths, bool IsCut)? _clipboard;

    private CancellationTokenSource? _listCts;
    private CancellationTokenSource? _bgTabRestoreCts;
    private bool _bgTabRestorePending;
    private CancellationTokenSource? _searchCts;
    private bool _recursiveSearchActive;
    private bool _suppressFilterSync;
    private CancellationTokenSource? _suggestCts;
    private IncrementalWatcher? _watcher;
    private bool _silentRefreshInFlight;
    private long _lastSilentRefreshTick;
    private long _lastGitRefreshTick;
    private string? _suppressedAddressText;
    private bool _isDark = true;
    private bool _updatingScrollBar;
    private bool _updatingSecondaryScrollBar;
    private int _suggestSelIndex = -1;
    private List<string> _currentSuggestions = [];
    private string _suggestOriginalText = "";
    private ContextMenu? _activeContextMenu;
    private long _suppressRightClickUntilMs;
    private DispatcherTimer? _rightDropMenuTimer;
    private CancellationTokenSource? _sizeScanCts;
    private FolderSizeNode? _sizeScanRoot;
    private readonly Dictionary<string, FolderSizeNode> _sizeNodeCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (FolderSizeNode Root, CancellationTokenSource Cts, Stopwatch Sw)> _activeSizeScans = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(Border B1, Border B2, Border B3)> _tabScanBars = [];
    private DispatcherTimer? _tabScanAnimTimer;
    private double _tabScanAnimPhase;
    private DispatcherTimer? _sizeScanTimer;
    private DispatcherTimer? _watcherSizeRescanTimer;
    private string _watcherSizeRescanPath = "";
    private readonly Stopwatch _sizeScanSw = new();
    private string _sizeScanPath = "";
    private CancellationTokenSource? _secondarySizeScanCts;
    private FolderSizeNode? _secondarySizeScanRoot;
    private DispatcherTimer? _secondarySizeScanTimer;
    private readonly Stopwatch _secondarySizeScanSw = new();
    private string _secondarySizeScanPath = "";
    private readonly ThumbnailService? _thumbnails;
    private DispatcherTimer? _hoverTimer;
    private DispatcherTimer? _statusCenterTimer;
    private readonly Dictionary<ulong, (TextBlock PhaseText, TextBlock FileText, ProgressBar Progress, ProgressBar FileProgress)> _statusCardRefs = [];
    private string _lastStatusSignature = "";
    private bool _statusFailedCollapsed = false;
    private bool _statusFinishedCollapsed = true;
    private bool _isInitializingQueueUi;
    private DispatcherTimer? _statusSpinnerTimer;
    private double _statusSpinnerAngle;
    private Point _queueDragStart;
    private ulong _queueDragCandidateId;
    private bool _queueDragInFlight;
    private Point _tabDragStart;
    private int _tabDragCandidateIndex = -1;
    private int _tabDragInsertIndex = -1;
    private bool _tabDragInFlight;
    private bool _suppressTabClick;
    private CancellationTokenSource? _hoverPeekCts;
    private FileCanvas? _hoverCanvas;
    private TabState? _hoverTab;
    private int _hoverItemIndex = -1;
    private Point _hoverPoint;
    private bool _shortcutIconCropToSquare = true;
    private FileCanvas? _inlineEditCanvas;
    private TabState? _inlineEditTab;
    private bool _inlineEditIsSecondary;
    private string? _inlineEditOldName;
    private bool _inlineEditActive;
    private bool _inlineEditIsNewItem;
    private TranslateTransform? _primaryNavTransform;
    private TranslateTransform? _secondaryNavTransform;
    private DispatcherTimer? _primaryNavTimer;
    private DispatcherTimer? _secondaryNavTimer;
    private TabState? _lastBoundTab;
    private uint _lastDriveMask;
    private bool _driveRefreshInFlight;
    private bool _driveRefreshPending;
    private DispatcherTimer? _driveDebounceTimer;
    private DispatcherTimer? _driveMonitorTimer;
    private int _networkPollCounter;
    private bool _wndProcHooked;
    private bool _networkChangeHooked;
    private nint _deviceNotifyHandle;
    private uint _lastReadyRemovableMask;
    private bool _removablePollInFlight;
    private readonly HashSet<char> _pendingMountRetryLetters = [];
    private readonly HashSet<string> _pendingRenamePaths = new(StringComparer.OrdinalIgnoreCase);
    private double _lastNormalWindowWidth = 1240.0;
    private double _lastNormalWindowHeight = 760.0;
    private readonly object _renameQueueLock = new();
    private Task _renameQueueTail = Task.CompletedTask;

    /// <summary>
    /// Runs rename filesystem operations on a dedicated, strictly FIFO serial background queue
    /// separate from the main Task list so renames stay atomic and never block the UI thread.
    /// </summary>
    private Task<T> EnqueueAtomicRenameAsync<T>(Func<T> action)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_renameQueueLock)
        {
            var previous = _renameQueueTail;
            _renameQueueTail = previous.ContinueWith(
                _ =>
                {
                    try
                    {
                        tcs.SetResult(action());
                    }
                    catch (Exception ex)
                    {
                        tcs.SetException(ex);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default);
        }
        return tcs.Task;
    }

    private Task EnqueueAtomicRenameAsync(Action action) => EnqueueAtomicRenameAsync<object?>(() =>
    {
        action();
        return null;
    });
    private TrayIcon? _trayIcon;
    private bool _allowClose;
    private readonly SidebarGroupStore _sidebarGroups = new();
    private DiscoveredPlaces _discoveredPlaces = new([], [], [], []);
    private readonly List<StoppedDriveInfo> _stoppedDrives = [];

    private sealed record StoppedDriveInfo(char Letter, string Label, uint ParentDevInst);

    private sealed class TabState
    {
        public string Title { get; set; } = "New Tab";
        public string Path { get; set; } = "";
        public List<string> BackStack { get; } = [];
        public List<string> ForwardStack { get; } = [];
        public Dictionary<string, (double ScrollOffset, string? SelectedName, int SelectedIndex)> ScrollMemory { get; } = new(StringComparer.OrdinalIgnoreCase);
        public FolderCatalog Catalog { get; } = new(512);
        public SortSpec SortSpec { get; } = new();
        public FilterOptions Filter { get; } = new();
        public GroupByMode GroupBy { get; set; } = GroupByMode.None;
        public ViewMode ViewMode { get; set; } = ViewMode.Details;
        public ThumbnailSize GridThumbnailSize { get; set; } = ThumbnailSize.Medium;
        public bool IsLoading { get; set; }
        public bool HasLoaded { get; set; }
        public string? ErrorMessage { get; set; }
        public string? ArchivePath { get; set; }
        public string ArchiveInnerDir { get; set; } = "";
        public bool DualPaneOpen { get; set; }
        public bool DualCompareActive { get; set; }
        public bool SecondaryActive { get; set; }
        public bool RecursiveSearchActive { get; set; }
        public TabState? SecondaryTab { get; set; }
    }

    public MainWindow() : this(App.Platform, App.Settings, demoMode: false) { }

    public MainWindow(IPlatformServices platform, AppSettings settings, bool demoMode = false)
    {
        InitializeComponent();
        _platform = platform;
        _settings = settings;
        _demoMode = demoMode;
        _queue.QueueFileOps = settings.QueueFileOps;
        _isDark = ResolveIsDark();
        Canvas.IsDarkTheme = _isDark;
        SecondaryCanvas.IsDarkTheme = _isDark;
        Canvas.RowHeight = settings.DetailsRowHeight;
        Canvas.PlainDragMode = settings.PlainDrag;
        SecondaryCanvas.PlainDragMode = settings.PlainDrag;
        Canvas.SpringLoadedFoldersEnabled = settings.SpringLoadedFolders;
        SecondaryCanvas.SpringLoadedFoldersEnabled = settings.SpringLoadedFolders;
        Canvas.ShowFolderSizeColumns = settings.ShowFolderSizeColumns;
        SecondaryCanvas.ShowFolderSizeColumns = settings.ShowFolderSizeColumns;
        Canvas.ShowTypeColumn = settings.ShowTypeColumn;
        SecondaryCanvas.ShowTypeColumn = settings.ShowTypeColumn;
        Canvas.ShowSizeColumn = settings.ShowSizeColumn;
        SecondaryCanvas.ShowSizeColumn = settings.ShowSizeColumn;
        Canvas.ShowModifiedColumn = settings.ShowModifiedColumn;
        SecondaryCanvas.ShowModifiedColumn = settings.ShowModifiedColumn;
        Canvas.ShowExtensionColumn = settings.ShowExtensionColumn;
        SecondaryCanvas.ShowExtensionColumn = settings.ShowExtensionColumn;
        Canvas.ShowCreatedColumn = settings.ShowCreatedColumn;
        SecondaryCanvas.ShowCreatedColumn = settings.ShowCreatedColumn;
        Canvas.ShowDurationColumn = settings.ShowDurationColumn;
        SecondaryCanvas.ShowDurationColumn = settings.ShowDurationColumn;
        Canvas.ShowResolutionColumn = settings.ShowResolutionColumn;
        SecondaryCanvas.ShowResolutionColumn = settings.ShowResolutionColumn;
        Canvas.ShowCodecColumn = settings.ShowCodecColumn;
        SecondaryCanvas.ShowCodecColumn = settings.ShowCodecColumn;
        Canvas.ShowBitrateColumn = settings.ShowBitrateColumn;
        SecondaryCanvas.ShowBitrateColumn = settings.ShowBitrateColumn;
        Canvas.ShowExifDateTakenColumn = settings.ShowExifDateTakenColumn;
        SecondaryCanvas.ShowExifDateTakenColumn = settings.ShowExifDateTakenColumn;
        Canvas.ShowExifCameraColumn = settings.ShowExifCameraColumn;
        SecondaryCanvas.ShowExifCameraColumn = settings.ShowExifCameraColumn;
        _secondaryTab.Filter.ShowHidden = settings.ShowHidden;
        _secondaryTab.Filter.ShowSystem = settings.ShowSystemFiles;
        _secondaryTab.Filter.ShowDotFiles = settings.ShowDotFiles;
        Canvas.LargeThumbnailScale = settings.LargeThumbnailScale;
        SecondaryCanvas.LargeThumbnailScale = settings.LargeThumbnailScale;
        LargeThumbSlider.Value = Canvas.LargeThumbnailScale;
        LargeThumbScaleLabel.Text = $"{Canvas.LargeThumbnailScale.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}x";
        Canvas.VideoFourFrameGallery = settings.LargeVideoFourFrameGallery;
        SecondaryCanvas.VideoFourFrameGallery = settings.LargeVideoFourFrameGallery;
        VideoFourFrameCheckBox.IsChecked = settings.LargeVideoFourFrameGallery;
        if (WorkspaceGrid.ColumnDefinitions.Count > 0)
            WorkspaceGrid.ColumnDefinitions[0].Width = new GridLength(Math.Clamp(settings.SidebarWidth, 190, 460), GridUnitType.Pixel);
        if (!demoMode)
        {
            if (double.IsFinite(settings.WindowWidth) && settings.WindowWidth >= MinWidth)
            {
                Width = Math.Round(settings.WindowWidth, 1);
                _lastNormalWindowWidth = Width;
            }
            if (double.IsFinite(settings.WindowHeight) && settings.WindowHeight >= MinHeight)
            {
                Height = Math.Round(settings.WindowHeight, 1);
                _lastNormalWindowHeight = Height;
            }
            if (settings.WindowMaximized)
                WindowState = WindowState.Maximized;
        }
        Resized += (_, _) =>
        {
            if (!_demoMode && WindowState == WindowState.Normal
                && double.IsFinite(Width) && Width >= MinWidth
                && double.IsFinite(Height) && Height >= MinHeight)
            {
                _lastNormalWindowWidth = Width;
                _lastNormalWindowHeight = Height;
            }
        };
        if (!demoMode)
        {
            long initialThumbCacheBytes = Math.Clamp(settings.ThumbnailCacheSizeMb, 64, 65536) * 1024L * 1024L;
            _thumbnails = new ThumbnailService(_videoPreview, _staDispatcher, initialThumbCacheBytes);
            _previewPlugins ??= new PreviewPluginHost(_videoPreview);
            _thumbnails.SetPreviewPluginHost(_previewPlugins, () => _settings.DisabledPreviewPlugins);
            Canvas.Thumbnails = _thumbnails;
            SecondaryCanvas.Thumbnails = _thumbnails;
        }

        _sidebarGroups.LoadFrom(settings.SidebarGroups);
        WireEvents();
        UpdateViewButtonsState();
        UpdateToolbarIcons();
        SeedHistory();
        foreach (var p in settings.PinnedFolders)
            _pins.AddPin(p);
        ApplySidebarRailLayout();
        BuildQuickAccess();
        RenderPins();
        RenderExtraPlaces();
        if (!demoMode)
            _ = RefreshSidebarPlacesAsync();

        ActualThemeVariantChanged += (_, _) =>
        {
            if (!_demoMode) SyncThemeVisuals();
        };
        Opened += (_, _) =>
        {
            if (!_demoMode)
            {
                SyncThemeVisuals();
                if (OperatingSystem.IsWindows() && _deviceNotifyHandle == nint.Zero
                    && TryGetPlatformHandle() is { Handle: not 0 } ph)
                {
                    _deviceNotifyHandle = Win32DriveProvider.RegisterVolumeNotifications(ph.Handle);
                }
            }
        };

        bool restoredTabs = false;
        if (demoMode)
        {
            string fallback = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(fallback) || !Directory.Exists(fallback))
                fallback = Environment.CurrentDirectory;
            AddTab(fallback, navigate: false);
        }
        else if (settings.DefaultFolder == StartupFolderMode.RestoreTabs && settings.SavedTabs.Count > 0)
        {
            var validPaths = settings.SavedTabs.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            if (validPaths.Count == 0)
            {
                AddTab(ResolveDefaultStartupFolder(settings), navigate: true);
            }
            else
            {
                restoredTabs = true;
                for (int ti = 0; ti < validPaths.Count; ti++)
                {
                    AddTab(validPaths[ti], navigate: false);
                    if (ti < settings.SavedTabFilters.Count && !string.IsNullOrEmpty(settings.SavedTabFilters[ti]))
                        _tabs[^1].Filter.Query = settings.SavedTabFilters[ti];
                    if (ti < settings.SavedTabViewModes.Count && Enum.IsDefined(typeof(ViewMode), (byte)settings.SavedTabViewModes[ti]))
                        _tabs[^1].ViewMode = (ViewMode)settings.SavedTabViewModes[ti];
                    if (ti < settings.SavedTabThumbSizes.Count && Enum.IsDefined(typeof(ThumbnailSize), (byte)settings.SavedTabThumbSizes[ti]))
                        _tabs[^1].GridThumbnailSize = (ThumbnailSize)settings.SavedTabThumbSizes[ti];
                    bool dualOpen = ti < settings.SavedTabDualPanes.Count && settings.SavedTabDualPanes[ti];
                    string secPath = ti < settings.SavedTabSecondaryPaths.Count ? settings.SavedTabSecondaryPaths[ti] : "";
                    _tabs[^1].DualPaneOpen = dualOpen;
                    if (!string.IsNullOrWhiteSpace(secPath))
                    {
                        _tabs[^1].SecondaryTab = new TabState
                        {
                            Title = Path.GetFileName(secPath.TrimEnd('\\', '/')) is { Length: > 0 } sn ? sn : secPath,
                            Path = secPath,
                            ViewMode = _tabs[^1].ViewMode,
                            GridThumbnailSize = _tabs[^1].GridThumbnailSize,
                        };
                    }
                }
                _activeTabIndex = Math.Clamp(settings.SavedActiveTabIndex, 0, _tabs.Count - 1);
                var active = _tabs[_activeTabIndex];
                Canvas.ViewMode = active.ViewMode;
                SecondaryCanvas.ViewMode = active.ViewMode;
                Canvas.GridThumbnailSize = active.GridThumbnailSize;
                SecondaryCanvas.GridThumbnailSize = active.GridThumbnailSize;
                if (!string.IsNullOrEmpty(active.Filter.Query))
                    SetFilterTextProgrammatically(active.Filter.Query);
                ApplyDualPaneLayout();
                UpdateViewButtonsState();
                RenderTabs();
                _lastBoundTab = active;
                _bgTabRestorePending = _tabs.Count > 1;
                _ = NavigateToAsync(active.Path, pushHistory: false);
                if (active.DualPaneOpen && active.SecondaryTab is { Path.Length: > 0 } activeSec)
                    _ = LoadSecondaryAsync(activeSec.Path);
            }
        }
        else
        {
            AddTab(ResolveDefaultStartupFolder(settings), navigate: true);
        }
        if (!demoMode)
        {
            if (!restoredTabs && settings.DefaultView != ViewMode.Details)
                SetViewSelection(settings.DefaultView);
            StartDriveMonitoring();
            SyncTrayIcon();
            _ = RefreshDrivesAsync();
            _ = Task.Run(() => TransferJournal.CleanupInterruptedTempFiles(JournalDirectory, Environment.ProcessId));
            _isInitializingQueueUi = true;
            try
            {
                RestoreSavedQueueFromDisk();
                SaveQueueOnExitCheckBox.IsChecked = settings.SaveQueueOnExit;
            }
            finally
            {
                _isInitializingQueueUi = false;
            }
            if (!_videoPreview.IsAvailable && !_settings.DismissedFfmpegPrompt)
            {
                Dispatcher.UIThread.Post(() => _ = PromptInstallFfmpegOnceAsync(), DispatcherPriority.ApplicationIdle);
            }
            if (settings.ShowPreviewPane)
                TogglePreviewPane(forceState: true);
        }
    }

    private TabState ActiveTab => _tabs[_activeTabIndex];

    private void WireEvents()
    {
        NewTabButton.Click += (_, _) => AddTab(ActiveTab.Path, navigate: true);
        ViewDetailsButton.Click += (_, _) => SetViewSelection(ViewMode.Details);
        ViewListButton.Click += (_, _) => SetViewSelection(ViewMode.GridList);
        ViewGridSmallButton.Click += (_, _) => SetViewSelection(ViewMode.GridTiles, ThumbnailSize.Small);
        ViewGridMediumButton.Click += (_, _) => SetViewSelection(ViewMode.GridTiles, ThumbnailSize.Medium);
        ViewGridLargeButton.Click += (_, _) => SetViewSelection(ViewMode.GridTiles, ThumbnailSize.Large);
        NewItemButton.Click += (_, _) => OpenNewItemMenu();
        VideoFourFrameCheckBox.IsCheckedChanged += (_, _) =>
        {
            bool enabled = VideoFourFrameCheckBox.IsChecked == true;
            _settings.LargeVideoFourFrameGallery = enabled;
            Canvas.VideoFourFrameGallery = enabled;
            SecondaryCanvas.VideoFourFrameGallery = enabled;
            if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
            Canvas.InvalidateVisual();
            if (_dualPaneOpen) SecondaryCanvas.InvalidateVisual();
            ScheduleVideoFourFrameQueue();
        };
        Canvas.ThumbnailSizeChanged += sz =>
        {
            SecondaryCanvas.GridThumbnailSize = sz;
            UpdateViewButtonsState();
        };
        Canvas.LargeThumbnailScaleChanged += scale =>
        {
            SecondaryCanvas.LargeThumbnailScale = scale;
            if (Math.Abs(LargeThumbSlider.Value - scale) >= 0.01)
                LargeThumbSlider.Value = scale;
            LargeThumbScaleLabel.Text = $"{scale.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}x";
            _settings.LargeThumbnailScale = scale;
            if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
        };
        LargeThumbSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != Slider.ValueProperty) return;
            double v = Math.Clamp(LargeThumbSlider.Value, 1.0, 3.5);
            LargeThumbScaleLabel.Text = $"{v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}x";
            Canvas.LargeThumbnailScale = v;
            SecondaryCanvas.LargeThumbnailScale = v;
        };
        GroupByButton.Click += (_, _) => ShowGroupByMenu();
        FolderSizeToggleButton.Click += (_, _) => ToggleFolderSizeColumns();
        SidebarRailButton.Click += (_, _) =>
        {
            _settings.SidebarIconRail = !_settings.SidebarIconRail;
            if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
            ApplySidebarRailLayout();
            BuildQuickAccess();
            RenderPins();
            RenderExtraPlaces();
            RenderDrives();
        };
        DualPaneButton.Click += (_, _) => ToggleDualPane();
        DualCopyButton.Click += (_, _) => TriggerDualPaneTransfer(TransferKind.Copy);
        DualMoveButton.Click += (_, _) => TriggerDualPaneTransfer(TransferKind.Move);
        DualCompareButton.Click += (_, _) => ToggleDualCompare();
        DualCompareSelectDiffsButton.Click += (_, _) =>
        {
            if (!_dualPaneOpen || !ActiveTab.DualCompareActive) return;
            var activeCanvas = _secondaryActive ? SecondaryCanvas : Canvas;
            int count = activeCanvas.SelectByCompareStatuses(includeOnlyHere: true, includeDifferent: true);
            StatusMessage.Text = count > 0
                ? $"Selected {count} differing item(s) — press Ctrl+C to copy to other pane"
                : "No missing or differing items in the active pane";
            UpdateStatusBar();
        };
        DualCompareCloseButton.Click += (_, _) => ToggleDualCompare(forceState: false);
        PreviewPaneButton.Click += (_, _) => TogglePreviewPane();
        ClosePreviewPaneButton.Click += (_, _) => TogglePreviewPane(forceState: false);
        void TriggerPdfGoto()
        {
            if (_pdfGotoHandler is null) return;
            if (int.TryParse((PreviewPdfGotoBox.Text ?? "").Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int page) && page >= 1)
                _pdfGotoHandler(page);
        }
        PreviewPdfGotoButton.Click += (_, _) => TriggerPdfGoto();
        PreviewPdfGotoBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                TriggerPdfGoto();
                e.Handled = true;
            }
        };
        BulkRenameButton.Click += async (_, _) => await OpenBulkRenameAsync();
        PinCurrentButton.Click += (_, _) => PinCurrentFolder();
        SidebarModeToggleButton.Click += (_, _) =>
        {
            _settings.SidebarFolderTree = !_settings.SidebarFolderTree;
            if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
            RenderDrives();
            UpdateToolbarIcons();
        };
        SettingsButton.Click += async (_, _) => await OpenSettingsAsync();
        ThemeButton.Click += (_, _) => ToggleTheme();
        StatusCenterButton.Click += (_, _) => ToggleStatusCenter();
        TaskLogButton.Click += async (_, _) => await ShowTaskLogDialogAsync();
        ClearFinishedButton.Click += (_, _) =>
        {
            _queue.ClearFinished();
            RenderStatusCenter();
            UpdateStatusBar();
            Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
        };
        ClosePreviewButton.Click += (_, _) => CloseQuickPreview();
        CloseStatusCenterButton.Click += (_, _) => ToggleStatusCenter(forceState: false);
        SaveQueueOnExitCheckBox.IsCheckedChanged += (_, _) =>
        {
            if (_isInitializingQueueUi) return;
            _settings.SaveQueueOnExit = SaveQueueOnExitCheckBox.IsChecked == true;
            if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
            SaveQueueStateToDisk();
        };
        StartQueueButton.Click += (_, _) =>
        {
            var order = _queue.GetQueuedOrder();
            if (order.Count == 0) return;
            if (_queue.RunningCount == 0)
                _queue.RunNow(order[0]);
            RenderStatusCenter();
            UpdateStatusBar();
            Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
            if (_dualPaneOpen)
                SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec, _queue.GetPendingMarkersForFolder(_secondaryTab.Path));
        };
        RunSelectedQueueButton.Click += (_, _) => RunSelectedQueuedOperations();
        CancelSelectedQueueButton.Click += (_, _) => CancelSelectedQueuedOperations();
        if (OperatingSystem.IsWindows())
        {
            AdminWorkerBar.IsVisible = true;
            _adminWorker.StateChanged += _ => Dispatcher.UIThread.Post(UpdateAdminWorkerUi);
            AdminWorkerToggleButton.Click += async (_, _) =>
            {
                if (_adminWorker.State is AdminWorkerState.Running or AdminWorkerState.Starting)
                    await _adminWorker.DisableAsync();
                else
                    await _adminWorker.EnableAsync();
                UpdateAdminWorkerUi();
            };
            UpdateAdminWorkerUi();
        }
        BackButton.Click += (_, _) => GoBack();
        ForwardButton.Click += (_, _) => GoForward();
        UpButton.Click += (_, _) => GoUp();
        RefreshButton.Click += (_, _) =>
        {
            var tab = ActivePaneTab;
            InvalidateSizeCacheForPath(tab.Path);
            if (_dualPaneOpen && _secondaryActive)
                _ = LoadSecondaryAsync(tab.Path, pushHistory: false);
            else
                _ = NavigateToAsync(tab.Path, pushHistory: false);
            _ = RefreshDrivesAsync();
        };

        BreadcrumbBorder.PointerPressed += OnBreadcrumbPointerPressed;
        AddressBox.TextChanged += (_, _) => OnAddressTextChanged();
        AddressBox.AddHandler(KeyDownEvent, OnAddressKeyDown, RoutingStrategies.Tunnel);
        AddressBox.GotFocus += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (AddressBox.IsFocused)
                AddressBox.SelectAll();
        });
        AddressBox.LostFocus += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!AddressBox.IsFocused && !SuggestPanel.IsVisible)
                ExitAddressEditMode();
        });
        AddressBox.AddHandler(PointerPressedEvent, OnAddressPointerPressedTunnel, RoutingStrategies.Tunnel);
        FilterBox.TextChanged += (_, _) => ApplyFilter();
        FilterBox.AddHandler(KeyDownEvent, OnFilterKeyDown, RoutingStrategies.Tunnel);
        SearchButton.Click += (_, _) => StartRecursiveSearch();
        InlineEditBox.AddHandler(KeyDownEvent, OnInlineEditKeyDown, RoutingStrategies.Tunnel);
        InlineEditBox.LostFocus += (_, _) =>
        {
            if (_inlineEditActive)
                _ = CommitInlineEditAsync();
        };

        Canvas.ItemActivated += OnItemActivated;
        Canvas.SlowRenameRequested += idx => BeginSlowRename(Canvas, ActiveTab, isSecondary: false, idx);
        Canvas.SpringLoadRequested += path => _ = NavigateToAsync(path, pushHistory: true, slide: NavSlideDirection.DrillIn);
        Canvas.FilesDropped += req => HandleFileDropRequest(Canvas, ActiveTab, isSecondary: false, req);
        Canvas.ExternalMoveCompleted += () => _ = RefreshPaneAsync(ActiveTab, isSecondary: false);
        Canvas.ContextMenuRequested += (idx, pt) => ShowCanvasContextMenu(Canvas, ActiveTab, isSecondary: false, idx, pt);
        Canvas.HoverChanged += (idx, pt) => OnCanvasHoverChanged(Canvas, ActiveTab, idx, pt);
        Canvas.TypeAheadChanged += q => StatusMessage.Text = $"Jump: \"{q}\"";
        Canvas.ColumnHeaderClicked += OnColumnHeaderClicked;
        Canvas.ColumnHeaderContextMenuRequested += _ => OpenColumnChooserMenu(Canvas);
        Canvas.NavigateUpRequested += GoUp;
        Canvas.ScrollStateChanged += OnCanvasScrollChanged;
        Canvas.SelectionChanged += _ => { bool changed = _secondaryActive; _secondaryActive = false; UpdateActivePaneOutline(); if (changed) { SyncAddressBarToActivePane(); UpdateToolbarIcons(); } UpdateStatusBar(); if (_previewPaneOpen) UpdatePreviewPane(); if (QuickPreviewPanel.IsVisible) ShowQuickPreviewForCanvas(Canvas, ActiveTab); };
        SecondaryCanvas.SelectionChanged += _ => { bool changed = !_secondaryActive; _secondaryActive = true; UpdateActivePaneOutline(); if (changed) { SyncAddressBarToActivePane(); UpdateToolbarIcons(); } UpdateStatusBar(); if (_previewPaneOpen) UpdatePreviewPane(); if (QuickPreviewPanel.IsVisible) ShowQuickPreviewForCanvas(SecondaryCanvas, _secondaryTab); };
        Canvas.AddHandler(PointerPressedEvent, (_, _) => { if (_secondaryActive) { _secondaryActive = false; UpdateActivePaneOutline(); SyncAddressBarToActivePane(); UpdateToolbarIcons(); } }, RoutingStrategies.Tunnel);
        SecondaryCanvas.AddHandler(PointerPressedEvent, (_, _) => { if (!_secondaryActive) { _secondaryActive = true; UpdateActivePaneOutline(); SyncAddressBarToActivePane(); UpdateToolbarIcons(); } }, RoutingStrategies.Tunnel);
        SecondaryCanvas.ContextMenuRequested += (idx, pt) => ShowCanvasContextMenu(SecondaryCanvas, _secondaryTab, isSecondary: true, idx, pt);
        SecondaryCanvas.HoverChanged += (idx, pt) => OnCanvasHoverChanged(SecondaryCanvas, _secondaryTab, idx, pt);
        SecondaryCanvas.TypeAheadChanged += q => StatusMessage.Text = $"Jump: \"{q}\"";
        SecondaryCanvas.ItemActivated += idx => ActivateItem(_secondaryTab, isSecondary: true, idx);
        SecondaryCanvas.SlowRenameRequested += idx => BeginSlowRename(SecondaryCanvas, _secondaryTab, isSecondary: true, idx);
        SecondaryCanvas.SpringLoadRequested += path => _ = LoadSecondaryAsync(path, slide: NavSlideDirection.DrillIn);
        SecondaryCanvas.FilesDropped += req => HandleFileDropRequest(SecondaryCanvas, _secondaryTab, isSecondary: true, req);
        SecondaryCanvas.ExternalMoveCompleted += () => _ = RefreshPaneAsync(_secondaryTab, isSecondary: true);
        SecondaryCanvas.ColumnHeaderClicked += OnSecondaryColumnHeaderClicked;
        SecondaryCanvas.ColumnHeaderContextMenuRequested += _ => OpenColumnChooserMenu(SecondaryCanvas);
        SecondaryCanvas.NavigateUpRequested += GoUpSecondary;
        SecondaryCanvas.ScrollStateChanged += OnSecondaryCanvasScrollChanged;

        VerticalBar.ValueChanged += (_, e) =>
        {
            if (_updatingScrollBar) return;
            Canvas.ScrollOffset = e.NewValue;
        };
        SecondaryVerticalBar.ValueChanged += (_, e) =>
        {
            if (_updatingSecondaryScrollBar) return;
            SecondaryCanvas.ScrollOffset = e.NewValue;
        };

        KeyDown += OnWindowKeyDown;
        AddHandler(PointerPressedEvent, OnWindowPointerPressedTunnel, RoutingStrategies.Tunnel, handledEventsToo: true);
        TitleBarBorder.PointerPressed += OnTitleBarPointerPressed;
        Deactivated += (_, _) =>
        {
            StopNavigationSlides();
            HideHoverDetails();
            DismissSuggestions();
            _activeContextMenu?.Close();
        };
        Closing += OnWindowClosing;
        Closed += (_, _) =>
        {
            SaveWindowBoundsToSettings();
            if (!_demoMode && WorkspaceGrid.ColumnDefinitions.Count > 0)
            {
                double sw = WorkspaceGrid.ColumnDefinitions[0].ActualWidth;
                if (sw >= 190 && sw <= 460)
                    _settings.SidebarWidth = Math.Round(sw, 1);
            }
            StopNavigationSlides();
            HideHoverDetails();
            CancelRecursiveSearch();
            CancelPreviewPaneLoad();
            DisposePreviewPaneBitmap();
            CloseQuickPreview();
            _durationCts?.Cancel();
            _durationCts?.Dispose();
            _durationCts = null;
            _videoPreview.Dispose();
            StopDriveMonitoring();
            _bgTabRestoreCts?.Cancel();
            _bgTabRestoreCts?.Dispose();
            _bgTabRestoreCts = null;
            StopIntegratedSizeScan();
            StopSecondaryIntegratedSizeScan();
            _trayIcon?.Dispose();
            _trayIcon = null;
            DragCursorOverlay.End();
            _thumbnails?.Dispose();
            _watcher?.Dispose();
            _watcher = null;
            if (OperatingSystem.IsWindows())
                _staDispatcher?.Dispose();
        };
    }

    private void SyncTrayIcon()
    {
        if (_demoMode) return;

        if (_settings.RunInBackground)
        {
            if (_trayIcon is null)
            {
                var menu = new NativeMenu();
                var openItem = new NativeMenuItem("Open SharpExplorer");
                openItem.Click += (_, _) => RestoreFromTray();
                var exitItem = new NativeMenuItem("Exit");
                exitItem.Click += (_, _) =>
                {
                    _allowClose = true;
                    Close();
                };
                menu.Items.Add(openItem);
                menu.Items.Add(new NativeMenuItemSeparator());
                menu.Items.Add(exitItem);

                _trayIcon = new TrayIcon
                {
                    Icon = Icon,
                    ToolTipText = "SharpExplorer",
                    Menu = menu,
                    IsVisible = true
                };
                _trayIcon.Clicked += (_, _) => RestoreFromTray();
            }
            else
            {
                _trayIcon.IsVisible = true;
            }
        }
        else if (_trayIcon is not null)
        {
            _trayIcon.IsVisible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }

    private void RestoreFromTray()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    private static string SavedQueueFilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SharpExplorer", "saved-queue.json");

    private void SaveQueueStateToDisk()
    {
        if (_demoMode) return;
        if (_settings.SaveQueueOnExit)
            SavedQueueStore.Save(SavedQueueFilePath, _queue.GetPendingForPersistence());
        else
            SavedQueueStore.Delete(SavedQueueFilePath);
    }

    private void RestoreSavedQueueFromDisk()
    {
        if (_demoMode || !_settings.SaveQueueOnExit) return;
        var saved = SavedQueueStore.Load(SavedQueueFilePath);
        if (saved.Count == 0) return;

        foreach (var item in saved)
        {
            if (item.Sources.Count == 0)
                continue;
            if (item.Kind == OpKind.Delete)
            {
                EnqueueDeleteInternal(
                    item.Sources,
                    permanent: item.IsPermanentDelete,
                    targetCanvas: null,
                    tab: null,
                    isSecondary: false,
                    startPaused: true,
                    seededBytesTotal: item.BytesTotal,
                    seededFileCount: item.FileCount,
                    seededStatsScanned: item.StatsScanned,
                    seededReadOnlyCount: item.ReadOnlyCount,
                    seededReadOnlyMode: item.ReadOnlyMode ?? (item.SkipReadOnly ? ReadOnlyPolicy.CopyKeepSource : ReadOnlyPolicy.RemoveAttribute));
                continue;
            }
            if (string.IsNullOrEmpty(item.DestinationDirectory))
                continue;
            var kind = item.Kind == OpKind.Move ? TransferKind.Move : TransferKind.Copy;
            EnqueueTransferInternal(
                kind,
                item.Sources,
                item.DestinationDirectory,
                removeEmptySourceAfter: item.MergeSourceFolder,
                startPaused: true,
                seededBytesTotal: item.BytesTotal,
                seededFileCount: item.FileCount,
                seededStatsScanned: item.StatsScanned,
                seededReadOnlyCount: item.ReadOnlyCount,
                seededReadOnlyMode: item.ReadOnlyMode ?? (item.SkipReadOnly ? ReadOnlyPolicy.CopyKeepSource : ReadOnlyPolicy.RemoveAttribute));
        }

        UpdateStatusBar();
        ToggleStatusCenter(forceState: true);
        StatusMessage.Text = $"Restored {saved.Count} queued job(s) — click Start queue to begin.";
    }

    private static string ResolveDefaultStartupFolder(AppSettings settings)
    {
        if (settings.DefaultFolder == StartupFolderMode.FirstPinned)
        {
            foreach (var p in settings.PinnedFolders)
            {
                if (!string.IsNullOrWhiteSpace(p))
                    return p;
            }
        }

        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType == DriveType.Fixed && d.IsReady)
                    return d.RootDirectory.FullName;
            }
        }
        catch { }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home) && Directory.Exists(home))
            return home;
        return Environment.CurrentDirectory;
    }

    private void SaveSessionTabsToSettings()
    {
        if (_demoMode || _tabs.Count == 0) return;
        var nonEmptyTabs = _tabs.Where(t => !string.IsNullOrWhiteSpace(t.Path)).ToList();
        _settings.SavedTabs = nonEmptyTabs.Select(t => t.Path).ToList();
        _settings.SavedTabFilters = nonEmptyTabs.Select(t => t.Filter.Query ?? "").ToList();
        _settings.SavedTabViewModes = nonEmptyTabs.Select(t => (int)t.ViewMode).ToList();
        _settings.SavedTabThumbSizes = nonEmptyTabs.Select(t => (int)t.GridThumbnailSize).ToList();
        _settings.SavedTabDualPanes = nonEmptyTabs.Select(t => t.DualPaneOpen).ToList();
        _settings.SavedTabSecondaryPaths = nonEmptyTabs.Select(t => t.SecondaryTab?.Path ?? "").ToList();
        _settings.SavedActiveTabIndex = Math.Clamp(_activeTabIndex, 0, Math.Max(0, _settings.SavedTabs.Count - 1));
        _settings.AddressHistory = _history
            .OrderByDescending(h => h.LastVisitedMs)
            .Select(h => h.Path)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(200)
            .ToList();
        SettingsStore.Save(App.SettingsPath, _settings);
    }

    private void SaveWindowBoundsToSettings()
    {
        if (_demoMode) return;
        bool isMax = WindowState == WindowState.Maximized;
        _settings.WindowMaximized = isMax;
        if (!isMax && WindowState == WindowState.Normal)
        {
            if (double.IsFinite(Width) && Width >= MinWidth)
                _settings.WindowWidth = Math.Round(Width, 1);
            if (double.IsFinite(Height) && Height >= MinHeight)
                _settings.WindowHeight = Math.Round(Height, 1);
        }
        else
        {
            if (_lastNormalWindowWidth >= MinWidth)
                _settings.WindowWidth = Math.Round(_lastNormalWindowWidth, 1);
            if (_lastNormalWindowHeight >= MinHeight)
                _settings.WindowHeight = Math.Round(_lastNormalWindowHeight, 1);
        }
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_demoMode)
            return;
        SaveWindowBoundsToSettings();
        if (_allowClose || !_settings.RunInBackground || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
        {
            SaveSessionTabsToSettings();
            SaveQueueStateToDisk();
            if (OperatingSystem.IsWindows() && _adminWorker.State != AdminWorkerState.Disabled)
                _ = _adminWorker.DisableAsync(waitForCurrent: false);
            return;
        }

        SettingsStore.Save(App.SettingsPath, _settings);
        SyncTrayIcon();
        e.Cancel = true;
        HideHoverDetails();
        _activeContextMenu?.Close();
        Hide();
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (IsInsideControl(e.Source, TabsHost) || IsInsideControl(e.Source, NewTabButton))
            return;

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (e.ClickCount >= 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }

        BeginMoveDrag(e);
    }

    private static bool IsInsideControl(object? source, Visual container)
    {
        for (var cur = source as Visual; cur is not null; cur = cur.GetVisualParent())
        {
            if (ReferenceEquals(cur, container))
                return true;
        }
        return false;
    }

    private void DismissSuggestions()
    {
        _suggestCts?.Cancel();
        SuggestPanel.IsVisible = false;
    }

    private void OnWindowPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
    {
        HideHoverDetails();
        if (AddressBox.IsVisible && !IsInsideControl(e.Source, AddressBarContainer) && !IsInsideControl(e.Source, SuggestPanel))
            ExitAddressEditMode();

        if (SuggestPanel.IsVisible && !IsInsideControl(e.Source, SuggestPanel) && !IsInsideControl(e.Source, AddressBox))
            DismissSuggestions();
    }

    private Task RefreshPaneAsync(TabState tab, bool isSecondary)
        => isSecondary ? LoadSecondaryAsync(tab.Path) : NavigateToAsync(tab.Path, pushHistory: false);

    private Task OpenBulkRenameAsync()
    {
        bool useSec = _dualPaneOpen && _secondaryActive;
        return OpenBulkRenameForTabAsync(useSec ? _secondaryTab : ActiveTab, isSecondary: useSec);
    }

    private async Task OpenBulkRenameForTabAsync(TabState tab, bool isSecondary)
    {
        var targetCanvas = isSecondary ? SecondaryCanvas : Canvas;
        var selectedNames = targetCanvas.GetSelectedNames();
        var inputs = new List<BulkRenameInput>();

        if (selectedNames.Count >= 2)
        {
            var selSet = new HashSet<string>(selectedNames, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < tab.Catalog.VisibleCount; i++)
            {
                ref readonly var e = ref tab.Catalog.GetVisibleEntry(i);
                string name = tab.Catalog.GetNameString(in e);
                if (!selSet.Contains(name)) continue;
                string full = Path.Combine(tab.Path, name);
                var mod = e.ModifiedUtcTicks > 0 ? new DateTimeOffset(e.ModifiedUtcTicks, TimeSpan.Zero) : DateTimeOffset.UtcNow;
                var cre = e.CreatedUtcTicks > 0 ? new DateTimeOffset(e.CreatedUtcTicks, TimeSpan.Zero) : mod;
                inputs.Add(new BulkRenameInput(full, mod, cre, e.IsDirectory));
            }
        }
        else
        {
            for (int i = 0; i < tab.Catalog.VisibleCount; i++)
            {
                ref readonly var e = ref tab.Catalog.GetVisibleEntry(i);
                string full = Path.Combine(tab.Path, tab.Catalog.GetNameString(in e));
                var mod = e.ModifiedUtcTicks > 0 ? new DateTimeOffset(e.ModifiedUtcTicks, TimeSpan.Zero) : DateTimeOffset.UtcNow;
                var cre = e.CreatedUtcTicks > 0 ? new DateTimeOffset(e.CreatedUtcTicks, TimeSpan.Zero) : mod;
                inputs.Add(new BulkRenameInput(full, mod, cre, e.IsDirectory));
            }
        }
        if (inputs.Count == 0)
        {
            await AppDialogs.ShowNoticeAsync(this, "Bulk Rename", "No items in the current folder to rename.");
            return;
        }
        if (await AppDialogs.ShowBulkRenameDialogAsync(this, inputs))
            _ = RefreshPaneAsync(tab, isSecondary);
    }

    private void QueueDeleteSelected() => QueueDeleteItem(Canvas, ActiveTab, isSecondary: false, permanent: false);

    private void QueueDeleteItem(FileCanvas targetCanvas, TabState tab, bool isSecondary, bool permanent = false)
    {
        var names = targetCanvas.GetSelectedNames();
        if (names.Count == 0) return;
        var paths = names.Select(n => Path.Combine(tab.Path, n)).ToList();
        EnqueueDeleteInternal(paths, permanent, targetCanvas, tab, isSecondary, startPaused: false);
    }

    private void EnqueueDeleteInternal(
        IReadOnlyList<string> paths,
        bool permanent,
        FileCanvas? targetCanvas,
        TabState? tab,
        bool isSecondary,
        bool startPaused,
        long seededBytesTotal = 0,
        int seededFileCount = 0,
        bool seededStatsScanned = false,
        int seededReadOnlyCount = 0,
        ReadOnlyPolicy seededReadOnlyMode = ReadOnlyPolicy.RemoveAttribute)
    {
        string[] pathSnapshot = paths.ToArray();
        string title = pathSnapshot.Length == 1 ? Path.GetFileName(pathSnapshot[0].TrimEnd('\\', '/')) : $"{pathSnapshot.Length} items";
        bool useRecycle = !permanent && _settings.FastRecycle;
        string displayTitle = title;

        TrackedOperation? tracked = null;
        bool workerStarted = false;
        void OnStartDelete()
        {
            if (workerStarted || tracked is null) return;
            workerStarted = true;
            StartDeleteWorker(tracked, pathSnapshot, useRecycle, tab, isSecondary);
        }

        tracked = startPaused
            ? _queue.EnqueuePaused(OpKind.Delete, displayTitle, pathSnapshot, null, OnStartDelete, seededBytesTotal, seededFileCount, seededStatsScanned, seededReadOnlyCount, seededReadOnlyMode)
            : _queue.Enqueue(OpKind.Delete, displayTitle, pathSnapshot, onStart: OnStartDelete);
        tracked.IsPermanentDelete = permanent;
        if (!startPaused && tracked.Phase == OpPhase.Running && !workerStarted)
            OnStartDelete();

        if (tracked.Phase == OpPhase.Queued && (!tracked.StatsScanned || startPaused))
        {
            var queuedRef = tracked;
            _ = Task.Run(() =>
            {
                try
                {
                    var (files, bytes, ro) = ScanDeleteStats(pathSnapshot);
                    queuedRef.FileCount = files;
                    queuedRef.BytesTotal = bytes;
                    queuedRef.ReadOnlyCount = ro;
                    queuedRef.StatsScanned = true;
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (StatusCenterPanel.IsVisible && !_queueDragInFlight && BuildStatusCenterSignature() != _lastStatusSignature)
                            RenderStatusCenter();
                    });
                }
                catch { }
            });
        }

        UpdateStatusBar();
        if (StatusCenterPanel.IsVisible) RenderStatusCenter();
        if (!startPaused) SaveQueueStateToDisk();
        if (targetCanvas is not null && tab is not null)
            targetCanvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(tab.Path));
        else
        {
            Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
            if (_dualPaneOpen)
                SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec, _queue.GetPendingMarkersForFolder(_secondaryTab.Path));
        }
    }

    private void UpdateAdminWorkerUi()
    {
        if (!OperatingSystem.IsWindows()) return;
        switch (_adminWorker.State)
        {
            case AdminWorkerState.Running:
                AdminWorkerDot.Fill = new SolidColorBrush(Color.Parse("#16A34A"));
                AdminWorkerStatusText.Text = "Admin worker: Active";
                AdminWorkerToggleButton.Content = "Disable";
                AdminWorkerToggleButton.IsEnabled = true;
                break;
            case AdminWorkerState.Starting:
                AdminWorkerDot.Fill = new SolidColorBrush(Color.Parse("#D97706"));
                AdminWorkerStatusText.Text = "Admin worker: Starting…";
                AdminWorkerToggleButton.Content = "Stop";
                AdminWorkerToggleButton.IsEnabled = false;
                break;
            case AdminWorkerState.Stopping:
                AdminWorkerDot.Fill = new SolidColorBrush(Color.Parse("#D97706"));
                AdminWorkerStatusText.Text = "Admin worker: Stopping…";
                AdminWorkerToggleButton.Content = "Stopping";
                AdminWorkerToggleButton.IsEnabled = false;
                break;
            case AdminWorkerState.Error:
                AdminWorkerDot.Fill = new SolidColorBrush(Color.Parse("#DC2626"));
                AdminWorkerStatusText.Text = $"Admin worker: Error";
                AdminWorkerToggleButton.Content = "Retry";
                AdminWorkerToggleButton.IsEnabled = true;
                ToolTip.SetTip(AdminWorkerBar, _adminWorker.LastError);
                break;
            default:
                AdminWorkerDot.Fill = new SolidColorBrush(Color.Parse("#6B7280"));
                AdminWorkerStatusText.Text = "Admin worker: Off";
                AdminWorkerToggleButton.Content = "Enable";
                AdminWorkerToggleButton.IsEnabled = true;
                ToolTip.SetTip(AdminWorkerBar, "Start an elevated helper process for actions that require Administrator privileges");
                break;
        }
    }

    private async Task<bool> EnsureAdminWorkerAsync(string reason, TrackedOperation? tracked = null)
    {
        if (!OperatingSystem.IsWindows() || AdminAccessProbe.IsProcessElevated())
            return false;

        if (_adminWorker.IsRunning)
            return true;

        bool approve = await Dispatcher.UIThread.InvokeAsync(() =>
            AppDialogs.ShowConfirmAsync(
                this,
                "Admin access required",
                $"{reason}\n\nEnable the Admin worker for this session and continue?",
                confirmLabel: "Enable Admin worker"));

        if (!approve)
        {
            tracked?.AddLog("Admin worker prompt declined by user.");
            return false;
        }

        tracked?.AddLog("Starting Admin worker (awaiting UAC)…");
        bool started = await _adminWorker.EnableAsync();
        await Dispatcher.UIThread.InvokeAsync(UpdateAdminWorkerUi);
        if (!started)
            tracked?.AddLog($"Admin worker not started: {_adminWorker.LastError ?? "cancelled"}");
        return started;
    }

    private void StartDeleteWorker(
        TrackedOperation tracked,
        string[] paths,
        bool useRecycle,
        TabState? tab,
        bool isSecondary)
    {
        var cts = new CancellationTokenSource();
        Action myCancel = () => { try { cts.Cancel(); } catch { } };
        tracked.CancelCallback = myCancel;

        _ = Task.Run(async () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            tracked.AddLog($"Delete worker started (mode={(useRecycle ? "Recycle" : "Permanent")}, paths={paths.Length})");

            // Early pre-flight check for permanent deletes so the user is prompted before scanning/deleting
            if (!useRecycle && OperatingSystem.IsWindows() && AdminAccessProbe.RequiresElevationForDelete(paths, out var deleteReason))
            {
                tracked.AddLog($"Pre-flight detected Admin requirement: {deleteReason}");
                if (await EnsureAdminWorkerAsync(deleteReason ?? "This delete requires Administrator privileges.", tracked))
                {
                    await RunDeleteOnAdminWorkerAsync(tracked, paths, myCancel, cts.Token, tab, isSecondary);
                    return;
                }
                Dispatcher.UIThread.Post(() =>
                {
                    if (ReferenceEquals(tracked.CancelCallback, myCancel) && tracked.Phase == OpPhase.Running)
                    {
                        tracked.RequiresElevation = true;
                        _queue.Complete(tracked.Id, succeeded: false, error: "Requires Admin — enable Admin worker in Task list.");
                        SaveQueueStateToDisk();
                    }
                    UpdateStatusBar();
                    if (StatusCenterPanel.IsVisible) RenderStatusCenter();
                });
                return;
            }

            try
            {
                tracked.CurrentItem = "Scanning files…";
                var (files, bytes, ro) = ScanDeleteStats(paths);
                tracked.FileCount = files;
                tracked.BytesTotal = bytes;
                tracked.ReadOnlyCount = ro;
                tracked.StatsScanned = true;
                tracked.AddLog($"Scan finished in {sw.ElapsedMilliseconds}ms (files={files}, bytes={bytes}, readOnly={ro})");
            }
            catch (Exception ex)
            {
                tracked.AddLog($"Scan error: {ex.Message}");
            }

            if (cts.IsCancellationRequested || !ReferenceEquals(tracked.CancelCallback, myCancel))
            {
                tracked.AddLog("Delete worker cancelled before execution");
                return;
            }

            tracked.CurrentItem = paths.Length == 1 ? Path.GetFileName(paths[0].TrimEnd('\\', '/')) : $"{paths.Length} items";

            DeleteExecutionResult res;
            try
            {
                var targetPaths = paths.ToList();
                long delSampleTick = 0;
                long delSampleBytes = 0;
                res = useRecycle && OperatingSystem.IsWindows()
                    ? FastDeleteEngine.RecycleToBin(targetPaths, cts.Token)
                    : FastDeleteEngine.DeletePermanentlyParallel(
                        targetPaths,
                        cancellationToken: cts.Token,
                        isPaused: () => tracked.Paused,
                        readOnlyMode: () => tracked.ReadOnlyMode,
                        onProgress: (bDone, fDone, curItem) =>
                        {
                            if (!ReferenceEquals(tracked.CancelCallback, myCancel)) return;
                            tracked.BytesDone = bDone;
                            if (!string.IsNullOrEmpty(curItem))
                                tracked.CurrentItem = curItem;
                            long now = Environment.TickCount64;
                            if (delSampleTick == 0)
                            {
                                delSampleTick = now;
                                delSampleBytes = bDone;
                            }
                            else if (now - delSampleTick >= 250)
                            {
                                double dtSec = (now - delSampleTick) / 1000.0;
                                double inst = Math.Max(0, (bDone - delSampleBytes) / dtSec);
                                tracked.BytesPerSecond = tracked.Paused
                                    ? 0
                                    : (tracked.BytesPerSecond <= 1 ? inst : tracked.BytesPerSecond * 0.65 + inst * 0.35);
                                delSampleTick = now;
                                delSampleBytes = bDone;
                            }
                        });
                tracked.AddLog($"Delete finished in {sw.ElapsedMilliseconds}ms (succeeded={res.Succeeded}, failed={res.FailedItems.Count}, fallback={res.FallbackForShell.Count})");
            }
            catch (Exception ex)
            {
                tracked.AddLog($"Delete exception: {ex.Message}");
                res = new DeleteExecutionResult(false, 0, [ex.Message], []);
            }

            if (!useRecycle && OperatingSystem.IsWindows() && res.FallbackForShell.Count > 0 && !cts.IsCancellationRequested)
            {
                string reason = $"{res.FallbackForShell.Count} item(s) could not be deleted without Administrator privileges.";
                if (await EnsureAdminWorkerAsync(reason, tracked))
                {
                    await RunDeleteOnAdminWorkerAsync(tracked, res.FallbackForShell.ToArray(), myCancel, cts.Token, tab, isSecondary);
                    return;
                }
                res = new DeleteExecutionResult(
                    Succeeded: false,
                    DeletedCount: res.DeletedCount,
                    FailedItems: [.. res.FailedItems, .. res.FallbackForShell.Select(p => $"{p}: Requires Admin privileges.")],
                    FallbackForShell: res.FallbackForShell);
                tracked.RequiresElevation = true;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(tracked.CancelCallback, myCancel) && tracked.Phase == OpPhase.Running)
                {
                    tracked.FailedItems = res.FailedItems;
                    _queue.Complete(tracked.Id, res.Succeeded, res.FailedItems.Count > 0 ? $"{res.FailedItems.Count} item(s) failed." : null);
                    SaveQueueStateToDisk();
                    if (!res.Succeeded || res.FailedItems.Count > 0)
                        DetectLocksForFailedOperation(tracked);
                }
                InvalidateSizeCacheForPaths(paths);
                UpdateStatusBar();
                if (StatusCenterPanel.IsVisible) RenderStatusCenter();
                if (tab is not null)
                    _ = RefreshPaneAsync(tab, isSecondary);
                else
                {
                    _ = NavigateToAsync(ActiveTab.Path, pushHistory: false);
                    if (_dualPaneOpen) _ = LoadSecondaryAsync(_secondaryTab.Path);
                }
            });
        }, cts.Token);
    }

    private async Task RunDeleteOnAdminWorkerAsync(
        TrackedOperation tracked,
        string[] paths,
        Action myCancel,
        CancellationToken ct,
        TabState? tab,
        bool isSecondary)
    {
        tracked.IsElevated = true;
        tracked.CurrentItem = "Deleting (Admin)…";
        var cmd = new AdminWorkerCommand
        {
            Type = AdminWorkerCommand.TypeDeletePermanent,
            OpId = tracked.Id,
            Sources = [.. paths],
        };
        var ev = await _adminWorker.RunJobAsync(cmd, new AdminJobCallbacks(
            OnLog: msg => tracked.AddLog(msg),
            OnStats: null,
            OnProgress: null,
            OnCompleted: null), ct);

        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(tracked.CancelCallback, myCancel) && tracked.Phase == OpPhase.Running)
            {
                if (ev.Cancelled)
                    _queue.Cancel(tracked.Id);
                else
                {
                    tracked.FailedItems = ev.FailedItems;
                    _queue.Complete(tracked.Id, ev.Succeeded, ev.ErrorMessage);
                    if (!ev.Succeeded || ev.FailedItems.Count > 0)
                        DetectLocksForFailedOperation(tracked);
                }
                SaveQueueStateToDisk();
            }
            InvalidateSizeCacheForPaths(paths);
            UpdateStatusBar();
            if (StatusCenterPanel.IsVisible) RenderStatusCenter();
            if (tab is not null)
                _ = RefreshPaneAsync(tab, isSecondary);
            else
            {
                _ = NavigateToAsync(ActiveTab.Path, pushHistory: false);
                if (_dualPaneOpen) _ = LoadSecondaryAsync(_secondaryTab.Path);
            }
        });
    }

    private static (int Files, long Bytes, int ReadOnly) ScanDeleteStats(IReadOnlyList<string> paths)
    {
        int files = 0, ro = 0;
        long bytes = 0;
        void Walk(string p)
        {
            try
            {
                if (Directory.Exists(p))
                {
                    foreach (var entry in Directory.EnumerateFileSystemEntries(p))
                        Walk(entry);
                }
                else if (File.Exists(p))
                {
                    var fi = new FileInfo(p);
                    files++;
                    bytes += fi.Length;
                    if ((fi.Attributes & FileAttributes.ReadOnly) != 0)
                        ro++;
                }
            }
            catch { }
        }
        foreach (var p in paths) Walk(p);
        return (files, bytes, ro);
    }

    private async Task ConfirmAndDeletePermanentlyAsync(FileCanvas targetCanvas, TabState tab, bool isSecondary)
    {
        var names = targetCanvas.GetSelectedNames();
        if (names.Count == 0) return;
        string summary = names.Count == 1 ? $"'{names[0]}'" : $"{names.Count} selected items";
        var msg = new DockPanel { LastChildFill = true };
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 18, 0, 0)
        };
        DockPanel.SetDock(row, Dock.Bottom);
        var cancelBtn = new Button
        {
            Content = "Cancel",
            IsCancel = true,
            Padding = new Thickness(16, 7),
            CornerRadius = new CornerRadius(6)
        };
        var delBtn = new Button
        {
            Content = "Delete Permanently",
            IsDefault = true,
            Padding = new Thickness(16, 7),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.Parse("#DC2626")),
            Foreground = Brushes.White
        };
        row.Children.Add(cancelBtn);
        row.Children.Add(delBtn);
        msg.Children.Add(row);
        msg.Children.Add(new TextBlock
        {
            Text = $"Permanently delete {summary}? This bypasses the Recycle Bin and cannot be undone.",
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        });
        var dlg = AppDialogs.CreateStyledDialog("Confirm Permanent Delete", 430, 136, msg, this, padding: new Thickness(20, 16, 20, 16));
        dlg.SizeToContent = SizeToContent.Height;
        bool confirmed = false;
        cancelBtn.Click += (_, _) => dlg.Close();
        delBtn.Click += (_, _) => { confirmed = true; dlg.Close(); };
        dlg.Opened += (_, _) => delBtn.Focus();
        dlg.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                confirmed = true;
                dlg.Close();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                dlg.Close();
            }
        };
        await dlg.ShowDialog(this);
        if (confirmed)
            QueueDeleteItem(targetCanvas, tab, isSecondary, permanent: true);
    }

    private void AttachWatcher(string directoryPath)
    {
        _watcher?.Dispose();
        _watcher = null;
        if (_demoMode || !OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(directoryPath)) return;
        try
        {
            _watcher = new IncrementalWatcher(directoryPath, (changedNames, needsFullRescan) =>
            {
                List<string>? patchNames = null;
                if (!needsFullRescan && changedNames is { Count: > 0 })
                {
                    patchNames = new List<string>(changedNames.Count);
                    for (int i = 0; i < changedNames.Count; i++)
                    {
                        string n = changedNames[i];
                        if (string.IsNullOrEmpty(n)) continue;
                        if (string.Equals(n, ".git", StringComparison.OrdinalIgnoreCase)) continue;
                        if (n.IndexOfAny(['\\', '/']) >= 0) continue;
                        patchNames.Add(n);
                    }
                    if (patchNames.Count == 0) return;
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (_recursiveSearchActive) return;
                    if (!string.Equals(ActiveTab.Path, directoryPath, StringComparison.OrdinalIgnoreCase))
                        return;
                    if (patchNames is { Count: > 0 })
                        _ = ApplyIncrementalWatcherChangesAsync(directoryPath, patchNames);
                    else
                        _ = RefreshCurrentFolderSilentlyAsync(directoryPath);
                });
            }, TimeSpan.FromMilliseconds(350));
        }
        catch
        {
            // Ignore folders that reject watcher handles
        }
    }

    private readonly record struct WatcherStatResult(
        string Name,
        bool Exists,
        EntryFlags Flags,
        long Size,
        long ModifiedUtcTicks,
        long CreatedUtcTicks,
        SyncState Sync);

    private async Task ApplyIncrementalWatcherChangesAsync(string directoryPath, List<string> changedNames)
    {
        if (_silentRefreshInFlight) return;

        var uniqueNames = new HashSet<string>(changedNames, StringComparer.OrdinalIgnoreCase);
        var stats = await Task.Run(() =>
        {
            var results = new List<WatcherStatResult>(uniqueNames.Count);
            foreach (string name in uniqueNames)
            {
                string full = Path.Combine(directoryPath, name);
                try
                {
                    var attrs = File.GetAttributes(full);
                    bool isDir = (attrs & FileAttributes.Directory) != 0;
                    EntryFlags flags = EntryFlags.None;
                    if (isDir) flags |= EntryFlags.Directory;
                    if ((attrs & FileAttributes.Hidden) != 0) flags |= EntryFlags.Hidden;
                    if ((attrs & FileAttributes.System) != 0) flags |= EntryFlags.System;
                    if ((attrs & FileAttributes.ReadOnly) != 0) flags |= EntryFlags.ReadOnly;
                    if ((attrs & FileAttributes.ReparsePoint) != 0) flags |= EntryFlags.Symlink;

                    long size = 0;
                    long modTicks = 0;
                    long creTicks = 0;
                    if (isDir)
                    {
                        var di = new DirectoryInfo(full);
                        try { modTicks = di.LastWriteTimeUtc.Ticks; } catch { }
                        try { creTicks = di.CreationTimeUtc.Ticks; } catch { }
                    }
                    else
                    {
                        var fi = new FileInfo(full);
                        try { size = fi.Length; } catch { }
                        try { modTicks = fi.LastWriteTimeUtc.Ticks; } catch { }
                        try { creTicks = fi.CreationTimeUtc.Ticks; } catch { }
                    }
                    results.Add(new WatcherStatResult(name, Exists: true, flags, size, modTicks, creTicks, SyncState.None));
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    results.Add(new WatcherStatResult(name, Exists: false, EntryFlags.None, 0, 0, 0, SyncState.None));
                }
                catch
                {
                    // Skip transiently locked / inaccessible entries
                }
            }
            return results;
        }).ConfigureAwait(false);

        if (stats.Count == 0) return;

        bool needCompactRefresh = false;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var tab = ActiveTab;
            if (_recursiveSearchActive || !string.Equals(tab.Path, directoryPath, StringComparison.OrdinalIgnoreCase))
                return;

            if (tab.Catalog.TombstoneCount > IncrementalWatcher.MaxIncrementalNames)
            {
                needCompactRefresh = true;
                return;
            }

            string? selectedName = Canvas.GetSelectedName();
            int savedSelectedIndex = Canvas.GetSelectedIndices() is { Count: > 0 } sel ? sel[0] : -1;
            double scrollOffset = Canvas.ScrollOffset;
            bool changed = false;

            for (int i = 0; i < stats.Count; i++)
            {
                var s = stats[i];
                if (!s.Exists)
                {
                    if (tab.Catalog.RemoveEntry(s.Name.AsSpan()))
                        changed = true;
                }
                else
                {
                    tab.Catalog.UpsertEntry(
                        s.Name.AsSpan(),
                        s.Flags,
                        s.Size,
                        s.ModifiedUtcTicks,
                        s.CreatedUtcTicks,
                        tab.SortSpec,
                        s.Sync);
                    changed = true;
                }
            }

            if (!changed) return;

            tab.Catalog.ApplyFilter(tab.Filter, recompile: false);
            Canvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(directoryPath));

            bool restored = false;
            if (!string.IsNullOrEmpty(selectedName))
            {
                for (int i = 0; i < tab.Catalog.VisibleCount; i++)
                {
                    ref readonly var ve = ref tab.Catalog.GetVisibleEntry(i);
                    if (tab.Catalog.GetNameSpan(in ve).Equals(selectedName.AsSpan(), StringComparison.OrdinalIgnoreCase))
                    {
                        Canvas.SelectIndex(i, ensureVisible: false);
                        restored = true;
                        break;
                    }
                }
            }
            if (!restored && savedSelectedIndex >= 0 && tab.Catalog.VisibleCount > 0)
                Canvas.SelectIndex(Math.Clamp(savedSelectedIndex, 0, tab.Catalog.VisibleCount - 1), ensureVisible: false);
            Canvas.ScrollOffset = scrollOffset;
            UpdateStatusBar();

            if (changed && _dualPaneOpen && ActiveTab.DualCompareActive)
                RefreshDualCompare();

            if (changed && _settings.ShowFolderSizeColumns)
            {
                InvalidateSizeCacheForPath(directoryPath);
                ScheduleWatcherSizeRescan(directoryPath);
            }

            if (_previewPaneOpen && !_secondaryActive)
                UpdatePreviewPane();
            if (QuickPreviewPanel.IsVisible && !_secondaryActive)
                ShowQuickPreviewForCanvas(Canvas, tab);

            if (!_demoMode && Environment.TickCount64 - _lastGitRefreshTick >= 5000)
            {
                _lastGitRefreshTick = Environment.TickCount64;
                _ = RefreshGitBadgesAsync(directoryPath);
            }
        });

        if (needCompactRefresh)
            await RefreshCurrentFolderSilentlyAsync(directoryPath).ConfigureAwait(false);
    }

    private async Task RefreshCurrentFolderSilentlyAsync(string directoryPath)
    {
        if (_silentRefreshInFlight) return;
        long now = Environment.TickCount64;
        if (now - _lastSilentRefreshTick < 1000) return;

        _silentRefreshInFlight = true;
        _lastSilentRefreshTick = now;

        try
        {
            var batches = new List<DirectoryEntryData>();
            var res = await _platform.FileEnumerator.EnumerateDirectoryAsync(directoryPath, batch =>
            {
                lock (batches) batches.AddRange(batch);
            }, CancellationToken.None).ConfigureAwait(false);

            if (!res.Succeeded) return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var tab = ActiveTab;
                if (_recursiveSearchActive || !string.Equals(tab.Path, directoryPath, StringComparison.OrdinalIgnoreCase))
                    return;

                string? selectedName = Canvas.GetSelectedName();
                double scrollOffset = Canvas.ScrollOffset;

                tab.Catalog.Clear();
                foreach (var e in batches)
                    tab.Catalog.Add(e.Name, e.Flags, e.Size, e.ModifiedUtcTicks, e.CreatedUtcTicks, e.Sync);

                tab.Catalog.Sort(tab.SortSpec);
                tab.Catalog.ApplyFilter(tab.Filter, recompile: false);
                Canvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(directoryPath));

                if (!string.IsNullOrEmpty(selectedName))
                {
                    for (int i = 0; i < tab.Catalog.VisibleCount; i++)
                    {
                        ref readonly var ve = ref tab.Catalog.GetVisibleEntry(i);
                        if (tab.Catalog.GetNameSpan(in ve).Equals(selectedName.AsSpan(), StringComparison.OrdinalIgnoreCase))
                        {
                            Canvas.SelectIndex(i, ensureVisible: false);
                            break;
                        }
                    }
                }
                Canvas.ScrollOffset = scrollOffset;
                if (_dualPaneOpen && ActiveTab.DualCompareActive)
                    RefreshDualCompare();
                UpdateStatusBar();

                if (!_demoMode && Environment.TickCount64 - _lastGitRefreshTick >= 5000)
                {
                    _lastGitRefreshTick = Environment.TickCount64;
                    _ = RefreshGitBadgesAsync(directoryPath);
                }
            });
        }
        finally
        {
            _silentRefreshInFlight = false;
        }
    }

    private void ApplyDualPaneLayout()
    {
        bool open = _dualPaneOpen;
        SecondaryPaneBorder.IsVisible = open;
        DualPaneSplitter.IsVisible = open;
        DualPaneHintBar.IsVisible = open;
        PanesHost.ColumnDefinitions = open
            ? new ColumnDefinitions("*,5,*")
            : new ColumnDefinitions("*,0,0");
        SecondaryCanvas.IsDarkTheme = _isDark;
        if (open)
        {
            var sec = _secondaryTab;
            SecondaryCanvas.CancelSlowRename();
            SecondaryCanvas.IsLoading = sec.IsLoading;
            SecondaryCanvas.ErrorMessage = sec.ErrorMessage;
            SecondaryCanvas.CurrentDirectory = sec.Path;
            SecondaryCanvas.GroupBy = sec.GroupBy;
            SecondaryCanvas.Bind(sec.Catalog, sec.SortSpec, _queue.GetPendingMarkersForFolder(sec.Path));
            if (string.IsNullOrEmpty(sec.Path))
                _ = LoadSecondaryAsync(ActiveTab.Path);
            else if (_settings.ShowFolderSizeColumns)
                StartSecondaryIntegratedSizeScan(sec.Path);
        }
        else
        {
            SecondaryCanvas.CancelSlowRename();
            StopSecondaryIntegratedSizeScan();
            SecondaryCanvas.SetFolderSizes(null, 0);
            Canvas.SetCompareStatuses(null);
            SecondaryCanvas.SetCompareStatuses(null);
            DualCompareSummaryPanel.IsVisible = false;
        }
        UpdateActivePaneOutline();
        RefreshDualCompare();
    }

    private void TriggerDualPaneTransfer(TransferKind kind)
    {
        if (!_dualPaneOpen) return;
        var srcCanvas = _secondaryActive ? SecondaryCanvas : Canvas;
        var srcDir = _secondaryActive ? _secondaryTab.Path : ActiveTab.Path;
        var dstDir = _secondaryActive ? ActiveTab.Path : _secondaryTab.Path;
        var names = srcCanvas.GetSelectedNames();
        if (names.Count == 0)
        {
            StatusMessage.Text = kind == TransferKind.Copy
                ? "Select one or more items to copy to the other pane"
                : "Select one or more items to move to the other pane";
            return;
        }
        if (string.IsNullOrWhiteSpace(srcDir) || string.IsNullOrWhiteSpace(dstDir))
            return;
        var paths = names.Select(n => Path.Combine(srcDir, n)).ToList();
        _ = StartTransferAsync(kind, paths, dstDir);
    }

    private void ToggleDualCompare(bool? forceState = null)
    {
        if (!_dualPaneOpen)
        {
            StatusMessage.Text = "Open Dual Pane (F3) to compare folders inline";
            return;
        }
        bool next = forceState ?? !ActiveTab.DualCompareActive;
        ActiveTab.DualCompareActive = next;
        RefreshDualCompare();
    }

    private void CancelDualCompareTask()
    {
        try { _dualCompareCts?.Cancel(); } catch { }
        _dualCompareCts?.Dispose();
        _dualCompareCts = null;
    }

    private void RefreshDualCompare()
    {
        CancelDualCompareTask();
        bool active = _dualPaneOpen && ActiveTab.DualCompareActive;
        if (!active)
        {
            Canvas.SetCompareStatuses(null);
            SecondaryCanvas.SetCompareStatuses(null);
            DualCompareSummaryPanel.IsVisible = false;
            DualCompareButton.Background = Brushes.Transparent;
            DualCompareButton.BorderBrush = Brushes.Transparent;
            return;
        }

        string leftDir = ActiveTab.Path;
        string rightDir = _secondaryTab.Path;
        var leftCat = ActiveTab.Catalog;
        var rightCat = _secondaryTab.Catalog;

        var leftMeta = new Dictionary<string, (bool IsDir, long Size, long ModTicks)>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < leftCat.VisibleCount; i++)
        {
            ref readonly var e = ref leftCat.GetVisibleEntry(i);
            leftMeta[leftCat.GetNameString(in e)] = (e.IsDirectory, e.Size, e.ModifiedUtcTicks);
        }

        var rightMeta = new Dictionary<string, (bool IsDir, long Size, long ModTicks)>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < rightCat.VisibleCount; i++)
        {
            ref readonly var e = ref rightCat.GetVisibleEntry(i);
            rightMeta[rightCat.GetNameString(in e)] = (e.IsDirectory, e.Size, e.ModifiedUtcTicks);
        }

        const long ToleranceTicks = TimeSpan.TicksPerSecond * 2;
        var leftStatuses = new Dictionary<string, CompareRowStatus>(StringComparer.OrdinalIgnoreCase);
        var rightStatuses = new Dictionary<string, CompareRowStatus>(StringComparer.OrdinalIgnoreCase);
        var sameSizeFiles = new List<(string Name, long LeftTicks, long RightTicks)>();
        var matchingDirs = new List<string>();
        int onlyLeft = 0, onlyRight = 0, diffCount = 0;

        foreach (var (name, lm) in leftMeta)
        {
            if (!rightMeta.TryGetValue(name, out var rm))
            {
                leftStatuses[name] = CompareRowStatus.OnlyHere;
                onlyLeft++;
            }
            else if (lm.IsDir && rm.IsDir)
            {
                leftStatuses[name] = CompareRowStatus.Identical;
                rightStatuses[name] = CompareRowStatus.Identical;
                matchingDirs.Add(name);
            }
            else if (lm.IsDir != rm.IsDir || lm.Size != rm.Size || Math.Abs(lm.ModTicks - rm.ModTicks) > ToleranceTicks)
            {
                leftStatuses[name] = lm.ModTicks > rm.ModTicks + ToleranceTicks
                    ? CompareRowStatus.Newer
                    : CompareRowStatus.Different;
                rightStatuses[name] = rm.ModTicks > lm.ModTicks + ToleranceTicks
                    ? CompareRowStatus.Newer
                    : CompareRowStatus.Different;
                diffCount++;
            }
            else
            {
                leftStatuses[name] = CompareRowStatus.Identical;
                rightStatuses[name] = CompareRowStatus.Identical;
                sameSizeFiles.Add((name, lm.ModTicks, rm.ModTicks));
            }
        }

        foreach (var (name, _) in rightMeta)
        {
            if (!leftMeta.ContainsKey(name))
            {
                rightStatuses[name] = CompareRowStatus.OnlyHere;
                onlyRight++;
            }
        }

        ApplyDualCompareUi(leftStatuses, rightStatuses, onlyLeft, onlyRight, diffCount, scanning: sameSizeFiles.Count > 0 || matchingDirs.Count > 0);

        if ((sameSizeFiles.Count == 0 && matchingDirs.Count == 0)
            || string.IsNullOrWhiteSpace(leftDir)
            || string.IsNullOrWhiteSpace(rightDir)
            || !Directory.Exists(leftDir)
            || !Directory.Exists(rightDir))
        {
            ApplyDualCompareUi(leftStatuses, rightStatuses, onlyLeft, onlyRight, diffCount, scanning: false);
            return;
        }

        var cts = new CancellationTokenSource();
        _dualCompareCts = cts;
        var ct = cts.Token;
        bool showHidden = _settings.ShowHidden;
        bool showSystem = _settings.ShowSystemFiles;
        bool showDot = _settings.ShowDotFiles;

        _ = Task.Run(() =>
        {
            int extraDiffs = 0;
            var changedFiles = new List<(string Name, CompareRowStatus Left, CompareRowStatus Right)>();
            var changedDirs = new List<string>();

            foreach (var (name, lt, rt) in sameSizeFiles)
            {
                if (ct.IsCancellationRequested) return;
                string lp = Path.Combine(leftDir, name);
                string rp = Path.Combine(rightDir, name);
                if (!FilesHaveIdenticalBytes(lp, rp, ct))
                {
                    var ls = lt > rt ? CompareRowStatus.Newer : CompareRowStatus.Different;
                    var rs = rt > lt ? CompareRowStatus.Newer : CompareRowStatus.Different;
                    changedFiles.Add((name, ls, rs));
                    extraDiffs++;
                }
            }

            foreach (var dirName in matchingDirs)
            {
                if (ct.IsCancellationRequested) return;
                string lp = Path.Combine(leftDir, dirName);
                string rp = Path.Combine(rightDir, dirName);
                if (SubfoldersDiffer(lp, rp, showHidden, showSystem, showDot, ct))
                {
                    changedDirs.Add(dirName);
                    extraDiffs++;
                }
            }

            if (ct.IsCancellationRequested) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (ct.IsCancellationRequested || !_dualPaneOpen || !ActiveTab.DualCompareActive)
                    return;
                foreach (var (name, ls, rs) in changedFiles)
                {
                    leftStatuses[name] = ls;
                    rightStatuses[name] = rs;
                }
                foreach (var dirName in changedDirs)
                {
                    leftStatuses[dirName] = CompareRowStatus.Different;
                    rightStatuses[dirName] = CompareRowStatus.Different;
                }
                ApplyDualCompareUi(leftStatuses, rightStatuses, onlyLeft, onlyRight, diffCount + extraDiffs, scanning: false);
            });
        }, ct);
    }

    private void ApplyDualCompareUi(
        Dictionary<string, CompareRowStatus> leftStatuses,
        Dictionary<string, CompareRowStatus> rightStatuses,
        int onlyLeft,
        int onlyRight,
        int diffCount,
        bool scanning)
    {
        Canvas.SetCompareStatuses(leftStatuses);
        SecondaryCanvas.SetCompareStatuses(rightStatuses);

        var accentBg = AppDialogs.ResolveThemeBrushForDark("SeAccentBg", _isDark);
        var accent = AppDialogs.ResolveThemeBrushForDark("SeAccent", _isDark);
        DualCompareButton.Background = accentBg;
        DualCompareButton.BorderBrush = accent;
        DualCompareSummaryPanel.IsVisible = true;
        string summary = (onlyLeft == 0 && onlyRight == 0 && diffCount == 0)
            ? (scanning ? "Comparing…" : "Folders match")
            : $"{onlyLeft} only left · {onlyRight} only right · {diffCount} different{(scanning ? " · checking…" : "")}";
        DualCompareSummaryText.Text = summary;
    }

    private static bool FilesHaveIdenticalBytes(string leftPath, string rightPath, CancellationToken ct)
    {
        try
        {
            using var fsL = new FileStream(leftPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, FileOptions.SequentialScan);
            using var fsR = new FileStream(rightPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, FileOptions.SequentialScan);
            if (fsL.Length != fsR.Length) return false;
            byte[] bufL = new byte[65536];
            byte[] bufR = new byte[65536];
            while (true)
            {
                if (ct.IsCancellationRequested) return true;
                int readL = fsL.Read(bufL, 0, bufL.Length);
                int readR = fsR.Read(bufR, 0, bufR.Length);
                if (readL != readR) return false;
                if (readL == 0) return true;
                if (!bufL.AsSpan(0, readL).SequenceEqual(bufR.AsSpan(0, readR)))
                    return false;
            }
        }
        catch
        {
            return true;
        }
    }

    private static bool SubfoldersDiffer(
        string leftDir,
        string rightDir,
        bool showHidden,
        bool showSystem,
        bool showDot,
        CancellationToken ct)
    {
        const long ToleranceTicks = TimeSpan.TicksPerSecond * 2;
        var opts = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        var queue = new Queue<(string L, string R)>();
        queue.Enqueue((leftDir, rightDir));
        int visited = 0;

        while (queue.Count > 0)
        {
            if (ct.IsCancellationRequested) return false;
            if (++visited > 2000) return false; // safety cap for huge trees
            var (curL, curR) = queue.Dequeue();

            Dictionary<string, FileSystemInfo> mapL;
            Dictionary<string, FileSystemInfo> mapR;
            try
            {
                mapL = ReadFilteredChildren(curL, opts, showHidden, showSystem, showDot);
                mapR = ReadFilteredChildren(curR, opts, showHidden, showSystem, showDot);
            }
            catch
            {
                continue;
            }

            if (mapL.Count != mapR.Count) return true;
            foreach (var (name, infoL) in mapL)
            {
                if (!mapR.TryGetValue(name, out var infoR)) return true;
                bool isDirL = infoL is DirectoryInfo;
                bool isDirR = infoR is DirectoryInfo;
                if (isDirL != isDirR) return true;
                if (isDirL)
                {
                    queue.Enqueue((infoL.FullName, infoR.FullName));
                }
                else if (infoL is FileInfo fiL && infoR is FileInfo fiR)
                {
                    if (fiL.Length != fiR.Length) return true;
                    if (Math.Abs(fiL.LastWriteTimeUtc.Ticks - fiR.LastWriteTimeUtc.Ticks) > ToleranceTicks) return true;
                }
            }
        }
        return false;
    }

    private static Dictionary<string, FileSystemInfo> ReadFilteredChildren(
        string dir,
        EnumerationOptions opts,
        bool showHidden,
        bool showSystem,
        bool showDot)
    {
        var result = new Dictionary<string, FileSystemInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", opts))
        {
            var attrs = info.Attributes;
            if (!showSystem && (attrs & FileAttributes.System) != 0) continue;
            if (!showHidden && (attrs & FileAttributes.Hidden) != 0) continue;
            if (!showDot && info.Name.Length > 1 && info.Name[0] == '.') continue;
            result[info.Name] = info;
        }
        return result;
    }

    private void ToggleShowHiddenFiles()
    {
        _settings.ShowHidden = !_settings.ShowHidden;
        foreach (var tab in _tabs)
        {
            tab.Filter.ShowHidden = _settings.ShowHidden;
            tab.Catalog.ApplyFilter(tab.Filter, recompile: false);
            if (tab.SecondaryTab is { } st)
            {
                st.Filter.ShowHidden = _settings.ShowHidden;
                st.Catalog.ApplyFilter(st.Filter, recompile: false);
            }
        }
        Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
        if (_dualPaneOpen)
        {
            SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec, _queue.GetPendingMarkersForFolder(_secondaryTab.Path));
            RefreshDualCompare();
        }
        if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
        StatusMessage.Text = _settings.ShowHidden ? "Hidden files shown (Ctrl+H)" : "Hidden files hidden (Ctrl+H)";
        UpdateStatusBar();
    }

    private void ToggleDualPane()
    {
        _dualPaneOpen = !_dualPaneOpen;
        if (!_dualPaneOpen)
            _secondaryActive = false;
        ApplyDualPaneLayout();
        UpdateToolbarIcons();
        SyncAddressBarToActivePane();
        RenderTabs();
    }

    private void UpdateActivePaneOutline()
    {
        if (!_dualPaneOpen)
        {
            PrimaryPaneBorder.BorderThickness = new Thickness(0);
            PrimaryPaneBorder.BorderBrush = Brushes.Transparent;
            SecondaryPaneBorder.BorderThickness = new Thickness(0);
            SecondaryPaneBorder.BorderBrush = Brushes.Transparent;
            return;
        }

        var accent = AppDialogs.ResolveThemeBrush("SeAccent", this);
        var inactive = AppDialogs.ResolveThemeBrush("SeBorder", this);

        PrimaryPaneBorder.BorderThickness = _secondaryActive ? new Thickness(1) : new Thickness(2);
        PrimaryPaneBorder.BorderBrush = _secondaryActive ? inactive : accent;
        SecondaryPaneBorder.BorderThickness = _secondaryActive ? new Thickness(2) : new Thickness(1);
        SecondaryPaneBorder.BorderBrush = _secondaryActive ? accent : inactive;

        if (_secondaryActive)
        {
            DualCopyLabel.Text = "Copy to left";
            DualMoveLabel.Text = "Move to left";
            DualMoveIcon.Data = Geometry.Parse("M19 12H5M11 6L5 12L11 18");
            ToolTip.SetTip(DualCopyButton, "Copy selected items from right to left pane (Ctrl+C)");
            ToolTip.SetTip(DualMoveButton, "Move selected items from right to left pane (Ctrl+X)");
        }
        else
        {
            DualCopyLabel.Text = "Copy to right";
            DualMoveLabel.Text = "Move to right";
            DualMoveIcon.Data = Geometry.Parse("M5 12H19M13 6L19 12L13 18");
            ToolTip.SetTip(DualCopyButton, "Copy selected items from left to right pane (Ctrl+C)");
            ToolTip.SetTip(DualMoveButton, "Move selected items from left to right pane (Ctrl+X)");
        }
    }

    private async Task LoadSecondaryAsync(string path, NavSlideDirection slide = NavSlideDirection.None, bool pushHistory = true, string? selectFileName = null)
    {
        StopSecondaryIntegratedSizeScan();
        SecondaryCanvas.CancelSlowRename();
        CancelRecursiveSearch(_secondaryTab);
        string norm = AddressBarEngine.NormalizePath(path);
        bool isSameDirectory = !string.IsNullOrEmpty(_secondaryTab.Path)
            && string.Equals(_secondaryTab.Path, norm, StringComparison.OrdinalIgnoreCase);
        double savedScroll = isSameDirectory ? SecondaryCanvas.ScrollOffset : 0;
        string? savedSelectedName = isSameDirectory ? SecondaryCanvas.GetSelectedName() : null;
        int savedSelectedIndex = isSameDirectory && SecondaryCanvas.GetSelectedIndices() is { Count: > 0 } sel ? sel[0] : -1;

        if (!isSameDirectory && !string.IsNullOrEmpty(_secondaryTab.Path))
        {
            int curSel = SecondaryCanvas.GetSelectedIndices() is { Count: > 0 } s2 ? s2[0] : -1;
            _secondaryTab.ScrollMemory[_secondaryTab.Path] = (SecondaryCanvas.ScrollOffset, SecondaryCanvas.GetSelectedName(), curSel);
            if (pushHistory)
            {
                _secondaryTab.BackStack.Add(_secondaryTab.Path);
                _secondaryTab.ForwardStack.Clear();
            }
        }

        _secondaryTab.Path = norm;
        _secondaryTab.Title = GetTabTitle(norm);
        SecondaryCanvas.CurrentDirectory = norm;
        _secondaryTab.IsLoading = !isSameDirectory;
        _secondaryTab.ErrorMessage = null;
        if (_dualPaneOpen)
        {
            if (_secondaryActive)
            {
                SetAddressTextProgrammatically(norm);
                RenderBreadcrumbs(norm);
                UpdateWindowTitle(norm);
            }
            RenderTabs();
        }
        if (!isSameDirectory)
        {
            _thumbnails?.ClearOwner(SecondaryCanvas);
            _secondaryTab.Catalog.Clear();
            SecondaryCanvas.ScrollOffset = 0;
            Dispatcher.UIThread.Post(() =>
            {
                SecondaryCanvas.IsLoading = true;
                SecondaryCanvas.ErrorMessage = null;
                SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec, _queue.GetPendingMarkersForFolder(norm));
            });
        }
        var batches = new List<DirectoryEntryData>();
        var res = await _platform.FileEnumerator.EnumerateDirectoryAsync(norm, b => { lock (batches) batches.AddRange(b); }, CancellationToken.None).ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _secondaryTab.IsLoading = false;
            SecondaryCanvas.IsLoading = false;
            if (!res.Succeeded)
            {
                _secondaryTab.ErrorMessage = res.ErrorMessage ?? "Failed to open folder.";
                SecondaryCanvas.ErrorMessage = _secondaryTab.ErrorMessage;
                SecondaryCanvas.SetFolderSizes(null, 0);
                SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec, _queue.GetPendingMarkersForFolder(norm));
                if (res.TimedOut) MarkDriveOfflineForPath(norm);
                return;
            }
            _secondaryTab.ErrorMessage = null;
            SecondaryCanvas.ErrorMessage = null;
            if (isSameDirectory)
                _secondaryTab.Catalog.Clear();
            foreach (var e in batches)
                _secondaryTab.Catalog.Add(e.Name, e.Flags, e.Size, e.ModifiedUtcTicks, e.CreatedUtcTicks, e.Sync);
            _secondaryTab.Catalog.Sort(_secondaryTab.SortSpec);
            _secondaryTab.Catalog.ApplyFilter(_secondaryTab.Filter, recompile: true);
            SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec, _queue.GetPendingMarkersForFolder(norm));
            if (!string.IsNullOrEmpty(selectFileName))
            {
                if (!isSameDirectory && _secondaryTab.ScrollMemory.TryGetValue(norm, out var memScroll))
                    SecondaryCanvas.ScrollOffset = memScroll.ScrollOffset;
                for (int i = 0; i < _secondaryTab.Catalog.VisibleCount; i++)
                {
                    ref readonly var ve = ref _secondaryTab.Catalog.GetVisibleEntry(i);
                    if (_secondaryTab.Catalog.GetNameSpan(in ve).Equals(selectFileName.AsSpan(), StringComparison.OrdinalIgnoreCase))
                    {
                        SecondaryCanvas.SelectIndex(i, ensureVisible: true);
                        break;
                    }
                }
            }
            else if (isSameDirectory || _secondaryTab.ScrollMemory.TryGetValue(norm, out _))
            {
                var restoreScroll = savedScroll;
                var restoreName = savedSelectedName;
                var restoreIdx = savedSelectedIndex;
                if (!isSameDirectory && _secondaryTab.ScrollMemory.TryGetValue(norm, out var mem))
                {
                    restoreScroll = mem.ScrollOffset;
                    restoreName = mem.SelectedName;
                    restoreIdx = mem.SelectedIndex;
                }
                bool restored = false;
                if (!string.IsNullOrEmpty(restoreName))
                {
                    for (int i = 0; i < _secondaryTab.Catalog.VisibleCount; i++)
                    {
                        ref readonly var ve = ref _secondaryTab.Catalog.GetVisibleEntry(i);
                        if (_secondaryTab.Catalog.GetNameSpan(in ve).Equals(restoreName.AsSpan(), StringComparison.OrdinalIgnoreCase))
                        {
                            SecondaryCanvas.SelectIndex(i, ensureVisible: false);
                            restored = true;
                            break;
                        }
                    }
                }
                if (!restored && restoreIdx >= 0 && _secondaryTab.Catalog.VisibleCount > 0)
                    SecondaryCanvas.SelectIndex(Math.Clamp(restoreIdx, 0, _secondaryTab.Catalog.VisibleCount - 1), ensureVisible: false);
                SecondaryCanvas.ScrollOffset = restoreScroll;
            }
            StartSecondaryIntegratedSizeScan(norm);
            PlayNavigationSlide(SecondaryCanvas, isSecondary: true, slide);
            if (_dualPaneOpen && ActiveTab.DualCompareActive)
                RefreshDualCompare();
            NotifyDrivePathAccessible(norm);
            if (_settings.SidebarFolderTree && _secondaryActive) RenderDrives();
            if (_secondaryActive) UpdateToolbarIcons();
        });
    }

    private async Task OpenSettingsAsync()
    {
        bool prevShowHidden = _settings.ShowHidden;
        bool prevShowSystem = _settings.ShowSystemFiles;
        bool prevShowDot = _settings.ShowDotFiles;

        _previewPlugins ??= new PreviewPluginHost(_videoPreview);
        if (await AppDialogs.ShowSettingsDialogAsync(
                this,
                _settings,
                getThumbSummary: () =>
                {
                    var grid = _thumbnails?.GetDiskCacheStats() ?? (0, 0L);
                    var vid = _videoPreview.GetDiskCacheStats();
                    string? root = null;
                    if (!string.IsNullOrWhiteSpace(_thumbnails?.DiskCacheDirectory))
                        root = Directory.GetParent(_thumbnails.DiskCacheDirectory)?.FullName;
                    if (string.IsNullOrWhiteSpace(root) && !string.IsNullOrWhiteSpace(_videoPreview.DiskCacheDirectory))
                        root = Directory.GetParent(_videoPreview.DiskCacheDirectory)?.FullName;
                    return new ThumbnailCacheSummary(
                        GridFiles: grid.FileCount,
                        GridBytes: grid.TotalBytes,
                        VideoPreviewFiles: vid.FileCount,
                        VideoPreviewBytes: vid.TotalBytes,
                        MaxDiskBytes: _thumbnails?.CurrentMaxDiskCacheBytes ?? ThumbnailService.MaxDiskCacheBytes,
                        MaxDiskAgeDays: ThumbnailService.MaxDiskCacheAgeDays,
                        CacheRootPath: root);
                },
                clearThumbCacheAsync: async () =>
                {
                    await Task.Run(() =>
                    {
                        _thumbnails?.ClearCache();
                        _videoPreview.ClearCache();
                    });
                    Canvas.InvalidateVisual();
                    SecondaryCanvas.InvalidateVisual();
                    StatusMessage.Text = "Thumbnail cache cleared.";
                },
                openCacheFolder: dir =>
                {
                    try
                    {
                        Directory.CreateDirectory(dir);
                        AddTab(dir, navigate: true);
                    }
                    catch { }
                },
                previewPlugins: _previewPlugins))
        {
            if (_previewPaneOpen) UpdatePreviewPane();
            _queue.QueueFileOps = _settings.QueueFileOps;
            foreach (var tab in _tabs)
            {
                tab.Filter.ShowHidden = _settings.ShowHidden;
                tab.Filter.ShowSystem = _settings.ShowSystemFiles;
                tab.Filter.ShowDotFiles = _settings.ShowDotFiles;
                if (!ReferenceEquals(tab, ActiveTab))
                    tab.Catalog.ApplyFilter(tab.Filter, recompile: false);
            }
            _secondaryTab.Filter.ShowHidden = _settings.ShowHidden;
            _secondaryTab.Filter.ShowSystem = _settings.ShowSystemFiles;
            _secondaryTab.Filter.ShowDotFiles = _settings.ShowDotFiles;
            _secondaryTab.Catalog.ApplyFilter(_secondaryTab.Filter, recompile: false);
            if (_dualPaneOpen)
                SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec, _queue.GetPendingMarkersForFolder(_secondaryTab.Path));

            Canvas.ShowFolderSizeColumns = _settings.ShowFolderSizeColumns;
            SecondaryCanvas.ShowFolderSizeColumns = _settings.ShowFolderSizeColumns;
            Canvas.PlainDragMode = _settings.PlainDrag;
            SecondaryCanvas.PlainDragMode = _settings.PlainDrag;
            Canvas.SpringLoadedFoldersEnabled = _settings.SpringLoadedFolders;
            SecondaryCanvas.SpringLoadedFoldersEnabled = _settings.SpringLoadedFolders;
            _thumbnails?.SetMaxDiskCacheBytes(Math.Clamp(_settings.ThumbnailCacheSizeMb, 64, 65536) * 1024L * 1024L);
            App.ApplyTheme(_settings.Theme);
            SyncThemeVisuals();
            ApplyFilter();

            bool visibilityChanged = _settings.ShowHidden != prevShowHidden
                || _settings.ShowSystemFiles != prevShowSystem
                || _settings.ShowDotFiles != prevShowDot;
            if (visibilityChanged)
            {
                _treeChildrenCache.Clear();
                _ = RefreshExpandedTreeNodesAsync();
            }
            BuildQuickAccess();
            RenderExtraPlaces();
            RenderDrives();
            SyncTrayIcon();
            StartIntegratedSizeScan(ActiveTab.Path);
            StartSecondaryIntegratedSizeScan(_secondaryTab.Path);
            if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
            StatusMessage.Text = "Settings saved.";
        }
    }

    private void ToggleStatusCenter(bool? forceState = null)
    {
        bool next = forceState ?? !StatusCenterPanel.IsVisible;
        if (StatusCenterPanel.IsVisible == next && forceState is not null)
            return;

        StatusCenterSplitter.IsVisible = next;
        StatusCenterPanel.IsVisible = next;
        var col3 = WorkspaceGrid.ColumnDefinitions[3];
        var col4 = WorkspaceGrid.ColumnDefinitions[4];
        if (next)
        {
            col3.Width = new GridLength(5, GridUnitType.Pixel);
            col4.MinWidth = 260;
            col4.MaxWidth = 560;
            col4.Width = new GridLength(360, GridUnitType.Pixel);
            StartStatusCenterTimer();
            RenderStatusCenter();
        }
        else
        {
            StopStatusCenterTimer();
            col3.Width = new GridLength(0, GridUnitType.Pixel);
            col4.MinWidth = 0;
            col4.MaxWidth = double.PositiveInfinity;
            col4.Width = new GridLength(0, GridUnitType.Pixel);
        }
    }

    private void StartStatusCenterTimer()
    {
        _statusCenterTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _statusCenterTimer.Tick -= OnStatusCenterTimerTick;
        _statusCenterTimer.Tick += OnStatusCenterTimerTick;
        _statusCenterTimer.Start();
    }

    private void StopStatusCenterTimer()
    {
        _statusCenterTimer?.Stop();
    }

    private void OnStatusCenterTimerTick(object? sender, EventArgs e)
    {
        if (!StatusCenterPanel.IsVisible)
        {
            StopStatusCenterTimer();
            return;
        }
        if (_queue.RunningCount == 0 || _queueDragInFlight)
            return;

        string sig = BuildStatusCenterSignature();
        if (sig != _lastStatusSignature)
        {
            RenderStatusCenter();
            return;
        }

        // Update running/queued cards in place so hovering icons/tooltips never flickers
        for (int i = 0; i < _queue.Operations.Count; i++)
        {
            var op = _queue.Operations[i];
            if (!_statusCardRefs.TryGetValue(op.Id, out var refs))
                continue;

            if (op.Phase == OpPhase.Running)
            {
                refs.PhaseText.Text = BuildRunningSummary(op);
                bool hasFile = !string.IsNullOrEmpty(op.CurrentItem);
                bool showFileProgress = hasFile
                    && op.CurrentFileBytesTotal > 0
                    && op.CurrentFileElapsedMs >= 1000;
                refs.FileText.IsVisible = hasFile;
                if (hasFile)
                {
                    refs.FileText.Text = FormatCurrentFileText(op, showFileProgress);
                    ToolTip.SetTip(refs.FileText, op.CurrentItem);
                }
                refs.FileProgress.IsVisible = showFileProgress;
                if (showFileProgress)
                {
                    refs.FileProgress.Maximum = Math.Max(1, op.CurrentFileBytesTotal);
                    refs.FileProgress.Value = Math.Clamp(op.CurrentFileBytesDone, 0, Math.Max(1, op.CurrentFileBytesTotal));
                }
                bool hasTotal = op.BytesTotal > 0;
                refs.Progress.IsVisible = hasTotal;
                if (hasTotal)
                {
                    refs.Progress.Maximum = Math.Max(1, op.BytesTotal);
                    refs.Progress.Value = Math.Clamp(op.BytesDone, 0, Math.Max(1, op.BytesTotal));
                }
            }
            else if (op.Phase == OpPhase.Queued)
            {
                refs.PhaseText.Text = BuildQueuedSummary(op);
            }
        }
    }

    private readonly object _volumeFreeSpaceLock = new();
    private readonly Dictionary<string, (long FreeBytes, long TickMs)> _volumeFreeSpaceCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _volumeFreeSpaceFetching = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ulong> _activeCardOrder = [];
    private readonly Dictionary<ulong, Border> _activeCardElements = new();
    private readonly HashSet<ulong> _selectedQueuedIds = [];
    private ulong _lastSelectedQueuedId;
    private DispatcherTimer? _cardShiftAnimTimer;

    private readonly record struct DiskSpaceWarning(string VolumeRoot, long OverflowBytes, long NeededBytes, long ProjectedFreeBefore);

    private bool TryGetCachedVolumeFreeSpace(string path, out string root, out long freeBytes)
    {
        root = "";
        freeBytes = 0;
        if (string.IsNullOrWhiteSpace(path)) return false;

        try
        {
            root = Path.GetPathRoot(path) ?? "";
        }
        catch
        {
            return false;
        }
        if (string.IsNullOrWhiteSpace(root)) return false;

        long now = Environment.TickCount64;
        bool hasCached;
        bool needsRefresh;
        lock (_volumeFreeSpaceLock)
        {
            hasCached = _volumeFreeSpaceCache.TryGetValue(root, out var entry);
            if (hasCached) freeBytes = entry.FreeBytes;
            needsRefresh = (!hasCached || now - entry.TickMs > 5000) && _volumeFreeSpaceFetching.Add(root);
        }

        if (needsRefresh)
        {
            string rootCopy = root;
            _ = Task.Run(() =>
            {
                try
                {
                    var di = new DriveInfo(rootCopy);
                    long avail = di.AvailableFreeSpace;
                    lock (_volumeFreeSpaceLock)
                    {
                        _volumeFreeSpaceCache[rootCopy] = (avail, Environment.TickCount64);
                        _volumeFreeSpaceFetching.Remove(rootCopy);
                    }
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (StatusCenterPanel.IsVisible && !_queueDragInFlight && BuildStatusCenterSignature() != _lastStatusSignature)
                            RenderStatusCenter();
                    });
                }
                catch
                {
                    lock (_volumeFreeSpaceLock)
                        _volumeFreeSpaceFetching.Remove(rootCopy);
                }
            });
        }

        return hasCached;
    }

    private List<(TrackedOperation Op, int QueueNumber)> GetOrderedStatusOperations()
    {
        var activeById = new Dictionary<ulong, TrackedOperation>();
        for (int i = 0; i < _queue.Operations.Count; i++)
        {
            var op = _queue.Operations[i];
            if (op.Phase is OpPhase.Running or OpPhase.Queued)
                activeById[op.Id] = op;
        }

        _activeCardOrder.RemoveAll(id => !activeById.ContainsKey(id));

        for (int i = 0; i < _queue.Operations.Count; i++)
        {
            var op = _queue.Operations[i];
            if (op.Phase == OpPhase.Running && !_activeCardOrder.Contains(op.Id))
                _activeCardOrder.Add(op.Id);
        }

        foreach (var qid in _queue.GetQueuedOrder())
        {
            if (activeById.ContainsKey(qid) && !_activeCardOrder.Contains(qid))
                _activeCardOrder.Add(qid);
        }

        var ordered = new List<(TrackedOperation Op, int QueueNumber)>(_queue.Operations.Count);
        int qNum = 1;
        for (int i = 0; i < _activeCardOrder.Count; i++)
        {
            if (activeById.TryGetValue(_activeCardOrder[i], out var aop))
                ordered.Add((aop, qNum++));
        }

        for (int i = _queue.Operations.Count - 1; i >= 0; i--)
        {
            var fop = _queue.Operations[i];
            if (IsFailedRetryOperation(fop))
                ordered.Add((fop, 0));
        }

        for (int i = _queue.Operations.Count - 1; i >= 0; i--)
        {
            var fop = _queue.Operations[i];
            if (fop.Phase is not (OpPhase.Running or OpPhase.Queued) && !IsFailedRetryOperation(fop))
                ordered.Add((fop, 0));
        }
        return ordered;
    }

    private static bool IsFailedRetryOperation(TrackedOperation op) =>
        op.Phase is not (OpPhase.Running or OpPhase.Queued)
        && (op.Phase == OpPhase.Failed || op.FailedItems.Count > 0 || op.RequiresElevation || op.LockingProcesses.Count > 0);

    private void MoveActiveCardOrder(ulong movedId, ulong targetId)
    {
        int fromIdx = _activeCardOrder.IndexOf(movedId);
        int toIdx = _activeCardOrder.IndexOf(targetId);
        if (fromIdx < 0 || toIdx < 0 || fromIdx == toIdx) return;
        _activeCardOrder.RemoveAt(fromIdx);
        _activeCardOrder.Insert(toIdx, movedId);
    }

    private void AnimateActiveCardsFromPreviousPositions(Dictionary<ulong, double> prevYByOpId)
    {
        if (prevYByOpId.Count == 0 || _activeCardElements.Count == 0)
            return;

        var animItems = new List<(Border Card, TranslateTransform Transform, double StartY)>();
        foreach (var kv in _activeCardElements)
        {
            if (!prevYByOpId.TryGetValue(kv.Key, out double prevY))
                continue;
            double newY = kv.Value.Bounds.Y;
            double dy = prevY - newY;
            if (Math.Abs(dy) <= 1.0)
                continue;
            if (kv.Value.RenderTransform is not TranslateTransform tt)
            {
                tt = new TranslateTransform();
                kv.Value.RenderTransform = tt;
            }
            tt.Y = dy;
            animItems.Add((kv.Value, tt, dy));
        }

        if (animItems.Count == 0)
            return;

        _cardShiftAnimTimer?.Stop();
        const double durationMs = 200.0;
        long startTick = Environment.TickCount64;
        _cardShiftAnimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _cardShiftAnimTimer.Tick += (_, _) =>
        {
            double t = Math.Clamp((Environment.TickCount64 - startTick) / durationMs, 0.0, 1.0);
            double ease = 1.0 - Math.Pow(1.0 - t, 3.0);
            double inv = 1.0 - ease;
            for (int i = 0; i < animItems.Count; i++)
                animItems[i].Transform.Y = animItems[i].StartY * inv;
            if (t >= 1.0)
            {
                for (int i = 0; i < animItems.Count; i++)
                    animItems[i].Transform.Y = 0;
                _cardShiftAnimTimer?.Stop();
                _cardShiftAnimTimer = null;
            }
        };
        _cardShiftAnimTimer.Start();
    }

    private Dictionary<ulong, DiskSpaceWarning> ComputeDiskSpaceWarnings(IReadOnlyList<(TrackedOperation Op, int QueueNumber)> ordered)
    {
        var warnings = new Dictionary<ulong, DiskSpaceWarning>();
        var projectedFree = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < ordered.Count; i++)
        {
            var op = ordered[i].Op;
            if (op.Phase is not (OpPhase.Running or OpPhase.Queued))
                continue;

            long remaining = Math.Max(0, op.BytesTotal - (op.Phase == OpPhase.Running ? op.BytesDone : 0));
            if (remaining <= 0)
                continue;

            if (op.Kind == OpKind.Copy)
            {
                if (!string.IsNullOrEmpty(op.DestinationDirectory)
                    && TryGetCachedVolumeFreeSpace(op.DestinationDirectory, out string dstRoot, out long dstFree))
                {
                    if (!projectedFree.TryGetValue(dstRoot, out long before))
                        before = dstFree;
                    long after = before - remaining;
                    projectedFree[dstRoot] = after;
                    if (after < 0)
                        warnings[op.Id] = new DiskSpaceWarning(dstRoot, -after, remaining, before);
                }
            }
            else if (op.Kind == OpKind.Move)
            {
                if (!string.IsNullOrEmpty(op.DestinationDirectory)
                    && TryGetCachedVolumeFreeSpace(op.DestinationDirectory, out string dstRoot, out long dstFree))
                {
                    bool allSameVolumeAsDst = op.Sources.Count > 0;
                    string? singleSrcRoot = null;
                    for (int s = 0; s < op.Sources.Count; s++)
                    {
                        string? sr = null;
                        try { sr = Path.GetPathRoot(op.Sources[s]); } catch { }
                        if (string.IsNullOrEmpty(sr) || !string.Equals(sr, dstRoot, StringComparison.OrdinalIgnoreCase))
                            allSameVolumeAsDst = false;
                        if (s == 0) singleSrcRoot = sr;
                        else if (!string.Equals(singleSrcRoot, sr, StringComparison.OrdinalIgnoreCase)) singleSrcRoot = null;
                    }

                    if (!allSameVolumeAsDst)
                    {
                        if (!projectedFree.TryGetValue(dstRoot, out long before))
                            before = dstFree;
                        long after = before - remaining;
                        projectedFree[dstRoot] = after;
                        if (after < 0)
                            warnings[op.Id] = new DiskSpaceWarning(dstRoot, -after, remaining, before);

                        if (!string.IsNullOrEmpty(singleSrcRoot)
                            && !string.Equals(singleSrcRoot, dstRoot, StringComparison.OrdinalIgnoreCase)
                            && TryGetCachedVolumeFreeSpace(op.Sources[0], out string srcRoot, out long srcFree))
                        {
                            if (!projectedFree.TryGetValue(srcRoot, out long srcBefore))
                                srcBefore = srcFree;
                            projectedFree[srcRoot] = srcBefore + remaining;
                        }
                    }
                }
            }
            else if (op.Kind == OpKind.Delete && op.IsPermanentDelete && op.Sources.Count > 0)
            {
                if (TryGetCachedVolumeFreeSpace(op.Sources[0], out string srcRoot, out long srcFree))
                {
                    if (!projectedFree.TryGetValue(srcRoot, out long before))
                        before = srcFree;
                    projectedFree[srcRoot] = before + remaining;
                }
            }
        }

        return warnings;
    }

    private void DetectLocksForFailedOperation(TrackedOperation op)
    {
        if (!OperatingSystem.IsWindows() || op.RequiresElevation)
            return;
        if (op.Kind is not (OpKind.Delete or OpKind.Move or OpKind.Copy))
            return;

        var failedSnapshot = op.FailedItems.ToArray();
        var sourcesSnapshot = op.Sources.ToArray();
        _ = Task.Run(() =>
        {
            var locks = FileLockDetector.FindLockingProcesses(failedSnapshot, sourcesSnapshot);
            if (locks.Count == 0) return;

            op.LockingProcesses = locks;
            string names = string.Join(", ", locks.Select(l => $"{l.AppName} (PID {l.Pid})"));
            op.AddLog($"Detected locking process(es): {names}");

            Dispatcher.UIThread.Post(() =>
            {
                _statusFailedCollapsed = false;
                if (!StatusCenterPanel.IsVisible)
                    ToggleStatusCenter(forceState: true);
                else
                    RenderStatusCenter();
                StatusMessage.Text = $"File locked by {locks[0].AppName} (PID {locks[0].Pid}) — use Task list to kill & retry";
                UpdateStatusBar();
            });
        });
    }

    private string BuildStatusCenterSignature()
    {
        var sb = new System.Text.StringBuilder(128);
        for (int i = 0; i < _queue.Operations.Count; i++)
        {
            var op = _queue.Operations[i];
            sb.Append(op.Id).Append(':').Append((int)op.Phase).Append(':').Append(op.Paused ? 1 : 0).Append(':').Append(op.ReadOnlyCount).Append(':').Append(op.IsPermanentDelete ? 1 : 0).Append(':').Append(op.LockingProcesses.Count).Append(';');
        }
        foreach (var qid in _queue.GetQueuedOrder())
            sb.Append(qid).Append(',');
        sb.Append(_statusFailedCollapsed ? 'c' : 'e');
        sb.Append(_statusFinishedCollapsed ? 'C' : 'E');
        sb.Append(_isDark ? 'D' : 'L');
        var ordered = GetOrderedStatusOperations();
        var diskWarnings = ComputeDiskSpaceWarnings(ordered);
        foreach (var kv in diskWarnings)
            sb.Append('|').Append(kv.Key).Append(':').Append(kv.Value.VolumeRoot);
        return sb.ToString();
    }

    private void RunSelectedQueuedOperations()
    {
        if (_selectedQueuedIds.Count == 0) return;
        var ordered = GetOrderedStatusOperations();
        foreach (var (op, _) in ordered)
        {
            if (op.Phase == OpPhase.Queued && _selectedQueuedIds.Contains(op.Id))
            {
                op.Paused = false;
                _queue.RunNow(op.Id);
            }
        }
        _selectedQueuedIds.Clear();
        _lastSelectedQueuedId = 0;
        SaveQueueStateToDisk();
        RenderStatusCenter();
        UpdateStatusBar();
    }

    private void CancelSelectedQueuedOperations()
    {
        if (_selectedQueuedIds.Count == 0) return;
        var toCancel = _selectedQueuedIds.ToArray();
        _selectedQueuedIds.Clear();
        _lastSelectedQueuedId = 0;
        foreach (var id in toCancel)
            _queue.Cancel(id);
        SaveQueueStateToDisk();
        RenderStatusCenter();
        UpdateStatusBar();
    }

    private void UpdateSelectedQueueActionsUi()
    {
        int count = _selectedQueuedIds.Count;
        SelectedQueueActionsPanel.IsVisible = count > 1;
        if (count > 1)
        {
            ToolTip.SetTip(RunSelectedQueueButton, $"Run {count} selected tasks");
            ToolTip.SetTip(CancelSelectedQueueButton, $"Cancel {count} selected tasks");
        }
    }

    private void RenderStatusCenter()
    {
        _selectedQueuedIds.RemoveWhere(id =>
        {
            var op = _queue.Operations.FirstOrDefault(o => o.Id == id);
            return op is null || op.Phase != OpPhase.Queued;
        });
        UpdateSelectedQueueActionsUi();

        var prevYByOpId = new Dictionary<ulong, double>(_activeCardElements.Count);
        foreach (var kv in _activeCardElements)
            prevYByOpId[kv.Key] = kv.Value.Bounds.Y;
        bool hadActiveCards = prevYByOpId.Count > 0;

        _lastStatusSignature = BuildStatusCenterSignature();
        _statusCardRefs.Clear();
        _activeCardElements.Clear();
        StatusCenterList.Children.Clear();
        StartQueueButton.IsVisible = _queue.RunningCount == 0 && _queue.QueuedCount > 0;
        if (_queue.Operations.Count == 0)
        {
            StatusCenterList.Children.Add(new TextBlock { Text = "No operations yet.", Opacity = 0.65, FontSize = 12.5 });
            return;
        }

        // Order: #1 Running items first, then Queued items in FIFO order (#2, #3, ...), then Finished (newest first)
        var ordered = GetOrderedStatusOperations();
        var diskWarnings = ComputeDiskSpaceWarnings(ordered);

        var accentBrush = AppDialogs.ResolveThemeBrushForDark("SeAccent", _isDark);
        var borderBrush = AppDialogs.ResolveThemeBrushForDark("SeBorder", _isDark);
        var surface2Brush = AppDialogs.ResolveThemeBrushForDark("SeSurface2", _isDark);
        var textBrush = AppDialogs.ResolveThemeBrushForDark("SeText", _isDark);
        var mutedBrush = AppDialogs.ResolveThemeBrushForDark("SeMuted", _isDark);

        int failedRetryCount = 0;
        int finishedCount = 0;
        for (int i = 0; i < ordered.Count; i++)
        {
            var itemOp = ordered[i].Op;
            if (IsFailedRetryOperation(itemOp))
                failedRetryCount++;
            else if (itemOp.Phase is not (OpPhase.Running or OpPhase.Queued))
                finishedCount++;
        }

        var queuedCardEntries = new List<(ulong Id, Border Card, TranslateTransform Transform)>();
        bool addedFailedHeader = false;
        bool addedFinishedHeader = false;
        foreach (var (op, queueNum) in ordered)
        {
            ulong opId = op.Id;
            bool isRunning = op.Phase == OpPhase.Running;
            bool isQueued = op.Phase == OpPhase.Queued;
            bool isFailedRetry = IsFailedRetryOperation(op);

            if (isFailedRetry)
            {
                if (!addedFailedHeader)
                {
                    addedFailedHeader = true;
                    string label = failedRetryCount == 1 ? "1 task" : $"{failedRetryCount} tasks";
                    var failHdrRow = new Grid
                    {
                        ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                        Margin = new Thickness(0, 6, 0, 2)
                    };
                    var failHdrBtn = new Button
                    {
                        Classes = { "icon-btn" },
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        Padding = new Thickness(4, 4),
                        CornerRadius = new CornerRadius(5),
                        Background = Brushes.Transparent,
                        Content = new TextBlock
                        {
                            Text = $"{(_statusFailedCollapsed ? "▸" : "▾")} Failed / retry ({label})",
                            FontSize = 11.2,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = new SolidColorBrush(Color.Parse(_isDark ? "#FCA5A5" : "#DC2626"))
                        }
                    };
                    failHdrBtn.Click += (_, _) =>
                    {
                        _statusFailedCollapsed = !_statusFailedCollapsed;
                        RenderStatusCenter();
                    };
                    failHdrRow.Children.Add(failHdrBtn);

                    var clearFailedBtn = new Button
                    {
                        Classes = { "icon-btn" },
                        Width = 24,
                        Height = 24,
                        Padding = new Thickness(0),
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        CornerRadius = new CornerRadius(5),
                        Content = LucideIcon.Create(LucideIcon.Trash, 13, new SolidColorBrush(Color.Parse(_isDark ? "#FCA5A5" : "#DC2626")), 1.9)
                    };
                    ToolTip.SetTip(clearFailedBtn, "Clear all failed tasks");
                    clearFailedBtn.Click += (_, _) =>
                    {
                        var idsToRemove = new List<ulong>();
                        for (int i = 0; i < _queue.Operations.Count; i++)
                        {
                            var candidate = _queue.Operations[i];
                            if (IsFailedRetryOperation(candidate))
                                idsToRemove.Add(candidate.Id);
                        }
                        foreach (ulong id in idsToRemove)
                            _queue.Remove(id);
                        RenderStatusCenter();
                        UpdateStatusBar();
                        Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
                    };
                    Grid.SetColumn(clearFailedBtn, 1);
                    failHdrRow.Children.Add(clearFailedBtn);

                    StatusCenterList.Children.Add(failHdrRow);
                }

                if (_statusFailedCollapsed)
                    continue;
            }
            else if (!isRunning && !isQueued)
            {
                if (!addedFinishedHeader)
                {
                    addedFinishedHeader = true;
                    string label = finishedCount == 1 ? "1 task" : $"{finishedCount} tasks";
                    var hdrRow = new Grid
                    {
                        ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                        Margin = new Thickness(0, 6, 0, 2)
                    };
                    var hdrBtn = new Button
                    {
                        Classes = { "icon-btn" },
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        Padding = new Thickness(4, 4),
                        CornerRadius = new CornerRadius(5),
                        Background = Brushes.Transparent,
                        Content = new TextBlock
                        {
                            Text = $"{(_statusFinishedCollapsed ? "▸" : "▾")} Finished ({label})",
                            FontSize = 11.2,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = mutedBrush
                        }
                    };
                    hdrBtn.Click += (_, _) =>
                    {
                        _statusFinishedCollapsed = !_statusFinishedCollapsed;
                        RenderStatusCenter();
                    };
                    hdrRow.Children.Add(hdrBtn);

                    var clearAllBtn = new Button
                    {
                        Classes = { "icon-btn" },
                        Width = 24,
                        Height = 24,
                        Padding = new Thickness(0),
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        CornerRadius = new CornerRadius(5),
                        Content = LucideIcon.Create(LucideIcon.Trash, 13, mutedBrush, 1.9)
                    };
                    ToolTip.SetTip(clearAllBtn, "Clear all finished tasks");
                    clearAllBtn.Click += (_, _) =>
                    {
                        _queue.ClearFinished();
                        RenderStatusCenter();
                        UpdateStatusBar();
                        Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
                    };
                    Grid.SetColumn(clearAllBtn, 1);
                    hdrRow.Children.Add(clearAllBtn);

                    StatusCenterList.Children.Add(hdrRow);
                }

                if (_statusFinishedCollapsed)
                    continue;
            }

            string phaseText = op.Phase switch
            {
                OpPhase.Queued => BuildQueuedSummary(op),
                OpPhase.Running => BuildRunningSummary(op),
                OpPhase.Done => "Completed",
                OpPhase.Cancelled => "Cancelled",
                OpPhase.Failed => op.ErrorMessage ?? "Failed",
                _ => op.Phase.ToString()
            };

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };

            // Info / Details popup button
            var infoBtn = new Button
            {
                Classes = { "icon-btn" },
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(5),
                Content = LucideIcon.Create(LucideIcon.Info, 14, textBrush, 2.0)
            };
            ToolTip.SetTip(infoBtn, "Job details");
            infoBtn.Click += async (_, _) => await ShowOperationDetailsDialogAsync(op, queueNum);
            actions.Children.Add(infoBtn);

            // Pause / Resume icon button
            if (isRunning || isQueued)
            {
                var pauseBtn = new Button
                {
                    Classes = { "icon-btn" },
                    Width = 24,
                    Height = 24,
                    Padding = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    CornerRadius = new CornerRadius(5),
                    Content = LucideIcon.Create(op.Paused ? LucideIcon.Resume : LucideIcon.Pause, 13, op.Paused ? accentBrush : textBrush, 2.0)
                };
                ToolTip.SetTip(pauseBtn, op.Paused ? "Resume" : "Pause");
                pauseBtn.Click += (_, _) =>
                {
                    op.Paused = !op.Paused;
                    if (op.Paused) op.BytesPerSecond = 0;
                    if (op.IsElevated && OperatingSystem.IsWindows())
                        _ = _adminWorker.SetPausedAsync(op.Id, op.Paused);
                    RenderStatusCenter();
                    UpdateStatusBar();
                };
                actions.Children.Add(pauseBtn);
            }

            // Re-queue icon button: send a Running/paused job back to queue, or re-run a finished Copy/Move/Delete job
            bool canRequeueRunning = isRunning && op.Sources.Count > 0
                && ((op.Kind is OpKind.Copy or OpKind.Move && !string.IsNullOrEmpty(op.DestinationDirectory)) || op.Kind == OpKind.Delete);
            bool canRequeueFinished = !isRunning && !isQueued && op.Sources.Count > 0
                && ((op.Kind is OpKind.Copy or OpKind.Move && !string.IsNullOrEmpty(op.DestinationDirectory)) || op.Kind == OpKind.Delete);
            if (canRequeueRunning || canRequeueFinished)
            {
                var requeueBtn = new Button
                {
                    Classes = { "icon-btn" },
                    Width = 24,
                    Height = 24,
                    Padding = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    CornerRadius = new CornerRadius(5),
                    Content = LucideIcon.Create(LucideIcon.RotateCcw, 13, textBrush, 1.9)
                };
                ToolTip.SetTip(requeueBtn, canRequeueRunning ? "Send back to queue" : "Re-queue job");
                requeueBtn.Click += (_, _) =>
                {
                    if (canRequeueRunning && op.Kind == OpKind.Delete)
                    {
                        var srcCopy = op.Sources.ToArray();
                        bool useRecycle = !op.IsPermanentDelete && _settings.FastRecycle;
                        _queue.ReturnToQueue(opId, () => StartDeleteWorker(op, srcCopy, useRecycle, null, false));
                        SaveQueueStateToDisk();
                    }
                    else if (canRequeueRunning && op.DestinationDirectory is not null)
                    {
                        var kind = op.Kind == OpKind.Move ? TransferKind.Move : TransferKind.Copy;
                        var srcCopy = op.Sources.ToArray();
                        string dstCopy = op.DestinationDirectory;
                        string? mergeSrc = op.MergeSourceFolder;
                        _queue.ReturnToQueue(opId, () =>
                        {
                            StartTransferWorker(op, kind, srcCopy, dstCopy, mergeSrc);
                        });
                        SaveQueueStateToDisk();
                    }
                    else if (canRequeueFinished && op.Kind == OpKind.Delete)
                    {
                        EnqueueDeleteInternal(op.Sources, op.IsPermanentDelete, null, null, false, startPaused: false);
                    }
                    else if (canRequeueFinished && op.DestinationDirectory is not null)
                    {
                        var kind = op.Kind == OpKind.Move ? TransferKind.Move : TransferKind.Copy;
                        _ = StartTransferAsync(kind, op.Sources, op.DestinationDirectory);
                    }
                    RenderStatusCenter();
                    UpdateStatusBar();
                    Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
                    if (_dualPaneOpen)
                        SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec, _queue.GetPendingMarkersForFolder(_secondaryTab.Path));
                };
                actions.Children.Add(requeueBtn);
            }

            if (isQueued)
            {
                var runNow = new Button
                {
                    Classes = { "icon-btn" },
                    Width = 24,
                    Height = 24,
                    Padding = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    CornerRadius = new CornerRadius(5),
                    Content = LucideIcon.Create(LucideIcon.Play, 12.5, accentBrush, 2.0)
                };
                ToolTip.SetTip(runNow, "Run now");
                runNow.Click += (_, _) =>
                {
                    op.Paused = false;
                    _queue.RunNow(opId);
                    RenderStatusCenter();
                    UpdateStatusBar();
                    Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
                };
                actions.Children.Add(runNow);
            }

            if (isRunning || isQueued)
            {
                var cancel = new Button
                {
                    Classes = { "icon-btn" },
                    Width = 24,
                    Height = 24,
                    Padding = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    CornerRadius = new CornerRadius(5),
                    Content = LucideIcon.Create(LucideIcon.Close, 13, textBrush, 2.0)
                };
                ToolTip.SetTip(cancel, "Cancel");
                cancel.Click += (_, _) =>
                {
                    _queue.Cancel(opId);
                    RenderStatusCenter();
                    UpdateStatusBar();
                    Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
                    if (_dualPaneOpen)
                        SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec, _queue.GetPendingMarkersForFolder(_secondaryTab.Path));
                };
                actions.Children.Add(cancel);
            }
            else if (op.Phase is OpPhase.Cancelled or OpPhase.Failed or OpPhase.Done)
            {
                var removeBtn = new Button
                {
                    Classes = { "icon-btn" },
                    Width = 24,
                    Height = 24,
                    Padding = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    CornerRadius = new CornerRadius(5),
                    Content = LucideIcon.Create(LucideIcon.Trash, 13, mutedBrush, 1.9)
                };
                ToolTip.SetTip(removeBtn, "Remove card");
                removeBtn.Click += (_, _) =>
                {
                    _queue.Remove(opId);
                    RenderStatusCenter();
                    UpdateStatusBar();
                };
                actions.Children.Add(removeBtn);
            }

            if (op.Phase == OpPhase.Done && _undo.CanUndoOperation(opId))
            {
                var undoBtn = new Button { Content = "Undo", FontSize = 10.5, Padding = new Thickness(7, 2), CornerRadius = new CornerRadius(5) };
                ToolTip.SetTip(undoBtn, "Undo this transfer");
                undoBtn.Click += (_, _) => PerformUndo();
                actions.Children.Add(undoBtn);
            }

            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            var leftHeader = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            if (isQueued)
            {
                leftHeader.Children.Add(new TextBlock
                {
                    Text = "⋮⋮",
                    FontSize = 11,
                    Foreground = mutedBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = 0.75
                });
            }
            var (tagLabel, tagBgHex, tagBorderHex, tagFgHex) = !string.IsNullOrEmpty(op.MergeSourceFolder)
                ? ("MERGE", _isDark ? "#281D3D" : "#F3EEFF", _isDark ? "#7C3AED" : "#A78BFA", _isDark ? "#A78BFA" : "#6D28D9")
                : op.Kind switch
                {
                    OpKind.Copy => ("COPY", _isDark ? "#123420" : "#DCFCE7", _isDark ? "#16A34A" : "#22C55E", _isDark ? "#4ADE80" : "#166534"),
                    OpKind.Move => ("MOVE", _isDark ? "#452E0D" : "#FEF3C7", _isDark ? "#D97706" : "#F59E0B", _isDark ? "#FBBF24" : "#92400E"),
                    OpKind.Delete => op.IsPermanentDelete
                        ? ("DELETE", _isDark ? "#3A1E24" : "#FEECEC", _isDark ? "#DC2626" : "#F87171", _isDark ? "#F87171" : "#B91C1C")
                        : ("RECYCLE", _isDark ? "#2F2414" : "#FFF7ED", _isDark ? "#EA580C" : "#FB923C", _isDark ? "#FB923C" : "#C2410C"),
                    OpKind.Extract => ("EXTRACT", _isDark ? "#18283B" : "#EFF6FF", _isDark ? "#3B82F6" : "#60A5FA", _isDark ? "#60A5FA" : "#1D4ED8"),
                    _ => (op.Kind.ToString().ToUpperInvariant(), _isDark ? "#252E3B" : "#E2E8F0", _isDark ? "#475569" : "#CBD5E1", _isDark ? "#CBD5E1" : "#334155")
                };

            leftHeader.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1),
                Background = new SolidColorBrush(Color.Parse(tagBgHex)),
                BorderBrush = new SolidColorBrush(Color.Parse(tagBorderHex)),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = tagLabel,
                    FontSize = 9.2,
                    FontWeight = FontWeight.Bold,
                    Foreground = new SolidColorBrush(Color.Parse(tagFgHex))
                }
            });
            top.Children.Add(leftHeader);

            var titleBlock = new TextBlock
            {
                Text = op.Title,
                FontWeight = FontWeight.SemiBold,
                FontSize = 12.2,
                Foreground = textBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 6, 0)
            };
            ToolTip.SetTip(titleBlock, $"{tagLabel}: {op.Title}");
            Grid.SetColumn(titleBlock, 1);
            top.Children.Add(titleBlock);

            Grid.SetColumn(actions, 2);
            top.Children.Add(actions);

            var cardBody = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    top
                }
            };

            if (op.Sources.Count > 0)
            {
                string? fromDir = Path.GetDirectoryName(op.Sources[0].TrimEnd('\\', '/'));
                string routeText = !string.IsNullOrEmpty(op.DestinationDirectory) && !string.IsNullOrEmpty(fromDir)
                    ? $"{fromDir}  →  {op.DestinationDirectory}"
                    : (!string.IsNullOrEmpty(op.DestinationDirectory) ? $"→  {op.DestinationDirectory}" : (fromDir ?? ""));
                if (!string.IsNullOrEmpty(routeText))
                {
                    var routeBlock = new TextBlock
                    {
                        Text = routeText,
                        FontSize = 10.6,
                        Foreground = mutedBrush,
                        Opacity = 0.85,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    ToolTip.SetTip(routeBlock, routeText);
                    cardBody.Children.Add(routeBlock);
                }
            }

            var phaseBlock = new TextBlock { Text = phaseText, FontSize = 11.2, Foreground = mutedBrush, TextTrimming = TextTrimming.CharacterEllipsis };
            cardBody.Children.Add(phaseBlock);

            var progressBar = new ProgressBar
            {
                Minimum = 0,
                Maximum = Math.Max(1, op.BytesTotal),
                Value = Math.Clamp(op.BytesDone, 0, Math.Max(1, op.BytesTotal)),
                Height = 4,
                IsVisible = isRunning && op.BytesTotal > 0
            };
            cardBody.Children.Add(progressBar);

            bool showFileProgressInitial = isRunning
                && !string.IsNullOrEmpty(op.CurrentItem)
                && op.CurrentFileBytesTotal > 0
                && op.CurrentFileElapsedMs >= 1000;

            var fileBlock = new TextBlock
            {
                Text = isRunning && !string.IsNullOrEmpty(op.CurrentItem) ? FormatCurrentFileText(op, showFileProgressInitial) : "",
                IsVisible = isRunning && !string.IsNullOrEmpty(op.CurrentItem),
                FontSize = 10.6,
                Foreground = mutedBrush,
                Opacity = 0.88,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            if (!string.IsNullOrEmpty(op.CurrentItem))
                ToolTip.SetTip(fileBlock, op.CurrentItem);
            cardBody.Children.Add(fileBlock);

            var fileProgressBar = new ProgressBar
            {
                Minimum = 0,
                Maximum = Math.Max(1, op.CurrentFileBytesTotal),
                Value = Math.Clamp(op.CurrentFileBytesDone, 0, Math.Max(1, op.CurrentFileBytesTotal)),
                Height = 3,
                Opacity = 0.82,
                IsVisible = showFileProgressInitial
            };
            cardBody.Children.Add(fileProgressBar);

            if ((isRunning || isQueued) && diskWarnings.TryGetValue(opId, out var dw))
            {
                var errFg = new SolidColorBrush(Color.Parse(_isDark ? "#FCA5A5" : "#B91C1C"));
                var errBg = new SolidColorBrush(Color.Parse(_isDark ? "#3B1820" : "#FEF2F2"));
                var errBorder = new SolidColorBrush(Color.Parse(_isDark ? "#DC2626" : "#EF4444"));
                var warnBanner = new Border
                {
                    Background = errBg,
                    BorderBrush = errBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(7, 4),
                    Margin = new Thickness(0, 2, 0, 0),
                    Child = new TextBlock
                    {
                        Text = $"Insufficient space on {dw.VolumeRoot} — short by {DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, dw.OverflowBytes))}",
                        FontSize = 10.2,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = errFg,
                        TextWrapping = TextWrapping.Wrap
                    }
                };
                ToolTip.SetTip(warnBanner,
                    $"Projected free on {dw.VolumeRoot} before this task: {DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, dw.ProjectedFreeBefore))}\n" +
                    $"Needed: {DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, dw.NeededBytes))}\n" +
                    $"Overflow: {DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, dw.OverflowBytes))}");
                cardBody.Children.Add(warnBanner);
            }

            if (op.Kind is OpKind.Move or OpKind.Delete && op.ReadOnlyCount > 0 && (isRunning || isQueued))
            {
                var warnFg = new SolidColorBrush(Color.Parse(_isDark ? "#FBBF24" : "#92400E"));
                var warnBg = new SolidColorBrush(Color.Parse(_isDark ? "#2F2211" : "#FEF5E7"));
                var warnBorder = new SolidColorBrush(Color.Parse(_isDark ? "#B45309" : "#F59E0B"));
                string grp = $"ro-{opId}";

                var row = new WrapPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };

                RadioButton MakeRoRadio(string label, string tip, ReadOnlyPolicy mode, bool isChecked)
                {
                    var rb = new RadioButton
                    {
                        GroupName = grp,
                        Content = label,
                        IsChecked = isChecked,
                        FontSize = 10.1,
                        Foreground = textBrush,
                        MinHeight = 16,
                        Padding = new Thickness(3, 0, 0, 0),
                        Margin = new Thickness(0, 0, 14, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    ToolTip.SetTip(rb, tip);
                    ToolTip.SetShowDelay(rb, 150);
                    rb.IsCheckedChanged += (_, _) =>
                    {
                        if (rb.IsChecked == true) op.ReadOnlyMode = mode;
                    };
                    return rb;
                }

                if (op.Kind == OpKind.Move)
                {
                    row.Children.Add(MakeRoRadio(
                        "Remove attr.",
                        "Unlock read-only files and move them normally (removes the originals).",
                        ReadOnlyPolicy.RemoveAttribute,
                        op.ReadOnlyMode == ReadOnlyPolicy.RemoveAttribute));
                    row.Children.Add(MakeRoRadio(
                        "Copy",
                        "Copy read-only files to the destination, leaving the originals untouched.",
                        ReadOnlyPolicy.CopyKeepSource,
                        op.ReadOnlyMode == ReadOnlyPolicy.CopyKeepSource));
                    row.Children.Add(MakeRoRadio(
                        "Skip",
                        "Ignore read-only files — do not copy or delete them.",
                        ReadOnlyPolicy.Skip,
                        op.ReadOnlyMode == ReadOnlyPolicy.Skip));
                }
                else
                {
                    row.Children.Add(MakeRoRadio(
                        "Remove attr.",
                        "Unlock read-only files and delete them.",
                        ReadOnlyPolicy.RemoveAttribute,
                        op.ReadOnlyMode == ReadOnlyPolicy.RemoveAttribute));
                    row.Children.Add(MakeRoRadio(
                        "Skip",
                        "Ignore read-only files and leave them untouched.",
                        ReadOnlyPolicy.CopyKeepSource,
                        op.ReadOnlyMode != ReadOnlyPolicy.RemoveAttribute));
                }

                cardBody.Children.Add(new Border
                {
                    Background = warnBg,
                    BorderBrush = warnBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(7, 4),
                    Margin = new Thickness(0, 2, 0, 0),
                    Child = new StackPanel
                    {
                        Spacing = 2,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = $"{op.ReadOnlyCount} read-only {(op.ReadOnlyCount == 1 ? "file" : "files")} found:",
                                FontSize = 10.2,
                                FontWeight = FontWeight.SemiBold,
                                Foreground = warnFg
                            },
                            row
                        }
                    }
                });
            }

            if (OperatingSystem.IsWindows() && !isRunning && !isQueued && op.RequiresElevation)
            {
                var adminRetryBtn = new Button
                {
                    Content = _adminWorker.IsRunning ? "Retry with Admin" : "Enable Admin & Retry",
                    FontSize = 10.5,
                    Padding = new Thickness(8, 3),
                    CornerRadius = new CornerRadius(4),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                var retryOp = op;
                adminRetryBtn.Click += async (_, _) =>
                {
                    adminRetryBtn.IsEnabled = false;
                    bool ok = _adminWorker.IsRunning || await _adminWorker.EnableAsync();
                    UpdateAdminWorkerUi();
                    if (!ok)
                    {
                        adminRetryBtn.IsEnabled = true;
                        return;
                    }
                    _queue.Remove(retryOp.Id);
                    if (retryOp.Kind is OpKind.Copy or OpKind.Move && !string.IsNullOrEmpty(retryOp.DestinationDirectory))
                    {
                        EnqueueTransferInternal(
                            retryOp.Kind == OpKind.Copy ? TransferKind.Copy : TransferKind.Move,
                            [.. retryOp.Sources],
                            retryOp.DestinationDirectory,
                            retryOp.MergeSourceFolder,
                            startPaused: false);
                    }
                    else if (retryOp.Kind == OpKind.Delete)
                    {
                        EnqueueDeleteInternal(
                            [.. retryOp.Sources],
                            permanent: retryOp.IsPermanentDelete,
                            targetCanvas: null,
                            tab: null,
                            isSecondary: false,
                            startPaused: false);
                    }
                    RenderStatusCenter();
                    UpdateStatusBar();
                };
                cardBody.Children.Add(adminRetryBtn);
            }

            if (OperatingSystem.IsWindows() && !isRunning && !isQueued && op.LockingProcesses.Count > 0)
            {
                var lockOp = op;
                var lockList = op.LockingProcesses;
                string procSummary = string.Join(", ", lockList.Select(p =>
                    !string.IsNullOrEmpty(p.ProcessName) && !string.Equals(p.AppName, p.ProcessName, StringComparison.OrdinalIgnoreCase)
                        ? $"{p.AppName} ({p.ProcessName}, PID {p.Pid})"
                        : $"{p.AppName} (PID {p.Pid})"));

                var lockBorder = new Border
                {
                    Background = new SolidColorBrush(Color.Parse(_isDark ? "#2D1619" : "#FEF2F2")),
                    BorderBrush = new SolidColorBrush(Color.Parse(_isDark ? "#7F1D1D" : "#FCA5A5")),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(8, 5),
                    Margin = new Thickness(0, 3, 0, 0)
                };
                var lockStack = new StackPanel { Spacing = 5 };
                lockStack.Children.Add(new TextBlock
                {
                    Text = $"Locked by: {procSummary}",
                    FontSize = 10.6,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = new SolidColorBrush(Color.Parse(_isDark ? "#FCA5A5" : "#B91C1C")),
                    TextWrapping = TextWrapping.Wrap
                });

                var lockBtnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                var killAndRetryBtn = new Button
                {
                    Content = lockList.Count == 1 ? "Kill process & Retry" : $"Kill {lockList.Count} processes & Retry",
                    FontSize = 10.5,
                    Padding = new Thickness(8, 3),
                    CornerRadius = new CornerRadius(4),
                    Background = new SolidColorBrush(Color.Parse(_isDark ? "#991B1B" : "#DC2626")),
                    Foreground = Brushes.White,
                    BorderThickness = new Thickness(0)
                };
                var killOnlyBtn = new Button
                {
                    Content = "Kill only",
                    FontSize = 10.5,
                    Padding = new Thickness(8, 3),
                    CornerRadius = new CornerRadius(4)
                };

                killAndRetryBtn.Click += async (_, _) =>
                {
                    killAndRetryBtn.IsEnabled = false;
                    killOnlyBtn.IsEnabled = false;
                    var pids = lockOp.LockingProcesses.Select(p => p.Pid).ToArray();
                    string? killErr = null;
                    int killed = 0;
                    await Task.Run(() => FileLockDetector.TryKillProcesses(pids, out killed, out killErr));
                    if (!string.IsNullOrEmpty(killErr) && killed == 0)
                    {
                        StatusMessage.Text = $"Could not terminate process: {killErr}";
                        killAndRetryBtn.IsEnabled = true;
                        killOnlyBtn.IsEnabled = true;
                        return;
                    }
                    lockOp.AddLog($"Terminated {killed} locking process(es); retrying operation.");
                    await Task.Delay(180);
                    _queue.Remove(lockOp.Id);
                    if (lockOp.Kind is OpKind.Copy or OpKind.Move && !string.IsNullOrEmpty(lockOp.DestinationDirectory))
                    {
                        EnqueueTransferInternal(
                            lockOp.Kind == OpKind.Copy ? TransferKind.Copy : TransferKind.Move,
                            [.. lockOp.Sources],
                            lockOp.DestinationDirectory,
                            lockOp.MergeSourceFolder,
                            startPaused: false);
                    }
                    else if (lockOp.Kind == OpKind.Delete)
                    {
                        EnqueueDeleteInternal(
                            [.. lockOp.Sources],
                            permanent: lockOp.IsPermanentDelete,
                            targetCanvas: null,
                            tab: null,
                            isSecondary: false,
                            startPaused: false);
                    }
                    RenderStatusCenter();
                    UpdateStatusBar();
                };

                killOnlyBtn.Click += async (_, _) =>
                {
                    killAndRetryBtn.IsEnabled = false;
                    killOnlyBtn.IsEnabled = false;
                    var pids = lockOp.LockingProcesses.Select(p => p.Pid).ToArray();
                    string? killErr = null;
                    int killed = 0;
                    await Task.Run(() => FileLockDetector.TryKillProcesses(pids, out killed, out killErr));
                    if (!string.IsNullOrEmpty(killErr) && killed == 0)
                    {
                        StatusMessage.Text = $"Could not terminate process: {killErr}";
                        killAndRetryBtn.IsEnabled = true;
                        killOnlyBtn.IsEnabled = true;
                        return;
                    }
                    lockOp.AddLog($"Terminated {killed} locking process(es).");
                    lockOp.LockingProcesses = [];
                    StatusMessage.Text = $"Terminated {killed} locking process(es).";
                    RenderStatusCenter();
                    UpdateStatusBar();
                };

                lockBtnRow.Children.Add(killAndRetryBtn);
                lockBtnRow.Children.Add(killOnlyBtn);
                lockStack.Children.Add(lockBtnRow);
                lockBorder.Child = lockStack;
                cardBody.Children.Add(lockBorder);
            }

            _statusCardRefs[opId] = (phaseBlock, fileBlock, progressBar, fileProgressBar);

            bool hasFailure = !isRunning && !isQueued && (op.Phase == OpPhase.Failed || op.FailedItems.Count > 0);
            bool isSelectedQueued = isQueued && _selectedQueuedIds.Contains(opId);
            var cardBorderBrush = hasFailure
                ? new SolidColorBrush(Color.Parse(_isDark ? "#EF4444" : "#DC2626"))
                : isRunning
                    ? new SolidColorBrush(Color.Parse(_isDark ? "#22C55E" : "#16A34A"))
                    : isSelectedQueued ? accentBrush : borderBrush;
            var cardBgBrush = isSelectedQueued
                ? new SolidColorBrush(Color.Parse(_isDark ? "#1B2E4B" : "#E8F1FE"))
                : surface2Brush;

            var card = new Border
            {
                Padding = new Thickness(10, 8),
                CornerRadius = new CornerRadius(7),
                Background = cardBgBrush,
                BorderBrush = cardBorderBrush,
                BorderThickness = new Thickness(isRunning || hasFailure || isSelectedQueued ? 1.5 : 1),
                Child = cardBody
            };
            if (isQueued)
            {
                var dragTransform = new TranslateTransform(0, 0);
                card.RenderTransform = dragTransform;
                card.Cursor = new Cursor(StandardCursorType.Hand);
                ToolTip.SetTip(card, "Click to select · Ctrl/Shift for multi-select · Drag to reorder");

                int myQueuedIdx = queuedCardEntries.Count;
                queuedCardEntries.Add((opId, card, dragTransform));
                int targetQueuedIdx = myQueuedIdx;
                double dragStartY = 0;
                double shiftStep = 0;

                card.AddHandler(PointerPressedEvent, (_, e) =>
                {
                    if (!e.GetCurrentPoint(card).Properties.IsLeftButtonPressed) return;
                    if (IsInsideControl(e.Source, actions)) return;
                    if (e.Source is RadioButton) return;
                    dragStartY = e.GetPosition(StatusCenterList).Y;
                    _queueDragStart = e.GetPosition(StatusCenterList);
                    _queueDragCandidateId = opId;
                    targetQueuedIdx = myQueuedIdx;
                }, RoutingStrategies.Tunnel);

                card.AddHandler(PointerMovedEvent, (_, e) =>
                {
                    if (_queueDragCandidateId != opId && !_queueDragInFlight) return;
                    if (!e.GetCurrentPoint(StatusCenterList).Properties.IsLeftButtonPressed)
                    {
                        if (_queueDragInFlight)
                        {
                            _queueDragInFlight = false;
                            _queueDragCandidateId = 0;
                            e.Pointer.Capture(null);
                            RenderStatusCenter();
                        }
                        else
                        {
                            _queueDragCandidateId = 0;
                        }
                        return;
                    }

                    var pt = e.GetPosition(StatusCenterList);
                    double dy = pt.Y - dragStartY;
                    if (!_queueDragInFlight)
                    {
                        if (Math.Abs(dy) < 5) return;
                        _queueDragInFlight = true;
                        shiftStep = card.Bounds.Height + StatusCenterList.Spacing;
                        card.ZIndex = 20;
                        card.Opacity = 0.94;
                        card.BorderBrush = accentBrush;
                        card.BorderThickness = new Thickness(1.6);
                        card.BoxShadow = BoxShadows.Parse("0 8 22 0 #55000000");

                        // Smooth ease-out slide for displaced sibling cards
                        for (int k = 0; k < queuedCardEntries.Count; k++)
                        {
                            if (k == myQueuedIdx) continue;
                            queuedCardEntries[k].Transform.Transitions = new Avalonia.Animation.Transitions
                            {
                                new Avalonia.Animation.DoubleTransition
                                {
                                    Property = TranslateTransform.YProperty,
                                    Duration = TimeSpan.FromMilliseconds(140),
                                    Easing = new Avalonia.Animation.Easings.CubicEaseOut()
                                }
                            };
                        }
                        e.Pointer.Capture(card);
                    }

                    // Float dragged card directly under cursor
                    dragTransform.Y = dy;
                    double draggedCenterY = card.Bounds.Y + card.Bounds.Height / 2.0 + dy;

                    int nextSlot = myQueuedIdx;
                    for (int k = 0; k < queuedCardEntries.Count; k++)
                    {
                        if (k == myQueuedIdx) continue;
                        var other = queuedCardEntries[k].Card;
                        double otherMidY = other.Bounds.Y + other.Bounds.Height / 2.0;
                        if (k < myQueuedIdx && draggedCenterY < otherMidY && k < nextSlot)
                            nextSlot = k;
                        else if (k > myQueuedIdx && draggedCenterY > otherMidY && k > nextSlot)
                            nextSlot = k;
                    }
                    targetQueuedIdx = nextSlot;

                    for (int k = 0; k < queuedCardEntries.Count; k++)
                    {
                        if (k == myQueuedIdx) continue;
                        double targetOffset = 0;
                        if (myQueuedIdx < targetQueuedIdx && k > myQueuedIdx && k <= targetQueuedIdx)
                            targetOffset = -shiftStep;
                        else if (myQueuedIdx > targetQueuedIdx && k < myQueuedIdx && k >= targetQueuedIdx)
                            targetOffset = shiftStep;
                        queuedCardEntries[k].Transform.Y = targetOffset;
                    }
                    e.Handled = true;
                }, RoutingStrategies.Tunnel);

                card.AddHandler(PointerReleasedEvent, (_, e) =>
                {
                    if (_queueDragInFlight && _queueDragCandidateId == opId)
                    {
                        _queueDragInFlight = false;
                        _queueDragCandidateId = 0;
                        e.Pointer.Capture(null);

                        if (targetQueuedIdx != myQueuedIdx && targetQueuedIdx >= 0 && targetQueuedIdx < queuedCardEntries.Count)
                        {
                            ulong targetOpId = queuedCardEntries[targetQueuedIdx].Id;
                            if (_queue.MoveQueued(opId, targetOpId))
                            {
                                MoveActiveCardOrder(opId, targetOpId);
                                SaveQueueStateToDisk();
                                UpdateStatusBar();
                            }
                        }
                        e.Handled = true;
                        RenderStatusCenter();
                        return;
                    }
                    if (_queueDragCandidateId == opId)
                    {
                        _queueDragCandidateId = 0;
                        var mods = e.KeyModifiers;
                        if (mods.HasFlag(KeyModifiers.Shift) && _lastSelectedQueuedId != 0)
                        {
                            int anchorIdx = queuedCardEntries.FindIndex(x => x.Id == _lastSelectedQueuedId);
                            if (anchorIdx >= 0)
                            {
                                int from = Math.Min(anchorIdx, myQueuedIdx);
                                int to = Math.Max(anchorIdx, myQueuedIdx);
                                if (!mods.HasFlag(KeyModifiers.Control))
                                    _selectedQueuedIds.Clear();
                                for (int k = from; k <= to; k++)
                                    _selectedQueuedIds.Add(queuedCardEntries[k].Id);
                            }
                            else
                            {
                                _selectedQueuedIds.Clear();
                                _selectedQueuedIds.Add(opId);
                                _lastSelectedQueuedId = opId;
                            }
                        }
                        else if (mods.HasFlag(KeyModifiers.Control))
                        {
                            if (!_selectedQueuedIds.Add(opId))
                                _selectedQueuedIds.Remove(opId);
                            _lastSelectedQueuedId = opId;
                        }
                        else
                        {
                            if (_selectedQueuedIds.Count == 1 && _selectedQueuedIds.Contains(opId))
                            {
                                _selectedQueuedIds.Clear();
                                _lastSelectedQueuedId = 0;
                            }
                            else
                            {
                                _selectedQueuedIds.Clear();
                                _selectedQueuedIds.Add(opId);
                                _lastSelectedQueuedId = opId;
                            }
                        }
                        e.Handled = true;
                        RenderStatusCenter();
                    }
                }, RoutingStrategies.Tunnel);
            }

            if (isRunning || isQueued)
                _activeCardElements[opId] = card;

            StatusCenterList.Children.Add(card);
        }

        if (hadActiveCards && _activeCardElements.Count > 0 && !_queueDragInFlight)
        {
            Dispatcher.UIThread.Post(() => AnimateActiveCardsFromPreviousPositions(prevYByOpId), DispatcherPriority.Loaded);
        }
    }

    private static string FormatCurrentFileText(TrackedOperation op, bool showProgress)
    {
        if (showProgress && op.CurrentFileBytesTotal > 0)
        {
            long pct = Math.Clamp(op.CurrentFileBytesDone * 100 / Math.Max(1, op.CurrentFileBytesTotal), 0, 100);
            string done = DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, op.CurrentFileBytesDone));
            string total = DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, op.CurrentFileBytesTotal));
            return $"File: {op.CurrentItem}  ({pct}% · {done} / {total})";
        }
        return $"File: {op.CurrentItem}";
    }

    private static string BuildQueuedSummary(TrackedOperation op)
    {
        string status = op.Paused ? "Queued (paused)" : "Waiting in queue";
        var parts = new List<string>(3) { status };
        if (op.StatsScanned)
        {
            if (op.BytesTotal > 0)
                parts.Add(DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, op.BytesTotal)));
            if (op.FileCount > 0)
                parts.Add(op.FileCount == 1 ? "1 file" : $"{op.FileCount:N0} files");
        }
        else if (op.Kind is OpKind.Copy or OpKind.Move)
        {
            parts.Add("Calculating size…");
        }
        return string.Join("  ·  ", parts);
    }

    private static string BuildRunningSummary(TrackedOperation op)
    {
        string pct = op.BytesTotal > 0 ? $"{op.BytesDone * 100 / Math.Max(1, op.BytesTotal)}%" : "Running";
        if (op.Paused)
            return op.BytesTotal > 0
                ? $"Paused  ·  {DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, op.BytesDone))} / {DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, op.BytesTotal))}"
                : "Paused";

        var parts = new List<string>(3) { pct };
        if (op.BytesPerSecond > 1)
        {
            double mbps = op.BytesPerSecond / (1024.0 * 1024.0);
            parts.Add(mbps >= 1.0 ? $"{mbps:0.0} MB/s" : $"{op.BytesPerSecond / 1024.0:0} KB/s");
        }
        if (op.BytesTotal > 0)
            parts.Add($"{DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, op.BytesDone))} / {DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, op.BytesTotal))}");
        else if (op.StartedUtc is { } started)
        {
            var elapsed = DateTimeOffset.UtcNow - started;
            if (elapsed.TotalSeconds >= 1)
                parts.Add(elapsed.TotalMinutes >= 1
                    ? $"{(int)elapsed.TotalMinutes}m {elapsed.Seconds:00}s"
                    : $"{(int)elapsed.TotalSeconds}s");
        }
        if (op.BytesTotal > op.BytesDone && op.BytesPerSecond > 1)
            parts.Add(FormatEta(op.BytesTotal - op.BytesDone, op.BytesPerSecond));
        return string.Join("  ·  ", parts);
    }

    private static string FormatEta(long remainingBytes, double bytesPerSecond)
    {
        if (remainingBytes <= 0) return "0s left";
        double secs = remainingBytes / Math.Max(1.0, bytesPerSecond);
        if (secs < 60) return $"~{Math.Max(1, (int)Math.Ceiling(secs))}s left";
        var ts = TimeSpan.FromSeconds(secs);
        if (ts.TotalHours >= 1)
            return $"~{(int)ts.TotalHours}h {ts.Minutes}m left";
        return $"~{ts.Minutes}m {ts.Seconds}s left";
    }

    private async Task ShowTaskLogDialogAsync()
    {
        var textBrush = AppDialogs.ResolveThemeBrushForDark("SeText", _isDark);
        var mutedBrush = AppDialogs.ResolveThemeBrushForDark("SeMuted", _isDark);
        var surface2Brush = AppDialogs.ResolveThemeBrushForDark("SeSurface2", _isDark);
        var borderBrush = AppDialogs.ResolveThemeBrushForDark("SeBorder", _isDark);

        var logBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New, monospace"),
            FontSize = 11.5,
            Foreground = textBrush,
            Background = surface2Brush,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8),
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Text = _queue.GetGlobalLogText()
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(logBox, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(logBox, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);

        string lastText = logBox.Text ?? "";
        void RefreshLog()
        {
            string next = _queue.GetGlobalLogText();
            if (!string.Equals(next, lastText, StringComparison.Ordinal))
            {
                lastText = next;
                logBox.Text = next;
                logBox.CaretIndex = next.Length;
            }
        }

        var copyBtn = new Button { Content = "Copy", Padding = new Thickness(12, 5), CornerRadius = new CornerRadius(6) };
        var clearBtn = new Button { Content = "Clear", Padding = new Thickness(12, 5), CornerRadius = new CornerRadius(6) };
        var closeBtn = new Button { Content = "Close", Padding = new Thickness(14, 5), CornerRadius = new CornerRadius(6) };

        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,6,Auto,6,Auto"), Margin = new Thickness(0, 10, 0, 0) };
        footer.Children.Add(new TextBlock
        {
            Text = "Live task log (auto-updates)",
            FontSize = 11.5,
            Foreground = mutedBrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(copyBtn, 1);
        footer.Children.Add(copyBtn);
        Grid.SetColumn(clearBtn, 3);
        footer.Children.Add(clearBtn);
        Grid.SetColumn(closeBtn, 5);
        footer.Children.Add(closeBtn);

        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(logBox);

        var dlg = AppDialogs.CreateStyledDialog("Task Log", 780, 460, root, this, canResize: true);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => RefreshLog();
        dlg.Opened += (_, _) =>
        {
            logBox.CaretIndex = (logBox.Text ?? "").Length;
            timer.Start();
        };
        dlg.Closed += (_, _) => timer.Stop();

        copyBtn.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb)
                await cb.SetTextAsync(logBox.Text ?? "");
        };
        clearBtn.Click += (_, _) =>
        {
            _queue.ClearGlobalLog();
            RefreshLog();
        };
        closeBtn.Click += (_, _) => dlg.Close();

        await dlg.ShowDialog(this);
    }

    private async Task ShowOperationDetailsDialogAsync(TrackedOperation op, int queueNum)
    {
        var textBrush = AppDialogs.ResolveThemeBrush("SeText", this);
        var mutedBrush = AppDialogs.ResolveThemeBrush("SeMuted", this);
        var surface2Brush = AppDialogs.ResolveThemeBrush("SeSurface2", this);
        var borderBrush = AppDialogs.ResolveThemeBrush("SeBorder", this);

        var metaPanel = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 10) };
        void AddMeta(string label, string value)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("100,*") };
            row.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = mutedBrush, FontWeight = FontWeight.Medium });
            var valBlock = new TextBlock { Text = value, FontSize = 12, Foreground = textBrush, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(valBlock, 1);
            row.Children.Add(valBlock);
            metaPanel.Children.Add(row);
        }

        AddMeta("Type", op.Kind.ToString());
        AddMeta("Status", op.Paused && op.Phase == OpPhase.Running ? "Paused" : op.Phase.ToString());
        if (op.Sources.Count > 0)
        {
            string? srcDir = Path.GetDirectoryName(op.Sources[0].TrimEnd('\\', '/'));
            if (!string.IsNullOrEmpty(srcDir))
                AddMeta("Source", srcDir);
        }
        if (!string.IsNullOrEmpty(op.DestinationDirectory))
            AddMeta("Destination", op.DestinationDirectory);
        if (op.StatsScanned && op.FileCount > 0)
            AddMeta("Files", op.FileCount == 1 ? "1 file" : $"{op.FileCount:N0} files");
        if (op.BytesTotal > 0)
        {
            string progressStr = op.Phase == OpPhase.Queued
                ? DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, op.BytesTotal))
                : $"{DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, op.BytesDone))} / {DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, op.BytesTotal))} ({op.BytesDone * 100 / Math.Max(1, op.BytesTotal)}%)";
            AddMeta(op.Phase == OpPhase.Queued ? "Total size" : "Progress", progressStr);
        }
        else if (!op.StatsScanned && op.Phase == OpPhase.Queued && op.Kind is OpKind.Copy or OpKind.Move)
        {
            AddMeta("Total size", "Calculating…");
        }
        if (op.BytesPerSecond > 1 && op.Phase == OpPhase.Running && !op.Paused)
        {
            AddMeta("Speed", $"{op.BytesPerSecond / (1024.0 * 1024.0):0.0} MB/s");
            if (op.BytesTotal > op.BytesDone)
                AddMeta("ETA", FormatEta(op.BytesTotal - op.BytesDone, op.BytesPerSecond));
        }
        if (!string.IsNullOrEmpty(op.CurrentItem))
            AddMeta("Current file", op.CurrentItem);
        if (op.StartedUtc is { } started)
            AddMeta("Started", $"{started.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
        if (op.EndedUtc is { } ended)
            AddMeta("Ended", $"{ended.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
        if (!string.IsNullOrEmpty(op.ErrorMessage))
            AddMeta("Error", op.ErrorMessage);

        var itemsHeader = new TextBlock
        {
            Text = $"Items ({op.Sources.Count})",
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = mutedBrush,
            Margin = new Thickness(0, 2, 0, 6)
        };

        var itemsStack = new StackPanel { Spacing = 4 };
        foreach (var s in op.Sources)
        {
            itemsStack.Children.Add(new TextBlock
            {
                Text = $"• {s}",
                FontSize = 11.8,
                FontFamily = new FontFamily("Consolas"),
                Foreground = textBrush,
                TextWrapping = TextWrapping.Wrap
            });
        }

        var itemsBox = new Border
        {
            Background = surface2Brush,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(10, 8),
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Content = itemsStack
            }
        };

        var root = new DockPanel { LastChildFill = true };
        var topStack = new StackPanel { Children = { metaPanel, itemsHeader } };
        DockPanel.SetDock(topStack, Dock.Top);
        root.Children.Add(topStack);

        var footerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 12, 0, 0) };
        var closeBtn = new Button
        {
            Content = "Close",
            Padding = new Thickness(16, 6),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Grid.SetColumn(closeBtn, 2);
        footerGrid.Children.Add(closeBtn);

        if (op.FailedItems.Count > 0)
        {
            var copyErrorsBtn = new Button
            {
                Content = $"Copy errors ({op.FailedItems.Count})",
                Padding = new Thickness(12, 6),
                CornerRadius = new CornerRadius(6)
            };
            copyErrorsBtn.Click += async (_, _) =>
            {
                try
                {
                    if (Clipboard is not null)
                        await Clipboard.SetTextAsync(string.Join(Environment.NewLine, op.FailedItems));
                }
                catch { }
            };
            footerGrid.Children.Add(copyErrorsBtn);
        }

        DockPanel.SetDock(footerGrid, Dock.Bottom);
        root.Children.Add(footerGrid);

        if (op.FailedItems.Count > 0)
        {
            var dangerBrush = new SolidColorBrush(Color.Parse(_isDark ? "#F87171" : "#DC2626"));
            var dangerBg = new SolidColorBrush(Color.Parse(_isDark ? "#2A1519" : "#FEF2F2"));
            var dangerBorder = new SolidColorBrush(Color.Parse(_isDark ? "#7F1D1D" : "#FECACA"));

            var failedStack = new StackPanel { Spacing = 4 };
            foreach (var f in op.FailedItems)
            {
                failedStack.Children.Add(new TextBlock
                {
                    Text = $"• {f}",
                    FontSize = 11.4,
                    FontFamily = new FontFamily("Consolas"),
                    Foreground = dangerBrush,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            var failedSection = new StackPanel
            {
                Spacing = 4,
                Margin = new Thickness(0, 10, 0, 0),
                Children =
                {
                    new TextBlock
                    {
                        Text = $"Failed items ({op.FailedItems.Count})",
                        FontSize = 11.5,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = dangerBrush
                    },
                    new Border
                    {
                        Background = dangerBg,
                        BorderBrush = dangerBorder,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(7),
                        Padding = new Thickness(10, 8),
                        MaxHeight = 160,
                        Child = new ScrollViewer
                        {
                            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                            Content = failedStack
                        }
                    }
                }
            };
            DockPanel.SetDock(failedSection, Dock.Bottom);
            root.Children.Add(failedSection);
        }

        root.Children.Add(itemsBox);

        var dlg = AppDialogs.CreateStyledDialog($"Job Details — {op.Kind}: {op.Title}", 580, op.FailedItems.Count > 0 ? 540 : 420, root, this, canResize: true);
        dlg.MinWidth = 420;
        dlg.MinHeight = 300;
        closeBtn.Click += (_, _) => dlg.Close();
        dlg.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                dlg.Close();
                e.Handled = true;
            }
        };
        await dlg.ShowDialog(this);
    }

    private void PerformUndo()
    {
        var rec = _undo.PopUndo();
        if (rec is null) return;
        foreach (var dir in rec.RecreateDirsOnUndo)
            try { Directory.CreateDirectory(dir); } catch { }
        foreach (var (from, to) in rec.Pairs)
        {
            try
            {
                if (File.Exists(to)) File.Move(to, from, overwrite: false);
                else if (Directory.Exists(to)) Directory.Move(to, from);
                _pins.FollowMoveOrRename(to, from);
            }
            catch { }
        }
        SyncPinsToSettings();
        StatusMessage.Text = $"Undid: {rec.Description}";
        _ = NavigateToAsync(ActiveTab.Path, pushHistory: false);
        RenderStatusCenter();
    }

    private void PerformRedo()
    {
        var rec = _undo.PopRedo();
        if (rec is null) return;
        foreach (var (from, to) in rec.Pairs)
        {
            try
            {
                if (File.Exists(from)) File.Move(from, to, overwrite: false);
                else if (Directory.Exists(from)) Directory.Move(from, to);
                _pins.FollowMoveOrRename(from, to);
            }
            catch { }
        }
        SyncPinsToSettings();
        StatusMessage.Text = $"Redid: {rec.Description}";
        _ = NavigateToAsync(ActiveTab.Path, pushHistory: false);
        RenderStatusCenter();
    }

    private void SyncPinsToSettings()
    {
        _settings.PinnedFolders.Clear();
        foreach (var p in _pins.Pins)
            _settings.PinnedFolders.Add(p.Path);
        if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
        RenderPins();
    }

    private Task RenameSelectedAsync() => RenameItemAsync(Canvas, ActiveTab, isSecondary: false);

    private Task RenameItemAsync(FileCanvas targetCanvas, TabState tab, bool isSecondary)
    {
        if (!string.IsNullOrEmpty(tab.ArchivePath) || string.IsNullOrWhiteSpace(tab.Path))
            return Task.CompletedTask;
        if (!targetCanvas.TryGetSelectedEntry(out _, out string currentName) || string.IsNullOrEmpty(currentName))
            return Task.CompletedTask;

        BeginInlineEdit(targetCanvas, tab, isSecondary, currentName, isNewItem: false);
        return Task.CompletedTask;
    }

    private async Task RenameItemWithDialogAsync(FileCanvas targetCanvas, TabState tab, bool isSecondary)
    {
        if (!targetCanvas.TryGetSelectedEntry(out var entry, out string currentName)) return;
        string srcPath = Path.Combine(tab.Path, currentName);
        string? newName = await AppDialogs.PromptRenameAsync(this, currentName);
        if (string.IsNullOrWhiteSpace(newName) || newName == currentName) return;

        string? validation = BulkRenamePlanner.ValidateFileName(newName);
        if (validation is not null)
        {
            await AppDialogs.ShowNoticeAsync(this, "Invalid Name", validation);
            return;
        }

        string dstPath = Path.Combine(tab.Path, newName);
        var clash = await EnqueueAtomicRenameAsync(() => RenameMergeClassifier.Classify(srcPath, dstPath, isRemote: false));
        if (clash == RenameClash.Blocked)
        {
            await AppDialogs.ShowNoticeAsync(this, "Rename", $"An item named '{newName}' already exists and cannot be merged.");
            return;
        }

        if (clash == RenameClash.MergeFolders)
        {
            if (!_settings.AlwaysMergeRenamedFolders)
            {
                var (merge, alwaysMerge) = await AppDialogs.ConfirmRenameMergeAsync(this, currentName, newName);
                if (!merge) return;
                if (alwaysMerge)
                {
                    _settings.AlwaysMergeRenamedFolders = true;
                    if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
                }
            }

            string[] children;
            try
            {
                children = await EnqueueAtomicRenameAsync(() => Directory.GetFileSystemEntries(srcPath));
                if (children.Length == 0)
                {
                    await EnqueueAtomicRenameAsync(() => Directory.Delete(srcPath));
                    _pins.FollowMoveOrRename(srcPath, dstPath);
                    SyncPinsToSettings();
                    StatusMessage.Text = $"Merged empty folder '{currentName}' into '{newName}'.";
                    _ = RefreshPaneAsync(tab, isSecondary);
                    return;
                }
            }
            catch (Exception ex)
            {
                await AppDialogs.ShowNoticeAsync(this, "Rename Failed", ex.Message);
                return;
            }
            _pins.FollowMoveOrRename(srcPath, dstPath);
            SyncPinsToSettings();
            await StartTransferAsync(TransferKind.Move, children, dstPath, removeEmptySourceAfter: srcPath);
            return;
        }

        try
        {
            StatusMessage.Text = $"Renaming '{currentName}' to '{newName}'…";
            bool isDir = entry.IsDirectory;
            await EnqueueAtomicRenameAsync(() =>
            {
                if (isDir) Directory.Move(srcPath, dstPath);
                else File.Move(srcPath, dstPath);
            });
            _pins.FollowMoveOrRename(srcPath, dstPath);
            SyncPinsToSettings();
            _undo.Push(new UndoRecord(0, UndoActionKind.Renamed, $"Rename {currentName} -> {newName}", [(srcPath, dstPath)], []));
            StatusMessage.Text = $"Renamed to '{newName}'.";
            _ = RefreshPaneAsync(tab, isSecondary);
        }
        catch (Exception ex)
        {
            await AppDialogs.ShowNoticeAsync(this, "Rename Failed", ex.Message);
        }
    }

    private static string JournalDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SharpExplorer", "journals");

    private Task StartTransferAsync(TransferKind kind, IReadOnlyList<string> sources, string destDir, string? removeEmptySourceAfter = null)
    {
        EnqueueTransferInternal(kind, sources, destDir, removeEmptySourceAfter, startPaused: false);
        return Task.CompletedTask;
    }

    private void StartTransferWorker(
        TrackedOperation tracked,
        TransferKind kind,
        string[] sourceSnapshot,
        string destDir,
        string? removeEmptySourceAfter)
    {
        var copyVerify = _settings.CopyVerify;
        var copyDiskKinds = new Dictionary<string, string>(_settings.CopyDiskKinds, StringComparer.OrdinalIgnoreCase);
        bool stripWslZone = _settings.WslStripZoneIdentifier;
        string? journalDir = _demoMode ? null : JournalDirectory;
        string title = tracked.Title;

        var cts = new CancellationTokenSource();
        long speedSampleTick = 0;
        long speedSampleBytes = 0;

        Action myCancel = () => { try { cts.Cancel(); } catch { } };
        tracked.CancelCallback = myCancel;

        _ = Task.Run(async () =>
        {
            var workerSw = System.Diagnostics.Stopwatch.StartNew();
            tracked.AddLog($"Transfer worker started (kind={kind}, sources={sourceSnapshot.Length}, dest={destDir}, mergeSource={removeEmptySourceAfter ?? "-"})");

            // Early pre-flight check so the user is prompted for Admin before any heavy scan
            if (OperatingSystem.IsWindows() && AdminAccessProbe.RequiresElevationForTransfer(kind, sourceSnapshot, destDir, out var probeReason))
            {
                tracked.AddLog($"Pre-flight detected Admin requirement: {probeReason}");
                if (await EnsureAdminWorkerAsync(probeReason ?? "This transfer requires Administrator privileges.", tracked))
                {
                    await RunTransferOnAdminWorkerAsync(tracked, kind, sourceSnapshot, destDir, copyVerify, copyDiskKinds, stripWslZone, journalDir, null, removeEmptySourceAfter, myCancel, cts.Token);
                    return;
                }
                Dispatcher.UIThread.Post(() =>
                {
                    if (ReferenceEquals(tracked.CancelCallback, myCancel) && tracked.Phase == OpPhase.Running)
                    {
                        tracked.RequiresElevation = true;
                        _queue.Complete(tracked.Id, succeeded: false, error: "Requires Admin — enable Admin worker in Task list.");
                        SaveQueueStateToDisk();
                    }
                    UpdateStatusBar();
                    if (StatusCenterPanel.IsVisible) RenderStatusCenter();
                });
                return;
            }

            TransferPlan? plan = null;
            string? fatal = null;
            var blockedReadDirs = new List<string>();
            try
            {
                tracked.CurrentItem = "Scanning files…";
                tracked.AddLog("Phase: BuildPlan started");
                plan = _copyEngine.BuildPlan(kind, sourceSnapshot, destDir, out fatal, out blockedReadDirs);
                tracked.AddLog($"Phase: BuildPlan finished in {workerSw.ElapsedMilliseconds}ms (dirs={plan.DirectoriesToCreate.Count}, jobs={plan.Jobs.Count}, conflicts={plan.Conflicts.Count}, bytes={plan.TotalBytes}, blockedRead={blockedReadDirs.Count}, fatal={fatal ?? "none"})");
            }
            catch (Exception ex)
            {
                fatal = ex.Message;
                tracked.AddLog($"Phase: BuildPlan exception after {workerSw.ElapsedMilliseconds}ms: {ex.Message}");
            }

            if (fatal is null && blockedReadDirs.Count > 0 && OperatingSystem.IsWindows() && !cts.IsCancellationRequested)
            {
                string reason = $"{blockedReadDirs.Count} folder(s) could not be read without Administrator privileges (e.g. '{blockedReadDirs[0]}').";
                if (await EnsureAdminWorkerAsync(reason, tracked))
                {
                    await RunTransferOnAdminWorkerAsync(tracked, kind, sourceSnapshot, destDir, copyVerify, copyDiskKinds, stripWslZone, journalDir, null, removeEmptySourceAfter, myCancel, cts.Token);
                    return;
                }
                tracked.RequiresElevation = true;
                fatal = "Requires Admin — enable Admin worker in Task list.";
            }

            if (cts.IsCancellationRequested || !ReferenceEquals(tracked.CancelCallback, myCancel))
            {
                tracked.AddLog("Worker cancelled after BuildPlan");
                Dispatcher.UIThread.Post(() =>
                {
                    UpdateStatusBar();
                    if (StatusCenterPanel.IsVisible) RenderStatusCenter();
                });
                return;
            }

            if (fatal is not null || plan is null)
            {
                string errMsg = fatal ?? "Failed to plan transfer.";
                tracked.AddLog($"Transfer blocked: {errMsg}");
                Dispatcher.UIThread.Post(() =>
                {
                    if (ReferenceEquals(tracked.CancelCallback, myCancel) && tracked.Phase == OpPhase.Running)
                        _queue.Complete(tracked.Id, succeeded: false, error: errMsg);
                    UpdateStatusBar();
                    if (StatusCenterPanel.IsVisible) RenderStatusCenter();
                    Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
                    if (_dualPaneOpen)
                        SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec, _queue.GetPendingMarkersForFolder(_secondaryTab.Path));
                    _ = AppDialogs.ShowNoticeAsync(this, "Transfer Blocked", errMsg);
                });
                return;
            }

            ConflictResolutionPolicy? conflictPolicy = null;
            if (plan.Conflicts.Count > 0)
            {
                var summary = TransferPlanner.SummarizeConflicts(plan.Conflicts);
                tracked.CurrentItem = $"Waiting for conflict resolution ({summary.TotalCount:N0})…";
                tracked.AddLog($"Waiting for conflict dialog ({summary.TotalCount:N0} conflict(s))");
                var (proceed, selectedPolicy) = await Dispatcher.UIThread.InvokeAsync(
                    () => AppDialogs.ShowConflictDialogAsync(this, summary));
                tracked.AddLog($"Conflict dialog returned (proceed={proceed}, rule={selectedPolicy.Rule}, sha256={selectedPolicy.VerifyWithSha256})");

                if (!proceed || cts.IsCancellationRequested || !ReferenceEquals(tracked.CancelCallback, myCancel))
                {
                    tracked.AddLog("Worker cancelled at conflict resolution");
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (ReferenceEquals(tracked.CancelCallback, myCancel) && tracked.Phase == OpPhase.Running)
                            _queue.Cancel(tracked.Id);
                        UpdateStatusBar();
                        if (StatusCenterPanel.IsVisible) RenderStatusCenter();
                        Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
                        if (_dualPaneOpen)
                            SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec, _queue.GetPendingMarkersForFolder(_secondaryTab.Path));
                    });
                    return;
                }
                conflictPolicy = selectedPolicy;
            }

            tracked.BytesTotal = plan.TotalBytes;
            tracked.FileCount = plan.Jobs.Count;
            if (kind == TransferKind.Move)
            {
                long roSwStart = workerSw.ElapsedMilliseconds;
                tracked.ReadOnlyCount = FastCopyEngine.CountReadOnlySources(plan);
                tracked.AddLog($"Read-only scan finished in {workerSw.ElapsedMilliseconds - roSwStart}ms (readOnly={tracked.ReadOnlyCount})");
            }
            tracked.StatsScanned = true;
            tracked.CurrentItem = plan.Jobs.Count > 0 ? Path.GetFileName(plan.Jobs[0].SourcePath) : "";

            CopyExecutionResult res;
            try
            {
                var dstDisk = OperatingSystem.IsWindows()
                    ? Win32DriveProvider.DetectDiskKind(destDir, copyDiskKinds)
                    : DiskKind.Unknown;
                var srcDisk = OperatingSystem.IsWindows() && sourceSnapshot.Length > 0
                    ? Win32DriveProvider.DetectDiskKind(sourceSnapshot[0], copyDiskKinds)
                    : dstDisk;
                var detectedDisk = TransferPlanner.BottleneckDiskKind(srcDisk, dstDisk);

                res = _copyEngine.Execute(
                    plan,
                    new CopyExecutionOptions(kind, copyVerify, detectedDisk, StripWslZoneIdentifier: stripWslZone, JournalDirectory: journalDir, ReadOnlyMode: () => tracked.ReadOnlyMode),
                    null,
                    null,
                    () => tracked.Paused,
                    prog =>
                    {
                        if (!ReferenceEquals(tracked.CancelCallback, myCancel)) return;
                        long now = Environment.TickCount64;
                        if (speedSampleTick == 0)
                        {
                            speedSampleTick = now;
                            speedSampleBytes = prog.BytesDone;
                        }
                        else if (now - speedSampleTick >= 250)
                        {
                            double dtSec = (now - speedSampleTick) / 1000.0;
                            double inst = Math.Max(0, (prog.BytesDone - speedSampleBytes) / dtSec);
                            tracked.BytesPerSecond = tracked.Paused
                                ? 0
                                : (tracked.BytesPerSecond <= 1 ? inst : tracked.BytesPerSecond * 0.65 + inst * 0.35);
                            speedSampleTick = now;
                            speedSampleBytes = prog.BytesDone;
                        }

                        tracked.BytesDone = prog.BytesDone;
                        tracked.BytesTotal = prog.BytesTotal;
                        // Prefer keeping the displayed file locked on the active slow/large file instead of
                        // ping-ponging across parallel worker threads copying tiny files alongside it.
                        bool sameFile = string.Equals(tracked.CurrentItem, prog.CurrentItem, StringComparison.Ordinal);
                        bool curFinished = tracked.CurrentFileBytesTotal > 0 && tracked.CurrentFileBytesDone >= tracked.CurrentFileBytesTotal;
                        bool curIsSlow = tracked.CurrentFileElapsedMs >= 1000;
                        if (sameFile || curFinished || !curIsSlow)
                        {
                            tracked.CurrentItem = prog.CurrentItem;
                            tracked.CurrentFileBytesDone = prog.CurrentFileBytesDone;
                            tracked.CurrentFileBytesTotal = prog.CurrentFileBytesTotal;
                            tracked.CurrentFileElapsedMs = prog.CurrentFileElapsedMs;
                        }
                    },
                    cts.Token,
                    msg => tracked.AddLog(msg),
                    conflictPolicy);

                if (res.Succeeded && removeEmptySourceAfter is not null && Directory.Exists(removeEmptySourceAfter) && !Directory.EnumerateFileSystemEntries(removeEmptySourceAfter).Any())
                {
                    tracked.AddLog($"Deleting empty merge source folder: {removeEmptySourceAfter}");
                    try { Directory.Delete(removeEmptySourceAfter); } catch (Exception ex) { tracked.AddLog($"Failed to delete merge source folder: {ex.Message}"); }
                }
            }
            catch (OperationCanceledException)
            {
                tracked.AddLog($"Transfer cancelled after {workerSw.ElapsedMilliseconds}ms");
                res = new CopyExecutionResult(false, true, 0, [], [], []);
            }
            catch (Exception ex)
            {
                tracked.AddLog($"Transfer exception after {workerSw.ElapsedMilliseconds}ms: {ex.Message}");
                res = new CopyExecutionResult(false, false, 0, [ex.Message], [], [], ex.Message);
            }

            if (OperatingSystem.IsWindows() && !res.Cancelled && (res.RequiresElevation || res.BlockedWholeSourcesForShell.Count > 0) && !cts.IsCancellationRequested)
            {
                string reason = res.ErrorMessage ?? "One or more items require Administrator privileges.";
                if (await EnsureAdminWorkerAsync(reason, tracked))
                {
                    await RunTransferOnAdminWorkerAsync(tracked, kind, sourceSnapshot, destDir, copyVerify, copyDiskKinds, stripWslZone, journalDir, conflictPolicy, removeEmptySourceAfter, myCancel, cts.Token);
                    return;
                }
                tracked.RequiresElevation = true;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(tracked.CancelCallback, myCancel) && tracked.Phase == OpPhase.Running)
                {
                    if (res.Succeeded)
                        _undo.Push(new UndoRecord(tracked.Id, UndoActionKind.Transferred, $"{kind} {title}", res.CompletedPairs, removeEmptySourceAfter is null ? [] : [removeEmptySourceAfter]));
                    if (res.Cancelled)
                        _queue.Cancel(tracked.Id);
                    else
                    {
                        tracked.FailedItems = res.FailedItems;
                        _queue.Complete(tracked.Id, res.Succeeded, res.ErrorMessage);
                        if (!res.Succeeded || res.FailedItems.Count > 0)
                            DetectLocksForFailedOperation(tracked);
                    }
                    SaveQueueStateToDisk();
                }
                InvalidateSizeCacheForPaths(sourceSnapshot);
                InvalidateSizeCacheForPath(destDir);
                if (removeEmptySourceAfter is not null)
                    InvalidateSizeCacheForPath(removeEmptySourceAfter);
                UpdateStatusBar();
                if (StatusCenterPanel.IsVisible) RenderStatusCenter();
                _ = NavigateToAsync(ActiveTab.Path, pushHistory: false);
                if (_dualPaneOpen) _ = LoadSecondaryAsync(_secondaryTab.Path);
            });
        }, cts.Token);
    }

    private async Task RunTransferOnAdminWorkerAsync(
        TrackedOperation tracked,
        TransferKind kind,
        string[] sourceSnapshot,
        string destDir,
        CopyVerifyMode copyVerify,
        Dictionary<string, string> copyDiskKinds,
        bool stripWslZone,
        string? journalDir,
        ConflictResolutionPolicy? conflictPolicy,
        string? removeEmptySourceAfter,
        Action myCancel,
        CancellationToken ct)
    {
        tracked.IsElevated = true;
        tracked.CurrentItem = "Running with Admin…";
        long speedSampleTick = 0;
        long speedSampleBytes = 0;

        var dstDisk = OperatingSystem.IsWindows()
            ? Win32DriveProvider.DetectDiskKind(destDir, copyDiskKinds)
            : DiskKind.Unknown;
        var srcDisk = OperatingSystem.IsWindows() && sourceSnapshot.Length > 0
            ? Win32DriveProvider.DetectDiskKind(sourceSnapshot[0], copyDiskKinds)
            : dstDisk;
        var detectedDisk = TransferPlanner.BottleneckDiskKind(srcDisk, dstDisk);

        var cmd = new AdminWorkerCommand
        {
            Type = AdminWorkerCommand.TypeCopyOrMove,
            OpId = tracked.Id,
            Kind = kind,
            Sources = [.. sourceSnapshot],
            DestinationDirectory = destDir,
            Verify = copyVerify,
            TargetDisk = detectedDisk,
            StripWslZoneIdentifier = stripWslZone,
            JournalDirectory = journalDir,
            ReadOnlyMode = tracked.ReadOnlyMode,
            ConflictRule = conflictPolicy?.Rule,
            VerifyConflictsWithSha256 = conflictPolicy?.VerifyWithSha256 ?? false,
            RemoveEmptySourceAfter = removeEmptySourceAfter,
        };

        var ev = await _adminWorker.RunJobAsync(cmd, new AdminJobCallbacks(
            OnLog: msg => tracked.AddLog(msg),
            OnStats: (bytesTotal, filesTotal, currentItem) =>
            {
                tracked.BytesTotal = bytesTotal;
                tracked.FileCount = filesTotal;
                tracked.StatsScanned = true;
                tracked.CurrentItem = currentItem;
            },
            OnProgress: prog =>
            {
                if (!ReferenceEquals(tracked.CancelCallback, myCancel)) return;
                long now = Environment.TickCount64;
                if (speedSampleTick == 0)
                {
                    speedSampleTick = now;
                    speedSampleBytes = prog.BytesDone;
                }
                else if (now - speedSampleTick >= 250)
                {
                    double dtSec = (now - speedSampleTick) / 1000.0;
                    double inst = Math.Max(0, (prog.BytesDone - speedSampleBytes) / dtSec);
                    tracked.BytesPerSecond = tracked.Paused
                        ? 0
                        : (tracked.BytesPerSecond <= 1 ? inst : tracked.BytesPerSecond * 0.65 + inst * 0.35);
                    speedSampleTick = now;
                    speedSampleBytes = prog.BytesDone;
                }

                tracked.BytesDone = prog.BytesDone;
                tracked.BytesTotal = prog.BytesTotal;
                if (!string.IsNullOrEmpty(prog.CurrentItem))
                    tracked.CurrentItem = prog.CurrentItem;
                tracked.CurrentFileBytesDone = prog.CurrentFileBytesDone;
                tracked.CurrentFileBytesTotal = prog.CurrentFileBytesTotal;
                tracked.CurrentFileElapsedMs = prog.CurrentFileElapsedMs;
            },
            OnCompleted: null,
            OnNeedsConflicts: async s =>
            {
                tracked.CurrentItem = $"Waiting for conflict resolution ({s.TotalCount:N0})…";
                tracked.AddLog($"Admin worker waiting for conflict dialog ({s.TotalCount:N0} conflict(s))");
                var summary = new ConflictSummary(
                    s.TotalCount,
                    s.IdenticalCount,
                    s.SourceNewerCount,
                    s.SourceOlderCount,
                    s.DifferentSizeCount,
                    s.SingleFileName,
                    s.SingleSourceSize,
                    s.SingleDestinationSize,
                    s.SingleSourceModifiedUtcTicks.HasValue ? new DateTimeOffset(s.SingleSourceModifiedUtcTicks.Value, TimeSpan.Zero) : null,
                    s.SingleDestinationModifiedUtcTicks.HasValue ? new DateTimeOffset(s.SingleDestinationModifiedUtcTicks.Value, TimeSpan.Zero) : null);
                var (proceed, selectedPolicy) = await Dispatcher.UIThread.InvokeAsync(
                    () => AppDialogs.ShowConflictDialogAsync(this, summary));
                tracked.AddLog($"Conflict dialog returned (proceed={proceed}, rule={selectedPolicy.Rule}, sha256={selectedPolicy.VerifyWithSha256})");
                return (proceed, selectedPolicy);
            }), ct);

        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(tracked.CancelCallback, myCancel) && tracked.Phase == OpPhase.Running)
            {
                if (ev.Succeeded)
                {
                    var pairs = ev.CompletedPairs.Select(p => (p.From, p.To)).ToList();
                    _undo.Push(new UndoRecord(tracked.Id, UndoActionKind.Transferred, $"{kind} {tracked.Title}", pairs, removeEmptySourceAfter is null ? [] : [removeEmptySourceAfter]));
                }
                if (ev.Cancelled)
                    _queue.Cancel(tracked.Id);
                else
                {
                    tracked.FailedItems = ev.FailedItems;
                    _queue.Complete(tracked.Id, ev.Succeeded, ev.ErrorMessage);
                    if (!ev.Succeeded || ev.FailedItems.Count > 0)
                        DetectLocksForFailedOperation(tracked);
                }
                SaveQueueStateToDisk();
            }
            InvalidateSizeCacheForPaths(sourceSnapshot);
            InvalidateSizeCacheForPath(destDir);
            if (removeEmptySourceAfter is not null)
                InvalidateSizeCacheForPath(removeEmptySourceAfter);
            UpdateStatusBar();
            if (StatusCenterPanel.IsVisible) RenderStatusCenter();
            _ = NavigateToAsync(ActiveTab.Path, pushHistory: false);
            if (_dualPaneOpen) _ = LoadSecondaryAsync(_secondaryTab.Path);
        });
    }

    private void EnqueueTransferInternal(
        TransferKind kind,
        IReadOnlyList<string> sources,
        string destDir,
        string? removeEmptySourceAfter,
        bool startPaused,
        long seededBytesTotal = 0,
        int seededFileCount = 0,
        bool seededStatsScanned = false,
        int seededReadOnlyCount = 0,
        ReadOnlyPolicy seededReadOnlyMode = ReadOnlyPolicy.RemoveAttribute)
    {
        // Snapshot inputs so clipboard/UI mutations cannot race the background worker
        string[] sourceSnapshot = sources.ToArray();
        var opKind = kind == TransferKind.Copy ? OpKind.Copy : OpKind.Move;
        string title = sourceSnapshot.Length == 1 ? Path.GetFileName(sourceSnapshot[0].TrimEnd('\\', '/')) : $"{sourceSnapshot.Length} items";

        TrackedOperation? tracked = null;
        bool workerStarted = false;
        void OnStartTransfer()
        {
            if (workerStarted || tracked is null) return;
            workerStarted = true;
            StartTransferWorker(tracked, kind, sourceSnapshot, destDir, removeEmptySourceAfter);
        }

        // Enqueue immediately on the UI thread so the job appears in Status Center with zero freeze
        tracked = startPaused
            ? _queue.EnqueuePaused(opKind, title, sourceSnapshot, destDir, OnStartTransfer, seededBytesTotal, seededFileCount, seededStatsScanned, seededReadOnlyCount, seededReadOnlyMode)
            : _queue.Enqueue(opKind, title, sourceSnapshot, destDir, onStart: OnStartTransfer);
        tracked.MergeSourceFolder = removeEmptySourceAfter;
        if (!startPaused && tracked.Phase == OpPhase.Running && !workerStarted)
            OnStartTransfer();
        if (tracked.Phase == OpPhase.Queued && (!tracked.StatsScanned || startPaused))
        {
            if (!startPaused)
                tracked.CurrentItem = "Waiting in queue";
            var queuedRef = tracked;
            _ = Task.Run(() =>
            {
                try
                {
                    var previewPlan = _copyEngine.BuildPlan(kind, sourceSnapshot, destDir, out string? previewFatal);
                    if (previewFatal is null && previewPlan is not null)
                    {
                        queuedRef.BytesTotal = previewPlan.TotalBytes;
                        queuedRef.FileCount = previewPlan.Jobs.Count;
                        if (kind == TransferKind.Move)
                            queuedRef.ReadOnlyCount = FastCopyEngine.CountReadOnlySources(previewPlan);
                        queuedRef.StatsScanned = true;
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (StatusCenterPanel.IsVisible && !_queueDragInFlight)
                                RenderStatusCenter();
                        });
                    }
                }
                catch
                {
                    // Best-effort queued stats preview
                }
            });
        }

        UpdateStatusBar();
        if (StatusCenterPanel.IsVisible) RenderStatusCenter();
        if (!startPaused) SaveQueueStateToDisk();
        Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
        if (_dualPaneOpen)
            SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec, _queue.GetPendingMarkersForFolder(_secondaryTab.Path));
    }

    private void SeedHistory()
    {
        if (_demoMode) return;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (_settings.AddressHistory.Count > 0)
        {
            for (int i = 0; i < _settings.AddressHistory.Count; i++)
            {
                string hp = _settings.AddressHistory[i];
                if (!string.IsNullOrWhiteSpace(hp))
                    _history.Add(new FolderVisit(hp, now - i * 1000L, 1));
            }
            return;
        }
        void AddIfExists(string? p, long ageMs, uint count)
        {
            if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p))
                _history.Add(new FolderVisit(p, now - ageMs, count));
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        AddIfExists(userProfile, 5000, 10);
        AddIfExists(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), 4500, 6);
        AddIfExists(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), 4000, 7);
        if (!string.IsNullOrEmpty(userProfile))
            AddIfExists(Path.Combine(userProfile, "Downloads"), 3500, 5);
        foreach (var pin in _settings.PinnedFolders)
            AddIfExists(pin, 3000, 4);
    }

    private bool ResolveIsDark() => _settings.Theme switch
    {
        ThemePreference.Light => false,
        ThemePreference.Dark => true,
        _ => (ActualThemeVariant ?? Application.Current?.ActualThemeVariant) == ThemeVariant.Dark,
    };

    private void SyncThemeVisuals()
    {
        _isDark = ResolveIsDark();
        Canvas.IsDarkTheme = _isDark;
        SecondaryCanvas.IsDarkTheme = _isDark;
        RenderTabs();
        BuildQuickAccess();
        RenderPins();
        RenderDrives();
        if (_tabs.Count > 0) RenderBreadcrumbs(ActiveTab.Path);
        UpdateViewButtonsState();
        UpdateToolbarIcons();
        UpdateActivePaneOutline();
        if (StatusCenterPanel.IsVisible)
            RenderStatusCenter();
    }

    private void PinCurrentFolder()
    {
        string path = ActiveTab.Path;
        if (string.IsNullOrWhiteSpace(path)) return;
        if (_pins.IsPinned(path))
        {
            StatusMessage.Text = "Folder is already pinned.";
            return;
        }
        _pins.AddPin(path);
        _settings.PinnedFolders = _pins.Pins.Select(p => p.Path).ToList();
        if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
        RenderPins();
        StatusMessage.Text = $"Pinned: {GetTabTitle(path)}";
    }

    private void RenderPins()
    {
        PinnedHost.Children.Clear();
        var pins = _pins.GetDisambiguatedPins();
        if (pins.Count == 0)
        {
            PinnedHost.Children.Add(new TextBlock
            {
                Text = "Pin folders with Ctrl+D",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.Parse(_isDark ? "#6B7686" : "#64748B")),
                Margin = new Thickness(8, 2, 0, 2)
            });
            return;
        }

        var textPrimary = new SolidColorBrush(Color.Parse(_isDark ? "#E6EDF3" : "#18202B"));
        var pinAccent = new SolidColorBrush(Color.Parse(_isDark ? "#60A5FA" : "#2563EB"));
        var closeBrush = new SolidColorBrush(Color.Parse(_isDark ? "#8B96A5" : "#5B6675"));

        foreach (var (pinPath, rawLabel) in pins)
        {
            string capturedPath = pinPath;
            string label = string.IsNullOrWhiteSpace(rawLabel) ? pinPath : rawLabel;
            if (label.Length == 3 && char.IsAsciiLetter(label[0]) && label[1] == ':' && label[2] == '\\')
            {
                char letter = char.ToUpperInvariant(label[0]);
                var drive = _drives.FirstOrDefault(d => char.ToUpperInvariant(d.Letter) == letter);
                if (drive is not null && !string.IsNullOrWhiteSpace(drive.Label))
                    label = $"{drive.Label} ({drive.Letter}:)";
            }

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,8,*,Auto") };
            row.Children.Add(LucideIcon.Create(LucideIcon.Pin, 13, pinAccent));

            var txt = new TextBlock
            {
                Text = label,
                FontSize = 12.2,
                Foreground = textPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(txt, 2);
            row.Children.Add(txt);

            var unpin = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(4),
                Background = Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Center,
                Child = LucideIcon.Create(LucideIcon.Close, 10, closeBrush, 1.8)
            };
            ToolTip.SetTip(unpin, "Unpin folder");
            unpin.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                if (_pins.RemovePin(capturedPath))
                {
                    _settings.PinnedFolders = _pins.Pins.Select(p => p.Path).ToList();
                    if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
                    RenderPins();
                }
            };
            Grid.SetColumn(unpin, 3);
            row.Children.Add(unpin);

            var btn = new Button
            {
                Content = row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(8, 4),
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Transparent,
            };
            ToolTip.SetTip(btn, pinPath);
            btn.Click += (_, _) => _ = NavigateActivePaneAsync(capturedPath, pushHistory: true);
            AttachSidebarContextMenu(btn, capturedPath);
            PinnedHost.Children.Add(btn);
        }
    }

    private void UpdateToolbarIcons()
    {
        var iconFg = new SolidColorBrush(Color.Parse(_isDark ? "#CBD5E1" : "#334155"));
        var activeBg = new SolidColorBrush(Color.Parse(_isDark ? "#1D3557" : "#DBEAFE"));
        var activeFg = new SolidColorBrush(Color.Parse(_isDark ? "#60A5FA" : "#2563EB"));

        void SetIconFg(Button btn, IBrush fg)
        {
            LucideIcon.SetStroke(btn.Content, fg);
        }

        bool hasTab = _tabs.Count > 0;
        BackButton.IsEnabled = hasTab && ActivePaneTab.BackStack.Count > 0;
        ForwardButton.IsEnabled = hasTab && ActivePaneTab.ForwardStack.Count > 0;

        SetIconFg(NewTabButton, iconFg);
        SetIconFg(BackButton, iconFg);
        SetIconFg(ForwardButton, iconFg);
        SetIconFg(UpButton, iconFg);
        SetIconFg(RefreshButton, iconFg);
        SetIconFg(BulkRenameButton, iconFg);
        SetIconFg(PinCurrentButton, iconFg);
        SetIconFg(SidebarModeToggleButton, iconFg);
        SidebarModeIcon.Data = Geometry.Parse(_settings.SidebarFolderTree
            ? LucideIcon.GridMd
            : LucideIcon.List);
        ToolTip.SetTip(SidebarModeToggleButton, _settings.SidebarFolderTree ? "Switch to Drive Cards" : "Switch to Folder Tree");
        SetIconFg(ThemeButton, iconFg);
        SetIconFg(SettingsButton, iconFg);

        FolderSizeToggleButton.Background = _settings.ShowFolderSizeColumns ? activeBg : Brushes.Transparent;
        var fsFg = _settings.ShowFolderSizeColumns ? activeFg : iconFg;
        FolderSizeBarIcon.Stroke = fsFg;

        DualPaneButton.Background = _dualPaneOpen ? activeBg : Brushes.Transparent;
        SetIconFg(DualPaneButton, _dualPaneOpen ? activeFg : iconFg);

        PreviewPaneButton.Background = _previewPaneOpen ? activeBg : Brushes.Transparent;
        SetIconFg(PreviewPaneButton, _previewPaneOpen ? activeFg : iconFg);
        SetIconFg(ClosePreviewPaneButton, iconFg);
        SetIconFg(CloseStatusCenterButton, iconFg);

        bool searchActive = _tabs.Count > 0 && ActivePaneTab.RecursiveSearchActive;
        SearchButton.Background = searchActive ? activeBg : Brushes.Transparent;
        SetIconFg(SearchButton, searchActive ? activeFg : iconFg);

        ThemeIcon.Data = Geometry.Parse(_isDark
            ? LucideIcon.ThemeSun
            : LucideIcon.ThemeMoon);
    }

    private void OpenColumnChooserMenu(FileCanvas anchorCanvas)
    {
        _activeContextMenu?.Close();
        var menu = new ContextMenu();
        var accentBrush = AppDialogs.ResolveThemeBrushForDark("SeAccent", _isDark);

        MenuItem MakeColItem(string label, bool isChecked, Action onToggle, bool isEnabled = true)
        {
            var icon = new Viewbox
            {
                Width = 14,
                Height = 14,
                Stretch = Stretch.Uniform,
                IsVisible = isChecked,
                Child = LucideIcon.Create("M20 6L9 17L4 12", 14, accentBrush, 2.2)
            };
            var item = new MenuItem
            {
                Header = label,
                Icon = icon,
                IsEnabled = isEnabled
            };
            if (isEnabled)
            {
                item.Click += (_, _) =>
                {
                    onToggle();
                    if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
                };
            }
            return item;
        }

        menu.Items.Add(MakeColItem("Name", isChecked: true, onToggle: () => { }, isEnabled: false));
        menu.Items.Add(MakeColItem("Type", _settings.ShowTypeColumn, () =>
        {
            _settings.ShowTypeColumn = !_settings.ShowTypeColumn;
            Canvas.ShowTypeColumn = _settings.ShowTypeColumn;
            SecondaryCanvas.ShowTypeColumn = _settings.ShowTypeColumn;
        }));
        menu.Items.Add(MakeColItem("Size", _settings.ShowSizeColumn, () =>
        {
            _settings.ShowSizeColumn = !_settings.ShowSizeColumn;
            Canvas.ShowSizeColumn = _settings.ShowSizeColumn;
            SecondaryCanvas.ShowSizeColumn = _settings.ShowSizeColumn;
        }));
        menu.Items.Add(MakeColItem("Allocated & % of Parent", _settings.ShowFolderSizeColumns, () =>
        {
            ToggleFolderSizeColumns();
        }));
        menu.Items.Add(MakeColItem("Modified", _settings.ShowModifiedColumn, () =>
        {
            _settings.ShowModifiedColumn = !_settings.ShowModifiedColumn;
            Canvas.ShowModifiedColumn = _settings.ShowModifiedColumn;
            SecondaryCanvas.ShowModifiedColumn = _settings.ShowModifiedColumn;
        }));
        menu.Items.Add(MakeColItem("Created", _settings.ShowCreatedColumn, () =>
        {
            _settings.ShowCreatedColumn = !_settings.ShowCreatedColumn;
            Canvas.ShowCreatedColumn = _settings.ShowCreatedColumn;
            SecondaryCanvas.ShowCreatedColumn = _settings.ShowCreatedColumn;
        }));
        menu.Items.Add(MakeColItem("Extension", _settings.ShowExtensionColumn, () =>
        {
            _settings.ShowExtensionColumn = !_settings.ShowExtensionColumn;
            Canvas.ShowExtensionColumn = _settings.ShowExtensionColumn;
            SecondaryCanvas.ShowExtensionColumn = _settings.ShowExtensionColumn;
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeColItem("Duration", _settings.ShowDurationColumn, () =>
        {
            _settings.ShowDurationColumn = !_settings.ShowDurationColumn;
            Canvas.ShowDurationColumn = _settings.ShowDurationColumn;
            SecondaryCanvas.ShowDurationColumn = _settings.ShowDurationColumn;
            if (_settings.ShowDurationColumn) StartExtraColumnMetadataScan(ActiveTab, Canvas);
        }));
        menu.Items.Add(MakeColItem("Resolution", _settings.ShowResolutionColumn, () =>
        {
            _settings.ShowResolutionColumn = !_settings.ShowResolutionColumn;
            Canvas.ShowResolutionColumn = _settings.ShowResolutionColumn;
            SecondaryCanvas.ShowResolutionColumn = _settings.ShowResolutionColumn;
            if (_settings.ShowResolutionColumn) StartExtraColumnMetadataScan(ActiveTab, Canvas);
        }));
        menu.Items.Add(MakeColItem("Codec", _settings.ShowCodecColumn, () =>
        {
            _settings.ShowCodecColumn = !_settings.ShowCodecColumn;
            Canvas.ShowCodecColumn = _settings.ShowCodecColumn;
            SecondaryCanvas.ShowCodecColumn = _settings.ShowCodecColumn;
            if (_settings.ShowCodecColumn) StartExtraColumnMetadataScan(ActiveTab, Canvas);
        }));
        menu.Items.Add(MakeColItem("Bitrate", _settings.ShowBitrateColumn, () =>
        {
            _settings.ShowBitrateColumn = !_settings.ShowBitrateColumn;
            Canvas.ShowBitrateColumn = _settings.ShowBitrateColumn;
            SecondaryCanvas.ShowBitrateColumn = _settings.ShowBitrateColumn;
            if (_settings.ShowBitrateColumn) StartExtraColumnMetadataScan(ActiveTab, Canvas);
        }));
        menu.Items.Add(MakeColItem("EXIF Date Taken", _settings.ShowExifDateTakenColumn, () =>
        {
            _settings.ShowExifDateTakenColumn = !_settings.ShowExifDateTakenColumn;
            Canvas.ShowExifDateTakenColumn = _settings.ShowExifDateTakenColumn;
            SecondaryCanvas.ShowExifDateTakenColumn = _settings.ShowExifDateTakenColumn;
            if (_settings.ShowExifDateTakenColumn) StartExtraColumnMetadataScan(ActiveTab, Canvas);
        }));
        menu.Items.Add(MakeColItem("EXIF Camera", _settings.ShowExifCameraColumn, () =>
        {
            _settings.ShowExifCameraColumn = !_settings.ShowExifCameraColumn;
            Canvas.ShowExifCameraColumn = _settings.ShowExifCameraColumn;
            SecondaryCanvas.ShowExifCameraColumn = _settings.ShowExifCameraColumn;
            if (_settings.ShowExifCameraColumn) StartExtraColumnMetadataScan(ActiveTab, Canvas);
        }));

        menu.Closed += (_, _) => { if (ReferenceEquals(_activeContextMenu, menu)) _activeContextMenu = null; };
        _activeContextMenu = menu;
        menu.Open(anchorCanvas);
    }

    private CancellationTokenSource? _extraColCts;

    private bool AnyLazyExtraColumnEnabled =>
        _settings.ShowDurationColumn
        || _settings.ShowResolutionColumn
        || _settings.ShowCodecColumn
        || _settings.ShowBitrateColumn
        || _settings.ShowExifDateTakenColumn
        || _settings.ShowExifCameraColumn;

    private void StartExtraColumnMetadataScan(TabState tab, FileCanvas targetCanvas)
    {
        if (_demoMode || !AnyLazyExtraColumnEnabled || string.IsNullOrWhiteSpace(tab.Path) || tab.Catalog.VisibleCount == 0)
        {
            targetCanvas.SetExtraColumnMetadata(null);
            return;
        }

        _extraColCts?.Cancel();
        _extraColCts?.Dispose();
        var cts = new CancellationTokenSource();
        _extraColCts = cts;
        var ct = cts.Token;

        string dir = tab.Path;
        bool needDur = _settings.ShowDurationColumn;
        bool needRes = _settings.ShowResolutionColumn;
        bool needCodec = _settings.ShowCodecColumn;
        bool needBitrate = _settings.ShowBitrateColumn;
        bool needExif = _settings.ShowExifDateTakenColumn || _settings.ShowExifCameraColumn;

        var items = new List<(string Name, string FullPath, string Ext, long Size)>();
        for (int i = 0; i < tab.Catalog.VisibleCount; i++)
        {
            ref readonly var e = ref tab.Catalog.GetVisibleEntry(i);
            if (e.IsDirectory || e.IsCloudPlaceholder) continue;
            string ext = e.ExtensionId == 0 ? "" : tab.Catalog.Extensions.GetExtension(e.ExtensionId);
            string name = tab.Catalog.GetNameString(in e);
            items.Add((name, Path.Combine(dir, name), ext, e.Size));
        }

        targetCanvas.SetExtraColumnMetadata(null);
        if (items.Count == 0) return;

        _ = Task.Run(async () =>
        {
            var results = new Dictionary<string, SharpExplorer.Core.Cache.ExtraColumnMetadata>(StringComparer.OrdinalIgnoreCase);
            long lastPost = Environment.TickCount64;

            for (int i = 0; i < items.Count && !ct.IsCancellationRequested; i++)
            {
                var (name, fullPath, ext, size) = items[i];
                bool isImage = SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension(ext);
                bool isVideo = !isImage && SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedVideoExtension(ext);
                bool isMedia = isVideo || SharpExplorer.Core.Cache.MediaDurationReader.IsMediaExtension(ext);

                string durStr = "", resStr = "", codecStr = "", bitrateStr = "", takenStr = "", camStr = "";

                if (isImage && (needRes || needExif))
                {
                    if (SharpExplorer.Core.Cache.MediaAndExifMetadataReader.TryReadImageMetadata(
                            fullPath, needRes, needExif, out int iw, out int ih, out string dt, out string cam))
                    {
                        if (needRes && iw > 0 && ih > 0) resStr = $"{iw}×{ih}";
                        if (_settings.ShowExifDateTakenColumn) takenStr = dt;
                        if (_settings.ShowExifCameraColumn) camStr = cam;
                    }
                }
                else if (isMedia && (needDur || needRes || needCodec || needBitrate))
                {
                    double durSec = 0;
                    if ((needDur || needBitrate) && SharpExplorer.Core.Cache.MediaDurationReader.TryReadDurationSeconds(fullPath, out durSec) && durSec > 0)
                    {
                        if (needDur) durStr = SharpExplorer.Core.Cache.VideoPreviewHelper.FormatTimestamp(durSec);
                        if (needBitrate && size > 0)
                            bitrateStr = SharpExplorer.Core.Cache.MediaAndExifMetadataReader.FormatBitrate((long)(size * 8.0 / durSec));
                    }
                    if ((needCodec || (needRes && isVideo) || (needDur && durStr.Length == 0)) && _videoPreview.IsAvailable)
                    {
                        var meta = await _videoPreview.ProbeMetadataAsync(fullPath, ct).ConfigureAwait(false);
                        if (meta is { } m)
                        {
                            if (needDur && durStr.Length == 0 && m.DurationSeconds > 0)
                                durStr = SharpExplorer.Core.Cache.VideoPreviewHelper.FormatTimestamp(m.DurationSeconds);
                            if (needBitrate && bitrateStr.Length == 0 && m.DurationSeconds > 0 && size > 0)
                                bitrateStr = SharpExplorer.Core.Cache.MediaAndExifMetadataReader.FormatBitrate((long)(size * 8.0 / m.DurationSeconds));
                            if (needRes && m.Width > 0 && m.Height > 0)
                                resStr = $"{m.Width}×{m.Height}";
                            if (needCodec && !string.IsNullOrEmpty(m.Codec))
                                codecStr = m.Codec.ToUpperInvariant();
                        }
                    }
                }

                if (durStr.Length > 0 || resStr.Length > 0 || codecStr.Length > 0
                    || bitrateStr.Length > 0 || takenStr.Length > 0 || camStr.Length > 0)
                {
                    results[name] = new SharpExplorer.Core.Cache.ExtraColumnMetadata(durStr, resStr, codecStr, bitrateStr, takenStr, camStr);
                }

                long now = Environment.TickCount64;
                if (now - lastPost >= 150)
                {
                    lastPost = now;
                    var snap = new Dictionary<string, SharpExplorer.Core.Cache.ExtraColumnMetadata>(results, StringComparer.OrdinalIgnoreCase);
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!ct.IsCancellationRequested && ReferenceEquals(tab, ActiveTab))
                            targetCanvas.SetExtraColumnMetadata(snap);
                    });
                }
            }

            if (!ct.IsCancellationRequested)
            {
                var finalSnap = new Dictionary<string, SharpExplorer.Core.Cache.ExtraColumnMetadata>(results, StringComparer.OrdinalIgnoreCase);
                Dispatcher.UIThread.Post(() =>
                {
                    if (!ct.IsCancellationRequested && ReferenceEquals(tab, ActiveTab))
                        targetCanvas.SetExtraColumnMetadata(finalSnap);
                });
            }
        }, ct);
    }

    private void OpenNewItemMenu()
    {
        bool useSec = _dualPaneOpen && _secondaryActive;
        var tab = useSec ? _secondaryTab : ActiveTab;
        var targetCanvas = useSec ? SecondaryCanvas : Canvas;
        if (string.IsNullOrWhiteSpace(tab.Path) || tab.ArchivePath is not null)
            return;

        _activeContextMenu?.Close();
        var menu = new ContextMenu
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft
        };
        menu.Items.Add(BuildMenuItem("New Folder", () => _ = StartNewFolderInlineAsync(tab, useSec, targetCanvas),
            LucideIcon.Folder, new KeyGesture(Key.N, KeyModifiers.Control | KeyModifiers.Shift)));
        menu.Items.Add(BuildMenuItem("New Text File", () => _ = StartNewTextFileInlineAsync(tab, useSec, targetCanvas),
            LucideIcon.File));
        menu.Closed += (_, _) => { if (ReferenceEquals(_activeContextMenu, menu)) _activeContextMenu = null; };
        _activeContextMenu = menu;
        menu.Open(NewItemButton);
    }

    private void SetViewSelection(ViewMode mode, ThumbnailSize? thumbSize = null)
    {
        Canvas.ViewMode = mode;
        SecondaryCanvas.ViewMode = mode;
        if (_tabs.Count > 0)
            ActiveTab.ViewMode = mode;
        if (thumbSize is { } sz)
        {
            Canvas.GridThumbnailSize = sz;
            SecondaryCanvas.GridThumbnailSize = sz;
            if (_tabs.Count > 0)
                ActiveTab.GridThumbnailSize = sz;
        }
        Canvas.ScrollSelectedToTop();
        SecondaryCanvas.ScrollSelectedToTop();
        _settings.DefaultView = mode;
        UpdateViewButtonsState();
        ScheduleVideoFourFrameQueue();
    }

    private void UpdateViewButtonsState()
    {
        var activeBg = new SolidColorBrush(Color.Parse(_isDark ? "#1D3557" : "#DBEAFE"));
        var activeFg = new SolidColorBrush(Color.Parse(_isDark ? "#60A5FA" : "#2563EB"));
        var inactiveFg = new SolidColorBrush(Color.Parse(_isDark ? "#8B96A5" : "#5B6675"));

        void Apply(Button btn, bool active)
        {
            btn.Background = active ? activeBg : Brushes.Transparent;
            LucideIcon.SetStroke(btn.Content, active ? activeFg : inactiveFg);
        }

        bool isGrid = Canvas.ViewMode is ViewMode.GridTiles or ViewMode.GridCards or ViewMode.GridPhotos;
        Apply(ViewDetailsButton, Canvas.ViewMode == ViewMode.Details);
        Apply(ViewListButton, Canvas.ViewMode == ViewMode.GridList);
        Apply(ViewGridSmallButton, isGrid && Canvas.GridThumbnailSize == ThumbnailSize.Small);
        Apply(ViewGridMediumButton, isGrid && Canvas.GridThumbnailSize == ThumbnailSize.Medium);
        Apply(ViewGridLargeButton, isGrid && Canvas.GridThumbnailSize == ThumbnailSize.Large);
        LargeThumbSliderPanel.IsVisible = isGrid && Canvas.GridThumbnailSize == ThumbnailSize.Large;
    }

    private void ToggleTheme()
    {
        _settings.Theme = _isDark ? ThemePreference.Light : ThemePreference.Dark;
        App.ApplyTheme(_settings.Theme);
        SyncThemeVisuals();
    }

    private void AddTab(string initialPath, bool navigate)
    {
        var tab = new TabState
        {
            Path = initialPath,
            Title = GetTabTitle(initialPath),
            ViewMode = _settings.DefaultView,
            GridThumbnailSize = Canvas.GridThumbnailSize,
            Filter =
            {
                ShowHidden = _settings.ShowHidden,
                ShowSystem = _settings.ShowSystemFiles,
                ShowDotFiles = _settings.ShowDotFiles
            }
        };
        _tabs.Add(tab);
        _activeTabIndex = _tabs.Count - 1;
        ApplyDualPaneLayout();
        RenderTabs();
        if (navigate)
            _ = NavigateToAsync(initialPath, pushHistory: false);
    }

    private void CloseTab(int index)
    {
        if (_tabs.Count <= 1) return;
        _tabs.RemoveAt(index);
        if (_activeTabIndex >= _tabs.Count) _activeTabIndex = _tabs.Count - 1;
        RenderTabs();
        BindActiveTab();
    }

    private void EnsureTabScanAnimTimer()
    {
        if (_tabScanBars.Count == 0)
        {
            _tabScanAnimTimer?.Stop();
            return;
        }
        if (_tabScanAnimTimer is null)
        {
            _tabScanAnimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            _tabScanAnimTimer.Tick += (_, _) =>
            {
                if (_tabScanBars.Count == 0)
                {
                    _tabScanAnimTimer?.Stop();
                    return;
                }
                _tabScanAnimPhase += 0.55;
                for (int i = 0; i < _tabScanBars.Count; i++)
                {
                    var (b1, b2, b3) = _tabScanBars[i];
                    b1.Height = 3.5 + (Math.Sin(_tabScanAnimPhase) + 1.0) * 3.8;
                    b2.Height = 3.5 + (Math.Sin(_tabScanAnimPhase + 2.1) + 1.0) * 3.8;
                    b3.Height = 3.5 + (Math.Sin(_tabScanAnimPhase + 4.2) + 1.0) * 3.8;
                }
            };
        }
        if (!_tabScanAnimTimer.IsEnabled)
            _tabScanAnimTimer.Start();
    }

    private void RenderTabs()
    {
        TabsHost.Children.Clear();
        _tabScanBars.Clear();
        var activeBg = new SolidColorBrush(Color.Parse(_isDark ? "#161B22" : "#FFFFFF"));
        var inactiveBg = new SolidColorBrush(Color.Parse(_isDark ? "#121720" : "#D8E1EC"));
        var activeBorder = new SolidColorBrush(Color.Parse(_isDark ? "#2C3542" : "#CBD5E1"));
        var inactiveBorder = new SolidColorBrush(Color.Parse(_isDark ? "#232C3A" : "#C4CFDE"));
        var activeText = new SolidColorBrush(Color.Parse(_isDark ? "#E6EDF3" : "#18202B"));
        var inactiveText = new SolidColorBrush(Color.Parse(_isDark ? "#9CA7B7" : "#3B4654"));
        var folderBrush = new SolidColorBrush(Color.Parse(_isDark ? "#F5B942" : "#D98A16"));
        var closeBrush = new SolidColorBrush(Color.Parse(_isDark ? "#8B96A5" : "#5B6675"));
        var dropAccentBrush = AppDialogs.ResolveThemeBrush("SeAccent", this);
        var tabIndicators = new List<(Border Left, Border Right)>(_tabs.Count);

        void UpdateTabDropIndicators(int insertIdx, int fromIdx)
        {
            for (int k = 0; k < tabIndicators.Count; k++)
            {
                tabIndicators[k].Left.IsVisible = false;
                tabIndicators[k].Right.IsVisible = false;
            }
            if (insertIdx < 0 || insertIdx == fromIdx || insertIdx == fromIdx + 1)
                return;
            if (insertIdx < tabIndicators.Count)
                tabIndicators[insertIdx].Left.IsVisible = true;
            else if (tabIndicators.Count > 0)
                tabIndicators[^1].Right.IsVisible = true;
        }

        for (int i = 0; i < _tabs.Count; i++)
        {
            int idx = i;
            bool active = i == _activeTabIndex;

            var inner = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,8,*,Auto,Auto") };
            var tabFolder = LucideIcon.Create(LucideIcon.Folder, 14, folderBrush);
            tabFolder.Opacity = active ? 1.0 : 0.82;
            inner.Children.Add(tabFolder);

            var tabItem = _tabs[i];
            bool isTabSizeScanning = false;
            if (_settings.ShowFolderSizeColumns && !string.IsNullOrWhiteSpace(tabItem.Path))
            {
                string tKey = NormalizeSizeCacheKey(tabItem.Path);
                lock (_sizeNodeCache)
                    isTabSizeScanning = _activeSizeScans.ContainsKey(tKey);
            }
            bool showSplitTitle = tabItem.DualPaneOpen && tabItem.SecondaryTab is not null && !string.IsNullOrWhiteSpace(tabItem.SecondaryTab.Path);
            string displayTitle = showSplitTitle
                ? $"{tabItem.Title}  ⇄  {GetTabTitle(tabItem.SecondaryTab!.Path)}"
                : tabItem.Title;

            var titleText = new TextBlock
            {
                Text = displayTitle,
                FontSize = 12.2,
                FontWeight = active ? FontWeight.SemiBold : FontWeight.Medium,
                Foreground = active ? activeText : inactiveText,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(titleText, 2);
            inner.Children.Add(titleText);

            if (isTabSizeScanning)
            {
                var b1 = new Border { Width = 2.2, Height = 6, CornerRadius = new CornerRadius(1), Background = dropAccentBrush, VerticalAlignment = VerticalAlignment.Bottom };
                var b2 = new Border { Width = 2.2, Height = 10, CornerRadius = new CornerRadius(1), Background = dropAccentBrush, VerticalAlignment = VerticalAlignment.Bottom };
                var b3 = new Border { Width = 2.2, Height = 5, CornerRadius = new CornerRadius(1), Background = dropAccentBrush, VerticalAlignment = VerticalAlignment.Bottom };
                _tabScanBars.Add((b1, b2, b3));
                var barsHost = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 1.6,
                    Height = 12,
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { b1, b2, b3 }
                };
                ToolTip.SetTip(barsHost, "Analyzing folder sizes…");
                Grid.SetColumn(barsHost, 3);
                inner.Children.Add(barsHost);
            }

            if (_tabs.Count > 1)
            {
                var closeIcon = new Border
                {
                    Width = 18,
                    Height = 18,
                    CornerRadius = new CornerRadius(4),
                    Margin = new Thickness(6, 0, 0, 0),
                    Background = Brushes.Transparent,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = LucideIcon.Create(LucideIcon.Close, 10, closeBrush, 1.8)
                };
                closeIcon.PointerPressed += (_, e) =>
                {
                    e.Handled = true;
                    CloseTab(idx);
                };
                Grid.SetColumn(closeIcon, 4);
                inner.Children.Add(closeIcon);
            }

            var btn = new Button
            {
                Classes = { "tab-btn" },
                MinWidth = 156,
                MaxWidth = showSplitTitle ? 360 : 240,
                Height = active ? 34 : 31,
                Margin = active ? new Thickness(0, 0, 0, -1) : new Thickness(0, 3, 0, 0),
                Padding = new Thickness(11, 0, 7, 0),
                CornerRadius = new CornerRadius(8, 8, 0, 0),
                BorderThickness = new Thickness(1, active ? 1.5 : 1, 1, 0),
                BorderBrush = active ? activeBorder : inactiveBorder,
                Background = active ? activeBg : inactiveBg,
                Content = inner
            };
            ToolTip.SetTip(btn, showSplitTitle
                ? $"{tabItem.Path}  ⇄  {tabItem.SecondaryTab!.Path}"
                : tabItem.Path);
            btn.Click += (_, _) =>
            {
                if (_suppressTabClick)
                {
                    _suppressTabClick = false;
                    return;
                }
                _activeTabIndex = idx;
                RenderTabs();
                BindActiveTab();
            };
            int tabIdx = idx;
            var leftDropLine = new Border
            {
                Width = 3,
                CornerRadius = new CornerRadius(2),
                Background = dropAccentBrush,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Stretch,
                Margin = new Thickness(-2, 3, 0, 2),
                IsVisible = false,
                IsHitTestVisible = false
            };
            var rightDropLine = new Border
            {
                Width = 3,
                CornerRadius = new CornerRadius(2),
                Background = dropAccentBrush,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Stretch,
                Margin = new Thickness(0, 3, -2, 2),
                IsVisible = false,
                IsHitTestVisible = false
            };
            tabIndicators.Add((leftDropLine, rightDropLine));

            if (_tabs.Count > 1)
            {
                btn.AddHandler(PointerPressedEvent, (_, e) =>
                {
                    if (!e.GetCurrentPoint(btn).Properties.IsLeftButtonPressed) return;
                    _tabDragStart = e.GetPosition(TabsHost);
                    _tabDragCandidateIndex = tabIdx;
                    _tabDragInsertIndex = -1;
                    _suppressTabClick = false;
                }, RoutingStrategies.Tunnel);

                btn.AddHandler(PointerMovedEvent, (_, e) =>
                {
                    if (_tabDragCandidateIndex != tabIdx && !_tabDragInFlight) return;
                    if (!e.GetCurrentPoint(TabsHost).Properties.IsLeftButtonPressed)
                    {
                        if (_tabDragInFlight)
                        {
                            _tabDragInFlight = false;
                            _tabDragCandidateIndex = -1;
                            _tabDragInsertIndex = -1;
                            e.Pointer.Capture(null);
                            RenderTabs();
                        }
                        else
                        {
                            _tabDragCandidateIndex = -1;
                        }
                        return;
                    }

                    var pt = e.GetPosition(TabsHost);
                    if (!_tabDragInFlight)
                    {
                        if (Math.Abs(pt.X - _tabDragStart.X) < 6)
                            return;
                        _tabDragInFlight = true;
                        _suppressTabClick = true;
                        btn.Opacity = 0.55;
                        e.Pointer.Capture(btn);
                    }

                    // Determine insertion slot index (0.._tabs.Count) from cursor X
                    int insertIdx = _tabs.Count;
                    for (int k = 0; k < TabsHost.Children.Count; k++)
                    {
                        var child = TabsHost.Children[k];
                        double midX = child.Bounds.X + child.Bounds.Width / 2.0;
                        if (pt.X < midX)
                        {
                            insertIdx = k;
                            break;
                        }
                    }

                    _tabDragInsertIndex = insertIdx;
                    UpdateTabDropIndicators(insertIdx, tabIdx);
                    e.Handled = true;
                }, RoutingStrategies.Tunnel);

                btn.AddHandler(PointerReleasedEvent, (_, e) =>
                {
                    if (_tabDragInFlight && _tabDragCandidateIndex == tabIdx)
                    {
                        int fromIdx = tabIdx;
                        int insertAt = _tabDragInsertIndex;
                        _tabDragInFlight = false;
                        _tabDragCandidateIndex = -1;
                        _tabDragInsertIndex = -1;
                        e.Pointer.Capture(null);
                        UpdateTabDropIndicators(-1, -1);

                        if (insertAt >= 0 && insertAt != fromIdx && insertAt != fromIdx + 1)
                        {
                            var activeRef = _tabs[_activeTabIndex];
                            var moved = _tabs[fromIdx];
                            _tabs.RemoveAt(fromIdx);
                            if (fromIdx < insertAt) insertAt--;
                            insertAt = Math.Clamp(insertAt, 0, _tabs.Count);
                            _tabs.Insert(insertAt, moved);
                            _activeTabIndex = _tabs.IndexOf(activeRef);
                        }
                        e.Handled = true;
                        RenderTabs();
                        return;
                    }
                    if (_tabDragCandidateIndex == tabIdx)
                        _tabDragCandidateIndex = -1;
                }, RoutingStrategies.Tunnel);
            }

            AttachDirectoryDropTarget(
                btn,
                () => _tabs[tabIdx].Path,
                () => _tabs[tabIdx],
                isSecondary: false,
                onHoverAction: () =>
                {
                    if (_activeTabIndex != tabIdx)
                    {
                        _activeTabIndex = tabIdx;
                        RenderTabs();
                        BindActiveTab();
                    }
                });

            var tabSlot = new Grid();
            tabSlot.Children.Add(btn);
            tabSlot.Children.Add(leftDropLine);
            tabSlot.Children.Add(rightDropLine);
            TabsHost.Children.Add(tabSlot);
        }
        EnsureTabScanAnimTimer();
    }

    private void BuildQuickAccess()
    {
        QuickAccessHost.Children.Clear();
        if (!_settings.ShowQuickAccess)
        {
            QuickAccessSection.IsVisible = false;
            return;
        }

        bool rail = _settings.SidebarIconRail;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(home)) home = @"C:\Users";
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrEmpty(desktop)) desktop = Path.Combine(home, "Desktop");
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(docs)) docs = Path.Combine(home, "Documents");
        string downloads = Path.Combine(home, "Downloads");

        if (_settings.ShowQuickAccessHome)
            AddSidebarItem(QuickAccessHost, "Home", home, null, LucideIcon.Home);
        if (_settings.ShowQuickAccessDesktop)
            AddSidebarItem(QuickAccessHost, "Desktop", desktop, null, LucideIcon.Desktop);
        if (_settings.ShowQuickAccessDocuments)
            AddSidebarItem(QuickAccessHost, "Documents", docs, null, LucideIcon.Documents);
        if (_settings.ShowQuickAccessDownloads)
            AddSidebarItem(QuickAccessHost, "Downloads", downloads, null, LucideIcon.Downloads);

        if (OperatingSystem.IsWindows() && _settings.ShowQuickAccessRecycleBin)
        {
            var trashFg = new SolidColorBrush(Color.Parse(_isDark ? "#8B96A5" : "#5B6675"));
            var trashBtn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = rail ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                Padding = rail ? new Thickness(4, 6) : new Thickness(8, 5),
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Transparent,
                Content = rail
                    ? LucideIcon.Create(LucideIcon.Trash, 16, trashFg)
                    : new Grid
                    {
                        ColumnDefinitions = new ColumnDefinitions("Auto,8,*"),
                        Children =
                        {
                            LucideIcon.Create(LucideIcon.Trash, 15, trashFg),
                            new TextBlock
                            {
                                Text = "Recycle Bin",
                                FontSize = 12.5,
                                Foreground = new SolidColorBrush(Color.Parse(_isDark ? "#E6EDF3" : "#18202B")),
                                VerticalAlignment = VerticalAlignment.Center,
                                [Grid.ColumnProperty] = 2
                            }
                        }
                    }
            };
            ToolTip.SetTip(trashBtn, "Recycle Bin");
            trashBtn.Click += (_, _) => _platform.Launcher.OpenWithDefaultApp("shell:RecycleBinFolder", out _);
            QuickAccessHost.Children.Add(trashBtn);
        }

        QuickAccessSection.IsVisible = QuickAccessHost.Children.Count > 0;
    }

    private void ApplySidebarRailLayout()
    {
        bool rail = _settings.SidebarIconRail;
        if (WorkspaceGrid.ColumnDefinitions.Count > 0)
        {
            var col = WorkspaceGrid.ColumnDefinitions[0];
            if (rail)
            {
                col.MinWidth = 48;
                col.MaxWidth = 56;
                col.Width = new GridLength(52, GridUnitType.Pixel);
            }
            else
            {
                col.MinWidth = 190;
                col.MaxWidth = 460;
                col.Width = new GridLength(Math.Clamp(_settings.SidebarWidth, 190, 460), GridUnitType.Pixel);
            }
        }
        SidebarTitleLabel.IsVisible = !rail;
        QuickAccessHeader.IsVisible = !rail;
        PinnedHeaderRow.IsVisible = !rail;
        DrivesHeaderRow.IsVisible = !rail;
        ExtraPlacesHost.IsVisible = !rail;
        SidebarContentStack.Margin = rail ? new Thickness(0, 0, 2, 0) : new Thickness(0, 0, 10, 0);
        SidebarContainer.Padding = rail ? new Thickness(4, 8, 2, 8) : new Thickness(8, 8, 2, 10);
    }

    private bool IsSidebarSectionCollapsed(string key)
        => _settings.CollapsedSidebarSections.Contains(key, StringComparer.OrdinalIgnoreCase);

    private void ToggleSidebarSection(string key)
    {
        int idx = _settings.CollapsedSidebarSections.FindIndex(s => string.Equals(s, key, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) _settings.CollapsedSidebarSections.RemoveAt(idx);
        else _settings.CollapsedSidebarSections.Add(key);
        if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
        RenderExtraPlaces();
    }

    private async Task RefreshSidebarPlacesAsync()
    {
        if (!OperatingSystem.IsWindows() || _demoMode) return;
        try
        {
            var places = await SyncRootDiscovery.DiscoverAllAsync().ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _discoveredPlaces = places;
                RenderExtraPlaces();
            });
        }
        catch { }
    }

    private void RenderExtraPlaces()
    {
        ExtraPlacesHost.Children.Clear();
        if (_settings.SidebarIconRail) return;

        var muted = new SolidColorBrush(Color.Parse(_isDark ? "#8B96A5" : "#5B6675"));
        var textPrimary = new SolidColorBrush(Color.Parse(_isDark ? "#E6EDF3" : "#18202B"));

        void AddCollapsibleSection(string key, string title, IReadOnlyList<SidebarPlaceItem> items, string iconPath, string iconHex)
        {
            if (items.Count == 0) return;
            bool collapsed = IsSidebarSectionCollapsed(key);
            var section = new StackPanel { Spacing = 2 };
            var hdrBtn = new Button
            {
                Classes = { "icon-btn" },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(6, 2),
                CornerRadius = new CornerRadius(4),
                Background = Brushes.Transparent,
                Content = new TextBlock
                {
                    Text = $"{(collapsed ? "▸" : "▾")} {title}",
                    FontSize = 10.2,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = muted
                }
            };
            hdrBtn.Click += (_, _) => ToggleSidebarSection(key);
            section.Children.Add(hdrBtn);

            if (!collapsed)
            {
                var iconBrush = new SolidColorBrush(Color.Parse(iconHex));
                foreach (var it in items)
                {
                    var captured = it;
                    var btn = new Button
                    {
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        Padding = new Thickness(8, 4),
                        CornerRadius = new CornerRadius(6),
                        Background = Brushes.Transparent,
                        Content = new Grid
                        {
                            ColumnDefinitions = new ColumnDefinitions("Auto,8,*"),
                            Children =
                            {
                                LucideIcon.Create(iconPath, 14, iconBrush),
                                new TextBlock
                                {
                                    Text = captured.Name,
                                    FontSize = 12,
                                    Foreground = textPrimary,
                                    TextTrimming = TextTrimming.CharacterEllipsis,
                                    VerticalAlignment = VerticalAlignment.Center,
                                    [Grid.ColumnProperty] = 2
                                }
                            }
                        }
                    };
                    ToolTip.SetTip(btn, captured.IsShellOnly ? $"{captured.Name} ({captured.Provider})" : captured.Path);
                    btn.Click += (_, _) =>
                    {
                        if (captured.IsShellOnly)
                            _platform.Launcher.OpenWithDefaultApp(captured.Path, out _);
                        else
                            _ = NavigateActivePaneAsync(captured.Path, pushHistory: true);
                    };
                    if (!captured.IsShellOnly)
                        AttachSidebarContextMenu(btn, captured.Path);
                    section.Children.Add(btn);
                }
            }
            ExtraPlacesHost.Children.Add(section);
        }

        if (_settings.ShowSidebarCloud)
            AddCollapsibleSection("cloud", "CLOUD", _discoveredPlaces.CloudRoots, LucideIcon.Cloud, _isDark ? "#38BDF8" : "#0284C7");
        if (_settings.ShowSidebarWsl)
            AddCollapsibleSection("wsl", "WSL", _discoveredPlaces.WslDistros, LucideIcon.Terminal, _isDark ? "#F59E0B" : "#D97706");
        if (_settings.ShowSidebarLibraries)
            AddCollapsibleSection("libraries", "LIBRARIES", _discoveredPlaces.Libraries, LucideIcon.Library, _isDark ? "#A78BFA" : "#7C3AED");

        // Custom Sidebar Groups (user-defined, drag-drop folders onto header)
        if (_settings.ShowSidebarGroups)
        {
        var groupsSection = new StackPanel { Spacing = 2 };
        var grpHdr = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 0, 2, 1) };
        grpHdr.Children.Add(new TextBlock
        {
            Text = "GROUPS",
            FontSize = 10.2,
            FontWeight = FontWeight.SemiBold,
            Foreground = muted,
            VerticalAlignment = VerticalAlignment.Center
        });
        var addGrpBtn = new Button
        {
            Classes = { "icon-btn" },
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(4),
            Content = LucideIcon.Create(LucideIcon.Plus, 12, muted)
        };
        ToolTip.SetTip(addGrpBtn, "New sidebar folder group");
        addGrpBtn.Click += async (_, _) =>
        {
            string? name = await AppDialogs.PromptNameAsync(this, "New Sidebar Group", "Enter a group name:", "Projects", "Create");
            if (string.IsNullOrWhiteSpace(name)) return;
            _sidebarGroups.AddGroup(name);
            _settings.SidebarGroups = _sidebarGroups.Export();
            if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
            RenderExtraPlaces();
        };
        Grid.SetColumn(addGrpBtn, 1);
        grpHdr.Children.Add(addGrpBtn);
        groupsSection.Children.Add(grpHdr);

        foreach (var grp in _sidebarGroups.Groups)
        {
            string gName = grp.Name;
            var hdrRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
            var toggleBtn = new Button
            {
                Classes = { "icon-btn" },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(6, 2),
                Background = Brushes.Transparent,
                Content = new TextBlock
                {
                    Text = $"{(grp.Collapsed ? "▸" : "▾")} {gName}",
                    FontSize = 11.3,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = textPrimary
                }
            };
            toggleBtn.Click += (_, _) =>
            {
                _sidebarGroups.ToggleCollapsed(gName);
                _settings.SidebarGroups = _sidebarGroups.Export();
                if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
                RenderExtraPlaces();
            };
            hdrRow.Children.Add(toggleBtn);

            var addCurBtn = new Button
            {
                Classes = { "icon-btn" },
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(4),
                Content = LucideIcon.Create(LucideIcon.Plus, 10, muted)
            };
            ToolTip.SetTip(addCurBtn, $"Add current folder to '{gName}'");
            addCurBtn.Click += (_, _) =>
            {
                if (_sidebarGroups.AddPath(gName, ActiveTab.Path))
                {
                    _settings.SidebarGroups = _sidebarGroups.Export();
                    if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
                    RenderExtraPlaces();
                }
            };
            Grid.SetColumn(addCurBtn, 1);
            hdrRow.Children.Add(addCurBtn);

            var delGrpBtn = new Button
            {
                Classes = { "icon-btn" },
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(4),
                Content = LucideIcon.Create(LucideIcon.Trash, 10, muted)
            };
            ToolTip.SetTip(delGrpBtn, $"Delete group '{gName}'");
            delGrpBtn.Click += (_, _) =>
            {
                if (_sidebarGroups.RemoveGroup(gName))
                {
                    _settings.SidebarGroups = _sidebarGroups.Export();
                    if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
                    RenderExtraPlaces();
                }
            };
            Grid.SetColumn(delGrpBtn, 2);
            hdrRow.Children.Add(delGrpBtn);
            groupsSection.Children.Add(hdrRow);

            if (!grp.Collapsed)
            {
                foreach (var p in grp.Paths)
                {
                    string capturedPath = p;
                    string label = Path.GetFileName(p.TrimEnd('\\', '/'));
                    if (string.IsNullOrEmpty(label)) label = p;
                    var itemRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,6,*,Auto") };
                    itemRow.Children.Add(LucideIcon.Create(LucideIcon.Folder, 13, new SolidColorBrush(Color.Parse(_isDark ? "#F5B942" : "#D98A16"))));
                    itemRow.Children.Add(new TextBlock
                    {
                        Text = label,
                        FontSize = 11.8,
                        Foreground = textPrimary,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center,
                        [Grid.ColumnProperty] = 2
                    });
                    var rmBtn = new Button
                    {
                        Classes = { "icon-btn" },
                        Width = 16,
                        Height = 16,
                        Content = LucideIcon.Create(LucideIcon.Close, 9, muted)
                    };
                    ToolTip.SetTip(rmBtn, "Remove from group");
                    rmBtn.Click += (_, e) =>
                    {
                        e.Handled = true;
                        _sidebarGroups.RemovePath(gName, capturedPath);
                        _settings.SidebarGroups = _sidebarGroups.Export();
                        if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
                        RenderExtraPlaces();
                    };
                    Grid.SetColumn(rmBtn, 3);
                    itemRow.Children.Add(rmBtn);

                    var itemBtn = new Button
                    {
                        Content = itemRow,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Padding = new Thickness(14, 3, 4, 3),
                        CornerRadius = new CornerRadius(5),
                        Background = Brushes.Transparent
                    };
                    ToolTip.SetTip(itemBtn, capturedPath);
                    itemBtn.Click += (_, _) => _ = NavigateActivePaneAsync(capturedPath, pushHistory: true);
                    AttachSidebarContextMenu(itemBtn, capturedPath);
                    groupsSection.Children.Add(itemBtn);
                }
            }
        }
        ExtraPlacesHost.Children.Add(groupsSection);
        }

        if (_settings.ShowSidebarDevices)
            AddCollapsibleSection("devices", "DEVICES", _discoveredPlaces.MtpDevices, LucideIcon.Smartphone, _isDark ? "#34D399" : "#059669");
    }

    private void ShowGroupByMenu()
    {
        _activeContextMenu?.Close();
        var menu = new ContextMenu { Placement = PlacementMode.BottomEdgeAlignedRight };
        var current = ActiveTab.GroupBy;
        foreach (GroupByMode mode in Enum.GetValues<GroupByMode>())
        {
            var captured = mode;
            string label = mode == current ? $"✓ {mode}" : $"   {mode}";
            menu.Items.Add(BuildMenuItem(label, () =>
            {
                var targetTab = _dualPaneOpen && _secondaryActive ? _secondaryTab : ActiveTab;
                var targetCanvas = _dualPaneOpen && _secondaryActive ? SecondaryCanvas : Canvas;
                targetTab.GroupBy = captured;
                targetCanvas.GroupBy = captured;
                StatusMessage.Text = captured == GroupByMode.None ? "Grouping disabled." : $"Grouped by {captured}.";
            }, isDefault: mode == current));
        }

        if (current != GroupByMode.None)
        {
            menu.Items.Add(new Separator());
            var activeCanvas = _dualPaneOpen && _secondaryActive ? SecondaryCanvas : Canvas;
            string toggleLabel = activeCanvas.AreAllGroupsCollapsed ? "Expand All Groups" : "Collapse All Groups";
            menu.Items.Add(BuildMenuItem(toggleLabel, () => activeCanvas.ToggleAllGroupsCollapsed(),
                gesture: new KeyGesture(Key.G, KeyModifiers.Control | KeyModifiers.Shift)));
        }

        menu.Closed += (_, _) => { if (ReferenceEquals(_activeContextMenu, menu)) _activeContextMenu = null; };
        _activeContextMenu = menu;
        menu.Open(GroupByButton);
    }

    private async Task EjectDriveAsync(DriveModel drive)
    {
        if (!OperatingSystem.IsWindows()) return;
        string display = GetDriveDisplayLabel(drive);
        StatusMessage.Text = $"Releasing handles and ejecting {display} ({drive.Letter}:)…";
        HandleRemovedDrives([drive.Letter]);

        var res = await Task.Run(() => DeviceEjectService.EjectDrive(drive.Letter)).ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (res.Succeeded)
            {
                _stoppedDrives.RemoveAll(s => char.ToUpperInvariant(s.Letter) == char.ToUpperInvariant(drive.Letter));
                _stoppedDrives.Add(new StoppedDriveInfo(drive.Letter, display, res.ParentDevInst));
                StatusMessage.Text = $"Safe to remove {display} ({drive.Letter}:).";
                await RefreshDrivesAsync();
            }
            else
            {
                StatusMessage.Text = res.Message;
                await AppDialogs.ShowNoticeAsync(this, $"Could Not Eject {drive.Letter}:", res.Message);
            }
        });
    }

    private async Task ReconnectStoppedDriveAsync(StoppedDriveInfo info)
    {
        StatusMessage.Text = $"Reconnecting {info.Label} ({info.Letter}:)…";
        var (ok, msg) = await Task.Run(() =>
        {
            bool res = DeviceEjectService.ReconnectDevice(info.ParentDevInst, out string m);
            return (res, m);
        }).ConfigureAwait(false);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            StatusMessage.Text = msg;
            if (ok)
                _stoppedDrives.RemoveAll(s => char.ToUpperInvariant(s.Letter) == char.ToUpperInvariant(info.Letter));
            ScheduleDriveRefresh(delayMs: 600);
        });
    }

    private void AddSidebarItem(StackPanel host, string label, string path, string? subText, string? iconPath = null)
    {
        if (string.IsNullOrEmpty(path)) return;
        var textPrimary = new SolidColorBrush(Color.Parse(_isDark ? "#E6EDF3" : "#18202B"));
        var textMuted = new SolidColorBrush(Color.Parse(_isDark ? "#8B96A5" : "#5B6675"));

        var textPanel = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        textPanel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12.5,
            Foreground = textPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (!string.IsNullOrEmpty(subText))
        {
            textPanel.Children.Add(new TextBlock
            {
                Text = subText,
                FontSize = 10.5,
                Foreground = textMuted,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }

        Control content;
        if (!string.IsNullOrEmpty(iconPath))
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,8,*") };
            var icon = LucideIcon.Create(iconPath, 15, textMuted);
            row.Children.Add(icon);
            Grid.SetColumn(textPanel, 2);
            row.Children.Add(textPanel);
            content = row;
        }
        else
        {
            content = textPanel;
        }

        var btn = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(8, 5),
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
        };
        btn.Click += (_, _) => _ = NavigateActivePaneAsync(path, pushHistory: true);
        AttachSidebarContextMenu(btn, path);
        host.Children.Add(btn);
    }

    private void StartDriveMonitoring()
    {
        _lastDriveMask = OperatingSystem.IsWindows() ? Win32DriveProvider.GetLogicalDriveMask() : 0;

        if (OperatingSystem.IsWindows() && !_wndProcHooked)
        {
            Win32Properties.AddWndProcHookCallback(this, OnWin32WndProc);
            _wndProcHooked = true;
        }

        if (!_networkChangeHooked)
        {
            NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
            NetworkChange.NetworkAddressChanged += OnNetworkChanged;
            _networkChangeHooked = true;
        }

        if (_driveMonitorTimer is null)
        {
            _driveMonitorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _driveMonitorTimer.Tick += OnDriveMonitorTick;
            _driveMonitorTimer.Start();
        }
    }

    private void StopDriveMonitoring()
    {
        _driveDebounceTimer?.Stop();
        _driveDebounceTimer = null;
        _driveMonitorTimer?.Stop();
        _driveMonitorTimer = null;

        if (_deviceNotifyHandle != nint.Zero && OperatingSystem.IsWindows())
        {
            Win32DriveProvider.UnregisterVolumeNotifications(_deviceNotifyHandle);
            _deviceNotifyHandle = nint.Zero;
        }

        if (_wndProcHooked && OperatingSystem.IsWindows())
        {
            Win32Properties.RemoveWndProcHookCallback(this, OnWin32WndProc);
            _wndProcHooked = false;
        }

        if (_networkChangeHooked)
        {
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
            NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
            _networkChangeHooked = false;
        }
    }

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_drives.Any(d => d.Kind == DriveKind.Network))
                ScheduleDriveRefresh(delayMs: 350);
        });
    }

    private void OnDriveMonitorTick(object? sender, EventArgs e)
    {
        if (OperatingSystem.IsWindows())
        {
            uint mask = Win32DriveProvider.GetLogicalDriveMask();
            if (mask != _lastDriveMask)
            {
                var (added, removed) = Win32DriveProvider.DiffDriveMasks(_lastDriveMask, mask);
                _lastDriveMask = mask;
                HandleDriveMaskChanges(added, removed, fromDeviceEvent: false);
                return;
            }

            if (!_removablePollInFlight && !_driveRefreshInFlight)
            {
                _removablePollInFlight = true;
                _ = Task.Run(() =>
                {
                    try
                    {
                        uint ready = Win32DriveProvider.GetReadyRemovableMask();
                        Dispatcher.UIThread.Post(() =>
                        {
                            _removablePollInFlight = false;
                            if (ready == _lastReadyRemovableMask) return;
                            var (becameReady, becameUnready) = Win32DriveProvider.DiffDriveMasks(_lastReadyRemovableMask, ready);
                            _lastReadyRemovableMask = ready;
                            if (becameUnready.Count > 0)
                            {
                                ReleaseHandlesForDrives(becameUnready);
                                foreach (char c in becameUnready)
                                    PurgeCachesForDrive(c);
                            }
                            if (becameReady.Count > 0)
                            {
                                foreach (char c in becameReady)
                                    PurgeCachesForDrive(c);
                            }
                            ScheduleDriveRefresh(delayMs: 120);
                        });
                    }
                    catch
                    {
                        Dispatcher.UIThread.Post(() => _removablePollInFlight = false);
                    }
                });
            }
        }

        _networkPollCounter++;
        if (_networkPollCounter >= 8)
        {
            _networkPollCounter = 0;
            if (!_driveRefreshInFlight && _drives.Any(d => d.Kind == DriveKind.Network))
                _ = RefreshDrivesAsync();
        }
    }

    private nint OnWin32WndProc(nint hWnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        if (!OperatingSystem.IsWindows())
            return nint.Zero;

        var ev = Win32DriveProvider.ParseDeviceChangeMessage(msg, wParam, lParam);
        if (ev.Kind == DeviceChangeKind.None)
            return nint.Zero;

        switch (ev.Kind)
        {
            case DeviceChangeKind.QueryRemove:
                if (ev.VolumeMask != 0)
                {
                    var letters = Win32DriveProvider.ParseDriveMask(ev.VolumeMask);
                    ReleaseHandlesForDrives(letters);
                }
                break;

            case DeviceChangeKind.Arrival:
            {
                uint newMask = Win32DriveProvider.GetLogicalDriveMask();
                var letters = ev.VolumeMask != 0
                    ? Win32DriveProvider.ParseDriveMask(ev.VolumeMask)
                    : Win32DriveProvider.DiffDriveMasks(_lastDriveMask, newMask).Added;
                _lastDriveMask = newMask;
                foreach (char c in letters)
                {
                    _pendingMountRetryLetters.Add(c);
                    PurgeCachesForDrive(c);
                }
                if (letters.Count > 0)
                    StatusMessage.Text = $"Drive {string.Join(", ", letters.Select(c => $"{c}:"))} connected.";
                ScheduleDriveRefresh(delayMs: 220);
                // GUID_DEVINTERFACE_VOLUME can fire before Windows finishes assigning a drive letter
                if (letters.Count == 0)
                    _ = Task.Delay(900).ContinueWith(_ => Dispatcher.UIThread.Post(() => ScheduleDriveRefresh(delayMs: 120)));
                break;
            }

            case DeviceChangeKind.RemoveComplete:
            {
                uint newMask = Win32DriveProvider.GetLogicalDriveMask();
                var letters = ev.VolumeMask != 0
                    ? Win32DriveProvider.ParseDriveMask(ev.VolumeMask)
                    : Win32DriveProvider.DiffDriveMasks(_lastDriveMask, newMask).Removed;
                _lastDriveMask = newMask;
                HandleRemovedDrives(letters);
                ScheduleDriveRefresh(delayMs: 120);
                break;
            }

            case DeviceChangeKind.NodesChanged:
            {
                uint mask = Win32DriveProvider.GetLogicalDriveMask();
                if (mask != _lastDriveMask)
                {
                    var (added, removed) = Win32DriveProvider.DiffDriveMasks(_lastDriveMask, mask);
                    _lastDriveMask = mask;
                    HandleDriveMaskChanges(added, removed, fromDeviceEvent: true);
                }
                else
                {
                    ScheduleDriveRefresh(delayMs: 350);
                }
                break;
            }
        }

        // Always leave handled = false so DefWindowProc handles WM_DEVICECHANGE normally.
        return nint.Zero;
    }

    private void HandleDriveMaskChanges(IReadOnlyList<char> added, IReadOnlyList<char> removed, bool fromDeviceEvent)
    {
        if (removed.Count > 0)
            HandleRemovedDrives(removed);

        if (added.Count > 0)
        {
            foreach (char c in added)
            {
                _pendingMountRetryLetters.Add(c);
                PurgeCachesForDrive(c);
            }
            if (!fromDeviceEvent)
                StatusMessage.Text = $"Drive {string.Join(", ", added.Select(c => $"{c}:"))} connected.";
        }

        if (added.Count > 0 || removed.Count > 0)
            ScheduleDriveRefresh(delayMs: added.Count > 0 ? 220 : 120);
    }

    private static bool IsPathOnAnyDrive(string? path, IReadOnlyList<char> letters)
    {
        if (string.IsNullOrEmpty(path) || path.Length < 2 || path[1] != ':' || letters.Count == 0)
            return false;
        char letter = char.ToUpperInvariant(path[0]);
        for (int i = 0; i < letters.Count; i++)
        {
            if (char.ToUpperInvariant(letters[i]) == letter)
                return true;
        }
        return false;
    }

    private void ReleaseHandlesForDrives(IReadOnlyList<char> letters)
    {
        if (letters.Count == 0) return;

        if (_watcher is not null && _tabs.Count > 0 && IsPathOnAnyDrive(ActiveTab.Path, letters))
        {
            _watcher.Dispose();
            _watcher = null;
        }
        if (IsPathOnAnyDrive(_sizeScanPath, letters))
            StopIntegratedSizeScan();
        if (IsPathOnAnyDrive(_secondarySizeScanPath, letters))
            StopSecondaryIntegratedSizeScan();
    }

    private void PurgeCachesForDrive(char letter)
    {
        string prefix = $"{char.ToUpperInvariant(letter)}:";
        foreach (var k in _treeChildrenCache.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
            _treeChildrenCache.Remove(k);
        foreach (var k in _expandedTreePaths.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
            _expandedTreePaths.Remove(k);
        foreach (var k in _treeLoadingPaths.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
            _treeLoadingPaths.Remove(k);

        lock (_sizeNodeCache)
        {
            foreach (var k in _sizeNodeCache.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
                _sizeNodeCache.Remove(k);
        }
    }

    private void HandleRemovedDrives(IReadOnlyList<char> removedLetters)
    {
        if (removedLetters.Count == 0) return;

        ReleaseHandlesForDrives(removedLetters);
        foreach (char c in removedLetters)
        {
            _pendingMountRetryLetters.Remove(c);
            PurgeCachesForDrive(c);
        }

        string fallback = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(fallback) || !Directory.Exists(fallback))
            fallback = @"C:\";

        bool tabsUpdated = false;
        for (int i = 0; i < _tabs.Count; i++)
        {
            if (i == _activeTabIndex) continue;
            var tab = _tabs[i];
            if (IsPathOnAnyDrive(tab.Path, removedLetters))
            {
                tab.Path = fallback;
                tab.Title = GetTabTitle(fallback);
                tabsUpdated = true;
            }
        }
        if (tabsUpdated) RenderTabs();

        if (_tabs.Count > 0 && IsPathOnAnyDrive(ActiveTab.Path, removedLetters) && !Directory.Exists(ActiveTab.Path))
        {
            _ = NavigateToAsync(fallback, pushHistory: false);
            StatusMessage.Text = $"Drive {string.Join(", ", removedLetters.Select(c => $"{c}:"))} removed.";
        }

        if (_dualPaneOpen && IsPathOnAnyDrive(_secondaryTab.Path, removedLetters) && !Directory.Exists(_secondaryTab.Path))
            _ = LoadSecondaryAsync(fallback);
    }

    private void ScheduleDriveRefresh(int delayMs = 200)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ScheduleDriveRefresh(delayMs));
            return;
        }

        if (_driveDebounceTimer is null)
        {
            _driveDebounceTimer = new DispatcherTimer();
            _driveDebounceTimer.Tick += (_, _) =>
            {
                _driveDebounceTimer.Stop();
                _ = RefreshDrivesAsync();
            };
        }

        _driveDebounceTimer.Stop();
        _driveDebounceTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(50, delayMs));
        _driveDebounceTimer.Start();
    }

    private void MarkDriveOfflineForPath(string path)
    {
        if (path.Length < 2 || path[1] != ':' || !char.IsAsciiLetter(path[0]))
            return;
        char letter = char.ToUpperInvariant(path[0]);
        for (int i = 0; i < _drives.Count; i++)
        {
            var d = _drives[i];
            if (char.ToUpperInvariant(d.Letter) == letter && d.Kind == DriveKind.Network && !d.IsOffline)
            {
                var updated = _drives.ToArray();
                updated[i] = d with { IsOffline = true };
                _drives = updated;
                RenderDrives();
                return;
            }
        }
    }

    private bool IsLikelyNetworkPath(string path)
    {
        if (DragDropPolicy.IsRemotePath(path))
            return true;
        if (path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0]))
        {
            char letter = char.ToUpperInvariant(path[0]);
            for (int i = 0; i < _drives.Count; i++)
            {
                if (char.ToUpperInvariant(_drives[i].Letter) == letter)
                    return _drives[i].Kind == DriveKind.Network;
            }
        }
        return false;
    }

    private void NotifyDrivePathAccessible(string path)
    {
        if (path.Length < 2 || path[1] != ':' || !char.IsAsciiLetter(path[0]))
            return;
        char letter = char.ToUpperInvariant(path[0]);
        for (int i = 0; i < _drives.Count; i++)
        {
            var d = _drives[i];
            if (char.ToUpperInvariant(d.Letter) == letter && (d.IsOffline || d.NoMedia))
            {
                var updated = _drives.ToArray();
                updated[i] = d with { IsOffline = false, NoMedia = false };
                _drives = updated;
                RenderDrives();
                ScheduleDriveRefresh(delayMs: 100);
                return;
            }
        }
    }

    private async Task RefreshDrivesAsync()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => _ = RefreshDrivesAsync());
            return;
        }

        if (_driveRefreshInFlight)
        {
            _driveRefreshPending = true;
            return;
        }

        _driveRefreshInFlight = true;
        try
        {
            var drives = await _platform.Drives.GetDrivesAsync(CancellationToken.None);
            if (OperatingSystem.IsWindows())
                _lastDriveMask = Win32DriveProvider.GetLogicalDriveMask();
            _drives = drives;

            // Clear any stopped-drive badge once the drive is physically back online
            for (int i = 0; i < drives.Count; i++)
                _stoppedDrives.RemoveAll(s => char.ToUpperInvariant(s.Letter) == char.ToUpperInvariant(drives[i].Letter) && !drives[i].NoMedia);

            uint readyMask = 0;
            for (int i = 0; i < drives.Count; i++)
            {
                var d = drives[i];
                if (d.Kind is DriveKind.Removable or DriveKind.Optical && !d.NoMedia
                    && char.IsAsciiLetter(d.Letter))
                {
                    readyMask |= 1u << (char.ToUpperInvariant(d.Letter) - 'A');
                }
            }
            _lastReadyRemovableMask = readyMask;

            RenderDrives();
            RenderPins();

            if (_pendingMountRetryLetters.Count > 0)
            {
                bool needsRetry = false;
                foreach (char c in _pendingMountRetryLetters)
                {
                    var found = _drives.FirstOrDefault(d => char.ToUpperInvariant(d.Letter) == c);
                    if (found is null || found.NoMedia)
                    {
                        needsRetry = true;
                        break;
                    }
                }
                _pendingMountRetryLetters.Clear();
                if (needsRetry)
                    ScheduleDriveRefresh(delayMs: 1200);
            }
        }
        catch
        {
            // Keep previous drives list on transient probe error
        }
        finally
        {
            _driveRefreshInFlight = false;
            if (_driveRefreshPending)
            {
                _driveRefreshPending = false;
                ScheduleDriveRefresh(delayMs: 180);
            }
        }
    }

    private static string GetDriveDisplayLabel(DriveModel d)
    {
        if (!string.IsNullOrWhiteSpace(d.Label))
            return d.Label;
        return d.Kind switch
        {
            DriveKind.Removable or DriveKind.External => "Removable Disk",
            DriveKind.Network => "Network Drive",
            DriveKind.Optical => "Optical Drive",
            _ => "Local Disk",
        };
    }

    private void RenderDrives()
    {
        DrivesHost.Children.Clear();
        bool folderMode = _settings.SidebarFolderTree;
        DrivesSectionHeader.Text = folderMode ? "FOLDERS" : "DRIVES";
        DrivesHost.Spacing = folderMode ? 1 : 6;

        if (!folderMode)
        {
            foreach (var d in _drives)
            {
                if (d.Kind is not (DriveKind.Fixed or DriveKind.Removable or DriveKind.External or DriveKind.Network or DriveKind.Optical or DriveKind.RamDisk))
                    continue;
                AddDriveCard(d);
            }
            RenderStoppedDrives();
            return;
        }

        // Folder Tree Mode: all drives with expandable subfolders
        foreach (var d in _drives)
        {
            if (d.Kind is not (DriveKind.Fixed or DriveKind.Removable or DriveKind.External or DriveKind.Network or DriveKind.Optical or DriveKind.RamDisk))
                continue;

            var (_, fgHex, _, pathData, _) = GetDriveStyle(d);
            string baseLabel = GetDriveDisplayLabel(d);
            string title = $"{baseLabel} ({d.Letter}:)";
            string? space = d.IsOffline
                ? "Offline"
                : (d.NoMedia ? "No media" : DriveSpaceFormatter.FormatTreeDriveSpace(
                    _drives, d.RootPath, _settings.SidebarDriveSpace, _settings.SidebarDriveFree));
            AddFolderTreeNode(title, d.RootPath, space, pathData, fgHex, depth: 0, isOffline: d.IsOffline);
        }
        RenderStoppedDrives();
    }

    private void RenderStoppedDrives()
    {
        if (_stoppedDrives.Count == 0) return;
        var muted = new SolidColorBrush(Color.Parse(_isDark ? "#94A3B8" : "#64748B"));
        for (int i = 0; i < _stoppedDrives.Count; i++)
        {
            var info = _stoppedDrives[i];
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,6,*,Auto,4,Auto") };
            row.Children.Add(LucideIcon.Create(LucideIcon.Eject, 13, muted));
            var labelPanel = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
            labelPanel.Children.Add(new TextBlock { Text = $"{info.Label} ({info.Letter}:)", FontSize = 11.2, FontWeight = FontWeight.SemiBold, Foreground = muted, TextTrimming = TextTrimming.CharacterEllipsis });
            labelPanel.Children.Add(new TextBlock { Text = "Safe to remove", FontSize = 9.5, Foreground = muted });
            Grid.SetColumn(labelPanel, 2);
            row.Children.Add(labelPanel);

            var reconnBtn = new Button
            {
                Content = "Reconnect",
                FontSize = 9.8,
                Padding = new Thickness(6, 2),
                CornerRadius = new CornerRadius(4),
                VerticalAlignment = VerticalAlignment.Center
            };
            reconnBtn.Click += (_, _) => _ = ReconnectStoppedDriveAsync(info);
            Grid.SetColumn(reconnBtn, 3);
            row.Children.Add(reconnBtn);

            var dismissBtn = new Button
            {
                Classes = { "icon-btn" },
                Width = 18,
                Height = 18,
                Content = LucideIcon.Create(LucideIcon.Close, 9, muted)
            };
            dismissBtn.Click += (_, _) =>
            {
                _stoppedDrives.RemoveAll(s => s.Letter == info.Letter);
                RenderDrives();
            };
            Grid.SetColumn(dismissBtn, 5);
            row.Children.Add(dismissBtn);

            DrivesHost.Children.Add(new Border
            {
                Opacity = 0.72,
                Padding = new Thickness(8, 5),
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(_isDark ? Color.Parse("#2B3544") : Color.Parse("#CBD5E1")),
                Background = new SolidColorBrush(_isDark ? Color.Parse("#141921") : Color.Parse("#F1F5F9")),
                Child = row
            });
        }
    }

    private static string NormalizeTreeKey(string path) => path.Replace('/', '\\').TrimEnd('\\').ToUpperInvariant();

    private void AddFolderTreeNode(string label, string fullPath, string? rightText, string iconData, string iconColorHex, int depth, bool isOffline = false)
    {
        string key = NormalizeTreeKey(fullPath);
        bool expanded = _expandedTreePaths.Contains(key);
        string activePanePath = _dualPaneOpen && _secondaryActive ? _secondaryTab.Path : (_tabs.Count > 0 ? ActiveTab.Path : "");
        string activeKey = !string.IsNullOrEmpty(activePanePath) ? NormalizeTreeKey(activePanePath) : "";
        bool isActive = string.Equals(key, activeKey, StringComparison.OrdinalIgnoreCase);

        var textPrimary = new SolidColorBrush(Color.Parse(_isDark ? "#E6EDF3" : "#18202B"));
        var textMuted = new SolidColorBrush(Color.Parse(_isDark ? "#8B96A5" : "#64748B"));
        var activeBg = new SolidColorBrush(Color.Parse(_isDark ? "#1D3557" : "#DBEAFE"));

        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,6,*,Auto"),
            Margin = new Thickness(depth * 14, 0, 0, 0)
        };

        // Expand / Collapse chevron
        var chevron = new Button
        {
            Classes = { "icon-btn" },
            Width = 18,
            Height = 22,
            CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            Content = LucideIcon.Create(expanded ? LucideIcon.ChevronDown : LucideIcon.ChevronRight, 11, textMuted, 1.8)
        };
        chevron.Click += (_, e) =>
        {
            e.Handled = true;
            _ = ToggleTreeNodeAsync(fullPath);
        };
        row.Children.Add(chevron);

        var icon = LucideIcon.Create(iconData, 15, new SolidColorBrush(Color.Parse(iconColorHex)));
        Grid.SetColumn(icon, 1);
        row.Children.Add(icon);

        var nameText = new TextBlock
        {
            Text = label,
            FontSize = 12,
            FontWeight = isActive ? FontWeight.SemiBold : FontWeight.Normal,
            Foreground = textPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(nameText, 3);
        row.Children.Add(nameText);

        if (!string.IsNullOrEmpty(rightText))
        {
            var spaceText = new TextBlock
            {
                Text = rightText,
                FontSize = 9.5,
                Foreground = isOffline
                    ? new SolidColorBrush(Color.Parse(_isDark ? "#F59E0B" : "#DC2626"))
                    : textMuted,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(spaceText, 4);
            row.Children.Add(spaceText);
        }

        var btn = new Button
        {
            Content = row,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(2, 3, 6, 3),
            CornerRadius = new CornerRadius(5),
            BorderThickness = new Thickness(0),
            Opacity = isOffline ? 0.76 : 1.0,
            Background = isActive ? activeBg : Brushes.Transparent,
        };
        ToolTip.SetTip(btn, isOffline ? $"{fullPath} — Offline. Click to retry." : fullPath);
        btn.Click += (_, _) => _ = NavigateActivePaneAsync(fullPath, pushHistory: true);
        AttachSidebarContextMenu(btn, fullPath);
        DrivesHost.Children.Add(btn);

        if (!expanded) return;

        if (_treeLoadingPaths.Contains(key))
        {
            DrivesHost.Children.Add(new TextBlock
            {
                Text = "Loading…",
                FontSize = 11,
                Foreground = textMuted,
                Margin = new Thickness((depth + 1) * 14 + 24, 2, 0, 2)
            });
            return;
        }

        if (_treeChildrenCache.TryGetValue(key, out var children))
        {
            string folderHex = _isDark ? "#F5B942" : "#D98A16";
            const string folderPath = LucideIcon.Folder;
            foreach (var (childName, childPath) in children)
                AddFolderTreeNode(childName, childPath, null, folderPath, folderHex, depth + 1);
        }
    }

    private async Task ToggleTreeNodeAsync(string path)
    {
        string key = NormalizeTreeKey(path);
        if (_expandedTreePaths.Contains(key))
        {
            _expandedTreePaths.Remove(key);
            RenderDrives();
            return;
        }

        _expandedTreePaths.Add(key);
        if (_treeChildrenCache.ContainsKey(key))
        {
            RenderDrives();
            return;
        }

        _treeLoadingPaths.Add(key);
        RenderDrives();

        var dirs = new List<(string Name, string FullPath)>();
        try
        {
            var found = new List<string>();
            bool showHidden = _settings.ShowHidden;
            bool showSystem = _settings.ShowSystemFiles;
            await _platform.FileEnumerator.EnumerateDirectoryAsync(path, batch =>
            {
                for (int i = 0; i < batch.Count; i++)
                {
                    var item = batch[i];
                    if ((item.Flags & EntryFlags.Directory) == 0) continue;
                    if (!showHidden && (item.Flags & EntryFlags.Hidden) != 0) continue;
                    if (!showSystem && (item.Flags & EntryFlags.System) != 0) continue;
                    lock (found) found.Add(item.Name);
                }
            }, CancellationToken.None).ConfigureAwait(false);

            found.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (var name in found.Take(120))
                dirs.Add((name, Path.Combine(path, name)));
        }
        catch
        {
            // Keep empty list on inaccessible folders
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _treeLoadingPaths.Remove(key);
            _treeChildrenCache[key] = dirs;
            RenderDrives();
        });
    }

    private async Task RefreshExpandedTreeNodesAsync()
    {
        var keys = _expandedTreePaths.ToList();
        if (keys.Count == 0) return;

        bool showHidden = _settings.ShowHidden;
        bool showSystem = _settings.ShowSystemFiles;
        var rebuilt = new Dictionary<string, List<(string Name, string FullPath)>>(StringComparer.OrdinalIgnoreCase);

        foreach (string key in keys)
        {
            string dirPath = key.Length == 2 && char.IsAsciiLetter(key[0]) && key[1] == ':'
                ? key + @"\"
                : key;
            var dirs = new List<(string Name, string FullPath)>();
            try
            {
                var found = new List<string>();
                await _platform.FileEnumerator.EnumerateDirectoryAsync(dirPath, batch =>
                {
                    for (int i = 0; i < batch.Count; i++)
                    {
                        var item = batch[i];
                        if ((item.Flags & EntryFlags.Directory) == 0) continue;
                        if (!showHidden && (item.Flags & EntryFlags.Hidden) != 0) continue;
                        if (!showSystem && (item.Flags & EntryFlags.System) != 0) continue;
                        lock (found) found.Add(item.Name);
                    }
                }, CancellationToken.None).ConfigureAwait(false);

                found.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (var name in found.Take(120))
                    dirs.Add((name, Path.Combine(dirPath, name)));
            }
            catch
            {
                // Skip offline or inaccessible tree nodes
            }
            rebuilt[key] = dirs;
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            foreach (var kv in rebuilt)
            {
                if (_expandedTreePaths.Contains(kv.Key))
                    _treeChildrenCache[kv.Key] = kv.Value;
            }
            RenderDrives();
        });
    }

    private (string BgHex, string FgHex, string BarHex, string PathData, string KindTag) GetDriveStyle(DriveModel d)
    {
        if (d.IsOffline)
        {
            return (
                _isDark ? "#332222" : "#FEE2E2",
                _isDark ? "#F87171" : "#DC2626",
                _isDark ? "#EF4444" : "#DC2626",
                LucideIcon.DriveNetworkOffline,
                "Offline");
        }

        return d.Kind switch
        {
            DriveKind.External or DriveKind.Removable => (
                _isDark ? "#133A32" : "#D1FAE5",
                _isDark ? "#34D399" : "#059669",
                _isDark ? "#10B981" : "#059669",
                LucideIcon.DriveExternal,
                "External"),
            DriveKind.Network => (
                _isDark ? "#2A1F47" : "#EDE9FE",
                _isDark ? "#A78BFA" : "#7C3AED",
                _isDark ? "#8B5CF6" : "#7C3AED",
                LucideIcon.DriveNetwork,
                string.IsNullOrWhiteSpace(d.FileSystem) ? "Network" : d.FileSystem),
            DriveKind.Optical => (
                _isDark ? "#3B2A14" : "#FEF3C7",
                _isDark ? "#FBBF24" : "#D97706",
                _isDark ? "#F59E0B" : "#D97706",
                LucideIcon.DriveOptical,
                "Optical"),
            _ when d.Kind == DriveKind.Fixed && d.IsHdd == true => (
                _isDark ? "#253041" : "#E2E8F0",
                _isDark ? "#93C5FD" : "#334155",
                _isDark ? "#64748B" : "#475569",
                LucideIcon.DriveHdd,
                "HDD"),
            _ => (
                _isDark ? "#1D3557" : "#DBEAFE",
                _isDark ? "#60A5FA" : "#2563EB",
                _isDark ? "#3B82F6" : "#2563EB",
                LucideIcon.DriveLocal,
                d.IsHdd == false ? "SSD" : (string.IsNullOrWhiteSpace(d.FileSystem) ? "Local" : d.FileSystem)),
        };
    }

    private Border BuildDriveIconBadge(DriveModel d)
    {
        var (bgHex, fgHex, _, pathData, _) = GetDriveStyle(d);
        return new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.Parse(bgHex)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = LucideIcon.Create(pathData, 17, new SolidColorBrush(Color.Parse(fgHex)), 1.65)
        };
    }

    private void AddDriveCard(DriveModel d)
    {
        var (_, fgHex, barHex, _, kindTag) = GetDriveStyle(d);
        string title = GetDriveDisplayLabel(d);
        string? space = d.IsOffline
            ? null
            : DriveSpaceFormatter.FormatTreeDriveSpace(
                _drives, d.RootPath, _settings.SidebarDriveSpace, _settings.SidebarDriveFree);

        var cardGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,9,*") };
        cardGrid.Children.Add(BuildDriveIconBadge(d));

        var info = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };

        // Top row: label + drive letter pill
        var titleBrush = new SolidColorBrush(Color.Parse(_isDark ? "#E6EDF3" : "#18202B"));
        var spaceBrush = new SolidColorBrush(Color.Parse(_isDark ? "#9AA5B4" : "#4B5563"));
        var tagBrush = new SolidColorBrush(Color.Parse(_isDark ? "#7D8897" : "#64748B"));

        var topRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        topRow.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 12.2,
            FontWeight = FontWeight.SemiBold,
            Foreground = titleBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });
        var letterPill = new Border
        {
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1),
            Margin = new Thickness(4, 0, 0, 0),
            Background = new SolidColorBrush(_isDark ? Color.Parse("#11161D") : Color.Parse("#E2E8F0")),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(_isDark ? Color.Parse("#2B3544") : Color.Parse("#CBD5E1")),
            Child = new TextBlock
            {
                Text = $"{d.Letter}:",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10,
                FontWeight = FontWeight.SemiBold,
                Foreground = new SolidColorBrush(Color.Parse(fgHex))
            }
        };
        Grid.SetColumn(letterPill, 1);
        topRow.Children.Add(letterPill);
        info.Children.Add(topRow);

        // Middle row: proportional usage bar
        if (d.TotalBytes > 0)
        {
            ulong usedBytes = d.TotalBytes >= d.FreeBytes ? d.TotalBytes - d.FreeBytes : 0;
            double usedFrac = Math.Clamp((double)usedBytes / d.TotalBytes, 0.0, 1.0);
            string fillHex = usedFrac >= 0.90 ? "#EF4444" : (usedFrac >= 0.80 ? "#F59E0B" : barHex);

            var barGrid = new Grid { Height = 4 };
            barGrid.ColumnDefinitions.Add(new ColumnDefinition(Math.Max(0.01, usedFrac), GridUnitType.Star));
            barGrid.ColumnDefinitions.Add(new ColumnDefinition(Math.Max(0.001, 1.0 - usedFrac), GridUnitType.Star));
            var usedFill = new Border
            {
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(Color.Parse(fillHex))
            };
            barGrid.Children.Add(usedFill);

            var track = new Border
            {
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(_isDark ? Color.Parse("#2B3442") : Color.Parse("#DCE3EC")),
                ClipToBounds = true,
                Child = barGrid
            };
            info.Children.Add(track);
        }

        // Bottom row: space text + filesystem/kind tag
        var bottomRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        bottomRow.Children.Add(new TextBlock
        {
            Text = d.IsOffline
                ? "Offline — click to retry"
                : (space ?? (d.NoMedia || d.TotalBytes == 0 ? "No media" : "")),
            FontSize = 10,
            Foreground = d.IsOffline
                ? new SolidColorBrush(Color.Parse(_isDark ? "#F59E0B" : "#B45309"))
                : spaceBrush,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var tagText = new TextBlock
        {
            Text = kindTag,
            FontSize = 9.5,
            Foreground = tagBrush,
            Margin = new Thickness(4, 0, 0, 0)
        };
        Grid.SetColumn(tagText, 1);
        bottomRow.Children.Add(tagText);
        info.Children.Add(bottomRow);

        Grid.SetColumn(info, 2);
        cardGrid.Children.Add(info);

        if (OperatingSystem.IsWindows() && DeviceEjectService.CanEjectDrive(d) && !d.NoMedia)
        {
            var ejectBtn = new Button
            {
                Classes = { "icon-btn" },
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(5),
                Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Content = LucideIcon.Create(LucideIcon.Eject, 12, spaceBrush)
            };
            ToolTip.SetTip(ejectBtn, $"Safely eject {title} ({d.Letter}:)");
            ejectBtn.Click += (_, e) =>
            {
                e.Handled = true;
                _ = EjectDriveAsync(d);
            };
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            Grid.SetColumn(ejectBtn, 3);
            cardGrid.Children.Add(ejectBtn);
        }

        var btn = new Button
        {
            Content = cardGrid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 7),
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            Opacity = d.IsOffline ? 0.78 : 1.0,
            Background = new SolidColorBrush(_isDark ? Color.Parse("#1A212B") : Color.Parse("#F2F5F9")),
            BorderBrush = new SolidColorBrush(_isDark ? Color.Parse("#2B3544") : Color.Parse("#D5DCE6")),
        };
        ToolTip.SetTip(btn, d.IsOffline
            ? $"{d.RootPath} — Offline ({title}). Click to reconnect."
            : d.RootPath);
        btn.Click += (_, _) => _ = NavigateActivePaneAsync(d.RootPath, pushHistory: true);
        AttachSidebarContextMenu(btn, d.RootPath);
        DrivesHost.Children.Add(btn);
    }

    private void BindActiveTab()
    {
        Canvas.CancelSlowRename();
        var tab = ActiveTab;
        bool switchedTab = _lastBoundTab is not null && !ReferenceEquals(_lastBoundTab, tab);
        if (switchedTab)
        {
            _listCts?.Cancel();
            _listCts = null;
            _lastBoundTab!.IsLoading = false;
        }
        _lastBoundTab = tab;
        SetAddressTextProgrammatically(tab.Path);
        RenderBreadcrumbs(tab.Path);
        SetFilterTextProgrammatically(ActivePaneTab.Filter.Query);
        bool needsInitialLoad = !_demoMode && !tab.HasLoaded && !tab.IsLoading && !string.IsNullOrWhiteSpace(tab.Path);
        if (needsInitialLoad)
            tab.IsLoading = true;
        tab.SortSpec.MixFoldersWhenSortingBySize = _settings.ShowFolderSizeColumns;
        Canvas.IsLoading = tab.IsLoading;
        Canvas.ErrorMessage = tab.ErrorMessage;
        Canvas.CurrentDirectory = tab.Path;
        Canvas.GroupBy = tab.GroupBy;
        Canvas.ViewMode = tab.ViewMode;
        SecondaryCanvas.ViewMode = tab.ViewMode;
        Canvas.GridThumbnailSize = tab.GridThumbnailSize;
        SecondaryCanvas.GridThumbnailSize = tab.GridThumbnailSize;
        UpdateViewButtonsState();
        Canvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(tab.Path));
        ApplyDualPaneLayout();
        if (_dualPaneOpen && _secondaryActive)
            SyncAddressBarToActivePane();
        if (switchedTab)
            PlayNavigationSlide(Canvas, isSecondary: false, NavSlideDirection.TabSwitch);
        UpdateStatusBar();
        UpdateToolbarIcons();
        if (needsInitialLoad)
        {
            _ = NavigateToAsync(tab.Path, pushHistory: false);
            return;
        }
        StartIntegratedSizeScan(tab.Path);
        ScheduleInactiveTabThumbWarm();
        ScheduleVideoFourFrameQueue();
        StartExtraColumnMetadataScan(tab, Canvas);
    }

    private CancellationTokenSource? _vfDebounceCts;

    private void ScheduleVideoFourFrameQueueDebounced()
    {
        _vfDebounceCts?.Cancel();
        _vfDebounceCts?.Dispose();
        var cts = new CancellationTokenSource();
        _vfDebounceCts = cts;
        var ct = cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(250, ct).ConfigureAwait(false);
                if (!ct.IsCancellationRequested)
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!ct.IsCancellationRequested)
                            ScheduleVideoFourFrameQueue();
                    });
            }
            catch (OperationCanceledException) { }
        }, ct);
    }

    /// <summary>
    /// Builds the 4-frame video gallery extraction queue ordered:
    /// 1) videos inside the active viewport, then
    /// 2) expanding outward in both directions (+1, -1, +2, -2, ...) by increasing distance.
    /// </summary>
    private void ScheduleVideoFourFrameQueue()
    {
        if (_demoMode || _thumbnails is null)
            return;

        bool isLargeGrid = Canvas.ViewMode is ViewMode.GridTiles or ViewMode.GridCards or ViewMode.GridPhotos
            && Canvas.GridThumbnailSize == ThumbnailSize.Large;
        if (!_settings.LargeVideoFourFrameGallery || !_videoPreview.IsAvailable || !isLargeGrid || _tabs.Count == 0)
        {
            _thumbnails.SetVideoFourFrameQueue([]);
            return;
        }

        var tab = ActiveTab;
        int total = tab.Catalog.VisibleCount;
        if (tab.IsLoading || total <= 0 || string.IsNullOrWhiteSpace(tab.Path))
        {
            _thumbnails.SetVideoFourFrameQueue([]);
            return;
        }

        const int MaxFourFrameQueue = 96;
        int first = Math.Clamp(Canvas.LastFirstVisibleIndex, 0, total - 1);
        int last = Canvas.LastLastVisibleIndex >= first
            ? Math.Clamp(Canvas.LastLastVisibleIndex, 0, total - 1)
            : Math.Min(total - 1, first + 24);

        var ordered = new List<(string FullPath, long ModifiedUtcTicks)>(Math.Min(MaxFourFrameQueue, total));

        void TryAddVideo(int idx)
        {
            if (ordered.Count >= MaxFourFrameQueue)
                return;
            ref readonly var entry = ref tab.Catalog.GetVisibleEntry(idx);
            if (entry.IsDirectory || entry.IsCloudPlaceholder)
                return;
            string ext = entry.ExtensionId == 0 ? "" : tab.Catalog.Extensions.GetExtension(entry.ExtensionId);
            if (!SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedVideoExtension(ext))
                return;
            string name = tab.Catalog.GetNameString(in entry);
            ordered.Add((Path.Combine(tab.Path, name), entry.ModifiedUtcTicks));
        }

        // 1. Videos inside the active viewport first
        for (int i = first; i <= last && ordered.Count < MaxFourFrameQueue; i++)
            TryAddVideo(i);

        // 2. Expand outward in both directions (+1, -1, +2, -2, ...)
        for (int dist = 1; ordered.Count < MaxFourFrameQueue; dist++)
        {
            int right = last + dist;
            int left = first - dist;
            if (right >= total && left < 0)
                break;
            if (right < total) TryAddVideo(right);
            if (left >= 0) TryAddVideo(left);
        }

        _thumbnails.SetVideoFourFrameQueue(ordered, () => Canvas.InvalidateVisual());
    }

    /// <summary>
    /// Returns true if any running Copy or Move job targets the same folder or drive/share root
    /// as <paramref name="fullPath"/>, so background thumbnail warming yields I/O priority to transfers.
    /// </summary>
    private bool IsTransferTargetingPath(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath)) return false;
        string? candDir = Path.GetDirectoryName(fullPath);
        string? candRoot = Path.GetPathRoot(fullPath);
        for (int i = 0; i < _queue.Operations.Count; i++)
        {
            var op = _queue.Operations[i];
            if (op.Phase != OpPhase.Running || op.Kind is not (OpKind.Copy or OpKind.Move))
                continue;
            string? dst = op.DestinationDirectory;
            if (string.IsNullOrEmpty(dst))
                continue;

            string normDst = dst.Replace('/', '\\').TrimEnd('\\');
            if (!string.IsNullOrEmpty(candDir))
            {
                string normCand = candDir.Replace('/', '\\').TrimEnd('\\');
                if (normCand.Equals(normDst, StringComparison.OrdinalIgnoreCase)
                    || normCand.StartsWith(normDst + "\\", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            string? dstRoot = Path.GetPathRoot(dst);
            if (!string.IsNullOrEmpty(candRoot) && !string.IsNullOrEmpty(dstRoot)
                && string.Equals(candRoot, dstRoot, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private void ScheduleInactiveTabThumbWarm()
    {
        if (_demoMode || _thumbnails is null || _tabs.Count <= 1)
            return;

        var active = ActiveTab;
        var buckets = new List<BackgroundWarmTabBucket>();

        for (int t = 0; t < _tabs.Count; t++)
        {
            var tab = _tabs[t];
            if (ReferenceEquals(tab, active) || !tab.HasLoaded || string.IsNullOrWhiteSpace(tab.Path))
                continue;
            if (tab.Catalog.VisibleCount == 0)
                continue;

            var fileCandidates = new List<BackgroundWarmCandidate>();
            var subfolderCandidates = new List<string>();

            for (int i = 0; i < tab.Catalog.VisibleCount; i++)
            {
                ref readonly var entry = ref tab.Catalog.GetVisibleEntry(i);
                if (entry.IsCloudPlaceholder)
                    continue;

                string name = tab.Catalog.GetNameString(in entry);
                string fullPath = Path.Combine(tab.Path, name);

                if (entry.IsDirectory)
                {
                    if (!entry.IsHidden && !entry.IsSystem)
                        subfolderCandidates.Add(fullPath);
                    continue;
                }

                string ext = entry.ExtensionId == 0 ? "" : tab.Catalog.Extensions.GetExtension(entry.ExtensionId);
                bool isSvg = SharpExplorer.Core.Cache.ThumbnailCache.IsSvgExtension(ext);
                bool isImage = !isSvg && SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension(ext);
                bool isVideo = !isSvg && !isImage && SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedVideoExtension(ext);
                bool isShell = !isSvg && !isImage && !isVideo && OperatingSystem.IsWindows() && ShellThumbnailProvider.IsShellThumbnailExtension(ext);
                if (!isSvg && !isImage && !isVideo && !isShell)
                    continue;

                bool isShortcut = ext.TrimStart('.').ToLowerInvariant() is "lnk" or "url";
                fileCandidates.Add(new BackgroundWarmCandidate(fullPath, entry.ModifiedUtcTicks, isVideo, isSvg, isShortcut));
            }

            if (fileCandidates.Count > 0 || subfolderCandidates.Count > 0)
                buckets.Add(new BackgroundWarmTabBucket(tab.Path, fileCandidates, subfolderCandidates));
        }

        _thumbnails.SetBackgroundWarmBuckets(buckets, IsTransferTargetingPath);
    }

    private void ScheduleBackgroundTabRestore()
    {
        if (_demoMode || !_bgTabRestorePending || _bgTabRestoreCts is not null || _tabs.Count <= 1)
            return;

        bool hasUnloaded = false;
        var active = ActiveTab;
        for (int i = 0; i < _tabs.Count; i++)
        {
            var t = _tabs[i];
            if (!ReferenceEquals(t, active) && !t.HasLoaded && !t.IsLoading && !string.IsNullOrWhiteSpace(t.Path))
            {
                hasUnloaded = true;
                break;
            }
        }
        if (!hasUnloaded)
        {
            _bgTabRestorePending = false;
            return;
        }

        var cts = new CancellationTokenSource();
        _bgTabRestoreCts = cts;
        var ct = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                // Let the active tab's initial render/layout settle first.
                await Task.Delay(300, ct).ConfigureAwait(false);

                while (!ct.IsCancellationRequested)
                {
                    // Always yield while the active tab is actively loading.
                    bool activeBusy = await Dispatcher.UIThread.InvokeAsync(() =>
                        _tabs.Count > 0 && ActiveTab.IsLoading).GetTask().ConfigureAwait(false);
                    if (activeBusy)
                    {
                        await Task.Delay(150, ct).ConfigureAwait(false);
                        continue;
                    }

                    // Pick the next unloaded inactive tab on the UI thread.
                    var next = await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (_tabs.Count <= 1) return ((TabState Tab, string TargetPath, string Normalized)?)null;
                        var curActive = ActiveTab;
                        for (int i = 0; i < _tabs.Count; i++)
                        {
                            var t = _tabs[i];
                            if (ReferenceEquals(t, curActive) || t.HasLoaded || t.IsLoading || string.IsNullOrWhiteSpace(t.Path))
                                continue;
                            string target = t.Path;
                            string norm = AddressBarEngine.NormalizePath(target);
                            t.IsLoading = true;
                            t.ErrorMessage = null;
                            return (t, target, norm);
                        }
                        return null;
                    }).GetTask().ConfigureAwait(false);

                    if (next is null)
                        break;

                    var (tab, targetPath, normalized) = next.Value;
                    var batches = new List<DirectoryEntryData>();
                    var res = await _platform.FileEnumerator.EnumerateDirectoryAsync(normalized, batch =>
                    {
                        lock (batches) batches.AddRange(batch);
                    }, ct).ConfigureAwait(false);

                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        bool stillMatches = _tabs.Contains(tab)
                            && string.Equals(tab.Path, targetPath, StringComparison.OrdinalIgnoreCase)
                            && !tab.HasLoaded;

                        if (ct.IsCancellationRequested)
                        {
                            if (stillMatches)
                                tab.IsLoading = false;
                            return;
                        }

                        if (!stillMatches)
                            return;

                        tab.IsLoading = false;
                        tab.HasLoaded = true;
                        bool isNowActive = ReferenceEquals(tab, ActiveTab);

                        if (!res.Succeeded)
                        {
                            tab.ErrorMessage = res.ErrorMessage ?? "Failed to open folder.";
                            if (isNowActive)
                            {
                                Canvas.IsLoading = false;
                                Canvas.ErrorMessage = tab.ErrorMessage;
                                StatusMessage.Text = tab.ErrorMessage;
                                Canvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(normalized));
                            }
                            if (res.TimedOut)
                                MarkDriveOfflineForPath(normalized);
                            return;
                        }

                        tab.ErrorMessage = null;
                        NotifyDrivePathAccessible(normalized);
                        tab.Catalog.Clear();
                        foreach (var e in batches)
                            tab.Catalog.Add(e.Name, e.Flags, e.Size, e.ModifiedUtcTicks, e.CreatedUtcTicks, e.Sync);
                        tab.Catalog.Sort(tab.SortSpec);
                        tab.Catalog.ApplyFilter(tab.Filter, recompile: true);

                        if (isNowActive)
                        {
                            Canvas.IsLoading = false;
                            Canvas.ErrorMessage = null;
                            StatusMessage.Text = "";
                            Canvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(normalized));
                            AttachWatcher(normalized);
                            UpdateStatusBar();
                            UpdateToolbarIcons();
                            if (_previewPaneOpen) UpdatePreviewPane();
                            StartIntegratedSizeScan(normalized);
                            ScheduleVideoFourFrameQueue();
                            StartExtraColumnMetadataScan(tab, Canvas);
                            if (!_demoMode)
                            {
                                _lastGitRefreshTick = Environment.TickCount64;
                                _ = RefreshGitBadgesAsync(normalized);
                            }
                        }
                        else
                        {
                            ScheduleInactiveTabThumbWarm();
                        }
                    }).GetTask().ConfigureAwait(false);

                    await Task.Delay(100, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (ReferenceEquals(_bgTabRestoreCts, cts))
                    {
                        _bgTabRestoreCts = null;
                        cts.Dispose();
                    }
                    bool anyLeft = false;
                    if (_tabs.Count > 1)
                    {
                        var curActive = ActiveTab;
                        for (int i = 0; i < _tabs.Count; i++)
                        {
                            var t = _tabs[i];
                            if (!ReferenceEquals(t, curActive) && !t.HasLoaded && !t.IsLoading && !string.IsNullOrWhiteSpace(t.Path))
                            {
                                anyLeft = true;
                                break;
                            }
                        }
                    }
                    if (!anyLeft)
                        _bgTabRestorePending = false;
                });
            }
        }, ct);
    }

    private bool ShouldAnimateNavigation()
    {
        if (_demoMode || _settings.NavAnimation == NavAnimMode.Off)
            return false;
        if (_settings.NavAnimation == NavAnimMode.Auto && OperatingSystem.IsWindows())
            return Win32DragDropHelper.AreClientAreaAnimationsEnabled();
        return true;
    }

    private void PlayNavigationSlide(FileCanvas targetCanvas, bool isSecondary, NavSlideDirection direction)
    {
        if (direction == NavSlideDirection.None || !ShouldAnimateNavigation())
            return;

        ref var transform = ref (isSecondary ? ref _secondaryNavTransform : ref _primaryNavTransform);
        ref var timer = ref (isSecondary ? ref _secondaryNavTimer : ref _primaryNavTimer);

        if (transform is null)
        {
            transform = new TranslateTransform();
            targetCanvas.RenderTransform = transform;
        }

        timer?.Stop();
        double startX = direction switch
        {
            NavSlideDirection.DrillIn => 24.0,
            NavSlideDirection.BackOrUp => -24.0,
            _ => 0.0,
        };
        double startY = 0.0;
        double startOpacity = direction == NavSlideDirection.TabSwitch ? 0.65 : 0.55;
        const double durationMs = 200.0;

        var sw = Stopwatch.StartNew();
        transform.X = startX;
        transform.Y = startY;
        targetCanvas.Opacity = startOpacity;

        var localTransform = transform;
        var localCanvas = targetCanvas;
        var animTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        timer = animTimer;
        animTimer.Tick += (_, _) =>
        {
            double t = Math.Clamp(sw.Elapsed.TotalMilliseconds / durationMs, 0.0, 1.0);
            if (t >= 1.0)
            {
                animTimer.Stop();
                localTransform.X = 0;
                localTransform.Y = 0;
                localCanvas.Opacity = 1.0;
                return;
            }
            double inv = 1.0 - t;
            double eased = 1.0 - (inv * inv * inv); // Cubic ease-out
            localTransform.X = startX * (1.0 - eased);
            localTransform.Y = startY * (1.0 - eased);
            localCanvas.Opacity = startOpacity + (1.0 - startOpacity) * eased;
        };
        animTimer.Start();
    }

    private void StopNavigationSlides()
    {
        _primaryNavTimer?.Stop();
        _secondaryNavTimer?.Stop();
        if (_primaryNavTransform is not null) { _primaryNavTransform.X = 0; _primaryNavTransform.Y = 0; }
        if (_secondaryNavTransform is not null) { _secondaryNavTransform.X = 0; _secondaryNavTransform.Y = 0; }
        Canvas.Opacity = 1.0;
        SecondaryCanvas.Opacity = 1.0;
    }

    private void SyncClipboardVisuals()
    {
        var paths = _clipboard?.Paths;
        bool isCut = _clipboard?.IsCut ?? false;
        Canvas.SetClipboardState(paths, isCut);
        SecondaryCanvas.SetClipboardState(paths, isCut);
    }

    private TabState ActivePaneTab => _dualPaneOpen && _secondaryActive ? _secondaryTab : ActiveTab;

    private void SetFilterTextProgrammatically(string? text)
    {
        string value = text ?? "";
        if (string.Equals(FilterBox.Text ?? "", value, StringComparison.Ordinal))
            return;
        _suppressFilterSync = true;
        try { FilterBox.Text = value; }
        finally { _suppressFilterSync = false; }
    }

    private void SyncAddressBarToActivePane()
    {
        if (_tabs.Count == 0) return;
        var paneTab = ActivePaneTab;
        SetFilterTextProgrammatically(paneTab.Filter.Query);
        string path = paneTab.Path;
        if (string.IsNullOrEmpty(path)) return;
        SetAddressTextProgrammatically(path);
        RenderBreadcrumbs(path);
        UpdateWindowTitle(path);
    }

    private void UpdateWindowTitle(string? path = null)
    {
        string target = path ?? (_tabs.Count > 0 ? ActivePaneTab.Path : "");
        if (string.IsNullOrWhiteSpace(target))
        {
            Title = "SharpExplorer";
            return;
        }

        string? root = Path.GetPathRoot(target);
        bool isDriveRoot = !string.IsNullOrEmpty(root)
            && string.Equals(target.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

        if (isDriveRoot && root!.Length >= 2 && root[1] == ':')
        {
            char letter = char.ToUpperInvariant(root[0]);
            var drive = _drives.FirstOrDefault(d => char.ToUpperInvariant(d.Letter) == letter);
            string label = drive is not null ? GetDriveDisplayLabel(drive) : "Local Disk";
            Title = $"{label} ({letter}:) - SharpExplorer";
            return;
        }

        string folderName = GetTabTitle(target);
        Title = string.IsNullOrWhiteSpace(folderName)
            ? "SharpExplorer"
            : $"{folderName} - SharpExplorer";
    }

    private Task NavigateActivePaneAsync(string path, bool pushHistory = true)
        => _dualPaneOpen && _secondaryActive
            ? LoadSecondaryAsync(path)
            : NavigateToAsync(path, pushHistory);

    private async Task NavigateToAsync(string path, bool pushHistory, string? selectFileName = null, NavSlideDirection slide = NavSlideDirection.None)
    {
        Canvas.CancelSlowRename();
        ActiveTab.ArchivePath = null;
        ActiveTab.ArchiveInnerDir = "";
        HideHoverDetails();
        CancelRecursiveSearch();
        Canvas.ResetTypeAhead();
        if (string.IsNullOrWhiteSpace(path)) return;
        string normalized = AddressBarEngine.NormalizePath(path);

        var tab = ActiveTab;
        bool isSameDirectory = tab.HasLoaded
            && !string.IsNullOrEmpty(tab.Path)
            && string.Equals(tab.Path, normalized, StringComparison.OrdinalIgnoreCase);
        double savedScroll = isSameDirectory ? Canvas.ScrollOffset : 0;
        string? savedSelectedName = isSameDirectory ? Canvas.GetSelectedName() : null;
        int savedSelectedIndex = isSameDirectory && Canvas.GetSelectedIndices() is { Count: > 0 } sel ? sel[0] : -1;

        if (!isSameDirectory && !string.IsNullOrEmpty(tab.Path))
        {
            int curSel = Canvas.GetSelectedIndices() is { Count: > 0 } s1 ? s1[0] : -1;
            tab.ScrollMemory[tab.Path] = (Canvas.ScrollOffset, Canvas.GetSelectedName(), curSel);
        }

        if (!isSameDirectory)
            _thumbnails?.ClearOwner(Canvas);

        if (pushHistory && !string.IsNullOrEmpty(tab.Path) && !isSameDirectory)
        {
            tab.BackStack.Add(tab.Path);
            tab.ForwardStack.Clear();
        }

        _listCts?.Cancel();
        _listCts = new CancellationTokenSource();
        var ct = _listCts.Token;

        tab.Path = normalized;
        Canvas.CurrentDirectory = normalized;
        tab.Title = GetTabTitle(normalized);
        if (!(_dualPaneOpen && _secondaryActive))
        {
            SetAddressTextProgrammatically(normalized);
            RenderBreadcrumbs(normalized);
            UpdateWindowTitle(normalized);
        }
        SuggestPanel.IsVisible = false;
        RenderTabs();

        tab.IsLoading = !isSameDirectory;
        tab.ErrorMessage = null;
        if (!isSameDirectory)
        {
            tab.HasLoaded = false;
            tab.Catalog.Clear();
            Canvas.ScrollOffset = 0;
            Canvas.IsLoading = true;
            Canvas.ErrorMessage = null;
            StatusMessage.Text = "Loading…";
            Canvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(normalized));
        }

        var batches = new List<DirectoryEntryData>();
        var res = await _platform.FileEnumerator.EnumerateDirectoryAsync(normalized, batch =>
        {
            lock (batches) batches.AddRange(batch);
        }, ct).ConfigureAwait(false);

        if (ct.IsCancellationRequested) return;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (ct.IsCancellationRequested) return;

            tab.IsLoading = false;
            tab.HasLoaded = true;
            bool isStillActive = ReferenceEquals(tab, ActiveTab) && string.Equals(tab.Path, normalized, StringComparison.OrdinalIgnoreCase);
            if (isStillActive)
                Canvas.IsLoading = false;

            if (!res.Succeeded)
            {
                tab.ErrorMessage = res.ErrorMessage ?? "Failed to open folder.";
                if (isStillActive)
                {
                    Canvas.ErrorMessage = tab.ErrorMessage;
                    StatusMessage.Text = tab.ErrorMessage;
                    Canvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(normalized));
                }
                if (res.TimedOut) MarkDriveOfflineForPath(normalized);
                return;
            }

            tab.ErrorMessage = null;
            RecordHistory(normalized);
            NotifyDrivePathAccessible(normalized);

            if (isSameDirectory)
                tab.Catalog.Clear();
            foreach (var e in batches)
                tab.Catalog.Add(e.Name, e.Flags, e.Size, e.ModifiedUtcTicks, e.CreatedUtcTicks, e.Sync);

            tab.Catalog.Sort(tab.SortSpec);
            tab.Catalog.ApplyFilter(tab.Filter, recompile: true);
            if (!isStillActive)
                return;

            Canvas.ErrorMessage = null;
            Canvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(normalized));
            PlayNavigationSlide(Canvas, isSecondary: false, slide);
            if (_dualPaneOpen && ReferenceEquals(tab, ActiveTab) && ActiveTab.DualCompareActive)
                RefreshDualCompare();
            if (!string.IsNullOrEmpty(selectFileName))
            {
                if (!isSameDirectory && tab.ScrollMemory.TryGetValue(normalized, out var memScroll))
                    Canvas.ScrollOffset = memScroll.ScrollOffset;
                for (int i = 0; i < tab.Catalog.VisibleCount; i++)
                {
                    ref readonly var ve = ref tab.Catalog.GetVisibleEntry(i);
                    if (tab.Catalog.GetNameSpan(in ve).Equals(selectFileName.AsSpan(), StringComparison.OrdinalIgnoreCase))
                    {
                        Canvas.SelectIndex(i, ensureVisible: true);
                        break;
                    }
                }
            }
            else if (isSameDirectory || tab.ScrollMemory.TryGetValue(normalized, out _))
            {
                var restoreScroll = savedScroll;
                var restoreName = savedSelectedName;
                var restoreIdx = savedSelectedIndex;
                if (!isSameDirectory && tab.ScrollMemory.TryGetValue(normalized, out var mem))
                {
                    restoreScroll = mem.ScrollOffset;
                    restoreName = mem.SelectedName;
                    restoreIdx = mem.SelectedIndex;
                }
                bool restored = false;
                if (!string.IsNullOrEmpty(restoreName))
                {
                    for (int i = 0; i < tab.Catalog.VisibleCount; i++)
                    {
                        ref readonly var ve = ref tab.Catalog.GetVisibleEntry(i);
                        if (tab.Catalog.GetNameSpan(in ve).Equals(restoreName.AsSpan(), StringComparison.OrdinalIgnoreCase))
                        {
                            Canvas.SelectIndex(i, ensureVisible: false);
                            restored = true;
                            break;
                        }
                    }
                }
                if (!restored && restoreIdx >= 0 && tab.Catalog.VisibleCount > 0)
                    Canvas.SelectIndex(Math.Clamp(restoreIdx, 0, tab.Catalog.VisibleCount - 1), ensureVisible: false);
                Canvas.ScrollOffset = restoreScroll;
            }
            StatusMessage.Text = "";
            AttachWatcher(normalized);
            UpdateStatusBar();
            UpdateToolbarIcons();
            if (_previewPaneOpen) UpdatePreviewPane();
            if (_settings.SidebarFolderTree) RenderDrives();
            StartIntegratedSizeScan(normalized);
            ScheduleInactiveTabThumbWarm();
            ScheduleBackgroundTabRestore();
            ScheduleVideoFourFrameQueue();
            StartExtraColumnMetadataScan(tab, Canvas);
            if (!_demoMode)
            {
                _lastGitRefreshTick = Environment.TickCount64;
                _ = RefreshGitBadgesAsync(normalized);
            }
        });
    }

    private async Task RefreshGitBadgesAsync(string directoryPath)
    {
        try
        {
            var map = await Task.Run(() =>
            {
                string? RunGit(string args)
                {
                    using var p = new Process
                    {
                        StartInfo = new ProcessStartInfo
                        {
                            FileName = "git",
                            Arguments = args,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true,
                            UseShellExecute = false,
                            CreateNoWindow = true,
                        }
                    };
                    if (!p.Start()) return null;
                    var stdout = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(1500))
                    {
                        try { p.Kill(); } catch { }
                        return null;
                    }
                    return p.ExitCode == 0 ? stdout.GetAwaiter().GetResult() : null;
                }

                string? rootRaw = RunGit($"-C \"{directoryPath}\" rev-parse --show-toplevel");
                if (string.IsNullOrWhiteSpace(rootRaw)) return null;
                string repoRoot = Path.GetFullPath(rootRaw.Trim());

                string? porcelain = RunGit($"--no-optional-locks -C \"{directoryPath}\" status --porcelain --untracked-files=normal");
                if (porcelain is null) return null;

                var parsed = ExplorerUtilities.ParseGitPorcelainStatus(porcelain);
                var result = new Dictionary<string, GitFileStatus>(StringComparer.OrdinalIgnoreCase);
                string dirFull = Path.GetFullPath(directoryPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                foreach (var (rel, status) in parsed)
                {
                    string abs = Path.GetFullPath(Path.Combine(repoRoot, rel.Trim('"')));
                    if (!abs.StartsWith(dirFull, StringComparison.OrdinalIgnoreCase)) continue;
                    string sub = Path.GetRelativePath(dirFull, abs);
                    if (sub == "." || sub.StartsWith("..", StringComparison.Ordinal)) continue;

                    int sep = sub.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
                    string name = sep >= 0 ? sub[..sep] : sub;
                    var effective = sep >= 0 ? GitFileStatus.Modified : status;
                    if (!result.TryGetValue(name, out var existing) || (int)effective < (int)existing)
                        result[name] = effective;
                }
                return result;
            }).ConfigureAwait(false);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (string.Equals(ActiveTab.Path, directoryPath, StringComparison.OrdinalIgnoreCase))
                    Canvas.SetGitStatuses(map);
            });
        }
        catch
        {
            // Ignore when git is unavailable or directory is not a repository
        }
    }

    private void RecordHistory(string path)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        for (int i = 0; i < _history.Count; i++)
        {
            if (string.Equals(_history[i].Path.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                _history[i] = new FolderVisit(path, now, _history[i].VisitCount + 1);
                return;
            }
        }
        _history.Add(new FolderVisit(path, now, 1));
    }

    private void SetAddressTextProgrammatically(string text, bool moveCaretToEnd = false)
    {
        _suppressedAddressText = text;
        AddressBox.Text = text;
        if (moveCaretToEnd)
            AddressBox.CaretIndex = text.Length;
    }

    private void OnAddressTextChanged()
    {
        string text = AddressBox.Text ?? "";
        if (_suppressedAddressText is not null && string.Equals(text, _suppressedAddressText, StringComparison.Ordinal))
        {
            _suppressedAddressText = null;
            return;
        }
        _suppressedAddressText = null;
        _suggestOriginalText = text;

        if (!AddressBarEngine.IsCompletable(text))
        {
            SuggestPanel.IsVisible = false;
            return;
        }

        // 1. Instant in-memory history prefix suggestions (zero disk I/O on UI thread)
        var instant = AddressBarEngine.SuggestPrefixes(_history, text, AddressBarEngine.MaxSuggestions);
        ShowSuggestions(instant);

        // 2. Background merge with live filesystem & non-prompting UNC share listings
        _suggestCts?.Cancel();
        _suggestCts = new CancellationTokenSource();
        var ct = _suggestCts.Token;
        bool hidden = _settings.ShowHidden;

        _ = Task.Run(async () =>
        {
            try
            {
                var live = await _platform.FileEnumerator.CompleteDirectoriesAsync(text, AddressBarEngine.MaxSuggestions, hidden, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) return;
                var merged = AddressBarEngine.MergeSuggestions(instant, live, AddressBarEngine.MaxSuggestions);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (!ct.IsCancellationRequested && AddressBox.IsFocused)
                        ShowSuggestions(merged);
                });
            }
            catch
            {
                // Ignore stale/cancelled completion errors
            }
        }, ct);
    }

    private void ShowSuggestions(List<string> items)
    {
        _currentSuggestions = items;
        _suggestSelIndex = -1;
        SuggestList.Children.Clear();

        if (items.Count == 0)
        {
            SuggestPanel.IsVisible = false;
            return;
        }

        var textBrush = AppDialogs.ResolveThemeBrush("SeText", this);
        for (int i = 0; i < items.Count; i++)
        {
            string val = items[i];
            var btn = new Button
            {
                Content = new TextBlock { Text = val, FontFamily = new FontFamily("Consolas"), FontSize = 12, Foreground = textBrush },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 5),
                CornerRadius = new CornerRadius(5),
                Background = Brushes.Transparent,
            };
            btn.Click += (_, _) =>
            {
                ExitAddressEditMode(restorePath: false);
                _ = SubmitAddressAsync(val, fromCompletion: true);
            };
            SuggestList.Children.Add(btn);
        }

        UpdateSuggestionSelectionVisual();
        SuggestPanel.IsVisible = true;
    }

    private void UpdateSuggestionSelectionVisual()
    {
        var activeBg = AppDialogs.ResolveThemeBrush("SeAccentBg", this);
        var activeFg = new SolidColorBrush(Color.Parse(_isDark ? "#93C5FD" : "#1D4ED8"));
        var normalFg = AppDialogs.ResolveThemeBrush("SeText", this);

        for (int i = 0; i < SuggestList.Children.Count; i++)
        {
            if (SuggestList.Children[i] is not Button btn) continue;
            bool sel = i == _suggestSelIndex;
            btn.Background = sel ? activeBg : Brushes.Transparent;
            if (btn.Content is TextBlock tb)
            {
                tb.Foreground = sel ? activeFg : normalFg;
                tb.FontWeight = sel ? FontWeight.SemiBold : FontWeight.Normal;
            }
        }
    }

    private void RenderBreadcrumbs(string path)
    {
        BreadcrumbHost.Children.Clear();
        var segments = AddressBarEngine.BuildBreadcrumbs(path);
        var textBrush = AppDialogs.ResolveThemeBrush("SeText", this);
        var mutedBrush = AppDialogs.ResolveThemeBrush("SeMuted", this);

        for (int i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            bool isLast = i == segments.Count - 1;
            string capturedPath = seg.FullPath;

            var btn = new Button
            {
                Classes = { "crumb-btn" },
                Height = 22,
                Cursor = new Cursor(StandardCursorType.Hand),
                Content = new TextBlock
                {
                    Text = seg.Label,
                    FontSize = 12.2,
                    FontWeight = isLast ? FontWeight.SemiBold : FontWeight.Normal,
                    Foreground = textBrush,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            ToolTip.SetTip(btn, seg.FullPath);
            btn.Click += (_, _) => _ = NavigateActivePaneAsync(capturedPath, pushHistory: true);
            AttachDirectoryDropTarget(
                btn,
                () => capturedPath,
                () => new TabState { Path = capturedPath },
                isSecondary: false);
            BreadcrumbHost.Children.Add(btn);

            if (!isLast)
            {
                var crumbSep = LucideIcon.Create(LucideIcon.ChevronRight, 11, mutedBrush, 1.8);
                crumbSep.Margin = new Thickness(1, 0);
                BreadcrumbHost.Children.Add(crumbSep);
            }
        }

        Dispatcher.UIThread.Post(() =>
        {
            BreadcrumbScrollViewer.Offset = new Vector(double.MaxValue, 0);
        }, DispatcherPriority.Loaded);
    }

    private void OnBreadcrumbPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(BreadcrumbBorder).Properties.IsLeftButtonPressed)
            return;

        // Ignore clicks on individual crumb buttons so they navigate immediately
        for (var cur = e.Source as Visual; cur is not null; cur = cur.GetVisualParent())
        {
            if (cur is Button)
                return;
            if (ReferenceEquals(cur, BreadcrumbBorder))
                break;
        }

        EnterAddressEditMode(selectAll: true);
        e.Handled = true;
    }

    private void EnterAddressEditMode(bool selectAll = true)
    {
        BreadcrumbBorder.IsVisible = false;
        AddressBox.IsVisible = true;
        SetAddressTextProgrammatically(ActivePaneTab.Path);
        AddressBox.Focus();
        if (selectAll)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (AddressBox.IsFocused)
                    AddressBox.SelectAll();
            });
        }
    }

    private void ExitAddressEditMode(bool restorePath = true)
    {
        DismissSuggestions();
        if (restorePath && _tabs.Count > 0)
            SetAddressTextProgrammatically(ActivePaneTab.Path);
        AddressBox.IsVisible = false;
        BreadcrumbBorder.IsVisible = true;
        if (_tabs.Count > 0)
            RenderBreadcrumbs(ActivePaneTab.Path);
    }

    private void OnAddressPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
    {
        if (!AddressBox.IsFocused && e.GetCurrentPoint(AddressBox).Properties.IsLeftButtonPressed)
        {
            AddressBox.Focus();
            AddressBox.SelectAll();
            e.Handled = true;
        }
    }

    private void OnAddressKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (SuggestPanel.IsVisible)
            {
                bool hadSelection = _suggestSelIndex >= 0;
                DismissSuggestions();
                if (hadSelection)
                    SetAddressTextProgrammatically(_suggestOriginalText, moveCaretToEnd: true);
                e.Handled = true;
            }
            else
            {
                ExitAddressEditMode();
                Canvas.Focus();
                e.Handled = true;
            }
            return;
        }
        if (SuggestPanel.IsVisible && e.Key == Key.Down && _currentSuggestions.Count > 0)
        {
            _suggestCts?.Cancel();
            _suggestSelIndex = (_suggestSelIndex + 1) % _currentSuggestions.Count;
            SetAddressTextProgrammatically(_currentSuggestions[_suggestSelIndex], moveCaretToEnd: true);
            UpdateSuggestionSelectionVisual();
            e.Handled = true;
            return;
        }
        if (SuggestPanel.IsVisible && e.Key == Key.Up && _currentSuggestions.Count > 0)
        {
            _suggestCts?.Cancel();
            _suggestSelIndex = _suggestSelIndex <= 0 ? _currentSuggestions.Count - 1 : _suggestSelIndex - 1;
            SetAddressTextProgrammatically(_currentSuggestions[_suggestSelIndex], moveCaretToEnd: true);
            UpdateSuggestionSelectionVisual();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter)
        {
            bool picked = SuggestPanel.IsVisible && _suggestSelIndex >= 0;
            string target = picked ? _currentSuggestions[_suggestSelIndex] : (AddressBox.Text ?? "");
            ExitAddressEditMode(restorePath: false);
            _ = SubmitAddressAsync(target, fromCompletion: picked);
            e.Handled = true;
        }
    }

    private async Task SubmitAddressAsync(string raw, bool fromCompletion)
    {
        string activePath = ActivePaneTab.Path;
        var resolution = AddressBarEngine.ClassifyInput(
            raw,
            _settings.Aliases,
            fromCompletion,
            pickerOpen: false,
            addressCommandsEnabled: _settings.AddressCommands,
            hasOpenDirectory: !string.IsNullOrEmpty(activePath));

        if (resolution.Kind == AddressResolutionKind.Empty) return;

        string candidate = AddressBarEngine.ResolveCandidatePath(raw, activePath, _settings.Aliases);
        if (string.IsNullOrEmpty(candidate)) return;

        // Off-thread probe resuming on the UI thread (no ConfigureAwait(false)!)
        (bool IsDir, bool IsFile) probe = (false, false);
        bool probeTimedOut = false;
        try
        {
            probe = await Task.Run(() => (Directory.Exists(candidate), File.Exists(candidate)))
                .WaitAsync(AddressBarEngine.DiskProbeLimit);
        }
        catch (TimeoutException)
        {
            probeTimedOut = true;
        }
        catch
        {
            // Inaccessible; fall through to NavigateActivePaneAsync for status error display
        }

        if (probe.IsDir)
        {
            await NavigateActivePaneAsync(candidate, pushHistory: true);
            return;
        }

        if (probe.IsFile && !fromCompletion)
        {
            string? parent = Path.GetDirectoryName(candidate);
            string fileName = Path.GetFileName(candidate);
            _platform.Launcher.OpenWithDefaultApp(candidate, out string? err);
            if (!string.IsNullOrEmpty(parent))
            {
                if (_dualPaneOpen && _secondaryActive)
                    await LoadSecondaryAsync(parent);
                else
                    await NavigateToAsync(parent, pushHistory: true, selectFileName: fileName);
            }
            StatusMessage.Text = err ?? $"Opened {fileName}";
            return;
        }

        if (!probeTimedOut && resolution.CanProbeFileOrCommand && resolution.Kind == AddressResolutionKind.CommandOrRelative)
        {
            string trimmed = raw.Trim();
            string exe;
            string args;
            if (trimmed.StartsWith('"'))
            {
                int closeQuote = trimmed.IndexOf('"', 1);
                if (closeQuote > 1)
                {
                    exe = trimmed[1..closeQuote];
                    args = trimmed[(closeQuote + 1)..].TrimStart();
                }
                else
                {
                    exe = trimmed.Trim('"');
                    args = "";
                }
            }
            else
            {
                string[] parts = trimmed.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                exe = parts[0];
                args = parts.Length > 1 ? parts[1] : "";
            }

            if (AddressBarEngine.TryResolveAllowedCommand(exe, activePath, out string resolvedExe))
            {
                bool launched = _platform.Launcher.RunCommand(resolvedExe, args, activePath, out string? err);
                StatusMessage.Text = launched ? $"Started command: {exe}" : (err ?? $"Could not run {exe}");
                if (launched) return;
            }
        }

        await NavigateActivePaneAsync(candidate, pushHistory: true);
    }

    private void ApplyFilter()
    {
        if (_suppressFilterSync || _tabs.Count == 0) return;
        bool useSec = _dualPaneOpen && _secondaryActive;
        var tab = useSec ? _secondaryTab : ActiveTab;
        var canvas = useSec ? SecondaryCanvas : Canvas;
        string q = FilterBox.Text ?? "";
        if (tab.RecursiveSearchActive && string.IsNullOrWhiteSpace(q))
        {
            CancelRecursiveSearch(tab);
            tab.Filter.Query = "";
            if (useSec)
                _ = LoadSecondaryAsync(tab.Path, pushHistory: false);
            else
                _ = NavigateToAsync(tab.Path, pushHistory: false);
            return;
        }
        tab.Filter.Query = q;
        tab.Catalog.ApplyFilter(tab.Filter, recompile: true);
        canvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(tab.Path));
        if (_dualPaneOpen && ActiveTab.DualCompareActive)
            RefreshDualCompare();
        UpdateStatusBar();
        UpdateToolbarIcons();
    }

    private void OnFilterKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            StartRecursiveSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && (ActivePaneTab.RecursiveSearchActive || !string.IsNullOrEmpty(FilterBox.Text)))
        {
            bool wasSearch = ActivePaneTab.RecursiveSearchActive;
            FilterBox.Text = "";
            if (!wasSearch)
                (_dualPaneOpen && _secondaryActive ? SecondaryCanvas : Canvas).Focus();
            e.Handled = true;
        }
    }

    private void CancelRecursiveSearch(TabState? targetTab = null)
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;
        bool changed = false;
        if (targetTab is not null)
        {
            if (targetTab.RecursiveSearchActive)
            {
                targetTab.RecursiveSearchActive = false;
                changed = true;
            }
        }
        else if (_tabs.Count > 0)
        {
            if (ActiveTab.RecursiveSearchActive)
            {
                ActiveTab.RecursiveSearchActive = false;
                changed = true;
            }
            if (_dualPaneOpen && _secondaryTab.RecursiveSearchActive)
            {
                _secondaryTab.RecursiveSearchActive = false;
                changed = true;
            }
        }
        if (_recursiveSearchActive)
        {
            _recursiveSearchActive = false;
            changed = true;
        }
        if (changed)
            UpdateToolbarIcons();
    }

    private void StartRecursiveSearch()
    {
        if (_tabs.Count == 0) return;
        string query = (FilterBox.Text ?? "").Trim();
        bool useSec = _dualPaneOpen && _secondaryActive;
        var tab = useSec ? _secondaryTab : ActiveTab;
        var canvas = useSec ? SecondaryCanvas : Canvas;
        if (string.IsNullOrEmpty(query))
        {
            CancelRecursiveSearch(tab);
            if (useSec)
                _ = LoadSecondaryAsync(tab.Path, pushHistory: false);
            else
                _ = NavigateToAsync(tab.Path, pushHistory: false);
            return;
        }

        string searchRoot = tab.Path;
        if (string.IsNullOrWhiteSpace(searchRoot) || !Directory.Exists(searchRoot))
        {
            StatusMessage.Text = "Cannot search: folder does not exist.";
            return;
        }

        CancelRecursiveSearch(tab);
        if (useSec)
            StopSecondaryIntegratedSizeScan();
        else
        {
            _listCts?.Cancel();
            StopIntegratedSizeScan();
        }

        tab.RecursiveSearchActive = true;
        if (!useSec) _recursiveSearchActive = true;
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        tab.Filter.Query = query;
        tab.Catalog.Clear();
        tab.IsLoading = true;
        tab.ErrorMessage = null;
        canvas.IsLoading = true;
        canvas.ErrorMessage = null;
        canvas.Bind(tab.Catalog, tab.SortSpec, null);
        StatusMessage.Text = $"Searching '{query}'…";
        UpdateStatusBar();
        UpdateToolbarIcons();

        bool showHidden = _settings.ShowHidden;
        bool showSystem = _settings.ShowSystemFiles;
        bool showDotFiles = _settings.ShowDotFiles;
        var matcher = BuildRecursiveSearchMatcher(query);
        var sw = System.Diagnostics.Stopwatch.StartNew();

        const int maxResults = 5000;

        _ = Task.Run(() =>
        {
            var pending = new List<DirectoryEntryData>(128);
            var queue = new Queue<string>();
            queue.Enqueue(searchRoot);
            int scanned = 0;
            int matched = 0;
            bool capped = false;
            long lastFlushMs = 0;

            void FlushBatch(bool isFinal)
            {
                List<DirectoryEntryData>? batch = null;
                if (pending.Count > 0)
                {
                    batch = pending;
                    pending = new List<DirectoryEntryData>(128);
                }

                int curScanned = scanned;
                int curMatched = matched;
                bool curCapped = capped;
                double elapsedSec = sw.Elapsed.TotalSeconds;

                Dispatcher.UIThread.Post(() =>
                {
                    var currentPaneTab = useSec ? _secondaryTab : ActiveTab;
                    if (ct.IsCancellationRequested || !tab.RecursiveSearchActive || !ReferenceEquals(currentPaneTab, tab) || !string.Equals(tab.Path, searchRoot, StringComparison.OrdinalIgnoreCase))
                        return;

                    if (batch is not null)
                    {
                        for (int i = 0; i < batch.Count; i++)
                        {
                            var e = batch[i];
                            tab.Catalog.Add(e.Name, e.Flags, e.Size, e.ModifiedUtcTicks, e.CreatedUtcTicks, e.Sync);
                        }
                    }

                    var searchDisplayFilter = new FilterOptions
                    {
                        Query = "",
                        ShowHidden = showHidden,
                        ShowSystem = showSystem,
                        ShowDotFiles = showDotFiles
                    };
                    if (isFinal)
                    {
                        tab.IsLoading = false;
                        canvas.IsLoading = false;
                        tab.Catalog.Sort(tab.SortSpec);
                        tab.Catalog.ApplyFilter(searchDisplayFilter, recompile: true);
                        StatusMessage.Text = curCapped
                            ? $"Search stopped at {maxResults:N0} matches ({curScanned:N0} scanned, {elapsedSec:0.0} s)"
                            : $"Search complete: {curMatched:N0} match(es) ({curScanned:N0} scanned, {elapsedSec:0.0} s)";
                    }
                    else
                    {
                        tab.Catalog.ApplyFilter(searchDisplayFilter, recompile: true);
                        StatusMessage.Text = $"Searching '{query}'… {curMatched:N0} match(es) ({curScanned:N0} scanned)";
                    }

                    canvas.Bind(tab.Catalog, tab.SortSpec, null);
                    if (_dualPaneOpen && ActiveTab.DualCompareActive)
                        RefreshDualCompare();
                    UpdateStatusBar();
                    if (isFinal)
                        ScheduleVideoFourFrameQueueDebounced();
                });
            }

            try
            {
                while (queue.Count > 0 && !ct.IsCancellationRequested && !capped)
                {
                    string dir = queue.Dequeue();
                    IEnumerable<FileSystemInfo> items;
                    try
                    {
                        items = new DirectoryInfo(dir).EnumerateFileSystemInfos();
                    }
                    catch
                    {
                        continue;
                    }

                    foreach (var info in items)
                    {
                        if (ct.IsCancellationRequested) break;
                        scanned++;

                        var attrs = info.Attributes;
                        bool isHidden = (attrs & FileAttributes.Hidden) != 0;
                        bool isSystem = (attrs & FileAttributes.System) != 0;
                        bool isDir = (attrs & FileAttributes.Directory) != 0;
                        bool isReparse = (attrs & FileAttributes.ReparsePoint) != 0;
                        bool isDot = info.Name.StartsWith('.');

                        if (isSystem && !showSystem) continue;
                        if (isHidden && !showHidden) continue;
                        if (isDot && !showDotFiles) continue;

                        if (isDir && !isReparse)
                            queue.Enqueue(info.FullName);

                        if (matcher(info.Name, isDir))
                        {
                            string rel = Path.GetRelativePath(searchRoot, info.FullName);
                            EntryFlags flags = EntryFlags.None;
                            if (isDir) flags |= EntryFlags.Directory;
                            if (isHidden) flags |= EntryFlags.Hidden;
                            if (isSystem) flags |= EntryFlags.System;
                            if ((attrs & FileAttributes.ReadOnly) != 0) flags |= EntryFlags.ReadOnly;
                            if (isReparse) flags |= EntryFlags.Symlink;

                            long size = 0;
                            if (!isDir && info is FileInfo fi)
                            {
                                try { size = fi.Length; } catch { size = 0; }
                            }

                            long modTicks = 0;
                            long creTicks = 0;
                            try { modTicks = info.LastWriteTimeUtc.Ticks; } catch { }
                            try { creTicks = info.CreationTimeUtc.Ticks; } catch { }

                            pending.Add(new DirectoryEntryData(rel, flags, size, modTicks, creTicks, SyncState.None));
                            matched++;

                            if (matched >= maxResults)
                            {
                                capped = true;
                                break;
                            }
                        }

                        long nowMs = sw.ElapsedMilliseconds;
                        if (nowMs - lastFlushMs >= 400)
                        {
                            lastFlushMs = nowMs;
                            FlushBatch(isFinal: false);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (!ct.IsCancellationRequested)
                FlushBatch(isFinal: true);
        }, ct);
    }

    private static Func<string, bool, bool> BuildRecursiveSearchMatcher(string rawQuery)
    {
        string q = rawQuery.Trim();
        if (q.StartsWith("re:", StringComparison.OrdinalIgnoreCase) && q.Length > 3)
        {
            try
            {
                var rx = new System.Text.RegularExpressions.Regex(
                    q[3..],
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(150));
                return (name, _) =>
                {
                    try { return rx.IsMatch(name); }
                    catch { return false; }
                };
            }
            catch (ArgumentException) { }
        }

        if ((q.StartsWith("ext:", StringComparison.OrdinalIgnoreCase) && q.Length > 4)
            || (q.StartsWith("-ext:", StringComparison.OrdinalIgnoreCase) && q.Length > 5))
        {
            bool exclude = q[0] == '-';
            string body = q[(exclude ? 5 : 4)..];
            var exts = new HashSet<string>(
                body.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(p => p.TrimStart('=', '.'))
                    .Where(p => p.Length > 0),
                StringComparer.OrdinalIgnoreCase);

            if (exts.Count > 0)
            {
                return (name, isDir) =>
                {
                    if (isDir) return exclude;
                    string ext = Path.GetExtension(name).TrimStart('.');
                    if (ext.Length == 0 || name.StartsWith('.') && name.IndexOf('.', 1) < 0)
                        return exclude;
                    bool hit = exts.Contains(ext);
                    return exclude ? !hit : hit;
                };
            }
        }

        if (q.Contains('*') || q.Contains('?'))
        {
            string pattern = "^" + System.Text.RegularExpressions.Regex.Escape(q)
                .Replace("\\*", ".*")
                .Replace("\\?", ".") + "$";
            var rx = new System.Text.RegularExpressions.Regex(
                pattern,
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(150));
            return (name, _) =>
            {
                try { return rx.IsMatch(name); }
                catch { return false; }
            };
        }

        return (name, _) => name.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private void OnColumnHeaderClicked(SortKey key, bool shiftHeld)
    {
        var tab = ActiveTab;
        var selectedNames = Canvas.GetSelectedNames();
        string? primaryName = Canvas.SelectedIndex >= 0 && Canvas.SelectedIndex < tab.Catalog.VisibleCount
            ? tab.Catalog.GetNameString(in tab.Catalog.GetVisibleEntry(Canvas.SelectedIndex))
            : null;

        if (shiftHeld)
            tab.SortSpec.AddOrToggleSecondary(key);
        else if (tab.SortSpec.Primary.Key == key)
            tab.SortSpec.SetPrimary(key, !tab.SortSpec.Primary.Descending);
        else
            tab.SortSpec.SetPrimary(key, key is SortKey.Size or SortKey.Allocated or SortKey.Percent);

        tab.Catalog.Sort(tab.SortSpec);
        tab.Catalog.ApplyFilter(tab.Filter, recompile: false);
        Canvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(tab.Path));
        if (selectedNames.Count > 0)
            Canvas.RestoreSelectionByNames(selectedNames, primaryName, ensureVisible: true);
        ScheduleVideoFourFrameQueueDebounced();
    }

    private void OnSecondaryColumnHeaderClicked(SortKey key, bool shiftHeld)
    {
        var tab = _secondaryTab;
        var selectedNames = SecondaryCanvas.GetSelectedNames();
        string? primaryName = SecondaryCanvas.SelectedIndex >= 0 && SecondaryCanvas.SelectedIndex < tab.Catalog.VisibleCount
            ? tab.Catalog.GetNameString(in tab.Catalog.GetVisibleEntry(SecondaryCanvas.SelectedIndex))
            : null;

        if (shiftHeld)
            tab.SortSpec.AddOrToggleSecondary(key);
        else if (tab.SortSpec.Primary.Key == key)
            tab.SortSpec.SetPrimary(key, !tab.SortSpec.Primary.Descending);
        else
            tab.SortSpec.SetPrimary(key, key is SortKey.Size or SortKey.Allocated or SortKey.Percent);

        tab.Catalog.Sort(tab.SortSpec);
        tab.Catalog.ApplyFilter(tab.Filter, recompile: false);
        SecondaryCanvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(tab.Path));
        if (selectedNames.Count > 0)
            SecondaryCanvas.RestoreSelectionByNames(selectedNames, primaryName, ensureVisible: true);
    }

    private void OnItemActivated(int visibleIndex) => ActivateItem(ActiveTab, isSecondary: false, visibleIndex);

    private void ActivateItem(TabState tab, bool isSecondary, int visibleIndex)
    {
        if (visibleIndex < 0 || visibleIndex >= tab.Catalog.VisibleCount) return;

        ref readonly var entry = ref tab.Catalog.GetVisibleEntry(visibleIndex);
        string name = tab.Catalog.GetNameString(in entry);

        // Inside a browsed archive VFS
        if (!isSecondary && !string.IsNullOrEmpty(tab.ArchivePath))
        {
            string innerPath = string.IsNullOrEmpty(tab.ArchiveInnerDir)
                ? name
                : $"{tab.ArchiveInnerDir}/{name}";
            if (entry.IsDirectory)
            {
                BrowseArchive(tab.ArchivePath, innerPath);
            }
            else
            {
                _ = OpenArchiveEntryAsync(tab.ArchivePath, innerPath, name);
            }
            return;
        }

        string full = Path.Combine(tab.Path, name);

        if (entry.IsDirectory)
        {
            _ = isSecondary
                ? LoadSecondaryAsync(full, slide: NavSlideDirection.DrillIn)
                : NavigateToAsync(full, pushHistory: true, slide: NavSlideDirection.DrillIn);
        }
        else if (!isSecondary && ArchiveBrowser.IsArchivePath(full) && !ArchiveBrowser.ShouldExecuteInsteadOfBrowse(full))
        {
            BrowseArchive(full);
        }
        else
        {
            _platform.Launcher.OpenWithDefaultApp(full, out string? err);
            StatusMessage.Text = err ?? $"Opened {name}";
        }
    }

    private async Task OpenArchiveEntryAsync(string archivePath, string innerPath, string displayName)
    {
        try
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "SharpExplorer-ArchivePreview");
            ArchiveBrowser.EvictTempCache(tempRoot);
            string extracted = await Task.Run(() => ArchiveBrowser.ExtractEntryToTemp(archivePath, innerPath, tempRoot));
            _platform.Launcher.OpenWithDefaultApp(extracted, out string? err);
            StatusMessage.Text = err ?? $"Opened {displayName} (from archive)";
        }
        catch (Exception ex)
        {
            await AppDialogs.ShowNoticeAsync(this, "Archive Entry Error", ex.Message);
        }
    }

    private void BrowseArchive(string archivePath, string innerDir = "")
    {
        try
        {
            var entries = ArchiveBrowser.ListEntries(archivePath, innerDir);
            var tab = ActiveTab;
            tab.ArchivePath = archivePath;
            tab.ArchiveInnerDir = innerDir.Replace('\\', '/').Trim('/');
            tab.Catalog.Clear();
            foreach (var e in entries)
                tab.Catalog.Add(e.Name, e.IsDirectory ? EntryFlags.Directory : EntryFlags.Archive, e.Size, e.ModifiedUtc.UtcTicks, e.ModifiedUtc.UtcTicks);
            tab.Catalog.Sort(tab.SortSpec);
            tab.Catalog.ApplyFilter(tab.Filter, recompile: true);
            Canvas.Bind(tab.Catalog, tab.SortSpec);
            string displayPath = string.IsNullOrEmpty(tab.ArchiveInnerDir)
                ? archivePath
                : $"{archivePath}::{tab.ArchiveInnerDir}";
            SetAddressTextProgrammatically(displayPath);
            StatusMessage.Text = $"Archive: {Path.GetFileName(archivePath)}" +
                (string.IsNullOrEmpty(tab.ArchiveInnerDir) ? "" : $"/{tab.ArchiveInnerDir}") +
                $" ({entries.Count} items)";
            UpdateStatusBar();
        }
        catch (NotSupportedException ex)
        {
            _ = AppDialogs.ShowNoticeAsync(this, "Archive Format Not Yet Supported", ex.Message);
            StatusMessage.Text = ex.Message;
        }
        catch (Exception ex)
        {
            StatusMessage.Text = $"Archive error: {ex.Message}";
        }
    }

    private void GoBack()
    {
        if (_dualPaneOpen && _secondaryActive)
        {
            if (_secondaryTab.BackStack.Count == 0) return;
            string curSec = _secondaryTab.Path.TrimEnd('\\', '/');
            string prevSec = _secondaryTab.BackStack[^1];
            _secondaryTab.BackStack.RemoveAt(_secondaryTab.BackStack.Count - 1);
            _secondaryTab.ForwardStack.Add(_secondaryTab.Path);
            string? childSec = string.Equals(Path.GetDirectoryName(curSec), prevSec.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileName(curSec)
                : null;
            _ = LoadSecondaryAsync(prevSec, slide: NavSlideDirection.BackOrUp, pushHistory: false, selectFileName: string.IsNullOrEmpty(childSec) ? null : childSec);
            return;
        }
        var tab = ActiveTab;
        if (!string.IsNullOrEmpty(tab.ArchivePath))
        {
            GoUp();
            return;
        }
        if (tab.BackStack.Count == 0) return;
        string cur = tab.Path.TrimEnd('\\', '/');
        string prev = tab.BackStack[^1];
        tab.BackStack.RemoveAt(tab.BackStack.Count - 1);
        tab.ForwardStack.Add(tab.Path);
        string? child = string.Equals(Path.GetDirectoryName(cur), prev.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileName(cur)
            : null;
        _ = NavigateToAsync(prev, pushHistory: false, selectFileName: string.IsNullOrEmpty(child) ? null : child, slide: NavSlideDirection.BackOrUp);
    }

    private void GoForward()
    {
        if (_dualPaneOpen && _secondaryActive)
        {
            if (_secondaryTab.ForwardStack.Count == 0) return;
            string nextSec = _secondaryTab.ForwardStack[^1];
            _secondaryTab.ForwardStack.RemoveAt(_secondaryTab.ForwardStack.Count - 1);
            _secondaryTab.BackStack.Add(_secondaryTab.Path);
            _ = LoadSecondaryAsync(nextSec, slide: NavSlideDirection.DrillIn, pushHistory: false);
            return;
        }
        var tab = ActiveTab;
        if (tab.ForwardStack.Count == 0) return;
        string next = tab.ForwardStack[^1];
        tab.ForwardStack.RemoveAt(tab.ForwardStack.Count - 1);
        tab.BackStack.Add(tab.Path);
        _ = NavigateToAsync(next, pushHistory: false, slide: NavSlideDirection.DrillIn);
    }

    private void GoUp()
    {
        if (_dualPaneOpen && _secondaryActive)
        {
            GoUpSecondary();
            return;
        }
        var tab = ActiveTab;
        if (!string.IsNullOrEmpty(tab.ArchivePath))
        {
            if (!string.IsNullOrEmpty(tab.ArchiveInnerDir))
            {
                int slash = tab.ArchiveInnerDir.LastIndexOf('/');
                string parentInner = slash >= 0 ? tab.ArchiveInnerDir[..slash] : "";
                BrowseArchive(tab.ArchivePath, parentInner);
            }
            else
            {
                string? outerDir = Path.GetDirectoryName(tab.ArchivePath);
                tab.ArchivePath = null;
                tab.ArchiveInnerDir = "";
                if (!string.IsNullOrEmpty(outerDir))
                    _ = NavigateToAsync(outerDir, pushHistory: false, slide: NavSlideDirection.BackOrUp);
            }
            return;
        }
        string cur = tab.Path.TrimEnd('\\', '/');
        string? parent = Path.GetDirectoryName(cur);
        string childName = Path.GetFileName(cur);
        if (!string.IsNullOrEmpty(parent))
            _ = NavigateToAsync(parent, pushHistory: true, selectFileName: string.IsNullOrEmpty(childName) ? null : childName, slide: NavSlideDirection.BackOrUp);
    }

    private void GoUpSecondary()
    {
        string cur = _secondaryTab.Path.TrimEnd('\\', '/');
        string? parent = Path.GetDirectoryName(cur);
        string childName = Path.GetFileName(cur);
        if (!string.IsNullOrEmpty(parent))
            _ = LoadSecondaryAsync(parent, slide: NavSlideDirection.BackOrUp, selectFileName: string.IsNullOrEmpty(childName) ? null : childName);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.T)
        {
            AddTab(ActiveTab.Path, navigate: true);
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.W && _tabs.Count > 1)
        {
            CloseTab(_activeTabIndex);
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Tab && _tabs.Count > 1)
        {
            int dir = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1;
            _activeTabIndex = (_activeTabIndex + dir + _tabs.Count) % _tabs.Count;
            RenderTabs();
            BindActiveTab();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) && e.Key == Key.Left && !AddressBox.IsFocused)
        {
            GoBack();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) && e.Key == Key.Right && !AddressBox.IsFocused)
        {
            GoForward();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) && e.Key == Key.Up && !AddressBox.IsFocused)
        {
            if (_secondaryActive && _dualPaneOpen) GoUpSecondary();
            else GoUp();
            e.Handled = true;
        }
        else if ((e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.L)
            || (e.KeyModifiers.HasFlag(KeyModifiers.Alt) && e.Key == Key.D))
        {
            EnterAddressEditMode(selectAll: true);
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.F)
        {
            FilterBox.Focus();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.C && !AddressBox.IsFocused && !FilterBox.IsFocused && !InlineEditBox.IsFocused)
        {
            var srcCanvas = _secondaryActive && _dualPaneOpen ? SecondaryCanvas : Canvas;
            var srcDir = _secondaryActive && _dualPaneOpen ? _secondaryTab.Path : ActiveTab.Path;
            var names = srcCanvas.GetSelectedNames();
            if (names.Count > 0)
            {
                var paths = names.Select(n => Path.Combine(srcDir, n)).ToList();
                if (_dualPaneOpen)
                {
                    string dstDir = _secondaryActive ? ActiveTab.Path : _secondaryTab.Path;
                    if (!string.IsNullOrWhiteSpace(dstDir))
                        _ = StartTransferAsync(TransferKind.Copy, paths, dstDir);
                }
                else
                {
                    _clipboard = (paths, false);
                    SyncClipboardVisuals();
                    StatusMessage.Text = names.Count == 1 ? $"Copied {names[0]}" : $"Copied {names.Count} items";
                }
                e.Handled = true;
            }
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.X && !AddressBox.IsFocused && !FilterBox.IsFocused && !InlineEditBox.IsFocused)
        {
            var srcCanvas = _secondaryActive && _dualPaneOpen ? SecondaryCanvas : Canvas;
            var srcDir = _secondaryActive && _dualPaneOpen ? _secondaryTab.Path : ActiveTab.Path;
            var names = srcCanvas.GetSelectedNames();
            if (names.Count > 0)
            {
                var paths = names.Select(n => Path.Combine(srcDir, n)).ToList();
                if (_dualPaneOpen)
                {
                    string dstDir = _secondaryActive ? ActiveTab.Path : _secondaryTab.Path;
                    if (!string.IsNullOrWhiteSpace(dstDir))
                        _ = StartTransferAsync(TransferKind.Move, paths, dstDir);
                }
                else
                {
                    _clipboard = (paths, true);
                    SyncClipboardVisuals();
                    StatusMessage.Text = names.Count == 1 ? $"Cut {names[0]}" : $"Cut {names.Count} items";
                }
                e.Handled = true;
            }
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.V && _clipboard is { } clip && !AddressBox.IsFocused && !FilterBox.IsFocused && !InlineEditBox.IsFocused)
        {
            string dstDir = _secondaryActive && _dualPaneOpen ? _secondaryTab.Path : ActiveTab.Path;
            var kind = clip.IsCut ? TransferKind.Move : TransferKind.Copy;
            _ = StartTransferAsync(kind, clip.Paths, dstDir);
            if (clip.IsCut) { _clipboard = null; SyncClipboardVisuals(); }
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Z)
        {
            PerformUndo();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Y)
        {
            PerformRedo();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.N)
        {
            var tgtCanvas = _secondaryActive && _dualPaneOpen ? SecondaryCanvas : Canvas;
            var tgtTab = _secondaryActive && _dualPaneOpen ? _secondaryTab : ActiveTab;
            _ = StartNewFolderInlineAsync(tgtTab, _secondaryActive && _dualPaneOpen, tgtCanvas);
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.G)
        {
            var tgtCanvas = _secondaryActive && _dualPaneOpen ? SecondaryCanvas : Canvas;
            tgtCanvas.ToggleAllGroupsCollapsed();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.R)
        {
            _ = OpenBulkRenameAsync();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.H)
        {
            bool useSec = _secondaryActive && _dualPaneOpen;
            var hCanvas = useSec ? SecondaryCanvas : Canvas;
            var hTab = useSec ? _secondaryTab : ActiveTab;
            if (hCanvas.TryGetSelectedEntry(out var hEntry, out var hName) && !hEntry.IsDirectory)
            {
                _ = AppDialogs.ShowChecksumsDialogAsync(this, Path.Combine(hTab.Path, hName));
                e.Handled = true;
            }
        }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.H && !AddressBox.IsFocused && !FilterBox.IsFocused && !InlineEditBox.IsFocused)
        {
            ToggleShowHiddenFiles();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.D)
        {
            ToggleDualCompare();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && !AddressBox.IsFocused && !FilterBox.IsFocused && !InlineEditBox.IsFocused)
        {
            bool useSec = _secondaryActive && _dualPaneOpen;
            var delCanvas = useSec ? SecondaryCanvas : Canvas;
            var delTab = useSec ? _secondaryTab : ActiveTab;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                _ = ConfirmAndDeletePermanentlyAsync(delCanvas, delTab, useSec);
            else
                QueueDeleteItem(delCanvas, delTab, useSec, permanent: false);
            e.Handled = true;
        }
        else if (e.Key == Key.F2 && !AddressBox.IsFocused && !FilterBox.IsFocused && !InlineEditBox.IsFocused)
        {
            bool useSec = _secondaryActive && _dualPaneOpen;
            _ = RenameItemAsync(useSec ? SecondaryCanvas : Canvas, useSec ? _secondaryTab : ActiveTab, useSec);
            e.Handled = true;
        }
        else if (e.Key == Key.F3)
        {
            ToggleDualPane();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) && e.Key == Key.P)
        {
            TogglePreviewPane();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) && e.Key == Key.Enter && !AddressBox.IsFocused && !FilterBox.IsFocused && !InlineEditBox.IsFocused)
        {
            bool useSec = _secondaryActive && _dualPaneOpen;
            var propCanvas = useSec ? SecondaryCanvas : Canvas;
            var propTab = useSec ? _secondaryTab : ActiveTab;
            string? selName = propCanvas.GetSelectedName();
            string targetPath = !string.IsNullOrEmpty(selName) && !string.IsNullOrEmpty(propTab.Path)
                ? Path.Combine(propTab.Path, selName)
                : propTab.Path;
            if (!string.IsNullOrEmpty(targetPath))
                _ = ShowItemPropertiesAsync(targetPath);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && SuggestPanel.IsVisible)
        {
            DismissSuggestions();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && QuickPreviewPanel.IsVisible)
        {
            CloseQuickPreview();
            e.Handled = true;
        }
        else if (e.Key == Key.Space && !AddressBox.IsFocused && !FilterBox.IsFocused && !InlineEditBox.IsFocused && !_inlineEditActive && !Canvas.IsTypeAheadActive && !SecondaryCanvas.IsTypeAheadActive)
        {
            ToggleQuickPreview();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.D)
        {
            PinCurrentFolder();
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.D1)
        {
            SetViewSelection(ViewMode.Details);
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.D2)
        {
            SetViewSelection(ViewMode.GridList);
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.D3)
        {
            SetViewSelection(ViewMode.GridTiles, ThumbnailSize.Small);
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.D4)
        {
            SetViewSelection(ViewMode.GridTiles, ThumbnailSize.Medium);
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.D5)
        {
            SetViewSelection(ViewMode.GridTiles, ThumbnailSize.Large);
            e.Handled = true;
        }
        else if (e.Key == Key.F5 && e.KeyModifiers == KeyModifiers.None && _dualPaneOpen && _settings.TcKeys)
        {
            _ = RunTcDualPaneTransferAsync(TransferKind.Copy);
            e.Handled = true;
        }
        else if (e.Key == Key.F6 && e.KeyModifiers == KeyModifiers.None && _dualPaneOpen && _settings.TcKeys)
        {
            _ = RunTcDualPaneTransferAsync(TransferKind.Move);
            e.Handled = true;
        }
        else if (e.Key == Key.F5)
        {
            if (_dualPaneOpen && _secondaryActive)
            {
                InvalidateSizeCacheForPath(_secondaryTab.Path);
                _ = LoadSecondaryAsync(_secondaryTab.Path);
            }
            else
            {
                InvalidateSizeCacheForPath(ActiveTab.Path);
                _ = NavigateToAsync(ActiveTab.Path, pushHistory: false);
            }
            e.Handled = true;
        }
    }

    private async Task RunTcDualPaneTransferAsync(TransferKind kind)
    {
        var srcCanvas = _secondaryActive ? SecondaryCanvas : Canvas;
        string srcDir = _secondaryActive ? _secondaryTab.Path : ActiveTab.Path;
        string dstDir = _secondaryActive ? ActiveTab.Path : _secondaryTab.Path;
        var names = srcCanvas.GetSelectedNames();
        if (names.Count == 0 || string.IsNullOrWhiteSpace(dstDir))
        {
            StatusMessage.Text = names.Count == 0 ? "Select one or more items first." : "Opposite pane has no destination folder.";
            return;
        }

        if (_settings.TcConfirmOps)
        {
            string? confirmed = await AppDialogs.ConfirmTcTransferAsync(this, kind == TransferKind.Move, names, dstDir);
            if (string.IsNullOrWhiteSpace(confirmed))
                return;

            dstDir = AddressBarEngine.NormalizePath(confirmed);
            if (!Directory.Exists(dstDir))
            {
                StatusMessage.Text = $"Destination folder does not exist: {dstDir}";
                return;
            }
        }

        await StartTransferAsync(kind, names.Select(n => Path.Combine(srcDir, n)).ToList(), dstDir);
    }

    private void CancelQuickPreviewLoad()
    {
        if (_quickPreviewCts is not null)
        {
            _quickPreviewCts.Cancel();
            _quickPreviewCts.Dispose();
            _quickPreviewCts = null;
        }
    }

    private void DisposeQuickPreviewBitmap()
    {
        QuickPreviewImage.Source = null;
        _quickPreviewBitmap?.Dispose();
        _quickPreviewBitmap = null;
    }

    private void CloseQuickPreview()
    {
        CancelQuickPreviewLoad();
        DisposeQuickPreviewBitmap();
        QuickPreviewImage.IsVisible = false;
        QuickPreviewTextScroll.IsVisible = true;
        QuickPreviewPanel.IsVisible = false;
    }

    private void ToggleQuickPreview()
    {
        if (QuickPreviewPanel.IsVisible)
        {
            CloseQuickPreview();
            return;
        }
        bool useSec = _secondaryActive && _dualPaneOpen;
        ShowQuickPreviewForCanvas(useSec ? SecondaryCanvas : Canvas, useSec ? _secondaryTab : ActiveTab);
    }

    private void ShowQuickPreviewForCanvas(FileCanvas targetCanvas, TabState tab)
    {
        CancelQuickPreviewLoad();
        DisposeQuickPreviewBitmap();

        if (!targetCanvas.TryGetSelectedEntry(out var entry, out string name))
        {
            if (QuickPreviewPanel.IsVisible) CloseQuickPreview();
            return;
        }

        string full = Path.Combine(tab.Path, name);
        string ext = entry.ExtensionId == 0 ? "" : tab.Catalog.Extensions.GetExtension(entry.ExtensionId);
        bool isDir = entry.IsDirectory;
        long modTicks = entry.ModifiedUtcTicks;
        string baseMeta = isDir
            ? $"Folder  ·  {full}"
            : $"{DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, entry.Size))}  ·  {full}";

        QuickPreviewTitle.Text = name;
        QuickPreviewMeta.Text = baseMeta;
        QuickPreviewImage.IsVisible = false;
        QuickPreviewTextScroll.IsVisible = true;
        ApplyPreviewTextFormatting(QuickPreviewBody, QuickPreviewTextScroll, preserveFormatting: false, defaultFontSize: 12.0);
        QuickPreviewBody.Text = "Loading preview…";
        QuickPreviewPanel.IsVisible = true;

        _quickPreviewCts = new CancellationTokenSource();
        var ct = _quickPreviewCts.Token;

        if (isDir)
        {
            _ = Task.Run(() =>
            {
                string body;
                string meta = baseMeta;
                try
                {
                    if (!Directory.Exists(full))
                    {
                        body = "[Folder not available on disk]";
                    }
                    else
                    {
                        int count = 0;
                        bool capped = false;
                        var previewLines = new List<string>(26);
                        foreach (string item in Directory.EnumerateFileSystemEntries(full))
                        {
                            if (ct.IsCancellationRequested) return;
                            count++;
                            if (previewLines.Count < 25)
                                previewLines.Add(Path.GetFileName(item));
                            if (count >= 200)
                            {
                                capped = true;
                                break;
                            }
                        }
                        meta = $"{(capped ? "200+" : count.ToString("N0"))} items  ·  Folder  ·  {full}";
                        body = previewLines.Count == 0
                            ? "[Empty folder]"
                            : string.Join(Environment.NewLine, previewLines) + (count > 25 ? $"{Environment.NewLine}… (open folder with Enter)" : "");
                    }
                }
                catch (Exception ex)
                {
                    body = $"[Folder preview unavailable: {ex.Message}]";
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (ct.IsCancellationRequested || !QuickPreviewPanel.IsVisible) return;
                    QuickPreviewMeta.Text = meta;
                    QuickPreviewImage.IsVisible = false;
                    QuickPreviewTextScroll.IsVisible = true;
                    QuickPreviewBody.Text = body;
                });
            }, ct);
            return;
        }

        if (SharpExplorer.Core.Cache.ThumbnailCache.IsSvgExtension(ext))
        {
            Color currentColor = Color.Parse(_isDark ? "#E6EDF3" : "#18202B");
            _ = Task.Run(async () =>
            {
                Bitmap? bmp = null;
                string? err = null;
                try
                {
                    if (!File.Exists(full))
                        err = "[File not available on disk]";
                    else
                        bmp = await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            var b = SvgRasterizer.RenderFileToBitmap(full, 960, currentColor, out string? parseErr);
                            if (b is null && !string.IsNullOrWhiteSpace(parseErr))
                                err = $"[SVG preview unavailable: {parseErr}]";
                            return b;
                        });
                }
                catch (Exception ex)
                {
                    err = $"[SVG preview unavailable: {ex.Message}]";
                }

                if (ct.IsCancellationRequested)
                {
                    bmp?.Dispose();
                    return;
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (ct.IsCancellationRequested || !QuickPreviewPanel.IsVisible)
                    {
                        bmp?.Dispose();
                        return;
                    }
                    if (bmp is not null)
                    {
                        DisposeQuickPreviewBitmap();
                        _quickPreviewBitmap = bmp;
                        QuickPreviewImage.Source = bmp;
                        QuickPreviewTextScroll.IsVisible = false;
                        QuickPreviewImage.IsVisible = true;
                        QuickPreviewMeta.Text = $"SVG  ·  {baseMeta}";
                    }
                    else
                    {
                        QuickPreviewImage.IsVisible = false;
                        QuickPreviewTextScroll.IsVisible = true;
                        QuickPreviewBody.Text = err ?? "[SVG preview unavailable]";
                    }
                });
            }, ct);
            return;
        }

        if (SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension(ext))
        {
            _ = Task.Run(() =>
            {
                Bitmap? bmp = null;
                string? err = null;
                try
                {
                    var fi = new FileInfo(full);
                    if (!fi.Exists)
                        err = "[File not available on disk]";
                    else if (fi.Length > 64L * 1024 * 1024)
                        err = "[Image is too large for inline preview (> 64 MB)]";
                    else
                    {
                        using var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        bmp = ImageDecodeHelper.DecodeOrientedToWidth(fs, 960, BitmapInterpolationMode.HighQuality);
                    }
                }
                catch (Exception ex)
                {
                    err = $"[Image preview unavailable: {ex.Message}]";
                }

                if (ct.IsCancellationRequested)
                {
                    bmp?.Dispose();
                    return;
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (ct.IsCancellationRequested || !QuickPreviewPanel.IsVisible)
                    {
                        bmp?.Dispose();
                        return;
                    }
                    if (bmp is not null)
                    {
                        DisposeQuickPreviewBitmap();
                        _quickPreviewBitmap = bmp;
                        QuickPreviewImage.Source = bmp;
                        QuickPreviewTextScroll.IsVisible = false;
                        QuickPreviewImage.IsVisible = true;
                        QuickPreviewMeta.Text = $"{bmp.PixelSize.Width}×{bmp.PixelSize.Height}  ·  {baseMeta}";
                    }
                    else
                    {
                        QuickPreviewImage.IsVisible = false;
                        QuickPreviewTextScroll.IsVisible = true;
                        QuickPreviewBody.Text = err ?? "[Image preview unavailable]";
                    }
                });
            }, ct);
            return;
        }

        _previewPlugins ??= new PreviewPluginHost(_videoPreview);
        if (_previewPlugins.FindPlugin(ext, _settings.DisabledPreviewPlugins) is { } plugin)
        {
            _ = Task.Run(async () =>
            {
                PreviewResult? pRes = null;
                string? err = null;
                try
                {
                    pRes = await plugin.LoadAsync(full, ext, modTicks, ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    err = $"[Preview unavailable: {ex.Message}]";
                }
                if (ct.IsCancellationRequested) return;

                Bitmap? pBmp = null;
                if (pRes?.ImageBytes is { Length: > 0 })
                {
                    try
                    {
                        using var ms = new MemoryStream(pRes.ImageBytes, writable: false);
                        pBmp = new Bitmap(ms);
                    }
                    catch
                    {
                        pBmp = null;
                    }
                }

                if (ct.IsCancellationRequested)
                {
                    pBmp?.Dispose();
                    return;
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (ct.IsCancellationRequested || !QuickPreviewPanel.IsVisible)
                    {
                        pBmp?.Dispose();
                        return;
                    }

                    if (pRes is not null && pRes.ExtraMeta.Count > 0)
                    {
                        string extra = string.Join("  ·  ", pRes.ExtraMeta.Select(m => $"{m.Label}: {m.Value}"));
                        QuickPreviewMeta.Text = $"{extra}  ·  {baseMeta}";
                    }

                    if (pBmp is not null)
                    {
                        DisposeQuickPreviewBitmap();
                        _quickPreviewBitmap = pBmp;
                        QuickPreviewImage.Source = pBmp;
                        QuickPreviewTextScroll.IsVisible = false;
                        QuickPreviewImage.IsVisible = true;
                    }
                    else
                    {
                        QuickPreviewImage.IsVisible = false;
                        QuickPreviewTextScroll.IsVisible = true;
                        ApplyPreviewTextFormatting(QuickPreviewBody, QuickPreviewTextScroll, pRes?.PreserveFormatting == true, defaultFontSize: 12.0);
                        QuickPreviewBody.Text = err ?? pRes?.Text ?? pRes?.FallbackMessage ?? "[No preview available]";
                    }
                });
            }, ct);
            return;
        }

        // Generic non-blocking text / binary Hex fallback
        _ = Task.Run(() =>
        {
            string body;
            string meta = baseMeta;
            bool preserveFmt = false;
            try
            {
                if (!File.Exists(full))
                {
                    body = "[File not yet on disk]";
                }
                else
                {
                    byte[] buffer = new byte[64 * 1024];
                    int read;
                    using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        read = fs.Read(buffer, 0, buffer.Length);
                    }
                    if (ct.IsCancellationRequested) return;

                    int probeLen = Math.Min(read, 4096);
                    bool isBinary = false;
                    for (int i = 0; i < probeLen; i++)
                    {
                        if (buffer[i] == 0) { isBinary = true; break; }
                    }

                    if (isBinary)
                    {
                        preserveFmt = true;
                        meta = $"Binary (Hex preview)  ·  {baseMeta}";
                        body = FormatQuickHexDump(buffer.AsSpan(0, Math.Min(read, 512)));
                    }
                    else
                    {
                        string text = System.Text.Encoding.UTF8.GetString(buffer, 0, read);
                        string[] lines = text.Split('\n');
                        if (lines.Length > 300)
                        {
                            body = string.Join('\n', lines.Take(300)) + "\n… (truncated)";
                        }
                        else
                        {
                            body = text;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                body = $"[Preview unavailable: {ex.Message}]";
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (ct.IsCancellationRequested || !QuickPreviewPanel.IsVisible) return;
                QuickPreviewMeta.Text = meta;
                QuickPreviewImage.IsVisible = false;
                QuickPreviewTextScroll.IsVisible = true;
                ApplyPreviewTextFormatting(QuickPreviewBody, QuickPreviewTextScroll, preserveFmt, defaultFontSize: 12.0);
                QuickPreviewBody.Text = body;
            });
        }, ct);
    }

    private static void ApplyPreviewTextFormatting(TextBlock textBlock, ScrollViewer scrollViewer, bool preserveFormatting, double defaultFontSize)
    {
        if (preserveFormatting)
        {
            textBlock.TextWrapping = TextWrapping.NoWrap;
            textBlock.FontFamily = new FontFamily("Consolas, Lucida Console, Courier New");
            textBlock.FontSize = 10.5;
            textBlock.LineHeight = 12.0;
            scrollViewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        else
        {
            textBlock.TextWrapping = TextWrapping.Wrap;
            textBlock.FontFamily = new FontFamily("Consolas");
            textBlock.FontSize = defaultFontSize;
            textBlock.LineHeight = double.NaN;
            scrollViewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        }
    }

    private static string FormatQuickHexDump(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return "[Empty binary file]";
        var sb = new System.Text.StringBuilder(data.Length * 5);
        for (int offset = 0; offset < data.Length; offset += 16)
        {
            sb.Append($"{offset:X4}  ");
            int lineLen = Math.Min(16, data.Length - offset);
            for (int i = 0; i < 16; i++)
            {
                if (i < lineLen) sb.Append($"{data[offset + i]:X2} ");
                else sb.Append("   ");
                if (i == 7) sb.Append(' ');
            }
            sb.Append(" |");
            for (int i = 0; i < lineLen; i++)
            {
                byte b = data[offset + i];
                sb.Append(b is >= 32 and <= 126 ? (char)b : '.');
            }
            sb.AppendLine("|");
        }
        return sb.ToString().TrimEnd();
    }

    private void TogglePinPath(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return;
        if (_pins.IsPinned(folderPath))
        {
            _pins.RemovePin(folderPath);
            StatusMessage.Text = $"Unpinned: {GetTabTitle(folderPath)}";
        }
        else
        {
            _pins.AddPin(folderPath);
            StatusMessage.Text = $"Pinned: {GetTabTitle(folderPath)}";
        }
        _settings.PinnedFolders = _pins.Pins.Select(p => p.Path).ToList();
        if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
        RenderPins();
    }

    private void OpenInOtherPane(string folderPath, bool fromSecondary)
    {
        if (!_dualPaneOpen)
            ToggleDualPane();
        _ = fromSecondary ? NavigateToAsync(folderPath, pushHistory: true) : LoadSecondaryAsync(folderPath);
    }

    private async Task CopyPathToClipboardAsync(string path)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is not null)
                await clipboard.SetTextAsync(path);
            StatusMessage.Text = $"Copied path: {path}";
        }
        catch (Exception ex)
        {
            StatusMessage.Text = $"Could not copy path: {ex.Message}";
        }
    }

    private async Task ShowItemPropertiesAsync(string path)
    {
        nint hwnd = TryGetPlatformHandle()?.Handle ?? nint.Zero;
        if (_platform.Launcher.ShowProperties(path, hwnd, out _))
            return;
        await AppDialogs.ShowPropertiesDialogAsync(this, path);
    }

    private void OnInlineEditKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _ = CommitInlineEditAsync();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelInlineEdit();
            e.Handled = true;
        }
    }

    private void CancelInlineEdit()
    {
        if (!_inlineEditActive) return;
        _inlineEditActive = false;
        InlineEditBox.IsVisible = false;
        var focusCanvas = _inlineEditCanvas;
        _inlineEditCanvas = null;
        _inlineEditTab = null;
        _inlineEditOldName = null;
        focusCanvas?.Focus();
    }

    private List<PendingListItem> GetPendingMarkersWithRenames(string folderPath)
    {
        var markers = _queue.GetPendingMarkersForFolder(folderPath);
        if (_pendingRenamePaths.Count == 0 || string.IsNullOrWhiteSpace(folderPath))
            return markers;

        string normFolder = folderPath.Replace('/', '\\').TrimEnd('\\');
        foreach (var rp in _pendingRenamePaths)
        {
            string? parent = Path.GetDirectoryName(rp)?.Replace('/', '\\').TrimEnd('\\');
            if (!string.IsNullOrEmpty(parent) && string.Equals(parent, normFolder, StringComparison.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(rp);
                if (!string.IsNullOrEmpty(name))
                    markers.Add(new PendingListItem(name, rp, PendingItemMarker.Renaming, 0));
            }
        }
        return markers;
    }

    private async Task CommitInlineEditAsync()
    {
        if (!_inlineEditActive) return;
        _inlineEditActive = false;

        var targetCanvas = _inlineEditCanvas;
        var tab = _inlineEditTab;
        bool isSecondary = _inlineEditIsSecondary;
        bool isNewItem = _inlineEditIsNewItem;
        string? oldName = _inlineEditOldName;
        string newName = (InlineEditBox.Text ?? "").Trim();

        InlineEditBox.IsVisible = false;
        _inlineEditCanvas = null;
        _inlineEditTab = null;
        _inlineEditOldName = null;
        _inlineEditIsNewItem = false;

        if (tab is null || targetCanvas is null || string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName)
            || string.Equals(oldName, newName, StringComparison.Ordinal))
        {
            targetCanvas?.Focus();
            return;
        }

        string? validation = BulkRenamePlanner.ValidateFileName(newName);
        if (validation is not null)
        {
            StatusMessage.Text = validation;
            targetCanvas.Focus();
            return;
        }

        string src = Path.Combine(tab.Path, oldName);
        string dst = Path.Combine(tab.Path, newName);
        bool isCaseOnly = string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase);

        if (!isCaseOnly)
        {
            var clash = await EnqueueAtomicRenameAsync(() => RenameMergeClassifier.Classify(src, dst, isRemote: false));
            if (clash == RenameClash.Blocked)
            {
                StatusMessage.Text = $"An item named '{newName}' already exists.";
                targetCanvas.Focus();
                return;
            }
            if (clash == RenameClash.MergeFolders)
            {
                if (!_settings.AlwaysMergeRenamedFolders)
                {
                    var (merge, alwaysMerge) = await AppDialogs.ConfirmRenameMergeAsync(this, oldName, newName);
                    if (!merge)
                    {
                        targetCanvas.Focus();
                        return;
                    }
                    if (alwaysMerge)
                    {
                        _settings.AlwaysMergeRenamedFolders = true;
                        if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
                    }
                }
                string[] children;
                try
                {
                    children = await EnqueueAtomicRenameAsync(() => Directory.GetFileSystemEntries(src));
                    if (children.Length == 0)
                    {
                        await EnqueueAtomicRenameAsync(() => Directory.Delete(src));
                        _pins.FollowMoveOrRename(src, dst);
                        SyncPinsToSettings();
                        StatusMessage.Text = $"Merged empty folder '{oldName}' into '{newName}'.";
                        _ = RefreshPaneAsync(tab, isSecondary);
                        targetCanvas.Focus();
                        return;
                    }
                }
                catch (Exception ex)
                {
                    StatusMessage.Text = $"Merge failed: {ex.Message}";
                    targetCanvas.Focus();
                    return;
                }
                _pins.FollowMoveOrRename(src, dst);
                SyncPinsToSettings();
                await StartTransferAsync(TransferKind.Move, children, dst, removeEmptySourceAfter: src);
                targetCanvas.Focus();
                return;
            }
        }

        // Look up entry metadata from the in-memory catalog (zero disk I/O)
        bool isDir = false;
        EntryFlags entryFlags = EntryFlags.None;
        long entrySize = 0;
        long entryModTicks = 0;
        long entryCreatedTicks = 0;
        SyncState entrySync = SyncState.None;
        bool foundInCatalog = false;
        for (int i = 0; i < tab.Catalog.VisibleCount; i++)
        {
            ref readonly var ce = ref tab.Catalog.GetVisibleEntry(i);
            if (tab.Catalog.GetNameSpan(in ce).Equals(oldName.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                isDir = ce.IsDirectory;
                entryFlags = ce.Flags;
                entrySize = ce.Size;
                entryModTicks = ce.ModifiedUtcTicks;
                entryCreatedTicks = ce.CreatedUtcTicks;
                entrySync = ce.Sync;
                foundInCatalog = true;
                break;
            }
        }

        // Optimistically update the catalog immediately and show an hourglass until disk rename finishes
        if (foundInCatalog)
        {
            tab.Catalog.RemoveEntry(oldName);
            tab.Catalog.Add(newName, entryFlags, entrySize, entryModTicks, entryCreatedTicks, entrySync);
            tab.Catalog.Sort(tab.SortSpec);
            tab.Catalog.ApplyFilter(tab.Filter, recompile: false);
            _pendingRenamePaths.Add(dst);
            targetCanvas.Bind(tab.Catalog, tab.SortSpec, GetPendingMarkersWithRenames(tab.Path));
            for (int i = 0; i < tab.Catalog.VisibleCount; i++)
            {
                ref readonly var ve = ref tab.Catalog.GetVisibleEntry(i);
                if (tab.Catalog.GetNameSpan(in ve).Equals(newName.AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    targetCanvas.SelectIndex(i, ensureVisible: false);
                    break;
                }
            }
        }
        StatusMessage.Text = $"Renaming '{oldName}' to '{newName}'…";

        try
        {
            await EnqueueAtomicRenameAsync(() =>
            {
                if (!foundInCatalog)
                    isDir = Directory.Exists(src);
                if (isCaseOnly)
                {
                    string tmp = Path.Combine(tab.Path, $"{oldName}.se-case-{Guid.NewGuid():N}");
                    if (isDir)
                    {
                        Directory.Move(src, tmp);
                        Directory.Move(tmp, dst);
                    }
                    else if (File.Exists(src))
                    {
                        File.Move(src, tmp);
                        File.Move(tmp, dst);
                    }
                }
                else
                {
                    if (isDir) Directory.Move(src, dst);
                    else if (File.Exists(src)) File.Move(src, dst);
                }
            });
            _pendingRenamePaths.Remove(dst);
            _pins.FollowMoveOrRename(src, dst);
            SyncPinsToSettings();
            if (!isNewItem)
                _undo.Push(new UndoRecord(0, UndoActionKind.Renamed, $"Rename {oldName} -> {newName}", [(src, dst)], []));

            StatusMessage.Text = isNewItem
                ? (isDir ? $"Created folder '{newName}'." : $"Created file '{newName}'.")
                : $"Renamed '{oldName}' to '{newName}'.";
            targetCanvas.Bind(tab.Catalog, tab.SortSpec, GetPendingMarkersWithRenames(tab.Path));
        }
        catch (Exception ex)
        {
            _pendingRenamePaths.Remove(dst);
            if (foundInCatalog)
            {
                tab.Catalog.RemoveEntry(newName);
                tab.Catalog.Add(oldName, entryFlags, entrySize, entryModTicks, entryCreatedTicks, entrySync);
                tab.Catalog.Sort(tab.SortSpec);
                tab.Catalog.ApplyFilter(tab.Filter, recompile: false);
                targetCanvas.Bind(tab.Catalog, tab.SortSpec, GetPendingMarkersWithRenames(tab.Path));
            }
            StatusMessage.Text = $"Rename failed: {ex.Message}";
            targetCanvas.Focus();
            return;
        }

        if (!foundInCatalog)
        {
            if (isSecondary)
                await LoadSecondaryAsync(tab.Path);
            else
                await NavigateToAsync(tab.Path, pushHistory: false, selectFileName: newName);
        }
        targetCanvas.Focus();
    }

    private void BeginSlowRename(FileCanvas targetCanvas, TabState tab, bool isSecondary, int visibleIndex)
    {
        if (_inlineEditActive || !string.IsNullOrEmpty(tab.ArchivePath) || string.IsNullOrWhiteSpace(tab.Path))
            return;
        if (visibleIndex < 0 || visibleIndex >= tab.Catalog.VisibleCount)
            return;
        ref readonly var entry = ref tab.Catalog.GetVisibleEntry(visibleIndex);
        string itemName = tab.Catalog.GetNameSpan(in entry).ToString();
        if (string.IsNullOrEmpty(itemName))
            return;
        BeginInlineEdit(targetCanvas, tab, isSecondary, itemName, isNewItem: false);
    }

    private void BeginInlineEdit(FileCanvas targetCanvas, TabState tab, bool isSecondary, string itemName, bool isNewItem = true)
    {
        int foundIdx = -1;
        for (int i = 0; i < tab.Catalog.VisibleCount; i++)
        {
            ref readonly var ve = ref tab.Catalog.GetVisibleEntry(i);
            if (tab.Catalog.GetNameSpan(in ve).Equals(itemName.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                foundIdx = i;
                break;
            }
        }
        if (foundIdx < 0) return;

        targetCanvas.SelectIndex(foundIdx, ensureVisible: true);
        var localRect = targetCanvas.GetItemNameRect(foundIdx);
        if (localRect is not { } r) return;

        var topLeft = targetCanvas.TranslatePoint(new Point(r.X, r.Y), WorkspaceGrid) ?? new Point(280, 60);
        InlineEditBox.Margin = new Thickness(Math.Max(4, topLeft.X), Math.Max(4, topLeft.Y), 0, 0);
        InlineEditBox.Width = Math.Max(140, r.Width);
        InlineEditBox.Height = Math.Max(22, r.Height);

        _inlineEditCanvas = targetCanvas;
        _inlineEditTab = tab;
        _inlineEditIsSecondary = isSecondary;
        _inlineEditOldName = itemName;
        _inlineEditIsNewItem = isNewItem;
        _inlineEditActive = true;

        InlineEditBox.Text = itemName;
        InlineEditBox.IsVisible = true;
        InlineEditBox.Focus();
        bool isDir = tab.Catalog.GetVisibleEntry(foundIdx).IsDirectory;
        Dispatcher.UIThread.Post(() =>
        {
            if (!_inlineEditActive || !InlineEditBox.IsFocused) return;
            if (!isDir)
            {
                int dot = itemName.LastIndexOf('.');
                if (dot > 0)
                {
                    InlineEditBox.SelectionStart = 0;
                    InlineEditBox.SelectionEnd = dot;
                    return;
                }
            }
            InlineEditBox.SelectAll();
        });
    }

    private async Task StartNewFolderInlineAsync(TabState tab, bool isSecondary, FileCanvas targetCanvas)
    {
        if (string.IsNullOrWhiteSpace(tab.Path) || !Directory.Exists(tab.Path)) return;

        string baseName = "New Folder";
        string folderName = baseName;
        int n = 2;
        while (Directory.Exists(Path.Combine(tab.Path, folderName)) || File.Exists(Path.Combine(tab.Path, folderName)))
        {
            folderName = $"{baseName} ({n})";
            n++;
        }

        string fullPath = Path.Combine(tab.Path, folderName);
        try
        {
            await Task.Run(() => Directory.CreateDirectory(fullPath));
        }
        catch (Exception ex)
        {
            StatusMessage.Text = $"Could not create folder: {ex.Message}";
            return;
        }

        if (isSecondary)
            await LoadSecondaryAsync(tab.Path);
        else
            await NavigateToAsync(tab.Path, pushHistory: false, selectFileName: folderName);

        Dispatcher.UIThread.Post(() =>
        {
            BeginInlineEdit(targetCanvas, tab, isSecondary, folderName);
        }, DispatcherPriority.Loaded);
    }

    private async Task StartNewTextFileInlineAsync(TabState tab, bool isSecondary, FileCanvas targetCanvas)
    {
        if (string.IsNullOrWhiteSpace(tab.Path) || !Directory.Exists(tab.Path)) return;

        const string baseName = "New Text Document";
        const string ext = ".txt";
        string fileName = baseName + ext;
        int n = 2;
        while (Directory.Exists(Path.Combine(tab.Path, fileName)) || File.Exists(Path.Combine(tab.Path, fileName)))
        {
            fileName = $"{baseName} ({n}){ext}";
            n++;
        }

        string fullPath = Path.Combine(tab.Path, fileName);
        try
        {
            await Task.Run(() => File.WriteAllText(fullPath, ""));
        }
        catch (Exception ex)
        {
            StatusMessage.Text = $"Could not create file: {ex.Message}";
            return;
        }

        if (isSecondary)
            await LoadSecondaryAsync(tab.Path);
        else
            await NavigateToAsync(tab.Path, pushHistory: false, selectFileName: fileName);

        Dispatcher.UIThread.Post(() =>
        {
            BeginInlineEdit(targetCanvas, tab, isSecondary, fileName);
        }, DispatcherPriority.Loaded);
    }

    private async Task CreateNewItemAsync(TabState tab, bool isSecondary, bool isDirectory)
    {
        if (string.IsNullOrWhiteSpace(tab.Path)) return;
        string title = isDirectory ? "New Folder" : "New Text File";
        string prompt = isDirectory ? "Enter a name for the new folder:" : "Enter a name for the new file:";
        string defaultName = isDirectory ? "New Folder" : "New Text Document.txt";
        string okText = isDirectory ? "Create Folder" : "Create File";

        string? name = await AppDialogs.PromptNameAsync(this, title, prompt, defaultName, okText);
        if (string.IsNullOrWhiteSpace(name)) return;

        string? validation = BulkRenamePlanner.ValidateFileName(name);
        if (validation is not null)
        {
            await AppDialogs.ShowNoticeAsync(this, "Invalid Name", validation);
            return;
        }

        string dst = Path.Combine(tab.Path, name);
        if (File.Exists(dst) || Directory.Exists(dst))
        {
            await AppDialogs.ShowNoticeAsync(this, title, $"An item named '{name}' already exists.");
            return;
        }

        try
        {
            await Task.Run(() =>
            {
                if (isDirectory) Directory.CreateDirectory(dst);
                else File.WriteAllText(dst, "");
            });
            StatusMessage.Text = $"Created {(isDirectory ? "folder" : "file")} '{name}'.";
            _ = RefreshPaneAsync(tab, isSecondary);
        }
        catch (Exception ex)
        {
            await AppDialogs.ShowNoticeAsync(this, $"{title} Failed", ex.Message);
        }
    }

    private MenuItem BuildMenuItem(string header, Action onClick, string? iconPath = null, KeyGesture? gesture = null, bool isDefault = false, bool isDanger = false, bool isEnabled = true)
    {
        var iconFg = isDanger
            ? new SolidColorBrush(Color.Parse(_isDark ? "#F87171" : "#DC2626"))
            : new SolidColorBrush(Color.Parse(_isDark ? "#CBD5E1" : "#475569"));
        var textFg = isDanger
            ? new SolidColorBrush(Color.Parse(_isDark ? "#F87171" : "#DC2626"))
            : new SolidColorBrush(Color.Parse(_isDark ? "#E6EDF3" : "#18202B"));

        var item = new MenuItem
        {
            Header = header,
            FontWeight = isDefault ? FontWeight.SemiBold : FontWeight.Normal,
            Foreground = textFg,
            InputGesture = gesture,
            IsEnabled = isEnabled,
        };
        if (!string.IsNullOrEmpty(iconPath))
        {
            item.Icon = new PathIcon
            {
                Data = Geometry.Parse(iconPath),
                Width = 14,
                Height = 14,
                Foreground = iconFg,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        item.Click += (_, _) => onClick();
        return item;
    }

    private void HandleFileDropRequest(Control anchor, TabState targetTab, bool isSecondary, FileDropRequest req)
    {
        if (string.IsNullOrWhiteSpace(targetTab.Path) || req.SourcePaths.Count == 0)
            return;

        string destDir = req.SubfolderName is not null
            ? Path.Combine(targetTab.Path, req.SubfolderName)
            : targetTab.Path;

        if (!Directory.Exists(destDir))
            return;

        if (req.IsRightDrag)
        {
            if (DragDropPolicy.IsInvalidDrop(req.SourcePaths, destDir, DragDropAllowedEffects.Copy))
            {
                StatusMessage.Text = "Cannot drop a folder into itself or a subfolder.";
                return;
            }

            _suppressRightClickUntilMs = Environment.TickCount64 + 350;
            var sourcesCopy = req.SourcePaths.ToList();
            var dropPt = req.DropPoint;
            _rightDropMenuTimer?.Stop();
            _rightDropMenuTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            _rightDropMenuTimer.Tick += (_, _) =>
            {
                _rightDropMenuTimer?.Stop();
                ShowRightDragDropMenu(anchor, targetTab, isSecondary, sourcesCopy, destDir, req.AllowedEffects, req.IsCopyOnly, dropPt);
            };
            _rightDropMenuTimer.Start();
            return;
        }

        ExecuteDropAction(targetTab, isSecondary, req.SourcePaths, destDir, req.ResolvedAction);
    }

    private void ShowRightDragDropMenu(
        Control anchor,
        TabState targetTab,
        bool isSecondary,
        IReadOnlyList<string> sources,
        string destDir,
        DragDropAllowedEffects allowed,
        bool copyOnly,
        Point dropPoint)
    {
        _activeContextMenu?.Close();
        Activate();
        bool sameVol = sources.Count > 0 && DragDropPolicy.AreSameVolume(sources[0], destDir);
        bool isRemote = DragDropPolicy.IsRemotePath(destDir);
        bool allSameParent = DragDropPolicy.AreAllInSameParent(sources, destDir);
        var options = DragDropPolicy.BuildRightDragMenu(sameVol, isRemote, copyOnly, allowed, _settings.PlainDrag, allSameParent);

        var menu = new ContextMenu
        {
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = PopupAnchor.TopLeft,
            PlacementGravity = PopupGravity.BottomRight,
            PlacementRect = new Rect(dropPoint, new Size(1, 1)),
        };
        foreach (var opt in options)
        {
            if (opt.Effect == DragDropAllowedEffects.None)
                menu.Items.Add(new Separator());

            string iconPath = opt.Effect switch
            {
                DragDropAllowedEffects.Copy => "M16 1H4c-1.1 0-2 .9-2 2v14h2V3h12V1zm3 4H8c-1.1 0-2 .9-2 2v14c0 1.1.9 2 2 2h11c1.1 0 2-.9 2-2V7c0-1.1-.9-2-2-2zm0 16H8V7h11v14z",
                DragDropAllowedEffects.Move => "M12 4l-1.41 1.41L16.17 11H4v2h12.17l-5.58 5.59L12 20l8-8z",
                DragDropAllowedEffects.Link => "M3.9 12c0-1.71 1.39-3.1 3.1-3.1h4V7H7c-2.76 0-5 2.24-5 5s2.24 5 5 5h4v-1.9H7c-1.71 0-3.1-1.39-3.1-3.1zM8 13h8v-2H8v2zm9-6h-4v1.9h4c1.71 0 3.1 1.39 3.1 3.1s-1.39 3.1-3.1 3.1h-4V17h4c2.76 0 5-2.24 5-5s-2.24-5-5-5z",
                _ => "M19 6.41L17.59 5 12 10.59 6.41 5 5 6.41 10.59 12 5 17.59 6.41 19 12 13.41 17.59 19 19 17.59 13.41 12z",
            };

            var capturedEffect = opt.Effect;
            var menuItem = BuildMenuItem(opt.Label, () =>
            {
                if (capturedEffect != DragDropAllowedEffects.None)
                    ExecuteDropAction(targetTab, isSecondary, sources, destDir, capturedEffect);
            }, iconPath, isDefault: opt.IsDefault);

            if (opt.IsDefault)
            {
                menuItem.Background = new SolidColorBrush(_isDark ? Color.Parse("#1D3557") : Color.Parse("#DBEAFE"));
                menuItem.BorderBrush = new SolidColorBrush(_isDark ? Color.Parse("#3B82F6") : Color.Parse("#93C5FD"));
                menuItem.BorderThickness = new Thickness(1);
                menuItem.CornerRadius = new CornerRadius(5);
                menuItem.FontWeight = FontWeight.Bold;
                menuItem.Foreground = new SolidColorBrush(Color.Parse(_isDark ? "#93C5FD" : "#1D4ED8"));
                if (menuItem.Icon is PathIcon pi)
                    pi.Foreground = new SolidColorBrush(Color.Parse(_isDark ? "#60A5FA" : "#2563EB"));

                var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                headerGrid.Children.Add(new TextBlock
                {
                    Text = opt.Label,
                    FontWeight = FontWeight.Bold,
                    VerticalAlignment = VerticalAlignment.Center
                });
                var defBadge = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(6, 1),
                    Margin = new Thickness(14, 0, 0, 0),
                    Background = new SolidColorBrush(Color.Parse("#2563EB")),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = "Default",
                        FontSize = 10,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = Brushes.White
                    }
                };
                Grid.SetColumn(defBadge, 1);
                headerGrid.Children.Add(defBadge);
                menuItem.Header = headerGrid;
            }

            menu.Items.Add(menuItem);
        }

        menu.Closed += (_, _) => { if (ReferenceEquals(_activeContextMenu, menu)) _activeContextMenu = null; };
        _activeContextMenu = menu;
        menu.Open(anchor);
    }

    private void ExecuteDropAction(
        TabState targetTab,
        bool isSecondary,
        IReadOnlyList<string> sourcePaths,
        string destDir,
        DragDropAllowedEffects action)
    {
        if (action == DragDropAllowedEffects.None || sourcePaths.Count == 0 || string.IsNullOrWhiteSpace(destDir))
            return;

        var filtered = new List<string>(sourcePaths.Count);
        string normDest = destDir.Replace('/', '\\').TrimEnd('\\');
        foreach (var src in sourcePaths)
        {
            string normSrc = src.Replace('/', '\\').TrimEnd('\\');
            if (string.Equals(normSrc, normDest, StringComparison.OrdinalIgnoreCase))
                continue;
            if (normDest.StartsWith(normSrc + "\\", StringComparison.OrdinalIgnoreCase))
                continue;
            if (action == DragDropAllowedEffects.Move)
            {
                string? srcParent = Path.GetDirectoryName(normSrc)?.Replace('/', '\\').TrimEnd('\\');
                if (string.Equals(srcParent, normDest, StringComparison.OrdinalIgnoreCase))
                    continue;
            }
            filtered.Add(src);
        }

        if (filtered.Count == 0)
        {
            if (action == DragDropAllowedEffects.Move)
                StatusMessage.Text = "Items are already in this folder.";
            return;
        }

        if (action == DragDropAllowedEffects.Link)
        {
            _ = CreateShortcutsAsync(targetTab, isSecondary, filtered, destDir);
            return;
        }

        var kind = action == DragDropAllowedEffects.Copy ? TransferKind.Copy : TransferKind.Move;
        _ = StartTransferAsync(kind, filtered, destDir);
    }

    [SupportedOSPlatform("windows")]
    private static (int ok, string? err) CreateWin32ShortcutsOnSta(IReadOnlyList<string> sources, string destDir)
    {
        int ok = 0;
        string? err = null;
        foreach (var src in sources)
        {
            string lnkPath = Win32DragDropHelper.MakeUniqueShortcutPath(destDir, src);
            if (Win32DragDropHelper.CreateShortcut(src, lnkPath, out var e))
                ok++;
            else
                err = e;
        }
        return (ok, err);
    }

    private async Task CreateShortcutsAsync(TabState targetTab, bool isSecondary, IReadOnlyList<string> sources, string destDir)
    {
        int created = 0;
        string? lastError = null;

        if (OperatingSystem.IsWindows() && _staDispatcher is not null)
        {
            var result = await _staDispatcher.InvokeAsync<(int ok, string? err)>(StaLane.Shell, () =>
                OperatingSystem.IsWindows()
                    ? CreateWin32ShortcutsOnSta(sources, destDir)
                    : (0, "Windows shortcuts are not supported on this platform."));
            created = result.ok;
            lastError = result.err;
        }
        else
        {
            var result = await Task.Run(() =>
            {
                int ok = 0;
                string? err = null;
                foreach (var src in sources)
                {
                    try
                    {
                        string name = Path.GetFileName(src.TrimEnd('\\', '/'));
                        string linkPath = TransferPlanner.MakeKeepBothPath(Path.Combine(destDir, $"{name} (symlink)"), isDirectory: true);
                        if (Directory.Exists(src)) Directory.CreateSymbolicLink(linkPath, src);
                        else File.CreateSymbolicLink(linkPath, src);
                        ok++;
                    }
                    catch (Exception ex)
                    {
                        err = ex.Message;
                    }
                }
                return (ok, err);
            });
            created = result.ok;
            lastError = result.err;
        }

        StatusMessage.Text = lastError is null
            ? $"Created {created} shortcut{(created == 1 ? "" : "s")}."
            : $"Created {created}/{sources.Count} shortcut(s): {lastError}";

        _ = RefreshPaneAsync(targetTab, isSecondary);
        if (string.Equals(ActiveTab.Path, destDir, StringComparison.OrdinalIgnoreCase))
            _ = NavigateToAsync(ActiveTab.Path, pushHistory: false);
        else if (_dualPaneOpen && string.Equals(_secondaryTab.Path, destDir, StringComparison.OrdinalIgnoreCase))
            _ = LoadSecondaryAsync(_secondaryTab.Path);
    }

    private void AttachDirectoryDropTarget(
        Control control,
        Func<string> getDestPath,
        Func<TabState> getTargetTab,
        bool isSecondary,
        Action? onHoverAction = null)
    {
        static void EnableAllowDropTree(Control root)
        {
            DragDrop.SetAllowDrop(root, true);
            foreach (var v in root.GetVisualDescendants())
            {
                if (v is Interactive i)
                    DragDrop.SetAllowDrop(i, true);
            }
            foreach (var l in root.GetLogicalDescendants())
            {
                if (l is Interactive i)
                    DragDrop.SetAllowDrop(i, true);
            }
        }

        EnableAllowDropTree(control);
        control.Loaded += (_, _) => EnableAllowDropTree(control);
        if (control is TemplatedControl tc)
            tc.TemplateApplied += (_, _) => Dispatcher.UIThread.Post(() => EnableAllowDropTree(control));

        bool wasRightDrag = false;
        DispatcherTimer? hoverTimer = null;
        IBrush? originalBorder = null;
        Thickness originalThickness = default;
        bool highlighted = false;

        void ClearVisual()
        {
            hoverTimer?.Stop();
            if (highlighted && control is Border b)
            {
                b.BorderBrush = originalBorder;
                b.BorderThickness = originalThickness;
                highlighted = false;
            }
            else if (highlighted && control is Button btn)
            {
                btn.BorderBrush = originalBorder;
                btn.BorderThickness = originalThickness;
                highlighted = false;
            }
        }

        void ApplyVisual()
        {
            if (highlighted) return;
            var accent = AppDialogs.ResolveThemeBrush("SeAccent", this);
            if (control is Border b)
            {
                originalBorder = b.BorderBrush;
                originalThickness = b.BorderThickness;
                b.BorderBrush = accent;
                b.BorderThickness = new Thickness(1.5);
                highlighted = true;
            }
            else if (control is Button btn)
            {
                originalBorder = btn.BorderBrush;
                originalThickness = btn.BorderThickness;
                btn.BorderBrush = accent;
                btn.BorderThickness = new Thickness(1.5);
                highlighted = true;
            }
        }

        control.AddHandler(DragDrop.DragEnterEvent, (_, _) =>
        {
            wasRightDrag = InternalDragSession.IsRightButton
                || (OperatingSystem.IsWindows() && Win32DragDropHelper.IsLogicalRightMouseButtonDown());

            if (onHoverAction is not null)
            {
                hoverTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                hoverTimer.Tick -= OnHoverTick;
                hoverTimer.Tick += OnHoverTick;
                hoverTimer.Start();
            }

            void OnHoverTick(object? s, EventArgs a)
            {
                hoverTimer?.Stop();
                onHoverAction?.Invoke();
            }
        });

        control.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            string destDir = getDestPath();
            if (!e.Data.Contains(DataFormats.Files) || string.IsNullOrWhiteSpace(destDir) || (!IsLikelyNetworkPath(destDir) && !Directory.Exists(destDir)))
            {
                e.DragEffects = DragDropEffects.None;
                ClearVisual();
                return;
            }

            if (InternalDragSession.IsRightButton || (OperatingSystem.IsWindows() && Win32DragDropHelper.IsLogicalRightMouseButtonDown()))
                wasRightDrag = true;

            var sources = InternalDragSession.IsActive && InternalDragSession.Sources.Count > 0
                ? InternalDragSession.Sources
                : (e.Data.GetFiles()?.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToList() ?? []);

            if (sources.Count == 0)
            {
                e.DragEffects = DragDropEffects.None;
                ClearVisual();
                return;
            }

            bool copyOnly = InternalDragSession.IsActive && InternalDragSession.IsCopyOnly;
            var allowed = (InternalDragSession.IsActive && !copyOnly)
                ? (DragDropAllowedEffects.Copy | DragDropAllowedEffects.Move | DragDropAllowedEffects.Link)
                : (e.DragEffects == DragDropEffects.None
                    ? DragDropAllowedEffects.Copy | DragDropAllowedEffects.Move | DragDropAllowedEffects.Link
                    : ((e.DragEffects.HasFlag(DragDropEffects.Copy) ? DragDropAllowedEffects.Copy : 0)
                     | (e.DragEffects.HasFlag(DragDropEffects.Move) ? DragDropAllowedEffects.Move : 0)
                     | (e.DragEffects.HasFlag(DragDropEffects.Link) ? DragDropAllowedEffects.Link : 0)));
            DragDropAllowedEffects checkAction;
            if (wasRightDrag)
            {
                if (DragDropPolicy.IsInvalidDrop(sources, destDir, DragDropAllowedEffects.Copy))
                {
                    e.DragEffects = DragDropEffects.None;
                    ClearVisual();
                    return;
                }
                bool sameParent = DragDropPolicy.AreAllInSameParent(sources, destDir);
                checkAction = sameParent
                    ? DragDropAllowedEffects.Copy
                    : DragDropPolicy.ResolveLeftDragAction(sources, destDir, false, false, false, _settings.PlainDrag, copyOnly, allowed);
                if (checkAction == DragDropAllowedEffects.None && (allowed & DragDropAllowedEffects.Copy) != 0)
                    checkAction = DragDropAllowedEffects.Copy;
            }
            else
            {
                checkAction = DragDropPolicy.ResolveLeftDragAction(
                    sources, destDir,
                    e.KeyModifiers.HasFlag(KeyModifiers.Control),
                    e.KeyModifiers.HasFlag(KeyModifiers.Shift),
                    e.KeyModifiers.HasFlag(KeyModifiers.Alt),
                    _settings.PlainDrag, copyOnly, allowed);
            }

            if (checkAction == DragDropAllowedEffects.None || DragDropPolicy.IsInvalidDrop(sources, destDir, checkAction))
            {
                DragCursorOverlay.UpdateAction(DragDropAllowedEffects.None, wasRightDrag);
                e.DragEffects = DragDropEffects.None;
                ClearVisual();
                return;
            }

            ApplyVisual();
            DragCursorOverlay.UpdateAction(checkAction, wasRightDrag);
            e.DragEffects = checkAction switch
            {
                DragDropAllowedEffects.Copy => DragDropEffects.Copy,
                DragDropAllowedEffects.Move => DragDropEffects.Move,
                DragDropAllowedEffects.Link => DragDropEffects.Link,
                _ => DragDropEffects.None,
            };
            e.Handled = true;
        });

        control.AddHandler(DragDrop.DragLeaveEvent, (_, _) =>
        {
            wasRightDrag = false;
            DragCursorOverlay.UpdateAction(DragDropAllowedEffects.None, false);
            ClearVisual();
        });

        control.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            bool isRight = wasRightDrag || InternalDragSession.IsRightButton;
            bool copyOnly = InternalDragSession.IsActive && InternalDragSession.IsCopyOnly;
            wasRightDrag = false;
            ClearVisual();

            string destDir = getDestPath();
            if (!e.Data.Contains(DataFormats.Files) || string.IsNullOrWhiteSpace(destDir) || !Directory.Exists(destDir))
            {
                e.DragEffects = DragDropEffects.None;
                return;
            }

            var sources = InternalDragSession.IsActive && InternalDragSession.Sources.Count > 0
                ? InternalDragSession.Sources.ToList()
                : (e.Data.GetFiles()?.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToList() ?? []);

            if (sources.Count == 0)
            {
                e.DragEffects = DragDropEffects.None;
                return;
            }

            var allowed = (InternalDragSession.IsActive && !copyOnly)
                ? (DragDropAllowedEffects.Copy | DragDropAllowedEffects.Move | DragDropAllowedEffects.Link)
                : (e.DragEffects == DragDropEffects.None
                    ? DragDropAllowedEffects.Copy | DragDropAllowedEffects.Move | DragDropAllowedEffects.Link
                    : ((e.DragEffects.HasFlag(DragDropEffects.Copy) ? DragDropAllowedEffects.Copy : 0)
                     | (e.DragEffects.HasFlag(DragDropEffects.Move) ? DragDropAllowedEffects.Move : 0)
                     | (e.DragEffects.HasFlag(DragDropEffects.Link) ? DragDropAllowedEffects.Link : 0)));

            if (InternalDragSession.IsActive)
                InternalDragSession.MarkDroppedInternally();

            bool sameParent = DragDropPolicy.AreAllInSameParent(sources, destDir);
            var resolved = isRight
                ? (sameParent
                    ? DragDropAllowedEffects.Copy
                    : DragDropPolicy.ResolveLeftDragAction(sources, destDir, false, false, false, _settings.PlainDrag, copyOnly, allowed))
                : DragDropPolicy.ResolveLeftDragAction(
                    sources, destDir,
                    e.KeyModifiers.HasFlag(KeyModifiers.Control),
                    e.KeyModifiers.HasFlag(KeyModifiers.Shift),
                    e.KeyModifiers.HasFlag(KeyModifiers.Alt),
                    _settings.PlainDrag, copyOnly, allowed);

            if (isRight && resolved == DragDropAllowedEffects.None && (allowed & DragDropAllowedEffects.Copy) != 0)
                resolved = DragDropAllowedEffects.Copy;

            e.DragEffects = isRight
                ? DragDropEffects.None
                : (resolved == DragDropAllowedEffects.Link ? DragDropEffects.Link : DragDropEffects.Copy);

            HandleFileDropRequest(control, getTargetTab(), isSecondary,
                new FileDropRequest(sources, null, resolved, allowed, isRight, copyOnly, e.GetPosition(control)));
            e.Handled = true;
        });
    }

    private void AttachSidebarContextMenu(Control anchor, string fullPath)
    {
        AttachDirectoryDropTarget(anchor, () => fullPath, () => new TabState { Path = fullPath }, isSecondary: false);
        anchor.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Right)
            {
                if (Environment.TickCount64 < _suppressRightClickUntilMs)
                {
                    e.Handled = true;
                    return;
                }
                ShowSidebarContextMenu(anchor, fullPath);
                e.Handled = true;
            }
        };
    }

    private void ToggleFolderSizeColumns()
    {
        _settings.ShowFolderSizeColumns = !_settings.ShowFolderSizeColumns;
        Canvas.ShowFolderSizeColumns = _settings.ShowFolderSizeColumns;
        SecondaryCanvas.ShowFolderSizeColumns = _settings.ShowFolderSizeColumns;
        for (int ti = 0; ti < _tabs.Count; ti++)
        {
            _tabs[ti].SortSpec.MixFoldersWhenSortingBySize = _settings.ShowFolderSizeColumns;
            if (_tabs[ti].SecondaryTab is { } st)
                st.SortSpec.MixFoldersWhenSortingBySize = _settings.ShowFolderSizeColumns;
        }
        if (_settings.ShowFolderSizeColumns && Canvas.ViewMode != ViewMode.Details)
            SetViewSelection(ViewMode.Details);
        if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);
        UpdateToolbarIcons();
        if (ActiveTab.SortSpec.Primary.Key is SortKey.Size or SortKey.Allocated or SortKey.Percent)
        {
            ActiveTab.Catalog.Sort(ActiveTab.SortSpec);
            ActiveTab.Catalog.ApplyFilter(ActiveTab.Filter, recompile: false);
            Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
        }
        if (_settings.ShowFolderSizeColumns)
        {
            StartIntegratedSizeScan(ActiveTab.Path);
            if (_dualPaneOpen && !string.IsNullOrWhiteSpace(_secondaryTab.Path))
                StartSecondaryIntegratedSizeScan(_secondaryTab.Path);
        }
        else
        {
            StopIntegratedSizeScan();
            StopSecondaryIntegratedSizeScan();
            Canvas.SetFolderSizes(null, 0);
            SecondaryCanvas.SetFolderSizes(null, 0);
            StatusMessage.Text = "Folder size columns hidden.";
        }
    }

    private void CancelPreviewPaneLoad()
    {
        _previewPaneCts?.Cancel();
        _previewPaneCts?.Dispose();
        _previewPaneCts = null;
        if (_pdfScrollHandler is not null)
        {
            PreviewPaneFolderScroll.ScrollChanged -= _pdfScrollHandler;
            _pdfScrollHandler = null;
        }
        _pdfGotoHandler = null;
        PreviewPdfToolbar.IsVisible = false;
        PreviewPdfGotoPanel.IsVisible = false;
    }

    private void SetPreviewPaneImageSource(Bitmap bmp)
    {
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        if (scale <= 0) scale = 1.0;
        PreviewPaneImage.MaxWidth = bmp.PixelSize.Width / scale;
        PreviewPaneImage.MaxHeight = bmp.PixelSize.Height / scale;
        PreviewPaneImage.Source = bmp;
    }

    private void DisposePreviewPaneBitmap()
    {
        PreviewPaneImage.Source = null;
        _previewPaneBitmap?.Dispose();
        _previewPaneBitmap = null;

        for (int i = 0; i < _previewPdfPageBitmaps.Count; i++)
            _previewPdfPageBitmaps[i].Dispose();
        _previewPdfPageBitmaps.Clear();

        for (int i = 0; i < _previewPaneVideoImages.Count; i++)
            _previewPaneVideoImages[i].Source = null;
        _previewPaneVideoImages.Clear();
        PreviewPaneVideoHost.Children.Clear();
        for (int i = 0; i < _previewPaneVideoBitmaps.Count; i++)
            _previewPaneVideoBitmaps[i].Dispose();
        _previewPaneVideoBitmaps.Clear();

        for (int i = 0; i < _previewMarkdownBitmaps.Count; i++)
            _previewMarkdownBitmaps[i].Dispose();
        _previewMarkdownBitmaps.Clear();
    }

    private void TogglePreviewPane(bool? forceState = null)
    {
        bool next = forceState ?? !_previewPaneOpen;
        if (_previewPaneOpen == next && forceState is not null && PreviewPaneBorder.IsVisible == next)
            return;

        _previewPaneOpen = next;
        _settings.ShowPreviewPane = next;
        if (!_demoMode) SettingsStore.Save(App.SettingsPath, _settings);

        PreviewPaneSplitter.IsVisible = next;
        PreviewPaneBorder.IsVisible = next;
        var col1 = ContentAndPreviewGrid.ColumnDefinitions[1];
        var col2 = ContentAndPreviewGrid.ColumnDefinitions[2];
        if (next)
        {
            col1.Width = new GridLength(5, GridUnitType.Pixel);
            col2.MinWidth = 220;
            col2.MaxWidth = double.PositiveInfinity;
            col2.Width = new GridLength(340, GridUnitType.Pixel);
            UpdatePreviewPane();
        }
        else
        {
            CancelPreviewPaneLoad();
            DisposePreviewPaneBitmap();
            col1.Width = new GridLength(0, GridUnitType.Pixel);
            col2.MinWidth = 0;
            col2.MaxWidth = double.PositiveInfinity;
            col2.Width = new GridLength(0, GridUnitType.Pixel);
        }
        UpdateToolbarIcons();
    }

    private void SetPreviewPaneMeta(IEnumerable<(string Label, string Value, bool Mono)> rows)
    {
        PreviewPaneMetaHost.Children.Clear();
        var mutedBrush = AppDialogs.ResolveThemeBrush("SeMuted", this);
        var textBrush = AppDialogs.ResolveThemeBrush("SeText", this);
        foreach (var (label, value, mono) in rows)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("70,*") };
            row.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 10.8,
                Foreground = mutedBrush,
                VerticalAlignment = VerticalAlignment.Center
            });
            var val = new TextBlock
            {
                Text = value,
                FontSize = 10.8,
                FontFamily = mono ? new FontFamily("Consolas") : FontFamily.Default,
                Foreground = textBrush,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            ToolTip.SetTip(val, value);
            Grid.SetColumn(val, 1);
            row.Children.Add(val);
            PreviewPaneMetaHost.Children.Add(row);
        }
        PreviewPaneMetaFooter.IsVisible = PreviewPaneMetaHost.Children.Count > 0;
    }

    private bool _ffmpegDownloadInFlight;

    private async Task PromptInstallFfmpegOnceAsync()
    {
        if (_demoMode || _videoPreview.IsAvailable || _settings.DismissedFfmpegPrompt)
            return;

        _settings.DismissedFfmpegPrompt = true;
        SettingsStore.Save(App.SettingsPath, _settings);

        bool accept = await AppDialogs.ShowConfirmAsync(
            this,
            "Video Thumbnails & Previews",
            "FFmpeg was not found on this PC. Would you like SharpExplorer to download a local copy (~80 MB) to enable video thumbnails and preview screenshots?\n\nYou won't be asked again — a Download button will stay available in the Preview Pane when a video is selected.",
            confirmLabel: "Download FFmpeg",
            isDanger: false);

        if (accept)
            await DownloadAndInstallFfmpegFromUiAsync();
    }

    private async Task DownloadAndInstallFfmpegFromUiAsync(Action<string>? onStatus = null)
    {
        if (_ffmpegDownloadInFlight) return;
        _ffmpegDownloadInFlight = true;
        try
        {
            var progress = new Progress<string>(msg =>
            {
                StatusMessage.Text = msg;
                onStatus?.Invoke(msg);
            });
            var (ok, message) = await VideoPreviewService.DownloadAndInstallFfmpegAsync(progress);
            StatusMessage.Text = message;
            onStatus?.Invoke(message);
            if (ok)
            {
                _videoPreview.RefreshToolPaths();
                Canvas.InvalidateVisual();
                if (_dualPaneOpen) SecondaryCanvas.InvalidateVisual();
                if (_previewPaneOpen) UpdatePreviewPane();
            }
        }
        finally
        {
            _ffmpegDownloadInFlight = false;
        }
    }

    private void ShowFfmpegMissingInPreviewPane(string videoName)
    {
        PreviewPaneStageBorder.IsVisible = false;
        PreviewPaneVideoScroll.IsVisible = true;
        PreviewPaneVideoHost.Children.Clear();
        PreviewPaneVideoHost.ColumnDefinitions = new ColumnDefinitions("*");
        PreviewPaneVideoHost.RowDefinitions = new RowDefinitions("Auto");
        PreviewPaneIcon.Data = Geometry.Parse(LucideIcon.Video);
        PreviewPaneIcon.Stroke = new SolidColorBrush(Color.Parse(_isDark ? "#A78BFA" : "#7C3AED"));

        var statusLabel = new TextBlock
        {
            Text = "FFmpeg is not installed on this PC.",
            FontSize = 11.8,
            Foreground = AppDialogs.ResolveThemeBrush("SeMuted", this),
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var dlBtn = new Button
        {
            Content = _ffmpegDownloadInFlight ? "Downloading…" : "Download FFmpeg",
            IsEnabled = !_ffmpegDownloadInFlight,
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(6),
            Background = AppDialogs.ResolveThemeBrush("SeAccent", this),
            Foreground = Brushes.White,
            FontSize = 11.8,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        dlBtn.Click += async (_, _) =>
        {
            dlBtn.IsEnabled = false;
            dlBtn.Content = "Downloading…";
            await DownloadAndInstallFfmpegFromUiAsync(msg => statusLabel.Text = msg);
            if (!_videoPreview.IsAvailable)
            {
                dlBtn.IsEnabled = true;
                dlBtn.Content = "Download FFmpeg";
            }
        };

        var card = new Border
        {
            Background = AppDialogs.ResolveThemeBrush("SeSurface2", this),
            BorderBrush = AppDialogs.ResolveThemeBrush("SeBorder", this),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 14),
            Margin = new Thickness(0, 8, 0, 0),
            Child = new StackPanel
            {
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Video preview unavailable",
                        FontSize = 13,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = AppDialogs.ResolveThemeBrush("SeText", this),
                        HorizontalAlignment = HorizontalAlignment.Center
                    },
                    new TextBlock
                    {
                        Text = "Download FFmpeg once (~80 MB) to enable video thumbnails and screenshot previews.",
                        FontSize = 11.3,
                        Foreground = AppDialogs.ResolveThemeBrush("SeMuted", this),
                        TextWrapping = TextWrapping.Wrap,
                        TextAlignment = TextAlignment.Center
                    },
                    dlBtn,
                    statusLabel
                }
            }
        };
        PreviewPaneVideoHost.Children.Add(card);
    }

    private void ShowPreviewPlaceholder(string title, string subtitle, string message, bool isDirectory = false, IEnumerable<(string Label, string Value, bool Mono)>? meta = null)
    {
        DisposePreviewPaneBitmap();
        PreviewPaneImage.IsVisible = false;
        PreviewPaneTextScroll.IsVisible = false;
        PreviewPaneVideoScroll.IsVisible = false;
        PreviewPaneFolderScroll.IsVisible = false;
        PreviewPaneFolderInfoHost.Children.Clear();
        PreviewPaneStageBorder.VerticalAlignment = VerticalAlignment.Stretch;
        PreviewPaneStageBorder.IsVisible = !string.IsNullOrEmpty(message);
        PreviewPanePlaceholder.Text = message;
        PreviewPanePlaceholder.IsVisible = !string.IsNullOrEmpty(message);
        PreviewPaneTitle.Text = title;
        PreviewPaneSubtitle.Text = subtitle;
        PreviewPaneIcon.Data = Geometry.Parse(isDirectory ? LucideIcon.Folder : LucideIcon.File);
        PreviewPaneIcon.Stroke = new SolidColorBrush(Color.Parse(isDirectory
            ? (_isDark ? "#F5B942" : "#D98A16")
            : (_isDark ? "#7CA5D6" : "#4A6FA5")));
        if (meta is not null)
            SetPreviewPaneMeta(meta);
        else
        {
            PreviewPaneMetaHost.Children.Clear();
            PreviewPaneMetaFooter.IsVisible = false;
        }
    }

    private void ShowShortcutIconPreview(
        string shortcutPath,
        string name,
        string ext,
        TabState tab,
        FileCanvas targetCanvas,
        bool isSecondary,
        CancellationToken ct)
    {
        var accentBrush = AppDialogs.ResolveThemeBrushForDark("SeAccent", _isDark);
        var accentBgBrush = AppDialogs.ResolveThemeBrushForDark("SeAccentBg", _isDark);
        var borderBrush = AppDialogs.ResolveThemeBrushForDark("SeBorder", _isDark);
        var surface2Brush = AppDialogs.ResolveThemeBrushForDark("SeSurface2", _isDark);
        var textBrush = AppDialogs.ResolveThemeBrushForDark("SeText", _isDark);
        var mutedBrush = AppDialogs.ResolveThemeBrushForDark("SeMuted", _isDark);

        PreviewPanePlaceholder.IsVisible = false;
        PreviewPaneImage.IsVisible = false;
        PreviewPaneTextScroll.IsVisible = false;
        PreviewPaneVideoScroll.IsVisible = false;
        PreviewPaneFolderInfoHost.Children.Clear();
        PreviewPaneStageBorder.VerticalAlignment = VerticalAlignment.Top;
        PreviewPaneStageBorder.IsVisible = true;
        PreviewPaneFolderScroll.IsVisible = true;

        var iconImage = new Image
        {
            Width = 112,
            Height = 112,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var iconHolder = new Border
        {
            Height = 132,
            CornerRadius = new CornerRadius(8),
            Background = surface2Brush,
            Padding = new Thickness(10),
            Child = iconImage
        };
        PreviewPaneFolderInfoHost.Children.Add(iconHolder);

        var dropStatusLabel = new TextBlock
        {
            Text = "Drop image here to set icon",
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = textBrush,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        var dropSubLabel = new TextBlock
        {
            Text = "PNG, JPG, WebP, BMP, GIF or ICO\nUpdates the shortcut for Windows Explorer too.",
            FontSize = 10.6,
            Foreground = mutedBrush,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };

        var dropZone = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1.5),
            Background = surface2Brush,
            Padding = new Thickness(14, 18),
            Margin = new Thickness(0, 6, 0, 0),
            Focusable = true,
            Child = new StackPanel
            {
                Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    LucideIcon.Create("M4 6a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6zM8 10a1.5 1.5 0 1 0 0-3 1.5 1.5 0 0 0 0 3zm12 6-5-5L6 20", 22, accentBrush, 1.8),
                    dropStatusLabel,
                    dropSubLabel
                }
            }
        };
        DragDrop.SetAllowDrop(dropZone, true);

        async Task ApplyIcoPathToShortcutAsync(string icoPath)
        {
            string? err = null;
            bool ok = OperatingSystem.IsWindows() && _staDispatcher is not null
                ? await _staDispatcher.InvokeAsync(StaLane.Preview, () =>
                    ShortcutIconUpdater.SetShortcutIcon(shortcutPath, icoPath, 0, out err)).ConfigureAwait(false)
                : ShortcutIconUpdater.SetShortcutIcon(shortcutPath, icoPath, 0, out err);

            if (ok)
            {
                try { File.SetLastWriteTimeUtc(shortcutPath, DateTime.UtcNow); } catch { }
                IconFileWriter.CleanupOldIconsForShortcut(shortcutPath, icoPath, _settings.CustomIconsDirectory);
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!ok)
                {
                    dropStatusLabel.Text = $"Failed: {err ?? "Could not update shortcut."}";
                    StatusMessage.Text = dropStatusLabel.Text;
                    return;
                }

                dropStatusLabel.Text = "Icon updated!";
                StatusMessage.Text = $"Updated icon for '{name}' ({Path.GetFileName(icoPath)}).";
                _ = RefreshPaneAsync(tab, isSecondary);
                if (_previewPaneOpen) UpdatePreviewPane();
            });
        }

        async Task ApplyImageAsShortcutIconAsync(string imagePath)
        {
            if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            {
                dropStatusLabel.Text = "File not found.";
                return;
            }
            if (!IconFileWriter.IsSupportedImageForIcon(imagePath))
            {
                dropStatusLabel.Text = "Unsupported format (use PNG, JPG, WebP, BMP, GIF, or ICO).";
                return;
            }

            try
            {
                dropStatusLabel.Text = "Creating .ico and updating shortcut…";
                string icoPath = IconFileWriter.CreateIconFromImage(imagePath, shortcutPath, _settings.CustomIconsDirectory, _shortcutIconCropToSquare);
                await ApplyIcoPathToShortcutAsync(icoPath);
            }
            catch (Exception ex)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    dropStatusLabel.Text = $"Failed: {ex.Message}";
                    StatusMessage.Text = dropStatusLabel.Text;
                });
            }
        }

        async Task PasteImageFromClipboardAsync()
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null)
            {
                dropStatusLabel.Text = "Clipboard unavailable.";
                return;
            }

            try
            {
                var formats = await clipboard.GetFormatsAsync();
                if (formats is null || formats.Length == 0)
                {
                    dropStatusLabel.Text = "No image found in clipboard.";
                    return;
                }

                // 1. Check copied files first (e.g. image file copied from Explorer/SharpExplorer)
                if (formats.Contains(DataFormats.Files, StringComparer.OrdinalIgnoreCase))
                {
                    var filesObj = await clipboard.GetDataAsync(DataFormats.Files);
                    if (filesObj is IEnumerable<Avalonia.Platform.Storage.IStorageItem> items)
                    {
                        foreach (var item in items)
                        {
                            if (item.TryGetLocalPath() is { } localPath && IconFileWriter.IsSupportedImageForIcon(localPath))
                            {
                                await ApplyImageAsShortcutIconAsync(localPath);
                                return;
                            }
                        }
                    }
                }

                // 2. Check raw image formats (screenshots, browser "Copy image", Paint, etc.)
                string[] imgFormats = ["PNG", "image/png", "image/jpeg", "image/bmp", "image/webp", "DeviceIndependentBitmap"];
                foreach (var fmt in imgFormats)
                {
                    if (!formats.Contains(fmt, StringComparer.OrdinalIgnoreCase))
                        continue;

                    object? raw = await clipboard.GetDataAsync(fmt);
                    byte[]? bytes = raw switch
                    {
                        byte[] b => b,
                        Stream s => ReadAllBytes(s),
                        _ => null
                    };
                    if (bytes is null || bytes.Length == 0)
                        continue;

                    try
                    {
                        using var ms = new MemoryStream(bytes, writable: false);
                        using var bmp = new Bitmap(ms);
                        dropStatusLabel.Text = "Creating .ico and updating shortcut…";
                        string icoPath = IconFileWriter.CreateIconFromBitmap(bmp, shortcutPath, _settings.CustomIconsDirectory, _shortcutIconCropToSquare);
                        await ApplyIcoPathToShortcutAsync(icoPath);
                        return;
                    }
                    catch
                    {
                        // Try next format
                    }
                }

                // 3. Fallback: try any Bitmap returned directly by Avalonia clipboard
                foreach (var fmt in formats)
                {
                    object? raw = null;
                    try { raw = await clipboard.GetDataAsync(fmt); } catch { }
                    if (raw is Bitmap directBmp)
                    {
                        dropStatusLabel.Text = "Creating .ico and updating shortcut…";
                        string icoPath = IconFileWriter.CreateIconFromBitmap(directBmp, shortcutPath, _settings.CustomIconsDirectory, _shortcutIconCropToSquare);
                        await ApplyIcoPathToShortcutAsync(icoPath);
                        return;
                    }
                }

                dropStatusLabel.Text = "No image found in clipboard.";
            }
            catch (Exception ex)
            {
                dropStatusLabel.Text = $"Paste failed: {ex.Message}";
                StatusMessage.Text = dropStatusLabel.Text;
            }
        }

        static byte[] ReadAllBytes(Stream stream)
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }

        dropZone.KeyDown += async (_, e) =>
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.V)
            {
                e.Handled = true;
                await PasteImageFromClipboardAsync();
            }
        };

        dropZone.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = DragDropEffects.Copy;
            dropZone.BorderBrush = accentBrush;
            dropZone.Background = accentBgBrush;
            e.Handled = true;
        });
        dropZone.AddHandler(DragDrop.DragLeaveEvent, (_, _) =>
        {
            dropZone.BorderBrush = borderBrush;
            dropZone.Background = surface2Brush;
        });
        dropZone.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            dropZone.BorderBrush = borderBrush;
            dropZone.Background = surface2Brush;
            e.Handled = true;

            var files = e.Data.GetFiles();
            if (files is null) return;
            foreach (var item in files)
            {
                string? localPath = item.TryGetLocalPath();
                if (!string.IsNullOrEmpty(localPath))
                {
                    await ApplyImageAsShortcutIconAsync(localPath);
                    return;
                }
            }
        });
        PreviewPaneFolderInfoHost.Children.Add(dropZone);

        var browseBtn = new Button
        {
            Content = "Choose image…",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(6)
        };
        browseBtn.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return;
            var picked = await sp.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = $"Choose icon image for {name}",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new Avalonia.Platform.Storage.FilePickerFileType("Images")
                    {
                        Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif", "*.ico"]
                    }
                ]
            });
            if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } imgPath)
                await ApplyImageAsShortcutIconAsync(imgPath);
        };

        var pasteBtn = new Button
        {
            Content = "Paste image",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(6)
        };
        pasteBtn.Click += async (_, _) => await PasteImageFromClipboardAsync();

        var btnRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,6,*"),
            Margin = new Thickness(0, 4, 0, 0)
        };
        btnRow.Children.Add(browseBtn);
        Grid.SetColumn(pasteBtn, 2);
        btnRow.Children.Add(pasteBtn);
        PreviewPaneFolderInfoHost.Children.Add(btnRow);

        var cropCheckBox = new CheckBox
        {
            Content = "Crop to square (1:1)",
            IsChecked = _shortcutIconCropToSquare,
            FontSize = 11.5,
            Foreground = textBrush,
            Margin = new Thickness(2, 2, 0, 0)
        };
        cropCheckBox.IsCheckedChanged += (_, _) => _shortcutIconCropToSquare = cropCheckBox.IsChecked == true;
        PreviewPaneFolderInfoHost.Children.Add(cropCheckBox);

        // Load current shortcut icon preview asynchronously
        _ = Task.Run(async () =>
        {
            var shellThumb = OperatingSystem.IsWindows() && _staDispatcher is not null
                ? await _staDispatcher.InvokeAsync(StaLane.Preview, () =>
                    ShellThumbnailProvider.TryExtractThumbnail(shortcutPath, 240)).ConfigureAwait(false)
                : ShellThumbnailProvider.TryExtractThumbnail(shortcutPath, 240);
            if (ct.IsCancellationRequested || shellThumb is not { Width: > 0, Height: > 0 } st)
                return;

            Dispatcher.UIThread.Post(() =>
            {
                if (ct.IsCancellationRequested) return;
                try
                {
                    var wb = new WriteableBitmap(
                        new PixelSize(st.Width, st.Height),
                        new Vector(96, 96),
                        Avalonia.Platform.PixelFormat.Bgra8888,
                        Avalonia.Platform.AlphaFormat.Unpremul);
                    using (var fb = wb.Lock())
                    {
                        int rowBytes = st.Width * 4;
                        if (fb.RowBytes == rowBytes)
                            System.Runtime.InteropServices.Marshal.Copy(st.BgraPixels, 0, fb.Address, st.BgraPixels.Length);
                        else
                            for (int y = 0; y < st.Height; y++)
                                System.Runtime.InteropServices.Marshal.Copy(st.BgraPixels, y * rowBytes, fb.Address + y * fb.RowBytes, rowBytes);
                    }
                    iconImage.Source = wb;
                }
                catch { }
            });
        }, ct);
    }

    private void UpdatePreviewPane()
    {
        if (!_previewPaneOpen) return;
        CancelPreviewPaneLoad();

        var targetCanvas = _secondaryActive && _dualPaneOpen ? SecondaryCanvas : Canvas;
        var tab = _secondaryActive && _dualPaneOpen ? _secondaryTab : ActiveTab;

        if (!targetCanvas.TryGetSelectedEntry(out var entry, out string name))
        {
            ShowPreviewPlaceholder("Preview", "", "");
            return;
        }

        string fullPath = Path.Combine(tab.Path, name);
        string ext = entry.ExtensionId == 0 ? "" : tab.Catalog.Extensions.GetExtension(entry.ExtensionId);
        bool isDir = entry.IsDirectory;
        string subtitle = isDir
            ? "Folder"
            : (string.IsNullOrEmpty(ext) ? "File" : $"{ext.ToUpperInvariant()} File");

        var meta = new List<(string, string, bool)>();
        if (!isDir)
        {
            ulong bytes = (ulong)Math.Max(0, entry.Size);
            ulong alloc = (ulong)Math.Max(0, FolderSizeNode.ComputeAllocatedBytes(entry.Size));
            meta.Add(("Size", $"{DriveSpaceFormatter.FormatCompactBytes(bytes)} ({bytes:N0} B)", true));
            meta.Add(("Allocated", DriveSpaceFormatter.FormatCompactBytes(alloc), true));
        }
        else if (targetCanvas.TryGetFolderSizeOverlay(name, out var fs))
        {
            string sz = DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, fs.LogicalBytes));
            meta.Add(("Size", fs.IsScanning ? $"{sz} (scanning…)" : (fs.AccessDenied ? "Access denied" : sz), true));
            if (!fs.AccessDenied)
                meta.Add(("Allocated", DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, fs.AllocatedBytes)), true));
        }
        if (entry.ModifiedUtcTicks > 0)
            meta.Add(("Modified", new DateTime(entry.ModifiedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), true));
        meta.Add(("Path", fullPath, true));

        ShowPreviewPlaceholder(name, subtitle, "Loading preview…", isDir, meta);

        _previewPaneCts = new CancellationTokenSource();
        var ct = _previewPaneCts.Token;

        if (isDir)
        {
            ShowPreviewPlaceholder(name, "Folder", "", isDirectory: true, meta: null);
            PreviewPaneStageBorder.VerticalAlignment = VerticalAlignment.Top;
            PreviewPaneStageBorder.IsVisible = true;

            var mutedBrush = AppDialogs.ResolveThemeBrush("SeMuted", this);
            var textBrush = AppDialogs.ResolveThemeBrush("SeText", this);

            TextBlock AddFolderInfoRow(string label, string value, bool mono = false, bool wrap = false, double topMargin = 0)
            {
                var row = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("76,*"),
                    Margin = topMargin > 0 ? new Thickness(0, topMargin, 0, 0) : default
                };
                row.Children.Add(new TextBlock
                {
                    Text = label,
                    FontSize = 11.5,
                    Foreground = mutedBrush,
                    VerticalAlignment = wrap ? VerticalAlignment.Top : VerticalAlignment.Center
                });
                var val = new TextBlock
                {
                    Text = value,
                    FontSize = 11.5,
                    FontFamily = mono ? new FontFamily("Consolas") : FontFamily.Default,
                    Foreground = textBrush,
                    TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(val, 1);
                row.Children.Add(val);
                PreviewPaneFolderInfoHost.Children.Add(row);
                return val;
            }

            AddFolderInfoRow("Type", "File folder");

            TextBlock? sizeVal = null;
            void StartFolderSizeCalc(TextBlock targetText)
            {
                _ = Task.Run(async () =>
                {
                    string sizeText;
                    try
                    {
                        var root = FolderSizeScanner.CreateRoot(fullPath);
                        await FolderSizeScanner.ScanAsync(root, ct).ConfigureAwait(false);
                        if (ct.IsCancellationRequested) return;
                        CacheFolderSizeTree(root);

                        if (root.AccessDenied && root.LogicalBytes == 0 && root.FileCount == 0 && root.FolderCount == 0)
                            sizeText = "Access denied";
                        else if (root.FileCount == 0 && root.FolderCount == 0 && root.LogicalBytes == 0)
                            sizeText = "0 B (empty)";
                        else
                        {
                            string formatted = DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, root.LogicalBytes));
                            sizeText = $"{formatted} ({root.FileCount:N0} files, {root.FolderCount:N0} folders)";
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch
                    {
                        sizeText = "Unavailable";
                    }

                    if (ct.IsCancellationRequested) return;
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!ct.IsCancellationRequested && _previewPaneOpen && PreviewPaneFolderScroll.IsVisible)
                            targetText.Text = sizeText;
                    });
                }, ct);
            }

            string initialSize;
            bool needScan = false;
            FolderSizeNode? cachedPreviewNode = null;
            if (!targetCanvas.TryGetFolderSizeOverlay(name, out var fs))
            {
                lock (_sizeNodeCache)
                    _sizeNodeCache.TryGetValue(NormalizeSizeCacheKey(fullPath), out cachedPreviewNode);
            }

            if (targetCanvas.TryGetFolderSizeOverlay(name, out fs))
            {
                if (fs.AccessDenied)
                    initialSize = "Access denied";
                else if (fs.IsScanning)
                {
                    initialSize = $"{DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, fs.LogicalBytes))} (calculating…)";
                    needScan = true;
                }
                else
                    initialSize = DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, fs.LogicalBytes));
            }
            else if (cachedPreviewNode is not null && !cachedPreviewNode.IsScanning)
            {
                if (cachedPreviewNode.AccessDenied && cachedPreviewNode.LogicalBytes == 0 && cachedPreviewNode.FileCount == 0)
                    initialSize = "Access denied";
                else if (cachedPreviewNode.FileCount == 0 && cachedPreviewNode.FolderCount == 0 && cachedPreviewNode.LogicalBytes == 0)
                    initialSize = "0 B (empty)";
                else
                    initialSize = $"{DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, cachedPreviewNode.LogicalBytes))} ({cachedPreviewNode.FileCount:N0} files, {cachedPreviewNode.FolderCount:N0} folders)";
            }
            else
            {
                initialSize = "Calculating…";
                needScan = true;
            }

            sizeVal = AddFolderInfoRow("Size", initialSize, mono: true);
            if (needScan)
                StartFolderSizeCalc(sizeVal);

            string modifiedStr = entry.ModifiedUtcTicks > 0
                ? new DateTime(entry.ModifiedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)
                : "—";
            string createdStr = entry.CreatedUtcTicks > 0
                ? new DateTime(entry.CreatedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)
                : "—";

            AddFolderInfoRow("Modified", modifiedStr, mono: true, topMargin: 8);
            AddFolderInfoRow("Created", createdStr, mono: true);
            AddFolderInfoRow("Location", tab.Path, mono: true, wrap: true);

            PreviewPaneFolderScroll.IsVisible = true;
            return;
        }

        if (OperatingSystem.IsWindows() && ext.TrimStart('.').ToLowerInvariant() is "lnk" or "url")
        {
            ShowShortcutIconPreview(fullPath, name, ext, tab, targetCanvas, _secondaryActive && _dualPaneOpen, ct);
            return;
        }

        if (ext.TrimStart('.').Equals("th", StringComparison.OrdinalIgnoreCase))
        {
            _ = Task.Run(() =>
            {
                Bitmap? bmp = null;
                string? err = null;
                string format = "Unknown";
                int payloadBytes = 0;
                try
                {
                    if (!File.Exists(fullPath))
                        err = "File not available on disk.";
                    else
                    {
                        byte[] raw = File.ReadAllBytes(fullPath);
                        byte[] payload;
                        bool hasSethHeader = SharpExplorer.Core.Cache.ThumbnailCache.TryUnwrapVerifiedDiskEntry(raw, out payload) && payload.Length > 0;
                        if (!hasSethHeader)
                        {
                            // Some .th entries (e.g. direct ffmpeg output or legacy cache entries) are raw image bytes without the SETH header.
                            bool isRawImage =
                                (raw.Length >= 8 && raw[0] == 0x89 && raw[1] == 0x50 && raw[2] == 0x4E && raw[3] == 0x47)
                                || (raw.Length >= 3 && raw[0] == 0xFF && raw[1] == 0xD8 && raw[2] == 0xFF)
                                || (raw.Length >= 12 && raw[0] == 'R' && raw[1] == 'I' && raw[2] == 'F' && raw[3] == 'F'
                                    && raw[8] == 'W' && raw[9] == 'E' && raw[10] == 'B' && raw[11] == 'P');
                            if (!isRawImage)
                            {
                                err = "Invalid or corrupted SharpExplorer .th cache file.";
                                payload = [];
                            }
                            else
                            {
                                payload = raw;
                            }
                        }

                        if (payload.Length > 0)
                        {
                            payloadBytes = payload.Length;
                            string suffix = hasSethHeader ? "" : " (raw)";
                            if (payload.Length >= 8 && payload[0] == 0x89 && payload[1] == 0x50 && payload[2] == 0x4E && payload[3] == 0x47)
                                format = $"PNG (lossless){suffix}";
                            else if (payload.Length >= 3 && payload[0] == 0xFF && payload[1] == 0xD8 && payload[2] == 0xFF)
                                format = $"JPEG{suffix}";
                            else if (payload.Length >= 12 && payload[0] == 'R' && payload[1] == 'I' && payload[2] == 'F' && payload[3] == 'F'
                                     && payload[8] == 'W' && payload[9] == 'E' && payload[10] == 'B' && payload[11] == 'P')
                                format = $"WebP{suffix}";

                            using var ms = new MemoryStream(payload, writable: false);
                            bmp = new Bitmap(ms);
                        }
                    }
                }
                catch (Exception ex)
                {
                    err = $"Failed to decode .th preview: {ex.Message}";
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (ct.IsCancellationRequested)
                    {
                        bmp?.Dispose();
                        return;
                    }
                    if (bmp is not null)
                    {
                        meta.Insert(0, ("Format", format, false));
                        meta.Insert(1, ("Dimensions", $"{bmp.PixelSize.Width} × {bmp.PixelSize.Height}", true));
                        meta.Insert(2, ("Payload", DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, payloadBytes)), true));
                        ShowPreviewPlaceholder(name, $"{subtitle} · {format}", "", meta: meta);
                        DisposePreviewPaneBitmap();
                        _previewPaneBitmap = bmp;
                        PreviewPanePlaceholder.IsVisible = false;
                        PreviewPaneTextScroll.IsVisible = false;
                        PreviewPaneVideoScroll.IsVisible = false;
                        PreviewPaneFolderScroll.IsVisible = false;
                        PreviewPaneStageBorder.VerticalAlignment = VerticalAlignment.Stretch;
                        PreviewPaneStageBorder.IsVisible = true;
                        SetPreviewPaneImageSource(bmp);
                        PreviewPaneImage.IsVisible = true;
                    }
                    else
                    {
                        ShowPreviewPlaceholder(name, subtitle, err ?? "Unable to preview .th file.", meta: meta);
                    }
                });
            }, ct);
            return;
        }

        if (ext.TrimStart('.').Equals("md", StringComparison.OrdinalIgnoreCase))
        {
            const int MaxMarkdownPreviewBytes = 512 * 1024;
            _ = Task.Run(() =>
            {
                string? text = null;
                bool truncated = false;
                string? err = null;
                try
                {
                    if (!File.Exists(fullPath))
                    {
                        err = "File not available on disk.";
                    }
                    else
                    {
                        using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        int toRead = (int)Math.Min(fs.Length, MaxMarkdownPreviewBytes);
                        truncated = fs.Length > MaxMarkdownPreviewBytes;
                        byte[] buf = new byte[toRead];
                        int readTotal = 0;
                        while (readTotal < toRead)
                        {
                            int n = fs.Read(buf, readTotal, toRead - readTotal);
                            if (n <= 0) break;
                            readTotal += n;
                        }
                        text = System.Text.Encoding.UTF8.GetString(buf, 0, readTotal);
                        if (truncated)
                            text += "\n\n… (preview truncated at 512 KB)";
                    }
                }
                catch (Exception ex)
                {
                    err = $"Failed to read Markdown preview: {ex.Message}";
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (ct.IsCancellationRequested)
                        return;

                    if (text is null)
                    {
                        ShowPreviewPlaceholder(name, subtitle, err ?? "Unable to preview .md file.", meta: meta);
                        return;
                    }

                    string baseDir = Path.GetDirectoryName(fullPath) ?? "";
                    void RenderMarkdownView()
                    {
                        if (ct.IsCancellationRequested)
                            return;

                        var textBrush = AppDialogs.ResolveThemeBrushForDark("SeText", _isDark);
                        var mutedBrush = AppDialogs.ResolveThemeBrushForDark("SeMuted", _isDark);
                        var surface2Brush = AppDialogs.ResolveThemeBrushForDark("SeSurface2", _isDark);
                        var borderBrush = AppDialogs.ResolveThemeBrushForDark("SeBorder", _isDark);
                        var accentBrush = AppDialogs.ResolveThemeBrushForDark("SeAccent", _isDark);
                        var accentBgBrush = AppDialogs.ResolveThemeBrushForDark("SeAccentBg", _isDark);

                        ShowPreviewPlaceholder(name, truncated ? $"{subtitle} · first 512 KB" : subtitle, "", meta: meta);

                        var renderedBtn = new Button
                        {
                            Content = "Rendered",
                            Padding = new Thickness(10, 3),
                            FontSize = 11.2,
                            CornerRadius = new CornerRadius(5),
                            BorderThickness = new Thickness(1),
                            BorderBrush = !_markdownRawMode ? accentBrush : borderBrush,
                            Background = !_markdownRawMode ? accentBgBrush : surface2Brush,
                            Foreground = !_markdownRawMode ? accentBrush : textBrush
                        };
                        var rawBtn = new Button
                        {
                            Content = "Raw",
                            Padding = new Thickness(10, 3),
                            FontSize = 11.2,
                            CornerRadius = new CornerRadius(5),
                            BorderThickness = new Thickness(1),
                            BorderBrush = _markdownRawMode ? accentBrush : borderBrush,
                            Background = _markdownRawMode ? accentBgBrush : surface2Brush,
                            Foreground = _markdownRawMode ? accentBrush : textBrush
                        };

                        renderedBtn.Click += (_, _) =>
                        {
                            if (!_markdownRawMode) return;
                            _markdownRawMode = false;
                            RenderMarkdownView();
                        };
                        rawBtn.Click += (_, _) =>
                        {
                            if (_markdownRawMode) return;
                            _markdownRawMode = true;
                            RenderMarkdownView();
                        };

                        var toggleRow = new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 6,
                            Margin = new Thickness(0, 0, 0, 8),
                            Children = { renderedBtn, rawBtn }
                        };

                        var host = new StackPanel { Spacing = 4 };
                        host.Children.Add(toggleRow);

                        if (_markdownRawMode)
                        {
                            host.Children.Add(new SelectableTextBlock
                            {
                                Text = text,
                                FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New, monospace"),
                                FontSize = 11.2,
                                Foreground = textBrush,
                                TextWrapping = TextWrapping.Wrap
                            });
                        }
                        else
                        {
                            var palette = new MarkdownPreviewRenderer.ThemePalette(
                                Text: textBrush,
                                Muted: mutedBrush,
                                Surface2: surface2Brush,
                                Border: borderBrush,
                                Accent: accentBrush,
                                AccentBg: accentBgBrush);
                            host.Children.Add(MarkdownPreviewRenderer.Render(text, baseDir, palette, ct, _previewMarkdownBitmaps));
                        }

                        PreviewPaneFolderInfoHost.Children.Clear();
                        PreviewPaneFolderInfoHost.Children.Add(host);
                        PreviewPanePlaceholder.IsVisible = false;
                        PreviewPaneImage.IsVisible = false;
                        PreviewPaneTextScroll.IsVisible = false;
                        PreviewPaneVideoScroll.IsVisible = false;
                        PreviewPaneStageBorder.VerticalAlignment = VerticalAlignment.Stretch;
                        PreviewPaneStageBorder.IsVisible = true;
                        PreviewPaneFolderScroll.IsVisible = true;
                    }

                    RenderMarkdownView();
                });
            }, ct);
            return;
        }

        if (SharpExplorer.Core.Cache.ThumbnailCache.IsSvgExtension(ext))
        {
            Color currentColor = Color.Parse(_isDark ? "#E6EDF3" : "#18202B");
            _ = Task.Run(async () =>
            {
                Bitmap? bmp = null;
                string? err = null;
                try
                {
                    if (!File.Exists(fullPath))
                        err = "File not available on disk.";
                    else
                        bmp = await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            var b = SvgRasterizer.RenderFileToBitmap(fullPath, 1440, currentColor, out string? parseErr);
                            if (b is null && !string.IsNullOrWhiteSpace(parseErr))
                                err = $"SVG preview unavailable: {parseErr}";
                            return b;
                        });
                }
                catch (Exception ex)
                {
                    err = $"SVG preview unavailable: {ex.Message}";
                }

                if (ct.IsCancellationRequested)
                {
                    bmp?.Dispose();
                    return;
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (ct.IsCancellationRequested || !_previewPaneOpen)
                    {
                        bmp?.Dispose();
                        return;
                    }
                    if (bmp is not null)
                    {
                        DisposePreviewPaneBitmap();
                        _previewPaneBitmap = bmp;
                        SetPreviewPaneImageSource(bmp);
                        PreviewPanePlaceholder.IsVisible = false;
                        PreviewPaneTextScroll.IsVisible = false;
                        PreviewPaneVideoScroll.IsVisible = false;
                        PreviewPaneFolderScroll.IsVisible = false;
                        PreviewPaneStageBorder.IsVisible = true;
                        PreviewPaneImage.IsVisible = true;
                    }
                    else
                    {
                        PreviewPaneImage.IsVisible = false;
                        PreviewPaneTextScroll.IsVisible = false;
                        PreviewPanePlaceholder.Text = err ?? "SVG preview unavailable.";
                        PreviewPaneStageBorder.IsVisible = true;
                        PreviewPanePlaceholder.IsVisible = true;
                    }
                });
            }, ct);
            return;
        }

        if (SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension(ext))
        {
            _ = Task.Run(() =>
            {
                Bitmap? bmp = null;
                string? err = null;
                try
                {
                    var fi = new FileInfo(fullPath);
                    if (!fi.Exists)
                        err = "File not available on disk.";
                    else if (fi.Length > 96L * 1024 * 1024)
                        err = "Image is too large for inline preview (> 96 MB).";
                    else
                    {
                        using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        bmp = ImageDecodeHelper.DecodeOrientedToWidth(fs, 1440, BitmapInterpolationMode.HighQuality);
                    }
                }
                catch (Exception ex)
                {
                    err = $"Image preview unavailable: {ex.Message}";
                }

                if (ct.IsCancellationRequested)
                {
                    bmp?.Dispose();
                    return;
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (ct.IsCancellationRequested || !_previewPaneOpen)
                    {
                        bmp?.Dispose();
                        return;
                    }
                    if (bmp is not null)
                    {
                        DisposePreviewPaneBitmap();
                        _previewPaneBitmap = bmp;
                        SetPreviewPaneImageSource(bmp);
                        PreviewPanePlaceholder.IsVisible = false;
                        PreviewPaneTextScroll.IsVisible = false;
                        PreviewPaneVideoScroll.IsVisible = false;
                        PreviewPaneFolderScroll.IsVisible = false;
                        PreviewPaneStageBorder.IsVisible = true;
                        PreviewPaneImage.IsVisible = true;
                    }
                    else
                    {
                        PreviewPaneImage.IsVisible = false;
                        PreviewPaneTextScroll.IsVisible = false;
                        PreviewPanePlaceholder.Text = err ?? "Preview unavailable.";
                        PreviewPaneStageBorder.IsVisible = true;
                        PreviewPanePlaceholder.IsVisible = true;
                    }
                });
            }, ct);
            return;
        }

        if (SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedVideoExtension(ext))
        {
            if (!_videoPreview.IsAvailable)
            {
                ShowPreviewPlaceholder(name, subtitle, "", isDirectory: false, meta);
                ShowFfmpegMissingInPreviewPane(name);
                return;
            }

            PreviewPaneIcon.Data = Geometry.Parse(LucideIcon.Video);
            PreviewPaneIcon.Stroke = new SolidColorBrush(Color.Parse(_isDark ? "#A78BFA" : "#7C3AED"));

            var percents = SharpExplorer.Core.Cache.VideoPreviewHelper.DefaultSamplePercents;
            var cards = new Border[percents.Length];
            var cardImages = new Image[percents.Length];
            var cardStatuses = new TextBlock[percents.Length];
            var cardBadges = new TextBlock[percents.Length];
            bool isTwoCol = false;

            void ApplyVideoGridLayout(bool twoColumns)
            {
                if (twoColumns)
                {
                    PreviewPaneVideoHost.ColumnDefinitions = new ColumnDefinitions("*,8,*");
                    PreviewPaneVideoHost.RowDefinitions = new RowDefinitions("Auto,Auto");
                    for (int idx = 0; idx < cards.Length; idx++)
                    {
                        Grid.SetRow(cards[idx], idx / 2);
                        Grid.SetColumn(cards[idx], (idx % 2) * 2);
                        cards[idx].Margin = idx < 2 ? new Thickness(0, 0, 0, 8) : default;
                    }
                }
                else
                {
                    PreviewPaneVideoHost.ColumnDefinitions = new ColumnDefinitions("*");
                    PreviewPaneVideoHost.RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto");
                    for (int idx = 0; idx < cards.Length; idx++)
                    {
                        Grid.SetRow(cards[idx], idx);
                        Grid.SetColumn(cards[idx], 0);
                        cards[idx].Margin = idx < cards.Length - 1 ? new Thickness(0, 0, 0, 10) : default;
                    }
                }
            }

            var surfaceBrush = AppDialogs.ResolveThemeBrush("SeSurface", this);
            var borderBrush = AppDialogs.ResolveThemeBrush("SeBorder", this);
            var mutedBrush = AppDialogs.ResolveThemeBrush("SeMuted", this);
            var badgeBg = new SolidColorBrush(Color.Parse("#CC0B1018"));
            var badgeFg = new SolidColorBrush(Color.Parse("#F1F5F9"));

            PreviewPanePlaceholder.IsVisible = false;
            PreviewPaneImage.IsVisible = false;
            PreviewPaneTextScroll.IsVisible = false;
            PreviewPaneFolderScroll.IsVisible = false;
            PreviewPaneVideoHost.Children.Clear();

            for (int i = 0; i < percents.Length; i++)
            {
                int pct = percents[i];
                var status = new TextBlock
                {
                    Text = $"Capturing {pct}%…",
                    FontSize = 11.2,
                    Foreground = mutedBrush,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var img = new Image
                {
                    IsVisible = false,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var badgeText = new TextBlock
                {
                    Text = $"{pct}%",
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 10.5,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = badgeFg
                };
                var badge = new Border
                {
                    Background = badgeBg,
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 2),
                    Margin = new Thickness(0, 0, 7, 7),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Child = badgeText
                };

                var cardGrid = new Grid { MinHeight = 132 };
                cardGrid.Children.Add(status);
                cardGrid.Children.Add(img);
                cardGrid.Children.Add(badge);

                var card = new Border
                {
                    Background = surfaceBrush,
                    BorderBrush = borderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(7),
                    ClipToBounds = true,
                    Child = cardGrid
                };

                cards[i] = card;
                cardImages[i] = img;
                cardStatuses[i] = status;
                cardBadges[i] = badgeText;
                _previewPaneVideoImages.Add(img);
                PreviewPaneVideoHost.Children.Add(card);
            }

            ApplyVideoGridLayout(twoColumns: false);
            PreviewPaneStageBorder.IsVisible = true;
            PreviewPaneVideoScroll.IsVisible = true;
            long modTicks = entry.ModifiedUtcTicks;
            var baseMeta = meta.ToList();

            _ = Task.Run(async () =>
            {
                // Show any already-cached frames from local disk cache immediately before running ffprobe over SMB/disk.
                bool[] alreadyCached = new bool[percents.Length];
                if (_videoPreview.TryGetCachedFourFrames(fullPath, modTicks, out byte[][] cachedFour))
                {
                    var decoded = new Bitmap?[percents.Length];
                    for (int i = 0; i < percents.Length && i < cachedFour.Length; i++)
                    {
                        alreadyCached[i] = true;
                        try
                        {
                            using var ms = new MemoryStream(cachedFour[i], writable: false);
                            decoded[i] = new Bitmap(ms);
                        }
                        catch { alreadyCached[i] = false; }
                    }
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (ct.IsCancellationRequested || !_previewPaneOpen)
                        {
                            for (int i = 0; i < decoded.Length; i++) decoded[i]?.Dispose();
                            return;
                        }
                        for (int i = 0; i < decoded.Length; i++)
                        {
                            if (decoded[i] is { } bmp)
                            {
                                _previewPaneVideoBitmaps.Add(bmp);
                                cardImages[i].Source = bmp;
                                cardImages[i].IsVisible = true;
                                cardStatuses[i].IsVisible = false;
                            }
                        }
                    });
                }

                var probed = await _videoPreview.ProbeMetadataAsync(fullPath, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) return;

                double duration = probed?.DurationSeconds ?? 0;
                var timestamps = SharpExplorer.Core.Cache.VideoPreviewHelper.ComputeSampleTimestamps(duration, percents);

                Dispatcher.UIThread.Post(() =>
                {
                    if (ct.IsCancellationRequested || !_previewPaneOpen) return;
                    if (probed is { } vm)
                    {
                        var enriched = new List<(string, string, bool)>(baseMeta.Count + 2);
                        if (vm.DurationSeconds > 0)
                            enriched.Add(("Duration", SharpExplorer.Core.Cache.VideoPreviewHelper.FormatTimestamp(vm.DurationSeconds), true));
                        if (vm.Width > 0 && vm.Height > 0)
                        {
                            string vidDesc = string.IsNullOrEmpty(vm.Codec)
                                ? $"{vm.Width}×{vm.Height}"
                                : $"{vm.Width}×{vm.Height} · {vm.Codec.ToUpperInvariant()}";
                            enriched.Add(("Video", vidDesc, true));
                        }
                        enriched.AddRange(baseMeta);
                        SetPreviewPaneMeta(enriched);
                        if (vm.Height > vm.Width && !isTwoCol)
                        {
                            isTwoCol = true;
                            ApplyVideoGridLayout(twoColumns: true);
                        }
                    }

                    if (duration > 0)
                    {
                        for (int i = 0; i < percents.Length; i++)
                        {
                            string ts = SharpExplorer.Core.Cache.VideoPreviewHelper.FormatTimestamp(timestamps[i]);
                            cardBadges[i].Text = $"{percents[i]}% · {ts}";
                            if (cardStatuses[i].IsVisible && !cardImages[i].IsVisible)
                                cardStatuses[i].Text = $"Capturing {percents[i]}% · {ts}…";
                        }
                    }
                });

                var frameTasks = new Task[percents.Length];
                for (int i = 0; i < percents.Length; i++)
                {
                    if (alreadyCached[i])
                    {
                        frameTasks[i] = Task.CompletedTask;
                        continue;
                    }
                    int slot = i;
                    int pct = percents[slot];
                    double tsSec = timestamps[slot];
                    frameTasks[slot] = Task.Run(async () =>
                    {
                        byte[]? jpeg = await _videoPreview.ExtractFrameJpegAsync(fullPath, modTicks, pct, tsSec, ct).ConfigureAwait(false);
                        if (ct.IsCancellationRequested) return;

                        Bitmap? bmp = null;
                        if (jpeg is { Length: > 0 })
                        {
                            try
                            {
                                using var ms = new MemoryStream(jpeg, writable: false);
                                bmp = new Bitmap(ms);
                            }
                            catch
                            {
                                bmp = null;
                            }
                        }

                        if (ct.IsCancellationRequested)
                        {
                            bmp?.Dispose();
                            return;
                        }

                        Dispatcher.UIThread.Post(() =>
                        {
                            if (ct.IsCancellationRequested || !_previewPaneOpen)
                            {
                                bmp?.Dispose();
                                return;
                            }

                            if (bmp is not null)
                            {
                                _previewPaneVideoBitmaps.Add(bmp);
                                if (bmp.PixelSize.Height > bmp.PixelSize.Width && !isTwoCol)
                                {
                                    isTwoCol = true;
                                    ApplyVideoGridLayout(twoColumns: true);
                                }
                                cardImages[slot].Source = bmp;
                                cardImages[slot].IsVisible = true;
                                cardStatuses[slot].IsVisible = false;
                            }
                            else
                            {
                                cardStatuses[slot].Text = "Frame unavailable";
                            }
                        });
                    }, ct);
                }

                await Task.WhenAll(frameTasks).ConfigureAwait(false);
            }, ct);
            return;
        }

        // Lazy preview plugin host (zero startup cost: manifests & handlers load only when previewing a matching extension)
        _previewPlugins ??= new PreviewPluginHost(_videoPreview);
        if (_previewPlugins.FindPlugin(ext, _settings.DisabledPreviewPlugins) is { } plugin)
        {
            long modTicks = entry.ModifiedUtcTicks;
            var baseMeta = meta.ToList();
            baseMeta.Add(("Preview", plugin.Id, true));

            _ = Task.Run(async () =>
            {
                var pRes = await plugin.LoadAsync(fullPath, ext, modTicks, pageNumber: 1, maxWidthPx: 960, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || pRes is null) return;

                Bitmap? pBmp = null;
                if (pRes.ImageBytes is { Length: > 0 })
                {
                    try
                    {
                        using var ms = new MemoryStream(pRes.ImageBytes, writable: false);
                        pBmp = new Bitmap(ms);
                    }
                    catch
                    {
                        pBmp = null;
                    }
                }

                if (ct.IsCancellationRequested)
                {
                    pBmp?.Dispose();
                    return;
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (ct.IsCancellationRequested || !_previewPaneOpen)
                    {
                        pBmp?.Dispose();
                        return;
                    }

                    if (!string.IsNullOrEmpty(pRes.IconData))
                        PreviewPaneIcon.Data = Geometry.Parse(pRes.IconData);
                    if (!string.IsNullOrEmpty(pRes.IconColorHex))
                        PreviewPaneIcon.Stroke = new SolidColorBrush(Color.Parse(pRes.IconColorHex));

                    var enriched = new List<(string, string, bool)>(pRes.ExtraMeta.Count + baseMeta.Count + 1);
                    if (pRes.PageCount > 1)
                        enriched.Add(("Pages", pRes.PageCount.ToString(System.Globalization.CultureInfo.InvariantCulture), true));
                    enriched.AddRange(pRes.ExtraMeta);
                    enriched.AddRange(baseMeta);
                    SetPreviewPaneMeta(enriched);

                    if (pBmp is not null && pRes.PageCount > 1)
                    {
                        DisposePreviewPaneBitmap();
                        int totalPages = pRes.PageCount;
                        double aspect = pBmp.PixelSize.Width > 0
                            ? pBmp.PixelSize.Height / (double)pBmp.PixelSize.Width
                            : 1.414;
                        double stageW = Math.Max(220, PreviewPaneStageBorder.Bounds.Width - 36);
                        double slotH = Math.Clamp(Math.Round(stageW * aspect), 220, 720);
                        const double PageSpacing = 10;
                        const int MaxCachedPages = 12;

                        var mutedBrush = AppDialogs.ResolveThemeBrushForDark("SeMuted", _isDark);
                        var surface2Brush = AppDialogs.ResolveThemeBrushForDark("SeSurface2", _isDark);
                        var borderBrush = AppDialogs.ResolveThemeBrushForDark("SeBorder", _isDark);

                        var slots = new Border[totalPages];
                        var slotImages = new Image?[totalPages];
                        var loadedBitmaps = new Dictionary<int, Bitmap>();
                        var loadingPages = new HashSet<int>();
                        var renderLock = new SemaphoreSlim(1, 1);

                        Border CreatePagePlaceholder(int pageNum) => new()
                        {
                            Height = slotH,
                            Background = surface2Brush,
                            BorderBrush = borderBrush,
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(4),
                            Child = new TextBlock
                            {
                                Text = $"Page {pageNum}",
                                FontSize = 11.5,
                                Foreground = mutedBrush,
                                HorizontalAlignment = HorizontalAlignment.Center,
                                VerticalAlignment = VerticalAlignment.Center
                            }
                        };

                        void AttachBitmapToSlot(int pageNum, Bitmap bmp)
                        {
                            int idx = pageNum - 1;
                            if (idx < 0 || idx >= slots.Length) return;
                            double renderScale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
                            if (renderScale <= 0) renderScale = 1.0;
                            var img = new Image
                            {
                                Source = bmp,
                                Stretch = Stretch.Uniform,
                                StretchDirection = StretchDirection.DownOnly,
                                MaxWidth = bmp.PixelSize.Width / renderScale,
                                HorizontalAlignment = HorizontalAlignment.Center
                            };
                            slotImages[idx] = img;
                            slots[idx].Height = double.NaN;
                            slots[idx].MinHeight = 120;
                            slots[idx].Background = Brushes.White;
                            slots[idx].Child = img;
                            loadedBitmaps[pageNum] = bmp;
                            _previewPdfPageBitmaps.Add(bmp);
                        }

                        var host = new StackPanel { Spacing = PageSpacing };
                        for (int p = 1; p <= totalPages; p++)
                        {
                            var b = CreatePagePlaceholder(p);
                            slots[p - 1] = b;
                            host.Children.Add(b);
                        }
                        AttachBitmapToSlot(1, pBmp);

                        void EvictDistantPages(int centerPage)
                        {
                            while (loadedBitmaps.Count > MaxCachedPages)
                            {
                                int farthest = -1;
                                int maxDist = -1;
                                foreach (var kv in loadedBitmaps)
                                {
                                    int dist = Math.Abs(kv.Key - centerPage);
                                    if (dist > maxDist)
                                    {
                                        maxDist = dist;
                                        farthest = kv.Key;
                                    }
                                }
                                if (farthest < 1 || maxDist <= 2) break;
                                if (loadedBitmaps.Remove(farthest, out var oldBmp))
                                {
                                    int idx = farthest - 1;
                                    if (slotImages[idx] is { } oldImg)
                                    {
                                        oldImg.Source = null;
                                        slotImages[idx] = null;
                                    }
                                    slots[idx].Height = slotH;
                                    slots[idx].Background = surface2Brush;
                                    slots[idx].Child = new TextBlock
                                    {
                                        Text = $"Page {farthest}",
                                        FontSize = 11.5,
                                        Foreground = mutedBrush,
                                        HorizontalAlignment = HorizontalAlignment.Center,
                                        VerticalAlignment = VerticalAlignment.Center
                                    };
                                    _previewPdfPageBitmaps.Remove(oldBmp);
                                    oldBmp.Dispose();
                                }
                            }
                        }

                        void RequestPageRender(int pageNum)
                        {
                            if (pageNum < 1 || pageNum > totalPages || ct.IsCancellationRequested) return;
                            if (loadedBitmaps.ContainsKey(pageNum) || !loadingPages.Add(pageNum)) return;

                            int idx = pageNum - 1;
                            if (slots[idx].Child is TextBlock tb)
                                tb.Text = $"Loading page {pageNum}…";

                            _ = Task.Run(async () =>
                            {
                                bool entered = false;
                                try
                                {
                                    await renderLock.WaitAsync(ct).ConfigureAwait(false);
                                    entered = true;
                                    if (ct.IsCancellationRequested) return;

                                    var pageRes = await plugin.LoadAsync(fullPath, ext, modTicks, pageNumber: pageNum, maxWidthPx: 960, ct).ConfigureAwait(false);
                                    if (ct.IsCancellationRequested || pageRes?.ImageBytes is not { Length: > 0 } bytes) return;

                                    using var ms = new MemoryStream(bytes, writable: false);
                                    var pageBmp = new Bitmap(ms);

                                    Dispatcher.UIThread.Post(() =>
                                    {
                                        loadingPages.Remove(pageNum);
                                        if (ct.IsCancellationRequested || !_previewPaneOpen)
                                        {
                                            pageBmp.Dispose();
                                            return;
                                        }
                                        AttachBitmapToSlot(pageNum, pageBmp);
                                        int cur = EstimateCurrentPage();
                                        EvictDistantPages(cur);
                                    });
                                }
                                catch
                                {
                                    Dispatcher.UIThread.Post(() => loadingPages.Remove(pageNum));
                                }
                                finally
                                {
                                    if (entered) renderLock.Release();
                                }
                            }, ct);
                        }

                        int EstimateCurrentPage()
                        {
                            double offsetY = PreviewPaneFolderScroll.Offset.Y;
                            double stride = Math.Max(120, (slots[0].Bounds.Height > 40 ? slots[0].Bounds.Height : slotH) + PageSpacing);
                            return Math.Clamp((int)Math.Floor((offsetY + stride * 0.35) / stride) + 1, 1, totalPages);
                        }

                        void EnsureVisiblePagesLoaded()
                        {
                            if (ct.IsCancellationRequested || !_previewPaneOpen) return;
                            double offsetY = PreviewPaneFolderScroll.Offset.Y;
                            double viewH = Math.Max(200, PreviewPaneFolderScroll.Viewport.Height);
                            double stride = Math.Max(120, (slots[0].Bounds.Height > 40 ? slots[0].Bounds.Height : slotH) + PageSpacing);

                            int firstVis = Math.Clamp((int)Math.Floor(offsetY / stride) + 1, 1, totalPages);
                            int lastVis = Math.Clamp((int)Math.Ceiling((offsetY + viewH) / stride), firstVis, totalPages);
                            PreviewPdfPageIndicator.Text = $"Page {firstVis} / {totalPages}";

                            int loadStart = Math.Max(1, firstVis - 1);
                            int loadEnd = Math.Min(totalPages, lastVis + 1);
                            for (int p = loadStart; p <= loadEnd; p++)
                                RequestPageRender(p);
                        }

                        _pdfScrollHandler = (_, _) => EnsureVisiblePagesLoaded();
                        PreviewPaneFolderScroll.ScrollChanged += _pdfScrollHandler;

                        _pdfGotoHandler = targetPage =>
                        {
                            int clamped = Math.Clamp(targetPage, 1, totalPages);
                            double stride = Math.Max(120, (slots[0].Bounds.Height > 40 ? slots[0].Bounds.Height : slotH) + PageSpacing);
                            double targetY = (clamped - 1) * stride;
                            PreviewPaneFolderScroll.Offset = new Vector(0, targetY);
                            PreviewPdfPageIndicator.Text = $"Page {clamped} / {totalPages}";
                            PreviewPdfGotoBox.Text = clamped.ToString(System.Globalization.CultureInfo.InvariantCulture);
                            RequestPageRender(clamped);
                            if (clamped + 1 <= totalPages) RequestPageRender(clamped + 1);
                            if (clamped - 1 >= 1) RequestPageRender(clamped - 1);
                        };

                        PreviewPdfPageIndicator.Text = $"Page 1 / {totalPages}";
                        PreviewPdfGotoBox.Text = "";
                        PreviewPdfGotoPanel.IsVisible = totalPages >= 3;
                        PreviewPdfToolbar.IsVisible = true;

                        PreviewPaneFolderInfoHost.Children.Clear();
                        PreviewPaneFolderInfoHost.Children.Add(host);
                        PreviewPaneFolderScroll.Offset = new Vector(0, 0);
                        PreviewPanePlaceholder.IsVisible = false;
                        PreviewPaneImage.IsVisible = false;
                        PreviewPaneTextScroll.IsVisible = false;
                        PreviewPaneVideoScroll.IsVisible = false;
                        PreviewPaneStageBorder.VerticalAlignment = VerticalAlignment.Stretch;
                        PreviewPaneStageBorder.IsVisible = true;
                        PreviewPaneFolderScroll.IsVisible = true;

                        // Kick off initial lookahead (page 2) right after layout
                        Dispatcher.UIThread.Post(EnsureVisiblePagesLoaded, DispatcherPriority.Background);
                    }
                    else if (pBmp is not null)
                    {
                        DisposePreviewPaneBitmap();
                        _previewPaneBitmap = pBmp;
                        SetPreviewPaneImageSource(pBmp);
                        PreviewPanePlaceholder.IsVisible = false;
                        PreviewPaneTextScroll.IsVisible = false;
                        PreviewPaneVideoScroll.IsVisible = false;
                        PreviewPaneFolderScroll.IsVisible = false;
                        PreviewPaneStageBorder.IsVisible = true;
                        PreviewPaneImage.IsVisible = true;
                    }
                    else if (!string.IsNullOrEmpty(pRes.Text))
                    {
                        DisposePreviewPaneBitmap();
                        PreviewPaneImage.IsVisible = false;
                        PreviewPanePlaceholder.IsVisible = false;
                        PreviewPaneVideoScroll.IsVisible = false;
                        PreviewPaneFolderScroll.IsVisible = false;
                        ApplyPreviewTextFormatting(PreviewPaneText, PreviewPaneTextScroll, pRes.PreserveFormatting, defaultFontSize: 11.5);
                        PreviewPaneText.Text = pRes.Text;
                        PreviewPaneStageBorder.IsVisible = true;
                        PreviewPaneTextScroll.IsVisible = true;
                    }
                    else
                    {
                        PreviewPaneImage.IsVisible = false;
                        PreviewPaneTextScroll.IsVisible = false;
                        PreviewPanePlaceholder.Text = pRes.FallbackMessage ?? "Preview unavailable.";
                        PreviewPaneStageBorder.IsVisible = true;
                        PreviewPanePlaceholder.IsVisible = true;
                    }
                });
            }, ct);
            return;
        }

        // Text / code preview (up to 16 KB if no NUL bytes in first 2 KB), else binary fallback
        _ = Task.Run(() =>
        {
            string? text = null;
            string? fallback = null;
            try
            {
                if (!File.Exists(fullPath))
                {
                    fallback = "File not available on disk.";
                }
                else
                {
                    using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    const int maxBytes = 24 * 1024;
                    byte[] buf = new byte[Math.Min(maxBytes, (int)Math.Min(fs.Length, maxBytes))];
                    int read = fs.Read(buf, 0, buf.Length);
                    int probeLen = Math.Min(read, 2048);
                    bool hasNul = false;
                    for (int i = 0; i < probeLen; i++)
                    {
                        if (buf[i] == 0) { hasNul = true; break; }
                    }
                    if (hasNul)
                    {
                        fallback = "Binary file — press Enter to open with default app.";
                    }
                    else
                    {
                        text = System.Text.Encoding.UTF8.GetString(buf, 0, read);
                        if (fs.Length > maxBytes)
                            text += $"{Environment.NewLine}{Environment.NewLine}… (truncated at 24 KB)";
                    }
                }
            }
            catch (Exception ex)
            {
                fallback = $"Preview unavailable: {ex.Message}";
            }

            if (ct.IsCancellationRequested) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (ct.IsCancellationRequested || !_previewPaneOpen) return;
                if (text is not null)
                {
                    DisposePreviewPaneBitmap();
                    PreviewPaneImage.IsVisible = false;
                    PreviewPanePlaceholder.IsVisible = false;
                    ApplyPreviewTextFormatting(PreviewPaneText, PreviewPaneTextScroll, preserveFormatting: false, defaultFontSize: 11.5);
                    PreviewPaneText.Text = text;
                    PreviewPaneStageBorder.IsVisible = true;
                    PreviewPaneTextScroll.IsVisible = true;
                }
                else
                {
                    PreviewPaneImage.IsVisible = false;
                    PreviewPaneTextScroll.IsVisible = false;
                    PreviewPanePlaceholder.Text = fallback ?? "Preview unavailable.";
                    PreviewPaneStageBorder.IsVisible = true;
                    PreviewPanePlaceholder.IsVisible = true;
                }
            });
        }, ct);
    }

    private void StopIntegratedSizeScan()
    {
        DetachActiveSizeView();
        lock (_sizeNodeCache)
        {
            foreach (var kv in _activeSizeScans)
            {
                try { kv.Value.Cts.Cancel(); kv.Value.Cts.Dispose(); } catch { }
            }
            _activeSizeScans.Clear();
        }
        RenderTabs();
    }

    private static string NormalizeSizeCacheKey(string path) => path.Replace('/', '\\').TrimEnd('\\');

    private void CacheFolderSizeTree(FolderSizeNode root)
    {
        const int maxCacheEntries = 25_000;
        var entries = new List<(string Key, FolderSizeNode Node)>();
        var stack = new Stack<FolderSizeNode>();
        stack.Push(root);
        while (stack.Count > 0 && entries.Count < maxCacheEntries)
        {
            var cur = stack.Pop();
            if (cur.IsFile || cur.IsFilesGroup || string.IsNullOrWhiteSpace(cur.FullPath))
                continue;
            entries.Add((NormalizeSizeCacheKey(cur.FullPath), cur));
            var children = cur.GetChildrenSnapshot();
            for (int i = 0; i < children.Count; i++)
            {
                var c = children[i];
                if (!c.IsFile && !c.IsFilesGroup)
                    stack.Push(c);
            }
        }

        if (entries.Count == 0) return;
        lock (_sizeNodeCache)
        {
            if (_sizeNodeCache.Count + entries.Count > maxCacheEntries)
                _sizeNodeCache.Clear();
            for (int i = 0; i < entries.Count; i++)
                _sizeNodeCache[entries[i].Key] = entries[i].Node;
        }
    }

    private void ApplyCachedFolderSizeNode(FolderSizeNode cached)
    {
        var overlayMap = new Dictionary<string, FolderSizeOverlay>(StringComparer.OrdinalIgnoreCase);
        var sizeMap = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var children = cached.GetChildrenSnapshot();
        for (int i = 0; i < children.Count; i++)
        {
            var c = children[i];
            if (c.IsFilesGroup || c.IsFile) continue;
            overlayMap[c.Name] = new FolderSizeOverlay(c.LogicalBytes, c.AllocatedBytes, IsScanning: false, c.AccessDenied);
            sizeMap[c.Name] = c.LogicalBytes;
        }

        ActiveTab.Catalog.ApplyFolderSizes(sizeMap);
        ActiveTab.SortSpec.MixFoldersWhenSortingBySize = _settings.ShowFolderSizeColumns;
        if (ActiveTab.SortSpec.Primary.Key is SortKey.Size or SortKey.Allocated or SortKey.Percent)
        {
            ActiveTab.Catalog.Sort(ActiveTab.SortSpec);
            ActiveTab.Catalog.ApplyFilter(ActiveTab.Filter, recompile: false);
        }

        long totalBytes = cached.LogicalBytes;
        Canvas.SetFolderSizes(overlayMap, totalBytes);
        Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
        StatusMessage.Text = $"Folder sizes (cached): {DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, totalBytes))}  ·  {cached.FileCount:N0} files";
    }

    private void InvalidateSizeCacheForPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        lock (_sizeNodeCache)
        {
            string? cur = path;
            while (!string.IsNullOrWhiteSpace(cur))
            {
                string key = NormalizeSizeCacheKey(cur);
                _sizeNodeCache.Remove(key);
                if (_activeSizeScans.Remove(key, out var active))
                {
                    try { active.Cts.Cancel(); active.Cts.Dispose(); } catch { }
                    if (ReferenceEquals(_sizeScanRoot, active.Root))
                    {
                        _sizeScanTimer?.Stop();
                        _sizeScanRoot = null;
                        _sizeScanCts = null;
                        _sizeScanPath = "";
                    }
                }
                string? parent = null;
                try { parent = Path.GetDirectoryName(cur.TrimEnd('\\', '/')); } catch { }
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, cur, StringComparison.OrdinalIgnoreCase))
                    break;
                cur = parent;
            }
        }
    }

    private void InvalidateSizeCacheForPaths(IEnumerable<string> paths)
    {
        foreach (var p in paths)
            InvalidateSizeCacheForPath(p);
    }

    private void ScheduleWatcherSizeRescan(string directoryPath)
    {
        _watcherSizeRescanPath = directoryPath;
        _watcherSizeRescanTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        _watcherSizeRescanTimer.Tick -= OnWatcherSizeRescanTick;
        _watcherSizeRescanTimer.Tick += OnWatcherSizeRescanTick;
        _watcherSizeRescanTimer.Stop();
        _watcherSizeRescanTimer.Start();
    }

    private void OnWatcherSizeRescanTick(object? sender, EventArgs e)
    {
        _watcherSizeRescanTimer?.Stop();
        if (!_settings.ShowFolderSizeColumns || _demoMode) return;
        string path = _watcherSizeRescanPath;
        if (!string.IsNullOrWhiteSpace(path) && string.Equals(ActiveTab.Path, path, StringComparison.OrdinalIgnoreCase))
            StartIntegratedSizeScan(path);
    }

    private void DetachActiveSizeView()
    {
        _sizeScanTimer?.Stop();
        _sizeScanRoot = null;
        _sizeScanCts = null;
        _sizeScanPath = "";
    }

    private void StartIntegratedSizeScan(string dirPath)
    {
        // Detach the UI timer from the previously viewed tab WITHOUT cancelling its background scan,
        // so opening a new tab or switching tabs never resets in-flight folder size calculations.
        DetachActiveSizeView();
        if (!_settings.ShowFolderSizeColumns || _demoMode || string.IsNullOrWhiteSpace(dirPath))
        {
            Canvas.SetFolderSizes(null, 0);
            return;
        }

        string key = NormalizeSizeCacheKey(dirPath);
        lock (_sizeNodeCache)
        {
            if (_sizeNodeCache.TryGetValue(key, out var cached) && !cached.IsScanning)
            {
                ApplyCachedFolderSizeNode(cached);
                return;
            }

            if (_activeSizeScans.TryGetValue(key, out var existing) && !existing.Cts.IsCancellationRequested)
            {
                _sizeScanRoot = existing.Root;
                _sizeScanPath = dirPath;
                _sizeScanCts = existing.Cts;
                PushIntegratedSizeSnapshot(isFinal: false);
                _sizeScanTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
                _sizeScanTimer.Tick -= OnSizeScanTick;
                _sizeScanTimer.Tick += OnSizeScanTick;
                _sizeScanTimer.Start();
                return;
            }
        }

        var root = FolderSizeScanner.CreateRoot(dirPath);
        var cts = new CancellationTokenSource();
        var sw = Stopwatch.StartNew();
        _sizeScanRoot = root;
        _sizeScanPath = dirPath;
        _sizeScanCts = cts;
        _sizeScanSw.Restart();
        var ct = cts.Token;
        lock (_sizeNodeCache)
            _activeSizeScans[key] = (root, cts, sw);
        RenderTabs();

        // Seed instant hourglass overlays for every visible folder so feedback is immediate
        var seed = new Dictionary<string, FolderSizeOverlay>(StringComparer.OrdinalIgnoreCase);
        long directFileBytes = 0;
        for (int i = 0; i < ActiveTab.Catalog.TotalCount; i++)
        {
            ref readonly var e = ref ActiveTab.Catalog.GetEntry(i);
            if (e.IsDirectory)
                seed[ActiveTab.Catalog.GetNameString(in e)] = new FolderSizeOverlay(0, 0, IsScanning: true, AccessDenied: false);
            else
                directFileBytes += Math.Max(0, e.Size);
        }
        Canvas.SetFolderSizes(seed, directFileBytes);
        StatusMessage.Text = "Analyzing folder sizes…";

        _sizeScanTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _sizeScanTimer.Tick -= OnSizeScanTick;
        _sizeScanTimer.Tick += OnSizeScanTick;
        _sizeScanTimer.Start();

        _ = Task.Run(async () =>
        {
            try
            {
                await FolderSizeScanner.ScanAsync(root, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) return;
                sw.Stop();
                CacheFolderSizeTree(root);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    if (ReferenceEquals(_sizeScanRoot, root))
                    {
                        _sizeScanTimer?.Stop();
                        _sizeScanSw.Stop();
                        PushIntegratedSizeSnapshot(isFinal: true);
                    }
                });
            }
            finally
            {
                bool removed = false;
                lock (_sizeNodeCache)
                {
                    if (_activeSizeScans.TryGetValue(key, out var cur) && ReferenceEquals(cur.Root, root))
                    {
                        _activeSizeScans.Remove(key);
                        removed = true;
                    }
                }
                if (removed)
                    Dispatcher.UIThread.Post(RenderTabs);
            }
        });
    }

    private void OnSizeScanTick(object? sender, EventArgs e) => PushIntegratedSizeSnapshot(isFinal: false);

    private void PushIntegratedSizeSnapshot(bool isFinal)
    {
        var root = _sizeScanRoot;
        if (root is null || !string.Equals(ActiveTab.Path, _sizeScanPath, StringComparison.OrdinalIgnoreCase))
            return;

        var overlayMap = new Dictionary<string, FolderSizeOverlay>(StringComparer.OrdinalIgnoreCase);
        var sizeMap = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var children = root.GetChildrenSnapshot();
        for (int i = 0; i < children.Count; i++)
        {
            var c = children[i];
            if (c.IsFilesGroup || c.IsFile) continue;
            overlayMap[c.Name] = new FolderSizeOverlay(c.LogicalBytes, c.AllocatedBytes, !isFinal && c.IsScanning, c.AccessDenied);
            sizeMap[c.Name] = c.LogicalBytes;
        }

        for (int i = 0; i < ActiveTab.Catalog.TotalCount; i++)
        {
            ref readonly var e = ref ActiveTab.Catalog.GetEntry(i);
            if (!e.IsDirectory) continue;
            string name = ActiveTab.Catalog.GetNameString(in e);
            if (!overlayMap.ContainsKey(name))
                overlayMap[name] = new FolderSizeOverlay(0, 0, !isFinal, AccessDenied: false);
        }

        ActiveTab.Catalog.ApplyFolderSizes(sizeMap);
        ActiveTab.SortSpec.MixFoldersWhenSortingBySize = _settings.ShowFolderSizeColumns;
        if (ActiveTab.SortSpec.Primary.Key is SortKey.Size or SortKey.Allocated or SortKey.Percent)
        {
            ActiveTab.Catalog.Sort(ActiveTab.SortSpec);
            ActiveTab.Catalog.ApplyFilter(ActiveTab.Filter, recompile: false);
        }

        long totalBytes = root.LogicalBytes;
        Canvas.SetFolderSizes(overlayMap, totalBytes);
        Canvas.Bind(ActiveTab.Catalog, ActiveTab.SortSpec, _queue.GetPendingMarkersForFolder(ActiveTab.Path));
        UpdateStatusBar();

        if (isFinal)
            CacheFolderSizeTree(root);

        StatusMessage.Text = isFinal
            ? $"Folder sizes: {DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, totalBytes))}  ·  {root.FileCount:N0} files  ·  {_sizeScanSw.Elapsed.TotalSeconds:0.0} s"
            : $"Analyzing folder sizes…  ·  {root.FileCount:N0} files  ·  {root.FolderCount:N0} folders";
    }

    private void StopSecondaryIntegratedSizeScan()
    {
        _secondarySizeScanTimer?.Stop();
        _secondarySizeScanCts?.Cancel();
        _secondarySizeScanCts?.Dispose();
        _secondarySizeScanCts = null;
        _secondarySizeScanRoot = null;
        _secondarySizeScanPath = "";
    }

    private void ApplyCachedSecondaryFolderSizeNode(FolderSizeNode cached)
    {
        var overlayMap = new Dictionary<string, FolderSizeOverlay>(StringComparer.OrdinalIgnoreCase);
        var sizeMap = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var children = cached.GetChildrenSnapshot();
        for (int i = 0; i < children.Count; i++)
        {
            var c = children[i];
            if (c.IsFilesGroup || c.IsFile) continue;
            overlayMap[c.Name] = new FolderSizeOverlay(c.LogicalBytes, c.AllocatedBytes, IsScanning: false, c.AccessDenied);
            sizeMap[c.Name] = c.LogicalBytes;
        }

        _secondaryTab.Catalog.ApplyFolderSizes(sizeMap);
        _secondaryTab.SortSpec.MixFoldersWhenSortingBySize = _settings.ShowFolderSizeColumns;
        if (_secondaryTab.SortSpec.Primary.Key is SortKey.Size or SortKey.Allocated or SortKey.Percent)
        {
            _secondaryTab.Catalog.Sort(_secondaryTab.SortSpec);
            _secondaryTab.Catalog.ApplyFilter(_secondaryTab.Filter, recompile: false);
        }

        long totalBytes = cached.LogicalBytes;
        SecondaryCanvas.SetFolderSizes(overlayMap, totalBytes);
        SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec, _queue.GetPendingMarkersForFolder(_secondaryTab.Path));
        if (_secondaryActive)
            StatusMessage.Text = $"Folder sizes (cached): {DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, totalBytes))}  ·  {cached.FileCount:N0} files";
    }

    private void StartSecondaryIntegratedSizeScan(string dirPath)
    {
        StopSecondaryIntegratedSizeScan();
        if (!_dualPaneOpen || !_settings.ShowFolderSizeColumns || _demoMode || string.IsNullOrWhiteSpace(dirPath))
        {
            SecondaryCanvas.SetFolderSizes(null, 0);
            return;
        }

        lock (_sizeNodeCache)
        {
            if (_sizeNodeCache.TryGetValue(NormalizeSizeCacheKey(dirPath), out var cached) && !cached.IsScanning)
            {
                ApplyCachedSecondaryFolderSizeNode(cached);
                return;
            }
        }

        var root = FolderSizeScanner.CreateRoot(dirPath);
        _secondarySizeScanRoot = root;
        _secondarySizeScanPath = dirPath;
        _secondarySizeScanCts = new CancellationTokenSource();
        var ct = _secondarySizeScanCts.Token;
        _secondarySizeScanSw.Restart();

        var seed = new Dictionary<string, FolderSizeOverlay>(StringComparer.OrdinalIgnoreCase);
        long directFileBytes = 0;
        for (int i = 0; i < _secondaryTab.Catalog.TotalCount; i++)
        {
            ref readonly var e = ref _secondaryTab.Catalog.GetEntry(i);
            if (e.IsDirectory)
                seed[_secondaryTab.Catalog.GetNameString(in e)] = new FolderSizeOverlay(0, 0, IsScanning: true, AccessDenied: false);
            else
                directFileBytes += Math.Max(0, e.Size);
        }
        SecondaryCanvas.SetFolderSizes(seed, directFileBytes);
        if (_secondaryActive)
            StatusMessage.Text = "Analyzing folder sizes…";

        _secondarySizeScanTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _secondarySizeScanTimer.Tick -= OnSecondarySizeScanTick;
        _secondarySizeScanTimer.Tick += OnSecondarySizeScanTick;
        _secondarySizeScanTimer.Start();

        _ = Task.Run(async () =>
        {
            await FolderSizeScanner.ScanAsync(root, ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested || !ReferenceEquals(_secondarySizeScanRoot, root)) return;
                _secondarySizeScanTimer?.Stop();
                _secondarySizeScanSw.Stop();
                PushSecondaryIntegratedSizeSnapshot(isFinal: true);
            });
        });
    }

    private void OnSecondarySizeScanTick(object? sender, EventArgs e) => PushSecondaryIntegratedSizeSnapshot(isFinal: false);

    private void PushSecondaryIntegratedSizeSnapshot(bool isFinal)
    {
        var root = _secondarySizeScanRoot;
        if (root is null || !string.Equals(_secondaryTab.Path, _secondarySizeScanPath, StringComparison.OrdinalIgnoreCase))
            return;

        var overlayMap = new Dictionary<string, FolderSizeOverlay>(StringComparer.OrdinalIgnoreCase);
        var sizeMap = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var children = root.GetChildrenSnapshot();
        for (int i = 0; i < children.Count; i++)
        {
            var c = children[i];
            if (c.IsFilesGroup || c.IsFile) continue;
            overlayMap[c.Name] = new FolderSizeOverlay(c.LogicalBytes, c.AllocatedBytes, !isFinal && c.IsScanning, c.AccessDenied);
            sizeMap[c.Name] = c.LogicalBytes;
        }

        for (int i = 0; i < _secondaryTab.Catalog.TotalCount; i++)
        {
            ref readonly var e = ref _secondaryTab.Catalog.GetEntry(i);
            if (!e.IsDirectory) continue;
            string name = _secondaryTab.Catalog.GetNameString(in e);
            if (!overlayMap.ContainsKey(name))
                overlayMap[name] = new FolderSizeOverlay(0, 0, !isFinal, AccessDenied: false);
        }

        _secondaryTab.Catalog.ApplyFolderSizes(sizeMap);
        _secondaryTab.SortSpec.MixFoldersWhenSortingBySize = _settings.ShowFolderSizeColumns;
        if (_secondaryTab.SortSpec.Primary.Key is SortKey.Size or SortKey.Allocated or SortKey.Percent)
        {
            _secondaryTab.Catalog.Sort(_secondaryTab.SortSpec);
            _secondaryTab.Catalog.ApplyFilter(_secondaryTab.Filter, recompile: false);
        }

        long totalBytes = root.LogicalBytes;
        SecondaryCanvas.SetFolderSizes(overlayMap, totalBytes);
        SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec, _queue.GetPendingMarkersForFolder(_secondaryTab.Path));

        if (isFinal)
            CacheFolderSizeTree(root);

        if (_secondaryActive)
        {
            StatusMessage.Text = isFinal
                ? $"Folder sizes: {DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, totalBytes))}  ·  {root.FileCount:N0} files  ·  {_secondarySizeScanSw.Elapsed.TotalSeconds:0.0} s"
                : $"Analyzing folder sizes…  ·  {root.FileCount:N0} files  ·  {root.FolderCount:N0} folders";
        }
    }

    private void HideHoverDetails()
    {
        _hoverTimer?.Stop();
        _hoverPeekCts?.Cancel();
        _hoverPeekCts?.Dispose();
        _hoverPeekCts = null;
        _hoverItemIndex = -1;
        HoverDetailsPopup.IsVisible = false;
    }

    private void OnCanvasHoverChanged(FileCanvas canvas, TabState tab, int index, Point pt)
    {
        HideHoverDetails();
        if (index < 0 || index >= tab.Catalog.VisibleCount) return;
        if (SuggestPanel.IsVisible || QuickPreviewPanel.IsVisible || _activeContextMenu is not null)
            return;

        _hoverCanvas = canvas;
        _hoverTab = tab;
        _hoverItemIndex = index;
        _hoverPoint = pt;

        _hoverTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _hoverTimer.Tick -= OnHoverTimerTick;
        _hoverTimer.Tick += OnHoverTimerTick;
        _hoverTimer.Start();
    }

    private void OnHoverTimerTick(object? sender, EventArgs e)
    {
        _hoverTimer?.Stop();
        ShowHoverDetailsPopup();
    }

    private void ShowHoverDetailsPopup()
    {
        var canvas = _hoverCanvas;
        var tab = _hoverTab;
        int idx = _hoverItemIndex;
        if (canvas is null || tab is null || idx < 0 || idx >= tab.Catalog.VisibleCount) return;
        if (SuggestPanel.IsVisible || QuickPreviewPanel.IsVisible || _activeContextMenu is not null)
            return;

        ref readonly var entry = ref tab.Catalog.GetVisibleEntry(idx);
        string name = tab.Catalog.GetNameString(in entry);
        string fullPath = Path.Combine(tab.Path, name);
        string ext = entry.ExtensionId == 0 ? "" : tab.Catalog.Extensions.GetExtension(entry.ExtensionId);

        HoverTitle.Text = name;
        HoverSubtitle.Text = entry.IsDirectory
            ? "Folder"
            : (string.IsNullOrEmpty(ext) ? "File" : $"{ext.ToUpperInvariant()} File");
        HoverIcon.Data = Geometry.Parse(entry.IsDirectory ? LucideIcon.Folder : LucideIcon.File);
        HoverIcon.Stroke = new SolidColorBrush(Color.Parse(entry.IsDirectory
            ? (_isDark ? "#F5B942" : "#D98A16")
            : (_isDark ? "#7CA5D6" : "#4A6FA5")));
        HoverPathText.Text = fullPath;

        HoverRowsHost.Children.Clear();
        var mutedBrush = AppDialogs.ResolveThemeBrush("SeMuted", this);
        var textBrush = AppDialogs.ResolveThemeBrush("SeText", this);

        TextBlock AddDetailRow(string label, string value, bool mono = false)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("78,*") };
            row.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = mutedBrush, VerticalAlignment = VerticalAlignment.Center });
            var valBlock = new TextBlock
            {
                Text = value,
                FontSize = 11.2,
                FontFamily = mono ? new FontFamily("Consolas") : FontFamily.Default,
                Foreground = textBrush,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(valBlock, 1);
            row.Children.Add(valBlock);
            HoverRowsHost.Children.Add(row);
            return valBlock;
        }

        if (entry.IsDirectory)
        {
            if (canvas.TryGetFolderSizeOverlay(name, out var fs))
            {
                string sz = DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, fs.LogicalBytes));
                string al = DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, fs.AllocatedBytes));
                AddDetailRow("Size", fs.IsScanning ? $"{sz} (scanning…)" : (fs.AccessDenied ? "Access denied" : sz), mono: true);
                if (!fs.AccessDenied)
                    AddDetailRow("Allocated", al, mono: true);
            }
            else
            {
                var contentsVal = AddDetailRow("Contents", "Checking…");
                _hoverPeekCts?.Cancel();
                _hoverPeekCts?.Dispose();
                _hoverPeekCts = new CancellationTokenSource();
                var ct = _hoverPeekCts.Token;
                _ = Task.Run(() =>
                {
                    string summary;
                    try
                    {
                        int dirs = 0, files = 0;
                        foreach (var item in new DirectoryInfo(fullPath).EnumerateFileSystemInfos())
                        {
                            if (ct.IsCancellationRequested) return;
                            if ((item.Attributes & FileAttributes.Directory) != 0) dirs++;
                            else files++;
                            if (dirs + files > 200) break;
                        }
                        int total = dirs + files;
                        summary = total > 200
                            ? "200+ items"
                            : (total == 0 ? "Empty folder" : $"{total} item(s) ({dirs} folders, {files} files)");
                    }
                    catch (UnauthorizedAccessException)
                    {
                        summary = "Access denied";
                    }
                    catch
                    {
                        summary = "Unavailable";
                    }

                    if (!ct.IsCancellationRequested)
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (!ct.IsCancellationRequested && HoverDetailsPopup.IsVisible)
                                contentsVal.Text = summary;
                        });
                }, ct);
            }
        }
        else
        {
            ulong bytes = (ulong)Math.Max(0, entry.Size);
            ulong alloc = (ulong)Math.Max(0, FolderSizeNode.ComputeAllocatedBytes(entry.Size));
            AddDetailRow("Size", $"{DriveSpaceFormatter.FormatCompactBytes(bytes)} ({bytes:N0} B)", mono: true);
            AddDetailRow("Allocated", DriveSpaceFormatter.FormatCompactBytes(alloc), mono: true);
        }

        if (entry.ModifiedUtcTicks > 0)
            AddDetailRow("Modified", new DateTime(entry.ModifiedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm"), mono: true);
        if (entry.CreatedUtcTicks > 0)
            AddDetailRow("Created", new DateTime(entry.CreatedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm"), mono: true);

        var attrs = new List<string>(4);
        if (entry.IsHidden) attrs.Add("Hidden");
        if (entry.IsSystem) attrs.Add("System");
        if ((entry.Flags & EntryFlags.ReadOnly) != 0) attrs.Add("Read-only");
        if ((entry.Flags & EntryFlags.Symlink) != 0) attrs.Add("Symlink");
        if (attrs.Count > 0)
            AddDetailRow("Attributes", string.Join(", ", attrs));

        // Position beside pointer inside WorkspaceGrid with edge clamping
        var anchor = _hoverPoint.X > 0 || _hoverPoint.Y > 0 ? _hoverPoint : canvas.LastHoverPoint;
        var translated = canvas.TranslatePoint(anchor, WorkspaceGrid) ?? new Point(280, 120);
        double maxW = Math.Max(220, WorkspaceGrid.Bounds.Width);
        double maxH = Math.Max(160, WorkspaceGrid.Bounds.Height);
        HoverDetailsPopup.Margin = default;
        HoverDetailsPopup.IsVisible = true;
        HoverDetailsPopup.Measure(new Size(360, maxH));
        double popW = Math.Clamp(HoverDetailsPopup.DesiredSize.Width, 240, 360);
        double popH = Math.Clamp(HoverDetailsPopup.DesiredSize.Height, 120, Math.Max(120, maxH - 16));

        double left = translated.X + 16;
        if (left + popW > maxW - 8)
            left = translated.X - popW - 12;
        left = Math.Clamp(left, 8, Math.Max(8, maxW - popW - 8));

        double top = translated.Y + 18;
        if (top + popH > maxH - 8)
        {
            double aboveTop = translated.Y - popH - 12;
            top = aboveTop >= 8 ? aboveTop : Math.Max(8, maxH - popH - 8);
        }
        top = Math.Clamp(top, 8, Math.Max(8, maxH - popH - 8));

        HoverDetailsPopup.Margin = new Thickness(left, top, 0, 0);
    }

    private void OpenFolderSizeAnalyzer(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return;
        var win = new FolderSizeWindow(
            folderPath,
            _platform,
            _isDark,
            openInMainWindow: p => _ = NavigateToAsync(p, pushHistory: true),
            openInNewTab: p => AddTab(p, navigate: true));
        win.Show(this);
    }

    private void ShowSidebarContextMenu(Control anchor, string fullPath)
    {
        _activeContextMenu?.Close();
        bool pinned = _pins.IsPinned(fullPath);

        var menu = new ContextMenu { Placement = PlacementMode.Pointer };
        menu.Items.Add(BuildMenuItem("Open", () => _ = NavigateActivePaneAsync(fullPath, pushHistory: true),
            "M10 4H4c-1.1 0-2 .9-2 2v12c0 1.1.9 2 2 2h16c1.1 0 2-.9 2-2V8c0-1.1-.9-2-2-2h-8l-2-2z", isDefault: true));
        menu.Items.Add(BuildMenuItem("Open in New Tab", () => AddTab(fullPath, navigate: true),
            "M19 13h-6v6h-2v-6H5v-2h6V5h2v6h6v2z"));
        menu.Items.Add(BuildMenuItem("Open in Other Pane", () => OpenInOtherPane(fullPath, fromSecondary: _dualPaneOpen && _secondaryActive),
            "M3 5c0-1.1.9-2 2-2h14c1.1 0 2 .9 2 2v14c0 1.1-.9 2-2 2H5c-1.1 0-2-.9-2-2V5zm2 0v14h6V5H5zm8 0v14h6V5h-6z"));
        menu.Items.Add(BuildMenuItem("Folder Size Analyzer…", () => OpenFolderSizeAnalyzer(fullPath),
            "M3 3h8v18H3V3zm10 0h8v8h-8V3zm0 10h8v8h-8v-8z"));
        menu.Items.Add(BuildMenuItem(pinned ? "Unpin from Sidebar" : "Pin to Sidebar", () => TogglePinPath(fullPath),
            "M16 12V4h1V2H7v2h1v8l-2 2v2h5.2v6h1.6v-6H18v-2l-2-2z"));
        menu.Items.Add(new Separator());
        menu.Items.Add(BuildMenuItem("Copy Path", () => _ = CopyPathToClipboardAsync(fullPath),
            "M16 1H4c-1.1 0-2 .9-2 2v14h2V3h12V1zm3 4H8c-1.1 0-2 .9-2 2v14c0 1.1.9 2 2 2h11c1.1 0 2-.9 2-2V7c0-1.1-.9-2-2-2zm0 16H8V7h11v14z"));
        menu.Items.Add(BuildMenuItem("Open Terminal Here", () =>
        {
            if (!_platform.Launcher.OpenTerminal(fullPath, out var err) && err is not null)
                StatusMessage.Text = err;
        }, "M20 4H4c-1.1 0-2 .9-2 2v12c0 1.1.9 2 2 2h16c1.1 0 2-.9 2-2V6c0-1.1-.9-2-2-2zm0 14H4V8h16v10zM6.5 17l-1.4-1.4L8.7 12 5.1 8.4 6.5 7l5 5-5 5zm6.5-1h5v2h-5v-2z"));
        menu.Items.Add(BuildMenuItem("Open in Explorer", () =>
        {
            if (!_platform.Launcher.RevealInFileManager(fullPath, out var err) && err is not null)
                StatusMessage.Text = err;
        }, "M14 3v2h3.59l-9.83 9.83 1.41 1.41L19 6.41V10h2V3h-7z"));
        menu.Items.Add(BuildMenuItem("Properties", () => _ = ShowItemPropertiesAsync(fullPath),
            "M12 2C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2zm1 15h-2v-6h2v6zm0-8h-2V7h2v2z"));

        string trimmedRoot = fullPath.TrimEnd('\\', '/');
        if (trimmedRoot.Length == 2 && char.IsAsciiLetter(trimmedRoot[0]) && trimmedRoot[1] == ':')
        {
            menu.Items.Add(new Separator());
            char rootLetter = char.ToUpperInvariant(trimmedRoot[0]);
            var matchDrive = _drives.FirstOrDefault(d => char.ToUpperInvariant(d.Letter) == rootLetter);
            if (OperatingSystem.IsWindows() && matchDrive is not null && DeviceEjectService.CanEjectDrive(matchDrive))
            {
                menu.Items.Add(BuildMenuItem($"Safely Eject {matchDrive.Letter}:", () => _ = EjectDriveAsync(matchDrive),
                    "M12 5L5 14h14L12 5zm-7 12v2h14v-2H5z"));
            }
            menu.Items.Add(BuildMenuItem("Refresh Drives", () => _ = RefreshDrivesAsync(),
                "M17.65 6.35A7.958 7.958 0 0 0 12 4c-4.42 0-7.99 3.58-7.99 8s3.57 8 7.99 8c3.73 0 6.84-2.55 7.73-6h-2.08A5.99 5.99 0 0 1 12 18c-3.31 0-6-2.69-6-6s2.69-6 6-6c1.66 0 3.14.69 4.22 1.78L13 11h7V4l-2.35 2.35z"));
        }

        menu.Closed += (_, _) => { if (ReferenceEquals(_activeContextMenu, menu)) _activeContextMenu = null; };
        _activeContextMenu = menu;
        menu.Open(anchor);
    }

    private void ShowCanvasContextMenu(FileCanvas targetCanvas, TabState tab, bool isSecondary, int index, Point pt)
    {
        if (Environment.TickCount64 < _suppressRightClickUntilMs)
            return;
        targetCanvas.CancelSlowRename();
        HideHoverDetails();
        _activeContextMenu?.Close();
        var menu = new ContextMenu
        {
            Placement = pt.X >= 0 ? PlacementMode.Pointer : PlacementMode.Center
        };

        if (index >= 0 && index < tab.Catalog.VisibleCount)
        {
            // File / Folder item context menu
            ref readonly var entry = ref tab.Catalog.GetVisibleEntry(index);
            string name = tab.Catalog.GetNameString(in entry);
            bool isDir = entry.IsDirectory;
            string fullPath = Path.Combine(tab.Path, name);

            menu.Items.Add(BuildMenuItem("Open", () => ActivateItem(tab, isSecondary, index),
                isDir
                    ? "M10 4H4c-1.1 0-2 .9-2 2v12c0 1.1.9 2 2 2h16c1.1 0 2-.9 2-2V8c0-1.1-.9-2-2-2h-8l-2-2z"
                    : "M14 2H6c-1.1 0-2 .9-2 2v16c0 1.1.9 2 2 2h12c1.1 0 2-.9 2-2V8l-6-6zm-1 7V3.5L18.5 9H13z",
                new KeyGesture(Key.Enter), isDefault: true));

            if (isDir)
            {
                menu.Items.Add(BuildMenuItem("Open in New Tab", () => AddTab(fullPath, navigate: true),
                    "M19 13h-6v6h-2v-6H5v-2h6V5h2v6h6v2z"));
                menu.Items.Add(BuildMenuItem("Open in Other Pane", () => OpenInOtherPane(fullPath, isSecondary),
                    "M3 5c0-1.1.9-2 2-2h14c1.1 0 2 .9 2 2v14c0 1.1-.9 2-2 2H5c-1.1 0-2-.9-2-2V5zm2 0v14h6V5H5zm8 0v14h6V5h-6z"));
                menu.Items.Add(BuildMenuItem("Folder Size Analyzer…", () => OpenFolderSizeAnalyzer(fullPath),
                    "M3 3h8v18H3V3zm10 0h8v8h-8V3zm0 10h8v8h-8v-8z"));
                bool pinned = _pins.IsPinned(fullPath);
                menu.Items.Add(BuildMenuItem(pinned ? "Unpin from Sidebar" : "Pin to Sidebar", () => TogglePinPath(fullPath),
                    "M16 12V4h1V2H7v2h1v8l-2 2v2h5.2v6h1.6v-6H18v-2l-2-2z"));
            }
            else
            {
                menu.Items.Add(BuildMenuItem("Edit", () =>
                {
                    if (!_platform.Launcher.EditFile(fullPath, out var err) && err is not null)
                        StatusMessage.Text = err;
                }, "M3 17.25V21h3.75L17.81 9.94l-3.75-3.75L3 17.25zM20.71 7.04a.996.996 0 0 0 0-1.41l-2.34-2.34a.996.996 0 0 0-1.41 0l-1.83 1.83 3.75 3.75 1.83-1.83z"));
                menu.Items.Add(BuildMenuItem("Quick Preview", () => ShowQuickPreviewForCanvas(targetCanvas, tab),
                    "M12 4.5C7 4.5 2.73 7.61 1 12c1.73 4.39 6 7.5 11 7.5s9.27-3.11 11-7.5c-1.73-4.39-6-7.5-11-7.5zM12 17c-2.76 0-5-2.24-5-5s2.24-5 5-5 5 2.24 5 5-2.24 5-5 5zm0-8c-1.66 0-3 1.34-3 3s1.34 3 3 3 3-1.34 3-3-1.34-3-3-3z",
                    new KeyGesture(Key.Space)));
            }

            menu.Items.Add(new Separator());
            menu.Items.Add(BuildMenuItem("Cut", () =>
            {
                var selNames = targetCanvas.GetSelectedNames();
                var paths = selNames.Count > 0 ? selNames.Select(n => Path.Combine(tab.Path, n)).ToList() : [fullPath];
                _clipboard = (paths, true);
                SyncClipboardVisuals();
                StatusMessage.Text = paths.Count == 1 ? $"Cut {Path.GetFileName(paths[0])}" : $"Cut {paths.Count} items";
            }, "M9.64 7.64c.23-.5.36-1.05.36-1.64 0-2.21-1.79-4-4-4S2 3.79 2 6s1.79 4 4 4c.59 0 1.14-.13 1.64-.36L10 12l-2.36 2.36C7.14 14.13 6.59 14 6 14c-2.21 0-4 1.79-4 4s1.79 4 4 4 4-1.79 4-4c0-.59-.13-1.14-.36-1.64L12 14l7 7h3v-1L9.64 7.64zM6 8c-1.1 0-2-.89-2-2s.9-2 2-2 2 .89 2 2-.9 2-2 2zm0 12c-1.1 0-2-.89-2-2s.9-2 2-2 2 .89 2 2-.9 2-2 2z",
                new KeyGesture(Key.X, KeyModifiers.Control)));
            menu.Items.Add(BuildMenuItem("Copy", () =>
            {
                var selNames = targetCanvas.GetSelectedNames();
                var paths = selNames.Count > 0 ? selNames.Select(n => Path.Combine(tab.Path, n)).ToList() : [fullPath];
                _clipboard = (paths, false);
                SyncClipboardVisuals();
                StatusMessage.Text = paths.Count == 1 ? $"Copied {Path.GetFileName(paths[0])}" : $"Copied {paths.Count} items";
            }, "M16 1H4c-1.1 0-2 .9-2 2v14h2V3h12V1zm3 4H8c-1.1 0-2 .9-2 2v14c0 1.1.9 2 2 2h11c1.1 0 2-.9 2-2V7c0-1.1-.9-2-2-2zm0 16H8V7h11v14z",
                new KeyGesture(Key.C, KeyModifiers.Control)));

            if (isDir)
            {
                menu.Items.Add(BuildMenuItem("Paste into Folder", () =>
                {
                    if (_clipboard is { } clip)
                    {
                        var kind = clip.IsCut ? TransferKind.Move : TransferKind.Copy;
                        _ = StartTransferAsync(kind, clip.Paths, fullPath);
                        if (clip.IsCut) { _clipboard = null; SyncClipboardVisuals(); }
                    }
                }, "M19 2h-4.18C14.4.84 13.3 0 12 0c-1.3 0-2.4.84-2.82 2H5c-1.1 0-2 .9-2 2v16c0 1.1.9 2 2 2h14c1.1 0 2-.9 2-2V4c0-1.1-.9-2-2-2zm-7 0c.55 0 1 .45 1 1s-.45 1-1 1-1-.45-1-1 .45-1 1-1zm7 18H5V4h2v3h10V4h2v16z",
                    isEnabled: _clipboard is not null));
            }

            menu.Items.Add(BuildMenuItem("Copy Full Path", () => _ = CopyPathToClipboardAsync(fullPath),
                "M3.9 12c0-1.71 1.39-3.1 3.1-3.1h4V7H7c-2.76 0-5 2.24-5 5s2.24 5 5 5h4v-1.9H7c-1.71 0-3.1-1.39-3.1-3.1zM8 13h8v-2H8v2zm9-6h-4v1.9h4c1.71 0 3.1 1.39 3.1 3.1s-1.39 3.1-3.1 3.1h-4V17h4c2.76 0 5-2.24 5-5s-2.24-5-5-5z"));

            menu.Items.Add(new Separator());
            menu.Items.Add(BuildMenuItem("Rename", () => _ = RenameItemAsync(targetCanvas, tab, isSecondary),
                "M3 17.25V21h3.75L17.81 9.94l-3.75-3.75L3 17.25zM20.71 7.04a1.003 1.003 0 0 0 0-1.42l-2.34-2.34a1.003 1.003 0 0 0-1.42 0l-1.83 1.83 3.75 3.75 1.84-1.82z",
                new KeyGesture(Key.F2)));
            menu.Items.Add(BuildMenuItem("Bulk Rename Folder…", () => _ = OpenBulkRenameForTabAsync(tab, isSecondary),
                "M3 17.25V21h3.75L17.81 9.94l-3.75-3.75L3 17.25zM14 3h7v2h-7V3zm0 4h7v2h-7V7z",
                new KeyGesture(Key.R, KeyModifiers.Control | KeyModifiers.Shift)));
            menu.Items.Add(BuildMenuItem("Delete", () => QueueDeleteItem(targetCanvas, tab, isSecondary),
                "M6 19c0 1.1.9 2 2 2h8c1.1 0 2-.9 2-2V7H6v12zM19 4h-3.5l-1-1h-5l-1 1H5v2h14V4z",
                new KeyGesture(Key.Delete), isDanger: true));

            menu.Items.Add(new Separator());
            if (!isDir)
            {
                menu.Items.Add(BuildMenuItem("Compute Checksums…", () => _ = AppDialogs.ShowChecksumsDialogAsync(this, fullPath),
                    "M12 1L3 5v6c0 5.55 3.84 10.74 9 12 5.16-1.26 9-6.45 9-12V5l-9-4zm0 10.99h7c-.53 4.12-3.28 7.79-7 8.94V12H5V6.3l7-3.11v8.8z",
                    new KeyGesture(Key.H, KeyModifiers.Control | KeyModifiers.Shift)));
            }
            else
            {
                menu.Items.Add(BuildMenuItem("Open Terminal Here", () =>
                {
                    if (!_platform.Launcher.OpenTerminal(fullPath, out var err) && err is not null)
                        StatusMessage.Text = err;
                }, "M20 4H4c-1.1 0-2 .9-2 2v12c0 1.1.9 2 2 2h16c1.1 0 2-.9 2-2V6c0-1.1-.9-2-2-2zm0 14H4V8h16v10zM6.5 17l-1.4-1.4L8.7 12 5.1 8.4 6.5 7l5 5-5 5zm6.5-1h5v2h-5v-2z"));
            }
            menu.Items.Add(BuildMenuItem("Reveal in Explorer", () =>
            {
                if (!_platform.Launcher.RevealInFileManager(fullPath, out var err) && err is not null)
                    StatusMessage.Text = err;
            }, "M14 3v2h3.59l-9.83 9.83 1.41 1.41L19 6.41V10h2V3h-7z"));
            menu.Items.Add(BuildMenuItem("Properties", () => _ = ShowItemPropertiesAsync(fullPath),
                "M12 2C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2zm1 15h-2v-6h2v6zm0-8h-2V7h2v2z",
                new KeyGesture(Key.Enter, KeyModifiers.Alt)));
        }
        else
        {
            // Empty folder background context menu
            string dirPath = tab.Path;
            menu.Items.Add(BuildMenuItem("New Folder", () => _ = StartNewFolderInlineAsync(tab, isSecondary, targetCanvas),
                "M20 6h-8l-2-2H4c-1.11 0-1.99.89-1.99 2L2 18c0 1.11.89 2 2 2h16c1.11 0 2-.89 2-2V8c0-1.1-.89-2-2-2zm-1 8h-3v3h-2v-3h-3v-2h3V9h2v3h3v2z",
                new KeyGesture(Key.N, KeyModifiers.Control | KeyModifiers.Shift)));
            menu.Items.Add(BuildMenuItem("New Text File", () => _ = StartNewTextFileInlineAsync(tab, isSecondary, targetCanvas),
                "M14 2H6c-1.1 0-1.99.9-1.99 2L4 20c0 1.1.89 2 1.99 2H18c1.1 0 2-.9 2-2V8l-6-6zm2 14h-3v3h-2v-3H8v-2h3v-3h2v3h3v2zm-3-7V3.5L18.5 9H13z"));

            menu.Items.Add(new Separator());
            menu.Items.Add(BuildMenuItem("Paste", () =>
            {
                if (_clipboard is { } clip)
                {
                    var kind = clip.IsCut ? TransferKind.Move : TransferKind.Copy;
                    _ = StartTransferAsync(kind, clip.Paths, dirPath);
                    if (clip.IsCut) { _clipboard = null; SyncClipboardVisuals(); }
                }
            }, "M19 2h-4.18C14.4.84 13.3 0 12 0c-1.3 0-2.4.84-2.82 2H5c-1.1 0-2 .9-2 2v16c0 1.1.9 2 2 2h14c1.1 0 2-.9 2-2V4c0-1.1-.9-2-2-2zm-7 0c.55 0 1 .45 1 1s-.45 1-1 1-1-.45-1-1 .45-1 1-1zm7 18H5V4h2v3h10V4h2v16z",
                new KeyGesture(Key.V, KeyModifiers.Control), isEnabled: _clipboard is not null));
            menu.Items.Add(BuildMenuItem("Refresh", () => _ = RefreshPaneAsync(tab, isSecondary),
                "M17.65 6.35A7.958 7.958 0 0 0 12 4c-4.42 0-7.99 3.58-7.99 8s3.57 8 7.99 8c3.73 0 6.84-2.55 7.73-6h-2.08A5.99 5.99 0 0 1 12 18c-3.31 0-6-2.69-6-6s2.69-6 6-6c1.66 0 3.14.69 4.22 1.78L13 11h7V4l-2.35 2.35z",
                new KeyGesture(Key.F5)));

            menu.Items.Add(new Separator());

            var viewSub = new MenuItem { Header = "View", Foreground = new SolidColorBrush(Color.Parse(_isDark ? "#E6EDF3" : "#18202B")) };
            viewSub.Items.Add(BuildMenuItem("Details", () => SetViewSelection(ViewMode.Details), gesture: new KeyGesture(Key.D1, KeyModifiers.Control)));
            viewSub.Items.Add(BuildMenuItem("List", () => SetViewSelection(ViewMode.GridList), gesture: new KeyGesture(Key.D2, KeyModifiers.Control)));
            viewSub.Items.Add(BuildMenuItem("Small Icons", () => SetViewSelection(ViewMode.GridTiles, ThumbnailSize.Small), gesture: new KeyGesture(Key.D3, KeyModifiers.Control)));
            viewSub.Items.Add(BuildMenuItem("Medium Icons", () => SetViewSelection(ViewMode.GridTiles, ThumbnailSize.Medium), gesture: new KeyGesture(Key.D4, KeyModifiers.Control)));
            viewSub.Items.Add(BuildMenuItem("Large Icons", () => SetViewSelection(ViewMode.GridTiles, ThumbnailSize.Large), gesture: new KeyGesture(Key.D5, KeyModifiers.Control)));
            menu.Items.Add(viewSub);

            void SortTabBy(SortKey key)
            {
                if (tab.SortSpec.Primary.Key == key)
                    tab.SortSpec.SetPrimary(key, !tab.SortSpec.Primary.Descending);
                else
                    tab.SortSpec.SetPrimary(key, false);
                tab.Catalog.Sort(tab.SortSpec);
                tab.Catalog.ApplyFilter(tab.Filter, recompile: false);
                targetCanvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(tab.Path));
            }
            var sortSub = new MenuItem { Header = "Sort by", Foreground = new SolidColorBrush(Color.Parse(_isDark ? "#E6EDF3" : "#18202B")) };
            sortSub.Items.Add(BuildMenuItem("Name", () => SortTabBy(SortKey.Name)));
            sortSub.Items.Add(BuildMenuItem("Type", () => SortTabBy(SortKey.Type)));
            sortSub.Items.Add(BuildMenuItem("Size", () => SortTabBy(SortKey.Size)));
            sortSub.Items.Add(BuildMenuItem("Modified", () => SortTabBy(SortKey.Modified)));
            menu.Items.Add(sortSub);

            menu.Items.Add(new Separator());
            bool curPinned = _pins.IsPinned(dirPath);
            menu.Items.Add(BuildMenuItem(curPinned ? "Unpin Current Folder" : "Pin Current Folder", () => TogglePinPath(dirPath),
                "M16 12V4h1V2H7v2h1v8l-2 2v2h5.2v6h1.6v-6H18v-2l-2-2z",
                new KeyGesture(Key.D, KeyModifiers.Control)));
            menu.Items.Add(BuildMenuItem("Bulk Rename Folder…", () => _ = OpenBulkRenameForTabAsync(tab, isSecondary),
                "M3 17.25V21h3.75L17.81 9.94l-3.75-3.75L3 17.25zM14 3h7v2h-7V3zm0 4h7v2h-7V7z",
                new KeyGesture(Key.R, KeyModifiers.Control | KeyModifiers.Shift)));
            menu.Items.Add(BuildMenuItem(
                _settings.ShowFolderSizeColumns ? "Hide Folder Size Columns" : "Show Folder Size Columns",
                ToggleFolderSizeColumns,
                "M3 3h8v18H3V3zm10 0h8v8h-8V3zm0 10h8v8h-8v-8z",
                isDefault: _settings.ShowFolderSizeColumns));
            menu.Items.Add(BuildMenuItem("Folder Size Analyzer…", () => OpenFolderSizeAnalyzer(dirPath),
                "M3 3h8v18H3V3zm10 0h8v8h-8V3zm0 10h8v8h-8v-8z"));
            menu.Items.Add(BuildMenuItem("Compare with Other Pane", () =>
            {
                ToggleDualCompare();
            }, "M10 3H5c-1.1 0-2 .9-2 2v14c0 1.1.9 2 2 2h5v2h2V1h-2v2zm0 15H5l5-6v6zm9-15h-5v2h5v13l-5-6v9h5c1.1 0 2-.9 2-2V5c0-1.1-.9-2-2-2z",
                new KeyGesture(Key.D, KeyModifiers.Control | KeyModifiers.Shift), isEnabled: _dualPaneOpen));
            menu.Items.Add(BuildMenuItem("Copy Folder Path", () => _ = CopyPathToClipboardAsync(dirPath),
                "M3.9 12c0-1.71 1.39-3.1 3.1-3.1h4V7H7c-2.76 0-5 2.24-5 5s2.24 5 5 5h4v-1.9H7c-1.71 0-3.1-1.39-3.1-3.1zM8 13h8v-2H8v2zm9-6h-4v1.9h4c1.71 0 3.1 1.39 3.1 3.1s-1.39 3.1-3.1 3.1h-4V17h4c2.76 0 5-2.24 5-5s-2.24-5-5-5z"));
            menu.Items.Add(BuildMenuItem("Open Terminal Here", () =>
            {
                if (!_platform.Launcher.OpenTerminal(dirPath, out var err) && err is not null)
                    StatusMessage.Text = err;
            }, "M20 4H4c-1.1 0-2 .9-2 2v12c0 1.1.9 2 2 2h16c1.1 0 2-.9 2-2V6c0-1.1-.9-2-2-2zm0 14H4V8h16v10zM6.5 17l-1.4-1.4L8.7 12 5.1 8.4 6.5 7l5 5-5 5zm6.5-1h5v2h-5v-2z"));
            menu.Items.Add(BuildMenuItem("Open in Explorer", () =>
            {
                if (!_platform.Launcher.OpenWithDefaultApp(dirPath, out var err) && err is not null)
                    StatusMessage.Text = err;
            }, "M14 3v2h3.59l-9.83 9.83 1.41 1.41L19 6.41V10h2V3h-7z"));
            menu.Items.Add(BuildMenuItem("Properties", () => _ = ShowItemPropertiesAsync(dirPath),
                "M12 2C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2zm1 15h-2v-6h2v6zm0-8h-2V7h2v2z"));
        }

        menu.Closed += (_, _) => { if (ReferenceEquals(_activeContextMenu, menu)) _activeContextMenu = null; };
        _activeContextMenu = menu;
        menu.Open(targetCanvas);
    }

    private void OnCanvasScrollChanged(double offset, double viewport, double extent)
    {
        _updatingScrollBar = true;
        double small = Canvas.GetScrollSmallChange();
        VerticalBar.Maximum = Math.Max(0, extent - viewport);
        VerticalBar.ViewportSize = Math.Max(1, viewport);
        VerticalBar.SmallChange = small;
        VerticalBar.LargeChange = Math.Max(small, viewport * 0.9);
        VerticalBar.Value = offset;
        _updatingScrollBar = false;
        ScheduleVideoFourFrameQueueDebounced();
    }

    private void OnSecondaryCanvasScrollChanged(double offset, double viewport, double extent)
    {
        _updatingSecondaryScrollBar = true;
        double small = SecondaryCanvas.GetScrollSmallChange();
        SecondaryVerticalBar.Maximum = Math.Max(0, extent - viewport);
        SecondaryVerticalBar.ViewportSize = Math.Max(1, viewport);
        SecondaryVerticalBar.SmallChange = small;
        SecondaryVerticalBar.LargeChange = Math.Max(small, viewport * 0.9);
        SecondaryVerticalBar.Value = offset;
        _updatingSecondaryScrollBar = false;
    }

    private void UpdateStatusBar()
    {
        bool useSec = _secondaryActive && _dualPaneOpen;
        var tab = useSec ? _secondaryTab : ActiveTab;
        string items = tab.Catalog.VisibleCount == tab.Catalog.TotalCount
            ? $"{tab.Catalog.TotalCount} items"
            : $"{tab.Catalog.VisibleCount} of {tab.Catalog.TotalCount} items (filtered)";
        var activeCanvas = useSec ? SecondaryCanvas : Canvas;
        int selCount = activeCanvas.SelectedCount;
        if (selCount > 0)
        {
            long selectedBytes = 0;
            bool includeFolders = _settings.ShowFolderSizeColumns;
            var selIndices = activeCanvas.GetSelectedIndices();
            for (int i = 0; i < selIndices.Count; i++)
            {
                int vi = selIndices[i];
                if (vi < 0 || vi >= tab.Catalog.VisibleCount) continue;
                ref readonly var entry = ref tab.Catalog.GetVisibleEntry(vi);
                if (!entry.IsDirectory || includeFolders)
                    selectedBytes += Math.Max(0, entry.Size);
            }
            string sizeSuffix = selectedBytes > 0
                ? $" ({DriveSpaceFormatter.FormatCompactBytes((ulong)selectedBytes)})"
                : "";
            if (selCount > 1)
                items += $"  ·  Selected: {selCount} items{sizeSuffix}";
            else if (activeCanvas.GetSelectedName() is { } sel)
                items += $"  ·  Selected: {sel}{sizeSuffix}";
        }
        StatusItems.Text = items;

        int running = _queue.RunningCount;
        int queued = _queue.QueuedCount;
        StatusQueue.Text = running == 0 && queued == 0
            ? "Queue: idle"
            : $"Queue: {running} running, {queued} waiting";
        StatusQueueSpinner.IsVisible = running > 0;
        if (running > 0)
        {
            if (_statusSpinnerTimer is null)
            {
                _statusSpinnerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
                _statusSpinnerTimer.Tick += (_, _) =>
                {
                    if (_queue.RunningCount <= 0)
                    {
                        _statusSpinnerTimer?.Stop();
                        StatusQueueSpinner.IsVisible = false;
                        return;
                    }
                    _statusSpinnerAngle = (_statusSpinnerAngle + 12.0) % 360.0;
                    if (StatusQueueSpinner.RenderTransform is RotateTransform rt)
                        rt.Angle = _statusSpinnerAngle;
                };
            }
            if (!_statusSpinnerTimer.IsEnabled)
                _statusSpinnerTimer.Start();
        }
        else
        {
            _statusSpinnerTimer?.Stop();
        }

        UpdateSelectionMediaDuration(activeCanvas, tab);
    }

    private void UpdateSelectionMediaDuration(FileCanvas activeCanvas, TabState tab)
    {
        _durationCts?.Cancel();
        _durationCts?.Dispose();
        _durationCts = null;

        if (_demoMode || !string.IsNullOrEmpty(tab.ArchivePath) || string.IsNullOrEmpty(tab.Path))
        {
            StatusMediaDuration.IsVisible = false;
            return;
        }

        var selectedIndices = activeCanvas.GetSelectedIndices();
        if (selectedIndices.Count == 0)
        {
            StatusMediaDuration.IsVisible = false;
            return;
        }

        var mediaItems = new List<(string Path, long Size, long ModTicks)>();
        const int maxItems = 256;
        for (int i = 0; i < selectedIndices.Count && mediaItems.Count < maxItems; i++)
        {
            int idx = selectedIndices[i];
            if (idx < 0 || idx >= tab.Catalog.VisibleCount) continue;
            ref readonly var entry = ref tab.Catalog.GetVisibleEntry(idx);
            if (entry.IsDirectory || entry.IsCloudPlaceholder || entry.ExtensionId == 0) continue;

            string ext = tab.Catalog.Extensions.GetExtension(entry.ExtensionId);
            if (!SharpExplorer.Core.Cache.MediaDurationReader.IsMediaExtension(ext)) continue;

            string name = tab.Catalog.GetNameString(in entry);
            mediaItems.Add((Path.Combine(tab.Path, name), entry.Size, entry.ModifiedUtcTicks));
        }

        if (mediaItems.Count == 0)
        {
            StatusMediaDuration.IsVisible = false;
            return;
        }

        if (_durationCache.Count > 2048)
            _durationCache.Clear();

        double cachedTotal = 0;
        int cachedResolved = 0;
        var toProbe = new List<(string Path, long Size, long ModTicks)>();
        for (int i = 0; i < mediaItems.Count; i++)
        {
            var item = mediaItems[i];
            if (_durationCache.TryGetValue(item.Path, out var cached)
                && cached.Size == item.Size
                && cached.ModTicks == item.ModTicks)
            {
                if (cached.Duration is double d && d > 0)
                {
                    cachedTotal += d;
                    cachedResolved++;
                }
            }
            else
            {
                toProbe.Add(item);
            }
        }

        int totalMedia = mediaItems.Count;
        if (toProbe.Count == 0)
        {
            string summary = SharpExplorer.Core.Cache.MediaDurationReader.FormatDurationSummary(cachedResolved, totalMedia, cachedTotal, scanning: false);
            StatusMediaDuration.Text = summary;
            StatusMediaDuration.IsVisible = summary.Length > 0;
            return;
        }

        string initial = SharpExplorer.Core.Cache.MediaDurationReader.FormatDurationSummary(cachedResolved, totalMedia, cachedTotal, scanning: true);
        StatusMediaDuration.Text = initial;
        StatusMediaDuration.IsVisible = initial.Length > 0;

        _durationCts = new CancellationTokenSource();
        var ct = _durationCts.Token;
        bool useFfprobeFallback = _videoPreview.IsAvailable;

        _ = Task.Run(async () =>
        {
            double runningTotal = cachedTotal;
            int resolved = cachedResolved;
            long lastUiTick = Environment.TickCount64;

            for (int i = 0; i < toProbe.Count; i++)
            {
                if (ct.IsCancellationRequested) return;
                var item = toProbe[i];
                double? dur = null;

                if (SharpExplorer.Core.Cache.MediaDurationReader.TryReadDurationSeconds(item.Path, out double parsed))
                {
                    dur = parsed;
                }
                else if (useFfprobeFallback)
                {
                    var meta = await _videoPreview.ProbeMetadataAsync(item.Path, ct).ConfigureAwait(false);
                    if (meta is { DurationSeconds: > 0 })
                        dur = meta.Value.DurationSeconds;
                }

                if (ct.IsCancellationRequested) return;

                if (dur is double valid && valid > 0)
                {
                    runningTotal += valid;
                    resolved++;
                }

                var capturedDur = dur;
                int curResolved = resolved;
                double curTotal = runningTotal;
                bool isLast = i == toProbe.Count - 1;
                long now = Environment.TickCount64;

                if (isLast || now - lastUiTick >= 150)
                {
                    lastUiTick = now;
                    Dispatcher.UIThread.Post(() =>
                    {
                        _durationCache[item.Path] = (item.Size, item.ModTicks, capturedDur);
                        if (ct.IsCancellationRequested) return;
                        string text = SharpExplorer.Core.Cache.MediaDurationReader.FormatDurationSummary(curResolved, totalMedia, curTotal, scanning: !isLast);
                        StatusMediaDuration.Text = text;
                        StatusMediaDuration.IsVisible = text.Length > 0;
                    });
                }
                else
                {
                    Dispatcher.UIThread.Post(() => _durationCache[item.Path] = (item.Size, item.ModTicks, capturedDur));
                }
            }
        }, ct);
    }

    private static string GetTabTitle(string path)
    {
        string t = path.TrimEnd('\\', '/');
        string name = Path.GetFileName(t);
        return string.IsNullOrEmpty(name) ? path : name;
    }

    /// <summary>
    /// Renders deterministic Milestone 1 desktop screenshots to `outputDir` for automated visual inspection
    /// and display in the local Review Portal.
    /// </summary>
    public async Task RunDemoCaptureAsync(string outputDir)
    {
        Directory.CreateDirectory(outputDir);

        // Populate deterministic sample workspace + drives + pending queue markers
        var tab = ActiveTab;
        tab.Path = @"D:\Projects\SharpExplorer";
        tab.Title = "SharpExplorer";
        SetAddressTextProgrammatically(tab.Path);
        RenderBreadcrumbs(tab.Path);

        var now = new DateTime(2026, 12, 25, 15, 30, 0, DateTimeKind.Utc);
        tab.Catalog.Clear();
        tab.Catalog.Add("src", EntryFlags.Directory, 0, now.AddMinutes(-12).Ticks, now.AddDays(-1).Ticks);
        tab.Catalog.Add("tests", EntryFlags.Directory, 0, now.AddMinutes(-8).Ticks, now.AddDays(-1).Ticks);
        tab.Catalog.Add("tools", EntryFlags.Directory, 0, now.AddMinutes(-25).Ticks, now.AddDays(-2).Ticks);
        tab.Catalog.Add("PLAN.md", EntryFlags.None, 31_420, now.AddMinutes(-18).Ticks, now.AddDays(-3).Ticks);
        tab.Catalog.Add("GOAL.md", EntryFlags.None, 12_840, now.AddMinutes(-5).Ticks, now.AddDays(-1).Ticks);
        tab.Catalog.Add("SharpExplorer.slnx", EntryFlags.None, 1_120, now.AddMinutes(-40).Ticks, now.AddDays(-3).Ticks);
        tab.Catalog.Add("Directory.Build.props", EntryFlags.None, 642, now.AddMinutes(-4).Ticks, now.AddDays(-3).Ticks);
        tab.Catalog.Add("report-2.pdf", EntryFlags.None, 1_240_300, now.AddHours(-2).Ticks, now.AddDays(-4).Ticks);
        tab.Catalog.Add("report-10.pdf", EntryFlags.None, 2_890_100, now.AddHours(-1).Ticks, now.AddDays(-4).Ticks);
        tab.Catalog.Add("old-backup.zip", EntryFlags.None, 64_100_000, now.AddDays(-5).Ticks, now.AddDays(-10).Ticks);
        tab.Catalog.Add("hero-banner.png", EntryFlags.None, 4_520_000, now.AddDays(-2).Ticks, now.AddDays(-6).Ticks);
        tab.Catalog.Sort(tab.SortSpec);
        tab.Catalog.ApplyFilter(tab.Filter, recompile: true);

        _drives =
        [
            new DriveModel('C', @"C:\", "Windows", "NTFS", 931UL * 1_073_741_824, 384UL * 1_073_741_824, DriveKind.Fixed),
            new DriveModel('D', @"D:\", "1TB_SSD", "NTFS", 931UL * 1_073_741_824, 15UL * 1_073_741_824, DriveKind.Fixed),
            new DriveModel('E', @"E:\", "Archive", "NTFS", 3726UL * 1_073_741_824, 1412UL * 1_073_741_824, DriveKind.External),
            new DriveModel('Z', @"Z:\", @"software (\\nas.protek.dk)", "SMB", 12288UL * 1_073_741_824, 6144UL * 1_073_741_824, DriveKind.Network),
        ];
        _settings.SidebarFolderTree = true;
        _expandedTreePaths.Clear();
        _treeChildrenCache.Clear();
        _expandedTreePaths.Add(NormalizeTreeKey(@"D:\"));
        _treeChildrenCache[NormalizeTreeKey(@"D:\")] = [("Projects", @"D:\Projects"), ("Archive", @"D:\Archive")];
        _expandedTreePaths.Add(NormalizeTreeKey(@"D:\Projects"));
        _treeChildrenCache[NormalizeTreeKey(@"D:\Projects")] = [("SharpExplorer", @"D:\Projects\SharpExplorer")];

        _queue.Enqueue(OpKind.Copy, "MediaPack (1.4 GB)", [@"C:\Incoming\MediaPack.iso"], tab.Path);
        _queue.Enqueue(OpKind.Copy, "VideoClips.mp4", [@"C:\Incoming\VideoClips.mp4"], tab.Path);
        _queue.Enqueue(OpKind.Delete, "old-backup.zip", [Path.Combine(tab.Path, "old-backup.zip")]);

        RenderTabs();
        RenderDrives();
        Canvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(tab.Path));
        Canvas.SelectIndex(3, ensureVisible: false);
        UpdateStatusBar();
        StatusMessage.Text = "Demo fixture · Live virtualized Skia canvas";

        // Add a second inactive tab and demo pins so screenshots showcase wide tabs + PINNED section
        if (_tabs.Count < 2)
        {
            _tabs.Add(new TabState { Title = "Backups", Path = @"E:\Archive\Backups" });
            _activeTabIndex = 0;
        }
        tab.BackStack.Add(@"D:\Projects");
        _pins.AddPin(@"D:\Projects\SharpExplorer");
        _pins.AddPin(@"C:\Users\Demo\Documents\Specs");

        // 1. Dark Details capture
        _isDark = true;
        App.ApplyTheme(ThemePreference.Dark);
        SyncThemeVisuals();
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m1-details-dark.png"));

        // 2. Light Details capture (Folder Tree mode)
        _isDark = false;
        App.ApplyTheme(ThemePreference.Light);
        SyncThemeVisuals();
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m1-details-light.png"));

        // 2b. Dark Drive Cards sidebar capture (toggle off Folder Tree mode)
        _isDark = true;
        _settings.SidebarFolderTree = false;
        App.ApplyTheme(ThemePreference.Dark);
        SyncThemeVisuals();
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m1-drive-cards.png"));
        _settings.SidebarFolderTree = true;

        // 3. Dark Address Bar Suggestions capture
        _isDark = true;
        App.ApplyTheme(ThemePreference.Dark);
        SyncThemeVisuals();
        BreadcrumbBorder.IsVisible = false;
        AddressBox.IsVisible = true;
        SetAddressTextProgrammatically(@"\\nas");
        var demoVisits = new List<FolderVisit>
        {
            new(@"\\nas.protek.dk\software\Install", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 2000, 6),
            new(@"\\nas.protek.dk\software\Tools", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 3000, 3),
        };
        var sugs = AddressBarEngine.SuggestPrefixes(demoVisits, @"\\nas", 8);
        ShowSuggestions(sugs);
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m1-address-suggestions.png"));
        SuggestPanel.IsVisible = false;
        AddressBox.IsVisible = false;
        BreadcrumbBorder.IsVisible = true;

        // 4. Milestone 2 Status Center Side Panel capture (with Running + Queued + Run now + Cancel)
        SetAddressTextProgrammatically(tab.Path);
        ToggleStatusCenter(forceState: true);
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m2-status-center.png"));
        ToggleStatusCenter(forceState: false);

        // 5. Milestone 3 Dual Pane capture
        _secondaryTab.Path = @"E:\Archive\Backups";
        _secondaryTab.Catalog.Clear();
        _secondaryTab.Catalog.Add("2026-12", EntryFlags.Directory, 0, now.AddDays(-2).Ticks, now.AddDays(-30).Ticks);
        _secondaryTab.Catalog.Add("SharpExplorer-Snapshot.7z", EntryFlags.None, 84_210_000, now.AddHours(-6).Ticks, now.AddDays(-1).Ticks);
        _secondaryTab.Catalog.Add("restore-notes.txt", EntryFlags.None, 2_140, now.AddHours(-3).Ticks, now.AddDays(-1).Ticks);
        _secondaryTab.Catalog.Sort(_secondaryTab.SortSpec);
        _secondaryTab.Catalog.ApplyFilter(_secondaryTab.Filter, recompile: true);
        _dualPaneOpen = false;
        ToggleDualPane();
        SecondaryCanvas.Bind(_secondaryTab.Catalog, _secondaryTab.SortSpec);
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m3-dual-pane.png"));

        // 6. Milestone 3 List & Grid Tiles view captures (List + Large / Medium / Small proportional icons)
        ToggleDualPane();
        SetViewSelection(ViewMode.GridList);
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m3-list-view.png"));

        SetViewSelection(ViewMode.GridTiles, ThumbnailSize.Large);
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m3-grid-tiles.png"));

        SetViewSelection(ViewMode.GridTiles, ThumbnailSize.Medium);
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m3-grid-medium.png"));

        SetViewSelection(ViewMode.GridTiles, ThumbnailSize.Small);
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m3-grid-small.png"));

        SetViewSelection(ViewMode.Details, ThumbnailSize.Large);

        // 7. Milestone 4 Quick Preview overlay capture
        QuickPreviewTitle.Text = "PLAN.md — Quick Preview";
        QuickPreviewMeta.Text = "30.7 KB  ·  Markdown  ·  SHA-256 verified  ·  Press Space or Esc to close";
        QuickPreviewBody.Text = "# SharpExplorer — Project Plan\n\n- Zero-GC virtualized Skia FileCanvas (0 B alloc on steady-state sort/filter)\n- Direct FindFirstFileExW + non-prompting NetShareEnum UNC shares\n- Default-on FIFO serial file operation queue with Run now\n- In-list pending overlays (red tint + clock for queued delete, grey + clock for arrival)\n- Adaptive multi-threaded copy engine with .rfpart atomic replace & .jrn resume\n- Smart Folder Rename Merge + blocked-mkdir whole-folder shell fallback\n- Dual-pane split (F5/F6), fast NTFS $I/$R delete, 5 isolated STA lanes\n- NativeAOT single-file build (~18 MB)";
        QuickPreviewPanel.IsVisible = true;
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m4-quick-preview.png"));
        QuickPreviewPanel.IsVisible = false;

        // 8–11. Visual option comparison captures for Review Portal question q-theme-accent
        _isDark = true;
        App.ApplyTheme(ThemePreference.Dark);
        Canvas.IsDarkTheme = true;
        Canvas.ViewMode = ViewMode.Details;
        Canvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(tab.Path));
        Canvas.SelectIndex(3, ensureVisible: false);

        Canvas.RowHeight = 28;
        Canvas.AccentOverride = Color.Parse("#60A5FA");
        Canvas.SelectionBgOverride = Color.Parse("#1D3557");
        StatusMessage.Text = "Preview: Steel Blue accent · Compact 28px rows";
        await PumpAndCaptureAsync(Path.Combine(outputDir, "q-accent-steel-28.png"));

        Canvas.RowHeight = 28;
        Canvas.AccentOverride = Color.Parse("#14B8A6");
        Canvas.SelectionBgOverride = Color.Parse("#133A3B");
        StatusMessage.Text = "Preview: OS Accent (Teal sample) · Compact 28px rows";
        await PumpAndCaptureAsync(Path.Combine(outputDir, "q-accent-os-28.png"));

        Canvas.RowHeight = 34;
        Canvas.AccentOverride = Color.Parse("#14B8A6");
        Canvas.SelectionBgOverride = Color.Parse("#133A3B");
        StatusMessage.Text = "Preview: OS Accent (Teal sample) · Comfortable 34px rows";
        await PumpAndCaptureAsync(Path.Combine(outputDir, "q-accent-os-34.png"));

        Canvas.RowHeight = 28;
        Canvas.AccentOverride = Color.Parse("#94A3B8");
        Canvas.SelectionBgOverride = Color.Parse("#27303D");
        StatusMessage.Text = "Preview: Neutral Monochrome accent · Compact 28px rows";
        await PumpAndCaptureAsync(Path.Combine(outputDir, "q-accent-mono-28.png"));

        Canvas.RowHeight = _settings.DetailsRowHeight;
        Canvas.AccentOverride = null;
        Canvas.SelectionBgOverride = null;

        // 12. Milestone 5 Utilities capture (Git status badges + shortcut hint)
        Canvas.SetGitStatuses(new Dictionary<string, GitFileStatus>(StringComparer.OrdinalIgnoreCase)
        {
            ["src"] = GitFileStatus.Modified,
            ["PLAN.md"] = GitFileStatus.Modified,
            ["GOAL.md"] = GitFileStatus.Added,
            ["report-10.pdf"] = GitFileStatus.Untracked,
        });
        StatusMessage.Text = "M5 Utilities · Git badges (M/A/?) · Ctrl+Shift+H Checksums · Ctrl+Shift+D Compare";
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m5-utilities-git.png"));

        Canvas.SetGitStatuses(null);
        StatusMessage.Text = "Demo fixture · Live virtualized Skia canvas";

        // 13. Folder Size Analyzer capture
        var analyzerVisual = FolderSizeWindow.CreateDemoCaptureVisual(isDark: true);
        var analyzerSize = new Size(1160, 560);
        analyzerVisual.Measure(analyzerSize);
        analyzerVisual.Arrange(new Rect(analyzerSize));
        analyzerVisual.UpdateLayout();
        using var analyzerRtb = new RenderTargetBitmap(new PixelSize(1160, 560), new Vector(96, 96));
        analyzerRtb.Render(analyzerVisual);
        analyzerRtb.Save(Path.Combine(outputDir, "m5-folder-size-analyzer.png"));

        // 14. Redesigned Settings window capture (Light theme centered over populated Light MainWindow to prove zero bleed-through)
        _isDark = false;
        App.ApplyTheme(ThemePreference.Light);
        SyncThemeVisuals();
        var settingsVisual = AppDialogs.CreateSettingsPreviewVisual(_settings, isDark: false);
        settingsVisual.HorizontalAlignment = HorizontalAlignment.Center;
        settingsVisual.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRowSpan(settingsVisual, 4);
        var winRootGrid = (Grid)Content!;
        winRootGrid.Children.Add(settingsVisual);
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m5-settings-light.png"));
        winRootGrid.Children.Remove(settingsVisual);

        // 15. Integrated Folder Size Analyzer columns inside normal Details view (Dark theme)
        _isDark = true;
        App.ApplyTheme(ThemePreference.Dark);
        SyncThemeVisuals();
        _settings.ShowFolderSizeColumns = true;
        Canvas.ShowFolderSizeColumns = true;
        UpdateToolbarIcons();
        const long MB = 1024L * 1024L;
        var demoSizes = new Dictionary<string, FolderSizeOverlay>(StringComparer.OrdinalIgnoreCase)
        {
            ["src"] = new(284 * MB, 286 * MB, IsScanning: true, AccessDenied: false),
            ["tests"] = new(42 * MB, 43 * MB, IsScanning: false, AccessDenied: false),
            ["tools"] = new(96 * MB, 97 * MB, IsScanning: false, AccessDenied: false),
        };
        tab.Catalog.ApplyFolderSizes(new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
        {
            ["src"] = 284 * MB,
            ["tests"] = 42 * MB,
            ["tools"] = 96 * MB,
        });
        tab.SortSpec.SetPrimary(SortKey.Size, descending: true);
        tab.Catalog.Sort(tab.SortSpec);
        tab.Catalog.ApplyFilter(tab.Filter, recompile: false);
        long demoTotal = (284 + 42 + 96) * MB + 64_100_000 + 4_520_000 + 2_890_100 + 1_240_300 + 31_420 + 12_840 + 1_120 + 642;
        Canvas.SetFolderSizes(demoSizes, demoTotal);
        Canvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(tab.Path));
        Canvas.SelectIndex(0, ensureVisible: false);
        StatusMessage.Text = "Analyzing folder sizes…  ·  4,821 files  ·  312 folders";
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m5-integrated-sizes.png"));

        // Reset integrated sizes demo state
        _settings.ShowFolderSizeColumns = false;
        Canvas.ShowFolderSizeColumns = false;
        Canvas.SetFolderSizes(null, 0);
        tab.SortSpec.SetPrimary(SortKey.Name, descending: false);
        tab.Catalog.Sort(tab.SortSpec);
        tab.Catalog.ApplyFilter(tab.Filter, recompile: false);
        UpdateToolbarIcons();

        // 16. Docked Preview Pane capture (Dark theme, PLAN.md preview + metadata + distinct toolbar icons)
        Canvas.Bind(tab.Catalog, tab.SortSpec, _queue.GetPendingMarkersForFolder(tab.Path));
        Canvas.SelectIndex(7, ensureVisible: false);
        TogglePreviewPane(forceState: true);
        CancelPreviewPaneLoad();
        ShowPreviewPlaceholder(
            "PLAN.md",
            "MD File",
            "",
            isDirectory: false,
            meta:
            [
                ("Size", "30.7 KB (31,420 B)", true),
                ("Allocated", "32.0 KB", true),
                ("Modified", "2026-12-25 15:12", true),
                ("Path", @"D:\Projects\SharpExplorer\PLAN.md", true),
            ]);
        PreviewPanePlaceholder.IsVisible = false;
        PreviewPaneStageBorder.IsVisible = true;
        PreviewPaneTextScroll.IsVisible = true;
        PreviewPaneText.Text = "# SharpExplorer — Architecture\n\n## Highlights\n- Virtualized Skia FileCanvas with steady-state zero-GC sorting & filtering\n- Win32 FindFirstFileExW + non-prompting NetShareEnum UNC shares\n- Default-on FIFO operation queue with Run now & Cancel\n- Integrated Folder Size Analyzer columns (Size, Allocated, % of Parent)\n- Two-tier progressive image thumbnails (240px / 720px)\n- Large Grid thumbnail slider (1.0x – 3.5x)\n- Docked, resizable Preview Pane (Alt+P) for images, text, and folders\n\n## Shortcuts\n- Alt+P        Toggle Preview Pane\n- F3           Toggle Dual Pane\n- Space        Quick Preview overlay\n- Ctrl+1..5    Details / List / Grid sizes\n- Ctrl+Shift+R Bulk Rename";
        StatusMessage.Text = "Preview Pane (Alt+P) · % Folder Size Columns · Distinct Dual Pane & Preview icons";
        await PumpAndCaptureAsync(Path.Combine(outputDir, "m5-preview-pane.png"));
        TogglePreviewPane(forceState: false);
        _settings.ShowPreviewPane = false;
        StatusMessage.Text = "Demo fixture · Live virtualized Skia canvas";
    }

    private async Task PumpAndCaptureAsync(string filePath)
    {
        InvalidateMeasure();
        InvalidateArrange();
        InvalidateVisual();
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
        await Task.Delay(120);
        UpdateLayout();

        var pxSize = new PixelSize(Math.Max(1, (int)Bounds.Width), Math.Max(1, (int)Bounds.Height));
        using var rtb = new RenderTargetBitmap(pxSize, new Vector(96, 96));
        rtb.Render(this);
        rtb.Save(filePath);
    }
}
