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
    public void ThumbnailCache_RecognizesSvgExtensions()
    {
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSvgExtension("svg"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSvgExtension(".SVG"));
        Assert.True(SharpExplorer.Core.Cache.ThumbnailCache.IsSvgExtension(".svgz"));
        Assert.False(SharpExplorer.Core.Cache.ThumbnailCache.IsSvgExtension("png"));
        Assert.False(SharpExplorer.Core.Cache.ThumbnailCache.IsSvgExtension("pdf"));
    }
}
