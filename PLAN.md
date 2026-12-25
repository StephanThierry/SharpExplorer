# SharpExplorer — Project Plan

> **Environment verified:** `.NET 10.0.100` SDK installed on this machine.
> **Audited against:** `D:\dev\github.com\rustyfiles` (2 rounds, 7 parallel source-code audits covering listing/core, file ops/queue, navigation/tools, platform/scope, DnD/clipboard/overlays, shell/platform helpers, and search/UX/persistence).

---

## 1. Objective

Build **SharpExplorer**, a lightweight, cross-platform desktop file explorer in **.NET 10** (Windows 11 primary, macOS and Linux ready) that delivers **Rust-class speed, responsiveness, and low memory overhead** while fixing the daily usability frustrations of the standard Windows 11 File Explorer.

The core thesis is that ~80–90% of speed over Windows File Explorer comes from **architecture and direct OS APIs**, and the remaining runtime gap (GC pauses, LOH bloat, cold startup) is eliminated in .NET 10 by combining:
- **Direct OS file/enumeration APIs** (`[LibraryImport]` Win32 on Windows, native POSIX APIs on macOS/Linux) instead of Shell/COM wrappers.
- **Game-engine memory discipline** (flat `struct` arrays, contiguous name arena, `ArrayPool<byte>`, native/GPU thumbnail memory + persistent disk cache, zero-allocation render & sort paths).
- **Lightweight GPU-accelerated UI** (Avalonia 11 Skia backend + custom GPU-drawn virtualized `FileCanvas`).
- **Original Look & Feel:** SharpExplorer designs its **own** clean, modern, lightweight cross-platform visual identity (does **not** mimic `rustyfiles`' styling), respecting OS Dark/Light themes and crisp, uncluttered typography.
- **English-Only Codebase:** All code, identifiers, comments, logs, tests, backup suffixes (e.g., `.corrupt-<ms>` instead of `rustyfiles`' `.bozuk-<ms>`), and default UI strings are written strictly in **English**. Localization files can be layered on later using standard `.NET` resources/JSON keyed by English IDs.
- **NativeAOT** (`<PublishAot>true</PublishAot>`) and source generation from day one.

---

## 2. Improvements Over Standard Windows 11 File Explorer

### A. Speed & Responsiveness
| Area | Windows 11 File Explorer | SharpExplorer (.NET 10) |
|---|---|---|
| **Folder listing** | Goes through `IShellFolder` / COM property handlers; sluggish on 10k–100k files or network shares. | Direct `FindFirstFileExW` (`FindExInfoBasic` + `FIND_FIRST_EX_LARGE_FETCH`) / POSIX `readdir` on a background thread; streams batches into a flat struct buffer and cancels instantly on navigate. Includes `FindExInfoStandard` fallback on quirky volumes, legacy junction `AccessDenied` target resolution, blank-disc/`NoMedia` classification, ~2 s SMB `netprobe` timeout (avoiding 21 s hangs), Cloud Files reparse tag detection, localized `desktop.ini` labels (local only), and `has_subfolder` directory probing. |
| **UI responsiveness** | UI thread stalls on slow network drives, shell extensions, or thumbnail extraction. | Strict non-blocking rule: **zero** disk, shell, watch-handle, or network calls on the UI thread. **5 isolated OLE STA threads** (`shell`, `drag`, `preview`, `clipboard`, and replaceable `menu` threads that leak-and-replace hung handlers after ~3 s, plus an urgent `call_first` lane so clicks aren't starved by icon extraction, and `call_from_start` timeouts). Progress updates throttled to ~20 Hz (50 ms) via bounded `Channel<T>` (item names always pass through). |
| **Copy / Move engine** | `IFileOperation` is single-pipeline, slow on many small files, and halts mid-copy on every conflict. | Custom adaptive engine: **1 thread** for same-volume NTFS renames (avoids NTFS lock contention) and **`Hdd`/`UsbStick` targets**; `2` for network/unknown; `4..=8` for SATA SSD; `4..=16` for NVMe/DRAMless SSD (plus manual per-drive overrides). Big files (`>= 8 MiB`) start first; small files round-robin across destination folders. Includes single-listing merge planning, atomic `.rfpart` temp replace, `>= 1 MiB` source locking, optional quick/full copy verification (**moves always enforce at least `Quick`**), crash-safe journaling/resume, and speed limiting. |
| **Recycle Bin & Delete** | Slow COM/shell deletion (~45s+ for 20k files). | Direct NTFS `$R`/`$I` v2 rename-based Recycle Bin + parallel permanent delete (link-safe, read-only attribute clearing, `\\?\` prefix for Windows device-named files like `nul`/`con`/`aux`). Falls back to `IFileOperation` when needed (non-NTFS/removable/network drives, cloud-only placeholders, missing/untrusted bin, bin overflow, locked files, reparse trees, elevation, or MTP/virtual namespaces). |
| **Live file watching** | Frequent full-list reloads or missed updates on large folders. | `ReadDirectoryChangesW` / `FileSystemWatcher` off-thread handle setup with **incremental patching** (`stat_entry` + binary-search insert into cached sorted index array), `MAX_NAMES = 256` rescan fallback, burst `max_wait = debounce * 5` cap, `\\?\` long-path workaround (`>= 240` chars), and parent-archive watching (suppressing self-writes). |
| **Rendering 50k+ rows** | WinUI/XAML visual tree overhead + layout churn. | Custom Skia-drawn virtualized `FileCanvas` control: paints only visible rows/tiles with **zero per-frame heap allocations**, instant glyph fallbacks, and a **two-tier thumbnail cache** (in-memory/GPU LRU with DPI scaling + persistent on-disk cache using JPEG q85 / QOI alpha, FNV-1a key verification, atomic writes). |

### B. File Operations & Safety
1. **Serial Operation Queue (on by default, configurable):**
   - Copies, moves, FTP/SFTP uploads, Undo/Redo moves, deletes, and archive extractions share a FIFO queue so slow disks, USB drives, and NAS shares don't thrash bandwidth or scramble order.
   - Every queued entry has a **Run now** icon button to start it immediately in parallel without disturbing the active job, plus **Cancel** (cancelling a queued item never spawns its worker or triggers `on_done`).
   - Non-file-I/O background tasks stay outside the queue so they never block local file work. Queued ops do not fire completion sounds/toasts, do not keep the UI tick loop or wake lock active on their own, and are preserved by "Clear finished" and bounded history pruning (`HISTORY = 30`, never evicting `Running` or `Queued` operations), while speed/ETA clocks adjust across Pause/Resume.
   - Tracks in-flight **arriving** items in destination folders so the UI can mark files still being written (1 s timestamp slack for coarse filesystems, blocking rename until done).
   - **Pending queue overlays in the file list *(SharpExplorer addition — beyond `rustyfiles`' running-only `Arriving` arrow)*:**
     - **Queued copy / move (destination):** Items waiting in the queue appear as ghost/placeholder rows in the destination folder — **greyed out** with a **clock (time) icon** indicating a pending arrival.
     - **Queued delete:** Items waiting in the queue for deletion stay visible in place with a **subtle red background tint** and a **clock (time) icon** indicating a pending delete.
     - Both markers clear automatically if the queued operation is cancelled or completes (and transition to the normal active/arriving state when the job starts).
2. **Crash-Safe Copy Journaling & Resume:**
   - Writes the transfer plan to a synced `.jrn` journal file before starting (batching finished entries every ~250 ms).
   - On startup, detects interrupted journals (ignoring ones locked by other running windows) and offers **Resume / Discard / Later**.
   - Local files `>= 2 GiB` use restartable copy flags (disabled on SMB/network paths where chunking is slower).
3. **Upfront Preflight & Safety Guards:**
   - **No-room prompt:** Checks free space minus replaced bytes (skipping NTFS-compressed folders and same-volume ReFS block-cloning copies) and offers **Retry / Anyway / Cancel**.
   - **Self-into-self loop guard:** Rejects copying/moving a folder into itself or a subfolder using both lexical and canonical path checks (catching junctions, symlinks, `subst`, mapped drives, 8.3 names).
   - **Blocked-`mkdir` whole-folder shell fallback:** If creating a destination directory fails during fast copy (e.g., `AccessDenied` copying into `C:\Program Files`), skip nested directory creations and individual file jobs under that blocked root and hand the top-level source folder(s) whole to `IFileOperation` (triggering UAC elevation instead of failing per-file with `0x80070002` path-not-found; returns early if all planned jobs fall under blocked roots).
   - **No-shell / stalled-engine guard:** When Explorer isn't running, runs safe operations directly, refuses shell-only verbs cleanly, reports partial completion (`PartlyDone`) for leftovers, sets `DIALOG_OWNER` HWND so UAC prompts never open behind the app, and supervises `IFileOperation` start with a timeout.
   - **Cloud placeholder safety:** Detects `OFFLINE` / `RECALL_ON_OPEN` / `RECALL_ON_DATA_ACCESS` files so recycling or listing never triggers unintended full downloads.
   - **Optional WSL `Zone.Identifier` cleanup:** Removes `:Zone.Identifier` sidecars when copying into `\\wsl$\` / `\\wsl.localhost\`.
   - **Shell recycle safety:** Never silently permanently deletes items the bin refuses — pre-filters `too_large_for_bin`, re-runs refused items with Explorer's permanent-delete prompt, and updates the Status Center card title.
4. **Single-List Conflict Resolution:**
   - Plans all filename conflicts up front and presents **one unified list** (`Replace`, `Skip`, `KeepBoth`, and inline `Rename` / `Copy as…`).
   - Cancelling a running operation while a conflict dialog is open cleanly unblocks the worker thread.
5. **Smart Folder Rename Merge:**
   - Renaming a local folder onto an existing local folder (ignoring case-only renames; excluding files, remote paths, symlinks/junctions) suggests **Merge** instead of rejecting.
   - Releases internal open path handles first; if the source folder is empty, removes it directly and refreshes; otherwise reuses the full queued move/conflict/undo pipeline, removes the source folder only once emptied (so skipped/failed/cancelled items stay safe), and updates pinned paths to follow the target folder.
6. **Actionable "File In Use" Dialog:**
   - Uses Windows Restart Manager (`RmGetList`) **plus** folder-walking / process working-directory inspection (since `RmGetList` only handles files).
   - Wraps queries in a timeout (never hangs the dialog), falls back to one-by-one queries when a protected system process fails the batch query, groups multi-process apps into one row, and offers **Retry / Close programs / Force close (escalates) / Skip (delete/move) or Cancel (rename)**.
7. **Reliable Undo / Redo:**
   - In-memory stack (`MAX = 50`) covering `Renamed`, `Transferred` (Copy/Move), `Recycled` (cancellable direct restore with shell fallback when original paths are taken), `Created` / `CreatedAll` (non-redoable), and `Flattened`.
   - Undoing a folder-merge move automatically recreates the emptied source folder inside the transfer engine (`create_dir_all`).
   - Card **Undo** button only activates when that operation's record is still on top of the stack.
8. **Drag-and-Drop & Right-Drag Menu:**
   - **Left-drag default:** Same-volume drop defaults to **Move**; cross-volume drop defaults to **Copy** (plus optional `PlainDrag` override: OS default / always Move / always Copy). Modifiers override (`Ctrl` = Copy, `Shift` = Move, `Alt` / `Ctrl+Shift` = Create shortcut), **bounded by the source's `allowed` mask (`MOVE`/`LINK`), `COPY_ONLY` tracking, and `!is_remote(&dest) && dest.is_dir()`**.
   - **Right-drag drop menu:** Dropping with the right mouse button opens a context menu offering **Copy here**, **Move here** (if `MOVE` allowed), **Create shortcut(s) here** (if `LINK` allowed and non-remote), and **Cancel** — with the default action bolded *(SharpExplorer refinement: `rustyfiles` does not bold the default)*. Waits for drag-end + 1 frame before opening so `AttachThreadInput` detachment doesn't immediately dismiss the menu.
   - **Drag safety & performance:** Same-folder relative PIDL binding (avoids ~1.5 ms/item `SHParseDisplayName`), deferred archive drag-out (`IDataObject` answers without blocking on extraction), `%TEMP%` drop hard-link staging (`keep_dropped`, capped at 20k entries), Recycle Bin `IDataObject` handling, `AttachThreadInput` key-state/swapped-button restoration, drop-back-into-own-archive dedup, and orphaned `SysDragImage` cleanup.
9. **Clipboard & Virtual Files:**
   - Retry open on locked clipboard (`10 × 15 ms`), `set_files` writes `CF_HDROP` + `Preferred DropEffect` + `FileNameW` + `Shell IDList Array` (enables Explorer "Paste shortcut").
   - Text-before-image priority (Office copies a screenshot alongside cells); 32-bit DIB all-zero-alpha → opaque fix; configurable paste-image format (`PNG`/`JPEG` white-flattened/`WebP`).
   - Virtual files (`FileGroupDescriptorW` + `FileContents` when `CF_HDROP` absent): `Seek(0)` before reading `IStream`, zip-slip & device-name sanitization, clash prompt, `.rfpart` atomic replace, and `TYMED_ISTORAGE` safe refusal.
   - Same-SFTP-server cut/paste moves directly on server; non-absolute `CF_HDROP` (e.g. VMware) and Recycle Bin cut/paste delegate to shell `paste`.

### C. Navigation, Views & Power-User Productivity
1. **Smart Address Bar (with strict security boundary):**
   - Place-first resolution (local, UNC, `@alias`, `%VAR%`, `~`), with lexical normalization (`e:/a//b` → `E:\a\b`, `//nas/s` → `\\nas\s`, `\Users\x` → `C:\Users\x`, preserving verbatim `\\?\` paths).
   - **Visited-path & UNC-share type-ahead:** Accepts leading `\` / `/`, drive roots (`C:`), and absolute/UNC prefixes. Immediately displays prefix matches from already-loaded in-memory folder history (zero disk I/O on the UI thread), offering both the next path segment (e.g., `\` or `\\nas` → `\\nas.protek.dk`; `\\nas.protek.dk\` → `\\nas.protek.dk\software`) and full visited paths—ranked next-segment first, then recency and visit count, deduplicated case-insensitively with trailing separators normalized (capped at 8). Off the UI thread, merges full on-disk history with live filesystem and UNC share listings (`\\server\` / `\\server\prefix` enumerates disk shares only, excluding printers, via `NetShareEnum` **without** `connect_ipc` so typing never opens a Windows sign-in dialog).
   - Pasting or typing **any** file path — local (`C:\dir\file.txt`), UNC below the share root (`\\server\share\dir\file.txt`, > 2 components), or resolved `@alias\file.txt` (without trailing `\`/`/` and not chosen from autocomplete or in picker mode) — navigates to the **parent folder**, selects the file, and launches it in its default app (executable archives like `.jar`/`.vsix` run as programs rather than browsing; UNC server/share roots and trailing-separator paths always navigate as folders).
   - Falls back to commands (`cmd`, `pwsh`, `wt`, etc.) in the open folder's working directory with a **fixed `EXEC_EXTS` (`com`, `exe`, `bat`, `cmd`)** so typos never launch `.vbs`/`.js`. Handles unquoted paths with spaces; a full path to an existing program with no args opens the file, with args runs as a command.
   - **Security & timeout rules:** *Only* the address bar's Enter handler may launch programs (never picked completions, picker dialogs, or `parse_location`). Disk probes are bounded to **1500 ms**; on timeout, treat as a place/folder and never guess a command.
2. **Tabs, Sidebar, Dual-Pane Split View & View Modes:**
   - Multi-tab browsing, side-by-side dual pane (F5/F6 copy/move between panes).
   - **Sidebar folder tree drive space:** Drive root rows (`Fixed`, `Removable`, `External`, `Network`, `Optical`) show optional formatted drive space (supporting both used/total and free-of-total modes), skipping zero-capacity drives (e.g., empty optical drives) and Google Drive mounts, and redrawing when free space updates even if drive roots and labels are unchanged.
   - View modes: **Details**, **Columns**, and **Grid** with 4 sub-styles (**Tiles**, **Cards**, **List**, and **Photos** justified month-grouped rows), plus separate per-layout size stops and forward-compatible per-folder layout persistence.
3. **High-Speed Sorting, Grouping & Type-to-Filter:**
   - **8 sort keys** (`Name`, `Modified`, `Created`, `Size`, `Type`, `Tag`, `Path`, `Sync`) with `dirs_first`/`files_first`/mixed options and **up to 3 secondary tie-breaker columns** (`Shift+click`).
   - Precomputed flat **`NameKeys` weight arena** for fast natural sorting (100k items), locale-safe CJK/Turkish collation, and Unicode-safe `stem_len` + interned extensions.
   - Separate **`sorted`** and **`visible`** index arrays so typing in the filter box never re-sorts.
   - **12 `GroupBy` modes** (`None`, `Name`, `Type`, `Modified`, `Size`, `Created`, `Year`, `Month`, `Day`, `Tag`, `Folder`, `Property`) with collapsible groups.
   - Rich filter syntax: `re:` regexes, `*`/`?` globs, `ext:`/`-ext:` (with `,`/`;` lists like `ext:jpg,png;gif`, `ext:=pdf`, dotfiles kept as extensionless, bare `ext:` treated as literal text, ASCII zero-alloc fast path), hidden/dot/system rules, NFD→NFC + Turkish folding.
   - Optional **Everything 1.4 integration** via `WM_COPYDATA` (`QUERY2W`, message-only window, 1500 ms `SendMessageTimeoutW`, `64 MiB` cap, batched `parent:` folder-size cache cleared on F5, multi-word `path:` scoping). *(Note: uses Everything 1.4 IPC, not the SDK DLL or 1.5 named pipe; does not drive live folder listing.)*
4. **First-Class Archive Browsing & Extraction:**
   - Browse `.zip`, `.7z`, `.tar`, `.tar.gz`/`.tgz`, `.tar.xz`/`.txz`, `.tar.zst`/`.tzst`, `.tar.bz2`/`.tbz2`, `.rar` (1.5–5), `.iso`/`.udf`, `.jar`/`.apk`/`.nupkg`/`.vsix`, and split `.001` sets as folders.
   - Create/add/delete (where format allows), password handling (session memory cache + opt-in remember), zip-slip & Windows filename sanitization, nested-archive extraction/refusal, drag-out/drop-back dedup guard, and bounded temp cleanup (`2 GiB` / 2-day age eviction).
5. **Built-In Power Tools:**
   - **Bulk Rename & Inline Multi-Rename:** Dialog supports find/replace (plain & regex with `$1`), pattern tokens (`{name}`, `{ext}`, `{date}`, `{created}`, `{today}`, `{n}`, `{n:03}`), case change, prefix/suffix, `include_ext` toggle, Windows reserved-name validation, live conflict preview, and **two-phase temp-name swap with rollback** (`rename_no_replace`). Requires ≥2 items sharing a plain local parent. Optional **inline multi-rename** (`F2` on multiple items) mirrors edits live across selected rows with auto-numbering.
   - **Inline Rename Guards:** RTL bidi isolate wrapping, multi-line Grid textarea (strips pasted newlines), hidden-extension preservation (incl. `.lnk`), Blur vs. context-menu guard, `still_arriving` refusal, in-app extension-change warning, optional `fix_name_characters` tidying, optimistic UI update, and archive-root vs. inner-entry split check.
   - **Spacebar Quick Preview & Preview Pane:** Background decoding with 300 ms hold (no flicker), stepped picture sizes (`384..2048 px`), `AUTO_COPY_MAX` limit for archive members (zip-bomb guard), optional two-file diff, and occlusion hiding for hosted Windows preview handlers/media players.
   - **Tags, Pins & Aliases:** Tags follow files across renames/moves, prune on delete & startup (skipping offline/network drives), and support boolean `tag:` queries (`AND`/`OR`/`NOT`). Pins disambiguate duplicate names with `(Parent)`. `@alias` validation rejects invalid chars and duplicates.
   - **Clean Process Lifecycle:** **Deliberate difference from `rustyfiles`** (which defaults `run_in_background: true`): SharpExplorer **exits on window close by default**, with opt-in background tray residency (`run_in_background = false`, explicit Quit action, single tray icon dedup, and side-process safety).

---

## 3. Scope Boundaries

### Core Essentials — Planned (Phases 1–5)
- Direct listing, sorting/grouping/filtering, Details/Columns/Grid (`Tiles`, `Cards`, `List`, `Photos`), incremental watcher, two-tier thumbnail cache.
- Adaptive copy/move engine, journaling/resume, verification, default-on serial queue with **Run now**, blocked-`mkdir` whole-folder shell elevation fallback, fast NTFS recycle + parallel delete, shell fallback with `engine_guard`, Restart Manager **In Use** inspector, conflict dialog, Undo/Redo, rename-merge.
- Dedicated STA threads (5 isolated lanes + urgent `call_first` + `ON_SHELL_THREAD` re-entrancy guard) for:
  - Native context menus (`DEFCONTEXTMENU` for multi-folder, `BackgroundSite` for background cascading menus, `CMF_ASYNCVERBSTATE` on Win11 only, `extpin` DLL pinning, single-folder `working_dir`, stuck-thread leak-and-replace after ~3 s).
  - Drag-and-drop (right-drag drop menu, deferred archive extraction, `keep_dropped` staging, `SysDragImage` cleanup), OLE clipboard + virtual files (`vfiles`), property sheets (`IPropertyStoreCapabilities`), direct `SHAssocEnumHandlers` Open With (unplated packaged-app logos), `.lnk` (`IShellLinkW`) and `.url` (INI/shell) shortcuts.
- Direct Windows platform correctness:
  - **Recycle Bin listing & restore:** Parse `$I` v1/v2 + `$R` directly (avoids 30-min shell `EnumObjects` stalls on huge bins); direct `$R` rename restore with shell `undelete` fallback.
  - **Drive & Cloud Sync-Root discovery:** Parallel drive probing with `400 ms` `NETWORK_WAIT` timeout for mapped drives (distinct from ~2 s SMB listing probe), `NoDrives` policy, NVMe DRAMless detection; Cloud sync roots from both `SyncRootManager` and `Desktop\NameSpace` pinned folders (deduped).
  - **Network, Device Eject, Long Paths & Collation:** `NetShareEnum` + `IPC$` fallback, `WNetRestoreSingleConnectionW`, `CM_Request_Device_EjectW` (with sanitized `PNP_VETO_TYPE` messages), `\\?\UNC\` mapping & `ftp://` `/` preservation, and **single-source-of-order collation** (never mix `LCMapStringEx` with custom ASCII weights on the same pair).
- Smart address bar (with visited-path & non-prompting UNC share autocomplete, UNC/`@alias` file open, commands, `@alias`), sidebar folder tree with optional live drive-space display, tabs, dual pane (plus optional **Total Commander mode**: `tc_keys` / `tc_confirm_ops`), archives, bulk/multi-rename, quick preview, tags/pins, search + Everything 1.4 IPC, **safe config persistence** (3-way baseline merge, cross-process lock, symlink following, transient-lock retry, `.corrupt-<ms>` corrupt backup, separate `folder-columns.json`), English-first localization/i18n + RTL support, and single-instance.

### Later / Optional Core Utilities (Milestone 5+)
- Remote file systems: **FTP / SFTP** (unified remote browsing, queued upload/download with conflict planning).
- **Disk usage treemap**, **duplicate finder**, **file/folder compare**, **checksum hashing**, **shelf/drop-stack**, **Windows ACL/security editor**, **Git status badges**.
- Shell replacement / system integration: Open/Save dialog DLL (`rf-dialog`-style), UAC elevation helper, Explorer replacement guard (`rf-shellguard`-style).

### Explicitly Out of Scope (Not ported from `rustyfiles`)
- Desktop replacement, custom **Dock**, taskbar/tray host, window switcher, power menu.
- Media/document **converter**, **clipboard history**, **snipping tool**, **auto-organizer** rules engine.
- **Ferry/Nearby** LAN transfer, **HyperDownload**/torrent client, **OCR**, **calculator**, **weather**, **themes marketplace**, **add-ons**, standalone `directlook.exe` launcher, and the system-wide **Alt+Space Quick Search launcher**.

---

## 4. UI Technology Choice

**Avalonia UI 11.x (Skia GPU backend)** + a **custom GPU-drawn `FileCanvas` control** for the file list/grid/columns.

- **True cross-platform:** Single UI codebase for Windows 11 (Direct3D/ANGLE + Mica/Acrylic), macOS (Metal), and Linux (Vulkan/OpenGL).
- **NativeAOT compatible:** Works with `<PublishAot>true</PublishAot>` using compiled bindings (`x:CompileBindings="True"`) and zero reflection.
- **No retained-tree bloat on large folders:** Avalonia handles chrome (tabs, toolbar, address bar, sidebar, Status Center, dialogs, Settings) with mature DPI, clipboard, IME, and accessibility support, while the hot file list/grid paints directly onto the GPU `SKCanvas` with zero per-frame heap allocations.

---

## 5. Solution Architecture (`D:\dev\github.com\SharpExplorer`)

```text
D:\dev\github.com\SharpExplorer\
├── SharpExplorer.slnx                       # Modern .NET 10 solution
├── Directory.Build.props                    # net10.0, Nullable, AOT analyzers, TreatWarningsAsErrors
├── Directory.Packages.props                 # Central package management
├── src/
│   ├── SharpExplorer.Core/                  # Zero-UI, zero-OS pure domain & algorithms
│   │   ├── Model/                           # Entry (readonly struct), NameArena, Location, GroupTable
│   │   ├── Listing/                         # NameKeys arena, SortSpec/SortThen, Query/Filter, GroupBy
│   │   ├── Navigation/                      # Address parser, security rules, UNC/alias/file classifier,
│   │   │                                    #   visited-folder prefix suggester
│   │   ├── Operations/                      # Serial queue state machine, conflict/journal planners, Undo
│   │   ├── Rename/                          # Rename-merge classifier, two-phase BulkRename planner
│   │   ├── Cache/                           # Two-tier thumbnail cache accounting (LRU + disk metadata)
│   │   └── Settings/                        # Source-gen System.Text.Json (QueueFileOps=true, Bg=false)
│   ├── SharpExplorer.Platform.Abstractions/ # Clean OS interfaces (IFileEnumerator, ITransferEngine, etc.)
│   ├── SharpExplorer.Platform.Windows/      # [LibraryImport] Win32: FindFirstFileExW, NTFS fast-copy/
│   │                                        #   journal/recycle/delete, dedicated STA threads, ctx menu,
│   │                                        #   dnd, clipboard, engine_guard, RestartManager, cloud tags
│   ├── SharpExplorer.Platform.Posix/        # macOS & Linux: native enumeration, freedesktop/macOS Trash
│   ├── SharpExplorer.Archives/              # Browsable archive VFS + creation/extract + zip-slip guard
│   └── SharpExplorer.App/                   # Avalonia 11 desktop app (NativeAOT-ready)
│       ├── Controls/                        # Custom GPU-drawn virtualized FileCanvas (all view modes)
│       ├── Views/                           # MainWindow, TabBar, DualPane, AddressBar, StatusCenter, Settings
│       ├── Dialogs/                         # Conflict, RenameMerge, InUse, NoRoom, Resume, BulkRename
│       └── Preview/                         # Spacebar Quick Preview + side preview pane
└── tests/
    ├── SharpExplorer.Core.Tests/            # Unit tests + GC allocation-budget assertions
    └── SharpExplorer.Benchmarks/            # BenchmarkDotNet (50k/100k listing, sort, copy, startup)
```

---

## 6. .NET 10 Anti-GC & Performance Guardrails

1. **Flat structs + Name Arena + interned extensions:** Folder snapshots store `Entry[]` (`readonly struct`, zero reference fields in the hot array) + contiguous `NameArena` + capped lower-case extension intern table.
2. **Precomputed `NameKeys` + separated `sorted`/`visible` index arrays:** 100k-item natural sorts run on flat integer buffers; typing in the filter box never re-sorts.
3. **Pooled buffers (`ArrayPool<byte>.Shared`):** All copy, listing, and I/O scratch buffers are rented/returned to avoid LOH (`>= 85 KB`) allocations and Gen 2 spikes.
4. **Two-tier thumbnail cache outside the GC heap:** Decoded bitmaps live in unmanaged/GPU memory (`IDisposable` LRU eviction) backed by an atomic disk cache.
5. **Source generation & NativeAOT:** `[LibraryImport]`, `[JsonSerializable]`, compiled Avalonia bindings, and CI NativeAOT smoke builds from day one.
6. **Automated allocation tests:** Unit tests assert `GC.GetAllocatedBytesForCurrentThread()` stays near zero for steady-state sorting, filtering, queue ops, and rendering.

---

## 7. Phased Implementation Roadmap

### Milestone 1 — Foundation & Walking Skeleton *(First executable build)*
- Scaffold `D:\dev\github.com\SharpExplorer` (`SharpExplorer.slnx`, central build/package props, core projects).
- Implement `SharpExplorer.Core`: `Entry` + `NameArena`, `NameKeys` + `SortSpec`/`SortThen` + `Filter`/`Query`, `Location`, address parser (local/UNC/`@alias`/file + security boundary) + visited-folder prefix suggester, rename-merge classifier, serial operation queue state machine, and source-gen `Settings` (`QueueFileOps = true`, `RunInBackground = false`, sidebar drive-space toggles).
- Implement `SharpExplorer.Platform.Windows` fast `FindFirstFileExW` enumerator (incl. `\\?\`, junction fallback, `FindExInfoStandard` retry, cloud reparse tags, SMB ~2 s timeout probe), non-prompting UNC disk-share enumerator (`NetShareEnum`), drive list, and default-app launcher; plus `SharpExplorer.Platform.Posix` baseline.
- Build `SharpExplorer.App` (Avalonia 11) with Fluent Dark/Light theme, Tabs, Sidebar (Quick Access + Drives with live optional drive-space text), Smart Address Bar (with instant history + off-thread filesystem/UNC share suggestions), and custom GPU-drawn virtualized `FileCanvas` (Details view) with keyboard navigation and type-to-filter.
- Verify unit tests (incl. GC allocation budgets) and NativeAOT publish.

### Milestone 2 — File Operations, Queue, Journaling & Smart Rename
- Implement adaptive copy/move engine (1-thread same-volume rename, disk-kind-aware multi-thread copy, big-first + round-robin ordering, `HOLD_MIN` lock, `.rfpart` atomic replace, mandatory `Quick` verify for moves, `Quick`/`Full` verify for copies, no-room preflight, self-into-self guard, blocked-`mkdir` whole-folder `IFileOperation` fallback for UAC-protected destinations, WSL `Zone.Identifier` cleanup, `.jrn` crash-safe journaling & startup resume).
- Wire **Status Center** + bottom transfer strip/cards with the **default-on serial queue**, **Run now** icon button, Pause/Resume/Cancel, speed/ETA, arriving markers, in-list pending markers (greyed-out + clock icon in destination for queued copy/move; subtle red background + clock icon for queued delete), and Undo/Redo (incl. card-top guard).
- Implement inline rename with **Folder Merge** prompt.
- Complete **Smart Address Bar** file-open flow and `EXEC_EXTS` command runner (1500 ms `LOOK_LIMIT`).

### Milestone 3 — Dual Pane, Fast Delete/Recycle, STA Shell & Live Watching
- Side-by-side **Dual-Pane** split view with F5/F6 copy/move between panes.
- NTFS `$R`/`$I` v2 fast-recycle (with full cloud/bin/trust safety guards) + parallel permanent delete (link-safe, read-only clearing, device-name `\\?\`) + `IFileOperation` fallback under `engine_guard` / `DIALOG_OWNER`.
- Dedicated STA threads for native context menus (stuck-thread replacement), drag-and-drop (with right-drag drop menu: Copy / Move / Create shortcut / Cancel), OLE clipboard, and property sheets.
- Restart Manager + folder-walk **In Use** dialog (timeout-guarded, batch fallback, process grouping, Force close).
- Incremental `FileSystemWatcher` patching (binary-search sort update, burst `max_wait`, long-path `\\?\`).
- Grid (`Tiles`, `Cards`, `List`, `Photos`) + Columns view modes + two-tier thumbnail cache (GPU LRU + persistent disk cache) + `GroupBy` (12 modes).

### Milestone 4 — Archives, Bulk Rename, Quick Preview & Tags
- Implement `SharpExplorer.Archives` (all formats incl. `.iso`/split `.001`, create/add/delete, password cache, zip-slip guard, nested archive handling, temp cleanup, drag-out dedup).
- **Bulk Rename** dialog (two-phase temp-name swap with rollback, full pattern tokens, validation).
- **Spacebar Quick Preview** + side preview pane (hold/flicker guard, stepped sizes, `AUTO_COPY_MAX`, occlusion hiding).
- Tags (follow moves/renames, pruning, boolean `tag:` queries), Pins, `@alias`, and Windows 11 Mica/Acrylic backdrop.

### Milestone 5 — Remote FS, Utilities, Cross-Platform Parity & Benchmarks
- Optional FTP/SFTP, disk usage treemap, duplicates, compare, hashing, shelf, ACL/security, Git status.
- Complete macOS/Linux `Platform.Posix` parity (Trash, watchers, icons, thumbnails).
- Run `SharpExplorer.Benchmarks` against Windows 11 File Explorer (50k/100k listing, sort/filter allocations, GC pause profile, working set, copy/delete throughput) and package NativeAOT releases.
