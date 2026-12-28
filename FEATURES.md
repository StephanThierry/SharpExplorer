# SharpExplorer — Features & Architecture

This document describes how SharpExplorer's implemented features work under the hood, followed by a list of optional ideas that are not yet implemented.

---

## Implemented Features

### 1. Fast Folder Listing & Virtualized Rendering
- **Direct OS enumeration:** On Windows, `FindFirstFileExW` (`FindExInfoBasic` + `FIND_FIRST_EX_LARGE_FETCH`) runs off the UI thread and streams entries into a flat struct buffer (`Entry[]`) backed by a contiguous `NameArena` and interned extensions to minimize GC pressure. Includes `FindExInfoStandard` fallback, junction resolution, cloud placeholder tag detection, and ~2 s SMB timeout probes so slow/offline network shares don't freeze the UI.
- **Sorting, filtering & grouping:** Precomputed `NameKeys` enable fast natural sorting across separate `sorted` and `visible` index arrays. Typing in the filter box (`ext:`, `-ext:`, `re:`, globs) filters in memory without re-sorting. Supports 12 `GroupBy` modes.
- **Custom GPU-drawn `FileCanvas`:** Paints only visible rows/tiles in Details, List, Grid Tiles, Cards, and Photos views with smooth scrolling, per-row pending-operation badges (`COPY`, `CUT`, `MOVE`, `Merging…`, `Renaming…`), and left-gutter marquee box selection in Details view.

### 2. Tabs & Per-Tab Dual Pane
- **Direct tab drag-and-drop:** Pointer-capture dragging with a `3px` accent insertion line reorders tabs reliably without OLE drag flakiness.
- **Per-tab Dual Pane:** Each `TabState` owns its own `DualPaneOpen`, `SecondaryActive`, and `SecondaryTab`. New tabs always open single-pane. Dual-pane tabs display `Left  ⇄  Right` with full-path tooltips even when inactive.
- **Session restore & lazy loading:** Startup mode supports `FirstPinned`, `FirstFolder`, or `RestoreTabs`. Restored tabs preserve their per-tab type-ahead/filter strings and track `HasLoaded` so inactive tabs (including network shares) load lazily the moment you select them — displaying `Loading…` immediately.
- **Navigation memory:** Back/Forward/Up maintain per-pane history stacks and `ScrollMemory`. Returning via **Up** or **Back** from a child folder restores the parent's scroll position and highlights the folder you just left.
- **Dual-pane shortcuts:** In dual-pane mode, `Ctrl+C` queues a Copy directly to the opposite pane and `Ctrl+X` queues a Move, with an on-screen hint bar.

### 3. Task List & Serial Operation Queue
- **Docked, resizable side panel:** Stays open while you browse, showing active and queued jobs with live `%`, speed (`MB/s`), transferred/total size, ETA, active filename, route (`From → To`), and colored tag pills (`COPY`, `MOVE`, `MERGE`, `DELETE`, `RECYCLE`, `EXTRACT`).
- **In-place card updates:** Active cards update via cached element refs (`_statusCardRefs`) and a change signature (`BuildStatusCenterSignature`) so tooltips and icons never flicker.
- **Queue interactions:**
  - **Drag-to-reorder** queued cards with floating `TranslateTransform` and sibling slide animations.
  - **`Shift` / `Ctrl` multi-select** on queued cards with bulk **Run selected** and **Cancel selected** icons next to **Save queue on exit**.
  - **Run now** starts a card **in place** without jumping it to the top; when a running card finishes or is removed, remaining cards smoothly glide into place (`200 ms` cubic ease-out).
  - **Re-queue / Send back to queue** on running/paused/finished Copy, Move, and Delete jobs.
  - **Collapsible `Finished` section** with a **Clear all finished** button; cards with failures are outlined in red (`1.5px`).
- **Sequential disk-space validation:** Caches `DriveInfo.AvailableFreeSpace` off the UI thread (5 s TTL) and walks active tasks in order:
  - `COPY` subtracts remaining bytes from the destination volume.
  - Same-volume `MOVE` is net `0`; cross-volume `MOVE` subtracts from destination and adds back to source (when all sources share one root).
  - Permanent `DELETE` adds remaining bytes back to the source volume; `RECYCLE` is net `0`.
  - Any task that pushes a volume below `0` displays a red overflow banner with projected free space, needed size, and deficit.
- **Read-only file policy (Move & Delete):** Background scanning detects read-only files on queued and running jobs and shows a compact amber bar with plain-English hover tooltips (`150 ms` delay):
  - **Remove attr.** (default): Clear the read-only attribute and move/delete normally.
  - **Copy** (Move only): Copy read-only files to destination and keep the source intact.
  - **Skip**: Ignore read-only files completely.
- **Save queue on exit:** Optionally persists unfinished Copy/Move/Delete jobs to `%LOCALAPPDATA%\SharpExplorer\saved-queue.json` and restores them in `Queued` state on startup until you click **Start queue**.
- **Job Details popup:** Resizable dialog displaying source, destination, scrollable items list, scrollable failed items list, and **Copy errors** button.

### 4. Copy, Move & Delete Engines (Windows)
- **`FastCopyEngine`:**
  - Storage-aware thread scaling (1 thread for same-volume rename, HDD, USB; higher concurrency for SSD/NVMe).
  - Big-first (`>= 8 MiB`) + small-file round-robin scheduling.
  - Atomic hidden `.sharpexplorer.tmp` writes renamed into place on completion; interrupted temp files are cleaned up on startup.
  - Mandatory quick verification on moves, optional verification on copies, journaling (`%LOCALAPPDATA%\SharpExplorer\journals\`), and empty source folder cleanup after moves.
  - **Conflict dialog:** Shows sizes in MB/GB, computes SHA-256 hashes in the background to detect identical files, and supports numbered rename (`_01`, `_02`, …) and **Keep 1 copy of all unique files** (skips identical files and removes source on Move).
- **`FastDeleteEngine`:**
  - Fast NTFS `$R`/`$I` v2 Recycle Bin moves with safety fallbacks to `SHFileOperationW`.
  - Parallel link-safe permanent delete that clears read-only attributes without following symlink/junction targets.
  - **`\\?\` extended-path fallback:** Automatically handles long paths (`>= 240` chars), reserved DOS device names (`CON`, `NUL`, etc.), trailing dots/spaces, and colons in filenames (e.g. Wine/Proton `dosdevices\c:`).
- **Delete confirmation:** **Confirm Permanent Delete** uses a compact `SizeToContent` layout with `Enter` confirming **Delete Permanently** and `Esc` canceling.

### 5. Thumbnails, Previews & Folder Sizes
- **Two-tier thumbnail cache:** In-memory/GPU LRU backed by a persistent disk cache (`%LOCALAPPDATA%\SharpExplorer\thumbs\` & `video-thumbs\`) with FNV-1a verification and automatic pruning.
- **Configurable video thumbnail frame:** **Settings → THUMBNAIL CACHE & STORAGE → Video thumbnail frame (seconds)** controls the seek timestamp (default **`12 s`**). Shorter clips automatically fall back to the **50% midpoint**.
- **Previews:** Docked **Preview Pane** and **Spacebar** Quick Preview overlay (ignored while typing inside inline rename).
- **Inline folder sizes:** Background `FolderSizeScanner` with live hourglass overlays and ancestor-aware `_sizeNodeCache` invalidation on:
  - Manual refresh (`F5` / ↻ button),
  - Completion of Copy / Move / Delete jobs, and
  - Debounced (`1.2 s`) `IncrementalWatcher` change notifications.

### 6. Editing, Shell Integration & Customization
- **Inline rename (`F2`):** Optimistic UI update with `Renaming…` hourglass badge until disk rename completes; folder-merge rename marks the target with `Merging…`.
- **Properties (`Alt+Enter`):** Opens file/folder properties directly.
- **Same-drive drag default:** Left-dragging a folder onto another on the same drive defaults to **Move**; right-drag lets you pick Copy/Move/Shortcut.
- **Live file watching:** `IncrementalWatcher` creates/disposes `FileSystemWatcher` off the UI thread and patches changes incrementally.
- **Utilities:** Archives VFS (`SharpExplorer.Archives`), Bulk Rename, Compare Folders, checksums (SHA-256/SHA-1/MD5/CRC32), Tags/Pins/`@alias`, Git status badges, and dedicated STA threads for native shell menus, drag-and-drop, and clipboard.
- **Customizable sidebar & settings:** Toggle individual Quick Access items and sidebar sections (Cloud, WSL, Libraries, Devices), choose startup folder behavior, theme (System/Light/Dark), and thumbnail cache controls.

---

## Optional / Unimplemented Ideas

- **Remote filesystems:** Built-in FTP / SFTP browsing and queued uploads.
- **Disk usage treemap:** Interactive visual breakdown of space inside a folder.
- **Everything IPC integration:** Optional `WM_COPYDATA` query fallback for instant global search and folder sizes.
- **System shell integration:** Optional Open/Save dialog DLL hook and UAC elevation helper for protected system operations.
- **Full cross-platform parity:** Complete macOS/Linux `SharpExplorer.Platform.Posix` implementations for Trash, live watchers, icons, and thumbnails.
- **Folder size cache TTL:** Optional stale-while-revalidate background refresh after a configurable age (on top of the existing Refresh / transfer / watcher invalidation).
- **Localization:** Extract hardcoded English UI strings into resource files for multi-language support.
- **Benchmarks & packaging:** Formal `SharpExplorer.Benchmarks` comparison suite vs. Windows 11 File Explorer and automated installer/release packaging.
