using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using SharpExplorer.Archives;
using SharpExplorer.Core.Cache;
using SharpExplorer.Core.Model;

namespace SharpExplorer.App.Services;

public sealed record PreviewPluginInfo(
    string Id,
    string Name,
    IReadOnlyList<string> Extensions,
    bool IsExternal,
    bool IsEnabled,
    string? DirectoryPath);

public sealed class PreviewResult
{
    public string? Text { get; init; }
    public bool PreserveFormatting { get; init; }
    public byte[]? ImageBytes { get; init; }
    public List<(string Label, string Value, bool Mono)> ExtraMeta { get; } = [];
    public string? IconData { get; init; }
    public string? IconColorHex { get; init; }
    public string? FallbackMessage { get; init; }
    public int PageCount { get; init; } = 1;
    public int CurrentPage { get; init; } = 1;
}

public interface IPreviewPlugin
{
    string Id { get; }
    string Name { get; }
    IReadOnlyList<string> Extensions { get; }
    bool IsExternal => false;
    bool OutputsImage => false;
    string? DirectoryPath => null;
    bool CanHandle(string extension);
    Task<PreviewResult?> LoadAsync(string fullPath, string extension, long modifiedUtcTicks, CancellationToken ct);
    Task<PreviewResult?> LoadAsync(string fullPath, string extension, long modifiedUtcTicks, int pageNumber, int maxWidthPx, CancellationToken ct)
        => LoadAsync(fullPath, extension, modifiedUtcTicks, ct);
}

/// <summary>
/// Lazy, zero-startup-cost preview plugin registry.
/// Built-in plugins incur zero I/O or DLL loading at app launch.
/// External plugin manifests in `%LocalAppData%\SharpExplorer\plugins\*\plugin.json`
/// are discovered only on the first Preview Pane lookup.
/// </summary>
public sealed class PreviewPluginHost
{
    private readonly List<IPreviewPlugin> _builtIn;
    private List<IPreviewPlugin>? _external;
    private readonly object _initLock = new();

    public PreviewPluginHost(VideoPreviewService videoPreview)
    {
        _builtIn =
        [
            new ArchivePreviewPlugin(),
            new OfficePreviewPlugin(),
            new StructuredTextPreviewPlugin(),
            new AudioPreviewPlugin(videoPreview),
            new PdfPreviewPlugin(),
            new XcfPreviewPlugin(),
            new NfoPreviewPlugin(),
            new PlainTextPreviewPlugin(),
        ];
    }

    public IPreviewPlugin? FindPlugin(string? extension, IReadOnlyCollection<string>? disabledIds = null)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return null;

        string ext = extension.TrimStart('.').ToLowerInvariant();
        if (ext.Length == 0) return null;

        static bool IsDisabled(string id, IReadOnlyCollection<string>? disabled)
        {
            if (disabled is null || disabled.Count == 0) return false;
            foreach (var d in disabled)
                if (string.Equals(d, id, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        // External user plugins override built-in handlers
        var externals = EnsureExternalLoaded();
        for (int i = 0; i < externals.Count; i++)
            if (!IsDisabled(externals[i].Id, disabledIds) && externals[i].CanHandle(ext))
                return externals[i];

        for (int i = 0; i < _builtIn.Count; i++)
            if (!IsDisabled(_builtIn[i].Id, disabledIds) && _builtIn[i].CanHandle(ext))
                return _builtIn[i];

        return null;
    }

    public IPreviewPlugin? FindImagePlugin(string? extension, IReadOnlyCollection<string>? disabledIds = null)
    {
        var plugin = FindPlugin(extension, disabledIds);
        return plugin is { IsExternal: true, OutputsImage: true } ? plugin : null;
    }

    public IReadOnlyList<PreviewPluginInfo> ListPlugins(IReadOnlyCollection<string>? disabledIds = null)
    {
        static bool IsDisabled(string id, IReadOnlyCollection<string>? disabled)
        {
            if (disabled is null || disabled.Count == 0) return false;
            foreach (var d in disabled)
                if (string.Equals(d, id, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        var result = new List<PreviewPluginInfo>();
        var externals = EnsureExternalLoaded();
        for (int i = 0; i < externals.Count; i++)
        {
            var p = externals[i];
            result.Add(new PreviewPluginInfo(p.Id, p.Name, p.Extensions, IsExternal: true, IsEnabled: !IsDisabled(p.Id, disabledIds), p.DirectoryPath));
        }
        for (int i = 0; i < _builtIn.Count; i++)
        {
            var p = _builtIn[i];
            result.Add(new PreviewPluginInfo(p.Id, p.Name, p.Extensions, IsExternal: false, IsEnabled: !IsDisabled(p.Id, disabledIds), DirectoryPath: null));
        }
        return result;
    }

    public void ReloadExternalPlugins()
    {
        lock (_initLock)
            _external = null;
    }

    private List<IPreviewPlugin> EnsureExternalLoaded()
    {
        lock (_initLock)
        {
            if (_external is not null) return _external;
            var list = new List<IPreviewPlugin>();
            try
            {
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string pluginsRoot = Path.Combine(localApp, "SharpExplorer", "plugins");
                if (Directory.Exists(pluginsRoot))
                {
                    foreach (string manifestPath in Directory.EnumerateFiles(pluginsRoot, "plugin.json", SearchOption.AllDirectories))
                    {
                        try
                        {
                            string json = File.ReadAllText(manifestPath);
                            var manifest = PreviewParsers.ParsePluginManifest(json);
                            if (manifest is null) continue;
                            string? dir = Path.GetDirectoryName(manifestPath);
                            if (string.IsNullOrEmpty(dir)) continue;
                            list.Add(new ExternalProcessPreviewPlugin(manifest, dir));
                        }
                        catch
                        {
                            // Ignore malformed plugin manifests
                        }
                    }
                }
            }
            catch
            {
                // Keep empty external list
            }
            _external = list;
            return _external;
        }
    }

    private sealed class ExternalProcessPreviewPlugin : IPreviewPlugin
    {
        private readonly ExternalPreviewPluginManifest _manifest;
        private readonly string _pluginDir;
        private readonly HashSet<string> _exts;

        public ExternalProcessPreviewPlugin(ExternalPreviewPluginManifest manifest, string pluginDir)
        {
            _manifest = manifest;
            _pluginDir = pluginDir;
            _exts = new HashSet<string>(
                manifest.Extensions.Select(e => e.TrimStart('.').ToLowerInvariant()),
                StringComparer.OrdinalIgnoreCase);
        }

        public string Id => _manifest.Id;
        public string Name => string.IsNullOrWhiteSpace(_manifest.Name) ? _manifest.Id : _manifest.Name;
        public IReadOnlyList<string> Extensions => _manifest.Extensions;
        public bool IsExternal => true;
        public bool OutputsImage => string.Equals(_manifest.Output, "image", StringComparison.OrdinalIgnoreCase);
        public string? DirectoryPath => _pluginDir;
        public bool CanHandle(string extension) => _exts.Contains(extension.TrimStart('.'));

        public Task<PreviewResult?> LoadAsync(string fullPath, string extension, long modifiedUtcTicks, CancellationToken ct)
            => LoadAsync(fullPath, extension, modifiedUtcTicks, pageNumber: 1, maxWidthPx: 960, ct);

        public async Task<PreviewResult?> LoadAsync(string fullPath, string extension, long modifiedUtcTicks, int pageNumber, int maxWidthPx, CancellationToken ct)
        {
            string exe = Path.IsPathRooted(_manifest.Executable)
                ? _manifest.Executable
                : Path.Combine(_pluginDir, _manifest.Executable);
            if (!File.Exists(exe))
                return new PreviewResult { FallbackMessage = $"Plugin executable not found: {_manifest.Executable}" };

            int safePage = Math.Max(1, pageNumber);
            int safeWidth = Math.Clamp(maxWidthPx, 120, 4096);

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = _pluginDir,
            };
            foreach (var arg in _manifest.Args)
            {
                string expanded = arg
                    .Replace("{path}", fullPath, StringComparison.OrdinalIgnoreCase)
                    .Replace("{page}", safePage.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
                    .Replace("{maxWidth}", safeWidth.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
                psi.ArgumentList.Add(expanded);
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_manifest.TimeoutSeconds, 2, 30)));
            var linkedCt = timeoutCts.Token;

            using var proc = Process.Start(psi);
            if (proc is null) return null;
            using var killReg = linkedCt.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });

            using var ms = new MemoryStream(16 * 1024);
            var outTask = proc.StandardOutput.BaseStream.CopyToAsync(ms, linkedCt);
            var errTask = proc.StandardError.ReadToEndAsync(linkedCt);
            await Task.WhenAll(outTask, proc.WaitForExitAsync(linkedCt)).ConfigureAwait(false);
            string errText = await errTask.ConfigureAwait(false);

            if (proc.ExitCode != 0 || ms.Length == 0)
            {
                string? firstErrLine = errText
                    .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                    .FirstOrDefault()?.Trim();
                string msg = !string.IsNullOrWhiteSpace(firstErrLine)
                    ? $"Plugin error ({_manifest.Id}): {firstErrLine}"
                    : $"Plugin returned no preview output (exit {proc.ExitCode}).";
                return new PreviewResult { FallbackMessage = msg };
            }

            int pageCount = 1;
            foreach (string line in errText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                const string prefix = "SHARPEXPLORER_PAGES=";
                if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(line[prefix.Length..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedPages)
                    && parsedPages >= 1)
                {
                    pageCount = parsedPages;
                    break;
                }
            }

            byte[] data = ms.ToArray();
            if (OutputsImage)
                return new PreviewResult { ImageBytes = data, PageCount = pageCount, CurrentPage = Math.Min(safePage, pageCount) };

            return new PreviewResult { Text = Encoding.UTF8.GetString(data), PageCount = pageCount, CurrentPage = Math.Min(safePage, pageCount) };
        }
    }

    private sealed class ArchivePreviewPlugin : IPreviewPlugin
    {
        private static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
            { "zip", "tar", "gz", "tgz", "7z", "rar", "bz2", "xz" };

        public string Id => "builtin.archive";
        public string Name => "Archive Contents";
        public IReadOnlyList<string> Extensions => ["zip", "tar", "gz", "tgz", "7z", "rar", "bz2", "xz"];
        public bool CanHandle(string extension) => Exts.Contains(extension.TrimStart('.'));

        public Task<PreviewResult?> LoadAsync(string fullPath, string extension, long modifiedUtcTicks, CancellationToken ct)
        {
            return Task.Run<PreviewResult?>(() =>
            {
                try
                {
                    var entries = ArchiveBrowser.ListEntries(fullPath);
                    long totalBytes = 0;
                    var sb = new StringBuilder();
                    int shown = 0;
                    foreach (var e in entries)
                    {
                        if (ct.IsCancellationRequested) return null;
                        if (!e.IsDirectory) totalBytes += Math.Max(0, e.Size);
                        if (shown < 80)
                        {
                            string sizeLabel = e.IsDirectory ? "<DIR>" : DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, e.Size));
                            sb.AppendLine($"{sizeLabel,9}  {e.Name}");
                            shown++;
                        }
                    }
                    if (entries.Count > shown)
                        sb.AppendLine($"{Environment.NewLine}… ({entries.Count - shown:N0} more items)");

                    var res = new PreviewResult
                    {
                        Text = entries.Count == 0 ? "Empty archive." : sb.ToString().TrimEnd(),
                        IconData = "M21 8V21H3V8M1 3H23V8H1ZM10 12H14",
                        IconColorHex = "#F59E0B",
                    };
                    res.ExtraMeta.Add(("Items", $"{entries.Count:N0}", true));
                    res.ExtraMeta.Add(("Unpacked", DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, totalBytes)), true));
                    return res;
                }
                catch (Exception ex)
                {
                    return new PreviewResult { FallbackMessage = $"Archive preview unavailable: {ex.Message}" };
                }
            }, ct);
        }
    }

    private sealed class OfficePreviewPlugin : IPreviewPlugin
    {
        private static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
            { "docx", "xlsx", "pptx" };

        public string Id => "builtin.office";
        public string Name => "Office Documents";
        public IReadOnlyList<string> Extensions => ["docx", "xlsx", "pptx"];
        public bool CanHandle(string extension) => Exts.Contains(extension.TrimStart('.'));

        public Task<PreviewResult?> LoadAsync(string fullPath, string extension, long modifiedUtcTicks, CancellationToken ct)
        {
            return Task.Run<PreviewResult?>(() =>
            {
                try
                {
                    string? text = PreviewParsers.ExtractOfficeText(fullPath, extension);
                    if (string.IsNullOrWhiteSpace(text))
                        return new PreviewResult { FallbackMessage = "No extractable text found in document." };

                    return new PreviewResult
                    {
                        Text = text,
                        IconData = "M14 2H6A2 2 0 0 0 4 4V20A2 2 0 0 0 6 22H18A2 2 0 0 0 20 20V8ZM14 2V8H20M8 13H16M8 17H13",
                        IconColorHex = extension.Equals("xlsx", StringComparison.OrdinalIgnoreCase) ? "#10B981"
                            : (extension.Equals("pptx", StringComparison.OrdinalIgnoreCase) ? "#F97316" : "#3B82F6"),
                    };
                }
                catch (Exception ex)
                {
                    return new PreviewResult { FallbackMessage = $"Document preview unavailable: {ex.Message}" };
                }
            }, ct);
        }
    }

    private sealed class StructuredTextPreviewPlugin : IPreviewPlugin
    {
        public string Id => "builtin.structured";
        public string Name => "JSON / CSV / TSV";
        public IReadOnlyList<string> Extensions => ["json", "csv", "tsv"];
        public bool CanHandle(string extension)
            => extension.TrimStart('.').ToLowerInvariant() is "json" or "csv" or "tsv";

        public Task<PreviewResult?> LoadAsync(string fullPath, string extension, long modifiedUtcTicks, CancellationToken ct)
        {
            return Task.Run<PreviewResult?>(() =>
            {
                try
                {
                    using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    const int maxBytes = 64 * 1024;
                    byte[] buf = new byte[Math.Min(maxBytes, (int)Math.Min(fs.Length, maxBytes))];
                    int read = fs.Read(buf, 0, buf.Length);
                    string raw = Encoding.UTF8.GetString(buf, 0, read);
                    string ext = extension.TrimStart('.').ToLowerInvariant();

                    if (ext == "json")
                    {
                        string text = PreviewParsers.TryFormatJson(raw) ?? raw;
                        return new PreviewResult { Text = text };
                    }

                    char delim = ext == "tsv" ? '\t' : ',';
                    return new PreviewResult { Text = PreviewParsers.FormatCsvPreview(raw, delim) };
                }
                catch (Exception ex)
                {
                    return new PreviewResult { FallbackMessage = $"Preview unavailable: {ex.Message}" };
                }
            }, ct);
        }
    }

    private sealed class AudioPreviewPlugin(VideoPreviewService videoPreview) : IPreviewPlugin
    {
        private static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
            { "mp3", "flac", "wav", "m4a", "aac", "ogg", "opus", "wma" };

        public string Id => "builtin.audio";
        public string Name => "Audio Metadata & Cover Art";
        public IReadOnlyList<string> Extensions => ["mp3", "flac", "wav", "m4a", "aac", "ogg", "opus", "wma"];
        public bool CanHandle(string extension) => Exts.Contains(extension.TrimStart('.'));

        public async Task<PreviewResult?> LoadAsync(string fullPath, string extension, long modifiedUtcTicks, CancellationToken ct)
        {
            var res = new PreviewResult
            {
                IconData = "M9 18V5L21 3V16M9 18A3 3 0 1 1 6 15A3 3 0 0 1 9 18ZM21 16A3 3 0 1 1 18 13A3 3 0 0 1 21 16Z",
                IconColorHex = "#EC4899",
            };

            if (!videoPreview.IsAvailable)
                return new PreviewResult { FallbackMessage = "Install FFmpeg to preview audio metadata & album art." };

            string? ffprobe = FindOnPathOrWinGet("ffprobe");
            string? ffmpeg = FindOnPathOrWinGet("ffmpeg");

            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(ffprobe))
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = ffprobe,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("-v");
                    psi.ArgumentList.Add("error");
                    psi.ArgumentList.Add("-show_entries");
                    psi.ArgumentList.Add("format=duration,bit_rate:format_tags=title,artist,album,date:stream=codec_name,sample_rate,channels");
                    psi.ArgumentList.Add("-of");
                    psi.ArgumentList.Add("default=noprint_wrappers=1");
                    psi.ArgumentList.Add(fullPath);

                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
                    using var proc = Process.Start(psi);
                    if (proc is not null)
                    {
                        using var reg = timeoutCts.Token.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });
                        string stdout = await proc.StandardOutput.ReadToEndAsync(timeoutCts.Token).ConfigureAwait(false);
                        await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);

                        foreach (var line in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                        {
                            int eq = line.IndexOf('=');
                            if (eq <= 0) continue;
                            string k = line[..eq].Trim();
                            string v = line[(eq + 1)..].Trim();
                            if (string.IsNullOrEmpty(v) || v == "N/A") continue;

                            if (k == "duration" && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                                res.ExtraMeta.Add(("Duration", VideoPreviewHelper.FormatTimestamp(d), true));
                            else if (k == "bit_rate" && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out long br))
                                res.ExtraMeta.Add(("Bitrate", $"{br / 1000} kbps", true));
                            else if (k.Equals("TAG:title", StringComparison.OrdinalIgnoreCase))
                                sb.AppendLine($"Title   : {v}");
                            else if (k.Equals("TAG:artist", StringComparison.OrdinalIgnoreCase))
                                sb.AppendLine($"Artist  : {v}");
                            else if (k.Equals("TAG:album", StringComparison.OrdinalIgnoreCase))
                                sb.AppendLine($"Album   : {v}");
                            else if (k.Equals("TAG:date", StringComparison.OrdinalIgnoreCase))
                                sb.AppendLine($"Year    : {v}");
                            else if (k == "codec_name")
                                res.ExtraMeta.Add(("Codec", v.ToUpperInvariant(), true));
                            else if (k == "sample_rate")
                                res.ExtraMeta.Add(("Sample", $"{v} Hz", true));
                        }
                    }
                }
                catch { }
            }

            byte[]? cover = null;
            if (!string.IsNullOrEmpty(ffmpeg))
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = ffmpeg,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("-hide_banner");
                    psi.ArgumentList.Add("-loglevel");
                    psi.ArgumentList.Add("error");
                    psi.ArgumentList.Add("-i");
                    psi.ArgumentList.Add(fullPath);
                    psi.ArgumentList.Add("-map");
                    psi.ArgumentList.Add("0:v:0");
                    psi.ArgumentList.Add("-an");
                    psi.ArgumentList.Add("-frames:v");
                    psi.ArgumentList.Add("1");
                    psi.ArgumentList.Add("-f");
                    psi.ArgumentList.Add("image2pipe");
                    psi.ArgumentList.Add("-vcodec");
                    psi.ArgumentList.Add("mjpeg");
                    psi.ArgumentList.Add("pipe:1");

                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
                    using var proc = Process.Start(psi);
                    if (proc is not null)
                    {
                        using var reg = timeoutCts.Token.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });
                        using var ms = new MemoryStream(32 * 1024);
                        var copy = proc.StandardOutput.BaseStream.CopyToAsync(ms, timeoutCts.Token);
                        _ = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
                        await Task.WhenAll(copy, proc.WaitForExitAsync(timeoutCts.Token)).ConfigureAwait(false);
                        if (proc.ExitCode == 0 && ms.Length > 0)
                            cover = ms.ToArray();
                    }
                }
                catch { }
            }

            return new PreviewResult
            {
                ImageBytes = cover,
                Text = sb.Length > 0 ? sb.ToString().TrimEnd() : (cover is null ? "Audio file (no embedded tags or cover art)." : null),
                IconData = res.IconData,
                IconColorHex = res.IconColorHex,
                ExtraMeta = { },
            }.WithMeta(res.ExtraMeta);
        }
    }

    private sealed class PdfPreviewPlugin : IPreviewPlugin
    {
        public string Id => "builtin.pdf";
        public string Name => "PDF Metadata (Built-in)";
        public IReadOnlyList<string> Extensions => ["pdf"];
        public bool CanHandle(string extension)
            => string.Equals(extension.TrimStart('.'), "pdf", StringComparison.OrdinalIgnoreCase);

        public async Task<PreviewResult?> LoadAsync(string fullPath, string extension, long modifiedUtcTicks, CancellationToken ct)
        {
            string? pdftoppm = FindOnPathOrWinGet("pdftoppm");
            if (!string.IsNullOrEmpty(pdftoppm))
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = pdftoppm,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("-png");
                    psi.ArgumentList.Add("-singlefile");
                    psi.ArgumentList.Add("-f");
                    psi.ArgumentList.Add("1");
                    psi.ArgumentList.Add("-l");
                    psi.ArgumentList.Add("1");
                    psi.ArgumentList.Add("-scale-to");
                    psi.ArgumentList.Add("960");
                    psi.ArgumentList.Add(fullPath);

                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));
                    using var proc = Process.Start(psi);
                    if (proc is not null)
                    {
                        using var reg = timeoutCts.Token.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });
                        using var ms = new MemoryStream(64 * 1024);
                        var copy = proc.StandardOutput.BaseStream.CopyToAsync(ms, timeoutCts.Token);
                        _ = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
                        await Task.WhenAll(copy, proc.WaitForExitAsync(timeoutCts.Token)).ConfigureAwait(false);
                        if (proc.ExitCode == 0 && ms.Length > 0)
                        {
                            return new PreviewResult
                            {
                                ImageBytes = ms.ToArray(),
                                IconData = "M14 2H6A2 2 0 0 0 4 4V20A2 2 0 0 0 6 22H18A2 2 0 0 0 20 20V8ZM14 2V8H20M8 13H16M8 17H13",
                                IconColorHex = "#EF4444",
                            };
                        }
                    }
                }
                catch { }
            }

            // Fast zero-dependency PDF metadata fallback
            return await Task.Run<PreviewResult?>(() =>
            {
                try
                {
                    using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    int cap = (int)Math.Min(fs.Length, 128 * 1024);
                    byte[] buf = new byte[cap];
                    int read = fs.Read(buf, 0, cap);
                    if (read < buf.Length) Array.Resize(ref buf, read);
                    var (version, pageHint, info) = PreviewParsers.ParsePdfMetadata(buf);

                    var sb = new StringBuilder();
                    sb.AppendLine($"PDF Document{(version is not null ? $" (v{version})" : "")}");
                    if (pageHint is not null) sb.AppendLine($"Pages   : {pageHint}");
                    foreach (var kv in info)
                        sb.AppendLine($"{kv.Key,-8}: {kv.Value}");
                    sb.AppendLine();
                    sb.Append("Tip: Install Poppler (pdftoppm) or drop a PDF plugin into %LocalAppData%\\SharpExplorer\\plugins\\ for rendered page previews.");

                    return new PreviewResult
                    {
                        Text = sb.ToString(),
                        IconData = "M14 2H6A2 2 0 0 0 4 4V20A2 2 0 0 0 6 22H18A2 2 0 0 0 20 20V8ZM14 2V8H20M8 13H16M8 17H13",
                        IconColorHex = "#EF4444",
                    };
                }
                catch (Exception ex)
                {
                    return new PreviewResult { FallbackMessage = $"PDF preview unavailable: {ex.Message}" };
                }
            }, ct).ConfigureAwait(false);
        }
    }

    private sealed class XcfPreviewPlugin : IPreviewPlugin
    {
        public string Id => "builtin.xcf";
        public string Name => "GIMP XCF Preview";
        public IReadOnlyList<string> Extensions => ["xcf"];
        public bool CanHandle(string extension)
            => string.Equals(extension.TrimStart('.'), "xcf", StringComparison.OrdinalIgnoreCase);

        public async Task<PreviewResult?> LoadAsync(string fullPath, string extension, long modifiedUtcTicks, CancellationToken ct)
        {
            // 1. Try external rasterizers if available (ImageMagick or xcf2png)
            string? magick = FindOnPathOrWinGet("magick");
            if (!string.IsNullOrEmpty(magick))
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = magick,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add($"{fullPath}[0]");
                    psi.ArgumentList.Add("-flatten");
                    psi.ArgumentList.Add("-thumbnail");
                    psi.ArgumentList.Add("960x960>");
                    psi.ArgumentList.Add("png:-");

                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));
                    using var proc = Process.Start(psi);
                    if (proc is not null)
                    {
                        using var reg = timeoutCts.Token.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });
                        using var ms = new MemoryStream(64 * 1024);
                        var copy = proc.StandardOutput.BaseStream.CopyToAsync(ms, timeoutCts.Token);
                        _ = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
                        await Task.WhenAll(copy, proc.WaitForExitAsync(timeoutCts.Token)).ConfigureAwait(false);
                        if (proc.ExitCode == 0 && ms.Length > 0)
                        {
                            return new PreviewResult
                            {
                                ImageBytes = ms.ToArray(),
                                IconData = "M5 3H19A2 2 0 0 1 21 5V19A2 2 0 0 1 19 21H5A2 2 0 0 1 3 19V5A2 2 0 0 1 5 3ZM21 15L16.5 10.5L6 21M8.5 7A1.5 1.5 0 1 0 8.5 10A1.5 1.5 0 1 0 8.5 7Z",
                                IconColorHex = "#8B5CF6",
                            };
                        }
                    }
                }
                catch { }
            }

            // 2. Fast zero-dependency GIMP XCF header fallback
            return await Task.Run<PreviewResult?>(() =>
            {
                try
                {
                    using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    byte[] hdr = new byte[Math.Min(32, (int)Math.Min(fs.Length, 32))];
                    int read = fs.Read(hdr, 0, hdr.Length);
                    var (ver, w, h, mode) = PreviewParsers.ParseXcfHeader(hdr.AsSpan(0, read));
                    if (ver is null)
                        return new PreviewResult { FallbackMessage = "Unrecognized XCF file header." };

                    var res = new PreviewResult
                    {
                        Text = $"GIMP XCF Image\nVersion : {ver}\nSize    : {w} × {h} px\nMode    : {mode}\n\nTip: Install ImageMagick (magick) or drop an XCF plugin into %LocalAppData%\\SharpExplorer\\plugins\\ for rendered previews.",
                        IconData = "M5 3H19A2 2 0 0 1 21 5V19A2 2 0 0 1 19 21H5A2 2 0 0 1 3 19V5A2 2 0 0 1 5 3ZM21 15L16.5 10.5L6 21M8.5 7A1.5 1.5 0 1 0 8.5 10A1.5 1.5 0 1 0 8.5 7Z",
                        IconColorHex = "#8B5CF6",
                    };
                    if (w > 0 && h > 0)
                        res.ExtraMeta.Add(("Image", $"{w}×{h} · {mode}", true));
                    return res;
                }
                catch (Exception ex)
                {
                    return new PreviewResult { FallbackMessage = $"XCF preview unavailable: {ex.Message}" };
                }
            }, ct).ConfigureAwait(false);
        }
    }

    private sealed class NfoPreviewPlugin : IPreviewPlugin
    {
        public string Id => "builtin.nfo";
        public string Name => "NFO / ASCII Art";
        public IReadOnlyList<string> Extensions => ["nfo", "diz", "asc"];
        public bool CanHandle(string extension) => PreviewParsers.IsAsciiArtExtension(extension);

        public Task<PreviewResult?> LoadAsync(string fullPath, string extension, long modifiedUtcTicks, CancellationToken ct)
        {
            return Task.Run<PreviewResult?>(() =>
            {
                try
                {
                    using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    int toRead = (int)Math.Min(fs.Length, PreviewParsers.MaxNfoBytes);
                    byte[] buf = new byte[toRead];
                    int read = 0;
                    while (read < toRead)
                    {
                        if (ct.IsCancellationRequested) return null;
                        int n = fs.Read(buf, read, toRead - read);
                        if (n <= 0) break;
                        read += n;
                    }

                    var (text, encName) = PreviewParsers.DecodeNfoBytes(buf.AsSpan(0, read));
                    int lines = 1;
                    int col = 0;
                    int maxCols = 0;
                    for (int i = 0; i < text.Length; i++)
                    {
                        if (text[i] == '\n')
                        {
                            if (col > maxCols) maxCols = col;
                            col = 0;
                            lines++;
                        }
                        else
                        {
                            col++;
                        }
                    }
                    if (col > maxCols) maxCols = col;

                    if (fs.Length > PreviewParsers.MaxNfoBytes)
                        text += "\n\n… (truncated at 96 KB)";

                    var res = new PreviewResult
                    {
                        Text = text,
                        PreserveFormatting = true,
                        IconData = "M14 2H6A2 2 0 0 0 4 4V20A2 2 0 0 0 6 22H18A2 2 0 0 0 20 20V8ZM14 2V8H20M8 13H16M8 17H13",
                        IconColorHex = "#34D399",
                    };
                    res.ExtraMeta.Add(("Encoding", encName, true));
                    res.ExtraMeta.Add(("Lines", fs.Length > PreviewParsers.MaxNfoBytes ? $"{lines}+" : $"{lines:N0}", true));
                    res.ExtraMeta.Add(("Width", $"{maxCols} cols", true));
                    return res;
                }
                catch (Exception ex)
                {
                    return new PreviewResult { FallbackMessage = $"NFO preview unavailable: {ex.Message}" };
                }
            }, ct);
        }
    }

    private sealed class PlainTextPreviewPlugin : IPreviewPlugin
    {
        private static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
            { "txt", "md", "log", "ini", "cfg", "conf", "yaml", "yml", "xml" };

        public string Id => "builtin.text";
        public string Name => "Plain Text & Config";
        public IReadOnlyList<string> Extensions => ["txt", "md", "log", "ini", "cfg", "conf", "yaml", "yml", "xml"];
        public bool CanHandle(string extension) => Exts.Contains(extension.TrimStart('.'));

        public Task<PreviewResult?> LoadAsync(string fullPath, string extension, long modifiedUtcTicks, CancellationToken ct)
        {
            return Task.Run<PreviewResult?>(() =>
            {
                try
                {
                    using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    const int maxBytes = 24 * 1024;
                    byte[] buf = new byte[Math.Min(maxBytes, (int)Math.Min(fs.Length, maxBytes))];
                    int read = fs.Read(buf, 0, buf.Length);
                    string text = Encoding.UTF8.GetString(buf, 0, read);
                    if (fs.Length > maxBytes)
                        text += $"{Environment.NewLine}{Environment.NewLine}… (truncated at 24 KB)";

                    int lines = 1;
                    for (int i = 0; i < text.Length; i++)
                        if (text[i] == '\n') lines++;

                    var res = new PreviewResult
                    {
                        Text = text,
                        IconData = "M14 2H6A2 2 0 0 0 4 4V20A2 2 0 0 0 6 22H18A2 2 0 0 0 20 20V8ZM14 2V8H20M8 13H16M8 17H13",
                        IconColorHex = "#60A5FA",
                    };
                    res.ExtraMeta.Add(("Lines", fs.Length > maxBytes ? $"{lines}+" : $"{lines:N0}", true));
                    return res;
                }
                catch (Exception ex)
                {
                    return new PreviewResult { FallbackMessage = $"Text preview unavailable: {ex.Message}" };
                }
            }, ct);
        }
    }

    private static string? FindOnPathOrWinGet(string toolName)
    {
        string exe = OperatingSystem.IsWindows() ? $"{toolName}.exe" : toolName;
        try
        {
            string? pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrWhiteSpace(pathEnv))
            {
                foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    string candidate = Path.Combine(dir.Trim(), exe);
                    if (File.Exists(candidate)) return candidate;
                }
            }
        }
        catch { }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string winget = Path.Combine(localApp, "Microsoft", "WinGet", "Packages");
                if (Directory.Exists(winget))
                {
                    foreach (string match in Directory.EnumerateFiles(winget, exe, SearchOption.AllDirectories))
                        return match;
                }
            }
            catch { }
        }

        return null;
    }
}

internal static class PreviewResultExtensions
{
    public static PreviewResult WithMeta(this PreviewResult result, IEnumerable<(string Label, string Value, bool Mono)> items)
    {
        result.ExtraMeta.AddRange(items);
        return result;
    }
}
