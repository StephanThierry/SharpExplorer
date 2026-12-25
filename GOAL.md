# SharpExplorer — Autonomous Implementation Goal & Execution Prompt

> **How to use:** Run this goal in an autonomous session (e.g., `/goal Follow D:\dev\github.com\SharpExplorer\GOAL.md`), or paste this prompt directly to kick off continuous end-to-end development.

---

## 1. Objective & Sources of Truth

Implement **SharpExplorer** end-to-end in `D:\dev\github.com\SharpExplorer` using **.NET 10** and **Avalonia 11 (Skia)**, following every architectural, performance, and feature requirement in `D:\dev\github.com\SharpExplorer\PLAN.md`.

- **Primary Specification:** `D:\dev\github.com\SharpExplorer\PLAN.md` (Milestones 1 through 5).
- **Behavioral Reference (Allowed):** You may inspect `D:\dev\github.com\rustyfiles` whenever you need exact edge-case behavior, Win32/COM quirks, copy/journal/queue semantics, or test vectors.
- **Strict Boundaries:**
  - **Original Look & Feel:** Design SharpExplorer's own clean, modern, cross-platform visual identity (Dark & Light themes). Do **not** clone `rustyfiles`' visual styling.
  - **English-Only Codebase:** All identifiers, comments, logs, tests, backup suffixes (`.corrupt-<ms>`), and UI strings must be strictly English.
  - **Out of Scope (Do NOT implement):** Desktop replacement, custom Dock, extended/custom taskbar, taskbar hiding/replacement, tray host, window switcher, power menu, media converter, clipboard history, snipping tool, auto-organizer, LAN transfer, torrent/downloader, OCR, calculator, weather, themes/add-ons marketplace, standalone QuickLook executable, or Alt+Space system-wide launcher.
  - **Default Lifecycle:** Exit on window close by default (`RunInBackground = false`).
  - **NativeAOT & Zero-UI-Blocking:** Enforce `<PublishAot>true</PublishAot>`, compiled Avalonia bindings, `[LibraryImport]`, `[JsonSerializable]`, and zero disk/shell/network/watcher calls on the UI thread from day one.

---

## 2. Step 0 — Start the Local Interactive Review & Demo Portal (Before Milestone 1)

Before scaffolding the main explorer app, build and start a lightweight, self-contained local web application in `tools/ReviewPortal/` (using **.NET 10 Minimal API** + vanilla HTML/CSS/JS with zero external CDN dependencies) listening on **`http://localhost:5088`** (reachable from the user's browser on the host machine). Keep it running in the background throughout development, and initialize a Git repository in `D:\dev\github.com\SharpExplorer` if one does not exist yet.

### Portal Features (Updated Continuously After Every Vertical Slice)
Store persistent state in `tools/ReviewPortal/data/state.json` (atomic temp-file write + rename) and auto-refresh the browser UI via SSE (`/api/events`) or 2-second polling:

1. **Live Progress & Verification Dashboard**
   - Milestone 1–5 checklist with status (`Pending`, `In Progress`, `Done`), current active slice, and recent Git commits.
   - Live green/red health badges for the latest run of: `dotnet build`, `dotnet test`, **GC Allocation Budget tests**, **UI Screenshot Smoke Test**, and **NativeAOT Publish**.
   - Expandable log viewer showing the last verification output and benchmark numbers.

2. **Interactive Updated Demo & Visual Timeline**
   - **Live Interactive Browser Demo:** Expose HTTP endpoints in `ReviewPortal` that reference `SharpExplorer.Core` directly (once created) so the user can interactively test real engine features right in the browser as each slice lands:
     - Directory browsing / sorting (`NameKeys` natural sort, secondary sort columns, 12 `GroupBy` modes) and live filtering (`ext:`, `-ext:`, `re:`, globs) against a sample dataset.
     - Smart Address Bar tester (normalization, visited-path & UNC prefix suggestions, UNC/`@alias` file vs. folder vs. command classification).
     - Serial Operation Queue simulator (enqueue copy/move/delete/extract, trigger **Run now**, **Pause**, **Cancel**, preview destination ghost/clock rows and delete red-tint/clock rows).
     - Bulk Rename & Rename-Merge live previewer.
   - **Real Desktop App Visual Gallery:** After every UI slice, automatically launch `SharpExplorer.App` against a deterministic fixture folder, capture real PNG screenshots (Dark & Light themes, Details/Grid/Dual-Pane/Address Bar suggestions/Status Center/Dialogs), save them to `tools/ReviewPortal/wwwroot/captures/`, and display them in a timestamped timeline gallery.

3. **Non-Blocking Questions Panel**
   - Whenever you encounter an ambiguous design, UX, shortcut, or prioritization choice, **do not stop working**.
   - Pick the best default aligned with `PLAN.md`, implement it, and post a structured question via `state.json` containing: `id`, `title`, `context`, `activeDefault`, `options[]`, optional `screenshotUrl`, and `status` (`open` | `answered` | `applied`).
   - In the browser, the user can click an option or enter a custom answer at any time.

4. **Reviewer Comments Inbox**
   - Allow the user to submit free-form comments or change requests (general, or pinned to a specific milestone, commit, or screenshot).
   - Each comment tracks `status` (`new` → `acknowledged` → `addressed`), your reply note, and the `commitSha` that resolved it.

---

## 3. Autonomous Execution Loop (How to Keep Moving Without Stopping)

Work sequentially through **Milestone 1 → Milestone 2 → Milestone 3 → Milestone 4 → Milestone 5** in small, self-contained **vertical slices** (each taking ~10–25 minutes of work and ending in a green build + commit).

### Mandatory Per-Slice Cycle
1. **Check Reviewer Feedback First:** Read `tools/ReviewPortal/data/state.json`.
   - If the user answered any open question differently from `activeDefault`, or submitted any `new` comment: mark it `acknowledged`, incorporate the adjustment immediately (or schedule it as the next slice if larger), and mark it `addressed` with the commit SHA once verified.
2. **Implement the Slice:** Write clean, AOT-safe, English-only code and corresponding tests. Consult `..\rustyfiles` for subtle OS/edge-case logic when needed, then port cleanly to idiomatic .NET 10.
3. **Run the Self-Verification Gate (see Section 4):**
   - If anything fails, diagnose the root cause, fix **all** reported errors, and re-run until completely green. Do not skip or disable failing tests.
4. **Visually Inspect UI Slices:** Open the freshly captured desktop PNG screenshots yourself to inspect layout, typography, contrast, clipping, alignment, and Dark/Light theme fidelity. Fix visual defects before marking the slice done.
5. **Update the Review Portal & Checkpoint:**
   - Update `state.json` (progress, test/alloc/AOT metrics, new screenshots, resolved comments, any new non-blocking questions).
   - Commit the verified slice to Git with a clear imperative commit message.
   - Immediately proceed to the next slice.

### Non-Blocking Policy (When to Continue vs. When to Stop)
- **NEVER stop for:** UX polish choices, naming details, color/spacing tweaks, default keyboard bindings, or minor scope interpretations — make a smart decision, ship it, and log a non-blocking question on the portal.
- **ONLY stop if:** An unrecoverable external blocker occurs (e.g., missing SDK/OS prerequisite that cannot be resolved, repeated unfixable toolchain crash, or a genuinely destructive action outside `D:\dev\github.com\SharpExplorer`).

---

## 4. Multi-Layer Self-Verification Strategy

Use four concrete verification layers so you catch regressions automatically without needing human intervention:

### Layer 1 — Core Unit Tests & GC Allocation Budgets (`SharpExplorer.Core.Tests`)
Run `dotnet test` after every slice. Maintain high-signal unit tests covering every core rule in `PLAN.md`, including:
- `NameArena`, `NameKeys` natural sort (incl. CJK/Turkish collation consistency), multi-column tie-breakers, 12 `GroupBy` modes, and filter syntax (`re:`, globs, `ext:`/`-ext:`, dotfiles).
- Address bar normalization, visited-path `SuggestPrefixes` (next-segment priority, recency/count, case-insensitive dedup, trailing-slash normalization, cap 8), UNC/`@alias` file classification (excluding server/share roots & trailing separators), and `EXEC_EXTS` security boundaries.
- Serial operation queue state machine (FIFO order, **Run now** out-of-order start, clean **Cancel** without spawning worker, non-serial isolation, `HISTORY = 30` pruning, tick/wake-lock suppression for queued-only states, pending ghost/delete markers).
- Rename-merge classifier (case-only ignored; local real folders merge; files/symlinks/remote blocked) and two-phase Bulk Rename swap/rollback planner.
- Sidebar drive-space formatter (used/total & free-of-total, skipping `total == 0` and Google Drive mounts).
- Blocked-`mkdir` whole-folder fallback planner (top-level source roots handed whole to shell, skipping nested jobs under blocked roots).
- **Automated GC allocation tests:** Assert `GC.GetAllocatedBytesForCurrentThread()` stays at or near zero in steady-state sort, filter, queue transition, and virtualized row-layout paths.

### Layer 2 — Deterministic Platform & File-Op Integration Tests
Create isolated temp-folder test suites (cleaned up in `finally`) exercising:
- Win32 `FindFirstFileExW` enumeration, long paths (`\\?\`), hidden/system flags, and cancellation.
- Adaptive copy/move engine: `.rfpart` atomic replace, quick/full verification, self-into-self loop rejection, conflict planner, `.jrn` journal write + interrupted resume, and speed limiter.
- Fast permanent delete (read-only clearing, symlink-safe) and archive browse/extract/create + zip-slip rejection.
- Incremental watcher patching under burst writes.

### Layer 3 — Automated Desktop UI Smoke & Screenshot Harness
Add a headless/scripted `--demo-capture <output-dir>` mode (or test runner) to `SharpExplorer.App` that:
1. Launches against a deterministic sample workspace (nested folders, varied extensions, large synthetic list, mock queued/running transfers).
2. Exercises core UI flows (navigation, address bar suggestions dropdown, view switching, Dark/Light theme, Status Center flyout, Rename-Merge / Conflict / Bulk Rename dialogs) with zero unhandled exceptions.
3. Captures PNG screenshots of each state to `tools/ReviewPortal/wwwroot/captures/` and exits cleanly with code `0`.
4. Visually inspect the captured PNGs each time UI changes land.

### Layer 4 — NativeAOT & Performance Verification
- Run `dotnet publish src/SharpExplorer.App/SharpExplorer.App.csproj -c Release` (with `<PublishAot>true</PublishAot>`) at the end of Milestone 1 and every milestone thereafter (plus whenever reflection/JSON/P-Invoke code changes), verifying zero AOT/trim warnings and that the published native binary launches cleanly.
- In Milestone 5, run `SharpExplorer.Benchmarks` (50k/100k listing, sort/filter allocations, working set, copy/delete throughput) and publish the results table to the Review Portal.

---

## 5. Milestone Exit Criteria

- **Milestone 0 (Portal):** `http://localhost:5088` is live in the browser with Progress, Interactive Demo shell, Non-Blocking Questions, and Comments persistence working.
- **Milestone 1 (Foundation & Walking Skeleton):** Solution scaffolded (`SharpExplorer.slnx`, central build/package props); `Core` listing/sort/filter/address-parser/prefix-suggester/queue/rename-classifier/settings complete with green unit & GC-alloc tests; Windows `FindFirstFileExW` + non-prompting `NetShareEnum` + Posix baseline; Avalonia 11 app with Tabs, Sidebar (with optional live drive space), Smart Address Bar (instant history + off-thread live suggestions), and GPU-drawn virtualized `FileCanvas` (Details); first desktop screenshots on portal; NativeAOT publish green.
- **Milestone 2 (File Ops, Queue, Journaling & Smart Rename):** Adaptive copy/move engine, verification, no-room & self-loop guards, blocked-`mkdir` whole-folder shell fallback, `.jrn` journaling/resume, Status Center + transfer strip/cards with serial queue + **Run now** + in-list pending ghost/red-tint markers, Undo/Redo, Rename-Merge prompt, Smart Address Bar file-open & `EXEC_EXTS` command runner.
- **Milestone 3 (Dual Pane, Fast Delete/Recycle, STA Shell & Live Watching):** Dual-pane split (F5/F6), NTFS `$R`/`$I` fast-recycle + parallel delete + `IFileOperation`/`engine_guard`, 5 isolated STA threads (native context menus, right-drag drop menu, OLE clipboard + virtual files, property sheets), Restart Manager + folder-walk **In Use** dialog, incremental `FileSystemWatcher` patching, Grid (`Tiles`/`Cards`/`List`/`Photos`) + Columns + two-tier thumbnail cache + 12 `GroupBy` modes.
- **Milestone 4 (Archives, Bulk Rename, Quick Preview & Tags):** Browsable archive VFS (`.zip`/`.7z`/`.tar.*`/`.rar`/`.iso`/split `.001`, zip-slip guard), Bulk Rename (two-phase swap/rollback) & inline multi-rename, Spacebar Quick Preview + side preview pane, Tags/Pins/`@alias`, Windows 11 Mica/Acrylic backdrop.
- **Milestone 5 (Utilities, Posix Parity, Benchmarks & Release):** Optional utilities as prioritized via portal feedback, macOS/Linux `Platform.Posix` parity, BenchmarkDotNet report published to portal, clean NativeAOT release package.

---

## 6. Start Now

1. Verify `D:\dev\github.com\SharpExplorer\PLAN.md` and `dotnet --info`.
2. Build and launch `tools/ReviewPortal` on `http://localhost:5088` (accessible from the host browser), verify it responds `200 OK`, and immediately tell the user the URL.
3. Proceed straight into **Milestone 1** using the autonomous per-slice loop above—keeping the portal continuously updated with demos, screenshots, test metrics, and non-blocking questions until all milestones are complete.
