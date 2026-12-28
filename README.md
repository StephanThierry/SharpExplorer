# SharpExplorer

A fast, NativeAOT desktop file explorer built with **.NET 10** and **Avalonia UI**, designed for power-user workflows on Windows with a modular, cross-platform core.

## Highlights

- **Tabbed & Per-Tab Dual-Pane Browsing**
  - Direct drag-and-drop tab reordering with insertion indicators.
  - Dual pane is scoped **per tab** (new tabs always open single-pane; dual-pane tabs show `Left  ⇄  Right` with full-path tooltips).
  - Restorable startup sessions (`FirstPinned`, `FirstFolder`, or `RestoreTabs`) that preserve per-tab type-ahead/filter strings and lazy-load inactive tabs (including network shares).
  - Per-folder scroll memory and automatic highlighting of the folder you returned from on **Back** / **Up**.
- **Task List & Queued File Operations**
  - Docked, resizable **Task list** panel with live speed, progress, ETA, route (`From → To`), active filename, and colored status pills (`COPY`, `MOVE`, `MERGE`, `DELETE`, `RECYCLE`, `EXTRACT`).
  - Non-blocking background enqueueing, planning, and read-only detection.
  - **Drag-to-reorder** queued cards with smooth floating animations, plus **`Shift`/`Ctrl` multi-select** with bulk **Run selected** and **Cancel selected** actions.
  - **Run now** executes tasks in place; remaining cards smoothly animate into place when a task finishes.
  - **Sequential disk-space validation** down the queue (accounts for Copy, same/cross-volume Move, permanent Delete vs. Recycle Bin) with red overflow banners.
  - **Read-only file policy** per Move/Delete job: **Remove attr.** (default), **Copy** (keep source), or **Skip**, with plain-English hover tooltips.
  - Optional **Save queue on exit** persisted to disk and restored paused on next startup.
  - Resizable **Job Details** dialog with source/destination, item list, red-outlined failed-task cards, and copyable error log.
- **High-Performance File Engines (Windows)**
  - **FastCopyEngine**: Storage-aware parallelism, atomic `.sharpexplorer.tmp` writes, mandatory quick verification on moves, optional SHA-256 conflict deduplication (`Keep 1 copy of all unique files`), numbered auto-rename (`_01`, `_02`, …), and empty source cleanup.
  - **FastDeleteEngine**: Parallel permanent delete clearing read-only attributes, `\\?\` extended-path fallback for long paths, reserved DOS device names, and illegal Wine/Proton names (e.g. `dosdevices\c:`), plus fast NTFS Recycle Bin support.
- **Thumbnails, Previews & Folder Sizes**
  - Persistent disk thumbnail cache (`%LocalAppData%\SharpExplorer\thumbs` & `video-thumbs`) with configurable **Video thumbnail frame (seconds)** (default `12 s`, 50% midpoint fallback for shorter clips).
  - Built-in Preview Pane and **Spacebar** Quick Preview.
  - Inline folder size scanning with ancestor-aware cache invalidation on Refresh (`F5`), Copy/Move/Delete, and `IncrementalWatcher` changes.
- **Productivity & Shortcuts**
  - Inline rename (`F2`) with optimistic UI feedback (`Renaming…` badge).
  - `Alt+Enter` opens Properties; `Enter` confirms / `Esc` cancels in **Confirm Permanent Delete**.
  - Dual-pane quick actions: `Ctrl+C` queues a Copy to the opposite pane, `Ctrl+X` queues a Move.
  - Left gutter marquee box selection in Details view.
  - Customizable sidebar sections (Quick Access items, Cloud, WSL, Libraries, Devices).

## Repository Layout

```text
src/
  SharpExplorer.App/                    # Avalonia UI, dialogs, views, services, custom file canvas
  SharpExplorer.Core/                   # Platform-agnostic models, settings, cache helpers, operation queue
  SharpExplorer.Archives/               # Archive browsing & extraction support
  SharpExplorer.Platform.Abstractions/  # Cross-platform interfaces
  SharpExplorer.Platform.Windows/       # FastCopyEngine, FastDeleteEngine, Win32 shell/drive/watcher integration
  SharpExplorer.Platform.Posix/         # POSIX platform implementation
tests/
  SharpExplorer.Core.Tests/             # Core unit tests
  SharpExplorer.Benchmarks/             # Performance benchmarks
```

## Prerequisites

- **.NET 10 SDK**
- **Windows x64** (with Desktop Development with C++ / MSVC linker installed for NativeAOT publishing)
- Optional: `ffmpeg` / `ffprobe` on `PATH` for video thumbnails and preview frames

## Build, Test & Publish

```powershell
# Build (Debug)
dotnet build src/SharpExplorer.App/SharpExplorer.App.csproj

# Run tests
dotnet test tests/SharpExplorer.Core.Tests/SharpExplorer.Core.Tests.csproj

# Publish NativeAOT single-file executable (win-x64)
dotnet publish src/SharpExplorer.App/SharpExplorer.App.csproj -c Release
```

The published NativeAOT executable is written to:

```text
src\SharpExplorer.App\bin\Release\net10.0\win-x64\publish\SharpExplorer.App.exe
```

## Data & Configuration Locations

- **Settings:** `%APPDATA%\SharpExplorer\settings.json`
- **Saved task queue:** `%LOCALAPPDATA%\SharpExplorer\saved-queue.json`
- **Transfer journals:** `%LOCALAPPDATA%\SharpExplorer\journals\`
- **Thumbnail caches:** `%LOCALAPPDATA%\SharpExplorer\thumbs\` and `video-thumbs\`

## Additional Docs

- [FEATURES.md](FEATURES.md) — How implemented features work and optional unimplemented ideas
