/* SharpExplorer vs rustyfiles — Multi-Implementation Options Catalog (All 54 Features)
 * Classic script (zero external CDNs, 100% file:// compatible).
 * Each feature ID maps to 2–3 genuine best-practice approaches (exactly 1 recommended: true).
 */
window.SE_IMPLEMENTATIONS = {
  'tab-power-features': [
    {
      id: 'horizontal-plus-ring',
      title: 'Horizontal Tabs + Pin/Rename + Closed Stack',
      recommended: true,
      badge: 'Lowest Risk',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Keep the clean titlebar tab strip, add TabState.IsPinned/CustomTitle, a 20-item ClosedTabs ring buffer (Ctrl+Shift+T), drag-reorder, and middle-click close.',
      pros: ['Zero layout disruption for existing single-row titlebar chrome', 'Fastest path to browser-grade tab muscle memory', 'Zero reflection — source-gen Terminal profile discovery'],
      cons: ['No collapsible vertical rail for 20+ open tabs'],
      files: ['src/SharpExplorer.Core/Settings/AppSettings.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'dual-mode-vertical',
      title: 'Horizontal + Collapsible Vertical Rail',
      recommended: false,
      badge: 'Power Users',
      effort: 'L',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Build a shared TabListPresenter supporting both the titlebar horizontal strip and an optional resizable left vertical rail (190px → 44px icon mode).',
      pros: ['Makes 15–30+ long folder titles effortlessly scannable', 'Clean toggle in Settings / View menu'],
      cons: ['Requires titlebar + sidebar splitter coordination in MainWindow.axaml'],
      files: ['src/SharpExplorer.App/Views/MainWindow.axaml', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs', 'src/SharpExplorer.Core/Settings/AppSettings.cs']
    },
    {
      id: 'detachable-cross-window',
      title: 'Full Detachable & Cross-Window Snap Tabs',
      recommended: false,
      badge: 'Browser Parity',
      effort: 'L',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Add pointer tear-out (>24px vertical pull spawns a new MainWindow) plus floating preview window and cross-window TabState ownership transfer.',
      pros: ['True Edge/Chrome multi-monitor tab dragging', 'Reuses existing TabState object directly with zero reload'],
      cons: ['More subtle Win32 window-hit-test and DPI scaling edge cases'],
      files: ['src/SharpExplorer.App/Views/MainWindow.axaml.cs', 'src/SharpExplorer.App/Controls/TabDragOverlay.cs']
    }
  ],
  'saved-sessions': [
    {
      id: 'json-debounced-store',
      title: 'Atomic sessions.json + Debounced Auto-Save',
      recommended: true,
      badge: 'Clean & Fast',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Persist LastSession and NamedSessions[] via source-generated System.Text.Json atomically on tab/pane changes (debounced 500ms) and window close.',
      pros: ['Zero reflection, matches SettingsStore atomic pattern', 'Gracefully skips offline UNC drives using existing 2s SMB probe'],
      cons: ['Doesn\'t merge concurrent multi-window session edits automatically'],
      files: ['src/SharpExplorer.Core/Settings/SessionStore.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'multi-window-workspace-files',
      title: 'Per-Workspace Files + Cross-Process Lock',
      recommended: false,
      badge: 'Multi-Window',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Store each named workspace as its own JSON file under %AppData%\\SharpExplorer\\sessions\\ so users can back up, share, or open workspaces in parallel windows.',
      pros: ['Zero overwrite conflicts between multiple open SharpExplorer windows', 'Easy import/export of individual Listers'],
      cons: ['Slightly more file management code and directory enumeration'],
      files: ['src/SharpExplorer.Core/Settings/SessionStore.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs']
    }
  ],
  'command-palette-quick-jump': [
    {
      id: 'unified-palette-overlay',
      title: 'Unified PaletteOverlay (4 Modes in 1 Control)',
      recommended: true,
      badge: 'Best UX',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Single translucent modal overlay driven by PaletteMode (Commands, Folders, Tabs, QuickJump) backed by a zero-alloc ReadOnlySpan<char> FuzzyMatcher.',
      pros: ['One cohesive UI, keyboard loop, and theme across all 4 shortcuts', 'Zero heap allocations per keystroke during fuzzy scoring'],
      cons: ['Requires wiring a centralized CommandRegistry first'],
      files: ['src/SharpExplorer.Core/Navigation/CommandRegistry.cs', 'src/SharpExplorer.Core/Navigation/FolderHistoryStore.cs', 'src/SharpExplorer.App/Controls/PaletteOverlay.axaml.cs']
    },
    {
      id: 'incremental-command-first',
      title: 'Minimal Ctrl+Shift+P First, Jump Modes Later',
      recommended: false,
      badge: 'Quick Win',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Ship the CommandRegistry + Ctrl+Shift+P overlay immediately, then add FolderHistoryStore (Ctrl+P) and IShellWindows Quick Jump (Ctrl+G) in a follow-up.',
      pros: ['Delivers instant keyboard discoverability in ~1 day', 'Smaller PR with zero Win32 COM dependencies initially'],
      cons: ['Delays cross-window Explorer jumping and persistent folder history'],
      files: ['src/SharpExplorer.Core/Navigation/CommandRegistry.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'bookmarks-bar': [
    {
      id: 'opt-in-slim-bar',
      title: 'Opt-In 28px Slim Bar (Ctrl+Shift+B) + HTML I/O',
      recommended: true,
      badge: 'Minimal Chrome',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Collapsible horizontal row below the address bar backed by bookmarks.json, nested MenuFlyout folders, overflow » menu, and Netscape HTML import/export.',
      pros: ['Preserves vertical space when hidden', 'Imports existing Chrome/Edge/Firefox bookmarks cleanly'],
      cons: ['No drag-and-drop reordering until a second pass'],
      files: ['src/SharpExplorer.Core/Navigation/BookmarkStore.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'sidebar-nested-folders',
      title: 'Upgrade Sidebar Pins into Nested Folders Instead',
      recommended: false,
      badge: 'Zero Extra Height',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Keep the main toolbar clean by allowing nested folders and web URLs inside the existing left sidebar Pins section.',
      pros: ['Zero extra vertical pixels taken from the file list', 'Reuses existing sidebar rendering and drop targets'],
      cons: ['Not visible when the sidebar is collapsed to Icon-Rail'],
      files: ['src/SharpExplorer.Core/Model/TagAndPinStore.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'spring-loaded-nav-anim': [
    {
      id: 'skia-arc-plus-transform',
      title: 'Skia Dwell Ring + Avalonia TranslateTransform Slide',
      recommended: true,
      implemented: true,
      badge: 'Implemented ✓',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Add a pure SpringLoadController (700ms dwell, 6px slop, cycle guard) painting only the hovered folder arc, plus 200ms cubic-bezier TranslateTransform slide.',
      pros: ['Zero allocations during dwell animation', 'Respects OS reduced-motion automatically'],
      cons: ['Subtle 200ms slide still needs careful testing with rapid Back spam'],
      files: ['src/SharpExplorer.Core/Navigation/SpringLoadController.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'spring-only-no-anim',
      title: 'Spring-Loaded Dwell Only (Instant Snappy Transitions)',
      recommended: false,
      badge: 'Zero Latency',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Ship the 700ms drag-to-open dwell ring with cycle guard while keeping navigation transitions strictly instant.',
      pros: ['Keeps maximum perceived snappiness for keyboard power users', 'Smallest code change'],
      cons: ['No directional visual cue when drilling into subfolders or pressing Back'],
      files: ['src/SharpExplorer.Core/Navigation/SpringLoadController.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs']
    }
  ],
  'home-page-hub': [
    {
      id: 'avalonia-home-usercontrol',
      title: 'Native Avalonia HomeView UserControl (sharp://home)',
      recommended: true,
      badge: 'Best Balance',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Route sharp://home to a lightweight modular HomeView control with toggleable Quick Setup, Pinned, Drives (Cards/Table), MTP Devices, Tags, and filterable Recent feed.',
      pros: ['Accessible, responsive layout with native ScrollViewer and styling', 'Reads Windows Recent *.lnk targets strictly off-UI (cap 60)'],
      cons: ['Separate view surface from FileCanvas (needs Back/Forward route handling)'],
      files: ['src/SharpExplorer.Core/Model/Location.cs', 'src/SharpExplorer.App/Views/HomeView.axaml', 'src/SharpExplorer.App/Views/HomeView.axaml.cs']
    },
    {
      id: 'drives-only-quick-start',
      title: 'Lightweight Drives + Pinned Launch Page First',
      recommended: false,
      badge: 'Sub-10ms Open',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Start with Drives (Cards/Table) and Pinned folders only, deferring Recent .lnk parsing and MTP device enumeration to a later pass.',
      pros: ['Opens virtually instantaneously with zero disk I/O for Recent shortcuts', 'Very tiny surface area to maintain'],
      cons: ['Missing the time/size-filterable Recent files feed'],
      files: ['src/SharpExplorer.App/Views/HomeView.axaml', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'collapsible-grouping': [
    {
      id: 'flat-virtual-header-map',
      title: 'Flat Virtualized Row Map + Skia Headers',
      recommended: true,
      badge: '60fps @ 100k',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Maintain precomputed flat header/child offset arrays inside FileCanvas with a collapsed HashSet<int>, mapping scroll position to rows in O(log G) binary search.',
      pros: ['Zero heap allocations per frame on 100k-file grouped folders', 'Keyboard Up/Down and scrollbars skip collapsed groups naturally'],
      cons: ['Requires updating HitTest, GetItemNameRect, and Selection index mapping'],
      files: ['src/SharpExplorer.Core/Listing/FolderCatalog.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'avalonia-tree-grouping',
      title: 'Avalonia ItemsControl + Expander Group Cards',
      recommended: false,
      badge: 'Simpler UI',
      effort: 'M',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Render group headers as Avalonia Expander elements wrapping small FileCanvas slices per group.',
      pros: ['Built-in smooth Expander animation and UIA accessibility'],
      cons: ['Poor scaling past ~500 groups and breaks unified scrollbar/drag-select'],
      files: ['src/SharpExplorer.App/Views/MainWindow.axaml', 'src/SharpExplorer.App/Controls/FileCanvas.cs']
    }
  ],
  'columns-cards-photos-views': [
    {
      id: 'incremental-cards-photos-then-miller',
      title: 'Justified Photos + Cards First, Then Miller Columns',
      recommended: true,
      badge: 'Staged Delivery',
      effort: 'L',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Add pure JustifiedLayoutPacker in Core for uncropped aspect-ratio Photos + Cards inside FileCanvas first, then build MillerColumnsControl with pooled columns.',
      pros: ['Immediate win for media folders using existing ThumbnailCache', 'Clean separation of pure packing math (easily unit tested)'],
      cons: ['Miller Columns lands in the second stage'],
      files: ['src/SharpExplorer.Core/Listing/JustifiedLayoutPacker.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.App/Controls/MillerColumnsControl.cs']
    },
    {
      id: 'miller-first-finder-style',
      title: 'Miller Columns Control First',
      recommended: false,
      badge: 'Finder Workflow',
      effort: 'M',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Prioritize Finder-style horizontal multi-pane columns with pooled FileCanvas instances and per-column CancellationTokenSource.',
      pros: ['Transforms deep project-tree browsing immediately', 'Fixes ViewMode.Columns fallthrough right away'],
      cons: ['Defers Cards and justified month-grouped Photos'],
      files: ['src/SharpExplorer.App/Controls/MillerColumnsControl.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'marquee-select-cut-marks': [
    {
      id: 'skia-marquee-plus-seq-cut',
      title: 'Skia Marquee Box + OS Clipboard Sequence Cut Fade',
      recommended: true,
      badge: 'Explorer Exact',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Start marquee drag on empty-space pointer-down (>5px slop), hit-test visible rects zero-alloc, and fade Cut items at 0.45 alpha synced to GetClipboardSequenceNumber().',
      pros: ['100% crisp 60fps rectangle selection even over 50k items', 'Cut marks auto-clear whenever another app replaces the OS clipboard'],
      cons: ['Must carefully separate empty-space marquee from item drag-out'],
      files: ['src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'grid-only-marquee-plus-checkboxes',
      title: 'Grid Marquee + Optional Selection Checkboxes',
      recommended: false,
      badge: 'Touch/Mouse Friendly',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Restrict marquee drag to Grid/List views and add an Explorer-style hover checkbox column in Details view so dragging never collides with row selection.',
      pros: ['Zero conflict between Details row dragging and marquee selection', 'Great for casual mouse users'],
      cons: ['No rubber-band select in Details empty space'],
      files: ['src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.Core/Settings/AppSettings.cs']
    }
  ],
  'custom-property-columns': [
    {
      id: 'hybrid-fast-header-plus-ipropstore',
      title: 'Managed Fast-Path + Windows IPropertyStore STA',
      recommended: true,
      badge: 'Fast & Complete',
      effort: 'L',
      risk: 'Medium',
      aot: 'Check AOT',
      summary: 'Read common EXIF/MP4/audio headers in pure managed code for instant speed, falling back to IPropertyStore on a background STA lane (2s timeout, 60s hung backoff) for System.* schemas.',
      pros: ['Zero COM stalls for common Photos/Videos', 'Full Windows property coverage when needed'],
      cons: ['Requires explicit COM vtable wrappers or [GeneratedComInterface]'],
      files: ['src/SharpExplorer.Platform.Windows/PropertyColumnService.cs', 'src/SharpExplorer.App/Dialogs/ColumnChooserPopover.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs']
    },
    {
      id: 'pure-managed-parsers',
      title: 'Pure Cross-Platform Metadata Parsers Only',
      recommended: false,
      badge: '100% Portable',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Support Dimensions, Duration, Created, Bitrate, and Camera Model using tiny zero-alloc binary header readers (no COM shell handlers at all).',
      pros: ['Works identically on Windows, macOS, and Linux', 'Immune to buggy third-party Windows shell handlers'],
      cons: ['Doesn\'t support arbitrary custom System.* Windows shell properties'],
      files: ['src/SharpExplorer.Core/Listing/MediaMetadataReader.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs']
    }
  ],
  'heatmap-compact-duration': [
    {
      id: 'age-pill-plus-static-lut',
      title: '15-Stop Static LUT Age Pill + Header Duration Sum',
      recommended: true,
      badge: 'Clean & Subtle',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Use a static readonly uint[15] color table for Modified-column age pills, expose Compact View (22px vs 30px), and aggregate selected media durations async with cancellation.',
      pros: ['Zero allocations per row', 'Keeps Details table uncluttered compared to full-row tint'],
      cons: ['Less dramatic at a glance than One Commander full-row color wash'],
      files: ['src/SharpExplorer.Core/Listing/AgeHeatmap.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'dual-style-heatmap',
      title: 'Configurable Age Pill OR Full-Row Tint',
      recommended: false,
      badge: 'User Choice',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Offer HeatmapStyle enum (Off / Pill / RowTint) in View menu and Settings using the same static 15-stop table.',
      pros: ['Satisfies both subtle and One Commander-style workflows'],
      cons: ['Slightly more testing needed for Dark/Light row contrast'],
      files: ['src/SharpExplorer.Core/Listing/AgeHeatmap.cs', 'src/SharpExplorer.Core/Settings/AppSettings.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs']
    }
  ],
  'dual-pane-parity-compare': [
    {
      id: 'symmetrical-pane-controller',
      title: 'Symmetrical PaneController + Live Shift+F2 Overlay',
      recommended: true,
      badge: 'Best Architecture',
      effort: 'L',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Unify primary and secondary panes into a reusable PaneController (own mini toolbar, address bar, filter, watcher, Git), add stacked split, and wire reactive Shift+F2 compare overlay + TC Confirm dialog.',
      pros: ['Eliminates primary/secondary drift bugs permanently', 'Enables side-by-side AND top/bottom stacked splits cleanly'],
      cons: ['Larger refactor across MainWindow.axaml.cs'],
      files: ['src/SharpExplorer.App/Controls/PaneController.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs']
    },
    {
      id: 'incremental-compare-and-tc',
      title: 'Keep Shared Toolbar + Add Live Compare & TC Confirm',
      recommended: false,
      badge: 'Lower Risk',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Keep the existing dual-pane layout (now that scroll/headers/preview/streaming SHA-256 are fixed) and layer on in-pane Shift+F2 diff badges, Select Diffs, and TcConfirmOps modal.',
      pros: ['Much smaller diff and faster delivery', 'Zero layout rework in MainWindow.axaml'],
      cons: ['Secondary pane still lacks its own independent filter/address bar'],
      files: ['src/SharpExplorer.App/Views/MainWindow.axaml.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs']
    }
  ],
  'sidebar-cloud-libs-groups': [
    {
      id: 'registry-syncroots-plus-groups',
      title: 'SyncRootManager + WSL + Collapsible Custom Groups',
      recommended: true,
      badge: 'Best Coverage',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Discover Cloud roots (SyncRootManager + Desktop\\NameSpace deduped), WSL distros (Lxss registry), and Recycle Bin off-thread; add foldable Custom Sidebar Groups + 48px Icon-Rail toggle.',
      pros: ['Zero cloud hydration (reads registry strings only)', 'Matches OneCommander/rustyfiles organization cleanly'],
      cons: ['Windows Libraries (.library-ms) and MTP phones need a follow-up'],
      files: ['src/SharpExplorer.Platform.Windows/SyncRootDiscovery.cs', 'src/SharpExplorer.Core/Model/SidebarGroupStore.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'full-shell-places',
      title: 'Full Places (Cloud + WSL + Libraries + MTP)',
      recommended: false,
      badge: 'Complete Parity',
      effort: 'L',
      risk: 'Medium',
      aot: 'Check AOT',
      summary: 'Include .library-ms XML parsing and Windows Portable Devices (MTP phone) discovery alongside Cloud roots, WSL, and Custom Groups.',
      pros: ['Full parity with File Explorer sidebar navigation'],
      cons: ['WPD/MTP COM interfaces add complexity and testing burden'],
      files: ['src/SharpExplorer.Platform.Windows/SyncRootDiscovery.cs', 'src/SharpExplorer.Platform.Windows/MtpDeviceProvider.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'git-column-propagation-actions': [
    {
      id: 'porcelain-v2-rollup-cli',
      title: 'git status --porcelain=v2 -z + Roll-Up + Async Actions',
      recommended: true,
      badge: 'Rock Solid',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Parse NUL-delimited porcelain v2 (zero quoting issues, branch + ↑↓ header), roll severities up to parent folders, pass GIT_OPTIONAL_LOCKS=0, and expose Fetch/Pull/Push in the status bar pill.',
      pros: ['Zero native DLL dependencies — uses user\'s installed git.exe', 'Never locks .git/index during browsing'],
      cons: ['Spawns a short git subprocess per debounced refresh (>=500ms)'],
      files: ['src/SharpExplorer.Core/Utilities/ExplorerUtilities.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'readonly-badges-only',
      title: 'Read-Only Badges & Branch Pill Only (No Write Ops)',
      recommended: false,
      badge: 'Minimal & Safe',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Add parent-folder dirty propagation, auto-hiding Git column, and branch ahead/behind indicator without Pull/Push/Commit commands.',
      pros: ['Zero risk of merge conflicts or auth prompts inside the file manager', 'Tiny diff'],
      cons: ['Still need terminal or IDE for Fetch/Pull/Push'],
      files: ['src/SharpExplorer.Core/Utilities/ExplorerUtilities.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs']
    }
  ],
  'win32-enum-polish': [
    {
      id: 'libraryimport-polish-pack',
      title: 'SHGetLocalizedName + GetCompressedFileSizeW + SMB TTL',
      recommended: true,
      badge: 'NativeAOT Clean',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Use [LibraryImport] for localized desktop.ini folder names (local only), real NTFS allocated size, HKCU/HKLM NoDrives policy mask, and a 30s TTL SMB probe cache.',
      pros: ['Eliminates false-positive chevrons, wrong WOF sizes, and repeat SMB stalls', '100% NativeAOT [LibraryImport] safe'],
      cons: ['Requires checking HasSubfolder asynchronously so listing stays instant'],
      files: ['src/SharpExplorer.Platform.Windows/Win32FileEnumerator.cs', 'src/SharpExplorer.Platform.Windows/Win32NetworkAndDrives.cs', 'src/SharpExplorer.Core/Utilities/FolderSizeScanner.cs']
    },
    {
      id: 'mft-assisted-sizes',
      title: 'Include Optional NTFS MFT Fast Scan Helper',
      recommended: false,
      badge: 'Ultra Fast HDD',
      effort: 'XL',
      risk: 'High',
      aot: 'Check AOT',
      summary: 'Pair the Win32 polish pack with an opt-in elevated helper reading the raw NTFS MFT for near-instant folder sizes on spinning HDDs.',
      pros: ['Blazing fast whole-drive scans on large NTFS volumes'],
      cons: ['Requires Scheduled Task elevation helper and strict security auditing'],
      files: ['src/SharpExplorer.Platform.Windows/Win32FileEnumerator.cs', 'src/SharpExplorer.ElevationHelper/Program.cs']
    }
  ],
  'local-name-index-usn': [
    {
      id: 'soa-unmanaged-usn',
      title: 'Flat SoA NameIndex (9 B/entry) + Unprivileged USN',
      recommended: true,
      badge: 'Rustyfiles Parity',
      effort: 'XL',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Store parentIds/nameIds/attrs in flat primitive arrays + deduplicated UTF-8 byte arena, synced at startup with FSCTL_READ_UNPRIVILEGED_USN_JOURNAL (no admin required).',
      pros: ['Sub-second searches across millions of files with tiny GC impact', 'Zero third-party dependency required'],
      cons: ['Substantial engineering effort (binary snapshot, delta sync, USB release)'],
      files: ['src/SharpExplorer.Core/Search/NameIndex.cs', 'src/SharpExplorer.Platform.Windows/UsnJournalReader.cs', 'src/SharpExplorer.Platform.Windows/DriveIndexerService.cs']
    },
    {
      id: 'everything-first-defer-index',
      title: 'Rely on Everything IPC First, Defer Built-In Index',
      recommended: false,
      badge: 'Zero RAM Overhead',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Skip maintaining a duplicate RAM index in SharpExplorer and delegate instant whole-drive lookups to Feature #17 (Everything IPC) when installed.',
      pros: ['Zero background indexing CPU/disk or RAM duplication', 'Fastest path to sub-second search'],
      cons: ['Falls back to recursive BFS walk if Everything is not installed'],
      files: ['src/SharpExplorer.Platform.Windows/EverythingIpcClient.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'everything-ipc': [
    {
      id: 'wm-copydata-query2w',
      title: 'Direct WM_COPYDATA QUERY2W (Zero SDK DLL)',
      recommended: true,
      badge: 'Zero Dependency',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Talk directly to Everything 1.4/1.5a via message-only HWND + SendMessageTimeoutW (1500ms, 64 MiB cap) for batched parent: folder sizes and optional search.',
      pros: ['No external Everything64.dll redistribution needed', 'Matches rustyfiles proven protocol and timeout safety'],
      cons: ['Requires careful binary bounds validation when parsing COPYDATASTRUCT'],
      files: ['src/SharpExplorer.Platform.Windows/EverythingIpcClient.cs', 'src/SharpExplorer.Core/Settings/AppSettings.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'everything-cli-es',
      title: 'Shell Out to es.exe CLI Wrapper',
      recommended: false,
      badge: 'Simplest Code',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Detect es.exe on PATH and stream stdout lines for folder sizes and search results with cancellation.',
      pros: ['~60 LOC managed wrapper with zero Win32 message-only window code'],
      cons: ['Requires users to separately install es.exe; higher process-spawn latency'],
      files: ['src/SharpExplorer.Platform.Windows/EverythingCliClient.cs']
    }
  ],
  'search-kinds-aqs-path': [
    {
      id: 'unified-filter-plus-real-path',
      title: 'CompiledFilter kind:/tag:/NFC + Real SortKey.Path',
      recommended: true,
      badge: 'Core First',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Expand CompiledFilter with zero-alloc kind: lookup tables, tag: predicate hooks, ASCII-fast NFD→NFC normalization, real SortKey.Path column sorting, and 10-item Search History.',
      pros: ['Works identically in live filter and recursive search', 'Zero Windows service dependency'],
      cons: ['Full-text content: queries require optional Windows Search backend'],
      files: ['src/SharpExplorer.Core/Listing/FolderCatalog.cs', 'src/SharpExplorer.Core/Settings/AppSettings.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs']
    },
    {
      id: 'add-wsearch-oledb',
      title: 'Add Windows Search SystemIndex for content:',
      recommended: false,
      badge: 'Full-Text AQS',
      effort: 'L',
      risk: 'Medium',
      aot: 'Check AOT',
      summary: 'On Enter submit, rewrite content: queries to System.Search.Contents: against Windows Search OLE DB, falling back gracefully if disabled.',
      pros: ['Instant indexed full-text search across PDF/DOCX/TXT/source files'],
      cons: ['OLE DB COM binding needs careful NativeAOT trimming verification'],
      files: ['src/SharpExplorer.Platform.Windows/WindowsSearchClient.cs', 'src/SharpExplorer.Core/Listing/FolderCatalog.cs']
    },
    {
      id: 'ripgrep-content-scanner',
      title: 'Lightweight Streaming / rg.exe Content Search',
      recommended: false,
      badge: 'Cross-Platform',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Execute content: queries inside the active folder via managed streaming line search (or optional rg.exe if found on PATH).',
      pros: ['Finds unindexed source code & log files accurately', 'Works on macOS/Linux too'],
      cons: ['Slower than Windows Search on huge binary document trees'],
      files: ['src/SharpExplorer.Core/Search/ContentSearcher.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'fast-ntfs-recycle-and-view': [
    {
      id: 'virtual-recycle-view-plus-settings',
      title: 'Direct $I/$R Recycle Bin Viewer + BitBucket Settings',
      recommended: true,
      badge: 'Blazing Fast',
      effort: 'L',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Add LocationKind.RecycleBin parsing all volumes\' $I/$R entries off-UI (Restore via direct rename, Empty, drag-out), plus per-volume MaxCapacity/NukeOnDelete settings dialog.',
      pros: ['Handles 130k+ deleted items smoothly off-UI', 'Builds directly on the RecycleToBin engine already shipped'],
      cons: ['Must handle Group Policy locked BitBucket keys gracefully'],
      files: ['src/SharpExplorer.Platform.Windows/RecycleBinService.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs', 'src/SharpExplorer.App/Dialogs/RecycleBinSettingsDialog.cs']
    },
    {
      id: 'shell-recycle-folder-enum',
      title: 'IShellFolder (FOLDERID_RecycleBinFolder) Enumerator',
      recommended: false,
      badge: 'OS Native',
      effort: 'M',
      risk: 'Medium',
      aot: 'Check AOT',
      summary: 'Enumerate Recycle Bin items through Windows Shell COM interfaces rather than parsing $I/$R binary headers directly.',
      pros: ['Automatically respects any third-party bin handlers'],
      cons: ['Noticeably slower on tens of thousands of deleted items'],
      files: ['src/SharpExplorer.Platform.Windows/ShellRecycleBinProvider.cs']
    }
  ],
  'ifileoperation-uac-fallback': [
    {
      id: 'generated-com-ifileop',
      title: 'Manual Vtable / [GeneratedComInterface] IFileOperation',
      recommended: true,
      badge: 'Zero External Proc',
      effort: 'L',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Bind IFileOperation & IShellItem via explicit unsafe vtable calls (matching Win32DragDropHelper) on StaLane.Shell with SetOwnerWindow(mainHwnd) and engine_guard timeout.',
      pros: ['Cohesive single UAC prompt centered directly above SharpExplorer', 'Zero reflection — proven NativeAOT pattern in this repo'],
      cons: ['Verbose COM vtable index verification required'],
      files: ['src/SharpExplorer.Platform.Windows/ShellFileOperationService.cs', 'src/SharpExplorer.Platform.Windows/FastCopyEngine.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'shfileop-fallback',
      title: 'SHFileOperationW Wrapper (Simpler C Struct)',
      recommended: false,
      badge: 'Simpler Interop',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Use SHFileOperationW (already used as recycle fallback) with hwnd = mainHwnd for blocked whole-root copy/move/delete elevation.',
      pros: ['Much simpler interop and fast to ship'],
      cons: ['Legacy API; less fine-grained progress/undo control than IFileOperation'],
      files: ['src/SharpExplorer.Platform.Windows/ShellFileOperationService.cs']
    }
  ],
  'file-in-use-dialog': [
    {
      id: 'rm-plus-cwd-grouped-dialog',
      title: 'Restart Manager + PEB CWD Walk + Escalating Dialog',
      recommended: true,
      badge: 'Handles Folders',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Wire the already-AOT-safe RestartManagerInspector, add read-only CWD inspection for locked folders, group by app name, and escalate WM_CLOSE (5s) → Force Close.',
      pros: ['Catches PowerShell/cmd terminals blocking folder deletion', 'Protects Explorer/system/self PIDs strictly'],
      cons: ['PEB CWD reading requires extra win32 care for 32-bit WoW64 processes'],
      files: ['src/SharpExplorer.Platform.Windows/RestartManagerInspector.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'rm-readonly-inspector-first',
      title: 'Wire Existing RestartManagerInspector + Retry/Skip Only',
      recommended: false,
      badge: 'Quick Safe Win',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Surface the existing [LibraryImport] RestartManagerInspector inside a clean modal naming locking apps with WM_CLOSE, Retry, and Skip (no TerminateProcess).',
      pros: ['Ships in hours with zero risky process-termination code', 'Immediately eliminates dead code'],
      cons: ['Misses terminal CWD locks on empty folders'],
      files: ['src/SharpExplorer.App/Dialogs/AppDialogs.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'transfer-resilience-status-center': [
    {
      id: 'status-center-50ms-sparkline',
      title: 'Live 50ms Timer + Pause/Resume + Journal + ITaskbarList3',
      recommended: true,
      badge: 'Best Polish',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Add DispatcherTimer running strictly while OperationQueue.WantsTick is true (0% idle CPU), Pause/Resume button, rolling sparkline, startup FindInterrupted journal prompt, No-Room preflight, and ITaskbarList3.',
      pros: ['Fixes silent non-animating progress bars and dead Resume dialog', '0% CPU cost when idle'],
      cons: ['Need careful cancellation cleanup when closing during paused state'],
      files: ['src/SharpExplorer.Core/Operations/TransferEngine.cs', 'src/SharpExplorer.Platform.Windows/FastCopyEngine.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'teracopy-floating-card',
      title: 'Add Detachable Floating Transfer Card Window',
      recommended: false,
      badge: 'Always Visible',
      effort: 'L',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Pair the live Status Center with an optional always-on-top mini transfer window displaying speed, ETA, sparkline, and inline conflicts even when SharpExplorer is unfocused.',
      pros: ['Great when monitoring multi-GB backups across other apps'],
      cons: ['Extra window lifecycle and multi-DPI positioning management'],
      files: ['src/SharpExplorer.App/Views/TransferCardWindow.axaml', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'enhanced-conflict-dialog': [
    {
      id: 'bulk-strip-plus-copyas',
      title: 'Bulk Strip + Timestamps + Smart Newer + Copy As',
      recommended: true,
      badge: 'Clean & Complete',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Upgrade ShowConflictDialogAsync with Replace All / Skip All / Keep Both / Replace Older Only pills, formatted dates + green Newer badge, and inline ConflictChoice.Rename TextBox.',
      pros: ['Activates already-existing ConflictChoice.Rename in Core', 'Handles 200+ conflicts effortlessly with one click'],
      cons: ['No inline image thumbnails inside conflict rows yet'],
      files: ['src/SharpExplorer.App/Dialogs/AppDialogs.cs', 'src/SharpExplorer.Platform.Windows/FastCopyEngine.cs']
    },
    {
      id: 'visual-media-conflict-thumbs',
      title: 'Side-by-Side Image Thumbnail Diff in Conflict Rows',
      recommended: false,
      badge: 'Visual Compare',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Extend the enhanced conflict dialog to lazily load 48px source & destination thumbnails for conflicting photos and videos.',
      pros: ['Instantly tells apart resized or cropped duplicates before replacing'],
      cons: ['Async thumbnail decoding adds complexity inside modal dialog'],
      files: ['src/SharpExplorer.App/Dialogs/AppDialogs.cs', 'src/SharpExplorer.App/Services/ThumbnailService.cs']
    }
  ],
  'inline-rename-multi-flatten-redo': [
    {
      id: 'unify-f2-plus-multi-inline',
      title: 'Route F2 to InlineEditBox + Live Multi-Rename Tokens',
      recommended: true,
      badge: 'Natural Explorer',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Reuse the shipped InlineEditBox (already live for slow double-click!) for F2 and context-menu Rename, plus live mirrored token editing when >=2 items are selected, WarnExtensionChange, and Duplicate (Ctrl+Alt+D).',
      pros: ['Zero modal dialog interruptions on F2', 'Reuses shipped case-only NTFS rename, UndoStack, and Pins follow'],
      cons: ['Requires careful LostFocus handling when opening the warning prompt'],
      files: ['src/SharpExplorer.Core/Rename/RenameEngine.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'f2-inline-single-bulk-multi',
      title: 'F2 Inline for 1 Item, BulkRenameDialog for >=2 Items',
      recommended: false,
      badge: 'Simpler UX',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Use InlineEditBox for single-item F2 and launch the existing BulkRenameDialog automatically whenever >=2 items are selected.',
      pros: ['Reuses existing BulkRenameDialog with zero new floating token bar', 'Tiny, predictable change'],
      cons: ['No live mirrored inline multi-rename right inside the list'],
      files: ['src/SharpExplorer.App/Views/MainWindow.axaml.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs']
    }
  ],
  'file-shelf': [
    {
      id: 'collapsible-corner-drawer',
      title: 'Collapsible Bottom-Left Shelf Drawer (Ctrl+Shift+S)',
      recommended: true,
      badge: 'Low Clutter',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Keep a hidden-until-used drawer accepting drag-drop, auto-pruning deleted files off-thread, and dispatching Copy/Move All via StartTransferAsync.',
      pros: ['Zero permanent sidebar space consumed when unused', 'Persists cleanly across tabs and folder navigation'],
      cons: ['Needs overlay positioning so it never covers the bottom file row'],
      files: ['src/SharpExplorer.Core/Operations/FileShelfStore.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'sidebar-docked-basket',
      title: 'Docked Section Inside Left Sidebar',
      recommended: false,
      badge: 'Zero Overlap',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Render the Shelf as a collapsible section inside the existing left sidebar right beneath Pins.',
      pros: ['Never overlaps FileCanvas rows or scrollbars', 'Reuses sidebar drop-target helpers'],
      cons: ['Hidden when sidebar is collapsed'],
      files: ['src/SharpExplorer.Core/Operations/FileShelfStore.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'native-context-menu-sta': [
    {
      id: 'fluent-plus-classic-bridge',
      title: 'Fast Fluent Menu + "Show more options" Classic STA',
      recommended: true,
      badge: 'Win11 Best',
      effort: 'XL',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Add Win32 message pump to StaDispatcher, keep a snappy Win11 Fluent menu with quick-action icon row + lazy Send To/Open With, and bridge "Show more options" (Shift+RC) to native IContextMenu on a leak-and-replace Menu STA.',
      pros: ['Instant right-click feel with full 7-Zip/Git/VS Code compatibility', 'Hung shell extensions (>3s) cannot freeze or crash the app'],
      cons: ['Requires full COM vtable wrappers for IContextMenu 1/2/3'],
      files: ['src/SharpExplorer.Platform.Windows/StaDispatcher.cs', 'src/SharpExplorer.Platform.Windows/NativeContextMenuService.cs', 'src/SharpExplorer.Platform.Windows/SendToService.cs']
    },
    {
      id: 'fluent-only-plus-sendto',
      title: 'Custom Avalonia Fluent Menu + Send To / Open With Only',
      recommended: false,
      badge: 'Ultra Stable',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Skip hosting third-party in-process shell extension DLLs and instead add the Win11 icon bar, Open With, and OLE Send To submenus inside Avalonia.',
      pros: ['100% immune to buggy third-party shell extension crashes', 'Much faster to implement and cross-platform friendly'],
      cons: ['Third-party context verbs (e.g., 7-Zip, TortoiseGit) won\'t appear'],
      files: ['src/SharpExplorer.Platform.Windows/SendToService.cs', 'src/SharpExplorer.Platform.Windows/OpenWithService.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'right-drag-deferred-dnd': [
    {
      id: 'shipped-core-dnd',
      title: 'Core Left/Right Drag-and-Drop Engine (Shipped)',
      recommended: false,
      implemented: true,
      badge: 'Implemented ✓',
      effort: 'L',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Full left/right-mouse drag-and-drop with bolded right-drag drop menu at drop point, volume-aware Copy/Move defaults, IShellLinkW .lnk creation, PlainDrag settings UI, and recursive AllowDrop across Canvas, Dual-Pane, Sidebar, Folder Tree, Pins, Tabs, and Breadcrumbs.',
      pros: ['Already shipped and passing 58/58 unit tests in workspace', 'Matches Windows Explorer same-drive Move / cross-drive Copy / same-folder Copy defaults'],
      cons: ['Deferred archive virtual-stream drag-out & relative PIDL binding remain optional follow-ups'],
      files: ['src/SharpExplorer.Core/Operations/DragDropPolicy.cs', 'src/SharpExplorer.Platform.Windows/Win32DragDropHelper.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'shipped-plus-deferred-stream',
      title: 'Keep Shipped DnD + Add Deferred Archive IDataObject',
      recommended: true,
      badge: 'Recommended Next',
      effort: 'M',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Build on the shipped left/right drag, bolded menu, and IShellLinkW .lnk engine by adding a COM IDataObject emitting CFSTR_FILEDESCRIPTORW/CFSTR_FILECONTENTS lazily on GetData.',
      pros: ['Instant drag start out of large ZIP/TAR archives without pre-extracting', 'Never extracts bytes if user drops nowhere or cancels'],
      cons: ['Requires careful COM IStream lifetime across external drop targets'],
      files: ['src/SharpExplorer.Platform.Windows/ShellDragDropService.cs', 'src/SharpExplorer.Archives/ArchiveBrowser.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs']
    },
    {
      id: 'temp-extract-on-dragout',
      title: 'Bounded Temp Extract Before Drag-Out (Simple)',
      recommended: false,
      badge: 'Quick Win',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Extract selected archive entries (capped at 64 MiB via existing ExtractEntryToTemp) to temp before initiating standard CF_HDROP drag.',
      pros: ['Works with every target app (including apps that ignore virtual streams)', 'Tiny code footprint'],
      cons: ['Blocks briefly during extraction; unsuitable for multi-GB archive entries'],
      files: ['src/SharpExplorer.Archives/ArchiveBrowser.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs']
    }
  ],
  'ole-clipboard-virtual-files': [
    {
      id: 'full-ole-clipboard-sta',
      title: 'Full NativeAOT OLE Clipboard (CF_HDROP + CIDA + Virtual)',
      recommended: true,
      badge: 'Full Interop',
      effort: 'L',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Implement [LibraryImport] OpenClipboard (10×15ms retry) on Clipboard STA writing CF_HDROP, Preferred DropEffect, FileNameW, and CIDA, plus reading virtual IStream files & text/images.',
      pros: ['Full two-way Explorer copy/cut/paste and Outlook/RDP attachment pasting', 'Text-before-image priority prevents Excel screenshot bugs'],
      cons: ['Requires careful HGLOBAL ownership and COM IStream cleanup'],
      files: ['src/SharpExplorer.Platform.Windows/OleClipboardService.cs', 'src/SharpExplorer.Platform.Windows/VirtualFilesReader.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'cf-hdrop-first-staged',
      title: 'CF_HDROP + Preferred DropEffect First (Staged)',
      recommended: false,
      badge: 'Fast P0 Fix',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Replace the private _clipboard tuple immediately with CF_HDROP + Preferred DropEffect, deferring Outlook virtual streams and Paste Image to a second pass.',
      pros: ['Fixes Explorer copy/cut/paste interop quickly with minimal risk', 'Unblocks cut-mark clipboard sequence tracking'],
      cons: ['No Outlook attachment or screenshot paste yet'],
      files: ['src/SharpExplorer.Platform.Windows/OleClipboardService.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'rich-properties-acl-sigs': [
    {
      id: '4-tab-core-plus-native-link',
      title: '4 High-Value Tabs First + "Windows Properties…" Link',
      recommended: true,
      badge: 'High Value',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Build PropertiesWindow with General (MOTW Unblock), Security (ACL viewer/editor), Digital Signatures (WinVerifyTrust), and Hashes (SHA-384/512 + Copy + Verify), plus STA SHObjectProperties link.',
      pros: ['Covers 95% of real-world inspection needs cleanly', 'Moves SHObjectProperties off the UI thread immediately'],
      cons: ['Shortcut/Compatibility/Sharing tabs fall back to native dialog initially'],
      files: ['src/SharpExplorer.Platform.Windows/Win32NetworkAndDrives.cs', 'src/SharpExplorer.App/Dialogs/PropertiesWindow.cs', 'src/SharpExplorer.Core/Utilities/ExplorerUtilities.cs']
    },
    {
      id: 'full-9-tab-properties',
      title: 'Full 9-Tab In-App Properties Parity',
      recommended: false,
      badge: 'Complete UI',
      effort: 'XL',
      risk: 'Medium',
      aot: 'Check AOT',
      summary: 'Implement all 9 tabs (General, Shortcut, Compatibility, Security, Details, Signatures, Sharing, Customize, Hashes) natively inside Avalonia.',
      pros: ['Consistent dark/light fluent UI for every single property sheet'],
      cons: ['Large effort duplicating obscure Windows Sharing/Compatibility tabs'],
      files: ['src/SharpExplorer.App/Dialogs/PropertiesWindow.cs', 'src/SharpExplorer.Platform.Windows/SecurityAclService.cs']
    }
  ],
  'open-with-rules-share': [
    {
      id: 'shassoc-plus-openrules-share',
      title: 'SHAssocEnumHandlers + App-Local Open Rules + Share',
      recommended: true,
      badge: 'Dev Friendly',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Query Open With handlers off-UI with TTL cache, check AppSettings.OpenRules before OpenWithDefault (zero registry changes), and wire WinRT IDataTransferManagerInterop Share UI.',
      pros: ['Override .md/.json/.png double-click safely without touching HKCU', 'Instant hover on Open With submenu'],
      cons: ['Share Sheet WinRT interop is Windows-only'],
      files: ['src/SharpExplorer.Platform.Windows/OpenWithService.cs', 'src/SharpExplorer.Platform.Windows/ShareSheetService.cs', 'src/SharpExplorer.Core/Settings/AppSettings.cs']
    },
    {
      id: 'openrules-and-openwith-no-share',
      title: 'Open With + Open Rules Only (Skip Share Sheet)',
      recommended: false,
      badge: 'Simpler',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Implement OpenWithService and app-local Open Rules, skipping WinRT Share Sheet interop.',
      pros: ['Avoids WinRT interop boilerplate for minimal desktop workflows'],
      cons: ['No Win11 Nearby/Mail Share Sheet button'],
      files: ['src/SharpExplorer.Platform.Windows/OpenWithService.cs', 'src/SharpExplorer.Core/Settings/AppSettings.cs']
    }
  ],
  'safe-usb-eject-reconnect': [
    {
      id: 'cfgmgr32-autorelease',
      title: 'CM_Request_Device_EjectW + Auto Tab/Watcher Release',
      recommended: true,
      badge: 'Zero Self-Block',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Move tabs off target drive to Home, dispose IncrementalWatcher handles, then call [LibraryImport] cfgmgr32.dll CM_Request_Device_EjectW with readable PNP_VETO_TYPE notices and Reconnect card.',
      pros: ['SharpExplorer never blocks its own eject', 'Clean greyed-out "Safe to remove" card with Reconnect'],
      cons: ['Force-stop of third-party lockers needs optional elevation helper'],
      files: ['src/SharpExplorer.Platform.Windows/DeviceEjectService.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'ioctl-storage-eject-only',
      title: 'Basic IOCTL_STORAGE_EJECT_MEDIA (No DevNode Stop)',
      recommended: false,
      badge: 'Minimal',
      effort: 'S',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Issue volume lock/dismount/eject IOCTL directly after releasing local handles without SetupAPI parent devnode traversal.',
      pros: ['Simpler P/Invoke surface'],
      cons: ['Less reliable on multi-LUN hubs and USB SSD enclosures than cfgmgr32'],
      files: ['src/SharpExplorer.Platform.Windows/DeviceEjectService.cs']
    }
  ],
  'default-fm-cli-neighbours': [
    {
      id: 'pipe-cli-jumplist-first',
      title: 'Single-Instance SID Pipe + /select, CLI + Jump List',
      recommended: true,
      badge: 'Safe First Step',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Add user-SID NamedPipeServerStream forwarding folder paths, /select,<path>, and shell: URIs to the running window, plus taskbar Jump List and sorted Photos Neighbours.',
      pros: ['Zero registry modification risk', 'Instant single-instance tab reuse from scripts/IDEs'],
      cons: ['Win+E / Explorer replacement comes in an optional toggle'],
      files: ['src/SharpExplorer.App/Program.cs', 'src/SharpExplorer.Platform.Windows/SingleInstancePipe.cs', 'src/SharpExplorer.Platform.Windows/Win32NetworkAndDrives.cs']
    },
    {
      id: 'full-hkcu-default-fm',
      title: 'Include HKCU Default File Manager (Win+E / Folders)',
      recommended: false,
      badge: 'Full Replacement',
      effort: 'L',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Also register per-user HKCU folder verbs, Win+E CLSID override, Recycle Bin, and auto-heal on exe move with a prominent one-click Restore Explorer button.',
      pros: ['Makes SharpExplorer the system-wide default without admin rights'],
      cons: ['Must guard carefully against non-folder shell applet ping-pong'],
      files: ['src/SharpExplorer.Platform.Windows/DefaultFileManagerReg.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs', 'src/SharpExplorer.App/Program.cs']
    }
  ],
  'open-save-dialog-elevation': [
    {
      id: 'defer-optional-addons',
      title: 'Separate Optional Installer Projects (Milestone 5+)',
      recommended: true,
      badge: 'Clean Core',
      effort: 'XL',
      risk: 'High',
      aot: 'Full AOT',
      summary: 'Keep SharpExplorer.DialogHook (NativeAOT COM DLL) and SharpExplorer.ElevationHelper (strictly whitelisted SID-ACL pipe) as opt-in companion projects outside core.',
      pros: ['Core file manager stays lightweight with zero third-party process hooking', 'Explicit opt-in installer choice'],
      cons: ['Delayed until after core explorer features are complete'],
      files: ['src/SharpExplorer.DialogHook/', 'src/SharpExplorer.ElevationHelper/', 'src/SharpExplorer.App/Views/PickerWindow.axaml']
    },
    {
      id: 'dialog-hook-only-no-elevate',
      title: 'Open/Save Dialog Hook Only (Skip Elevation Helper)',
      recommended: false,
      badge: 'Lower Security Risk',
      effort: 'L',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Ship the IFileOpenDialog/IFileSaveDialog picker hook with open-tab quick jumps & per-app pinned folders, relying on standard UAC prompts for admin ops.',
      pros: ['Avoids maintaining a persistent elevated Scheduled Task binary'],
      cons: ['No silent MFT scanning on HDDs'],
      files: ['src/SharpExplorer.DialogHook/', 'src/SharpExplorer.App/Views/PickerWindow.axaml']
    }
  ],
  'multi-format-archive-vfs': [
    {
      id: 'managed-sharpcompress-vfs',
      title: 'LocationKind.Archive + AOT-Verified Managed Readers',
      recommended: true,
      badge: 'Cross-Platform',
      effort: 'L',
      risk: 'Medium',
      aot: 'Check AOT',
      summary: 'Introduce canonical LocationKind.Archive (outer::inner) in Core and dispatch ZIP, 7z, RAR, TAR.gz/zst/xz/bz2, ISO/UDF, and split .001 streams via managed readers verified for trimming.',
      pros: ['Zero native DLL bundling; works on Windows/macOS/Linux', 'Clean breadcrumb & Back/Forward VFS model'],
      cons: ['RAR5 / 7z LZMA2 speed can trail native C/Rust decoders'],
      files: ['src/SharpExplorer.Core/Model/Location.cs', 'src/SharpExplorer.Archives/ArchiveBrowser.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'native-7z-dll-interop',
      title: 'Bundle Native 7z.dll / libarchive via [LibraryImport]',
      recommended: false,
      badge: 'Fastest Decode',
      effort: 'L',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Keep built-in managed ZIP/TAR and delegate .7z/.rar/.iso/.tar.zst/.001 to bundled native library bindings (with managed fallback).',
      pros: ['Near-native decompression speed and broadest format coverage'],
      cons: ['Larger per-OS distribution and native binary update burden'],
      files: ['src/SharpExplorer.Archives/Native7zReader.cs', 'src/SharpExplorer.Archives/ArchiveBrowser.cs']
    },
    {
      id: 'zip-tar-plus-7z-cli',
      title: 'ZIP/TAR Built-In + Detect Installed 7z.exe CLI',
      recommended: false,
      badge: 'Tiny Binary',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Keep NativeAOT binary spotless by calling user\'s installed 7z.exe (`l -slt` / `x -so`) for .7z/.rar/.iso/.001.',
      pros: ['Zero extra NuGet dependencies or licensing concerns', 'Fastest time to working .7z/.rar browsing'],
      cons: ['Requires 7-Zip installed on the machine'],
      files: ['src/SharpExplorer.Archives/ArchiveBrowser.cs', 'src/SharpExplorer.Archives/SevenZipCliAdapter.cs']
    }
  ],
  'archive-create-edit-extract-ui': [
    {
      id: 'wire-existing-plus-smart-extract',
      title: 'Wire CreateZip/ExtractZipSafe + Smart Extract + Session Passwords',
      recommended: true,
      badge: 'Instant Value',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Hook context menu "Compress…" and 4-mode Extract submenu (Smart Extract default) straight to OperationQueue, add ArchiveCreateDialog, and keep an in-memory password cache.',
      pros: ['Activates existing ArchiveBrowser code immediately', 'Prevents accidental 100-loose-file extract clutter'],
      cons: ['In-place edit rewrite only for ZIP/TAR initially'],
      files: ['src/SharpExplorer.Archives/ArchiveBrowser.cs', 'src/SharpExplorer.App/Dialogs/ArchiveCreateDialog.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'full-inplace-edit-rewrite',
      title: 'Include Atomic .part In-Place Add/Delete/Rename',
      recommended: false,
      badge: 'Full Archive IDE',
      effort: 'L',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Extend archive actions with drag-in Add, F2 Rename, and Delete inside ZIP/TAR archives without recompressing untouched entries.',
      pros: ['True folder-like editing inside archives'],
      cons: ['More edge cases with solid 7z blocks and password preservation'],
      files: ['src/SharpExplorer.Archives/ArchiveEditor.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'rich-quick-preview-wide-dock': [
    {
      id: 'unified-inproc-rich-preview',
      title: 'Unified In-Process RichPreviewView + Bottom Wide Dock',
      recommended: true,
      badge: 'Fastest Open',
      effort: 'L',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Merge QuickPreviewPanel (Space) and right PreviewPaneBorder into RichPreviewView: zoom/pan image+EXIF, syntax-highlighted code, hex viewer, 2-file LCS diff, WinRT PDF, and Right/Bottom-Wide dock.',
      pros: ['Instant <25ms Spacebar open with arrow-key stepping', 'Eliminates duplicate preview code paths'],
      cons: ['Video decoding still leans on external ffmpeg for playback'],
      files: ['src/SharpExplorer.App/Views/RichPreviewView.axaml.cs', 'src/SharpExplorer.Core/Cache/FileDiffEngine.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'out-of-proc-preview-host',
      title: 'Out-of-Process Preview Helper (DirectLook Style)',
      recommended: false,
      badge: 'Crash Isolated',
      effort: 'XL',
      risk: 'High',
      aot: 'Full AOT',
      summary: 'Run heavy media/RAW/PDF decoders in a separate child process so a malformed video codec can never destabilize SharpExplorer.',
      pros: ['Maximum stability and memory isolation', 'Could hook Explorer/Desktop Spacebar too'],
      cons: ['Complex IPC window embedding and higher startup latency'],
      files: ['src/SharpExplorer.PreviewHost/', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'quicklook-seer-bridge',
      title: 'QuickLook / Seer External Spacebar Bridge First',
      recommended: false,
      badge: 'Zero Bloat',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Add an optional toggle forwarding Spacebar to installed QL-Win QuickLook or Seer over their named pipes while keeping the built-in right Preview Pane.',
      pros: ['~80 LOC implementation with rich community plugin support'],
      cons: ['Requires third-party app installed; doesn\'t add bottom wide dock'],
      files: ['src/SharpExplorer.Platform.Windows/QuickLookBridge.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'two-tier-gpu-thumb-cache': [
    {
      id: 'skbitmap-lru-plus-fnv-disk-shell',
      title: 'Disposable SKBitmap LRU + FNV-1a Disk + Shell Fallback',
      recommended: true,
      badge: 'Low GC Pressure',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Replace managed byte[] copies with explicitly disposed SKBitmap/WriteableBitmap LRU, add 16-byte FNV-1a integrity headers + 512 MB cap on disk, and query IShellItemImageFactory for PDF/RAW/PSD.',
      pros: ['Cuts Gen2 GC pressure sharply on 2,000+ photo folders', 'Regenerates corrupted cache entries automatically'],
      cons: ['Careful disposal queue required to avoid racing active Skia draws'],
      files: ['src/SharpExplorer.Core/Cache/ThumbnailCache.cs', 'src/SharpExplorer.App/Services/ThumbnailService.cs', 'src/SharpExplorer.Platform.Windows/ShellThumbnailProvider.cs']
    },
    {
      id: 'jpeg-q85-disk-header-only',
      title: 'Add FNV-1a Header & 512 MB Eviction Only',
      recommended: false,
      badge: 'Minimal Change',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Keep current decoder pipeline and simply add zero-alloc Span ComputeKey, FNV-1a disk headers, and background disk cache pruning.',
      pros: ['Very small, low-risk patch'],
      cons: ['No PDF/RAW/Office shell thumbnails or reduced managed byte[] LRU'],
      files: ['src/SharpExplorer.Core/Cache/ThumbnailCache.cs', 'src/SharpExplorer.App/Services/ThumbnailService.cs']
    }
  ],
  'treemap-duplicate-finder': [
    {
      id: 'skia-treemap-plus-3stage-dupes',
      title: 'Skia TreemapCanvas + 3-Stage Duplicate Finder Tab',
      recommended: true,
      badge: 'Zero Re-Scan',
      effort: 'L',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Add pure SquarifiedTreemap flat RectF layout rendered in Skia + 3-stage Size → 64 KiB → SHA-256 DuplicateFinder sharing FolderSizeWindow\'s already-scanned tree.',
      pros: ['Switching Tree / Treemap / Duplicates takes zero extra disk walks', 'Routes deletes through shipped Recycle Bin safely'],
      cons: ['Re-verifies size/mtime before deleting each duplicate'],
      files: ['src/SharpExplorer.Core/Utilities/SquarifiedTreemap.cs', 'src/SharpExplorer.Core/Utilities/DuplicateFinder.cs', 'src/SharpExplorer.App/Controls/TreemapCanvas.cs']
    },
    {
      id: 'dupes-first-defer-treemap',
      title: 'Ship Duplicate Finder Tab First, Treemap Later',
      recommended: false,
      badge: 'Practical Win',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Add DuplicateFinderEngine (Size → 64 KiB → SHA-256) with "Keep newest" auto-select inside FolderSizeWindow before building the custom Skia Treemap.',
      pros: ['Immediately reclaims gigabytes using existing UI primitives'],
      cons: ['Visual treemap lands in a follow-up step'],
      files: ['src/SharpExplorer.Core/Utilities/DuplicateFinder.cs', 'src/SharpExplorer.App/Dialogs/FolderSizeWindow.cs']
    }
  ],
  'ftp-sftp-remote-fs': [
    {
      id: 'separate-remote-sftp-first',
      title: 'SharpExplorer.Remote (SFTP First + known_hosts)',
      recommended: true,
      badge: 'Secure & Modular',
      effort: 'L',
      risk: 'Medium',
      aot: 'Check AOT',
      summary: 'Extend IPlatformServices with IRemoteFileSystem, build an optional SharpExplorer.Remote project starting with SFTP + strict SHA-256 known_hosts dialog + queued transfers.',
      pros: ['Keeps core binary clean if remote is unused', 'Strict SSH host-key verification and session-only secrets'],
      cons: ['FTP/FTPS lands in a follow-up; SFTP library must be trim-tested'],
      files: ['src/SharpExplorer.Platform.Abstractions/IPlatformServices.cs', 'src/SharpExplorer.Remote/', 'src/SharpExplorer.App/Dialogs/SftpConnectDialog.cs']
    },
    {
      id: 'wininet-ftp-plus-sftp',
      title: 'Both Native WinINet FTP + SFTP Together',
      recommended: false,
      badge: 'Full Parity',
      effort: 'XL',
      risk: 'Medium',
      aot: 'Check AOT',
      summary: 'Ship passive FTP/FTPS via system proxy alongside SFTP and same-server cut/paste move optimization.',
      pros: ['Covers legacy NAS/router FTP servers out of the box'],
      cons: ['Two protocol stacks and auth flows to test simultaneously'],
      files: ['src/SharpExplorer.Remote/', 'src/SharpExplorer.App/Dialogs/SftpConnectDialog.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'tags-aliases-ui-persistence': [
    {
      id: 'central-tags-json',
      title: 'Central %AppData%\\SharpExplorer\\tags.json + @Aliases UI',
      recommended: true,
      badge: 'Portable & Fast',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Persist tags & @aliases in source-gen JSON, add safe local-only startup pruning, draw 6px corner color dots zero-alloc, wire boolean tag: filter, and add @ address autocomplete.',
      pros: ['Works identically on NTFS, FAT32, exFAT, and network drives', 'Builds on already-fixed FollowMoveOrRename descendant rewrite'],
      cons: ['Moves made outside SharpExplorer in Explorer won\'t update tags'],
      files: ['src/SharpExplorer.Core/Model/TagAndPinStore.cs', 'src/SharpExplorer.Core/Listing/FolderCatalog.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs']
    },
    {
      id: 'ntfs-ads-mirror',
      title: 'Hybrid: tags.json Primary + Optional NTFS ADS Mirror',
      recommended: false,
      badge: 'Survives Explorer',
      effort: 'L',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Keep tags.json for fast cross-folder Tag virtual views while optionally mirroring tags to an NTFS Alternate Data Stream so external Explorer moves preserve metadata.',
      pros: ['Tags stay attached to files even when moved outside SharpExplorer'],
      cons: ['NTFS-only; ADS may trigger security/sync quirks on cloud drives'],
      files: ['src/SharpExplorer.Core/Model/TagAndPinStore.cs', 'src/SharpExplorer.Platform.Windows/NtfsAdsTagMirror.cs']
    }
  ],
  'in-app-speed-test': [
    {
      id: 'lightweight-race-dialog',
      title: 'Lightweight SpeedTestDialog (Explicit User Trigger)',
      recommended: true,
      badge: 'Fun & Useful',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Add an opt-in dialog in Settings measuring 10k/100k listing, sort/filter, GC allocs, copy, and recycle inside a deterministic temp fixture with animated race bars & Copy Markdown.',
      pros: ['Great visual QA tool for validating regressions quickly', 'Always cleans temp fixtures in finally'],
      cons: ['Slightly duplicates SharpExplorer.Benchmarks CLI runner'],
      files: ['src/SharpExplorer.App/Dialogs/SpeedTestDialog.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs']
    },
    {
      id: 'keep-cli-benchmarks-only',
      title: 'Keep Benchmarks Strictly in CLI Project',
      recommended: false,
      badge: 'Zero App Bloat',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Use tests/SharpExplorer.Benchmarks (BenchmarkDotNet) for performance verification and keep benchmark harness code out of SharpExplorer.App.',
      pros: ['More accurate statistical isolation than an in-process GUI run', 'Smaller app executable'],
      cons: ['No built-in Settings → Speed Test visual race'],
      files: ['tests/SharpExplorer.Benchmarks/Program.cs']
    }
  ],
  'settings-hub-search-merge': [
    {
      id: 'sidebar-hub-plus-3way-merge',
      title: 'Resizable SettingsHubWindow + Search Pulse + 3-Way Merge',
      recommended: true,
      badge: 'Best UX',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Expose every AppSettings option inside categorized pages with instant search + 3-pulse row highlight, per-page Reset, Export/Import, and JsonNode 3-way baseline merge.',
      pros: ['Two open windows never clobber unrelated setting edits', 'Symlink-safe atomic saves preserve dotfile setups'],
      cons: ['Larger UI layout than the existing 3-card dialog'],
      files: ['src/SharpExplorer.Core/Settings/AppSettings.cs', 'src/SharpExplorer.App/Dialogs/SettingsHubWindow.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'in-tab-settings-page',
      title: 'Open Settings as an In-Tab Page (VS Code Style)',
      recommended: false,
      badge: 'Modern Tab UX',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Render Settings inside the main tab strip at sharp://settings rather than a modal window so users can browse folders and tweak settings side-by-side.',
      pros: ['Non-blocking and feels naturally integrated with multi-tab navigation'],
      cons: ['Slightly more tab-routing plumbing in MainWindow'],
      files: ['src/SharpExplorer.App/Views/SettingsPageView.axaml', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'keymap-toolbar-quick-commands': [
    {
      id: 'keymap-store-first',
      title: 'KeymapStore + Live Recorder + Conflict Check First',
      recommended: true,
      badge: 'Foundation',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Replace the hardcoded OnWindowKeyDown switch with a serializable KeymapStore (live shortcut capture, !Input single-char guard, conflict warning, dynamic tooltip updates).',
      pros: ['Single source of truth for hotkeys and menu/tooltip labels', 'Clean foundation for future Quick Commands'],
      cons: ['Toolbar reordering lands in a second step'],
      files: ['src/SharpExplorer.Core/Settings/KeymapStore.cs', 'src/SharpExplorer.App/Dialogs/SettingsHubWindow.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'bundle-all-three',
      title: 'Keymap + Toolbar Layout + Quick Commands Together',
      recommended: false,
      badge: 'Full Customization',
      effort: 'L',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Build dynamic toolbar construction, drag-reorder/hide/separators, and {folder}/{selection} Quick Commands alongside KeymapStore in Settings Hub.',
      pros: ['Complete Directory Opus-style toolbar tailoring in one pass'],
      cons: ['Larger settings schema and UI complexity'],
      files: ['src/SharpExplorer.Core/Settings/KeymapStore.cs', 'src/SharpExplorer.Core/Settings/AppSettings.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'i18n-rtl-themes-true-mica': [
    {
      id: 'true-mica-plus-bidi-first',
      title: 'True Mica/Acrylic + OLED + UI Scale + RTL Bidi',
      recommended: true,
      badge: 'High Visual Impact',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Switch SeChrome/SeBg to translucent tint when Mica/Acrylic is active (solid fallback off Win11), add OLED Black + 85–125% UI Scale, and remove hardcoded LTR in FileCanvas.',
      pros: ['Instant Win11 visual polish with ~0% extra GPU cost', 'Fixes Arabic/Hebrew filename ordering properly'],
      cons: ['Full community i18n JSON packs deferred to a later pass'],
      files: ['src/SharpExplorer.App/App.axaml', 'src/SharpExplorer.App/App.axaml.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs']
    },
    {
      id: 'add-i18n-and-theme-packs',
      title: 'Include English-Keyed JSON i18n + Theme/Icon Packs',
      recommended: false,
      badge: 'Global Ready',
      effort: 'L',
      risk: 'Medium',
      aot: 'Full AOT',
      summary: 'Layer source-generated JSON localization (zero-cost English fallback) and custom theme/SVG icon-pack loaders on top of True Mica & RTL Bidi.',
      pros: ['Opens SharpExplorer to community translations and custom looks'],
      cons: ['Requires touching every hardcoded UI string across XAML/C#'],
      files: ['src/SharpExplorer.Core/Settings/LocalizationStore.cs', 'src/SharpExplorer.App/App.axaml', 'src/SharpExplorer.App/Controls/FileCanvas.cs']
    }
  ],
  'real-incremental-watcher': [
    {
      id: 'shipped-incremental-patch',
      title: 'Binary-Search Upsert/Remove Watcher Patching (Shipped)',
      recommended: false,
      implemented: true,
      badge: 'Implemented ✓',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'IncrementalWatcher delivers coalesced names (<=256) into MainWindow.ApplyIncrementalWatcherChangesAsync which stats entries off-thread and patches FolderCatalog via UpsertEntry/RemoveEntry while preserving selection and scroll offset.',
      pros: ['Already shipped and covered by unit tests', 'Zero full-folder reload flicker on normal file changes'],
      cons: ['Optional parent-archive watching and self-write suppression remain deferred'],
      files: ['src/SharpExplorer.Core/Listing/FolderCatalog.cs', 'src/SharpExplorer.Platform.Windows/IncrementalWatcher.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'catalog-binary-patch',
      title: 'FolderCatalog.PatchEntries Binary-Search Upsert/Remove',
      recommended: true,
      badge: 'Zero Reload Flicker',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Wire IncrementalWatcher\'s coalesced names (<=256) directly into FolderCatalog.PatchEntries updating _sorted/_visible in-place while preserving selection & scroll offset.',
      pros: ['Eliminates full-folder flicker on 100k-file directories', 'Builds directly on the fixed off-thread ToWatchPath watcher'],
      cons: ['Requires thorough unit testing of sort/filter invariants'],
      files: ['src/SharpExplorer.Core/Listing/FolderCatalog.cs', 'src/SharpExplorer.Platform.Windows/IncrementalWatcher.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'debounced-bg-diff-swap',
      title: 'Background Full Re-Enum + Atomic Selection-Preserving Swap',
      recommended: false,
      badge: 'Ultra Simple',
      effort: 'S',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Keep full background re-enumeration on watcher bursts, but preserve scroll offset and selected paths across the atomic catalog swap.',
      pros: ['Simple and immune to subtle incremental patch desync bugs'],
      cons: ['Higher I/O on huge actively-changing folders'],
      files: ['src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ],
  'posix-parity-uia-state-api': [
    {
      id: 'uia-peer-plus-state-pipe',
      title: 'Lazy FileCanvasAutomationPeer + Opt-In --state JSON Pipe',
      recommended: true,
      badge: 'Accessibility Win',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Expose List/ListItem children lazily only when a screen reader queries GetChildrenCore(), and add an opt-in read-only user-SID --state JSON v1 endpoint.',
      pros: ['Makes SharpExplorer usable with Narrator/NVDA with 0% overhead otherwise', 'Enables scripting & automated QA cleanly'],
      cons: ['macOS/Linux native parity work deferred'],
      files: ['src/SharpExplorer.App/Controls/FileCanvasAutomationPeer.cs', 'src/SharpExplorer.App/Services/StateApiService.cs']
    },
    {
      id: 'posix-trash-and-mounts',
      title: 'Wire PosixTrashService + Native Mount Kinds First',
      recommended: false,
      badge: 'Cross-Platform',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Wire XDG .trashinfo (with cross-device fallback), macOS NSFileManager.trashItemAtURL, and real mount-kind detection inside PosixPlatformServices.',
      pros: ['Brings Linux and macOS file safety closer to Windows'],
      cons: ['Defers UIA screen-reader support on Windows'],
      files: ['src/SharpExplorer.Platform.Posix/PosixPlatformServices.cs', 'src/SharpExplorer.Platform.Posix/PosixTrashService.cs']
    }
  ],
  'flaticon-uicons-icon-pack': [
    {
      id: 'uicons-subset-ttf-font',
      title: 'Bundled Subsetted UIcons TTF Font (Regular + Solid Rounded)',
      recommended: true,
      badge: 'Recommended',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Subset Flaticon UIcons Regular Rounded (fi-rr) and Solid Rounded (fi-sr) to ~80–100 glyphs (~80–150 KB total), embed as Avalonia font resources, and render via a unified UiIcon control supporting automatic Solid fill on active toggles.',
      pros: ['Single cohesive icon family across toolbar, sidebar, dialogs, and context menus', 'Zero SVG path parsing overhead at runtime and razor-sharp DPI scaling', 'NativeAOT-safe with automatic active-state Regular → Solid transitions'],
      cons: ['Requires adding "UIcons by Flaticon" attribution on Free tier (or Flaticon Premium)', 'Adding a new glyph later requires regenerating the subset TTF'],
      files: ['src/SharpExplorer.App/Assets/Fonts/uicons-regular-rounded.ttf', 'src/SharpExplorer.App/Assets/Fonts/uicons-solid-rounded.ttf', 'src/SharpExplorer.App/Controls/UiIcon.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    {
      id: 'uicons-static-svg-paths',
      title: 'Compile-Time C# UIcons SVG Path Table',
      recommended: false,
      badge: 'Zero Font Asset',
      effort: 'M',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Convert selected Flaticon UIcons SVG files into static C# path string constants in UiIcons.cs, replacing both LucideIcon.cs and the ~25 inline Material Geometry.Parse context-menu strings.',
      pros: ['Smallest footprint (~15–25 KB compiled string constants)', 'Works identically in Avalonia XAML controls and Skia FileCanvas drawing', 'Trivial to swap or tweak individual icons in a PR diff'],
      cons: ['Slightly slower initial Geometry.Parse than font glyphs', 'Must handle multi-path icons carefully as combined path data'],
      files: ['src/SharpExplorer.App/Controls/LucideIcon.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs']
    },
    {
      id: 'pluggable-icon-theme-pack',
      title: 'Settings IconPack Switcher (Lucide + UIcons Families)',
      recommended: false,
      badge: 'User Choice',
      effort: 'L',
      risk: 'Low',
      aot: 'Full AOT',
      summary: 'Add an AppSettings.IconPack enum (LucideDefault, UiconsRegularRounded, UiconsBoldRounded, UiconsSolidRounded, UiconsStraight) so users can switch icon weight and corner style live in Settings without restarting.',
      pros: ['Lets users keep minimal Lucide or pick Rounded/Bold/Solid/Straight UIcons', 'Live preview directly inside Settings Hub'],
      cons: ['Ships multiple icon sets (~250–400 KB) and requires testing every icon across 5 styles'],
      files: ['src/SharpExplorer.Core/Settings/AppSettings.cs', 'src/SharpExplorer.App/Controls/UiIcon.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    }
  ]
};
