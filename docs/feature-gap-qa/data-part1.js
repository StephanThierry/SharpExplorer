/* SharpExplorer vs rustyfiles v1.3.2 — Categories & Features 1–18 */
window.SE_CATEGORIES = [
  { id: 'tabs-nav', name: 'Tabs, Sessions & Navigation', desc: 'Tab power controls, saved workspaces, command palette, bookmarks, spring-loaded folders, and Home hub.' },
  { id: 'views-visuals', name: 'Views, Layout & Visuals', desc: 'Grouping, Miller columns, Cards/Photos, marquee select, cut marks, property columns, dual-pane parity, sidebar, Git, and Win32 enum polish.' },
  { id: 'search-index', name: 'Search & Indexing', desc: 'Local USN-synced name index, Everything IPC, search kinds, AQS content search, and real Path sorting.' },
  { id: 'file-ops', name: 'File Operations & Safety', desc: 'Fast NTFS Recycle Bin, IFileOperation UAC elevation fallback, In-Use dialog, journaling/resume, conflict UI, inline rename, and File Shelf.' },
  { id: 'shell-interop', name: 'Shell, Menus, DnD & Clipboard', desc: 'Fluent/Classic context menus, STA fixes, right-drag menu, OLE clipboard & virtual files, 9-tab properties, Open With, USB eject, and Open/Save hook.' },
  { id: 'archives', name: 'Archives VFS & Editing', desc: 'Multi-format browsing (.7z/.rar/.iso/.001), fixed breadcrumb VFS, create/edit in-place, passwords, and smart extract.' },
  { id: 'preview-media', name: 'Quick Preview & Thumbnails', desc: 'Rich Spacebar preview (media/PDF/code/diff/hex), bottom wide dock, and unmanaged GPU LRU + shell thumbnail cache.' },
  { id: 'utilities-remote', name: 'Disk Usage, Remote & Utilities', desc: 'Squarified treemap, duplicate finder, FTP/SFTP remote tabs, tags & aliases UI, and built-in speed test.' },
  { id: 'settings-platform', name: 'Settings, Platform & i18n', desc: '12-category Settings Hub with search/3-way merge, Keymap/Toolbar editors, true Mica/i18n/RTL, incremental watcher, Posix parity, UIA, and State API.' }
];

window.SE_FEATURES = [
  {
    id: 'tab-power-features',
    num: 1,
    category: 'tabs-nav',
    title: 'Tab Power Controls, Vertical Tabs & Terminal Profiles',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'M',
    summary: 'SharpExplorer now binds Ctrl+T, Ctrl+W, Ctrl+Tab/Shift+Tab, and Alt+Left/Right/Up — while pin/rename/reorder/tear-out/vertical tabs/terminal profile picker remain missing.',
    demoHint: 'Click pins, double-click a tab to rename, close tabs & reopen closed, switch Vertical Mode, or open Terminal profiles.',
    rustyfiles: {
      whatItDoes: 'Supports full browser-grade tabs in either the custom titlebar or a collapsible vertical sidebar column, plus drag-to-reorder and cross-window live tab snapping via a floating TabDragPopupView.',
      highlights: [
        'Full shortcuts: Ctrl+T, Ctrl+W, Ctrl+Shift+T (reopen closed), Ctrl+Tab, Ctrl+1..9, double-click/middle-click close, Duplicate Tab, Close Others/Left/Right.',
        'Per-tab Pin (compact icon-only pill) and custom user Rename persisted in session_tab_marks.',
        'Collapsible vertical tab strip with resizable width, tabs_fit_names, and tab_shows_path.',
        'Optional per-tab Terminal button backed by Windows Terminal settings.json, defaults.json, and Fragments profile discovery.'
      ],
      refs: ['crates/rf-app/src/workspace.rs', 'crates/rf-win/src/wt_profiles.rs', 'crates/rf-app/src/actions.rs']
    },
    sharpExplorer: {
      today: 'Horizontal TabsHost strip inside TitleBarBorder with TabState (Title, Path, BackStack, ForwardStack), click-to-switch, NewTabButton, per-tab × close when more than 1 tab is open, and wired Ctrl+T, Ctrl+W, Ctrl+Tab/Ctrl+Shift+Tab, Alt+Left, Alt+Right, and Alt+Up shortcuts.',
      missing: [
        'No Ctrl+Shift+T closed-tab history stack or middle-click close.',
        'No tab pinning, custom tab rename, drag-reorder, tear-out to new window, or cross-window snap.',
        'TabsHost is a raw StackPanel (clips/overflows with many tabs); DefaultView does not persist GridThumbnailSize; OpenFoldersInNewTab is unwired.',
        'No vertical tabs mode or per-tab Windows Terminal profile launcher.'
      ],
      refs: ['src/SharpExplorer.App/Views/MainWindow.axaml', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Extend TabState with IsPinned, CustomTitle, and a ClosedTabs ring buffer (cap 20). Wire missing keyboard shortcuts directly in OnWindowKeyDown (later delegating to the Keymap registry), add Avalonia pointer drag-reorder + tear-out threshold (>24px vertical pull spawns a new MainWindow), add an optional VerticalTabColumn bound to AppSettings, and scan Windows Terminal JSON profiles on a background thread using source-generated System.Text.Json.',
      filesToTouch: [
        'src/SharpExplorer.Core/Settings/AppSettings.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs',
        'src/SharpExplorer.Platform.Windows/Win32NetworkAndDrives.cs'
      ],
      guardrails: [
        'Use [JsonSerializable] source generation when reading Windows Terminal settings.json (zero reflection for NativeAOT).',
        'Probe Terminal profile fragments off the UI thread and cache results until refreshed.',
        'Never block UI close on window tear-out; transfer TabState object ownership directly.'
      ],
      verification: 'Add unit tests for ClosedTabStack and TabOrder moves; extend --demo-capture with a vertical-tabs + pinned-tab screenshot; verify Ctrl+T/W/Shift+T/Alt+Left/Alt+Right live.'
    },
    visualElements: [
      { pin: 1, name: 'Pinned Tab Pill', target: 'RenderTabs() / MainWindow.axaml', spec: 'Compact 34px icon-only tab pinned left of unpinned tabs; no close × button; accent bottom indicator when active.' },
      { pin: 2, name: 'Inline Rename & Reorder Tab', target: 'MainWindow.axaml.cs', spec: 'Double-click label edits CustomTitle inline; drag past 6px reorders live; vertical tear-out >24px detaches window.' },
      { pin: 3, name: 'Terminal Profile Split Button', target: 'MainWindow.axaml', spec: 'Dropdown listing detected pwsh / cmd / WSL / Git Bash profiles from Windows Terminal JSON, launching in active tab CWD.' },
      { pin: 4, name: 'Vertical Tabs Toggle & Column', target: 'MainWindow.axaml', spec: 'Optional 190px left rail showing full tab titles + path hints, collapsible to 44px icon rail.' }
    ],
    designQuestion: {
      prompt: 'Which tab layout mode should SharpExplorer default to and prioritize first?',
      recommended: 'Horizontal tabs + pin/rename/shortcuts + Ctrl+Shift+T (Recommended)',
      options: [
        'Horizontal tabs + pin/rename/shortcuts + Ctrl+Shift+T (Recommended)',
        'Include collapsible Vertical Tabs in the same milestone',
        'Prioritize cross-window drag tear-out first'
      ]
    }
  },
  {
    id: 'saved-sessions',
    num: 2,
    category: 'tabs-nav',
    title: 'Session Restore & Named Workspaces',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'M',
    summary: 'SharpExplorer always starts fresh with a single default folder; rustyfiles automatically restores tabs/dual-panes and saves named Lister-style workspaces.',
    demoHint: 'Click a saved workspace pill to swap active tabs & split panes, or save the current tabs as a new session.',
    rustyfiles: {
      whatItDoes: 'Automatically persists open tabs, split-pane pairs, active pane focus, and pinned/renamed tab marks across restarts (restore_session), and lets users save/switch Named Sessions like Directory Opus Listers.',
      highlights: [
        'Saves session_tabs, session_panes (side-by-side or stacked + secondary path), and session_tab_marks.',
        'Named Sessions can be saved, reopened in current or new window, renamed, and deleted from Command Palette / menu.',
        'Gracefully skips missing/disconnected network paths on restore without hanging startup.'
      ],
      refs: ['crates/rf-app/src/workspace.rs', 'crates/rf-app/src/settings.rs']
    },
    sharpExplorer: {
      today: 'AppSettings persists SidebarWidth, Theme, and PinnedFolders, but nothing stores open tabs, dual-pane state, or named workspaces.',
      missing: [
        'No restore-last-session toggle or persistence file.',
        'No NamedSession model or UI to save, switch, or delete workspaces.',
        'No startup protection against offline UNC paths when restoring tabs.'
      ],
      refs: ['src/SharpExplorer.Core/Settings/AppSettings.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Create SessionStore in SharpExplorer.Core persisting %AppData%\\SharpExplorer\\sessions.json (source-gen System.Text.Json, atomic temp+rename). Store LastSession (written debounced on tab/pane changes and on window close) plus NamedSessions[]. Validate remote/UNC roots off-thread during restore with the existing 2s SMB probe timeout.',
      filesToTouch: [
        'src/SharpExplorer.Core/Settings/SessionStore.cs (new)',
        'src/SharpExplorer.Core/Settings/AppSettings.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Use [JsonSerializable(typeof(SessionDocument))] for zero-reflection AOT safety.',
        'Never stall window startup waiting on disconnected drives; show tab immediately with async loading spinner.'
      ],
      verification: 'Unit test JSON round-trip with pinned/renamed tabs and dual-pane pairs; verify restart restores exact active tab and split state.'
    },
    visualElements: [
      { pin: 1, name: 'Workspace Switcher Pill Strip', target: 'MainWindow.axaml', spec: 'Compact chip selector listing saved sessions (e.g., Dev Build, Photo Sort, Release Ops) with tab count badges.' },
      { pin: 2, name: 'Save Session Action', target: 'MainWindow.axaml.cs', spec: 'Prompts for workspace name and snapshots all tabs, pinned/custom labels, dual-pane state, and view modes.' },
      { pin: 3, name: 'Live Tab & Pane Preview Card', target: 'AppDialogs.cs', spec: 'Shows which tabs and dual-pane pairs will open before switching or launching in a new window.' }
    ],
    designQuestion: {
      prompt: 'What should happen on SharpExplorer startup by default?',
      recommended: 'Restore last open tabs & dual panes automatically (Recommended)',
      options: [
        'Restore last open tabs & dual panes automatically (Recommended)',
        'Always open Home / User Profile unless user opts in',
        'Show a quick startup choice between Last Session and Saved Workspaces'
      ]
    }
  },
  {
    id: 'command-palette-quick-jump',
    num: 3,
    category: 'tabs-nav',
    title: 'Command Palette, Folder History & Quick Jump',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'M',
    summary: 'SharpExplorer has no keyboard-driven palette to invoke actions, jump to visited folders, find tabs, or fuzzy-jump across open Explorer windows and bookmarks.',
    demoHint: 'Type to fuzzy-filter results and switch modes between Commands (Ctrl+Shift+P), Folders (Ctrl+P), Tabs (Ctrl+Shift+A), and Quick Jump (Ctrl+G).',
    rustyfiles: {
      whatItDoes: 'Unifies three fast overlay modes in one fuzzy palette (Commands ~95 actions, Folders from 500-entry folder_history.json, Open+Closed Tabs) plus a Listary-style Quick Jump overlay (Ctrl+G) spanning tabs, Explorer windows, bookmarks, and disk index.',
      highlights: [
        'Command Palette (Ctrl+Shift+P / F1) fuzzy-scores commands + up to 5 recent folders + direct path jumps.',
        'Folder History (Ctrl+P) persists max 500 visited folders, merges across processes, and ignores <5s pass-through visits.',
        'Tab Finder (Ctrl+Shift+A) searches open and recently closed tabs by custom label and full path.',
        'Quick Jump (Ctrl+G) also works inside Open/Save dialogs and queries IShellWindows + Everything fallback.'
      ],
      refs: ['crates/rf-app/src/command_palette.rs', 'crates/rf-app/src/folder_history.rs', 'crates/rf-app/src/quick_jump.rs']
    },
    sharpExplorer: {
      today: 'AddressBarEngine has in-memory visited-folder prefix suggestions, and MainWindow has direct hotkeys only.',
      missing: [
        'No Command Palette overlay or centralized action registry.',
        'No persistent folder_history.json (history resets on app restart) or <5s pass-through filter.',
        'No Ctrl+P folder switcher, Ctrl+Shift+A tab finder, or Ctrl+G Quick Jump overlay.'
      ],
      refs: ['src/SharpExplorer.Core/Navigation/AddressBarEngine.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Add CommandRegistry & FuzzyMatcher in SharpExplorer.Core (zero-alloc span scoring, matching subsequence indices for highlighting). Persist FolderHistoryStore (500 entries, atomic save, dwell >= 5s). Build a single translucent modal PaletteOverlay control in MainWindow.axaml driven by PaletteMode (Commands, Folders, Tabs, QuickJump).',
      filesToTouch: [
        'src/SharpExplorer.Core/Navigation/CommandRegistry.cs (new)',
        'src/SharpExplorer.Core/Navigation/FolderHistoryStore.cs (new)',
        'src/SharpExplorer.App/Controls/PaletteOverlay.axaml.cs (new)',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Zero heap allocations per keystroke during fuzzy scoring using ReadOnlySpan<char> and reusable score buffers.',
        'Execute matched commands cleanly through the same dispatcher used by keyboard shortcuts and toolbar buttons.'
      ],
      verification: 'Unit test FuzzyMatcher ranking and FolderHistoryStore 500-cap + <5s filter; verify Ctrl+Shift+P, Ctrl+P, Ctrl+Shift+A, and Ctrl+G keyboard flows.'
    },
    visualElements: [
      { pin: 1, name: 'Mode Switcher Chips', target: 'PaletteOverlay.axaml.cs', spec: 'Compact segmented tabs for Commands, Folders, Tabs, and Quick Jump with matching shortcut badges.' },
      { pin: 2, name: 'Fuzzy Search Box', target: 'PaletteOverlay.axaml.cs', spec: 'Auto-focused 42px input with Escape dismiss, Up/Down highlight, and Enter execute.' },
      { pin: 3, name: 'Highlighted Match Rows', target: 'PaletteOverlay.axaml.cs', spec: 'Shows action/folder icon, matched character bold/accent highlight, path subtitle, and right-aligned keybind pill.' }
    ],
    designQuestion: {
      prompt: 'How should the palette modes be exposed?',
      recommended: 'One unified PaletteOverlay with mode tabs + dedicated hotkeys (Recommended)',
      options: [
        'One unified PaletteOverlay with mode tabs + dedicated hotkeys (Recommended)',
        'Minimal Ctrl+Shift+P Command Palette only first',
        'Include open Windows Explorer windows (IShellWindows) inside Quick Jump'
      ]
    }
  },
  {
    id: 'bookmarks-bar',
    num: 4,
    category: 'tabs-nav',
    title: 'Browser-Style Bookmarks Bar & HTML Import',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P2',
    effort: 'S',
    summary: 'SharpExplorer offers sidebar pins only; rustyfiles adds an optional horizontal bookmarks bar with nested folder dropdowns, web URLs, and Netscape HTML import/export.',
    demoHint: 'Click nested folder dropdowns (Work ▾, Repos ▾), add the current folder as a bookmark, or reorder items.',
    rustyfiles: {
      whatItDoes: 'Optional horizontal bar directly beneath the address bar backed by bookmarks.json, supporting local folders, files, web URLs, nested folder menus, drag-to-reorder, overflow » menu, and Chrome/Edge/Firefox Netscape HTML import/export.',
      highlights: [
        'Drag bookmarks to reorder or drop onto sidebar to pin; supports drag-out onto open folder.',
        'Optional tab-height matching mode (bookmarks_bar_tab_height) and live drag preview.',
        'Atomic persistence with corrupt backup (.corrupt-<ms> equivalent in SharpExplorer).'
      ],
      refs: ['crates/rf-app/src/bookmarks.rs', 'crates/rf-app/src/bookmarks_bar.rs']
    },
    sharpExplorer: {
      today: 'TagAndPinStore supports flat PinnedFolders rendered inside the left sidebar only.',
      missing: [
        'No horizontal bookmarks bar below the navigation toolbar.',
        'No nested bookmark folders, web URL entries, or overflow » menu.',
        'No Netscape HTML bookmark import/export.'
      ],
      refs: ['src/SharpExplorer.Core/Model/TagAndPinStore.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml']
    },
    solution: {
      overview: 'Create BookmarkStore in Core (tree model of folder/link/file items, Netscape HTML parser/serializer, source-gen JSON). Add an optional collapsible BookmarksBar Border row in MainWindow.axaml controlled by AppSettings.ShowBookmarksBar and toggled via Ctrl+Shift+B.',
      filesToTouch: [
        'src/SharpExplorer.Core/Navigation/BookmarkStore.cs (new)',
        'src/SharpExplorer.Core/Settings/AppSettings.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Keep the bar hidden or slim (28px) by default so users who prefer minimal chrome keep vertical space.',
        'Validate URLs strictly (http/https only) before launching default browser.'
      ],
      verification: 'Unit test Netscape HTML import/export round-trip and nested reorder logic; inspect bar overflow and Dark/Light contrast.'
    },
    visualElements: [
      { pin: 1, name: 'Bookmark Folder Dropdown', target: 'MainWindow.axaml', spec: 'Compact button with folder icon + chevron opening a nested Avalonia MenuFlyout.' },
      { pin: 2, name: 'Add Bookmark (+) Button', target: 'MainWindow.axaml.cs', spec: 'Captures active tab path or custom URL into the bar root or chosen subfolder.' },
      { pin: 3, name: 'Overflow (») Menu', target: 'MainWindow.axaml.cs', spec: 'Moves buttons exceeding available horizontal width automatically into a popup list.' }
    ],
    designQuestion: {
      prompt: 'Should the Bookmarks Bar be visible by default or opt-in?',
      recommended: 'Opt-in toggle via Ctrl+Shift+B / Settings (Recommended)',
      options: [
        'Opt-in toggle via Ctrl+Shift+B / Settings (Recommended)',
        'Visible by default once the user adds at least one bookmark',
        'Skip — sidebar Pins and custom groups are sufficient'
      ]
    }
  },
  {
    id: 'spring-loaded-nav-anim',
    num: 5,
    category: 'tabs-nav',
    title: 'Spring-Loaded Folders & Directional Nav Animations',
    status: 'fixed-recent',
    scope: 'in-scope',
    priority: 'P2',
    effort: 'S',
    summary: 'SHIPPED: Spring-loaded folders (700 ms dwell, 6 px slop, cycle guard, Skia radial progress arc) and 200 ms directional slide animations (DrillIn, Back/Up, TabSwitch) honoring OS reduced-motion are live with Settings controls.',
    demoHint: 'Hold or click "Simulate Drag Dwell" on a folder to watch the 700ms spring ring auto-open it with directional slide animation.',
    rustyfiles: {
      whatItDoes: 'Opt-in spring_folders (700ms dwell, 6px slop, 50ms cue, cycle guard refusing self/descendant) lets users drill deep while dragging files, paired with WinUI 3 cubic-bezier(0.1, 0.9, 0.2, 1.0) slide transitions matching navigation direction.',
      highlights: [
        'Auto slide direction: R→L on drill-in/Forward, L→R on Back/Up/breadcrumb, B→T on tab switch.',
        'Respects OS reduced-motion preference and offers Off / Auto / Fixed direction modes.',
        'Allows dragging back to origin folder while blocking cyclic self-descendant opens.'
      ],
      refs: ['crates/rf-app/src/spring_load.rs', 'crates/rf-app/src/nav_anim.rs']
    },
    sharpExplorer: {
      today: 'SHIPPED: SpringLoadController in SharpExplorer.Core (700 ms dwell, 50 ms cue delay, 6 px slop, cycle guard), FileCanvas 30 ms stationary dwell timer + Skia sweeping arc ring, MainWindow 200 ms cubic ease-out TranslateTransform directional slides (DrillIn, BackOrUp, TabSwitch) with Win32 SPI_GETCLIENTAREAANIMATION reduced-motion detection, and Settings controls (SpringLoadedFolders + NavAnimation Auto/SubtleSlide/Off).',
      missing: [
        'Optional future follow-up: extend spring-loaded dwell ring to sidebar Folder Tree nodes.'
      ],
      refs: ['src/SharpExplorer.Core/Navigation/SpringLoadController.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs', 'src/SharpExplorer.Platform.Windows/Win32DragDropHelper.cs']
    },
    solution: {
      overview: 'Add a small SpringLoadController state machine in SharpExplorer.Core (700ms dwell, 6px movement slop, cycle check). Wire into FileCanvas.OnDragOver with a Skia radial arc indicator drawn over the hovered subfolder. For transitions, animate a lightweight TranslateTransform + Opacity on the canvas host over 200ms using Avalonia CubicEaseOut / custom bezier.',
      filesToTouch: [
        'src/SharpExplorer.Core/Navigation/SpringLoadController.cs (new)',
        'src/SharpExplorer.App/Controls/FileCanvas.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Zero allocations during dwell animation — repaint only the hovered row rectangle via InvalidateVisual().',
        'Honor Windows SystemParameters.ClientAreaAnimation / reduced-motion preference automatically.'
      ],
      verification: 'Unit test SpringLoadController cycle guard, slop reset, and timeout transitions; manually test dragging a file 2 subfolders deep.'
    },
    visualElements: [
      { pin: 1, name: '700ms Radial Dwell Ring', target: 'FileCanvas.cs', spec: 'Thin 2px accent arc sweeping around the hovered folder icon during drag dwell.' },
      { pin: 2, name: 'Directional Content Slide', target: 'MainWindow.axaml.cs', spec: '200ms horizontal slide (28px offset) with cubic-bezier(0.1,0.9,0.2,1.0) matching Back vs Drill-in.' },
      { pin: 3, name: 'Reduced-Motion Mode Toggle', target: 'AppDialogs.cs', spec: 'Settings option: Auto (follow OS) / Subtle Slide / Off.' }
    ],
    designQuestion: {
      prompt: 'What should the default setting be for navigation animations and spring-loaded folders?',
      recommended: 'Both opt-in/subtle by default with OS reduced-motion respected (Recommended)',
      options: [
        'Both opt-in/subtle by default with OS reduced-motion respected (Recommended)',
        'Spring-loaded ON by default, animations OFF for pure snappiness',
        'Both ON by default'
      ]
    }
  },
  {
    id: 'home-page-hub',
    num: 6,
    category: 'tabs-nav',
    title: 'Modular Home Page Hub',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'M',
    summary: 'SharpExplorer opens directly into a filesystem folder (like User Profile) instead of a dedicated modular Home dashboard with Quick Setup, Drives, MTP Devices, Tags, and filterable Recents.',
    demoHint: 'Toggle Drives between Cards and Table, filter Recent files by time/size, hide modules, or dismiss individual items.',
    rustyfiles: {
      whatItDoes: 'Dedicated Location::Home view with individually hideable sections: Quick Setup checklist, Pinned folders, Drives (Cards or This-PC table, split Local/Removable/Network), MTP Devices, Tags, Network shortcuts, and filterable Recent feed.',
      highlights: [
        'Recent feed merges Windows Recent + optional recent arrivals; filterable by age (24h/7d/30d) & size (<1MB / 1–100MB / >100MB).',
        'Individual recent items can be dismissed without touching Windows Recent folder.',
        'Quick Setup checklist highlights one-click power features for new users.'
      ],
      refs: ['crates/rf-app/src/folder_view.rs', 'crates/rf-app/src/places.rs', 'crates/rf-app/src/settings.rs']
    },
    sharpExplorer: {
      today: 'LocationKind enum exists in Core, and App opens directly to a disk folder path.',
      missing: [
        'No dedicated Home view/dashboard in MainWindow.',
        'No Recent files feed with time/size filters or item dismissal.',
        'No split Local / Removable / Network drives summary or MTP Devices section.'
      ],
      refs: ['src/SharpExplorer.Core/Model/Location.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Add LocationKind.Home routing in MainWindow and build a clean Avalonia HomeView UserControl rendered inside WorkspaceGrid whenever the active tab is at sharp://home. Load Windows %APPDATA%\\Microsoft\\Windows\\Recent *.lnk targets asynchronously on a background thread (never blocking UI) and reuse Win32DriveProvider.',
      filesToTouch: [
        'src/SharpExplorer.Core/Model/Location.cs',
        'src/SharpExplorer.App/Views/HomeView.axaml (new)',
        'src/SharpExplorer.App/Views/HomeView.axaml.cs (new)',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Read Recent .lnk metadata off the UI thread and cap initial feed to 60 items.',
        'Skip offline/network Recent shortcuts silently so Home opens in <30ms.'
      ],
      verification: 'Verify Home renders cleanly in Dark/Light themes in --demo-capture; verify switching between Home and disk paths preserves Back/Forward stack.'
    },
    visualElements: [
      { pin: 1, name: 'Drives Cards / Table Toggle', target: 'HomeView.axaml', spec: 'Splits Local, Removable, and Network drives with usage bars and free-space formatting.' },
      { pin: 2, name: 'Recent Files Filter Bar', target: 'HomeView.axaml', spec: 'Inline chips for Any / 24h / 7d / 30d and size buckets plus individual × hide button.' },
      { pin: 3, name: 'Customize Modules Menu', target: 'HomeView.axaml.cs', spec: 'Allows hiding Quick Setup, Pinned, Drives, Devices, Tags, or Recent sections independently.' }
    ],
    designQuestion: {
      prompt: 'Should new tabs open the Home Hub or the current folder?',
      recommended: 'Configurable in Settings — default to Home Hub (Recommended)',
      options: [
        'Configurable in Settings — default to Home Hub (Recommended)',
        'New tab duplicates current folder; Home is a sidebar button',
        'Keep opening User Profile directly (no Home dashboard)'
      ]
    }
  },
  {
    id: 'collapsible-grouping',
    num: 7,
    category: 'views-visuals',
    title: 'Collapsible GroupBy Headers (12 Modes)',
    status: 'fixed-recent',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'M',
    summary: 'SHIPPED (flat-virtual-header-map): Precomputed GroupedLayoutMap renders collapsible 30px Skia group headers with chevron + count pill across Details and Grid views, GroupBy toolbar menu (12 modes), Ctrl+Shift+G toggle-all, group selection, and collapse-aware keyboard stepping.',
    demoHint: 'Switch Group By mode (Modified, Type, Size, Tag, None), click group chevrons to fold/unfold, or hit Collapse All.',
    rustyfiles: {
      whatItDoes: 'Supports 12 GroupBy modes (None, Name, Type, Modified, Size, Created, Year, Month, Day, Tag, Folder, Property) across Details, Grid, and Photos views with collapsible headers and Ctrl+Shift+G toggle-all.',
      highlights: [
        'Locale-aware Name initial bucketing (A–Z, 0–9, Other).',
        'Clicking a header folds/unfolds without re-sorting; Shift/click selects entire group.',
        'Ctrl+Shift+G collapses or expands all groups at once.'
      ],
      refs: ['crates/rf-app/src/folder_view.rs', 'crates/rf-core/src/sort.rs']
    },
    sharpExplorer: {
      today: 'GroupByMode (12 modes) and FolderCatalog.ComputeGroups exist in SharpExplorer.Core (FIXED: ComputeGroups now stably buckets _visible so every group label is one contiguous GroupHeader), and FileCanvas.GroupBy stores _groups.',
      missing: [
        'UNWIRED: FileCanvas.Render() never renders _groups headers or allocates row height for them.',
        'No toolbar/menu UI to select GroupBy mode, no collapse state tracking, and no Ctrl+Shift+G shortcut.'
      ],
      refs: ['src/SharpExplorer.Core/Listing/FolderCatalog.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml']
    },
    solution: {
      overview: 'Fix FolderCatalog.ComputeGroups to partition/bucket visible indices by GroupByMode key before ordering items inside each group using the active SortSpec. Track collapsed group IDs in a HashSet<int> inside FileCanvas, map virtualized visual rows (headers + visible children) in O(1)/binary search, draw Skia group headers with chevron + count pill, and add a Group By menu button + Ctrl+Shift+G.',
      filesToTouch: [
        'src/SharpExplorer.Core/Listing/FolderCatalog.cs',
        'src/SharpExplorer.App/Controls/FileCanvas.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Keep zero-allocation steady-state rendering in FileCanvas using precomputed flat header/row offset arrays.',
        'Ensure keyboard Up/Down and scrollbars skip collapsed group children cleanly.'
      ],
      verification: 'Unit test all 12 GroupByMode buckets with unsorted input + GC alloc assertion; capture Details & Grid grouped screenshots in --demo-capture.'
    },
    visualElements: [
      { pin: 1, name: 'Group By Toolbar Dropdown', target: 'MainWindow.axaml', spec: 'Compact toolbar menu listing None + all 11 grouping keys plus Collapse/Expand All.' },
      { pin: 2, name: 'Skia Collapsible Header Row', target: 'FileCanvas.cs', spec: '30px full-width row with chevron glyph, bold group title, item count pill, and subtle bottom rule.' },
      { pin: 3, name: 'Group Selection Action', target: 'FileCanvas.cs', spec: 'Clicking the count pill or header double-click selects/toggles all visible items in that group.' }
    ],
    designQuestion: {
      prompt: 'Should grouping be remembered per folder or globally?',
      recommended: 'Global default with per-folder override (e.g., Downloads → Modified) (Recommended)',
      options: [
        'Global default with per-folder override (e.g., Downloads → Modified) (Recommended)',
        'Strictly global across all folders',
        'Per-folder only'
      ]
    }
  },
  {
    id: 'columns-cards-photos-views',
    num: 8,
    category: 'views-visuals',
    title: 'Miller Columns, Cards, Sideways List & Photos Views',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'L',
    summary: 'DefaultView is now restored on startup, while ViewMode.Columns still falls through to Details, GridPhotos has no UI button/justified packing, and Cards view is absent.',
    demoHint: 'Switch between Miller Columns (click folders to drill right!), Cards, justified Photos, and Adaptive Default simulator.',
    rustyfiles: {
      whatItDoes: '6 complete views: Details (Ctrl+Shift+1), Grid/Tiles (2), Finder-style Miller Columns (3), wide Cards (4), column-by-column sideways List (5), and uncropped justified month-grouped Photos (6), plus Adaptive per-folder view selection.',
      highlights: [
        'Photos view lays out images at natural aspect ratios inside 4px uniform rows grouped by month, with non-images tucked below.',
        'Miller Columns supports multi-pane keyboard Left/Right drill and inline preview column.',
        'Adaptive default picks Grid for Pictures/Videos, newest-first grouped Details for Downloads, Details elsewhere.'
      ],
      refs: ['crates/rf-app/src/folder_view.rs', 'crates/rf-app/src/folder_view/photos.rs', 'crates/rf-app/src/layouts.rs']
    },
    sharpExplorer: {
      today: 'Details, row-by-row List, and Small/Medium/Large GridTiles are rendered in FileCanvas, and AppSettings.DefaultView is now restored on startup.',
      missing: [
        'ViewMode.Columns falls through to Details rendering (no Miller Columns view).',
        'ViewMode.GridPhotos has no UI button/shortcut and no justified aspect-ratio row packing.',
        'No wide Cards view (icon/thumb + title + type + size side-by-side).',
        'No sideways column-by-column List mode.'
      ],
      refs: ['src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.Core/Settings/AppSettings.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Implement a pure JustifiedLayoutPacker in Core (computes row breaks using target row height and cached image aspect ratios). Add ViewMode.GridCards and true ViewMode.GridPhotos rendering inside FileCanvas. Build a dedicated MillerColumnsControl hosting N pooled lightweight FileCanvas columns inside a horizontal ScrollViewer. Persist/restore DefaultView and add optional per-folder layout overrides.',
      filesToTouch: [
        'src/SharpExplorer.Core/Listing/JustifiedLayoutPacker.cs (new)',
        'src/SharpExplorer.App/Controls/FileCanvas.cs',
        'src/SharpExplorer.App/Controls/MillerColumnsControl.cs (new)',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Cache decoded image dimensions in ThumbnailCache metadata so Photos row packing never opens files on the UI thread.',
        'Cap Miller Columns concurrent directory enumerations with CancellationTokenSource per column.'
      ],
      verification: 'Unit test JustifiedLayoutPacker edge cases (extreme panoramas, portraits, 0×0 images); add --demo-capture shots for Columns, Cards, and Photos.'
    },
    visualElements: [
      { pin: 1, name: '6-View Switcher Segmented Bar', target: 'MainWindow.axaml', spec: 'Compact icons for Details, List, Tiles, Cards, Columns, and Photos (Ctrl+1..6).' },
      { pin: 2, name: 'Miller Column Panes', target: 'MillerColumnsControl.cs', spec: '220px resizable vertical columns scrolling horizontally with active selection highlight trail.' },
      { pin: 3, name: 'Justified Photos Row', target: 'FileCanvas.cs', spec: 'Uncropped aspect-ratio-preserving tiles filling full width per row, grouped by Month header.' }
    ],
    designQuestion: {
      prompt: 'Which missing view mode should be built first?',
      recommended: 'Justified Photos + wide Cards first, then Miller Columns (Recommended)',
      options: [
        'Justified Photos + wide Cards first, then Miller Columns (Recommended)',
        'Miller Columns first (Finder-style workflow)',
        'All 3 together in one dedicated View Modes milestone'
      ]
    }
  },
  {
    id: 'marquee-select-cut-marks',
    num: 9,
    category: 'views-visuals',
    title: 'Marquee Rubber-Band Selection, Cut Marks & Grid Arrows',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'M',
    summary: 'Grid/List Left/Right and Grid ±cols Up/Down arrow navigation are now FIXED — dragging on empty canvas still does not draw a marquee selection box and Cut (Ctrl+X) items do not fade yet.',
    demoHint: 'Drag across the tiles to draw a real marquee box, click Ctrl+X to fade cut items, then press Esc to restore.',
    rustyfiles: {
      whatItDoes: 'Supports drag-box marquee selection in Grid, Recycle Bin, and optionally Details empty space; dims Cut items synced directly to Windows GetClipboardSequenceNumber(); and provides full 2D arrow navigation across Grid/List.',
      highlights: [
        'Additive marquee with Ctrl or Shift modifier; auto-scrolls near top/bottom viewport edge.',
        'Cut marks clear automatically when another app changes the OS clipboard sequence number.',
        'Esc cancels pending cut marks cleanly.'
      ],
      refs: ['crates/rf-app/src/folder_view.rs', 'crates/rf-app/src/cut_marks.rs', 'crates/rf-app/src/recycle_view.rs']
    },
    sharpExplorer: {
      today: 'FileCanvas supports click, Ctrl+Click, Shift+Click, Ctrl+A, Shift+Up/Down, and (FIXED) Grid/List Left/Right plus Grid ±cols Up/Down arrow navigation.',
      missing: [
        'No rubber-band / marquee rectangle drag selection.',
        'No visual opacity fade for Cut (Ctrl+X) files and folders.'
      ],
      refs: ['src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Track _marqueeStart/_marqueeCurrent in FileCanvas pointer handlers (start only when pointer-down hits empty canvas space past 5px slop), hit-test visible rects without allocations, and draw a crisp translucent accent rectangle in Render(). Add a HashSet<string> _cutPaths synced with OS clipboard sequence number so rows render at 0.45 alpha. Add Left/Right index stepping using computed column count in Grid/List.',
      filesToTouch: [
        'src/SharpExplorer.App/Controls/FileCanvas.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Do not confuse marquee drag with item drag-out: marquee starts ONLY when hit-test misses an item row/tile.',
        'Repaint only dirty union bounds when dragging marquee over 50k items.'
      ],
      verification: 'Verify marquee + Ctrl additive select in Details and Grid, Cut dimming + Esc clear, and Left/Right/Up/Down navigation in Grid view.'
    },
    visualElements: [
      { pin: 1, name: 'Skia Marquee Rectangle', target: 'FileCanvas.cs', spec: '1.5px solid SeAccent border + 16% translucent SeAccent fill rendered directly on SKCanvas.' },
      { pin: 2, name: 'Dimmed Cut-Mark Overlay', target: 'FileCanvas.cs', spec: '45% alpha icon & filename tint on items currently cut in clipboard until paste or clipboard change.' },
      { pin: 3, name: '2D Grid Cursor Step', target: 'FileCanvas.cs', spec: 'Left/Right move ±1, Up/Down move ±cols with Shift range support.' }
    ],
    designQuestion: {
      prompt: 'Should marquee drag work from empty space in Details view too, or Grid/List only?',
      recommended: 'Grid/List always + Details empty space / trailing margin (Recommended)',
      options: [
        'Grid/List always + Details empty space / trailing margin (Recommended)',
        'Grid and List views only (keep Details drag simple)',
        'Include optional Explorer-style checkbox selection column too'
      ]
    }
  },
  {
    id: 'custom-property-columns',
    num: 10,
    category: 'views-visuals',
    title: 'Custom Windows Property Columns & Divider Auto-Fit',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'L',
    summary: 'Details view shows fixed columns only; rustyfiles lets users pick any Windows Shell IPropertyDescription column (Dimensions, Duration, Camera, Authors, Bitrate) with async bounded caching.',
    demoHint: 'Search/toggle metadata columns in the "More Columns…" picker and click "Auto-Fit" to resize column widths live.',
    rustyfiles: {
      whatItDoes: 'Exposes a searchable "More columns…" overlay listing system IPropertyDescription schemas (Pictures, Music, Video, Documents, All), fetches values off-thread with a 2s per-file timeout + 60s backoff for hung handlers, supports sorting/grouping by property, and double-click auto-fits column dividers.',
      highlights: [
        'Bounded process-wide PropCache avoids re-reading unchanged files.',
        'Hung third-party shell property handlers are backed off for 60s so folders never stall.',
        'Auto-sizing columns shrink/grow to fit rendered text; double-click divider resets to auto.'
      ],
      refs: ['crates/rf-app/src/prop_chooser.rs', 'crates/rf-app/src/folder_view/prop_cols.rs', 'crates/rf-win/src/propcols.rs', 'crates/rf-app/src/folder_view/auto_cols.rs']
    },
    sharpExplorer: {
      today: 'Details view has fixed columns: Name, Type, Size, optional Allocated/% of Parent (when FolderSizeColumns is on), and Modified.',
      missing: [
        'No "More columns…" picker or column visibility toggle (e.g., hide Type/Modified).',
        'No Windows IPropertyDescription / IPropertyStore metadata column loader.',
        'No double-click column header divider auto-fit.'
      ],
      refs: ['src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.Core/Listing/FolderCatalog.cs']
    },
    solution: {
      overview: 'Create a COM-safe PropertyColumnService in SharpExplorer.Platform.Windows running on a background STA lane (with 2s timeout + 60s handler backoff) reading canonical System.* properties (Image.Dimensions, Media.Duration, Audio.EncodingBitrate, Photo.CameraModel, Author). Add a column chooser popover triggered by right-clicking any column header, storing per-folder columns in folder-columns.json.',
      filesToTouch: [
        'src/SharpExplorer.Platform.Windows/PropertyColumnService.cs (new)',
        'src/SharpExplorer.Core/Listing/FolderCatalog.cs',
        'src/SharpExplorer.App/Controls/FileCanvas.cs',
        'src/SharpExplorer.App/Dialogs/ColumnChooserPopover.cs (new)'
      ],
      guardrails: [
        'Only fetch property values for currently visible viewport rows + small overscan.',
        'Use explicit COM vtable wrappers or [GeneratedComInterface] for NativeAOT compatibility.'
      ],
      verification: 'Verify Dimensions and Duration populate on a sample Pictures/Videos folder without blocking scroll; test double-click divider auto-fit.'
    },
    visualElements: [
      { pin: 1, name: 'Right-Click Column Chooser', target: 'ColumnChooserPopover.cs', spec: 'Searchable checklist grouped by General / Pictures / Audio / Video / Documents.' },
      { pin: 2, name: 'Dynamic Metadata Header', target: 'FileCanvas.cs', spec: 'Draggable, sortable extra column headers populated lazily with formatted property values.' },
      { pin: 3, name: 'Auto-Fit Divider Handle', target: 'FileCanvas.cs', spec: 'Double-clicking a header border measures visible cell text width and snaps column width.' }
    ],
    designQuestion: {
      prompt: 'Which metadata provider should power custom columns?',
      recommended: 'Windows IPropertyStore on Windows + managed EXIF/MP4 header fast-path (Recommended)',
      options: [
        'Windows IPropertyStore on Windows + managed EXIF/MP4 header fast-path (Recommended)',
        'Pure cross-platform parsers only (no COM shell handlers)',
        'Basic column show/hide & Created column first'
      ]
    }
  },
  {
    id: 'heatmap-compact-duration',
    num: 11,
    category: 'views-visuals',
    title: 'File Age Heatmap, Compact Density & Selection Duration',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P2',
    effort: 'S',
    summary: 'SHIPPED: Status bar combined media duration readout (MediaDurationReader pure-managed header parser + async ffprobe fallback + cache). Remaining: File Age Heatmap and Compact Density toggle.',
    demoHint: 'Toggle Heatmap style (Off / Row Tint / Age Pill), toggle Compact density (30px → 22px), and check media rows for live duration sum.',
    rustyfiles: {
      whatItDoes: 'Offers a 15-stop logarithmic File Age Heatmap (row background tint or colored age badge column), Explorer Compact View (30px → 22px rows), PiP Compact Overlay window, and opt-in status bar combined media duration for selected audio/video.',
      highlights: [
        'Heatmap instantly spotlights files modified minutes/hours/days ago inside busy build/download folders.',
        'Media duration uses fast pure-Rust header scans for MP4/MOV/MKV/WebM (SSD fan-out, HDD sequential guard).'
      ],
      refs: ['crates/rf-app/src/folder_view/file_age.rs', 'crates/rf-app/src/folder_view/sel_duration.rs', 'crates/rf-core/src/media_duration.rs']
    },
    sharpExplorer: {
      today: 'SHIPPED: MediaDurationReader (pure-managed, NativeAOT-safe header parsing for MP4/MOV/M4A, MKV/WebM/MKA, WAV, FLAC, AVI, Ogg/Opus, MP3) + MainWindow StatusMediaDuration async aggregator with caching, cloud-placeholder skip, cancellation, and ffprobe fallback. AppSettings.DetailsRowHeight exists in settings JSON.',
      missing: [
        'No UI toggle for Compact View / DetailsRowHeight.',
        'No File Age Heatmap tinting or colored age pills.'
      ],
      refs: ['src/SharpExplorer.Core/Cache/MediaDurationReader.cs', 'src/SharpExplorer.Core/Settings/AppSettings.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml']
    },
    solution: {
      overview: 'Expose Compact View toggle (sets DetailsRowHeight to 22px vs 30px) in View menu and Settings. Add pure AgeHeatmap.GetBucket(modifiedUtc, nowUtc) returning one of 15 ARGB stops drawn inside FileCanvas without allocating. Add an async SelectionDurationAggregator reusing VideoPreviewHelper / lightweight header parsing to show total duration in the status bar.',
      filesToTouch: [
        'src/SharpExplorer.Core/Listing/AgeHeatmap.cs (new)',
        'src/SharpExplorer.App/Controls/FileCanvas.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Heatmap colors live in a static readonly uint[15] array — zero per-row allocations.',
        'Cancel duration probes immediately when selection changes.'
      ],
      verification: 'Unit test AgeHeatmap 15-stop boundaries; toggle Compact & Heatmap in --demo-capture.'
    },
    visualElements: [
      { pin: 1, name: 'Age Heatmap Pill / Row Tint', target: 'FileCanvas.cs', spec: 'Subtle logarithmic color scale from hot amber/emerald (just now) to muted slate (>1 year).' },
      { pin: 2, name: 'Compact Density Toggle', target: 'MainWindow.axaml', spec: 'Switches DetailsRowHeight between 30px (Comfortable) and 22px (Compact).' },
      { pin: 3, name: 'Status Bar Duration Sum', target: 'MainWindow.axaml', spec: 'Appears when ≥1 audio/video file is selected, e.g., "3 media · 14:32 total".' }
    ],
    designQuestion: {
      prompt: 'How should the File Age Heatmap render when enabled?',
      recommended: 'Colored age pill inside Modified column (subtle, clean) (Recommended)',
      options: [
        'Colored age pill inside Modified column (subtle, clean) (Recommended)',
        'Full-row translucent tint (One Commander style)',
        'Offer both styles in Settings (off by default)'
      ]
    }
  },
  {
    id: 'dual-pane-parity-compare',
    num: 12,
    category: 'views-visuals',
    title: 'Full Dual-Pane Parity, TC Confirm & Live Folder Compare',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'L',
    summary: 'FIXED both Dual-Pane bugs: F5/F6 now honor _settings.TcKeys & _settings.TcConfirmOps (leaving F5 refresh working normally when TcKeys is off), and SecondaryCanvas now runs its own integrated folder-size scan sharing _sizeNodeCache. Secondary pane still lacks address/filter/watcher/Git/archive/Undo refresh and stacked live compare.',
    demoHint: 'Switch Side-by-Side vs Stacked split, toggle Live Compare (Shift+F2), click Select Differences, and test F5 Copy with TC confirm.',
    rustyfiles: {
      whatItDoes: 'True symmetrical dual panes (side-by-side or stacked, independent address bars/tabs/watchers/Git/status counts), Total Commander mode (tc_keys, tc_confirm_ops editable target dialog), and live reactive in-pane Folder Compare (Shift+F2) with recursive subfolder diff, byte-by-byte content compare, and Select Differences.',
      highlights: [
        '2-second FAT/exFAT timestamp tolerance in Folder Compare.',
        'Supports "Compare contents too" via streaming unbuffered reads and "Select what\'s different" for instant F5 sync.',
        'TC confirm dialog shows item count, editable target path, and Confirm/Cancel.'
      ],
      refs: ['crates/rf-core/src/panecompare.rs', 'crates/rf-core/src/treecompare.rs', 'crates/rf-app/src/folder_view/compare.rs', 'crates/rf-app/src/tc_confirm.rs']
    },
    sharpExplorer: {
      today: 'DualPaneButton/F3 toggles 50/50 split with SecondaryCanvas and active-pane accent border; F5/F6 now honor _settings.TcKeys & _settings.TcConfirmOps (showing editable AppDialogs.ConfirmTcTransferAsync destination dialog when enabled, and letting plain F5 refresh the active pane when TcKeys is off); SecondaryCanvas runs its own StartSecondaryIntegratedSizeScan sharing _sizeNodeCache; SecondaryVerticalBar, ColumnHeaderClicked, NavigateUpRequested, ToggleQuickPreview, Ctrl+Shift+H, and UpdateStatusBar track _secondaryActive; and ExplorerUtilities.CompareFolders uses streaming SHA-256 (OOM risk fixed).',
      missing: [
        'Secondary pane has no own address bar, back/forward/up, filter box, watcher, Git badges, archive browsing, Undo/Redo refresh, or stacked split mode.',
        'Folder Compare is still a read-only modal rather than an in-pane reactive Shift+F2 overlay.'
      ],
      refs: ['src/SharpExplorer.App/Views/MainWindow.axaml.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs', 'src/SharpExplorer.Core/Utilities/ExplorerUtilities.cs']
    },
    solution: {
      overview: 'Refactor pane state into a reusable PaneController class instantiated symmetrically for Primary and Secondary panes (fixing scrollbar, sort headers, status counts, watcher, Git, and own mini address bar/toolbar). Replace File.ReadAllBytes in ExplorerUtilities.CompareFolders with pooled streaming SHA-256 + 2s FAT tolerance + cancellation. Add an in-pane compare overlay coloring Newer/Older/Unique/Differs rows, Select Differences, and wire TcConfirmOps dialog for F5/F6.',
      filesToTouch: [
        'src/SharpExplorer.App/Views/MainWindow.axaml',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs',
        'src/SharpExplorer.Core/Utilities/ExplorerUtilities.cs',
        'src/SharpExplorer.App/Dialogs/AppDialogs.cs'
      ],
      guardrails: [
        'Use ArrayPool<byte>.Shared 1 MiB buffers for content comparison — zero LOH/OOM risk on multi-GB files.',
        'Cancel active compare scans immediately if either pane navigates.'
      ],
      verification: 'Unit test CompareFolders on 10 MB+ files and 2s FAT slack; verify SecondaryVerticalBar scrolling and Shift+F2 → Select Diffs → F5 flow.'
    },
    visualElements: [
      { pin: 1, name: 'Symmetrical Secondary Mini-Toolbar', target: 'MainWindow.axaml', spec: 'Compact Back/Up + editable path bar + filter icon scoped to the right/bottom pane.' },
      { pin: 2, name: 'In-Pane Compare Badges', target: 'FileCanvas.cs', spec: 'Color-coded row pills: Newer (green), Older (amber), Unique (blue), Differs (red), plus Select Diffs action.' },
      { pin: 3, name: 'TC Confirm F5/F6 Dialog', target: 'AppDialogs.cs', spec: 'Editable destination path textbox, item summary, and instant Copy/Move confirmation when TcConfirmOps is enabled.' }
    ],
    designQuestion: {
      prompt: 'How should Dual Pane evolve in SharpExplorer?',
      recommended: 'Symmetrical PaneController + Side-by-Side/Stacked + live Shift+F2 compare (Recommended)',
      options: [
        'Symmetrical PaneController + Side-by-Side/Stacked + live Shift+F2 compare (Recommended)',
        'Fix secondary bugs + streaming CompareFolders first (keep shared toolbar)',
        'Full Total Commander mode with separate cursor vs marked selection'
      ]
    }
  },
  {
    id: 'sidebar-cloud-libs-groups',
    num: 13,
    category: 'views-visuals',
    title: 'Cloud Sync Roots, WSL, Libraries, Custom Groups & Icon Rail',
    status: 'fixed-recent',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'M',
    summary: 'SHIPPED (full-shell-places): Off-thread SyncRootDiscovery (Cloud roots, WSL distros, .library-ms Libraries, MTP devices), Recycle Bin shortcut, user-defined collapsible Custom Sidebar Groups, collapsible sections, and 52px Icon-Rail toggle.',
    demoHint: 'Switch Full Sidebar vs Icon Rail, fold/expand Cloud/WSL/Libraries/Custom Groups, or add a new Custom Group.',
    rustyfiles: {
      whatItDoes: 'Modular collapsible sidebar with Icon-Rail mode, 4 density modes, independent text scaling, auto-detected Cloud Sync Roots (SyncRootManager + Desktop\\NameSpace deduped), WSL distros, Windows .library-ms Libraries, MTP Devices, Recycle Bin, Tags, and OneCommander-style Custom Sidebar Groups.',
      highlights: [
        'Tree view is virtualized with smooth horizontal auto-slide (180ms spring) for deep folders.',
        'Pins and custom groups automatically follow folder rename/move/delete.',
        'Supports custom folders added under Drives with 11 selectable icon styles.'
      ],
      refs: ['crates/rf-app/src/places.rs', 'crates/rf-app/src/sidebar_tree.rs', 'crates/rf-app/src/sidebar_groups.rs', 'crates/rf-win/src/syncroots.rs']
    },
    sharpExplorer: {
      today: 'Resizable sidebar (190–460px) with hardcoded 4 Quick Access items, PinnedFolders, and Drive Cards / lazy Folder Tree (capped at 120 subfolders/node).',
      missing: [
        'No Cloud sync root discovery (OneDrive, Dropbox, Google Drive, iCloud, Proton, Nextcloud, MEGA).',
        'No WSL distro discovery (\\\\wsl.localhost\\<distro>).',
        'No Windows Libraries (.library-ms), MTP Devices, Recycle Bin, Network discovery, or Tags section.',
        'No Custom Sidebar Groups, collapsible sections, or narrow Icon-Rail collapse mode.'
      ],
      refs: ['src/SharpExplorer.App/Views/MainWindow.axaml.cs', 'src/SharpExplorer.Platform.Windows/Win32NetworkAndDrives.cs']
    },
    solution: {
      overview: 'Add SyncRootDiscovery in SharpExplorer.Platform.Windows reading HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\SyncRootManager and Desktop\\NameSpace (deduped), plus WSL registry enumeration (Lxss). Add LibraryProvider reading .library-ms XML. Enhance MainWindow sidebar with collapsible section headers, user-defined SidebarGroups in AppSettings, and a 48px Icon-Rail toggle button.',
      filesToTouch: [
        'src/SharpExplorer.Platform.Windows/SyncRootDiscovery.cs (new)',
        'src/SharpExplorer.Core/Model/SidebarGroupStore.cs (new)',
        'src/SharpExplorer.App/Views/MainWindow.axaml',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Query Registry/WSL/Libraries strictly on a background task; cache until manual refresh or device change.',
        'Never touch cloud placeholders during discovery (read path strings only).'
      ],
      verification: 'Verify OneDrive/WSL/Recycle Bin appear on Windows 11 with valid icons; test collapse-to-rail and drag-to-group.'
    },
    visualElements: [
      { pin: 1, name: 'Icon-Rail Collapse Toggle', target: 'MainWindow.axaml', spec: 'Shrinks sidebar from 190–460px down to a clean 48px vertical icon strip with hover tooltips.' },
      { pin: 2, name: 'Cloud & WSL Section', target: 'SyncRootDiscovery.cs', spec: 'Deduplicated OneDrive/Dropbox/Drive/Proton roots + \\\\wsl.localhost\\<distro> quick entries.' },
      { pin: 3, name: 'Custom Sidebar Group Header', target: 'SidebarGroupStore.cs', spec: 'Foldable user-named folder groups accepting drag-and-drop folders directly onto headings.' }
    ],
    designQuestion: {
      prompt: 'Which sidebar additions matter most to you right now?',
      recommended: 'Cloud Roots + Recycle Bin + WSL + Collapsible Sections (Recommended)',
      options: [
        'Cloud Roots + Recycle Bin + WSL + Collapsible Sections (Recommended)',
        'Add Custom Sidebar Groups & Icon-Rail mode too',
        'Add Windows .library-ms Libraries & MTP phone browsing too'
      ]
    }
  },
  {
    id: 'git-column-propagation-actions',
    num: 14,
    category: 'views-visuals',
    title: 'Git Status Column, Folder Propagation & Repo Actions',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'M',
    summary: 'Git porcelain rename/quoted-path parsing is now FIXED — remaining gaps: parent-folder dirty roll-up, dedicated toggleable Git column, branch ahead/behind pill, and Pull/Push/Commit actions.',
    demoHint: 'Toggle modified/untracked state on nested files to watch parent folders inherit dirty badges, and test branch Pull/Push/Commit.',
    rustyfiles: {
      whatItDoes: 'Runs git status --porcelain=v2 -z off-thread, propagates status upward to parent folders (Conflicted > Modified > Untracked), shows a dedicated auto-hiding Git column + hover badge, displays branch + ahead/behind in the status bar, and offers Pull/Push/Fetch/Commit/Branch/Remote UI via Status Center.',
      highlights: [
        'Handles renames, quoted Unicode filenames, and Sandboxie exclusion cleanly.',
        'Git column auto-hides automatically outside Git repositories.'
      ],
      refs: ['crates/rf-win/src/git.rs', 'crates/rf-app/src/git_ui.rs']
    },
    sharpExplorer: {
      today: 'MainWindow.RefreshGitBadgesAsync calls ExplorerUtilities.ParseGitPorcelainStatus (FIXED: now parses R/C "old -> new" renames and quoted filenames) and renders colored M/A/D/? pills inside Details Name column.',
      missing: [
        'No parent-folder dirty propagation (folders always look clean even with modified files inside).',
        'Not rendered as a dedicated toggleable column or inside Grid/List tiles.',
        'No status bar branch / ahead-behind pill or Pull / Push / Fetch / Commit actions.'
      ],
      refs: ['src/SharpExplorer.Core/Utilities/ExplorerUtilities.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Upgrade ParseGitPorcelainStatus to support --porcelain=v2 -z (NUL-delimited, zero quoting bugs, branch header parsing for oid/head/ab ahead-behind). Roll up child severities into parent folder dictionary entries (Conflicted > Modified > Added > Untracked). Add a compact branch pill in the status bar with a Git Actions menu (Fetch, Pull, Push, Commit prompt) executing async in OperationQueue.',
      filesToTouch: [
        'src/SharpExplorer.Core/Utilities/ExplorerUtilities.cs',
        'src/SharpExplorer.App/Controls/FileCanvas.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Debounce git refreshes (>= 500ms) and cancel previous process if folder changes.',
        'Always pass UseShellExecute=false, ArgumentList, and GIT_OPTIONAL_LOCKS=0 so SharpExplorer never locks .git/index!'
      ],
      verification: 'Unit test porcelain v2 -z parsing with renames, conflicts, Unicode names, and parent roll-up; test in SharpExplorer repo itself.'
    },
    visualElements: [
      { pin: 1, name: 'Parent Folder Roll-Up Badge', target: 'FileCanvas.cs', spec: 'Propagated status dot/letter (Conflicted red > Modified amber > Untracked blue) on folder rows & Grid tiles.' },
      { pin: 2, name: 'Auto-Hiding Git Column', target: 'FileCanvas.cs', spec: 'Dedicated narrow column visible only inside a Git worktree.' },
      { pin: 3, name: 'Status Bar Branch & Sync Pill', target: 'MainWindow.axaml', spec: 'Shows branch icon, name, ↑ahead / ↓behind counts, and click menu for Fetch/Pull/Push/Commit.' }
    ],
    designQuestion: {
      prompt: 'How deep should Git integration go in SharpExplorer?',
      recommended: 'Porcelain v2 + folder propagation + branch ↑↓ + Fetch/Pull/Push (Recommended)',
      options: [
        'Porcelain v2 + folder propagation + branch ↑↓ + Fetch/Pull/Push (Recommended)',
        'Read-only badges & branch indicator only (no write commands)',
        'Full Git panel with inline staging and commit diff view'
      ]
    }
  },
  {
    id: 'win32-enum-polish',
    num: 15,
    category: 'views-visuals',
    title: 'Win32 Enumeration Polish (desktop.ini, HasSubfolder, Real NTFS Size)',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'M',
    summary: 'Win32FileEnumerator uses fast FindFirstFileExW, but skips desktop.ini localized labels, never sets HasSubfolder, hardcodes 4 KB cluster size in FolderSizeScanner, omits NoDrives policy, and does not cache SMB probes.',
    demoHint: 'Toggle each Win32 enhancement below to compare raw filesystem output vs polished Explorer-accurate metadata.',
    rustyfiles: {
      whatItDoes: 'Resolves localized desktop.ini folder names off-thread (local only), probes has_subfolder for instant tree chevrons, resolves legacy junction AccessDenied targets, computes true NTFS allocated size (handling compression/clusters), honors NoDrives policy, and caches SMB probes.',
      highlights: [
        'Avoids 21-second SMB hangs while remaining responsive on repeat visits.',
        'WOF/compact.exe compressed files show real allocated size on disk instead of misleading 4 KB rounding.'
      ],
      refs: ['crates/rf-win/src/dir.rs', 'crates/rf-win/src/foldersize.rs', 'crates/rf-win/src/drives.rs']
    },
    sharpExplorer: {
      today: 'Win32FileEnumerator implements FindFirstFileExW (with FindExInfoStandard fallback), \\\\?\\ long paths, 2s TCP:445 SMB probe, and Cloud Files reparse tags.',
      missing: [
        'No desktop.ini localized folder labels (LocalizedResourceName).',
        'EntryFlags.HasSubfolder is declared in Entry.cs but never populated by any enumerator.',
        'No legacy junction AccessDenied target resolution.',
        'FolderSizeScanner hardcodes 4096-byte cluster rounding instead of real NTFS GetCompressedFileSizeW / GetDiskFreeSpaceW cluster size.',
        'No HKCU/HKLM NoDrives policy filtering; TCP:445 SMB probe runs uncached and misses SMB-over-QUIC (443).'
      ],
      refs: ['src/SharpExplorer.Platform.Windows/Win32FileEnumerator.cs', 'src/SharpExplorer.Core/Utilities/FolderSizeScanner.cs', 'src/SharpExplorer.Platform.Windows/Win32NetworkAndDrives.cs']
    },
    solution: {
      overview: 'Add off-thread desktop.ini SHGetLocalizedName lookup for local known folders only, optional lightweight FindFirstFileExW subfolder peek on tree expansion to set HasSubfolder, GetCompressedFileSizeW for real allocated size on NTFS compressed/sparse files, NoDrives bitmask check in Win32DriveProvider, and a 30s TTL cache for SMB probes (checking 445 + falling back cleanly if QUIC/443).',
      filesToTouch: [
        'src/SharpExplorer.Platform.Windows/Win32FileEnumerator.cs',
        'src/SharpExplorer.Platform.Windows/Win32NetworkAndDrives.cs',
        'src/SharpExplorer.Core/Utilities/FolderSizeScanner.cs'
      ],
      guardrails: [
        'Never read desktop.ini on network/SMB/WSL paths during initial folder listing.',
        'Use [LibraryImport] for GetCompressedFileSizeW and SHGetLocalizedName (NativeAOT-clean).'
      ],
      verification: 'Unit test NoDrives bitmask parsing and SMB probe TTL cache; test allocated size against a compact.exe-compressed fixture folder.'
    },
    visualElements: [
      { pin: 1, name: 'Localized Folder Display Name', target: 'Win32FileEnumerator.cs', spec: 'Displays "My Pictures" / localized label while preserving exact underlying filesystem path.' },
      { pin: 2, name: 'Accurate Expand Chevron', target: 'MainWindow.axaml.cs', spec: 'Hides sidebar folder-tree chevron automatically when EntryFlags.HasSubfolder is false.' },
      { pin: 3, name: 'Real NTFS Allocated Column', target: 'FolderSizeScanner.cs', spec: 'Uses GetCompressedFileSizeW so sparse/compressed files show true disk consumption.' }
    ],
    designQuestion: {
      prompt: 'Should FolderSizeScanner switch to FindFirstFileExW as well for faster scanning?',
      recommended: 'Yes — reuse Win32FileEnumerator fast path + GetCompressedFileSizeW (Recommended)',
      options: [
        'Yes — reuse Win32FileEnumerator fast path + GetCompressedFileSizeW (Recommended)',
        'Keep DirectoryInfo, just fix allocated size + desktop.ini',
        'Also add optional NTFS MFT fast scan later via elevation helper'
      ]
    }
  },
  {
    id: 'local-name-index-usn',
    num: 16,
    category: 'search-index',
    title: 'Local Drive Name Index & Unprivileged USN Journal Sync',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'XL',
    summary: 'Recursive search currently walks the filesystem from scratch (capped at 5,000 results); rustyfiles maintains a compact 9-byte/entry RAM index synced in ~0.2s via NTFS unprivileged USN journal.',
    demoHint: 'Type a query to compare instant in-memory Index lookup vs disk walk timing, and trigger a simulated 0.2s Startup USN Delta Sync.',
    rustyfiles: {
      whatItDoes: 'Maintains a compact struct-of-arrays local drive index (9 bytes per entry: parent_id, name_id, attrs + deduplicated UTF-8 string pool). Saved to .rfidx and synced at startup via FSCTL_READ_UNPRIVILEGED_USN_JOURNAL (no admin rights needed on Win10 1709+) so only changed folders are re-read.',
      highlights: [
        'Searches 3.6M+ files in ~0.38s matching each unique filename once.',
        'HDD indexing defers until idle; skips reparse points, caches, node_modules, and .git.',
        'USN polling keeps NTFS live; FAT/exFAT uses recursive watcher auto-released on USB eject.'
      ],
      refs: ['crates/rf-win/src/nameindex.rs', 'crates/rf-win/src/usn.rs', 'crates/rf-win/src/indexer.rs']
    },
    sharpExplorer: {
      today: 'StartRecursiveSearch runs a BFS DirectoryInfo.EnumerateFileSystemInfos() walk starting at ActiveTab.Path, streaming batches every 150ms up to a 5,000-item cap.',
      missing: [
        'No persistent local drive name index (.rfidx equivalent).',
        'No NTFS unprivileged USN journal reader (FSCTL_READ_UNPRIVILEGED_USN_JOURNAL).',
        'No deduplicated name pool for sub-second whole-drive searches.'
      ],
      refs: ['src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Build a zero-reference flat SoA NameIndex in SharpExplorer.Core (int[] parentIds, int[] nameIds, byte[] attrs, contiguous UTF-8 byte buffer + open-address hash table for name dedup). On Windows, add UsnJournalReader using [LibraryImport] DeviceIoControl(FSCTL_READ_UNPRIVILEGED_USN_JOURNAL) to fetch modified parent FileReferenceNumbers on startup. Persist index binary snapshots outside the GC heap.',
      filesToTouch: [
        'src/SharpExplorer.Core/Search/NameIndex.cs (new)',
        'src/SharpExplorer.Platform.Windows/UsnJournalReader.cs (new)',
        'src/SharpExplorer.Platform.Windows/DriveIndexerService.cs (new)',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Use flat unmanaged/primitive arrays only — zero per-file C# object allocations (4M objects would crush GC!).',
        'Run indexer threads at BelowNormal priority and abort/release handles cleanly on USB eject.'
      ],
      verification: 'Unit test NameIndex dedup, serialize/deserialize, and multi-pattern match alloc budget; benchmark 1M-entry query time in SharpExplorer.Benchmarks.'
    },
    visualElements: [
      { pin: 1, name: 'Index Status Indicator', target: 'MainWindow.axaml', spec: 'Subtle status pill: Indexed (4.2M) / Syncing USN… / Disk Walk fallback.' },
      { pin: 2, name: 'SoA Deduplicated Memory Meter', target: 'AppDialogs.cs', spec: 'Shows entry count, unique name count, RAM footprint, and excluded folders list.' },
      { pin: 3, name: 'Instant Scoped Results', target: 'FileCanvas.cs', spec: 'Streams matches from NameIndex in <100ms filtered to current folder subtree or entire PC.' }
    ],
    designQuestion: {
      prompt: 'Should SharpExplorer build its own USN-synced NameIndex or rely on Everything IPC when installed?',
      recommended: 'Start with Everything IPC (fast win), then add built-in NameIndex (Recommended)',
      options: [
        'Start with Everything IPC (fast win), then add built-in NameIndex (Recommended)',
        'Build own NameIndex right away so zero third-party app is needed',
        'Keep recursive BFS walk only (lowest RAM usage)'
      ]
    }
  },
  {
    id: 'everything-ipc',
    num: 17,
    category: 'search-index',
    title: 'Everything 1.4 / 1.5a WM_COPYDATA IPC',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'M',
    summary: 'PLAN.md explicitly includes optional Everything IPC (WM_COPYDATA QUERY2W, 1500ms timeout, 64 MiB cap) for instant folder sizes and search fallback, but it is not implemented yet.',
    demoHint: 'Switch between Slow Disk Walk and Everything WM_COPYDATA IPC to see instant folder sizes populate and inspect the IPC query payload.',
    rustyfiles: {
      whatItDoes: 'Communicates directly with running Everything 1.4 or 1.5a via WM_COPYDATA (EVERYTHING_IPC_COPYDATA_QUERY2W) using a dedicated message-only receiver window and 1500ms SendMessageTimeoutW.',
      highlights: [
        'Zero dependency on Everything SDK DLL — works out-of-the-box if Everything is running.',
        'Powers instant batched folder sizes (parent:"<dir>" folder:, 10s cache cleared on F5).',
        'Also serves as instant search backend in Quick Jump when local index is cold.'
      ],
      refs: ['crates/rf-win/src/everything.rs', 'crates/rf-app/src/quick_jump.rs']
    },
    sharpExplorer: {
      today: 'Not implemented anywhere in SharpExplorer.Platform.Windows.',
      missing: [
        'No Everything window discovery (EVERYTHING_TASKBAR_NOTIFICATION / 1.5a).',
        'No message-only HWND receiver for WM_COPYDATA QUERY2W.',
        'No 1500ms timeout or 64 MiB response guard, and no batched parent: folder-size cache.'
      ],
      refs: ['src/SharpExplorer.Platform.Windows/Win32NetworkAndDrives.cs', 'src/SharpExplorer.Core/Utilities/FolderSizeScanner.cs']
    },
    solution: {
      overview: 'Create EverythingIpcClient in SharpExplorer.Platform.Windows using [LibraryImport] FindWindowW, CreateWindowExW (HWND_MESSAGE), SendMessageTimeoutW (SMTO_ABORTIFHUNG, 1500ms), and binary COPYDATASTRUCT parsing for QUERY2W (capped at 64 MiB). Hook optionally into FolderSizeScanner (batched parent: query with 10s cache cleared on F5) and recursive search.',
      filesToTouch: [
        'src/SharpExplorer.Platform.Windows/EverythingIpcClient.cs (new)',
        'src/SharpExplorer.Core/Settings/AppSettings.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Always execute IPC on a background thread; never block UI thread even if Everything hangs.',
        'Validate every returned string offset/length against the received buffer size to prevent OOB reads.'
      ],
      verification: 'Unit test binary QUERY2W packet encoder/decoder against synthetic byte vectors; manually test against live Everything 1.4/1.5a if installed.'
    },
    visualElements: [
      { pin: 1, name: 'IPC Source Badge', target: 'MainWindow.axaml', spec: 'Shows "Everything 1.5a" / "Local Walk" badge in search & folder-size bars.' },
      { pin: 2, name: 'Batched Query Inspector', target: 'EverythingIpcClient.cs', spec: 'Single IPC request fetches all direct subfolder sizes for the open directory.' },
      { pin: 3, name: 'Opt-in Settings Toggle', target: 'AppDialogs.cs', spec: '"Use Everything IPC for instant folder sizes & search" with live detection status.' }
    ],
    designQuestion: {
      prompt: 'Where should Everything IPC be enabled when Everything is detected?',
      recommended: 'Auto-use for instant Folder Sizes + opt-in toggle for Search (Recommended)',
      options: [
        'Auto-use for instant Folder Sizes + opt-in toggle for Search (Recommended)',
        'Strictly off until toggled on in Settings',
        'Use for both Search and Folder Sizes automatically'
      ]
    }
  },
  {
    id: 'search-kinds-aqs-path',
    num: 18,
    category: 'search-index',
    title: 'Search kind: Filters, Content Search (AQS) & Real Path Sort',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'M',
    summary: 'FIXED: SortKey.Path now sorts by real zero-alloc parent directory path — remaining gaps: kind: shortcuts, Windows Search content: indexing, NFD→NFC normalization, search history, and dedicated Folder column.',
    demoHint: 'Type a filter or click chips (kind:image, ext:pdf, -ext:tmp, content:budget) and toggle Group by Folder on results.',
    rustyfiles: {
      whatItDoes: 'Unifies ext:, -ext:, and 14 localized kind: expansions across live filter, disk walk, and name index; integrates Windows Search SystemIndex OLE DB for content: full-text queries; shows dedicated Folder/Path column + Group by Folder; and keeps last 10 search queries.',
      highlights: [
        'Rewrites content: → System.Search.Contents: so English queries work on non-English Windows.',
        'Applies NFD→NFC Unicode normalization before substring matching (macOS/Dropbox safe).'
      ],
      refs: ['crates/rf-core/src/namefilter.rs', 'crates/rf-app/src/search_kinds.rs', 'crates/rf-win/src/wsearch.rs']
    },
    sharpExplorer: {
      today: 'CompiledFilter supports text, ext:, -ext:, * / ? wildcards, and re: regexes. Recursive search reuses BuildRecursiveSearchMatcher. FIXED: AddressBarEngine.ClassifyInput expands %ENV% and ~ path tokens, and SortKey.Path in FolderCatalog now compares zero-alloc parent directory spans before breaking ties by NameKeys.',
      missing: [
        'BUG: Renaming nested recursive-search results (sub\\file.txt) fails BulkRenamePlanner.ValidateFileName because DirectoryEntryData.Name contains a backslash!',
        'No kind: filter expansion (kind:image, kind:video, kind:audio, kind:document, kind:archive, kind:code).',
        'No Windows Search SystemIndex content: full-text query backend.',
        'No NFD→NFC normalization in CompiledFilter, no tag: query wiring, no search history dropdown, no "Open Containing Folder" action, and no dedicated Folder column for search results.'
      ],
      refs: ['src/SharpExplorer.Core/Listing/FolderCatalog.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Expand CompiledFilter in FolderCatalog.cs with kind: lookup tables (zero-alloc extension sets), tag: predicate hooks, and NormalizationForm.FormC check for non-ASCII names. Add a dedicated Path column during recursive search results (SortKey.Path parent-directory sorting is already fixed) and persist a 10-item SearchHistory ring.',
      filesToTouch: [
        'src/SharpExplorer.Core/Listing/FolderCatalog.cs',
        'src/SharpExplorer.Core/Settings/AppSettings.cs',
        'src/SharpExplorer.App/Controls/FileCanvas.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Keep ASCII fast-path in CompiledFilter zero-allocation (never call string.Normalize on pure ASCII).',
        'Query Windows Search SystemIndex only on user Enter submit and fall back cleanly if service is disabled.'
      ],
      verification: 'Unit test kind: expansion, NFD→NFC matching, and real SortKey.Path ordering.'
    },
    visualElements: [
      { pin: 1, name: 'Filter Token Chips', target: 'MainWindow.axaml', spec: 'Clickable quick chips (Image, Video, Document, Archive, Size >10MB) inserted into FilterBox.' },
      { pin: 2, name: 'Search History Popover', target: 'MainWindow.axaml', spec: 'Shows last 10 submitted queries when FilterBox is focused.' },
      { pin: 3, name: 'Dedicated Path Column', target: 'FileCanvas.cs', spec: 'Auto-shown in Search mode so Name column stays clean and sortable independently of Path.' }
    ],
    designQuestion: {
      prompt: 'Should SharpExplorer integrate Windows Search SystemIndex for content: queries?',
      recommended: 'Yes as optional fallback for content: queries only (Recommended)',
      options: [
        'Yes as optional fallback for content: queries only (Recommended)',
        'Pure filename/kind/tag filters only — skip OLE DB content search',
        'Build a lightweight ripgrep-style text scanner instead of Windows Search'
      ]
    }
  }
];
