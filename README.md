# SharpExplorer

Why should you use SharpExplorer??
* It's fast 
* Has a ton of features missing from File Explorer
* Better gallery / thumbnail handling
* Better, more responsive file copy, move and delete
* Multi pane support with folder sync
* Folder size overview 

...AND did i mention it's **fast**?!
  
<br>

** A native file manager for Windows — made for powerusers that want better performance and additional features.**

Instant startup, per-tab dual panes, a real transfer queue, and inline folder sizes in a clean, GPU-rendered interface.

![SharpExplorer main layout](docs/screenshots/layout.png)

## Where is SharpExplorer a clear improvement over Windows Explorer?

| | Windows Explorer | SharpExplorer |
|---|---|---|
| **File transfers** | Separate popups that compete for disk I/O | **Docked Task List** — serial FIFO queue, drag-to-reorder, live speed/ETA, disk-space checks, save queue on exit, and optional **Admin worker** |
| **Dual pane** | Not supported (juggle multiple windows) | **Per-tab Dual Pane** — split any tab side-by-side; one-click **Copy (`Ctrl+C`)**, **Move (`Ctrl+X`)**, and **Inline Compare (`Ctrl+Shift+D`)** |
| **Folder sizes** | Always blank | **Inline Folder Sizes** — `Size`, `Allocated`, and `% of Parent` bars right inside Details view |
| **Filtering** | Slow indexed search across folders | **Instant in-memory filter** (`ext:pdf`, `-ext:tmp`, `re:`, globs) with zero lag |
| **Network & long paths** | Freezes on offline shares; breaks on long/reserved paths | **Non-blocking SMB probes** + automatic `\\?\` extended-path delete & move support |
| **Duplicates & conflicts** | Blind overwrite / skip | **Scalable summary conflict dialog** — fast `Size + LastWriteTimeUtc (±2s)` summary for 100k+ files, optional **SHA-256**, *Skip identical*, *Replace if newer*, and *Keep 1 unique* |

## Real-World Speed (SATA SSD → NVMe SSD)

Tested with a single folder containing **257,724 files** across **1,003 folders** (**23.3 GB**), copied from a SATA SSD (Samsung 850 EVO 1 TB) to an NVMe SSD (Crucial P1 1 TB):

| Operation | Windows Explorer | RustyFiles | RustyFiles vs. Explorer | SharpExplorer | SharpExplorer vs. Explorer |
|---|---:|---:|---:|---:|---:|
| **Full copy** (257,724 files) | `6:10.93` | `3:16.30` – `3:37.03` | ~1.7–1.9× faster | **`1:06.43` – `1:15.60`** | **~4.9–5.6× faster** |
| **Sync copy** (+3 new files, re-copying whole folder & skipping existing) | `12:30.63`* | `0:04.99`† | ~150× faster | **`0:02.87`**† | **~260× faster** |
| **Delete** (257,724 files) | `1:08.84` | `0:25.79` | 2.7× faster | **`0:17.48` – `0:31.02`** | **~2.2–3.9× faster** |

<sub>\* Windows Explorer took <code>10:21</code> just to show the skip/overwrite prompt.<br>† Both RustyFiles and SharpExplorer sync times are under 5 seconds and mostly limited by UI click speed on the "Skip" prompt.</sub>

## Core Features

### Per-Tab Dual Pane & Inline Folder Compare
Split only the tabs that need it while keeping other tabs single-pane. Dual-pane tabs show clear directional actions — **Copy to right / left (`Ctrl+C`)**, **Move to right / left (`Ctrl+X`)**, and **Compare (`Ctrl+Shift+D`)** — and both panes restore automatically on restart (*Restore all tabs*).

![Per-tab dual pane](docs/screenshots/dual-pane.png)

Toggle **Compare** to diff both panes directly inline — highlighting missing items (`ONLY`), newer versions (`NEWER`), and modified files or subfolders (`DIFF`), with one-click **Select diffs** to sync changes.

![Inline dual-pane folder compare](docs/screenshots/dual-compare.png)

### Docked Task List & Serial Queue
Queue copies, moves, merges, and deletes without saturating your drives. Reorder or multi-select jobs, run any job in place, see pending items directly in the file list, and resume unfinished queues after a restart. Enable the built-in **Admin worker** (single UAC prompt per session) to handle protected folders like `C:\Program Files` seamlessly — with early prompts and **Enable Admin & Retry** directly on blocked task cards.

![Docked Task List and queued operations](docs/screenshots/task-queue.png)

### Inline Folder Sizes
Toggle folder size columns directly inside your normal file list to spot what's eating disk space — no separate analyzer app required.

![Inline folder sizes](docs/screenshots/folder-sizes.png)

### Folder Mini-Galleries & 4-Frame Video Thumbnails
Browse media folders at a glance with adaptive 2/3/4-image folder collages and 4-frame video storyboards — plus a live thumbnail zoom slider (`1.0×`–`3.5×`) backed by a persistent disk cache.

![Folder mini-galleries and 4-frame video thumbnails](docs/screenshots/media-gallery.png)

### Built-In Previews
Inspect files with the docked **Preview Pane** (`Alt+P`, with rendered Markdown including inline HTML, images, and metadata) or **Spacebar** Quick Preview, browse with Git status badges (`M`, `A`, `D`, `?` with hover tooltips), natural sorting, hidden files shown by default (`Ctrl+H`), and restorable tab sessions.

![Docked Preview Pane](docs/screenshots/preview-pane.png)

---

**Developers & Power Users:** See [TECHNICAL.md](TECHNICAL.md) for architecture, build/NativeAOT publish commands, and config paths, or [FEATURES.md](FEATURES.md) for a deep dive into how everything works.
