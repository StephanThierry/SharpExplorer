/* SharpExplorer vs rustyfiles v1.3.2 — Features 19–36 */
window.SE_FEATURES.push(
  {
    id: 'fast-ntfs-recycle-and-view',
    num: 19,
    category: 'file-ops',
    title: 'Fast NTFS Recycle Bin ($R/$I v2), Viewer & Settings',
    status: 'bug-unwired',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'L',
    summary: 'O(1) NTFS $R/$I v2 recycling is shipped, but fresh audit caught 2 safety bugs: disabling FastRecycle or running on non-Windows permanently deletes, and SHFileOperationW uses FOF_NOCONFIRMATION without quota/too-large-for-bin preflight. Viewer & settings UI remain.',
    demoHint: 'Tab 1: Test which paths use O(1) NTFS $R/$I vs Shell Fallback. Tab 2: Browse the Recycle Bin, Restore items, or tweak per-volume quota.',
    rustyfiles: {
      whatItDoes: 'O(1) NTFS rename-based Recycle Bin moves (20k files in ~0.02s vs 2.3s shell) writing Win10 $I v2 metadata + renaming folders whole to X:\\$Recycle.Bin\\<SID>\\$R<id>. Safely defers to IFileOperation for non-NTFS, removable, cloud-only placeholders, missing/untrusted bin, overflow, or locked files. Includes a full virtualized Recycle Bin page and per-volume Settings dialog.',
      highlights: [
        'Cloud placeholder detection prevents accidental OneDrive/Dropbox downloads just to delete a file.',
        'Dedicated Recycle Bin view handles 130k+ items off-UI with Deleted From, Date Deleted, Restore, Permanent Delete, Empty, and drag-out.',
        'Per-volume Recycle Bin Settings reads/writes HKCU\\...\\BitBucket\\Volume\\{GUID} MaxCapacity & NukeOnDelete.'
      ],
      refs: ['crates/rf-win/src/fastrecycle.rs', 'crates/rf-win/src/recycle.rs', 'crates/rf-app/src/recycle_view.rs', 'crates/rf-app/src/recycle_settings_view.rs']
    },
    sharpExplorer: {
      today: 'FastDeleteEngine now implements RecycleToBin (direct O(1) NTFS $R/$I v2 rename using SID lookup with SHFileOperationW fallback), extended long-path deletion for child entries in ClearReadOnlyAndDeleteTree, and MainWindow routes Delete to Recycle Bin while Shift+Delete shows a confirmation modal before permanent delete.',
      missing: [
        'BUG: QueueDeleteItem checks (!permanent && _settings.FastRecycle) — disabling FastRecycle OR running on non-Windows causes Delete to PERMANENTLY delete instead of falling back to Shell Recycle Bin / PosixTrashService!',
        'BUG: SHFileOperationW fallback passes FOF_NOCONFIRMATION without pre-checking bin quota/too-large-for-bin (can silently permanently delete oversized files)!',
        'No dedicated Recycle Bin virtualized view (Deleted From, Date Deleted, Restore, Empty).',
        'No per-volume Recycle Bin Settings dialog (BitBucket MaxCapacity / NukeOnDelete).'
      ],
      refs: ['src/SharpExplorer.Platform.Windows/FastDeleteEngine.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs', 'src/SharpExplorer.Core/Settings/AppSettings.cs']
    },
    solution: {
      overview: 'Make Delete default to Recycle Bin (Shift+Delete = permanent delete with confirmation). Implement RecycleToBinAsync in FastDeleteEngine: resolve user SID via WindowsIdentity, verify NTFS fixed volume + bin directory + MaxCapacity quota + non-cloud-placeholder, generate 6-char random ID, write $I<id><ext> atomically, and File.Move whole folder/file to $R<id><ext>. Add LocationKind.RecycleBin parsing all drives\' $I/$R entries directly on a background thread with Restore + Empty + BitBucket registry settings.',
      filesToTouch: [
        'src/SharpExplorer.Platform.Windows/FastDeleteEngine.cs',
        'src/SharpExplorer.Platform.Windows/RecycleBinService.cs (new)',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs',
        'src/SharpExplorer.App/Dialogs/RecycleBinSettingsDialog.cs (new)'
      ],
      guardrails: [
        'NEVER silently permanently delete if bin refuses an item — fall back to IFileOperation or prompt the user.',
        'Check FileAttributes / Cloud reparse tags before touching placeholders so zero hydration occurs.',
        'Verify destination path availability during Restore (offer Keep Both / Replace / Cancel).'
      ],
      verification: 'Integration test $R/$I v2 recycle & restore round-trip on a temp NTFS folder; verify Delete recycles and Shift+Delete prompts before permanent delete.'
    },
    visualElements: [
      { pin: 1, name: 'Delete Safety Router Badge', target: 'FastDeleteEngine.cs', spec: 'Routes Local NTFS → O(1) $R/$I; Cloud/USB/UNC/Overflow → IFileOperation fallback.' },
      { pin: 2, name: 'Recycle Bin Columns', target: 'FileCanvas.cs', spec: 'Shows Original Location (Deleted From), Date Deleted, Size, and Type sorted off-UI.' },
      { pin: 3, name: 'Restore / Empty Action Bar', target: 'MainWindow.axaml', spec: 'Contextual banner at top of Recycle Bin with Restore Selected, Empty Bin, and Bin Settings.' },
      { pin: 4, name: 'Per-Volume Quota Dialog', target: 'RecycleBinSettingsDialog.cs', spec: 'Slider/MB input for each NTFS drive + "Don\'t move to Recycle Bin" toggle respecting Group Policy.' }
    ],
    designQuestion: {
      prompt: 'How urgent is changing Delete from permanent-delete to Recycle Bin?',
      recommended: 'Top P0 safety fix — Delete recycles, Shift+Delete confirms permanent (Recommended)',
      options: [
        'Top P0 safety fix — Delete recycles, Shift+Delete confirms permanent (Recommended)',
        'Add confirmation modal on Delete too (even when recycling)',
        'Follow Windows SSF_NOCONFIRMRECYCLE setting automatically'
      ]
    }
  },
  {
    id: 'ifileoperation-uac-fallback',
    num: 20,
    category: 'file-ops',
    title: 'Real IFileOperation COM Elevation & Shell Fallback',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'L',
    summary: 'FastCopyEngine returns BlockedWholeSourcesForShell and FastDeleteEngine returns FallbackForShell, but NO IFileOperation COM executor exists anywhere — so copying to C:\\Program Files or deleting locked/ACL items simply stops.',
    demoHint: 'Click "Copy Folder to C:\\Program Files" to watch blocked mkdir detection batch the top-level root and hand it whole to IFileOperation with UAC.',
    rustyfiles: {
      whatItDoes: 'Invokes Windows IFileOperation COM engine with SetOwnerWindow(hwnd) (so UAC prompts never open behind the app) whenever mkdir gets AccessDenied, NewItem needs elevation, Recycle/Delete hits locked/cloud/reparse limits, or Explorer fallback is required. Protected by engine_guard if Explorer is absent/stalled.',
      highlights: [
        'Skips nested mkdir/file jobs under blocked root and hands top-level folder whole to IFileOperation (prevents 0x80070002 spam).',
        'Handles New Folder / New Text File elevation inside protected directories cleanly.',
        'Supervises IFileOperation startup with timeout so a hung shell never freezes Status Center.'
      ],
      refs: ['crates/rf-win/src/fileops.rs', 'crates/rf-win/src/fastcopy.rs', 'crates/rf-win/src/engine_guard.rs']
    },
    sharpExplorer: {
      today: 'BlockedDirectoryFallbackPlanner in Core and blocked-root tracking in FastCopyEngine exist and compute BlockedWholeSourcesForShell correctly.',
      missing: [
        'No IFileOperation COM wrapper anywhere in SharpExplorer.Platform.Windows.',
        'BlockedWholeSourcesForShell and FallbackForShell are never executed by MainWindow.',
        'No SetOwnerWindow HWND binding for UAC prompts and no engine_guard timeout when Explorer is absent.'
      ],
      refs: ['src/SharpExplorer.Core/Operations/OperationQueue.cs', 'src/SharpExplorer.Platform.Windows/FastCopyEngine.cs', 'src/SharpExplorer.Platform.Windows/FastDeleteEngine.cs']
    },
    solution: {
      overview: 'Implement ShellFileOperationService in SharpExplorer.Platform.Windows using NativeAOT-safe [GeneratedComInterface] or manual COM vtable wrappers for IFileOperation ({3AD05575-8857-4850-9277-11B85BDB8E09}) and IShellItem. Always run on the dedicated STA Shell lane, call SetOwnerWindow(mainHwnd), set FOFX_ADDUNDORECORD / FOF_ALLOWUNDO where appropriate, and wire BlockedWholeSourcesForShell + FallbackForShell directly.',
      filesToTouch: [
        'src/SharpExplorer.Platform.Windows/ShellFileOperationService.cs (new)',
        'src/SharpExplorer.Platform.Windows/FastCopyEngine.cs',
        'src/SharpExplorer.Platform.Windows/FastDeleteEngine.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Wrap IFileOperation startup in an engine_guard check (verify Shell_TrayWnd exists + timeout) so non-Explorer sessions degrade cleanly.',
        'Always release COM pointers via Marshal.Release / using scopes on the creating STA thread.'
      ],
      verification: 'Unit test BlockedDirectoryFallbackPlanner root deduplication; manually test copying a folder into a read-only/admin-protected folder and confirm UAC prompt appears in front.'
    },
    visualElements: [
      { pin: 1, name: 'Blocked Root Detector', target: 'FastCopyEngine.cs', spec: 'Detects UnauthorizedAccessException on mkdir and suppresses all nested child jobs.' },
      { pin: 2, name: 'Whole-Folder Hand-Off Card', target: 'MainWindow.axaml.cs', spec: 'Status Center updates card badge to "Elevating via Windows Shell (UAC)…" with single cohesive prompt.' },
      { pin: 3, name: 'DIALOG_OWNER Binding', target: 'ShellFileOperationService.cs', spec: 'Passes SharpExplorer top-level HWND so UAC and Windows error dialogs stay centered above the app.' }
    ],
    designQuestion: {
      prompt: 'How should IFileOperation COM bindings be implemented for NativeAOT?',
      recommended: '[GeneratedComInterface] / explicit vtable stubs on dedicated STA (Recommended)',
      options: [
        '[GeneratedComInterface] / explicit vtable stubs on dedicated STA (Recommended)',
        'Use SHFileOperationW fallback for simpler C-struct interop',
        'Spawn PowerShell / elevated helper process instead of in-process COM'
      ]
    }
  },
  {
    id: 'file-in-use-dialog',
    num: 21,
    category: 'file-ops',
    title: 'Actionable "File In Use" Dialog (Restart Manager + CWD Walk)',
    status: 'bug-unwired',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'M',
    summary: 'RestartManagerInspector is now migrated to NativeAOT-safe [LibraryImport] + fixed char buffers — remaining gap: still unwired in SharpExplorer.App with no folder-CWD walk or Close/Force-Close dialog.',
    demoHint: 'Click "Close programs" to watch graceful WM_CLOSE escalate to "Force close", clear the locks, and enable Retry to succeed.',
    rustyfiles: {
      whatItDoes: 'Queries Windows Restart Manager (RmGetList, 4s timeout, per-file fallback if a protected PID breaks the batch) AND scans processes whose current working directory is inside the target folder. Groups multi-process apps into one row and offers Retry, Close programs (WM_CLOSE + 5s wait), Force close (TerminateProcess, protecting system/shell/self), Skip, or Cancel.',
      highlights: [
        'Also invocable on demand from context menu: "Who is locking this?".',
        'Protects Explorer, csrss, lsass, and SharpExplorer itself from Force Close.'
      ],
      refs: ['crates/rf-win/src/lockers.rs', 'crates/rf-app/src/ops.rs']
    },
    sharpExplorer: {
      today: 'RestartManagerInspector.FindLockingProcessesAsync exists with 2s timeout, single-file fallback, and (FIXED) NativeAOT-safe [LibraryImport] + unsafe fixed char buffers.',
      missing: [
        'UNWIRED: Zero callers in SharpExplorer.App; no "File In Use" dialog in AppDialogs.cs.',
        'Files only — misses terminals/shells holding a folder\'s Current Working Directory.',
        'Groups by PID instead of app name; no Close / Force Close execution helpers.'
      ],
      refs: ['src/SharpExplorer.Platform.Windows/RestartManagerInspector.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs']
    },
    solution: {
      overview: 'Migrate RestartManagerInspector to pure [LibraryImport] with unsafe fixed-buffer structs (zero AOT warnings). Add a PEB CWD inspection pass for folders (safe read-only query, gracefully ignoring protected processes). Group results by app name. Build AppDialogs.ShowFileInUseDialogAsync with Retry, Close Programs (WM_CLOSE), Force Close (TerminateProcess with system denylist), and Skip/Cancel, plus a context menu "Who is locking this?" entry.',
      filesToTouch: [
        'src/SharpExplorer.Platform.Windows/RestartManagerInspector.cs',
        'src/SharpExplorer.App/Dialogs/AppDialogs.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Keep strict denylist of critical PIDs (self, explorer.exe, Session 0 system processes).',
        'Wrap RmGetList in a 4s cancellation timeout so the dialog never stalls.'
      ],
      verification: 'Open a temp file exclusively in a child test process, trigger Delete/Rename, confirm dialog names the process, Close unlocks it, and Retry succeeds.'
    },
    visualElements: [
      { pin: 1, name: 'Grouped Locking App List', target: 'AppDialogs.cs', spec: 'One row per app (e.g., "Visual Studio Code · 3 procs") showing PID pills and file/CWD badge.' },
      { pin: 2, name: 'Escalating Close Actions', target: 'AppDialogs.cs', spec: 'Graceful Close (WM_CLOSE, 5s wait) automatically reveals red Force Close button if still locked.' },
      { pin: 3, name: 'Retry / Skip Footer', target: 'AppDialogs.cs', spec: 'Retry re-checks lock state; Skip continues remaining batch items; Cancel aborts cleanly.' }
    ],
    designQuestion: {
      prompt: 'Should Force Close (TerminateProcess) be enabled directly or only after Close fails?',
      recommended: 'Escalate: offer Close first, reveal Force Close if still locked (Recommended)',
      options: [
        'Escalate: offer Close first, reveal Force Close if still locked (Recommended)',
        'Show both Close and Force Close immediately (with confirmation)',
        'Read-only inspector + Retry/Skip only (never kill processes)'
      ]
    }
  },
  {
    id: 'transfer-resilience-status-center',
    num: 22,
    category: 'file-ops',
    title: 'Journal Resume, No-Room Guard, Live Status Center & Engine Fixes',
    status: 'bug-unwired',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'L',
    summary: 'Fresh audit caught 2 critical Status Center bugs: Cancel does NOT abort running copy/move workers, and progress bars never tick live while open! Resume Journal dialog, No-Room preflight, Pause/Resume, and ITaskbarList3 also remain unwired.',
    demoHint: 'Test Pause/Resume, drag the Bandwidth Cap slider, click Run Now on a queued item, trigger a simulated Crash → Resume dialog, or test No-Room preflight.',
    rustyfiles: {
      whatItDoes: 'Full resilient transfer pipeline: CRC32-checked append-only journal with exclusive lock + COPY_FILE_RESTARTABLE (≥2 GiB) + startup Resume prompt; free-space preflight (skipping NTFS-compressed/ReFS clone); live 20 Hz Status Center + floating pace card + ITaskbarList3 taskbar progress; and true NVMe/DRAMless/SATA/USB/HDD thread tuning.',
      highlights: [
        'Floating card with real-time throughput sparkline, speed, ETA, Pause/Resume, Cancel, and inline conflicts.',
        'Speed limit applies globally across all worker threads rather than per-thread.'
      ],
      refs: ['crates/rf-win/src/fastcopy.rs', 'crates/rf-win/src/journal.rs', 'crates/rf-app/src/status_center.rs', 'crates/rf-app/src/transfer_view.rs', 'crates/rf-win/src/taskbar_progress.rs']
    },
    sharpExplorer: {
      today: 'FastCopyEngine does .rfpart atomic replace, WSL Zone.Identifier cleanup, writes .jrn files, and (FIXED) uses SharedRateLimiter across threads; VerifyFilesQuick checks tail bytes on 64–192 KiB files; StartTransferAsync uses Win32DriveProvider.DetectDiskKind; StatusCenterPanel renders queued/running/done cards with Run now, Cancel, and Undo.',
      missing: [
        'BUG: Status Center Cancel button calls _queue.Cancel(opId) but NEVER cancels StartTransferAsync\'s local CancellationTokenSource — running copies/moves continue to completion!',
        'BUG: StartTransferAsync updates tracked.BytesDone off-thread without posting RenderStatusCenter() ticks — progress bars stay frozen while open!',
        'UNWIRED: AppDialogs.ShowResumeJournalDialogAsync has ZERO callers; no resume executor skips CompletedSources; PID-only check risks PID reuse.',
        'No free-space / No-Room preflight dialog.',
        'Status Center has no Pause/Resume button, no throughput sparkline, no speed/ETA readout, and no ITaskbarList3 taskbar progress.'
      ],
      refs: ['src/SharpExplorer.Platform.Windows/FastCopyEngine.cs', 'src/SharpExplorer.Core/Operations/TransferEngine.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Fix both TransferEngine bugs immediately (shared token-bucket rate limiter + proper mid/tail offsets for VerifyFilesQuick). Add exclusive journal lock + startup FindInterrupted → ShowResumeJournalDialogAsync → resume skipping CompletedSources. Add No-Room preflight (Retry/Anyway/Cancel). Wire a 50ms DispatcherTimer ticking ONLY while OperationQueue.WantsTick is true, add Pause/Resume button + SVG/Skia pace sparkline, and integrate ITaskbarList3 on Windows.',
      filesToTouch: [
        'src/SharpExplorer.Core/Operations/TransferEngine.cs',
        'src/SharpExplorer.Platform.Windows/FastCopyEngine.cs',
        'src/SharpExplorer.Platform.Windows/Win32NetworkAndDrives.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Stop the 50ms Status Center timer whenever WantsTick is false (0% idle CPU).',
        'Keep CopyFileExW(COPY_FILE_RESTARTABLE) disabled on SMB/network paths where chunking degrades speed.'
      ],
      verification: 'Unit test shared token-bucket limiter across 8 threads, VerifyFilesQuick on 100 KiB files with flipped tail byte, and No-Room preflight.'
    },
    visualElements: [
      { pin: 1, name: 'Pause / Resume & Bandwidth Cap', target: 'MainWindow.axaml', spec: 'Play/Pause toggle on active transfer card + optional MB/s throttle selector.' },
      { pin: 2, name: 'Live Throughput Sparkline', target: 'MainWindow.axaml', spec: 'Smooth 20 Hz rolling SVG/Skia pace graph showing current MB/s and remaining ETA.' },
      { pin: 3, name: 'Resume Journal Startup Prompt', target: 'AppDialogs.cs', spec: 'Wired on launch when locked=false unfinished .jrn files exist (Resume / Discard / Later).' },
      { pin: 4, name: 'Taskbar Progress Bar', target: 'Win32NetworkAndDrives.cs', spec: 'ITaskbarList3 mirrors Normal/Paused/Error/Indeterminate progress on SharpExplorer taskbar icon.' }
    ],
    designQuestion: {
      prompt: 'Should transfers show a compact bottom strip/popover only, or also an optional floating transfer card?',
      recommended: 'Status Center popover + compact status-bar progress strip (Recommended)',
      options: [
        'Status Center popover + compact status-bar progress strip (Recommended)',
        'Add detachable floating transfer card (TeraCopy-style)',
        'Expand Status Center into a persistent bottom dock when active'
      ]
    }
  },
  {
    id: 'enhanced-conflict-dialog',
    num: 23,
    category: 'file-ops',
    title: '2-Step Conflict Dialog with Timestamps, Bulk Apply & Copy As',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'S',
    summary: 'SharpExplorer\'s conflict dialog shows raw byte sizes and per-item Skip/Replace/Keep Both only — missing "Apply to all", modification timestamps with Newer badges, and inline Copy As rename (ConflictChoice.Rename exists unused in Core).',
    demoHint: 'Test "Apply to all" quick buttons, inspect Newer/Older timestamp comparisons, or choose "Copy as…" to type a custom filename inline.',
    rustyfiles: {
      whatItDoes: 'Two-step Win11-style conflict dialog: quick bulk choice (Replace all / Skip all / Keep both) OR expandable unified list (up to 200 items) displaying both file sizes, modified dates, "Newer" indicators, and custom "Copy as…" (Resolve::As) names. Also answerable inline on the status bar strip.',
      highlights: [
        'Folders auto-merge transparently without spamming folder conflict dialogs.',
        'Cancelling the job while the conflict dialog is open cleanly unblocks the waiting worker.'
      ],
      refs: ['crates/rf-app/src/conflict_dialog.rs', 'crates/rf-win/src/fastcopy.rs']
    },
    sharpExplorer: {
      today: 'AppDialogs.ShowConflictDialogAsync presents a single-list dialog with Skip / Replace / Keep Both combo boxes and raw byte sizes.',
      missing: [
        'No "Apply to all" buttons (Skip All / Replace All / Keep Both All).',
        'No source vs destination timestamps or "Newer" / "Same size" comparison hints.',
        'ConflictChoice.Rename exists in Core but is not exposed in the dialog UI.',
        'No thumbnail/icon preview or inline conflict strip inside Status Center.'
      ],
      refs: ['src/SharpExplorer.App/Dialogs/AppDialogs.cs', 'src/SharpExplorer.Core/Operations/TransferEngine.cs']
    },
    solution: {
      overview: 'Enhance ShowConflictDialogAsync with a top bulk-action strip (Skip All / Replace All / Keep Both / Replace Older Only), human-formatted sizes + relative/absolute modified dates highlighting the newer file in green, and an inline TextBox activated whenever a row selects ConflictChoice.Rename ("Copy as…") with live collision validation.',
      filesToTouch: [
        'src/SharpExplorer.Core/Operations/TransferEngine.cs',
        'src/SharpExplorer.App/Dialogs/AppDialogs.cs',
        'src/SharpExplorer.Platform.Windows/FastCopyEngine.cs'
      ],
      guardrails: [
        'Validate custom "Copy as…" names for illegal Windows chars and reserved names before enabling OK.',
        'Propagate CancellationToken cleanly so closing the window never leaks a blocked worker thread.'
      ],
      verification: 'Trigger multi-file conflicts with newer/older timestamps; verify "Replace Older Only" and inline "Copy as…" execute accurately.'
    },
    visualElements: [
      { pin: 1, name: 'Bulk Decision Strip', target: 'AppDialogs.cs', spec: 'One-click pills: Replace All, Skip All, Keep Both, and Smart (Newer Only).' },
      { pin: 2, name: 'Side-by-Side Meta Diff', target: 'AppDialogs.cs', spec: 'Shows formatted size + modified timestamp with green "Newer" badge on the fresher file.' },
      { pin: 3, name: 'Inline Copy-As Input', target: 'AppDialogs.cs', spec: 'Reveals an editable target filename field when a row selects "Copy as…".' }
    ],
    designQuestion: {
      prompt: 'Should SharpExplorer include a "Smart: Replace Older Files Only" bulk button?',
      recommended: 'Yes — Replace Older / Skip Newer is super practical (Recommended)',
      options: [
        'Yes — Replace Older / Skip Newer is super practical (Recommended)',
        'Stick to Replace All / Skip All / Keep Both only',
        'Also add inline side-by-side image thumbnail preview inside conflict rows'
      ]
    }
  },
  {
    id: 'inline-rename-multi-flatten-redo',
    num: 24,
    category: 'file-ops',
    title: 'Inline F2 Rename, Multi-Rename, Bulk Scope, Duplicate, Flatten & Redo',
    status: 'bug-unwired',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'M',
    summary: 'Slow double-click inline rename and Ctrl+Y Redo are shipped, but fresh audit caught a Undo bug: PerformUndo calls Move for ALL action kinds (breaking Copy undo!). F2 inline edit, Multi-Rename, Bulk Undo, Duplicate, and Flatten remain.',
    demoHint: 'Select rows and edit the inline box to mirror text live across all selected filenames with {n:02} / {today} tokens — try changing an extension to see the warning!',
    rustyfiles: {
      whatItDoes: 'F2 edits inline right on the row/tile (auto-selecting stem, preserving hidden extensions incl. .lnk, RTL bidi safe, warning on extension change, optional invalid-char cleanup, blocking still_arriving items). With multiple items selected, opt-in Inline Multi-Rename mirrors edits live with token insertion. Also includes Duplicate (Ctrl+Alt+D), Folder Flatten, and Ctrl+Y Redo.',
      highlights: [
        'Two-phase temp-name swap with rollback avoids A→B / B→A collisions in both Bulk and Multi-Rename.',
        'Bulk Rename respects selected subset when ≥2 items are selected.'
      ],
      refs: ['crates/rf-app/src/multi_rename.rs', 'crates/rf-app/src/bulk_rename.rs', 'crates/rf-app/src/undo.rs', 'crates/rf-app/src/ops.rs']
    },
    sharpExplorer: {
      today: 'InlineEditBox works for New Folder / New Text File AND (SHIPPED) slow double-click inline rename on both primary and secondary panes across Details/List/Grid (Win32 double-click timing, case-only NTFS rename via temp sibling, UndoStack, Pins/Tags follow). BulkRenameDialog + two-phase BulkRenameExecutor scope to active pane & multi-selection (>= 2). UndoStack (depth 50) supports Ctrl+Z Undo and Ctrl+Y Redo.',
      missing: [
        'BUG: PerformUndo unconditionally calls File.Move/Directory.Move for ALL UndoActionKinds — undoing a Copy fails silently instead of deleting the copied destination, and Bulk Rename / Recycle / New Item never push onto UndoStack!',
        'F2 and Context Menu → Rename still open a modal PromptRenameAsync dialog instead of InlineEditBox!',
        'No Inline Multi-Rename live mirroring across selected items.',
        'Missing guards: WarnExtensionChange, FixNameCharacters, hidden-extension (.lnk) preservation, and still_arriving rename block.',
        'No Duplicate (Ctrl+Alt+D) or Folder Flatten action.'
      ],
      refs: ['src/SharpExplorer.App/Views/MainWindow.axaml.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs', 'src/SharpExplorer.Core/Rename/RenameEngine.cs', 'src/SharpExplorer.Core/Operations/TransferEngine.cs']
    },
    solution: {
      overview: 'Route F2 / context Rename through the existing InlineEditBox (auto-selecting filename stem before last dot, guarding FocusLost vs context-menu, calling FixNameCharacters/WarnExtensionChange). Add live mirrored preview when ≥2 items are selected in Inline Multi-Rename mode. Scope BulkRename to selected items when count ≥2. Add DuplicateSelectedAsync, FlattenFolderAsync (with Undo), and wire Ctrl+Y to UndoStack.PopRedo.',
      filesToTouch: [
        'src/SharpExplorer.Core/Rename/RenameEngine.cs',
        'src/SharpExplorer.App/Controls/FileCanvas.cs',
        'src/SharpExplorer.App/Dialogs/AppDialogs.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Block renaming items whose pending transfer state is Arriving (1s coarse FS timestamp slack).',
        'Execute actual Undo/Redo disk moves through OperationQueue so conflicts and cancellation stay safe.'
      ],
      verification: 'Unit test FixNameCharacters, extension-change detector, and Undo/Redo execution stack; verify F2 inline edit in Details AND Grid views.'
    },
    visualElements: [
      { pin: 1, name: 'Row/Tile Inline Editor', target: 'FileCanvas.cs', spec: 'Bordered TextBox positioned precisely over item name with stem pre-selected and RTL bidi isolate.' },
      { pin: 2, name: 'Multi-Rename Token Bar', target: 'MainWindow.axaml.cs', spec: 'Floating mini-bar offering {n:02}, {today}, {created} chips while all selected rows update live.' },
      { pin: 3, name: 'Extension Change Warning', target: 'AppDialogs.cs', spec: 'Compact inline confirmation when changing a file extension (e.g., .txt → .exe).' }
    ],
    designQuestion: {
      prompt: 'When ≥2 items are selected and you press F2, what should happen?',
      recommended: 'Inline Multi-Rename (with button to open full Bulk Rename dialog) (Recommended)',
      options: [
        'Inline Multi-Rename (with button to open full Bulk Rename dialog) (Recommended)',
        'Open the full Bulk Rename modal directly on multi-select F2',
        'Rename focused item only'
      ]
    }
  },
  {
    id: 'file-shelf',
    num: 25,
    category: 'file-ops',
    title: 'File Shelf (Persistent Drop Basket)',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P2',
    effort: 'M',
    summary: 'SharpExplorer has no temporary staging basket to gather files across multiple folders before copying or moving them all in one shot.',
    demoHint: 'Switch between Folder A / B / C, click "+ Shelf" to stage files, then Copy All or Move All into Folder D.',
    rustyfiles: {
      whatItDoes: 'Persistent Shelf / drop-stack drawer (Ctrl+Shift+S or context menu) allowing users to collect items from disparate directories, automatically pruning deleted items off-thread, and executing Copy all, Move all, or Reveal in one click.',
      highlights: [
        'Accepts drag-and-drop directly from FileCanvas or external apps.',
        'Remains visible across tab and folder navigation.'
      ],
      refs: ['crates/rf-app/src/shelf_view.rs', 'crates/rf-core/src/shelf.rs']
    },
    sharpExplorer: {
      today: 'Not implemented (no shelf store or drop-stack panel).',
      missing: [
        'No FileShelfStore in SharpExplorer.Core.',
        'No Shelf drawer/floating pill in MainWindow (Ctrl+Shift+S).',
        'No Copy All Here / Move All Here batch actions.'
      ],
      refs: ['src/SharpExplorer.App/Views/MainWindow.axaml']
    },
    solution: {
      overview: 'Create FileShelfStore in Core (ordered unique path list, JSON persisted optional, duplicate guard). Add a compact collapsible bottom-left Shelf Drawer in MainWindow accepting Avalonia DragDrop.DropEvent, auto-pruning missing files off-thread, and dispatching Copy/Move all to the active tab via StartTransferAsync.',
      filesToTouch: [
        'src/SharpExplorer.Core/Operations/FileShelfStore.cs (new)',
        'src/SharpExplorer.App/Views/MainWindow.axaml',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Check File.Exists/Directory.Exists off the UI thread when pruning stale entries.',
        'Disable Shelf actions cleanly if active pane is read-only or virtual.'
      ],
      verification: 'Stage items across 3 folders, remove one externally, confirm auto-prune, and verify Move All Here executes through the serial queue.'
    },
    visualElements: [
      { pin: 1, name: 'Source Folder Mini-Switcher', target: 'MainWindow.axaml.cs', spec: 'User navigates across folders/tabs freely while the Shelf stays docked.' },
      { pin: 2, name: 'Staged Basket List', target: 'MainWindow.axaml', spec: 'Compact card list with file icons, parent folder hints, individual × remove, and Clear.' },
      { pin: 3, name: 'Copy / Move All Footer', target: 'MainWindow.axaml', spec: 'One-click buttons sending all staged items to the currently open folder via Status Center.' }
    ],
    designQuestion: {
      prompt: 'Where should the File Shelf appear?',
      recommended: 'Collapsible corner drawer triggered by Ctrl+Shift+S or dragging (Recommended)',
      options: [
        'Collapsible corner drawer triggered by Ctrl+Shift+S or dragging (Recommended)',
        'Docked section inside the left sidebar',
        'Skip — dual pane + clipboard covers my workflow'
      ]
    }
  },
  {
    id: 'native-context-menu-sta',
    num: 26,
    category: 'shell-interop',
    title: 'Fluent & Classic Explorer Context Menu + Working STA Message Pump',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'XL',
    summary: 'FIXED: StaDispatcher now calls OleInitialize/OleUninitialize, runs a Win32 MsgWaitForMultipleObjectsEx/PeekMessageW pump, and enforces timeouts on all 5 STA lanes — remaining gaps: native IContextMenu, Send To, and Win11 packaged verbs.',
    demoHint: 'Toggle Fluent vs Classic menu, expand Open With / Send To, or click "Simulate 3s Hung Shell Extension" to see rf-menu-sta leak-and-replace recovery.',
    rustyfiles: {
      whatItDoes: 'Two-tier menus on dedicated OLE STA threads: an instant Win11 Fluent menu (top quick-action icon row, lazy Open With / New / Send To OLE IDropTarget / Win11 packaged verbs, 120ms extension cap) and Shift+right-click Classic IContextMenu / DEFCONTEXTMENU. If a buggy shell extension hangs >3s, the menu STA thread is leaked and replaced automatically.',
      highlights: [
        'Multi-folder DEFCONTEXTMENU preserves first item\'s IQueryAssociations for search/tag results.',
        'Intercepts Rename, NewFolder, and OpenLocation so they stay inside the app.',
        'Send To invokes targets via real OLE IDropTarget (supports scripts, shortcuts, compressed folders).'
      ],
      refs: ['crates/rf-app/src/ctx_menu.rs', 'crates/rf-app/src/fluent_menu.rs', 'crates/rf-win/src/ctxmenu.rs', 'crates/rf-win/src/sendto.rs', 'crates/rf-win/src/sta.rs']
    },
    sharpExplorer: {
      today: 'StaDispatcher creates 5 OLE STA threads with urgent/normal queues. FIXED: StaDispatcher calls OleInitialize/OleUninitialize, pumps Win32 messages via MsgWaitForMultipleObjectsEx + PeekMessageW/DispatchMessageW, and enforces timeouts on all 5 lanes (leaking & replacing hung Menu threads after 3s). MainWindow uses custom Avalonia ContextMenu exclusively.',
      missing: [
        'No IContextMenu / IContextMenu2 / IContextMenu3 / DEFCONTEXTMENU native shell menu integration.',
        'No Send To enumeration (FOLDERID_SendTo) or OLE IDropTarget invocation.',
        'No Win11 quick-action icon strip or packaged AppX verb discovery.'
      ],
      refs: ['src/SharpExplorer.Platform.Windows/StaDispatcher.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Build on the fixed OLE/Win32-pumping StaDispatcher by adding NativeContextMenuService querying IContextMenu via SHCreateDefaultContextMenu / IShellFolder.GetUIObjectOf on the replaceable Menu lane. Pair with a styled Fluent ContextMenu top icon row + lazy "Show more options" Classic popup.',
      filesToTouch: [
        'src/SharpExplorer.Platform.Windows/StaDispatcher.cs',
        'src/SharpExplorer.Platform.Windows/NativeContextMenuService.cs (new)',
        'src/SharpExplorer.Platform.Windows/SendToService.cs (new)',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Never wait on the UI thread for slow shell extensions (>120ms); show core actions immediately with "Loading extensions…" placeholder.',
        'Leak hung Menu STA threads safely after 3s and spawn a replacement lane instead of aborting or crashing the process.'
      ],
      verification: 'Verify 7-Zip/Git/VS Code shell extensions appear in "Show more options" and invoke properly; test simulated 4s stall triggers MenuReplacementCount++ without UI freeze.'
    },
    visualElements: [
      { pin: 1, name: 'Quick Action Icon Bar', target: 'MainWindow.axaml.cs', spec: 'Win11-style top icon strip: Cut, Copy, Rename, Share, Delete with tooltip labels.' },
      { pin: 2, name: 'Lazy Shell Submenus', target: 'SendToService.cs', spec: 'Open With, Send To, and Win11 packaged verbs populated off-thread on hover/expand.' },
      { pin: 3, name: 'Classic IContextMenu Bridge', target: 'NativeContextMenuService.cs', spec: '"Show more options" (or Shift+right-click) invokes native Win32 TrackPopupMenuEx on replaceable Menu STA.' },
      { pin: 4, name: 'Stuck-Thread Recovery Badge', target: 'StaDispatcher.cs', spec: 'Tracks MenuReplacementCount when a shell extension exceeds 3s timeout.' }
    ],
    designQuestion: {
      prompt: 'Which context menu should right-click open by default?',
      recommended: 'Fast Fluent SharpExplorer menu + "Show more options" (Shift+RC for Classic) (Recommended)',
      options: [
        'Fast Fluent SharpExplorer menu + "Show more options" (Shift+RC for Classic) (Recommended)',
        'Always open native Windows Classic IContextMenu directly',
        'Pure custom Avalonia menu + Send To only (skip third-party shell extensions)'
      ]
    }
  },
  {
    id: 'right-drag-deferred-dnd',
    num: 27,
    category: 'shell-interop',
    title: 'Right-Drag Drop Menu, PlainDrag Mode & Deferred Archive Drag-Out',
    status: 'fixed-recent',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'L',
    summary: 'SHIPPED: Full left- and right-mouse drag-and-drop with bolded right-drag drop context menu, NativeAOT IShellLinkW .lnk creation, PlainDrag Settings UI, same-folder auto-duplication, and Canvas/Dual-Pane/Sidebar/Tab (600ms hover)/Breadcrumb drop targets! Only advanced archive virtual-stream drag-out & relative PIDL binding remain deferred.',
    demoHint: 'Choose Left vs Right Drag, Same-Volume vs Cross-Volume vs Archive Source, and click "Drop Here" to preview the exact behavior and bolded default.',
    rustyfiles: {
      whatItDoes: 'Supports Right-Drag menu (Copy here / Move here / Create shortcut here / Cancel, waiting 1 frame post-drop so AttachThreadInput doesn\'t dismiss it), PlainDrag override, fast same-folder SHCreateDataObject PIDL binding, and Deferred Archive Drag-Out (IDataObject extracts on GetData only when target accepts drop).',
      highlights: [
        'Same-volume left drag moves, cross-volume copies, bounded strictly by source allowed mask.',
        'SharpExplorer PLAN.md explicitly refines rustyfiles by bolding the default option in the right-drag menu.'
      ],
      refs: ['crates/rf-win/src/dnd.rs', 'crates/rf-app/src/ops.rs', 'crates/rf-app/src/folder_view.rs']
    },
    sharpExplorer: {
      today: 'SHIPPED: Left & right-mouse drag initiation (FileCanvas), Win32 GetAsyncKeyState + SM_SWAPBUTTON physical button tracking, 1-frame-delayed right-drag drop context menu with bolded default (Copy here / Move here / Create shortcuts here / Cancel) returning DragDropEffects.None so external Explorer never prematurely deletes sources, NativeAOT-safe IShellLinkW .lnk shortcut creation on StaLane.Shell (with OleInitialize/OleUninitialize), PlainDragMode Settings UI (OS default / Always move / Always copy), same-folder copy auto-duplication (files & dotted dirs), drop targets on Canvas, Dual Pane, Sidebar, Tabs (600ms hover switch), and Breadcrumbs, live action pill badge + border highlight + edge auto-scroll, reserved device-name sanitization, and SysDragImage sweep.',
      missing: [
        'Deferred archive drag-out (CFSTR_FILEDESCRIPTORW / CFSTR_FILECONTENTS virtual stream extracted only on GetData) is still pending.',
        'Fast same-folder relative PIDL SHCreateDataObject binding for 20k+ item mixed external drags is still pending.'
      ],
      refs: ['src/SharpExplorer.Platform.Windows/StaDispatcher.cs', 'src/SharpExplorer.App/Controls/FileCanvas.cs']
    },
    solution: {
      overview: 'Fix ResolveLeftDragDefault to honor PlainDragMode (OsDefault / AlwaysMove / AlwaysCopy) and volume comparison. Detect right-button drag in FileCanvas.OnPointerPressed → show BuildRightDragMenu (with default action bolded!) after drop via Dispatcher.UIThread.Post(..., Background). Add shortcut (.lnk) creation via IShellLinkW on STA. Implement a lightweight DeferredDrop IDataObject wrapper for archive drag-out.',
      filesToTouch: [
        'src/SharpExplorer.Platform.Windows/StaDispatcher.cs',
        'src/SharpExplorer.Platform.Windows/ShellDragDropService.cs (new)',
        'src/SharpExplorer.App/Controls/FileCanvas.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Open the right-drag context menu 1 frame after drop completes so OS capture release does not immediately dismiss it.',
        'Sanitize virtual filenames for Windows reserved device names (CON, PRN, AUX, NUL, COM1-9, LPT1-9).'
      ],
      verification: 'Unit test ResolveLeftDragDefault for all PlainDragMode + volume combinations; manually test right-drag menu and cross-volume left-drag.'
    },
    visualElements: [
      { pin: 1, name: 'Right-Drag Drop Menu', target: 'MainWindow.axaml.cs', spec: 'Copy here, Move here (if allowed), Create shortcut here (non-remote), Cancel — default item BOLDED.' },
      { pin: 2, name: 'Volume-Aware Drag Badge', target: 'FileCanvas.cs', spec: 'Shows live "+ Copy", "→ Move", or "↗ Shortcut" cue matching resolved PlainDragMode + modifiers.' },
      { pin: 3, name: 'Deferred Archive Extraction Bar', target: 'ShellDragDropService.cs', spec: 'Starts OS drag instantly; extracts archive bytes only once drop target calls GetData(CF_HDROP).' }
    ],
    designQuestion: {
      prompt: 'What should left-drag without modifier keys do by default?',
      recommended: 'OS default (Move same-volume, Copy cross-volume) + setting override (Recommended)',
      options: [
        'OS default (Move same-volume, Copy cross-volume) + setting override (Recommended)',
        'Always Copy (safer against accidental drags)',
        'Always Move'
      ]
    }
  },
  {
    id: 'ole-clipboard-virtual-files',
    num: 28,
    category: 'shell-interop',
    title: 'Real OLE File Clipboard (CF_HDROP), Virtual Files & Paste Image/Text',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'L',
    summary: 'CRITICAL INTEROP GAP: SharpExplorer Copy/Cut/Paste uses a private in-memory _clipboard tuple — Ctrl+C in SharpExplorer CANNOT be pasted into Windows Explorer (or vice versa), and Outlook/RDP virtual files & image/text pasting do not exist.',
    demoHint: 'Switch between 3 real-world scenarios: CF_HDROP + CIDA Explorer Paste, Outlook Virtual File IStream, and Paste Screenshot (PNG/JPG/WebP) with inline rename.',
    rustyfiles: {
      whatItDoes: 'Writes full Explorer-compatible OLE clipboard formats (CF_HDROP, Preferred DropEffect, FileNameW, Shell IDList Array CIDA for "Paste shortcut"), reads virtual files (FileGroupDescriptorW + FileContents IStream for Outlook/RDP/zip views), and pastes plain text as .txt or DIB/PNG images (fixing 32-bit all-zero alpha) as .png/.jpg/.webp with inline rename.',
      highlights: [
        'Retries locked clipboard opens (10 × 15ms) cleanly.',
        'Text-before-image priority prevents Office Excel/Word copies from turning into screenshots.',
        'Virtual file extraction sanitizes zip-slip & reserved device names and writes via .rfpart atomic replace.'
      ],
      refs: ['crates/rf-win/src/clipboard.rs', 'crates/rf-win/src/vfiles.rs', 'crates/rf-app/src/ops.rs']
    },
    sharpExplorer: {
      today: 'MainWindow._clipboard is an app-private (List<string> Paths, bool IsCut)? tuple; only "Copy Full Path" touches Avalonia IClipboard.',
      missing: [
        'Zero OS clipboard file interoperability (CF_HDROP / Preferred DropEffect / Shell IDList Array).',
        'No virtual files reader (FileGroupDescriptorW + FileContents IStream).',
        'No Paste Clipboard Text as .txt or Paste Image (PNG/DIB) as .png/.jpg/.webp.'
      ],
      refs: ['src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Build OleClipboardService on the dedicated Clipboard STA thread using [LibraryImport] OpenClipboard (10 × 15ms retry), SetClipboardData for CF_HDROP + Preferred DropEffect (DROPEFFECT_COPY/MOVE) + FileNameW + optional CIDA. Implement ReadClipboardContent returning Files | VirtualFiles (IStream with Seek(0) + zip-slip guard) | Text | Image (32-bit zero-alpha fix). Route Ctrl+C/X/V through OleClipboardService and open InlineEditBox after pasting text/image.',
      filesToTouch: [
        'src/SharpExplorer.Platform.Windows/OleClipboardService.cs (new)',
        'src/SharpExplorer.Platform.Windows/VirtualFilesReader.cs (new)',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Always check CF_HDROP first, then FileGroupDescriptorW, then CF_UNICODETEXT (before image!), then PNG/CF_DIBV5.',
        'Refuse TYMED_ISTORAGE cleanly with an explanatory notice instead of crashing.'
      ],
      verification: 'Copy in Explorer → Paste in SharpExplorer (and vice versa); Cut in SharpExplorer → verify Paste Shortcut & DropEffect; paste screenshot → confirm inline rename opens.'
    },
    visualElements: [
      { pin: 1, name: 'Clipboard Format Inspector', target: 'OleClipboardService.cs', spec: 'Emits CF_HDROP, Preferred DropEffect, FileNameW, and Shell IDList Array (CIDA).' },
      { pin: 2, name: 'Virtual File Stream Progress', target: 'VirtualFilesReader.cs', spec: 'Streams Outlook/RDP IStream entries via .rfpart atomic replace into Status Center.' },
      { pin: 3, name: 'Paste Image Format Option', target: 'AppDialogs.cs', spec: 'Settings toggle: PNG (default), JPEG (white-flattened alpha), or lossless WebP.' }
    ],
    designQuestion: {
      prompt: 'When pasting an image from the clipboard into a folder, which format should be default?',
      recommended: 'PNG with immediate inline rename (Recommended)',
      options: [
        'PNG with immediate inline rename (Recommended)',
        'Lossless WebP for smaller files',
        'Ask format on paste with optional "Remember choice"'
      ]
    }
  },
  {
    id: 'rich-properties-acl-sigs',
    num: 29,
    category: 'shell-interop',
    title: '9-Tab In-App Properties Window (ACL Security, Signatures & Hashes)',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'L',
    summary: 'SharpExplorer opens the Windows SHObjectProperties dialog directly on the UI thread (with a minimal fallback showing 7 basic rows) and has no Security/ACL editor, Authenticode Digital Signatures, Shortcut editor, MOTW Unblock, or embedded Hashes with verify.',
    demoHint: 'Click through the Properties tabs: General (toggle MOTW Unblock), Security (ACL permissions), Digital Signatures, and Hashes (paste to verify!).',
    rustyfiles: {
      whatItDoes: 'Dedicated 9-tab in-app Properties window (all I/O off-UI, deduplicated per item set, remembers size): General (recursive attrs, Compress/Encrypt, MOTW Unblock), Shortcut (.lnk), Compatibility, Security (ACL & owner), Details, Digital Signatures (Authenticode), Sharing, Customize (folder icon), and Hashes (MD5/SHA-1/256/384/512/CRC32 + copy + paste-to-compare).',
      highlights: [
        'Includes one-click link to fall back to Windows native Properties sheet anytime.',
        'Shows drive capacity/filesystem details when opened on a drive root.'
      ],
      refs: ['crates/rf-app/src/properties_view.rs', 'crates/rf-win/src/props.rs', 'crates/rf-win/src/security.rs', 'crates/rf-win/src/signature.rs', 'crates/rf-app/src/hash_panel.rs']
    },
    sharpExplorer: {
      today: 'Win32ShellLauncher.ShowProperties calls SHObjectProperties directly on caller thread; AppDialogs.ShowPropertiesDialogAsync is a minimal fallback; ShowChecksumsDialogAsync computes 4 hashes without copy/verify.',
      missing: [
        'SHObjectProperties is not dispatched onto the Shell STA thread.',
        'No Security / Windows ACL editor or Authenticode Digital Signatures tab.',
        'No .lnk Shortcut editor, Compatibility flags, Sharing, Folder Icon Customize, or MOTW "Unblock" toggle.',
        'ShowChecksumsDialogAsync lacks SHA-384/SHA-512, per-row Copy button, and Paste-to-Verify box.'
      ],
      refs: ['src/SharpExplorer.Platform.Windows/Win32NetworkAndDrives.cs', 'src/SharpExplorer.App/Dialogs/AppDialogs.cs', 'src/SharpExplorer.Core/Utilities/ExplorerUtilities.cs']
    },
    solution: {
      overview: 'Dispatch SHObjectProperties onto StaLane.Shell immediately. Build a clean PropertiesWindow in SharpExplorer.App starting with 4 high-value tabs (General w/ MOTW Unblock + recursive attrs, Security ACL viewer/editor via FileSecurity, Digital Signatures via WinVerifyTrust/X509Certificate2, and Hashes w/ SHA-384/512 + Copy + Compare), then layer Shortcut/Details/Customize tabs incrementally.',
      filesToTouch: [
        'src/SharpExplorer.Platform.Windows/Win32NetworkAndDrives.cs',
        'src/SharpExplorer.Core/Utilities/ExplorerUtilities.cs',
        'src/SharpExplorer.App/Dialogs/PropertiesWindow.cs (new)'
      ],
      guardrails: [
        'Upgrade CRC32 in ExplorerUtilities from bit-by-bit to a 256-entry lookup table (10× faster).',
        'Run hashing, certificate verification, and recursive attribute changes strictly off-thread with CancellationToken.'
      ],
      verification: 'Verify MOTW Unblock removes :Zone.Identifier on a downloaded test file; verify Hashes paste-to-verify turns green on match and red on 1-char flip.'
    },
    visualElements: [
      { pin: 1, name: '9-Tab Strip + Native Link', target: 'PropertiesWindow.cs', spec: 'Compact tab header with footer link to open classic Windows SHObjectProperties anytime.' },
      { pin: 2, name: 'MOTW Unblock & Attrs', target: 'PropertiesWindow.cs', spec: 'Checkbox deleting :Zone.Identifier sidecar + Read-only/Hidden/Compress recursive toggles.' },
      { pin: 3, name: 'Security ACL Matrix', target: 'PropertiesWindow.cs', spec: 'User/Group list with Read/Write/Modify/Full Control allow/deny grid.' },
      { pin: 4, name: 'Hash Copy & Verify Box', target: 'PropertiesWindow.cs', spec: 'MD5/SHA-1/256/384/512/CRC32 rows with copy icon and paste-to-compare live green/red badge.' }
    ],
    designQuestion: {
      prompt: 'Should Alt+Enter open SharpExplorer\'s in-app Properties window or Windows\' native sheet?',
      recommended: 'In-app Properties window (with "Windows Properties…" button) (Recommended)',
      options: [
        'In-app Properties window (with "Windows Properties…" button) (Recommended)',
        'Keep native Windows SHObjectProperties (moved onto STA thread)',
        'Start by upgrading Checksums dialog with Copy + Verify + SHA-512 first'
      ]
    }
  },
  {
    id: 'open-with-rules-share',
    num: 30,
    category: 'shell-interop',
    title: 'Open With (SHAssocEnumHandlers), Open Rules & Share Sheet',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'M',
    summary: 'SharpExplorer can only launch a file\'s single OS default app; there is no Open With submenu, no app-local per-extension Open Rules override, and no Windows Share Sheet.',
    demoHint: 'Edit the app-local Open Rules order for .md / .png, test double-click launch priority, or trigger the Windows Share Sheet preview.',
    rustyfiles: {
      whatItDoes: 'Queries SHAssocEnumHandlers off-thread (never blocked behind shell extensions) for a fast Open With submenu; adds Settings → File types app-local Open Rules (first program handles double-click without altering Windows registry!); and invokes WinRT IDataTransferManagerInterop Share Sheet.',
      highlights: [
        'Deduplicates Open With handlers and supports unplated packaged AppX logos.',
        'Multi-file open batches default-handler items through a single verb call.'
      ],
      refs: ['crates/rf-win/src/openwith.rs', 'crates/rf-win/src/openrules.rs', 'crates/rf-app/src/open_rules_page.rs', 'crates/rf-win/src/share.rs']
    },
    sharpExplorer: {
      today: 'Win32ShellLauncher.OpenWithDefault calls Process.Start with UseShellExecute = true.',
      missing: [
        'No Open With submenu listing registered handlers for the selected extension.',
        'No app-local per-extension Open Rules configuration.',
        'No Windows Share Sheet integration (IDataTransferManagerInterop).'
      ],
      refs: ['src/SharpExplorer.Platform.Windows/Win32NetworkAndDrives.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Add OpenWithService in Platform.Windows wrapping SHAssocEnumHandlers on a background thread (invoking selected handler via IAssocHandler.Invoke on STA). Add OpenRules dictionary (ext → ordered List<string> appPaths) in AppSettings checked before OpenWithDefault. Add ShareSheetService using WinRT IDataTransferManagerInterop.ShowShareUIForWindow.',
      filesToTouch: [
        'src/SharpExplorer.Platform.Windows/OpenWithService.cs (new)',
        'src/SharpExplorer.Platform.Windows/ShareSheetService.cs (new)',
        'src/SharpExplorer.Core/Settings/AppSettings.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Cache Open With handler lists per extension with TTL so hovering the submenu is instant.',
        'If an Open Rule executable no longer exists, gracefully fall back to the Windows default app.'
      ],
      verification: 'Verify Open With lists installed editors for .txt/.png; test Open Rule override launches #1 program on double-click without altering HKCU file associations.'
    },
    visualElements: [
      { pin: 1, name: 'Per-Extension Rule Editor', target: 'AppDialogs.cs', spec: 'Map extensions (e.g., .md → VS Code, Typora) purely inside SharpExplorer without registry changes.' },
      { pin: 2, name: 'Open With Submenu', target: 'MainWindow.axaml.cs', spec: 'Shows Open Rules at top, then SHAssocEnumHandlers recommended apps + "Choose another app…".' },
      { pin: 3, name: 'Windows Share Sheet Trigger', target: 'ShareSheetService.cs', spec: 'Opens native Win11 Share dialog anchored to main window HWND.' }
    ],
    designQuestion: {
      prompt: 'Do you want app-local Open Rules that override double-click without changing Windows defaults?',
      recommended: 'Yes — super handy for developers (.md, .json, .png) (Recommended)',
      options: [
        'Yes — super handy for developers (.md, .json, .png) (Recommended)',
        'Open With submenu + Windows Share Sheet only',
        'Skip Share Sheet, prioritize Open With + Open Rules'
      ]
    }
  },
  {
    id: 'safe-usb-eject-reconnect',
    num: 31,
    category: 'shell-interop',
    title: 'Safe USB Eject (CM_Request_Device_EjectW) & Reconnect',
    status: 'fixed-recent',
    scope: 'in-scope',
    priority: 'P2',
    effort: 'M',
    summary: 'SHIPPED (cfgmgr32-autorelease): NativeAOT-safe DeviceEjectService (SetupAPI + CM_Request_Device_EjectW + PNP_VETO_TYPE messages), automatic tab/watcher/scan release before eject, drive card & context menu Eject actions, and greyed-out Safe-to-Remove cards with Reconnect.',
    demoHint: 'Click Eject on the USB drive card to watch tabs/watchers release → veto check → "Safely Stopped" card, then click Reconnect.',
    rustyfiles: {
      whatItDoes: 'Invokes SetupAPI + CM_Request_Device_EjectW on the USB parent devnode, translating PNP_VETO_TYPE into clean messages. Automatically releases open tabs (moving to Home) and directory watchers on that drive first, shows stopped drives greyed-out with a Reconnect button, and offers an optional global USB Stop hotkey.',
      highlights: [
        'Sanitized error messages explain exactly why Windows vetoed eject (e.g., open handle vs app).',
        'Force-stop & Reconnect integrate with the opt-in elevated helper when needed.'
      ],
      refs: ['crates/rf-win/src/device_eject.rs', 'crates/rf-app/src/stopped_drives.rs', 'crates/rf-app/src/usb_hotkey.rs']
    },
    sharpExplorer: {
      today: 'Win32DriveProvider lists Removable and Fixed drives with SeekPenalty HDD detection.',
      missing: [
        'No Eject button in sidebar drive cards or drive context menu.',
        'No CM_Request_Device_EjectW / SetupAPI integration.',
        'No automatic release of active tabs / FileSystemWatcher handles before ejecting.',
        'No Stopped Drives greyed-out state or Reconnect action.'
      ],
      refs: ['src/SharpExplorer.Platform.Windows/Win32NetworkAndDrives.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Add DeviceEjectService in SharpExplorer.Platform.Windows using [LibraryImport] cfgmgr32.dll (CM_Locate_DevNodeW, CM_Get_Parent, CM_Request_Device_EjectW). Before calling eject, have MainWindow dispose IncrementalWatcher on that drive letter and navigate any tabs on that volume to Home. Display readable PNP_VETO_TYPE toast notices on refusal.',
      filesToTouch: [
        'src/SharpExplorer.Platform.Windows/DeviceEjectService.cs (new)',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Only display Eject on Removable / External USB drives — never offer eject on C:\\ boot volume.',
        'Perform eject asynchronously off the UI thread (OS flush can take several seconds).'
      ],
      verification: 'Unit test PNP_VETO_TYPE message mapping; manually eject a USB stick while a SharpExplorer tab is open inside it.'
    },
    visualElements: [
      { pin: 1, name: 'Sidebar Eject Icon Button', target: 'MainWindow.axaml.cs', spec: 'Inline eject icon on Removable/USB drive cards and context menu item.' },
      { pin: 2, name: 'Tab & Watcher Release Step', target: 'MainWindow.axaml.cs', spec: 'Moves tabs off the target volume and disposes watchers so SharpExplorer never blocks its own eject.' },
      { pin: 3, name: 'Stopped Drive Reconnect Card', target: 'MainWindow.axaml.cs', spec: 'Greyed-out drive row showing "Safe to remove" with a Reconnect button.' }
    ],
    designQuestion: {
      prompt: 'Should SharpExplorer auto-release tabs inside a drive when you click Eject?',
      recommended: 'Yes — move tabs to Home, dispose watcher, then eject (Recommended)',
      options: [
        'Yes — move tabs to Home, dispose watcher, then eject (Recommended)',
        'Warn user to close tabs manually first',
        'Include optional global USB Stop hotkey too'
      ]
    }
  },
  {
    id: 'default-fm-cli-neighbours',
    num: 32,
    category: 'shell-interop',
    title: 'Default File Manager, Single-Instance CLI (/select,), Jump List & Photos Neighbours',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'L',
    summary: 'SharpExplorer lacks single-instance IPC, CLI routing (/select, shell:), HKCU default file manager registration (Win+E / folders), optional Explorer window catching, taskbar Jump List, and WinRT NeighboringFilesQuery for Photos Prev/Next.',
    demoHint: 'Click simulated launch commands (Win+E, /select,report.pdf, shell:RecycleBinFolder) and preview how Photos receives sorted NeighboringFilesQuery items.',
    rustyfiles: {
      whatItDoes: 'Per-user HKCU Default File Manager (no admin) handling Folder verbs, Win+E ({52205fd8-...}), This PC, Recycle Bin, and archive capabilities; full /select, & shell: URI CLI routing over single-instance named pipe; opt-in Explorer CabinetWClass catcher; taskbar Jump List; and WinRT NeighboringFilesQuery so Windows Photos Prev/Next follows SharpExplorer\'s active sort order.',
      highlights: [
        'Auto-heals registry entries if exe path moves; uninstall restores Explorer cleanly.',
        'Non-folder shell items (Control Panel applets) hand back to Explorer with ping-pong guard.'
      ],
      refs: ['crates/rf-win/src/default_fm.rs', 'crates/rf-win/src/explorer_catch.rs', 'crates/rf-win/src/neighbours.rs', 'crates/rf-win/src/jumplist.rs']
    },
    sharpExplorer: {
      today: 'Program.cs accepts --demo-capture <dir> only.',
      missing: [
        'No single-instance named pipe (every launch spawns a separate process).',
        'No /select,<file>, folder path, or shell: URI CLI argument parser.',
        'No HKCU Default File Manager registration (Win+E, folders, Recycle Bin, This PC).',
        'No taskbar Jump List and no WinRT NeighboringFilesQuery when launching Photos/Media Player.'
      ],
      refs: ['src/SharpExplorer.App/Program.cs', 'src/SharpExplorer.App/App.axaml.cs']
    },
    solution: {
      overview: 'Add SingleInstancePipe in Program.cs using NamedPipeServerStream scoped to user SID to forward CLI folder args, /select,<path>, and shell: URIs to the running instance. Implement DefaultFileManagerReg (per-user HKCU verbs + clean Revert button in Settings). Add TaskbarJumpList helper for New Window / Pinned / Recent folders, and optional WinRT LauncherOptions.NeighboringFilesQuery helper for AppX Photos launches.',
      filesToTouch: [
        'src/SharpExplorer.App/Program.cs',
        'src/SharpExplorer.Platform.Windows/SingleInstancePipe.cs (new)',
        'src/SharpExplorer.Platform.Windows/DefaultFileManagerReg.cs (new)',
        'src/SharpExplorer.App/Dialogs/AppDialogs.cs'
      ],
      guardrails: [
        'Always provide a one-click "Restore Windows File Explorer" button and never touch HKLM.',
        'Allow --multi-instance / env override for testing and --demo-capture.'
      ],
      verification: 'Unit test CLI parser for /select, quoted spaces, and shell: URIs; test second launch opens a new tab inside the existing window.'
    },
    visualElements: [
      { pin: 1, name: 'CLI & Win+E Router', target: 'Program.cs', spec: 'Parses /select,<file>, folder lists, and shell: paths and forwards over user-SID named pipe.' },
      { pin: 2, name: 'Default FM Settings Card', target: 'AppDialogs.cs', spec: 'Clean per-user toggle (Folders, Win+E, Recycle Bin) with one-click Restore Explorer.' },
      { pin: 3, name: 'Photos Neighbours Order Bar', target: 'Win32NetworkAndDrives.cs', spec: 'Passes sorted NeighboringFilesQuery list so Photos arrow keys match SharpExplorer sort.' }
    ],
    designQuestion: {
      prompt: 'Which shell integration features should ship first?',
      recommended: 'Single-instance + /select, CLI + Taskbar Jump List first (Recommended)',
      options: [
        'Single-instance + /select, CLI + Taskbar Jump List first (Recommended)',
        'Also ship HKCU Default File Manager (Win+E / folders) toggle',
        'Also add opt-in Explorer CabinetWClass window catcher'
      ]
    }
  },
  {
    id: 'open-save-dialog-elevation',
    num: 33,
    category: 'shell-interop',
    title: 'System Open/Save Dialog COM Hook & UAC Elevation Helper',
    status: 'missing',
    scope: 'in-scope',
    priority: 'P2',
    effort: 'XL',
    summary: 'PLAN.md lists Open/Save dialog DLL (rf-dialog equivalent) and UAC elevation helper (rf-elevate equivalent) as Milestone 5+ optional system integration.',
    demoHint: 'Preview how a third-party app ("VS Code — Open File") opens SharpExplorer\'s picker with open-window quick tabs and a per-app pinned start folder.',
    rustyfiles: {
      whatItDoes: 'Per-user HKCU InprocServer32 COM hook DLL (rustyfiles_dialog.dll) replaces FileOpenDialog/FileSaveDialog across apps, falling back transparently to native comdlg32 when custom controls exist. Companion Scheduled Task helper (rustyfiles-elevated.exe) executes narrow validated admin tasks (MFT scan, Public Desktop delete, USB force-stop) over a user-ACL pipe with zero repeated UAC prompts.',
      highlights: [
        'Picker displays open-window folders as quick tabs (up to 12) + per-app pinned start folder.',
        'Dedicated UIA server-side provider exposes standard Windows automation IDs (1001/1/2).'
      ],
      refs: ['crates/rf-dialog/src/lib.rs', 'crates/rf-app/src/picker.rs', 'crates/rf-elevate/src/lib.rs', 'crates/rf-win/src/picker_uia.rs']
    },
    sharpExplorer: {
      today: 'Not implemented (planned as Milestone 5+ optional utility).',
      missing: [
        'No NativeAOT COM class-library hook DLL for FileOpenDialog / FileSaveDialog.',
        'No SharpExplorer --pick <pipe> picker window mode or per-app pinned folder store.',
        'No opt-in Scheduled Task elevation helper executable.'
      ],
      refs: ['PLAN.md']
    },
    solution: {
      overview: 'Create two separate optional projects: (1) SharpExplorer.DialogHook (NativeAOT shared library DLL forwarding IFileOpenDialog/IFileSaveDialog to SharpExplorer.App --pick <pipe>, auto-healing HKCU CLSIDs) and (2) SharpExplorer.ElevationHelper (small signed/versioned exe registered via Scheduled Task strictly for whitelisted read-only MFT scans and validated admin actions over a SID-ACL named pipe).',
      filesToTouch: [
        'src/SharpExplorer.DialogHook/ (new project)',
        'src/SharpExplorer.ElevationHelper/ (new project)',
        'src/SharpExplorer.App/Views/PickerWindow.axaml (new)'
      ],
      guardrails: [
        'Security: Elevation helper must enforce user SID ACLs on named pipe and accept strict strongly-typed opcodes only (never raw shell strings!).',
        'Auto-fallback silently to native comdlg32.dll if SharpExplorer is unreachable or app injects custom dialog controls.'
      ],
      verification: 'Verify hook DLL exports DllGetClassObject and passes fallback test against Notepad/VS Code in an isolated VM/test user profile.'
    },
    visualElements: [
      { pin: 1, name: 'Open-Window Quick Tabs', target: 'PickerWindow.axaml', spec: 'Shows folders currently open in SharpExplorer tabs for one-click jumping inside any app\'s Open dialog.' },
      { pin: 2, name: 'Per-App Pinned Start Folder', target: 'PickerWindow.axaml', spec: 'Pin button locks a default start directory specifically for the calling executable (e.g., code.exe).' },
      { pin: 3, name: 'Fallback Guard Indicator', target: 'SharpExplorer.DialogHook', spec: 'Automatically yields to Windows native dialog when an app registers unsupported COM controls.' }
    ],
    designQuestion: {
      prompt: 'Are system-wide Open/Save dialog hooking and the UAC helper desired in SharpExplorer?',
      recommended: 'Defer to Milestone 5+ as separate optional installer components (Recommended)',
      options: [
        'Defer to Milestone 5+ as separate optional installer components (Recommended)',
        'Build the Open/Save dialog hook sooner (high daily value)',
        'Skip both — prefer zero COM hooking inside third-party processes'
      ]
    }
  },
  {
    id: 'multi-format-archive-vfs',
    num: 34,
    category: 'archives',
    title: 'Multi-Format Archive VFS (.7z, .rar, .tar.zst/.xz/.bz2, .iso, .001)',
    status: 'bug-unwired',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'L',
    summary: 'Archive VFS works for .zip/.tar in the primary pane, but fresh audit caught 2 bugs: bare .gz claims supported yet throws NotSupportedException, and BrowseArchive leaves stale breadcrumbs while context menu/drag use invalid paths. Full .7z/.rar/.iso/.001 decoders remain.',
    demoHint: 'Double-click release.7z.001 or ubuntu.iso to drill into nested folders with real breadcrumbs, and inspect the format matrix.',
    rustyfiles: {
      whatItDoes: 'Seamlessly browses 18+ archive formats like normal folders: ZIP, 7z, RAR 1.5–5 (via rarchive, 10× faster than UnRAR), TAR + gz/zst/xz/bz2, ISO/UDF (hadris), APK/NUPKG/JAR/VSIX, and split .001 volume sets. Extracts clicked/previewed files on demand and watches archives for external changes.',
      highlights: [
        '.jar/.vsix run as programs on double-click unless "Open as archive" is chosen.',
        'Chained VolumeReader spans .001/.002… sets transparently without joining files on disk.'
      ],
      refs: ['crates/rf-archive/src/lib.rs', 'crates/rf-archive/src/rar.rs', 'crates/rf-archive/src/iso.rs', 'crates/rf-archive/src/volume.rs', 'crates/rf-app/src/archive_view.rs']
    },
    sharpExplorer: {
      today: 'SharpExplorer.Archives.ArchiveBrowser supports listing .zip/.jar/.apk/.nupkg/.vsix and .tar/.tgz/.tar.gz only. FIXED: Unsupported .7z/.rar/.iso extensions are separated and throw clear NotSupportedException; ExtractEntryToTemp adds a 64 MiB bounded temp extractor; ResolveSafeExtractPath sanitizes reserved device names; and TabState.ArchivePath/ArchiveInnerDir tracks virtual archive browsing across BrowseArchive/ActivateItem/GoBack/GoUp.',
      missing: [
        'BUG: SupportedBrowseExtensions includes ".gz", so IsSupportedForBrowse("file.gz") returns true yet ListEntries throws NotSupportedException!',
        'BUG: Inside a browsed archive, BrowseArchive never calls RenderBreadcrumbs (stale outer breadcrumbs), and right-click Cut/Copy/Rename/Delete/Drag reference invalid filesystem paths!',
        'Archive browsing is gated by !isSecondary in ActivateItem (unavailable in Secondary Pane).',
        'No native/managed decoders yet for .7z, .rar, .iso, .udf, .gz, .tar.xz/.txz, .tar.zst/.tzst, .tar.bz2/.tbz2, or split .001 volume sets.'
      ],
      refs: ['src/SharpExplorer.Archives/ArchiveBrowser.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Fix Location VFS first: represent archive paths cleanly as LocationKind.Archive (archivePath + innerPath, e.g., C:\\dir\\app.zip::src/core) so breadcrumbs, Back/Forward, Up, subfolder entry, and on-demand temp extraction work reliably. Add format dispatch in ArchiveBrowser using SharpCompress (or pure AOT-compatible managed readers / zstd/xz streams + 7z/RAR bindings checked for trimming) plus a chained SplitVolumeStream for .001 sets.',
      filesToTouch: [
        'src/SharpExplorer.Core/Model/Location.cs',
        'src/SharpExplorer.Archives/ArchiveBrowser.cs',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Verify every added archive NuGet package is NativeAOT/trim-safe before committing.',
        'Enforce MaxAutoCopyPreviewBytes (64 MiB) zip-bomb guard when extracting items for preview or drag-out.'
      ],
      verification: 'Integration test drilling 3 levels deep inside .zip, .tar.gz, .7z, .rar, .iso, and split .001 fixtures + verify Back/Up exit archive cleanly.'
    },
    visualElements: [
      { pin: 1, name: 'Archive Breadcrumb Trail', target: 'MainWindow.axaml.cs', spec: 'Renders outer folder › archive.7z › inner folder seamlessly with clickable segments.' },
      { pin: 2, name: 'Format Support Matrix', target: 'ArchiveBrowser.cs', spec: 'Clear dispatch per magic bytes/extension instead of routing everything to ZipFile.OpenRead.' },
      { pin: 3, name: 'On-Demand Temp Extractor', target: 'ArchiveBrowser.cs', spec: 'Extracts clicked inner files to bounded temp cache (2 GiB / 2-day eviction) before launching.' }
    ],
    designQuestion: {
      prompt: 'How should SharpExplorer decode .7z, .rar, .tar.zst, and .iso under NativeAOT?',
      recommended: 'Fix VFS + add AOT-verified SharpCompress / managed readers (+ optional 7z CLI fallback) (Recommended)',
      options: [
        'Fix VFS + add AOT-verified SharpCompress / managed readers (+ optional 7z CLI fallback) (Recommended)',
        'Bundle native 7z.dll / libarchive via [LibraryImport]',
        'Fix ZIP/TAR VFS thoroughly first, defer RAR/ISO'
      ]
    }
  },
  {
    id: 'archive-create-edit-extract-ui',
    num: 35,
    category: 'archives',
    title: 'Archive Create, Edit In-Place, Passwords & Smart Extract UI',
    status: 'bug-unwired',
    scope: 'in-scope',
    priority: 'P1',
    effort: 'M',
    summary: 'ArchiveBrowser.CreateZip and ExtractZipSafe already exist in SharpExplorer.Archives, yet ZERO UI calls them — and password handling, in-place Add/Delete/Rename, and Smart Extract are missing.',
    demoHint: 'Configure an archive (ZIP/7z/TAR.ZST, level, AES-256 password, split volume), or test Smart Extract comparing 1-root-folder vs multi-file archives.',
    rustyfiles: {
      whatItDoes: 'Provides Create Archive dialog (ZIP, 7z, TAR, TAR.GZ, TAR.ZST, compression levels, AES-256 header encryption, .001 volume splitting, optional WinRAR), Edit In-Place (add/delete/rename inside ZIP/7z/TAR without recompressing untouched entries), session-only password cache, and 4 extract modes (Extract here, Smart extract, Extract to <name>\\, Extract to…).',
      highlights: [
        'Smart extract avoids "zip bombs" of 100 loose files by auto-creating <archive>\\ only when >1 top-level entry exists.',
        'Sanitizes zip-slip (..) and Windows reserved names; skips symlinks.'
      ],
      refs: ['crates/rf-app/src/archive_dialog.rs', 'crates/rf-archive/src/edit.rs', 'crates/rf-archive/src/zipwrite.rs']
    },
    sharpExplorer: {
      today: 'ArchiveBrowser.CreateZip, ExtractZipSafe, ResolveSafeExtractPath, and EvictTempCache exist in code.',
      missing: [
        'UNWIRED: Zero context menu or toolbar actions call CreateZip or ExtractZipSafe.',
        'No password prompt dialog or session-only in-memory password cache.',
        'No Smart Extract / Extract Here / Extract To… submenu.',
        'No in-place Add / Delete / Rename inside archives.'
      ],
      refs: ['src/SharpExplorer.Archives/ArchiveBrowser.cs', 'src/SharpExplorer.App/Views/MainWindow.axaml.cs']
    },
    solution: {
      overview: 'Wire context menu "Compress…" and 4-mode "Extract" submenu into OperationQueue/Status Center immediately. Add ArchiveCreateDialog (format, level, password, split size) and a session-only Dictionary<string, string> password cache (cleared on exit, never written to disk). Add atomic .part rewrite helpers for ZIP/TAR add/delete/rename. Add Windows reserved-name sanitization to ResolveSafeExtractPath.',
      filesToTouch: [
        'src/SharpExplorer.Archives/ArchiveBrowser.cs',
        'src/SharpExplorer.App/Dialogs/ArchiveCreateDialog.cs (new)',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Never persist archive passwords to settings.json or disk.',
        'Check free space and sanitize reserved names (CON/NUL/COM1) + zip-slip (..) before writing every entry.'
      ],
      verification: 'Unit test SmartExtract target folder logic and reserved-name + zip-slip rejection; test Create/Extract progress card in Status Center.'
    },
    visualElements: [
      { pin: 1, name: 'Create Archive Dialog', target: 'ArchiveCreateDialog.cs', spec: 'Format pills (ZIP/7z/TAR.ZST), compression level slider, AES-256 password input, and split size dropdown.' },
      { pin: 2, name: '4-Mode Extract Submenu', target: 'MainWindow.axaml.cs', spec: 'Smart Extract, Extract Here, Extract to <name>\\, Extract to… routed through serial queue.' },
      { pin: 3, name: 'Smart Extract Decision Preview', target: 'ArchiveBrowser.cs', spec: 'Shows exact output path before extracting (flat vs wrapped folder).' }
    ],
    designQuestion: {
      prompt: 'Should Smart Extract be the default top extract action in the context menu?',
      recommended: 'Yes — Smart Extract prevents accidental loose-file clutter (Recommended)',
      options: [
        'Yes — Smart Extract prevents accidental loose-file clutter (Recommended)',
        'Extract to <name>\\ always',
        'Extract Here always'
      ]
    }
  },
  {
    id: 'rich-quick-preview-wide-dock',
    num: 36,
    category: 'preview-media',
    title: 'Rich Spacebar Quick Preview, Media Player, 2-File Diff & Wide Bottom Dock',
    status: 'partial',
    scope: 'in-scope',
    priority: 'P0',
    effort: 'L',
    summary: 'FIXED: Spacebar QuickPreviewPanel now targets both Primary & Secondary panes, runs off-thread with cancellation, supports images/SVG/PreviewPluginHost/safe Hex fallback, and steps with arrow keys — remaining gaps: playback, syntax highlighting, zoom/pan, multi-page PDF, 2-file diff, and wide bottom dock.',
    demoHint: 'Switch sample files (app.cs, track.mp3, photo.dng, v1↔v2 diff, kernel.bin, report.pdf) and toggle Right vs Bottom Wide Dock mode.',
    rustyfiles: {
      whatItDoes: 'Out-of-process DirectLook (directlook.exe) + docked Right/Bottom-Wide preview pane supporting progressive image zoom/pan (up to 8192px + EXIF + 22 RAW + JXL), real video/audio playback (RMS waveform + synced .lrc lyrics), syntect syntax-highlighted selectable code, multi-page WinRT Windows.Data.Pdf, rendered Markdown/EML/Fonts, 256 KB hex dump, 2-file text/hex diff (Space on 2 selected), and optional Explorer/Desktop hook.',
      highlights: [
        'Arrow keys step through folder files smoothly while Quick Preview stays open.',
        'Bottom-docked Wide Preview reflows content horizontally with top-edge splitter.',
        'Optional bridges forward Spacebar to QL-Win QuickLook or Seer.'
      ],
      refs: ['crates/rf-app/src/look/viewer.rs', 'crates/rf-app/src/preview.rs', 'crates/rf-app/src/preview_dock.rs', 'crates/rf-app/src/preview_wide.rs', 'crates/rf-win/src/look/pdf.rs']
    },
    sharpExplorer: {
      today: 'Docked right PreviewPaneBorder runs lazy PreviewPluginHost (Archive, Office, JSON/CSV, Audio metadata/art, PDF page 1 via pdftoppm, XCF, PlainText), custom SvgRasterizer, and ffmpeg 4-frame video grid. FIXED: Spacebar QuickPreviewPanel now targets both Primary & Secondary panes (_secondaryActive), runs asynchronously with cancellation and Bitmap disposal, supports images, SVG, PreviewPluginHost plugins, directory listings, 300-line text / 512-byte Hex fallback for binary files, and updates live on arrow-key selection stepping.',
      missing: [
        'BUG: ShowQuickPreviewForCanvas has no IsSupportedVideoExtension branch — pressing Space on .mp4/.mkv falls through to a Binary Hex Dump instead of video preview!',
        'SvgRasterizer skips <defs>/<style>/gradients/<clipPath>/<text>/<use>; QuickPreviewPanel is fixed 660x440 (not resizable/draggable).',
        'No real audio/video playback, scrubbing, waveform, or .lrc lyrics.',
        'No code syntax highlighting or selectable text copy in Quick Preview.',
        'No image zoom/pan/EXIF/RAW/JXL, no multi-page PDF viewer (WinRT Windows.Data.Pdf), no rendered Markdown/Font/EML, and no 2-file diff.',
        'No Bottom-Docked Wide Preview layout and no QuickLook/Seer bridge.'
      ],
      refs: ['src/SharpExplorer.App/Views/MainWindow.axaml.cs', 'src/SharpExplorer.App/Services/PreviewPlugins.cs', 'src/SharpExplorer.App/Services/VideoPreviewService.cs']
    },
    solution: {
      overview: 'Unify QuickPreviewPanel and PreviewPaneBorder onto a shared RichPreviewView supporting async cancellation + 300ms anti-flicker hold, fixing _secondaryActive targeting. Add: (1) pan/zoom image stage + EXIF readout, (2) lightweight built-in tokenizer syntax highlighter + SelectableTextBlock, (3) 2-file LCS line diff / hex diff when Space is pressed with 2 items selected, (4) virtualized Hex viewer, (5) WinRT Windows.Data.Pdf multi-page renderer, (6) audio/video player controls, and (7) Right vs Bottom Wide dock toggle.',
      filesToTouch: [
        'src/SharpExplorer.App/Views/RichPreviewView.axaml.cs (new)',
        'src/SharpExplorer.App/Services/PreviewPlugins.cs',
        'src/SharpExplorer.Core/Cache/FileDiffEngine.cs (new)',
        'src/SharpExplorer.App/Views/MainWindow.axaml.cs'
      ],
      guardrails: [
        'Cap text/diff reads (16 MiB) and archive member preview extraction (64 MiB) so giant files never OOM.',
        'Decode images/PDF pages strictly off the UI thread and dispose previous Bitmaps immediately on step.'
      ],
      verification: 'Press Space on image, code, PDF, binary, and 2 selected text files in both panes; test arrow stepping and Right/Bottom dock switch.'
    },
    visualElements: [
      { pin: 1, name: 'Unified Multi-Format Stage', target: 'RichPreviewView.axaml.cs', spec: 'Renders Image (zoom/pan), Code (highlighted), Audio (waveform + .lrc), PDF (paged), Hex, or 2-File Diff.' },
      { pin: 2, name: 'Quick Preview Floating Toolbar', target: 'RichPreviewView.axaml.cs', spec: 'Filename, prev/next item stepper, zoom/wrap controls, Open Default, Pin, and Dock Right/Bottom toggle.' },
      { pin: 3, name: 'Wide Bottom Dock Layout', target: 'MainWindow.axaml', spec: 'Horizontal multi-column preview pane anchored below FileCanvas with top-edge GridSplitter.' }
    ],
    designQuestion: {
      prompt: 'Should Quick Preview run in-process inside SharpExplorer or as a separate DirectLook-style process?',
      recommended: 'In-process unified RichPreviewView first (lower complexity, faster open) (Recommended)',
      options: [
        'In-process unified RichPreviewView first (lower complexity, faster open) (Recommended)',
        'Out-of-process helper (isolates heavy video decoders)',
        'Add QuickLook / Seer external Spacebar bridge first'
      ]
    }
  }
);
