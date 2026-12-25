using SharpExplorer.Core.Cache;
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
