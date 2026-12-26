using SharpExplorer.Archives;
using SharpExplorer.Core.Cache;
using SharpExplorer.Core.Listing;
using SharpExplorer.Core.Model;
using SharpExplorer.Core.Navigation;
using SharpExplorer.Core.Operations;
using SharpExplorer.Core.Rename;
using SharpExplorer.Core.Settings;
using SharpExplorer.Core.Utilities;
using SharpExplorer.Platform.Windows;
using Xunit;

namespace SharpExplorer.Core.Tests;

public sealed class Milestone3Tests
{
    [Fact]
    public void RecycleInfoV2_RoundTripsPathSizeAndTimestamp()
    {
        var deletedUtc = new DateTimeOffset(2026, 12, 25, 14, 0, 0, TimeSpan.Zero);
        string orig = @"D:\Projects\SharpExplorer\old-backup.zip";
        byte[] payload = FastDeleteEngine.BuildRecycleInfoV2(orig, 64_100_000, deletedUtc);
        var parsed = FastDeleteEngine.ParseRecycleInfo(payload);

        Assert.NotNull(parsed);
        Assert.Equal(2UL, parsed.Version);
        Assert.Equal(64_100_000L, parsed.OriginalSize);
        Assert.Equal(orig, parsed.OriginalPath);
        Assert.Equal(deletedUtc, parsed.DeletedUtc);
    }

    [Fact]
    public void FastDeleteEngine_ClearsReadOnlyAndDeletesTreeWithoutFollowingLinks()
    {
        string root = Path.Combine(Path.GetTempPath(), $"se-del-test-{Environment.ProcessId}-{Guid.NewGuid():N}");
        string target = Path.Combine(root, "tree");
        Directory.CreateDirectory(Path.Combine(target, "sub"));
        string roFile = Path.Combine(target, "sub", "locked.txt");
        File.WriteAllText(roFile, "readonly");
        File.SetAttributes(roFile, FileAttributes.ReadOnly);

        try
        {
            var res = FastDeleteEngine.DeletePermanentlyParallel([target]);
            Assert.True(res.Succeeded);
            Assert.False(Directory.Exists(target));
            Assert.True(res.DeletedCount >= 3);

            string ext = FastDeleteEngine.ToExtendedDeletePath(@"C:\temp\NUL.txt");
            Assert.StartsWith(@"\\?\", ext);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task StaDispatcher_ExecutesUrgentAndIsolatesHungMenuLane()
    {
        if (!OperatingSystem.IsWindows()) return;
        await RunWindowsStaTestAsync();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static async Task RunWindowsStaTestAsync()
    {
        using var sta = new StaDispatcher();
        int value = await sta.InvokeAsync(StaLane.Shell, () => 42, urgent: true);
        Assert.Equal(42, value);

        // Nested call on same lane executes inline (re-entrancy guard prevents deadlock)
        int nested = await sta.InvokeAsync(StaLane.Shell, () => sta.InvokeAsync(StaLane.Shell, () => 99).GetAwaiter().GetResult());
        Assert.Equal(99, nested);

        // Hung menu handler triggers leak-and-replace
        await Assert.ThrowsAsync<TimeoutException>(async () =>
        {
            await sta.InvokeAsync(StaLane.Menu, () =>
            {
                Thread.Sleep(500);
                return 0;
            }, timeout: TimeSpan.FromMilliseconds(80));
        });
        Assert.True(sta.MenuReplacementCount >= 1);

        // Non-Menu lane explicit timeout now also throws TimeoutException and lane remains usable afterwards
        await Assert.ThrowsAsync<TimeoutException>(async () =>
        {
            await sta.InvokeAsync(StaLane.Shell, () =>
            {
                Thread.Sleep(250);
                return 0;
            }, timeout: TimeSpan.FromMilliseconds(80));
        });
        Thread.Sleep(260);
        int after = await sta.InvokeAsync(StaLane.Shell, () => 123);
        Assert.Equal(123, after);
    }

    [Fact]
    public void DragDropPolicy_BuildsRightDragMenuWithBoldDefaultAndSanitizesNames()
    {
        var sameVolMenu = DragDropPolicy.BuildRightDragMenu(sameVolume: true, isRemoteDest: false, copyOnly: false,
            DragDropAllowedEffects.Copy | DragDropAllowedEffects.Move | DragDropAllowedEffects.Link);
        Assert.Contains(sameVolMenu, m => m.Label == "Move here" && m.IsDefault);
        Assert.Contains(sameVolMenu, m => m.Label == "Create shortcut(s) here");
        Assert.Contains(sameVolMenu, m => m.Label == "Cancel");

        var remoteMenu = DragDropPolicy.BuildRightDragMenu(sameVolume: false, isRemoteDest: true, copyOnly: true,
            DragDropAllowedEffects.Copy | DragDropAllowedEffects.Move | DragDropAllowedEffects.Link);
        Assert.Contains(remoteMenu, m => m.Label == "Copy here" && m.IsDefault);
        Assert.DoesNotContain(remoteMenu, m => m.Label == "Move here");
        Assert.DoesNotContain(remoteMenu, m => m.Label == "Create shortcut(s) here");

        Assert.Equal("evil.txt", DragDropPolicy.SanitizeVirtualFileName(@"..\..\Windows\evil.txt"));
        Assert.Equal("a_b_c.txt", DragDropPolicy.SanitizeVirtualFileName("a:b*c.txt"));
    }

    [Fact]
    public void DragDropPolicy_ResolveLeftDragAction_RespectsModifiersPlainDragVolumeAndCopyOnly()
    {
        var all = DragDropAllowedEffects.Copy | DragDropAllowedEffects.Move | DragDropAllowedEffects.Link;
        string[] srcC = [@"C:\a\file.txt"];

        // OS default: same-volume Move, cross-volume Copy
        Assert.Equal(DragDropAllowedEffects.Move, DragDropPolicy.ResolveLeftDragAction(srcC, @"C:\b", false, false, false, PlainDragMode.OsDefault, false, all));
        Assert.Equal(DragDropAllowedEffects.Copy, DragDropPolicy.ResolveLeftDragAction(srcC, @"D:\b", false, false, false, PlainDragMode.OsDefault, false, all));

        // Modifiers override volume & plain drag
        Assert.Equal(DragDropAllowedEffects.Copy, DragDropPolicy.ResolveLeftDragAction(srcC, @"C:\b", ctrl: true, shift: false, alt: false, PlainDragMode.AlwaysMove, false, all));
        Assert.Equal(DragDropAllowedEffects.Move, DragDropPolicy.ResolveLeftDragAction(srcC, @"D:\b", ctrl: false, shift: true, alt: false, PlainDragMode.AlwaysCopy, false, all));
        Assert.Equal(DragDropAllowedEffects.Link, DragDropPolicy.ResolveLeftDragAction(srcC, @"C:\b", ctrl: false, shift: false, alt: true, PlainDragMode.OsDefault, false, all));
        Assert.Equal(DragDropAllowedEffects.Link, DragDropPolicy.ResolveLeftDragAction(srcC, @"C:\b", ctrl: true, shift: true, alt: false, PlainDragMode.OsDefault, false, all));

        // Remote dest blocks Link
        Assert.NotEqual(DragDropAllowedEffects.Link, DragDropPolicy.ResolveLeftDragAction(srcC, @"\\server\share\dir", ctrl: false, shift: false, alt: true, PlainDragMode.OsDefault, false, all));

        // PlainDrag overrides
        Assert.Equal(DragDropAllowedEffects.Copy, DragDropPolicy.ResolveLeftDragAction(srcC, @"C:\b", false, false, false, PlainDragMode.AlwaysCopy, false, all));
        Assert.Equal(DragDropAllowedEffects.Move, DragDropPolicy.ResolveLeftDragAction(srcC, @"D:\b", false, false, false, PlainDragMode.AlwaysMove, false, all));

        // copyOnly beats Shift
        Assert.Equal(DragDropAllowedEffects.Copy, DragDropPolicy.ResolveLeftDragAction(srcC, @"C:\b", false, shift: true, alt: false, PlainDragMode.AlwaysMove, copyOnly: true, all));
    }

    [Fact]
    public void DragDropPolicy_IsInvalidDrop_AllowsSameFolderCopyAndLinkButRejectsSelfAndSameFolderMove()
    {
        string[] fileInA = [@"C:\a\x.txt"];
        string[] dirA = [@"C:\a"];

        Assert.False(DragDropPolicy.IsInvalidDrop(fileInA, @"C:\a", DragDropAllowedEffects.Copy));
        Assert.False(DragDropPolicy.IsInvalidDrop(fileInA, @"C:\a", DragDropAllowedEffects.Link));
        Assert.True(DragDropPolicy.IsInvalidDrop(fileInA, @"C:\a", DragDropAllowedEffects.Move));
        Assert.True(DragDropPolicy.IsInvalidDrop(dirA, @"C:\a", DragDropAllowedEffects.Copy));
        Assert.True(DragDropPolicy.IsInvalidDrop(dirA, @"C:\a\sub", DragDropAllowedEffects.Move));
        Assert.False(DragDropPolicy.IsInvalidDrop(fileInA, @"C:\b", DragDropAllowedEffects.Move));
    }

    [Fact]
    public void DragDropPolicy_SanitizeVirtualFileName_NeutralizesReservedDeviceNames()
    {
        Assert.Equal("_CON", DragDropPolicy.SanitizeVirtualFileName("CON"));
        Assert.Equal("_NUL.txt", DragDropPolicy.SanitizeVirtualFileName("NUL.txt"));
        Assert.Equal("_COM1.log", DragDropPolicy.SanitizeVirtualFileName("COM1.log"));
    }

    [Fact]
    public void DragDropPolicy_BuildRightDragMenu_RespectsPlainDragDefault()
    {
        var all = DragDropAllowedEffects.Copy | DragDropAllowedEffects.Move | DragDropAllowedEffects.Link;

        // Windows Explorer OS default: cross-drive bolds Copy here; same-drive bolds Move here
        var crossDrive = DragDropPolicy.BuildRightDragMenu(sameVolume: false, isRemoteDest: false, copyOnly: false, all, PlainDragMode.OsDefault, allSameParent: false);
        Assert.Contains(crossDrive, m => m.Label == "Copy here" && m.IsDefault);
        Assert.Contains(crossDrive, m => m.Label == "Move here" && !m.IsDefault);
        Assert.Contains(crossDrive, m => m.Label == "Create shortcut(s) here" && !m.IsDefault);

        var sameDrive = DragDropPolicy.BuildRightDragMenu(sameVolume: true, isRemoteDest: false, copyOnly: false, all, PlainDragMode.OsDefault, allSameParent: false);
        Assert.Contains(sameDrive, m => m.Label == "Move here" && m.IsDefault);
        Assert.Contains(sameDrive, m => m.Label == "Copy here" && !m.IsDefault);

        // Same-folder right-drag: bolds Copy here and omits no-op Move here
        Assert.True(DragDropPolicy.AreAllInSameParent([@"C:\a\x.txt", @"C:\a\y.txt"], @"C:\a"));
        Assert.False(DragDropPolicy.AreAllInSameParent([@"C:\a\x.txt"], @"C:\b"));
        var sameFolder = DragDropPolicy.BuildRightDragMenu(sameVolume: true, isRemoteDest: false, copyOnly: false, all, PlainDragMode.OsDefault, allSameParent: true);
        Assert.Contains(sameFolder, m => m.Label == "Copy here" && m.IsDefault);
        Assert.DoesNotContain(sameFolder, m => m.Label == "Move here");

        // PlainDrag overrides
        var alwaysCopy = DragDropPolicy.BuildRightDragMenu(sameVolume: true, isRemoteDest: false, copyOnly: false, all, PlainDragMode.AlwaysCopy);
        Assert.Contains(alwaysCopy, m => m.Label == "Copy here" && m.IsDefault);
        Assert.Contains(alwaysCopy, m => m.Label == "Move here" && !m.IsDefault);

        var alwaysMove = DragDropPolicy.BuildRightDragMenu(sameVolume: false, isRemoteDest: false, copyOnly: false, all, PlainDragMode.AlwaysMove);
        Assert.Contains(alwaysMove, m => m.Label == "Move here" && m.IsDefault);
    }

    [Fact]
    public void FastCopyEngine_SameFolderCopy_DuplicatesFileAndDottedDirectoryWithoutSelfConflict()
    {
        string root = Path.Combine(Path.GetTempPath(), $"se-dup-test-{Environment.ProcessId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string file = Path.Combine(root, "report.txt");
            File.WriteAllText(file, "hello");
            string dottedDir = Path.Combine(root, "Folder.With.Dot");
            Directory.CreateDirectory(dottedDir);
            File.WriteAllText(Path.Combine(dottedDir, "inner.txt"), "world");

            var engine = new FastCopyEngine();
            var plan = engine.BuildPlan(TransferKind.Copy, [file, dottedDir], root, out string? fatal);
            Assert.Null(fatal);
            Assert.Empty(plan.Conflicts);

            var res = engine.Execute(plan, new CopyExecutionOptions(TransferKind.Copy, CopyVerifyMode.Quick, DiskKind.NvmeSsd), null, null, () => false, null, CancellationToken.None);
            Assert.True(res.Succeeded);
            Assert.True(File.Exists(Path.Combine(root, "report (1).txt")));
            Assert.True(Directory.Exists(Path.Combine(root, "Folder.With.Dot (1)")));
            Assert.True(File.Exists(Path.Combine(root, "Folder.With.Dot (1)", "inner.txt")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Win32DragDropHelper_CreateShortcut_CreatesValidShellLink()
    {
        if (!OperatingSystem.IsWindows()) return;
        RunCreateShortcutTest();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void RunCreateShortcutTest()
    {
        string root = Path.Combine(Path.GetTempPath(), $"se-lnk-test-{Environment.ProcessId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string target = Path.Combine(root, "target.txt");
            File.WriteAllText(target, "shortcut target");

            string lnk1 = Win32DragDropHelper.MakeUniqueShortcutPath(root, target);
            Assert.EndsWith("target - Shortcut.lnk", lnk1);
            Assert.True(Win32DragDropHelper.CreateShortcut(target, lnk1, out var err), err);
            Assert.True(File.Exists(lnk1));

            byte[] bytes = File.ReadAllBytes(lnk1);
            Assert.True(bytes.Length >= 76);
            Assert.Equal(0x4C, bytes[0]);
            Assert.Equal(0x00, bytes[1]);
            Assert.Equal(0x00, bytes[2]);
            Assert.Equal(0x00, bytes[3]);

            string lnk2 = Win32DragDropHelper.MakeUniqueShortcutPath(root, target);
            Assert.EndsWith("target - Shortcut (2).lnk", lnk2);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DocumentedBugFixes_CoreAndPlatformRegressionSuite()
    {
        // 1. VerifyFilesQuick checks tail bytes on files between 64 KiB and 192 KiB
        string root = Path.Combine(Path.GetTempPath(), $"se-bugfix-{Environment.ProcessId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string fA = Path.Combine(root, "a.bin");
            string fB = Path.Combine(root, "b.bin");
            byte[] buf = new byte[100 * 1024];
            File.WriteAllBytes(fA, buf);
            buf[^1] = 0xFF;
            File.WriteAllBytes(fB, buf);
            Assert.False(TransferPlanner.VerifyFilesQuick(fA, fB));

            // 2. ParseGitPorcelainStatus handles renames and quoted paths
            var gitMap = ExplorerUtilities.ParseGitPorcelainStatus("R  old.cs -> \"new dir/new.cs\"\nM  \"with space/a.txt\"\n");
            Assert.True(gitMap.ContainsKey(@"new dir\new.cs"));
            Assert.Equal(GitFileStatus.Modified, gitMap[@"with space\a.txt"]);

            // 3. AddressBarEngine.NormalizePath preserves URI schemes
            Assert.Equal("ftp://nas.local/files", AddressBarEngine.NormalizePath("ftp://nas.local/files"));
            Assert.Equal("sftp://deploy@host/srv/app", AddressBarEngine.NormalizePath("sftp://deploy@host/srv/app"));

            // 4. FolderCatalog.ComputeGroups produces contiguous non-fragmented buckets
            var catalog = new FolderCatalog();
            var now = DateTimeOffset.UtcNow;
            catalog.Add("a.txt", EntryFlags.None, 10, now.Ticks, now.Ticks);
            catalog.Add("b.png", EntryFlags.None, 10, now.Ticks, now.Ticks);
            catalog.Add("c.txt", EntryFlags.None, 10, now.Ticks, now.Ticks);
            catalog.ApplyFilter(new FilterOptions());
            var groups = catalog.ComputeGroups(GroupByMode.Type, now);
            Assert.Equal(2, groups.Count);
            Assert.Equal(2, groups.First(g => g.Label == "TXT").Count);

            // 5. TagAndPinStore.FollowMoveOrRename rewrites descendant tag keys
            var store = new TagAndPinStore();
            store.AddTag(@"C:\Old\sub\file.txt", "Urgent");
            store.FollowMoveOrRename(@"C:\Old", @"C:\New");
            Assert.Contains("Urgent", store.GetTags(@"C:\New\sub\file.txt"));

            // 6. IncrementalWatcher.ToWatchPath uses \\?\UNC\ for long UNC paths
            string longUnc = @"\\fileserver\share\" + new string('a', 240);
            Assert.StartsWith(@"\\?\UNC\fileserver\share\", IncrementalWatcher.ToWatchPath(longUnc));

            // 7. ArchiveBrowser rejects unsupported .7z cleanly & extracts ZIP entry safely
            Assert.Throws<NotSupportedException>(() => ArchiveBrowser.ListEntries(Path.Combine(root, "fake.7z")));
            string zipPath = Path.Combine(root, "sample.zip");
            ArchiveBrowser.CreateZip([fA], zipPath);
            string extracted = ArchiveBrowser.ExtractEntryToTemp(zipPath, "a.bin", Path.Combine(root, "tmp"));
            Assert.True(File.Exists(extracted));

            // 8. AppSettings persists PlainDrag mode (ShowFolderSizeColumns remains session-only by design)
            string settingsFile = Path.Combine(root, "settings.json");
            SettingsStore.Save(settingsFile, new AppSettings { PlainDrag = PlainDragMode.AlwaysCopy });
            var reloaded = SettingsStore.Load(settingsFile);
            Assert.Equal(PlainDragMode.AlwaysCopy, reloaded.PlainDrag);
            Assert.False(reloaded.ShowFolderSizeColumns);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SlowRenameController_ExplorerTimingAndCancellationSemantics()
    {
        var ctrl = new SlowRenameController(delayMs: 550);

        // First click on an unselected item never arms slow rename
        Assert.Null(ctrl.OnPointerPressed(hitIndex: 2, clickCount: 1, wasCanvasFocused: true, wasSoleSelectedItem: false, modifiersHeld: false, inNameHitArea: true));
        Assert.False(ctrl.OnPointerReleased(releaseIndex: 2, dragStarted: false, modifiersHeld: false, out _));

        // Clicking while canvas was unfocused never arms slow rename
        ctrl.OnPointerPressed(hitIndex: 2, clickCount: 1, wasCanvasFocused: false, wasSoleSelectedItem: true, modifiersHeld: false, inNameHitArea: true);
        Assert.False(ctrl.OnPointerReleased(releaseIndex: 2, dragStarted: false, modifiersHeld: false, out _));

        // Fast double-click cancels and does not arm
        ctrl.OnPointerPressed(hitIndex: 2, clickCount: 2, wasCanvasFocused: true, wasSoleSelectedItem: true, modifiersHeld: false, inNameHitArea: true);
        Assert.False(ctrl.OnPointerReleased(releaseIndex: 2, dragStarted: false, modifiersHeld: false, out _));

        // Click outside Name column does not arm
        ctrl.OnPointerPressed(hitIndex: 2, clickCount: 1, wasCanvasFocused: true, wasSoleSelectedItem: true, modifiersHeld: false, inNameHitArea: false);
        Assert.False(ctrl.OnPointerReleased(releaseIndex: 2, dragStarted: false, modifiersHeld: false, out _));

        // Valid slow click on sole selected item arms -> release without drag -> timer fires
        ctrl.OnPointerPressed(hitIndex: 2, clickCount: 1, wasCanvasFocused: true, wasSoleSelectedItem: true, modifiersHeld: false, inNameHitArea: true);
        Assert.True(ctrl.OnPointerReleased(releaseIndex: 2, dragStarted: false, modifiersHeld: false, out int gen));
        Assert.True(ctrl.TryConsumeTimer(gen, currentSelectedIndex: 2, currentSelectedCount: 1, isCanvasFocused: true, isDragging: false, out int idx));
        Assert.Equal(2, idx);

        // Dragging cancels slow rename
        ctrl.OnPointerPressed(hitIndex: 3, clickCount: 1, wasCanvasFocused: true, wasSoleSelectedItem: true, modifiersHeld: false, inNameHitArea: true);
        Assert.False(ctrl.OnPointerReleased(releaseIndex: 3, dragStarted: true, modifiersHeld: false, out _));

        // Stale timer generation, selection change, focus loss, and Cancel() all prevent firing
        ctrl.OnPointerPressed(hitIndex: 4, clickCount: 1, wasCanvasFocused: true, wasSoleSelectedItem: true, modifiersHeld: false, inNameHitArea: true);
        Assert.True(ctrl.OnPointerReleased(releaseIndex: 4, dragStarted: false, modifiersHeld: false, out int gen2));
        Assert.False(ctrl.TryConsumeTimer(gen2 - 1, currentSelectedIndex: 4, currentSelectedCount: 1, isCanvasFocused: true, isDragging: false, out _));

        ctrl.OnPointerPressed(hitIndex: 4, clickCount: 1, wasCanvasFocused: true, wasSoleSelectedItem: true, modifiersHeld: false, inNameHitArea: true);
        Assert.True(ctrl.OnPointerReleased(releaseIndex: 4, dragStarted: false, modifiersHeld: false, out int gen3));
        Assert.False(ctrl.TryConsumeTimer(gen3, currentSelectedIndex: 5, currentSelectedCount: 1, isCanvasFocused: true, isDragging: false, out _));

        ctrl.OnPointerPressed(hitIndex: 4, clickCount: 1, wasCanvasFocused: true, wasSoleSelectedItem: true, modifiersHeld: false, inNameHitArea: true);
        Assert.True(ctrl.OnPointerReleased(releaseIndex: 4, dragStarted: false, modifiersHeld: false, out int gen4));
        Assert.False(ctrl.TryConsumeTimer(gen4, currentSelectedIndex: 4, currentSelectedCount: 1, isCanvasFocused: false, isDragging: false, out _));

        ctrl.OnPointerPressed(hitIndex: 4, clickCount: 1, wasCanvasFocused: true, wasSoleSelectedItem: true, modifiersHeld: false, inNameHitArea: true);
        Assert.True(ctrl.OnPointerReleased(releaseIndex: 4, dragStarted: false, modifiersHeld: false, out int gen5));
        ctrl.Cancel();
        Assert.False(ctrl.TryConsumeTimer(gen5, currentSelectedIndex: 4, currentSelectedCount: 1, isCanvasFocused: true, isDragging: false, out _));
    }

    [Fact]
    public void ThumbnailCache_EvictsLruAndPersistsOnDisk()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"se-thumb-test-{Environment.ProcessId}-{Guid.NewGuid():N}");
        try
        {
            var cache = new ThumbnailCache(maxMemoryBytes: 1500, diskCacheDir: dir);
            ulong k1 = ThumbnailCache.ComputeKey(@"C:\img1.png", 100, 128);
            ulong k2 = ThumbnailCache.ComputeKey(@"C:\img2.png", 100, 128);

            cache.Put(k1, new byte[1000]);
            cache.Put(k2, new byte[1000]); // Evicts k1 from memory LRU, kept on disk
            Assert.Equal(1, cache.MemoryCount);

            Assert.True(cache.TryGet(k1, out var loaded));
            Assert.Equal(1000, loaded.Length);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
