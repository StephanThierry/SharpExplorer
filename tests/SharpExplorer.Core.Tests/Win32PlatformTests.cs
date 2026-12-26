using SharpExplorer.Core.Cache;
using SharpExplorer.Core.Model;
using SharpExplorer.Platform.Abstractions;
using SharpExplorer.Platform.Windows;
using Xunit;

namespace SharpExplorer.Core.Tests;

public sealed class Win32PlatformTests
{
    [Fact]
    public async Task Win32FileEnumerator_ListsFilesDirectoriesAndCompletesPrefixes()
    {
        if (!OperatingSystem.IsWindows())
            return;

        string root = Path.Combine(Path.GetTempPath(), $"se-win32-enum-{Environment.ProcessId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "AlphaFolder"));
        Directory.CreateDirectory(Path.Combine(root, "ArchiveDir"));
        File.WriteAllText(Path.Combine(root, "hello.txt"), "hello world");

        try
        {
            var platform = new WindowsPlatformServices();
            var entries = new List<DirectoryEntryData>();

            var res = await platform.FileEnumerator.EnumerateDirectoryAsync(root, batch => entries.AddRange(batch), CancellationToken.None);
            Assert.True(res.Succeeded, res.ErrorMessage);
            Assert.Equal(3, entries.Count);
            Assert.Contains(entries, e => e.Name == "AlphaFolder" && (e.Flags & EntryFlags.Directory) != 0);
            Assert.Contains(entries, e => e.Name == "hello.txt" && (e.Flags & EntryFlags.Directory) == 0 && e.Size == 11);

            var completions = await platform.FileEnumerator.CompleteDirectoriesAsync(Path.Combine(root, "Al"), 8, includeHidden: false, CancellationToken.None);
            Assert.Single(completions);
            Assert.EndsWith("AlphaFolder", completions[0], StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Win32DriveProvider_FormatsNetworkShareLabels()
    {
        Assert.Equal(@"software (\\nas.protek.dk)", Win32DriveProvider.FormatNetworkShareLabel(@"\\nas.protek.dk\software"));
        Assert.Equal(@"Archive (\\nas.protek.dk)", Win32DriveProvider.FormatNetworkShareLabel(@"\\nas.protek.dk\Archive\"));
        Assert.Equal(@"\\nas.protek.dk", Win32DriveProvider.FormatNetworkShareLabel(@"\\nas.protek.dk"));
    }

    [Fact]
    public void ShellLaunchers_ExposePropertiesFallbackAndValidateNewItemNames()
    {
        IShellLauncher win = new Win32ShellLauncher();
        IShellLauncher posix = new SharpExplorer.Platform.Posix.PosixShellLauncher();
        Assert.NotNull(win);
        Assert.False(posix.ShowProperties("/tmp", nint.Zero, out string? posixErr));
        Assert.False(string.IsNullOrWhiteSpace(posixErr));

        Assert.Null(SharpExplorer.Core.Rename.BulkRenamePlanner.ValidateFileName("New Folder"));
        Assert.Null(SharpExplorer.Core.Rename.BulkRenamePlanner.ValidateFileName("notes.txt"));
        Assert.NotNull(SharpExplorer.Core.Rename.BulkRenamePlanner.ValidateFileName("bad:name.txt"));
        Assert.NotNull(SharpExplorer.Core.Rename.BulkRenamePlanner.ValidateFileName("CON"));
    }

    [Fact]
    public void Win32FileEnumerator_FormatsHumanReadableErrorMessages()
    {
        Assert.Equal(@"Folder does not exist: '\\nas\media\Photos'", Win32FileEnumerator.FormatWin32Error(67, @"\\nas\media\Photos"));
        Assert.Equal(@"Folder does not exist: 'C:\Missing'", Win32FileEnumerator.FormatWin32Error(3, @"C:\Missing"));
        Assert.Equal(@"Network path not found: '\\dead\share'", Win32FileEnumerator.FormatWin32Error(53, @"\\dead\share"));
        Assert.Equal(@"Access denied: 'C:\Secret'", Win32FileEnumerator.FormatWin32Error(5, @"C:\Secret"));
        Assert.Equal(@"Invalid folder path: 'C:\bad*path'", Win32FileEnumerator.FormatWin32Error(123, @"C:\bad*path"));
    }

    [Fact]
    public void ThumbnailCache_RecognizesSupportedImageExtensions()
    {
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension("jpg"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension(".JPEG"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension("png"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension(".webp"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension("bmp"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension("gif"));
        Assert.False(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension("pdf"));
        Assert.False(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension("zip"));
        Assert.False(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedImageExtension(""));
    }

    [Fact]
    public void AppSettings_LargeThumbnailScaleDefaultsAndClones()
    {
        var s = new SharpExplorer.Core.Settings.AppSettings();
        Assert.Equal(1.0, s.LargeThumbnailScale);
        s.LargeThumbnailScale = 3.0;
        Assert.Equal(3.0, s.Clone().LargeThumbnailScale);
    }

    [Fact]
    public void AppSettings_ShowPreviewPaneDefaultsAndClones()
    {
        var s = new SharpExplorer.Core.Settings.AppSettings();
        Assert.False(s.ShowPreviewPane);
        s.ShowPreviewPane = true;
        Assert.True(s.Clone().ShowPreviewPane);
    }

    [Fact]
    public void ThumbnailCache_RecognizesSupportedVideoExtensions()
    {
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedVideoExtension("mp4"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedVideoExtension(".MKV"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedVideoExtension("mov"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedVideoExtension(".webm"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedVideoExtension("avi"));
        Assert.False(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedVideoExtension("png"));
        Assert.False(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedVideoExtension("txt"));
        Assert.False(SharpExplorer.Core.Cache.ThumbnailCache.IsSupportedVideoExtension(""));
    }

    [Fact]
    public void VideoPreviewHelper_ParsesFfprobeAndComputesSampleTimestamps()
    {
        var meta = SharpExplorer.Core.Cache.VideoPreviewHelper.ParseFfprobeKeyValue(
            "codec_name=h264\nwidth=1920\nheight=1080\nduration=100.000000\n");
        Assert.Equal("h264", meta.Codec);
        Assert.Equal(1920, meta.Width);
        Assert.Equal(1080, meta.Height);
        Assert.Equal(100.0, meta.DurationSeconds, precision: 3);

        var ts = SharpExplorer.Core.Cache.VideoPreviewHelper.ComputeSampleTimestamps(
            100.0, SharpExplorer.Core.Cache.VideoPreviewHelper.DefaultSamplePercents);
        Assert.Equal([20.0, 40.0, 60.0, 80.0], ts);

        var fallback = SharpExplorer.Core.Cache.VideoPreviewHelper.ComputeSampleTimestamps(
            0.0, SharpExplorer.Core.Cache.VideoPreviewHelper.DefaultSamplePercents);
        Assert.Equal([2.0, 10.0, 30.0, 60.0], fallback);

        Assert.Equal("01:25", SharpExplorer.Core.Cache.VideoPreviewHelper.FormatTimestamp(85));
        Assert.Equal("01:02:03", SharpExplorer.Core.Cache.VideoPreviewHelper.FormatTimestamp(3723));
    }

    [Fact]
    public void AppSettings_ShowFolderSizeColumnsAlwaysDefaultsOffOnLoad()
    {
        var defaults = new SharpExplorer.Core.Settings.AppSettings();
        Assert.False(defaults.ShowFolderSizeColumns);

        string tmp = Path.Combine(Path.GetTempPath(), $"se-settings-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tmp, "{\"showFolderSizeColumns\": true}");
            var loaded = SharpExplorer.Core.Settings.SettingsStore.Load(tmp);
            Assert.False(loaded.ShowFolderSizeColumns);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [Fact]
    public void PreviewParsers_FormatsJsonCsvManifestAndPdfMetadata()
    {
        string? pretty = SharpExplorer.Core.Cache.PreviewParsers.TryFormatJson("{\"a\":1,\"b\":[2,3]}");
        Assert.NotNull(pretty);
        Assert.Contains("\n", pretty);
        Assert.Contains("\"a\": 1", pretty);

        string table = SharpExplorer.Core.Cache.PreviewParsers.FormatCsvPreview("Name,Size\nAlpha,12\nBeta,34");
        Assert.Contains("Name", table);
        Assert.Contains("│", table);
        Assert.Contains("─", table);
        Assert.Contains("Beta", table);

        var manifest = SharpExplorer.Core.Cache.PreviewParsers.ParsePluginManifest(
            "{\"id\":\"demo.ext\",\"extensions\":[\".xyz\"],\"executable\":\"demo.exe\",\"output\":\"text\"}");
        Assert.NotNull(manifest);
        Assert.Equal("demo.ext", manifest.Id);
        Assert.Contains(".xyz", manifest.Extensions);

        var pdfBytes = System.Text.Encoding.Latin1.GetBytes("%PDF-1.7\n/Type /Page\n/Type /Page\n/Title (Spec Doc)\n/Author (Alice)\n");
        var (ver, pages, info) = SharpExplorer.Core.Cache.PreviewParsers.ParsePdfMetadata(pdfBytes);
        Assert.Equal("1.7", ver);
        Assert.Equal("2+", pages);
        Assert.Equal("Spec Doc", info["Title"]);
        Assert.Equal("Alice", info["Author"]);

        byte[] xcf = [.. "gimp xcf v011\0"u8, 0, 0, 0x07, 0x80, 0, 0, 0x04, 0x38, 0, 0, 0, 0];
        var (xcfVer, xcfW, xcfH, xcfMode) = SharpExplorer.Core.Cache.PreviewParsers.ParseXcfHeader(xcf);
        Assert.Equal("v011", xcfVer);
        Assert.Equal(1920, xcfW);
        Assert.Equal(1080, xcfH);
        Assert.Equal("RGB", xcfMode);
    }

    [Fact]
    public void PreviewParsers_DecodesCp437AndUtf8NfoAsciiArtPreservingFormat()
    {
        Assert.True(SharpExplorer.Core.Cache.PreviewParsers.IsAsciiArtExtension("nfo"));
        Assert.True(SharpExplorer.Core.Cache.PreviewParsers.IsAsciiArtExtension(".DIZ"));
        Assert.True(SharpExplorer.Core.Cache.PreviewParsers.IsAsciiArtExtension("asc"));
        Assert.False(SharpExplorer.Core.Cache.PreviewParsers.IsAsciiArtExtension("txt"));

        // CP437 box + collision-prone 0xDB 0xB0 (looks like valid UTF-8 U+06F0) must decode as CP437
        byte[] cp437 =
        [
            0xC9, 0xCD, 0xBB, 0x0D, 0x0A, // ╔═╗\r\n
            0xDB, 0xB0, 0x20, 0x20, 0x41, // █░  A
        ];
        var (cpText, cpEnc) = SharpExplorer.Core.Cache.PreviewParsers.DecodeNfoBytes(cp437);
        Assert.Equal("CP437", cpEnc);
        Assert.Equal("╔═╗\n█░  A", cpText);

        // Genuine UTF-8 NFO with Unicode box-drawing must decode as UTF-8
        byte[] utf8 = System.Text.Encoding.UTF8.GetBytes("╔═╗\r\n║█║\r\n╚═╝");
        var (uText, uEnc) = SharpExplorer.Core.Cache.PreviewParsers.DecodeNfoBytes(utf8);
        Assert.Equal("UTF-8", uEnc);
        Assert.Equal("╔═╗\n║█║\n╚═╝", uText);

        // UTF-8 BOM stripped cleanly
        byte[] bomUtf8 = [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes("  Hi")];
        var (bText, bEnc) = SharpExplorer.Core.Cache.PreviewParsers.DecodeNfoBytes(bomUtf8);
        Assert.Equal("UTF-8", bEnc);
        Assert.Equal("  Hi", bText);

        // Leading spaces and 8-column tab stops preserved verbatim
        byte[] tabs = System.Text.Encoding.ASCII.GetBytes("  A\tB\n\tC");
        var (tText, tEnc) = SharpExplorer.Core.Cache.PreviewParsers.DecodeNfoBytes(tabs);
        Assert.Equal("ASCII", tEnc);
        Assert.Equal("  A     B\n        C", tText);
    }

    [Fact]
    public void ThumbnailCache_RecognizesSvgExtensions()
    {
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSvgExtension("svg"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSvgExtension(".SVG"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSvgExtension(".svgz"));
        Assert.False(SharpExplorer.Core.Cache.ThumbnailCache.IsSvgExtension("png"));
        Assert.False(SharpExplorer.Core.Cache.ThumbnailCache.IsSvgExtension("pdf"));
    }

    [Fact]
    public void Win32DriveProvider_ParsesAndDiffsDriveMasks()
    {
        // C: (bit 2), D: (bit 3), E: (bit 4), F: (bit 5)
        uint prev = (1u << 2) | (1u << 3) | (1u << 4);
        uint curr = (1u << 2) | (1u << 3) | (1u << 5);

        Assert.Equal(['C', 'D', 'E'], Win32DriveProvider.ParseDriveMask(prev));
        var (added, removed) = Win32DriveProvider.DiffDriveMasks(prev, curr);
        Assert.Equal(['F'], added);
        Assert.Equal(['E'], removed);
        Assert.Empty(Win32DriveProvider.ParseDriveMask(0));
    }

    [Fact]
    public void Win32DriveProvider_ExtractsSmbServer_And_SkipsVirtualRedirectors()
    {
        Assert.Equal("nas.protek.dk", Win32DriveProvider.TryExtractSmbServer(@"\\nas.protek.dk\software"));
        Assert.Equal("fileserver", Win32DriveProvider.TryExtractSmbServer(@"\\fileserver\share\sub"));
        Assert.Null(Win32DriveProvider.TryExtractSmbServer(@"\\wsl.localhost\Ubuntu"));
        Assert.Null(Win32DriveProvider.TryExtractSmbServer(@"\\wsl$\Debian"));
        Assert.Null(Win32DriveProvider.TryExtractSmbServer(@"\\host@SSL\DavWWWRoot"));
        Assert.Null(Win32DriveProvider.TryExtractSmbServer(@"C:\Users"));
        Assert.Null(Win32DriveProvider.TryExtractSmbServer(null));
    }

    [Fact]
    public void DriveSpaceFormatter_And_Win32FileEnumerator_HandleOfflineNetworkDrives()
    {
        var drives = new[]
        {
            new DriveModel('Z', @"Z:\", @"share (\\nas)", "SMB", 1_000_000, 500_000, DriveKind.Network, IsOffline: true),
        };
        Assert.Null(DriveSpaceFormatter.FormatTreeDriveSpace(drives, @"Z:\", showSpace: true, freeOfTotal: false));

        Assert.Contains("no longer available", Win32FileEnumerator.FormatWin32Error(55, @"Z:\"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("offline", Win32FileEnumerator.FormatWin32Error(1222, @"Z:\"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("cannot be reached", Win32FileEnumerator.FormatWin32Error(1231, @"Z:\"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("cannot be reached", Win32FileEnumerator.FormatWin32Error(1232, @"Z:\"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ThumbnailPriorityQueue_PrioritizesLatestViewport_And_PrunesScrolledPast()
    {
        var q = new SharpExplorer.Core.Cache.ThumbnailPriorityQueue();
        var paneA = new object();
        static void Noop() { }

        // Render pass 1 at top (items 1..5)
        long g1 = q.BeginViewportPass(paneA);
        for (int i = 1; i <= 5; i++)
            Assert.True(q.MarkVisibleAndEnqueue(new((ulong)i, $"f{i}.jpg", 240, g1, i, paneA, Noop, false, false)));
        Assert.Empty(q.EndViewportPass(paneA));
        Assert.Equal(5, q.PendingCount);

        // User scrolls to bottom (items 90..92) -> 1..5 must be pruned immediately
        long g2 = q.BeginViewportPass(paneA);
        Assert.True(q.MarkVisibleAndEnqueue(new(92, "f92.jpg", 240, g2, 2, paneA, Noop, false, false)));
        Assert.True(q.MarkVisibleAndEnqueue(new(90, "f90.jpg", 240, g2, 0, paneA, Noop, false, false)));
        Assert.True(q.MarkVisibleAndEnqueue(new(91, "f91.jpg", 240, g2, 1, paneA, Noop, false, false)));
        Assert.Empty(q.EndViewportPass(paneA));
        Assert.Equal(3, q.PendingCount);

        // Dequeued in visual order 90, 91, 92
        Assert.True(q.TryDequeueNext(out var d1)); Assert.Equal(90UL, d1.Key);
        Assert.True(q.TryDequeueNext(out var d2)); Assert.Equal(91UL, d2.Key);
        Assert.True(q.TryDequeueNext(out var d3)); Assert.Equal(92UL, d3.Key);
        Assert.False(q.TryDequeueNext(out _));
    }

    [Fact]
    public void ThumbnailPriorityQueue_CancelsOffScreenVideoOnly_And_IsolatesOwners()
    {
        var q = new SharpExplorer.Core.Cache.ThumbnailPriorityQueue();
        var paneA = new object();
        var paneB = new object();
        static void Noop() { }

        // Start active video (10) and image (11) on paneA
        long g1 = q.BeginViewportPass(paneA);
        q.MarkVisibleAndEnqueue(new(10, "v10.mp4", 240, g1, 0, paneA, Noop, IsVideo: true, IsSvg: false));
        q.MarkVisibleAndEnqueue(new(11, "i11.jpg", 240, g1, 1, paneA, Noop, IsVideo: false, IsSvg: false));
        q.MarkVisibleAndEnqueue(new(12, "v12.mp4", 240, g1, 2, paneA, Noop, IsVideo: true, IsSvg: false));
        q.EndViewportPass(paneA);

        Assert.True(q.TryDequeueNext(out _)); // 10 active video
        Assert.True(q.TryDequeueNext(out _)); // 11 active image
        Assert.True(q.TryDequeueNext(out _)); // 12 active video

        // Scroll paneA so only video 12 stays visible -> only video 10 must be cancelled
        long g2 = q.BeginViewportPass(paneA);
        q.MarkVisibleAndEnqueue(new(12, "v12.mp4", 240, g2, 0, paneA, Noop, IsVideo: true, IsSvg: false));
        var cancelled = q.EndViewportPass(paneA);
        Assert.Equal([10UL], cancelled);

        // Multi-pane isolation: pending 20 on paneA and 21 on paneB -> ClearOwner(paneA) keeps 21
        long g3 = q.BeginViewportPass(paneA);
        q.MarkVisibleAndEnqueue(new(20, "a20.jpg", 240, g3, 0, paneA, Noop, false, false));
        q.EndViewportPass(paneA);
        long g4 = q.BeginViewportPass(paneB);
        q.MarkVisibleAndEnqueue(new(21, "b21.jpg", 240, g4, 0, paneB, Noop, false, false));
        q.EndViewportPass(paneB);

        Assert.Equal(2, q.PendingCount);
        q.ClearOwner(paneA);
        Assert.Equal(1, q.PendingCount);
        Assert.True(q.TryDequeueNext(out var kept));
        Assert.Equal(21UL, kept.Key);
    }

    [Fact]
    public void ImageOrientationReader_ParsesJpegPngWebP_And_MapsAll8Orientations()
    {
        static byte[] BuildTiff(bool littleEndian, ushort orientation)
        {
            byte[] t = new byte[8 + 2 + 12];
            if (littleEndian)
            {
                t[0] = (byte)'I'; t[1] = (byte)'I';
                t[2] = 0x2A; t[3] = 0x00;
                t[4] = 8;
                t[8] = 1; // 1 entry
                t[10] = 0x12; t[11] = 0x01; // tag 0x0112
                t[12] = 3; // SHORT
                t[14] = 1; // count 1
                t[18] = (byte)(orientation & 0xFF); t[19] = (byte)(orientation >> 8);
            }
            else
            {
                t[0] = (byte)'M'; t[1] = (byte)'M';
                t[2] = 0x00; t[3] = 0x2A;
                t[7] = 8;
                t[9] = 1; // 1 entry
                t[10] = 0x01; t[11] = 0x12; // tag 0x0112
                t[13] = 3; // SHORT
                t[17] = 1; // count 1
                t[18] = (byte)(orientation >> 8); t[19] = (byte)(orientation & 0xFF);
            }
            return t;
        }

        // JPEG APP1 (little-endian orientation 6)
        byte[] tiff6 = BuildTiff(littleEndian: true, orientation: 6);
        int jpegSegLen = 2 + 6 + tiff6.Length;
        byte[] jpegLe = [0xFF, 0xD8, 0xFF, 0xE1, (byte)(jpegSegLen >> 8), (byte)(jpegSegLen & 0xFF), .. "Exif\0\0"u8, .. tiff6, 0xFF, 0xDA];
        using (var ms = new MemoryStream(jpegLe))
        {
            Assert.Equal(6, SharpExplorer.Core.Cache.ImageOrientationReader.ReadOrientation(ms));
            Assert.Equal(0, ms.Position);
        }

        // JPEG APP1 (big-endian orientation 8)
        byte[] tiff8 = BuildTiff(littleEndian: false, orientation: 8);
        jpegSegLen = 2 + 6 + tiff8.Length;
        byte[] jpegBe = [0xFF, 0xD8, 0xFF, 0xE1, (byte)(jpegSegLen >> 8), (byte)(jpegSegLen & 0xFF), .. "Exif\0\0"u8, .. tiff8, 0xFF, 0xDA];
        Assert.Equal(8, SharpExplorer.Core.Cache.ImageOrientationReader.ParseOrientationFromHeader(jpegBe));

        // PNG eXIf (orientation 3)
        byte[] tiff3 = BuildTiff(littleEndian: true, orientation: 3);
        byte[] png =
        [
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0, 0, 0, (byte)tiff3.Length, (byte)'e', (byte)'X', (byte)'I', (byte)'f',
            .. tiff3, 0, 0, 0, 0
        ];
        Assert.Equal(3, SharpExplorer.Core.Cache.ImageOrientationReader.ParseOrientationFromHeader(png));

        // WebP EXIF (orientation 6)
        byte[] webpExif = [.. "Exif\0\0"u8, .. tiff6];
        byte[] webp =
        [
            .. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8,
            .. "EXIF"u8, (byte)webpExif.Length, 0, 0, 0,
            .. webpExif
        ];
        Assert.Equal(6, SharpExplorer.Core.Cache.ImageOrientationReader.ParseOrientationFromHeader(webp));

        // Non-EXIF returns 1
        Assert.Equal(1, SharpExplorer.Core.Cache.ImageOrientationReader.ParseOrientationFromHeader("hello world"u8));

        // Dimension & corner mapping checks on 4x2 grid
        Assert.Equal((2, 4), SharpExplorer.Core.Cache.ImageOrientationReader.GetOrientedDimensions(6, 4, 2));
        Assert.Equal((2, 4), SharpExplorer.Core.Cache.ImageOrientationReader.GetOrientedDimensions(8, 4, 2));
        Assert.Equal((4, 2), SharpExplorer.Core.Cache.ImageOrientationReader.GetOrientedDimensions(3, 4, 2));

        // Orientation 6 (90° CW): (0,0)->(1,0), (3,0)->(1,3), (0,1)->(0,0)
        Assert.Equal((1, 0), SharpExplorer.Core.Cache.ImageOrientationReader.MapPixel(6, 0, 0, 4, 2));
        Assert.Equal((1, 3), SharpExplorer.Core.Cache.ImageOrientationReader.MapPixel(6, 3, 0, 4, 2));
        Assert.Equal((0, 0), SharpExplorer.Core.Cache.ImageOrientationReader.MapPixel(6, 0, 1, 4, 2));

        // Orientation 8 (270° CW): (0,0)->(0,3), (3,0)->(0,0), (0,1)->(1,3)
        Assert.Equal((0, 3), SharpExplorer.Core.Cache.ImageOrientationReader.MapPixel(8, 0, 0, 4, 2));
        Assert.Equal((0, 0), SharpExplorer.Core.Cache.ImageOrientationReader.MapPixel(8, 3, 0, 4, 2));
        Assert.Equal((1, 3), SharpExplorer.Core.Cache.ImageOrientationReader.MapPixel(8, 0, 1, 4, 2));
    }

    [Fact]
    public void GroupedLayoutMap_HandlesDetailsAndGridCollapseBinarySearchAndStep()
    {
        var map = new SharpExplorer.Core.Listing.GroupedLayoutMap();
        var groups = new List<SharpExplorer.Core.Listing.GroupHeader>
        {
            new("Folders", 0, 3),
            new("Images", 3, 4),
        };
        var collapsed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Details expanded: 2 headers (60px) + 7 items * 28px = 256px
        map.RebuildDetails(groups, collapsed, rowHeight: 28, queuedArrivalCount: 0);
        Assert.Equal(256.0, map.TotalHeight, precision: 2);
        Assert.True(map.DetailsRows[0].IsHeader);
        Assert.Equal(0, map.FindDetailsRowIndexAtY(10));
        Assert.Equal(1, map.FindDetailsRowIndexAtY(35));
        Assert.Equal(4, map.FindDetailsRowIndexAtY(120)); // Images header

        // Collapse Folders: skips 0,1,2 -> StepVisibleItem from 2 jumps straight to 3
        collapsed.Add("Folders");
        map.RebuildDetails(groups, collapsed, rowHeight: 28, queuedArrivalCount: 0);
        Assert.Equal(60 + 4 * 28, map.TotalHeight, precision: 2);
        Assert.Null(map.GetDetailsItemY(0));
        Assert.NotNull(map.GetDetailsItemY(3));
        Assert.Equal(3, map.StepVisibleItem(2, +1, 7));

        // Grid hit-test & collapse
        collapsed.Clear();
        map.RebuildGrid(groups, collapsed, cols: 2, pad: 8, tileH: 100, gap: 8, queuedArrivalCount: 0);
        Assert.NotNull(map.GetGridItemPosition(0, 2, 8, 120, 100, 8));
        map.HitTestGrid(20, 12, 2, 8, 120, 100, 8, out int hdrHit, out int itemHit);
        Assert.Equal(0, hdrHit);
        Assert.Equal(-1, itemHit);
        Assert.True(map.TotalHeight > 400);
    }

    [Fact]
    public void DeviceEjectService_ProtectsSystemDrive_And_FormatsVetoMessages()
    {
        var sysLetter = char.ToUpperInvariant(Environment.SystemDirectory[0]);
        var sysDrive = new DriveModel(sysLetter, $"{sysLetter}:\\", "OS", "NTFS", 100, 50, DriveKind.Fixed);
        var usbDrive = new DriveModel('F', @"F:\", "USB", "exFAT", 100, 50, DriveKind.Removable);
        var netDrive = new DriveModel('Z', @"Z:\", "NAS", "SMB", 100, 50, DriveKind.Network);

        Assert.False(DeviceEjectService.CanEjectDrive(sysDrive));
        Assert.True(DeviceEjectService.CanEjectDrive(usbDrive));
        Assert.False(DeviceEjectService.CanEjectDrive(netDrive));

        Assert.Contains("open handle", DeviceEjectService.FormatVetoMessage(6, "notepad.exe"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("service", DeviceEjectService.FormatVetoMessage(7, "Search"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("restart", DeviceEjectService.FormatVetoMessage(4, null), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("veto code 99", DeviceEjectService.FormatVetoMessage(99, null), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ThumbnailCache_VerifiesFnvHeader_RejectsCorruption_And_ClearsDisk()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"se-tcache-{Guid.NewGuid():N}");
        try
        {
            var cache = new SharpExplorer.Core.Cache.ThumbnailCache(1024 * 1024, dir, cacheInMemory: false);
            ulong k = SharpExplorer.Core.Cache.ThumbnailCache.ComputeKey(@"C:\Photos\pic.jpg", 12345, 240);
            byte[] payload = [1, 2, 3, 4, 5, 6, 7, 8];
            cache.Put(k, payload);

            Assert.True(cache.TryGet(k, out byte[] got));
            Assert.Equal(payload, got);
            Assert.Equal(1, cache.GetDiskCacheStats().FileCount);

            // Corrupt 1 byte on disk -> TryGet must reject AND auto-delete the corrupt file
            string file = Path.Combine(dir, $"{k:x16}.th");
            byte[] raw = File.ReadAllBytes(file);
            raw[^1] ^= 0xFF;
            File.WriteAllBytes(file, raw);

            Assert.False(cache.TryGet(k, out _));
            Assert.False(File.Exists(file));

            cache.Put(k, payload);
            cache.ClearDiskCache();
            Assert.Equal(0, cache.GetDiskCacheStats().FileCount);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void SidebarGroupStore_And_ParseLibraryMsXml_WorkCorrectly()
    {
        var store = new SidebarGroupStore();
        store.AddGroup("Work");
        Assert.True(store.AddPath("Work", @"D:\Work\Alpha"));
        Assert.False(store.AddPath("Work", @"d:/work/alpha/")); // dedup
        Assert.Equal(1, store.FollowMoveOrRename(@"D:\Work\Alpha", @"D:\Work\Beta"));
        Assert.Equal(@"D:\Work\Beta", store.Groups[0].Paths[0]);
        Assert.True(store.ToggleCollapsed("Work"));
        Assert.True(store.Groups[0].Collapsed);
        Assert.True(store.RenameGroup("Work", "Clients"));
        Assert.Equal("Clients", store.Groups[0].Name);
        Assert.True(store.RemovePath("Clients", @"D:\Work\Beta"));
        Assert.True(store.RemoveGroup("Clients"));
        Assert.Empty(store.Groups);

        const string libXml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <libraryDescription xmlns="http://schemas.microsoft.com/windows/2009/library">
              <searchConnectorDescriptionList>
                <searchConnectorDescription>
                  <simpleLocation>
                    <url>knownfolder:{FDD39AD0-238F-46AF-ADB4-6C85480369C7}</url>
                  </simpleLocation>
                </searchConnectorDescription>
              </searchConnectorDescriptionList>
            </libraryDescription>
            """;
        string? resolved = SyncRootDiscovery.ParseLibraryMsXml(libXml, guid => guid.Contains("FDD39AD0") ? @"C:\Users\Demo\Documents" : null);
        Assert.Equal(@"C:\Users\Demo\Documents", resolved);
    }

    [Fact]
    public void FolderGalleryLayout_ComputeCellRects_HandlesCountsZeroThroughFour()
    {
        Assert.Empty(FolderGalleryLayout.ComputeCellRects(0, 0, 0, 200, 140, 4));
        Assert.Empty(FolderGalleryLayout.ComputeCellRects(2, 0, 0, 0, 140, 4));

        var one = FolderGalleryLayout.ComputeCellRects(1, 10, 20, 200, 140, 4);
        Assert.Single(one);
        Assert.Equal(new GalleryRect(10, 20, 200, 140), one[0]);

        var two = FolderGalleryLayout.ComputeCellRects(2, 0, 0, 204, 140, 4);
        Assert.Equal(2, two.Length);
        Assert.Equal(100, two[0].Width, 3);
        Assert.Equal(100, two[1].Width, 3);
        Assert.Equal(104, two[1].X, 3);
        Assert.Equal(140, two[0].Height, 3);
        Assert.Equal(140, two[1].Height, 3);

        var three = FolderGalleryLayout.ComputeCellRects(3, 0, 0, 204, 144, 4);
        Assert.Equal(3, three.Length);
        Assert.Equal(116, three[0].Width, 3); // 200 * 0.58
        Assert.Equal(144, three[0].Height, 3);
        Assert.Equal(84, three[1].Width, 3);
        Assert.Equal(70, three[1].Height, 3);
        Assert.Equal(74, three[2].Y, 3);
        Assert.Equal(70, three[2].Height, 3);

        var four = FolderGalleryLayout.ComputeCellRects(4, 0, 0, 204, 144, 4);
        Assert.Equal(4, four.Length);
        Assert.Equal(100, four[0].Width, 3);
        Assert.Equal(70, four[0].Height, 3);
        Assert.Equal(104, four[1].X, 3);
        Assert.Equal(74, four[2].Y, 3);
        Assert.Equal(104, four[3].X, 3);
        Assert.Equal(74, four[3].Y, 3);
    }

    [Fact]
    public void FolderGalleryLayout_ComputeCenterCropSourceRect_MatchesDestAspectRatio()
    {
        // Landscape source into square dest
        var c1 = FolderGalleryLayout.ComputeCenterCropSourceRect(400, 200, 100, 100);
        Assert.Equal(100, c1.X, 3);
        Assert.Equal(0, c1.Y, 3);
        Assert.Equal(200, c1.Width, 3);
        Assert.Equal(200, c1.Height, 3);

        // Portrait source into landscape dest
        var c2 = FolderGalleryLayout.ComputeCenterCropSourceRect(200, 400, 200, 100);
        Assert.Equal(0, c2.X, 3);
        Assert.Equal(150, c2.Y, 3);
        Assert.Equal(200, c2.Width, 3);
        Assert.Equal(100, c2.Height, 3);

        // Equal aspect ratio returns full source rect
        var c3 = FolderGalleryLayout.ComputeCenterCropSourceRect(300, 150, 200, 100);
        Assert.Equal(new GalleryRect(0, 0, 300, 150), c3);
    }

    [Fact]
    public void ThumbnailPriorityQueue_EndViewportPass_CancelsOffScreenFolderScan()
    {
        var q = new ThumbnailPriorityQueue();
        var owner = new object();

        long gen1 = q.BeginViewportPass(owner);
        Assert.True(q.MarkVisibleAndEnqueue(new ThumbnailWorkItem(
            Key: 42UL,
            FullPath: @"D:\Photos\Vacation",
            TargetWidth: 180,
            Generation: gen1,
            VisualOrder: 0,
            Owner: owner,
            OnReady: () => { },
            IsVideo: false,
            IsSvg: false,
            IsFolder: true)));
        Assert.Empty(q.EndViewportPass(owner));

        Assert.True(q.TryDequeueNext(out var dequeued));
        Assert.True(dequeued.IsFolder);
        Assert.Equal(42UL, dequeued.Key);

        // Next viewport pass omits folder 42 -> should flag active folder scan for cancellation
        _ = q.BeginViewportPass(owner);
        var cancelled = q.EndViewportPass(owner);
        Assert.Contains(42UL, cancelled);
    }

    [Fact]
    public void VideoPreviewHelper_ComputeGridThumbnailTimestamp_UsesTenSecondsOrMidpointForShortClips()
    {
        Assert.Equal(10.0, VideoPreviewHelper.ComputeGridThumbnailTimestamp(0.0), 3);
        Assert.Equal(10.0, VideoPreviewHelper.ComputeGridThumbnailTimestamp(120.0), 3);
        Assert.Equal(10.0, VideoPreviewHelper.ComputeGridThumbnailTimestamp(10.0), 3);
        Assert.Equal(3.0, VideoPreviewHelper.ComputeGridThumbnailTimestamp(6.0), 3);
        Assert.Equal(0.0, VideoPreviewHelper.ComputeGridThumbnailTimestamp(0.05), 3);
    }
}
