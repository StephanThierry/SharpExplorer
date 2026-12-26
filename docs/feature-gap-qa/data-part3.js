/* SharpExplorer vs rustyfiles v1.3.2 — Features 37–54 */
window.SE_FEATURES.push(
  {
    id: 'two-tier-gpu-thumb-cache',
    num: 37,
    category: 'preview-media',
    title: 'Two-Tier Unmanaged/GPU Thumbnail Cache & Shell Fallback',
    status: 'fixed-recent',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'M',
    summary: 'SHIPPED (skbitmap-lru-plus-fnv-disk-shell): Zero-alloc stackalloc ComputeKey, 16-byte FNV-1a verified disk headers with auto-delete on corruption, 512 MB / 30-day quota eviction, no duplicate byte[] LRU copy, Settings Clear Cache readout, and NativeAOT IShellItemImageFactory fallback (PDF/PSD/RAW/HEIC/Office/3D).',
    demoHint: 'Click file types (photo.jpg, icon.svg, doc.pdf, raw.cr3) to trace lookup latency through GPU LRU → Verified Disk Cache → Shell/Skia decoder.',
    rustyfiles: {
      whatItDoes: 'Two-tier cache storing decoded thumbnails outside the GC heap (GPU textures / unmanaged LRU scaled for DPI) backed by an atomic persistent disk cache using JPEG q85 / QOI alpha with FNV-1a integrity header and age/size eviction. Falls back to IShellItemImageFactory for exotic formats (PDF, PSD, RAW, Office).',
      highlights: [
        'Instant warm folder re-opens with zero GC pressure even on 2,000+ photos.',
        'Corrupt disk cache entries fail FNV-1a check and regenerate cleanly.'
      ],
      refs: ['crates/rf-app/src/thumb_cache.rs', 'crates/rf-app/src/image_cache.rs', 'crates/rf-win/src/thumb.rs']
    },
    sharpExplorer: {
      today: 'ThumbnailService loads 240px/720px async thumbnails for raster images, SVGs (SvgRasterizer), and videos (ffmpeg), storing raw .th files under %LocalAppData%\\SharpExplorer\\thumbs.',
      missing: [
        'Managed byte[] LRU lives on the GC heap (increases Gen2 pressure on huge photo folders).',
        'No FNV-1a checksum/format header on .th disk cache files.',
        'No disk cache max-size/age eviction policy; ComputeKey allocates 3 arrays per lookup.',
        'No IShellItemImageFactory Windows Shell thumbnail fallback (PDF, PSD, RAW, Office).'
      ],
      refs: ['src/SharpExplorer.Core/Cache/ThumbnailCache.cs', 'src/SharpExplorer.App/Services/ThumbnailService.cs']
    },
    solution: {
      overview: 'Store SKBitmap / native-backed Avalonia WriteableBitmap entries with explicit IDisposable LRU eviction (zero managed byte[] duplicate copy). Add a 16-byte binary header (magic, version, width/height, FNV-1a 64-bit hash) to disk cache entries and a background eviction cap (e.g., 512 MB / 30 days). Use stackalloc/Span for zero-alloc ComputeKey. Add IShellItemImageFactory fallback on the Preview STA lane.',
      filesToTouch: [
        'src/SharpExplorer.Core/Cache/ThumbnailCache.cs',
        'src/SharpExplorer.App/Services/ThumbnailService.cs',
        'src/SharpExplorer.Platform.Windows/ShellThumbnailProvider.cs (new)'
      ],
      guardrails: [
        'Dispose evicted bitmaps cleanly on UI-safe queue without racing active Skia draws.',
        'Cap IShellItemImageFactory requests with SIIGBF_THUMBNAILONLY | SIIGBF_INCACHEONLY option so slow cloud files never download.'
      ],
      verification: 'Unit test zero-alloc ComputeKey, FNV-1a corruption rejection, and LRU eviction cap; verify PDF/RAW thumbnails render in Grid view.'
    },
    visualElements: [
      { pin: 1, name: 'Tier Lookup Pipeline Trace', target: 'ThumbnailService.cs', spec: 'Tier 1: Unmanaged/GPU LRU (<0.1ms) → Tier 2: FNV-1a Disk Cache (~1ms) → Tier 3: Skia / Shell.' },
      { pin: 2, name: 'Shell Thumbnail Fallback Badge', target: 'ShellThumbnailProvider.cs', spec: 'Pulls native thumbnails for PDF, PSD, RAW, and Office docs via IShellItemImageFactory.' },
      { pin: 3, name: 'Disk Cache Quota Control', target: 'AppDialogs.cs', spec: 'Settings readout showing cache size + Clear Cache button + automatic 512 MB cap.' }
    ],
    designQuestion: {
      prompt: 'Which disk cache format & cap should SharpExplorer use?',
      recommended: 'JPEG q85 (opaque) / WebP or PNG (alpha) + FNV-1a header, 512 MB cap (Recommended)',
      options: [
        'JPEG q85 (opaque) / WebP or PNG (alpha) + FNV-1a header, 512 MB cap (Recommended)',
        'Keep .th raw format, just add FNV-1a header and 512 MB eviction',
        '1 GB disk cache cap for photographers'
      ]
    }
  },
  {
    id: 'treemap-duplicate-finder',
    num: 38,
    category: 'utilities-remote',
    title: 'Interactive Squarified Treemap & Duplicate File Finder',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'L',
    summary: 'FolderSizeWindow provides an awesome GPU-drawn tree-table analyzer, but lacks a clickable Squarified Treemap visualization, Logical vs Allocated metric toggle, and a Duplicate File Finder tab.',
    demoHint: 'Click any block inside the Squarified Treemap to drill down (click breadcrumb to go up!), or switch to Duplicate Finder to inspect 3-stage matching.',
    rustyfiles: {
      whatItDoes: 'Combines a fast Disk Usage analyzer (MFT fast scan option on HDD) with a 1-level-nested clickable Squarified Treemap, Logical vs Allocated toggle, mouse Back/Forward drill history, and a built-in Duplicate Finder tab (3-stage Size → 64 KB → Full hash, auto-ticking older copies while sparing system files and re-verifying before Recycle Bin).',
      highlights: [
        'Reuses the already-scanned DiskTree so switching to Duplicates takes zero extra directory walks.',
        'Refuses to delete duplicates on drives where Recycle Bin would permanently erase files.'
      ],
      refs: ['crates/rf-core/src/treemap.rs', 'crates/rf-app/src/disk_usage.rs', 'crates/rf-app/src/disk_dupes.rs', 'crates/rf-win/src/duplicates.rs']
    },
    sharpExplorer: {
      today: 'FolderSizeWindow + FolderSizeCanvas render a virtualized 7-column tree-table with gold proportional bars, hourglass badges, and cached FolderSizeNode trees.',
      missing: [
        'No Squarified Treemap visualization canvas.',
        'No built-in Duplicate Finder (3-stage Size → 64 KB → Full SHA-256).',
        'No Back/Forward drill history buttons or Logical vs Allocated treemap toggle.'
      ],
      refs: ['src/SharpExplorer.App/Dialogs/FolderSizeWindow.cs', 'src/SharpExplorer.App/Controls/FolderSizeCanvas.cs', 'src/SharpExplorer.Core/Utilities/FolderSizeScanner.cs']
    },
    solution: {
      overview: 'Implement pure SquarifiedTreemap.Layout(node, bounds) in SharpExplorer.Core returning flat RectF structs. Build a custom Skia TreemapCanvas control inside FolderSizeWindow with hover tooltips, click-to-drill, and Back/Forward history. Add a DuplicateFinderEngine (Size bucket → 64 KiB sample hash → streaming SHA-256 with cancellation) in a second tab reusing _rootNode, routing deletes through FastDeleteEngine Recycle Bin.',
      filesToTouch: [
        'src/SharpExplorer.Core/Utilities/SquarifiedTreemap.cs (new)',
        'src/SharpExplorer.Core/Utilities/DuplicateFinder.cs (new)',
        'src/SharpExplorer.App/Controls/TreemapCanvas.cs (new)',
        'src/SharpExplorer.App/Dialogs/FolderSizeWindow.cs'
      ],
      guardrails: [
        'Zero heap allocations per frame when hovering treemap rectangles; hit-test the cached flat RectF array.',
        'Re-check file size & mtime immediately before deleting any flagged duplicate.'
      ],
      verification: 'Unit test SquarifiedTreemap aspect ratio/bounds containment and DuplicateFinder 3-stage matching on temp files.'
    },
    visualElements: [
      { pin: 1, name: 'Tab Bar: Tree / Treemap / Duplicates', target: 'FolderSizeWindow.cs', spec: 'Seamless switcher sharing the single scanned FolderSizeNode tree in memory.' },
      { pin: 2, name: 'Interactive Squarified Treemap', target: 'TreemapCanvas.cs', spec: 'Color-coded by file category with 1-level nested borders, hover readout, and click-to-zoom.' },
      { pin: 3, name: 'Duplicate Group Auto-Select', target: 'FolderSizeWindow.cs', spec: 'Groups identical hashes, spares newest copy + system paths, and shows reclaimable GB total.' }
    ],
    designQuestion: {
      prompt: 'When auto-selecting duplicates for cleanup, which copy should be kept safe?',
      recommended: 'Keep newest modified copy (configurable: Oldest / Shortest path) (Recommended)',
      options: [
        'Keep newest modified copy (configurable: Oldest / Shortest path) (Recommended)',
        'Keep oldest original copy',
        'Never auto-select — require manual ticking'
      ]
    }
  },
  {
    id: 'ftp-sftp-remote-fs',
    num: 39,
    category: 'utilities-remote',
    title: 'Native FTP & SFTP Remote Tab Browsing',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'L',
    summary: 'AddressBarEngine.NormalizePath now preserves ftp://, sftp://, http://, https://, sharp:// URI schemes — FTP/SFTP enumerator, host-key trust dialog, and remote transfer adapter remain.',
    demoHint: 'Enter an sftp:// host, approve the SHA-256 known_hosts fingerprint dialog, browse remote folders, and trigger same-server move.',
    rustyfiles: {
      whatItDoes: 'Native ftp:// (WinINet passive + system proxy) and sftp:// (russh + russh-sftp) browsing directly inside normal tabs with connection pooling, OpenSSH agent (\\\\.\\pipe\\openssh-ssh-agent) → ~/.ssh/id_* → session-only password fallback, SHA-256 known_hosts fingerprint prompt, queued transfers, and instant same-server cut/paste.',
      highlights: [
        'Supports /~ remote home prefix and persists bookmarks/aliases without storing plaintext passwords.',
        'SFTP drag-out uses copy-only semantics for safety.'
      ],
      refs: ['crates/rf-win/src/ftp.rs', 'crates/rf-win/src/sftp.rs', 'crates/rf-win/src/remote.rs', 'crates/rf-app/src/sftp_ask.rs']
    },
    sharpExplorer: {
      today: 'AddressBarEngine.NormalizePath now preserves ftp://, sftp://, http://, https://, and sharp:// URI forward slashes. LocationKind has no Remote/Ftp/Sftp handling yet and no FTP/SFTP client exists.',
      missing: [
        'No FTP/SFTP enumerator, transfer adapter, or credential / known_hosts prompt dialog.',
        'No same-SFTP-server cut/paste move optimization.'
      ],
      refs: ['src/SharpExplorer.Core/Navigation/AddressBarEngine.cs', 'src/SharpExplorer.Platform.Abstractions/IPlatformServices.cs']
    },
    solution: {
      overview: 'Fix AddressBarEngine.NormalizePath first to preserve scheme:// URI forward slashes. Extend IPlatformServices with an IRemoteFileSystem abstraction (List, Download, Upload, Rename, Delete, MoveSameServer). Create a separate SharpExplorer.Remote project (optional/AOT-checked SSH/SFTP & FTP client), add a SHA-256 host-key trust dialog, and route remote downloads/uploads through the existing serial OperationQueue.',
      filesToTouch: [
        'src/SharpExplorer.Core/Navigation/AddressBarEngine.cs',
        'src/SharpExplorer.Remote/ (new project)',
        'src/SharpExplorer.App/Dialogs/SftpConnectDialog.cs (new)',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Strictly verify SSH host key fingerprints against ~/.ssh/known_hosts (never auto-accept unknown keys!).',
        'Never write passwords to settings.json or logs; keep credentials session-only or in Windows Credential Manager.'
      ],
      verification: 'Unit test NormalizePath preserves ftp://, sftp://, and file://; integration test against a local SFTP mock server.'
    },
    visualElements: [
      { pin: 1, name: 'Remote Address & Auth Pill', target: 'MainWindow.axaml', spec: 'Preserves sftp://user@host/path forward slashes with lock icon & disconnect button.' },
      { pin: 2, name: 'SHA-256 Host Key Trust Dialog', target: 'SftpConnectDialog.cs', spec: 'Displays ED25519 fingerprint, highlights key changes in red, offers Trust Once / Save to known_hosts.' },
      { pin: 3, name: 'Queued Remote Transfer Card', target: 'MainWindow.axaml', spec: 'Uploads/downloads flow directly through the existing serial Status Center queue.' }
    ],
    designQuestion: {
      prompt: 'Which remote protocols do you actually need in SharpExplorer?',
      recommended: 'SFTP (SSH) first — FTP/FTPS optional later (Recommended)',
      options: [
        'SFTP (SSH) first — FTP/FTPS optional later (Recommended)',
        'Both SFTP and FTP/FTPS in Milestone 5',
        'Skip — SMB/UNC + WinFsp/rclone mounts cover my needs'
      ]
    }
  },
  {
    id: 'tags-aliases-ui-persistence',
    num: 40,
    category: 'utilities-remote',
    title: 'Color Tags & @Folder Aliases Full UI + Persistence',
    status: 'bug-unwired',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'M',
    summary: 'FollowMoveOrRename now rewrites descendant tag keys and is wired into Rename/Undo/Redo with SyncPinsToSettings() — remaining gaps: Tags UI, tags.json persistence, @aliases UI, and tag: filter wiring.',
    demoHint: 'Click colored tag dots on rows, test boolean query "tag:Urgent AND NOT Done", and type "@docs" in the Alias Bar.',
    rustyfiles: {
      whatItDoes: 'Colored custom tags (tags.json) with Location::Tag(id) virtual views, Tag column/sort/group, corner color dots on icons, automatic follow across rename/move, safe delete/startup pruning (skipping offline/network drives), plus @alias folder shorthand with @ hotkey prefix autocomplete.',
      highlights: [
        'Boolean tag: queries support AND, OR, and NOT precedence.',
        'Pins and tags automatically follow parent folder renames/moves.'
      ],
      refs: ['crates/rf-app/src/tags.rs', 'crates/rf-core/src/tags.rs', 'crates/rf-app/src/aliases.rs']
    },
    sharpExplorer: {
      today: 'TagAndPinStore in Core implements Pins, Tags, boolean MatchesTagQuery, FollowMoveOrRename (FIXED: now rewrites descendant tag keys and is called on Rename/Undo/Redo with SyncPinsToSettings()), and TryAddAlias. Only Pins are rendered in the sidebar.',
      missing: [
        'Zero UI for adding/editing/filtering Tags or creating/managing @aliases.',
        'No tags.json persistence and no startup/delete pruning.',
        'MatchesTagQuery lacks parenthesis precedence and isn\'t wired into CompiledFilter.'
      ],
      refs: ['src/SharpExplorer.Core/Model/TagAndPinStore.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Fix FollowMoveOrRename to rewrite descendant paths under moved folders, and call it on every rename/move/merge. Persist tags in %AppData%\\SharpExplorer\\tags.json (source-gen JSON), add safe startup pruning (local fixed mounted drives only). Wire colored tag dots in FileCanvas, a context-menu Tags submenu, a sidebar Tags section, boolean tag: evaluation in CompiledFilter, and an @alias manager dialog.',
      filesToTouch: [
        'src/SharpExplorer.Core/Model/TagAndPinStore.cs',
        'src/SharpExplorer.Core/Listing/FolderCatalog.cs',
        'src/SharpExplorer.App/Controls/FileCanvas.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Never prune tags on offline, network, or unmounted removable drives during startup.',
        'Keep icon tag-dot rendering zero-allocation using pre-parsed uint color values.'
      ],
      verification: 'Unit test descendant FollowMoveOrRename, boolean tag: parenthesis precedence, and alias char validation.'
    },
    visualElements: [
      { pin: 1, name: 'Icon Corner Tag Dots', target: 'FileCanvas.cs', spec: 'Crisp 6px stacked color circles drawn beside filenames or thumbnail corners.' },
      { pin: 2, name: 'Boolean tag: Filter Input', target: 'FolderCatalog.cs', spec: 'Supports tag:Urgent AND (Review OR Active) AND NOT Done right inside FilterBox.' },
      { pin: 3, name: '@Alias Manager & Autocomplete', target: 'MainWindow.axaml.cs', spec: 'Typing @ in the address bar lists aliases immediately with target path subtitles.' }
    ],
    designQuestion: {
      prompt: 'How should tags be stored?',
      recommended: 'Central %AppData%\\SharpExplorer\\tags.json (portable, works on FAT/exFAT) (Recommended)',
      options: [
        'Central %AppData%\\SharpExplorer\\tags.json (portable, works on FAT/exFAT) (Recommended)',
        'NTFS Alternate Data Streams (survives Explorer moves outside app)',
        'Hybrid: JSON primary + optional ADS mirror'
      ]
    }
  },
  {
    id: 'in-app-speed-test',
    num: 41,
    category: 'utilities-remote',
    title: 'In-App Speed Test & Visual Race Replay',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P2',
    effort: 'M',
    summary: 'SharpExplorer has a console BenchmarkDotNet project, but no built-in Settings → Speed Test page with animated comparisons against File Explorer.',
    demoHint: 'Click "Run Live Race" to animate a head-to-head comparison across 100k listing, 10k small copy, and 20k Recycle Bin.',
    rustyfiles: {
      whatItDoes: 'Built-in Settings → Speed test running isolated fresh-process benchmarks (Empty / 1k / 10k / 100k files / 2k images; median of 3 runs, CPU & private RAM) against installed competitors, plus copy/delete/extract engine races with animated real-time race replay.',
      highlights: [
        'Generates deterministic temp fixtures and cleans them up safely on exit.',
        'Exports shareable Markdown/results summary.'
      ],
      refs: ['crates/rf-app/src/bench.rs', 'crates/rf-app/src/bench_view.rs', 'crates/rf-win/src/bench.rs']
    },
    sharpExplorer: {
      today: 'tests/SharpExplorer.Benchmarks/Program.cs exists as a standalone CLI benchmark.',
      missing: [
        'No in-app Speed Test UI or animated race replay.',
        'No head-to-head engine comparison against Windows File Explorer.'
      ],
      refs: ['tests/SharpExplorer.Benchmarks/Program.cs']
    },
    solution: {
      overview: 'Expose a lightweight BenchmarkRunner in SharpExplorer.App (optional Settings → Speed Test card) reusing temp-folder fixture generation for 10k/100k listing, sort/filter time, GC allocation count, copy throughput, and recycle speed, paired with clean animated progress bars and Copy Markdown Table button.',
      filesToTouch: [
        'src/SharpExplorer.App/Dialogs/SpeedTestDialog.cs (new)',
        'src/SharpExplorer.App/Dialogs/AppDialogs.cs'
      ],
      guardrails: [
        'Always create fixtures inside a dedicated temp subdirectory and remove them inside finally/cancellation.',
        'Never launch automated benchmarks without explicit user click.'
      ],
      verification: 'Run Speed Test on a local NVMe SSD, confirm working set and allocation numbers match SharpExplorer.Benchmarks, and confirm temp cleanup.'
    },
    visualElements: [
      { pin: 1, name: 'Animated Race Bars', target: 'SpeedTestDialog.cs', spec: 'Compares SharpExplorer vs File Explorer/baseline side-by-side with exact ms & MB metrics.' },
      { pin: 2, name: 'Scenario Selector Pills', target: 'SpeedTestDialog.cs', spec: 'Pick Listing (100k), Small Copy (10k), Recycle (20k), or GC Alloc Audit.' },
      { pin: 3, name: 'Copy Results Button', target: 'SpeedTestDialog.cs', spec: 'Copies a clean Markdown benchmark table + CPU/OS specs to clipboard.' }
    ],
    designQuestion: {
      prompt: 'Do you want an in-app Speed Test UI or is CLI SharpExplorer.Benchmarks enough?',
      recommended: 'CLI BenchmarkDotNet is fine now; add simple in-app Speed Test in Milestone 5 (Recommended)',
      options: [
        'CLI BenchmarkDotNet is fine now; add simple in-app Speed Test in Milestone 5 (Recommended)',
        'Build an in-app Speed Test dialog sooner for demo/QA',
        'Skip in-app UI — keep benchmarks strictly in tests/'
      ]
    }
  },
  {
    id: 'settings-hub-search-merge',
    num: 42,
    category: 'settings-platform',
    title: 'Multi-Category Settings Hub, Search Highlight & 3-Way Merge',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'M',
    summary: 'FIXED all 3 Settings/security bugs: RunInBackground now wires an Avalonia TrayIcon + Closing hide-to-tray, SubmitAddressAsync strictly enforces EXEC_EXTS via TryResolveAllowedCommand and suppresses commands on DiskProbeLimit timeout, and ShowHidden now propagates across all tabs, SecondaryTab, and _treeChildrenCache. 12 AppSettings fields remain unexposed or unused.',
    demoHint: 'Type "verify", "recycle", "hidden", or "tab" in Settings Search to jump straight to the matching page and watch the 3-pulse highlight.',
    rustyfiles: {
      whatItDoes: '12-category Win11 card-grid Settings Hub with instant search jumping directly to target rows (3-pulse accent wash highlight), per-page Reset, portable Export/Import (stripping private histories + security-prompting on changed program paths), and 3-way recursive baseline merge under cross-process lock preserving unknown keys.',
      highlights: [
        'Two open windows editing different settings never overwrite each other.',
        'Corrupt files back up safely to .corrupt-<ms> (already matched in SharpExplorer).'
      ],
      refs: ['crates/rf-app/src/settings_nav.rs', 'crates/rf-app/src/settings_find.rs', 'crates/rf-app/src/settings_merge.rs', 'crates/rf-app/src/settings_transfer.rs', 'crates/rf-app/src/settings_reset.rs']
    },
    sharpExplorer: {
      today: 'SettingsStore loads/saves JSON atomically with .corrupt-<ms> backup and 4-retry lock tolerance. ShowSettingsDialogAsync exposes PlainDrag and TcConfirmOps. FIXED: RunInBackground creates an Avalonia TrayIcon (Open / Exit) and intercepts Window.Closing (allowing OS/Application shutdown); SubmitAddressAsync uses AddressBarEngine.TryResolveAllowedCommand (strict EXEC_EXTS, no +.exe bypass) and suppresses command launch on DiskProbeLimit timeout; and saving ShowHidden/ShowSystemFiles/ShowDotFiles propagates to all open tabs, _secondaryTab, and reloads expanded _treeChildrenCache nodes.',
      missing: [
        'UNWIRED SETTINGS: ShowSystemFiles, ShowDotFiles, ShowExtensions, FastRecycle, FixNameCharacters, WarnExtensionChange, OpenFoldersInNewTab, DetailsRowHeight, Aliases, CopyDiskKinds, FastFileOps lack UI or are ignored.',
        'No Settings Search box or jump-to-row pulse highlight; no 3-way baseline diff merge, cross-process lock, or portable Export/Import.'
      ],
      refs: ['src/SharpExplorer.Core/Settings/AppSettings.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs', 'src/SharpExplorer.Core/Navigation/AddressBarEngine.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Replace the 3-card dialog with a sleek sidebar-navigated SettingsHubWindow (General, Appearance, Tabs, Files & Folders, Operations & Safety, Context Menu, Keyboard, Search, Advanced, About) exposing every AppSettings property and removing [JsonIgnore] on ShowFolderSizeColumns. Add instant search with 3-pulse row highlight, 3-way JsonNode baseline merge in SettingsStore (resolving symlink target before atomic write), Reset Page, and Export/Import.',
      filesToTouch: [
        'src/SharpExplorer.Core/Settings/AppSettings.cs',
        'src/SharpExplorer.App/Dialogs/SettingsHubWindow.cs (new)',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Keep full NativeAOT compliance using System.Text.Json.Nodes + [JsonSerializable] — zero reflection.',
        'Warn before importing any setting containing executable paths (e.g., terminal path, Open Rules, plugins).'
      ],
      verification: 'Unit test 3-way concurrent SettingsStore merge preserving unrelated edits and unknown future keys; verify ShowFolderSizeColumns persists.'
    },
    visualElements: [
      { pin: 1, name: 'Category Sidebar + Search Box', target: 'SettingsHubWindow.cs', spec: 'Left nav rail with instant keyword search across all option titles & descriptions.' },
      { pin: 2, name: '3-Pulse Target Row Highlight', target: 'SettingsHubWindow.cs', spec: 'Auto-scrolls to matched setting and plays a subtle 3-pulse accent wash.' },
      { pin: 3, name: 'Portable Export / Import / Reset', target: 'SettingsHubWindow.cs', spec: 'Per-category Reset button plus portable JSON export stripping histories and tokens.' }
    ],
    designQuestion: {
      prompt: 'Should Settings open as a dedicated modal window or an in-tab page?',
      recommended: 'In-tab Settings page or clean resizable SettingsHubWindow (Recommended)',
      options: [
        'In-tab Settings page or clean resizable SettingsHubWindow (Recommended)',
        'Keep as modal dialog, just expand to categorized sidebar',
        'Open as a separate tab like VS Code / browsers'
      ]
    }
  },
  {
    id: 'keymap-toolbar-quick-commands',
    num: 43,
    category: 'settings-platform',
    title: 'Keymap Editor, Toolbar Customizer & Quick Commands',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'M',
    summary: 'All keyboard shortcuts are hardcoded (and several advertised tooltips are unbound!), toolbar buttons cannot be reordered/hidden, and users cannot pin custom {folder}/{selection} Quick Commands.',
    demoHint: 'Click any action row to record a new shortcut live, toggle/reorder toolbar buttons, or test a custom Quick Command pill.',
    rustyfiles: {
      whatItDoes: 'Live Keymap Editor (15s keystroke capture, Esc cancel, Del unbind, live rebind without restart, auto-adds !Input guard to single-char bindings), Toolbar Layout Customizer (reorder left/right groups, add/remove separators, icon/text style, icon size), and custom Quick Commands ({folder}, {selection}) pinnable to toolbar or context menu.',
      highlights: [
        'Also handles international keyboard layout remapping (e.g., Ctrl+Shift+digit in Cyrillic).'
      ],
      refs: ['crates/rf-app/src/keymap_editor.rs', 'crates/rf-app/src/toolbar_layout.rs', 'crates/rf-app/src/quick_commands.rs', 'crates/rf-app/src/actions.rs']
    },
    sharpExplorer: {
      today: 'Hardcoded switch inside MainWindow.OnWindowKeyDown and fixed toolbar layout in MainWindow.axaml.',
      missing: [
        'No KeymapRegistry or live shortcut recorder UI.',
        'No Toolbar customization (reorder, hide, separators, icon/text mode).',
        'No user-defined Quick Commands with {folder} / {selection} template tokens.'
      ],
      refs: ['src/SharpExplorer.App/Views/MainWindow.axaml', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Introduce KeymapStore in Core mapping ActionId → KeyGesture string (default table fixes Ctrl+T/W/Tab/Shift+T, Alt+Left/Right/Up, Ctrl+Y). Route MainWindow.OnWindowKeyDown strictly through KeymapStore lookup. Add ToolbarLayout list + QuickCommands list to AppSettings, building toolbar buttons dynamically from layout config inside MainWindow.',
      filesToTouch: [
        'src/SharpExplorer.Core/Settings/KeymapStore.cs (new)',
        'src/SharpExplorer.App/Dialogs/SettingsHubWindow.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Always ignore single-character bindings whenever focus is inside a TextBox/InlineEditBox.',
        'Show conflict warning immediately if a user records a shortcut already bound to another action.'
      ],
      verification: 'Unit test KeymapStore serialization, conflict detection, and !Input guard; verify live rebind updates tooltips instantly without restart.'
    },
    visualElements: [
      { pin: 1, name: 'Live Shortcut Recorder Row', target: 'SettingsHubWindow.cs', spec: 'Click binding pill → press key combo → saves & updates menus/tooltips immediately.' },
      { pin: 2, name: 'Toolbar Reorder & Toggle List', target: 'SettingsHubWindow.cs', spec: 'Show/hide, reorder, insert separators, and pick Icon / Label / Icon+Label style.' },
      { pin: 3, name: 'Quick Command Template Chip', target: 'MainWindow.axaml', spec: 'Runs external tools with {folder} & {selection} placeholders (e.g., "code {folder}").' }
    ],
    designQuestion: {
      prompt: 'Which customization should we build first?',
      recommended: 'KeymapStore + live editor first (also fixes broken shortcut tooltips) (Recommended)',
      options: [
        'KeymapStore + live editor first (also fixes broken shortcut tooltips) (Recommended)',
        'Custom Quick Commands ({folder}/{selection}) first',
        'All three together inside Settings Hub'
      ]
    }
  },
  {
    id: 'i18n-rtl-themes-true-mica',
    num: 44,
    category: 'settings-platform',
    title: 'True Mica/Acrylic, Custom Themes, Icon Packs, i18n & RTL Bidi',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'L',
    summary: 'FIXED: App.axaml & MainWindow.axaml now use alpha-tinted SeChrome/SeWindowTint/SeSidebarSurface brushes with opaque SeBg TransparencyBackgroundFallback so Mica/Acrylic shows through — remaining gaps: OLED Black, custom themes/icon packs, RTL Bidi, and i18n.',
    demoHint: 'Switch backdrop over the wallpaper (Current Opaque vs True Mica vs Acrylic vs OLED Black), toggle RTL Bidi filenames, slide UI scale, and swap locale.',
    rustyfiles: {
      whatItDoes: 'True Windows 11 Mica / MicaAlt / Acrylic / OLED Black / File Explorer looks, custom theme.toml & .zip bundles, freedesktop index.theme SVG/PNG icon packs, UI font/scale (87%–125%), 49-language i18n JSON system, and Unicode Bidi isolate wrapping for Arabic/Hebrew/Persian filenames, rename boxes, and previews. Plus GPU↔CPU hybrid renderer auto-switch.',
      highlights: [
        'Automatically switches to CPU software rendering if a game/render saturates the GPU, without flickering.'
      ],
      refs: ['crates/rf-app/src/themes.rs', 'crates/rf-app/src/icon_theme.rs', 'crates/rf-app/src/i18n.rs', 'crates/rf-app/src/rtl.rs', 'crates/rf-app/src/ui_font.rs']
    },
    sharpExplorer: {
      today: 'FluentTheme with clean Dark & Light ThemeDictionaries and custom LucideIcon vector helper. FIXED: App.axaml & MainWindow.axaml now use translucent SeChrome, SeWindowTint, and SeSidebarSurface brushes with opaque SeBg TransparencyBackgroundFallback and TransparencyLevelHint="Mica,AcrylicBlur,None" so Windows 11 Mica/Acrylic shines through cleanly while dialogs remain crisp and opaque.',
      missing: [
        'No OLED Black theme, no user theme.toml / icon pack loader, no UI font/scale picker.',
        'All FormattedText calls hardcode FlowDirection.LeftToRight (no RTL Unicode Bidi handling).',
        'No i18n localization layer (English-only hardcoded strings, aligned with PLAN.md English-first base) and no GPU/CPU fallback option.'
      ],
      refs: ['src/SharpExplorer.App/App.axaml', 'src/SharpExplorer.App/Controls/FileCanvas.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml']
    },
    solution: {
      overview: 'Make SeChrome/SeSurface translucent (e.g., #CC / #B8 alpha) when Mica/Acrylic is active so Windows 11 desktop tint shines through beautifully (keeping solid fallback when disabled or on Linux). Add OLED Black + Accent override + UI Scale (85%–125%) + Font selector. Replace hardcoded LTR in FileCanvas with natural bidi isolate helpers for RTL filenames. Add a lightweight JSON Strings table keyed by English IDs so community translations can layer in cleanly without changing English source.',
      filesToTouch: [
        'src/SharpExplorer.App/App.axaml',
        'src/SharpExplorer.App/App.axaml.cs',
        'src/SharpExplorer.App/Controls/FileCanvas.cs',
        'src/SharpExplorer.Core/Settings/AppSettings.cs'
      ],
      guardrails: [
        'Keep SharpExplorer\'s own clean visual identity (do not clone rustyfiles\' styling).',
        'Source-generate JSON localization loading; keep zero-cost English identity fallback.'
      ],
      verification: 'Verify visible Mica backdrop bleed-through on Windows 11 Dark/Light themes in --demo-capture; test Arabic/Hebrew filename rendering inside FileCanvas.'
    },
    visualElements: [
      { pin: 1, name: 'Translucent Backdrop Surface', target: 'App.axaml', spec: 'Switches SeChrome/SeBg between Solid, True Mica (~80% tint), Acrylic, and OLED Black (#000).' },
      { pin: 2, name: 'RTL Bidi Filename Isolate', target: 'FileCanvas.cs', spec: 'Removes hardcoded LTR so mixed Arabic/English filenames and extensions keep proper reading order.' },
      { pin: 3, name: 'UI Scale & Locale Controls', target: 'AppDialogs.cs', spec: '85%–125% text scaling, custom font family, and English-keyed JSON locale dropdown.' }
    ],
    designQuestion: {
      prompt: 'Should True Mica / Acrylic translucency be ON by default on Windows 11?',
      recommended: 'True Mica ON by default on Win11 (Solid fallback toggle in Settings) (Recommended)',
      options: [
        'True Mica ON by default on Win11 (Solid fallback toggle in Settings) (Recommended)',
        'Keep solid crisp backgrounds by default (Mica opt-in)',
        'Prioritize OLED Black + UI Scale before Mica'
      ]
    }
  },
  {
    id: 'real-incremental-watcher',
    num: 45,
    category: 'settings-platform',
    title: 'True Off-Thread Incremental Watcher & Binary-Search Patching',
    status: 'fixed-recent',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'M',
    summary: 'SHIPPED: IncrementalWatcher long-UNC \\\\?\\UNC\\ path handling, off-thread creation with lock-guarded disposal, FolderCatalog.UpsertEntry / RemoveEntry binary-search patching, and MainWindow incremental watcher wiring are now live — only optional parent-archive watching & self-write suppression remain.',
    demoHint: 'Click "+1 Event" or "+15 Events" to watch single-row binary-search patching keep selection intact, or "+300 Burst" to trigger the MAX_NAMES=256 full-rescan fallback.',
    rustyfiles: {
      whatItDoes: 'Sets up directory watch handles strictly off the UI thread. On file changes (≤256 names), runs stat_entry + binary-search insert/update/remove directly into cached sorted/visible index arrays without re-reading the entire 100k-file folder, preserving scroll position and selection seamlessly.',
      highlights: [
        'Handles burst max_wait = debounce × 5 so nonstop log writes don\'t starve updates forever.',
        'Correctly maps long UNC paths (≥240 chars) to \\\\?\\UNC\\server\\share\\... and suppresses self-writes.'
      ],
      refs: ['crates/rf-win/src/watch.rs', 'crates/rf-app/src/folder_view.rs']
    },
    sharpExplorer: {
      today: 'SHIPPED: IncrementalWatcher wraps managed FileSystemWatcher with debounce + maxWait = debounce * 5, MaxIncrementalNames = 256, \\\\?\\UNC\\ long-UNC handling, and off-thread lock-guarded creation/disposal. FolderCatalog now provides tombstone-safe UpsertEntry (binary-search insert/update) and RemoveEntry, and MainWindow.ApplyIncrementalWatcherChangesAsync stats changed entries off-thread and patches the catalog in-place while preserving selection & scroll offset (compacting cleanly if TombstoneCount > 256).',
      missing: [
        'Secondary pane does not attach its own IncrementalWatcher yet.',
        'No parent-archive watching or self-write suppression (optional future polish).'
      ],
      refs: ['src/SharpExplorer.Platform.Windows/IncrementalWatcher.cs', 'src/SharpExplorer.Core/Listing/FolderCatalog.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Core incremental patching is shipped via FolderCatalog.UpsertEntry / RemoveEntry + MainWindow.ApplyIncrementalWatcherChangesAsync. Optional follow-ups: add parent-archive watching and suppress self-initiated file writes from triggering redundant stats.',
      filesToTouch: [
        'src/SharpExplorer.Platform.Windows/IncrementalWatcher.cs',
        'src/SharpExplorer.Core/Listing/FolderCatalog.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Keep patch operations deterministic and assert near-zero GC allocations in single-file upsert unit tests.',
        'Fall back cleanly to full async reload if >256 names arrive in a burst or buffer overflows.'
      ],
      verification: 'Unit test FolderCatalog.PatchEntries preserving sort order, filter visibility, and selection on 50k items; test long-UNC helper string output.'
    },
    visualElements: [
      { pin: 1, name: 'Event Coalesce Meter', target: 'IncrementalWatcher.cs', spec: 'Counts queued paths against MAX_NAMES = 256 with burst max_wait cap indicator.' },
      { pin: 2, name: 'Patched Row Flash Highlight', target: 'FolderCatalog.cs', spec: 'Updates single row in-place via binary search without resetting scroll or selection.' },
      { pin: 3, name: 'Rescan Fallback Guard', target: 'IncrementalWatcher.cs', spec: 'Automatically switches to async full reload on overflow (>256) or watcher Error event.' }
    ],
    designQuestion: {
      prompt: 'Should newly patched files flash subtly or update silently?',
      recommended: 'Silent in-place update preserving selection & scroll (Recommended)',
      options: [
        'Silent in-place update preserving selection & scroll (Recommended)',
        'Brief subtle fade-in highlight for newly arrived files',
        'Also add opt-in live update throttling during heavy builds'
      ]
    }
  },
  {
    id: 'posix-parity-uia-state-api',
    num: 46,
    category: 'settings-platform',
    title: 'macOS / Linux Native Parity, UI Automation (UIA) & State IPC API',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P2',
    effort: 'L',
    summary: 'PosixPlatformServices is managed-only (hardcodes Letter="/" and Fixed drive kind, stubs network/properties, leaves PosixTrashService unwired). FileCanvas has no UIA AutomationPeer for screen readers, and there is no --state JSON IPC API.',
    demoHint: 'Switch Windows / macOS / Linux tabs to compare native API parity, or click "Query --state" to inspect a live JSON IPC snapshot.',
    rustyfiles: {
      whatItDoes: 'Native macOS AppKit + Liquid Glass app (via UniFFI) and experimental Linux layer (inotify, GVFS, openwith, lockers, SFTP, KDE/GNOME accent, Wayland→Xwayland fallback). Exposes UI Automation (screen readers) for file list/tabs/sidebar/picker, plus opt-in rustyfiles --state read-only JSON v1 pipe API.',
      highlights: [
        'State API returns active window/tab paths, dual-pane state, selection (cap 10k), and cursor path.'
      ],
      refs: ['crates/rf-linux/src/lib.rs', 'crates/rf-mac/src/lib.rs', 'crates/rf-win/src/picker_uia.rs', 'crates/rf-app/src/state_api.rs']
    },
    sharpExplorer: {
      today: 'PosixPlatformServices provides basic DirectoryInfo listing, DriveInfo (hardcoded "/" + Fixed), open/xdg-open launcher, and an unwired static PosixTrashService.',
      missing: [
        'No native POSIX opendir/readdir/lstat/statvfs or macOS NSFileManager.trashItemAtURL.',
        'PosixTrashService (XDG .trashinfo) is unwired; PosixNetworkShareEnumerator and ShowProperties are stubs.',
        'No POSIX watcher, fast copy/delete, lock inspector, or mount-kind detection.',
        'No Avalonia AutomationPeer on FileCanvas (screen readers cannot read rows!).',
        'No opt-in --state JSON IPC pipe for scripts/automation.'
      ],
      refs: ['src/SharpExplorer.Platform.Posix/PosixPlatformServices.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs']
    },
    solution: {
      overview: 'Wire PosixTrashService (adding cross-device copy+delete fallback & per-mount .Trash-$UID) and real mount types on macOS/Linux. Add a lightweight FileCanvasAutomationPeer exposing List/ListItem children lazily for visible items (NVDA/Narrator compatible). Add an opt-in --state named-pipe endpoint returning source-generated JSON v1 state snapshots.',
      filesToTouch: [
        'src/SharpExplorer.Platform.Posix/PosixPlatformServices.cs',
        'src/SharpExplorer.App/Controls/FileCanvasAutomationPeer.cs (new)',
        'src/SharpExplorer.App/Services/StateApiService.cs (new)'
      ],
      guardrails: [
        'Create AutomationPeer child proxies only when an assistive tech client queries GetChildrenCore() (zero overhead otherwise).',
        'Keep --state API strictly read-only and off by default unless enabled in Settings.'
      ],
      verification: 'Verify JSON schema of StateApiService with source-gen serializer; inspect FileCanvas with Windows Accessibility Insights / Narrator.'
    },
    visualElements: [
      { pin: 1, name: 'Cross-Platform Parity Matrix', target: 'PosixPlatformServices.cs', spec: 'Compares Enumeration, Trash, Watcher, Properties, and Accent detection across Win/macOS/Linux.' },
      { pin: 2, name: 'Virtual UIA Peer Tree', target: 'FileCanvasAutomationPeer.cs', spec: 'Lazily exposes visible rows/names/selection states to Narrator & NVDA.' },
      { pin: 3, name: 'Read-Only --state JSON Output', target: 'StateApiService.cs', spec: 'Outputs active tab, dual-pane paths, selection array, and sort mode over user-SID pipe.' }
    ],
    designQuestion: {
      prompt: 'What is your priority for macOS/Linux Posix parity vs accessibility & automation?',
      recommended: 'UIA AutomationPeer first; Posix parity in Milestone 5 (Recommended)',
      options: [
        'UIA AutomationPeer first; Posix parity in Milestone 5 (Recommended)',
        'Focus on Linux/macOS native parity earlier',
        'Windows 11 only for now (skip Posix work)'
      ]
    }
  },
  {
    id: 'flaticon-uicons-icon-pack',
    num: 47,
    category: 'settings-platform',
    title: 'Flaticon UIcons Interface Icon System (Rounded / Bold / Solid)',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P2',
    effort: 'M',
    summary: 'Proposal to replace SharpExplorer\'s 42 hand-coded LucideIcon.cs stroke paths and ~25 scattered inline Material Geometry.Parse paths with Flaticon UIcons (https://www.flaticon.com/uicons/interface-icons), bringing unified Regular/Bold/Solid × Rounded/Straight aesthetics across Drives & Network, Sidebar & Places, Toolbar & Views, and Context Menus.',
    demoHint: 'Switch between Current Lucide, UIcons Regular Rounded, Bold Rounded, Solid Rounded, and Straight styles, then filter by Drives & Network, Sidebar & Places, Toolbar & Views, or Context Menus & Files.',
    rustyfiles: {
      whatItDoes: 'Uses a single unified vector/glyph icon token table with consistent stroke weight, corner radius, and active-state filled variants across toolbar buttons, sidebar drives/folders, context menus, and file rows — avoiding mixed icon families.',
      highlights: [
        'One cohesive icon design language across the entire shell.',
        'Crisp filled/solid active states for toggled panes, pins, and selected view modes.',
        'Zero runtime SVG parsing overhead when compiled as static glyphs or subsetted icon font.'
      ],
      refs: ['https://www.flaticon.com/uicons/interface-icons']
    },
    sharpExplorer: {
      today: 'Toolbar, drives, sidebar places, and views use 42 hand-coded 24×24 stroke paths in LucideIcon.cs (1.6px default stroke), while context menus in MainWindow.axaml.cs and the Settings header in AppDialogs.cs mix in ~25 inline Material Geometry.Parse strings (~67 total usages).',
      missing: [
        'No unified icon catalog — mixes Lucide outline icons (Drives, Sidebar, Toolbar) with filled Material Design menu icons.',
        'No Solid/Filled active-state variants for toggled toolbar buttons (Dual Pane, Preview, Folder Size) or selected drives.',
        'No Flaticon UIcons asset pack, subsetted font/path generator, or attribution entry in About/Settings (required on Flaticon Free tier).'
      ],
      refs: ['src/SharpExplorer.App/Controls/LucideIcon.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs']
    },
    solution: {
      overview: 'Adopt Flaticon UIcons (https://www.flaticon.com/uicons/interface-icons) behind a single UiIcon factory replacing all 42 LucideIcon.cs paths and ~25 inline Geometry.Parse calls across Drives (SSD/HDD/USB/Network Online/Offline/Optical/Eject), Sidebar Places (Cloud/WSL/Libraries/MTP/Recycle Bin/Rail), Toolbar & Views, and Context Menus. Bundle a subsetted TTF font pair (uicons-regular-rounded.ttf + uicons-solid-rounded.ttf, ~90–150 KB total for ~58 distinct glyphs) — OR extract a compile-time C# SVG path table — staying 100% NativeAOT-safe with zero runtime CDN calls.',
      filesToTouch: [
        'src/SharpExplorer.App/Assets/Fonts/ (subsetted UIcons TTF, if font option chosen)',
        'src/SharpExplorer.App/Controls/UiIcon.cs (replaces/wraps LucideIcon.cs)',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs',
        'src/SharpExplorer.App/Dialogs/AppDialogs.cs',
        'src/SharpExplorer.App/SharpExplorer.App.csproj'
      ],
      guardrails: [
        'Subset the UIcons font to only used glyphs (~58–80 icons) so app size grows <150 KB instead of shipping full ~3 MB webfont.',
        'Verify Flaticon license terms before shipping: Free requires "UIcons by Flaticon" attribution; Premium removes attribution requirement.',
        'Keep 100% offline/local assets — zero runtime HTTP requests and zero reflection for NativeAOT.'
      ],
      verification: 'Verify all 58 distinct Drive, Network, Sidebar, Toolbar, View, File, and Context Menu icons render crisply at 100%/125%/150%/200% DPI in both Dark and Light themes.'
    },
    visualElements: [
      { pin: 1, name: 'UIcons Style & Weight Switcher', target: 'UiIcon.cs', spec: 'Compares Current Lucide vs UIcons Regular Rounded (fi-rr), Bold Rounded (fi-br), Solid Rounded (fi-sr), and Straight (fi-rs) live across every icon.' },
      { pin: 2, name: 'Complete Icon Catalog & Category Tabs', target: 'LucideIcon.cs / MainWindow.axaml.cs', spec: 'Inspect all 58 mapped icons grouped by Drives & Network (7), Sidebar & Places (12), Toolbar & Views (21), and Context Menus & Files (18) with exact fi-*-* token names.' },
      { pin: 3, name: 'Footprint & Flaticon License Notice', target: 'AppDialogs.cs', spec: 'Summarizes total mapped icons (42 Lucide + ~25 inline Material paths), subset TTF footprint, and Free attribution vs Premium license.' }
    ],
    designQuestion: {
      prompt: 'How should Flaticon UIcons be bundled and exposed in SharpExplorer?',
      recommended: 'Bundled Subsetted UIcons TTF Font (Regular + Solid Rounded) (Recommended)',
      options: [
        'Bundled Subsetted UIcons TTF Font (Regular + Solid Rounded) (Recommended)',
        'Compile-time C# SVG Path Table (zero font asset, ~15 KB)',
        'Settings IconPack Switcher (keep Lucide + add UIcons Rounded/Solid/Straight)'
      ]
    }
  }
);
