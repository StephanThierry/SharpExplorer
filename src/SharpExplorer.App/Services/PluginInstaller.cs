using System.IO.Compression;
using SharpExplorer.Core.Cache;

namespace SharpExplorer.App.Services;

/// <summary>
/// Installs and uninstalls external SharpExplorer preview plugins under `%LocalAppData%\SharpExplorer\plugins\`.
/// Validates `plugin.json` manifests and guards against zip path traversal (`../`).
/// </summary>
public static class PluginInstaller
{
    public static string GetPluginsRoot()
    {
        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localApp, "SharpExplorer", "plugins");
    }

    public static bool InstallFromZip(string zipPath, out string? installedId, out string? error)
    {
        installedId = null;
        error = null;
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
        {
            error = "Selected .zip file does not exist.";
            return false;
        }

        string stagingDir = Path.Combine(Path.GetTempPath(), "SharpExplorer-PluginStage-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(stagingDir);
            string stagingFull = Path.GetFullPath(stagingDir);
            if (!stagingFull.EndsWith(Path.DirectorySeparatorChar))
                stagingFull += Path.DirectorySeparatorChar;

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    string rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    if (string.IsNullOrEmpty(rel)) continue;
                    string destPath = Path.GetFullPath(Path.Combine(stagingDir, rel));
                    if (!destPath.StartsWith(stagingFull, StringComparison.OrdinalIgnoreCase))
                    {
                        error = $"Blocked unsafe path in archive: {entry.FullName}";
                        return false;
                    }

                    if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                    {
                        Directory.CreateDirectory(destPath);
                    }
                    else
                    {
                        string? parent = Path.GetDirectoryName(destPath);
                        if (!string.IsNullOrEmpty(parent))
                            Directory.CreateDirectory(parent);
                        entry.ExtractToFile(destPath, overwrite: true);
                    }
                }
            }

            string? manifestPath = Directory.EnumerateFiles(stagingDir, "plugin.json", SearchOption.AllDirectories).FirstOrDefault();
            if (manifestPath is null)
            {
                error = "Archive does not contain a plugin.json manifest.";
                return false;
            }

            string pluginSourceDir = Path.GetDirectoryName(manifestPath)!;
            return InstallFromFolder(pluginSourceDir, out installedId, out error);
        }
        catch (Exception ex)
        {
            error = $"Failed to extract plugin archive: {ex.Message}";
            return false;
        }
        finally
        {
            try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true); } catch { }
        }
    }

    public static bool InstallFromFolder(string sourceDir, out string? installedId, out string? error)
    {
        installedId = null;
        error = null;
        if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
        {
            error = "Selected plugin folder does not exist.";
            return false;
        }

        string manifestPath = Path.Combine(sourceDir, "plugin.json");
        if (!File.Exists(manifestPath))
        {
            error = "Selected folder does not contain a plugin.json manifest.";
            return false;
        }

        ExternalPreviewPluginManifest? manifest;
        try
        {
            manifest = PreviewParsers.ParsePluginManifest(File.ReadAllText(manifestPath));
        }
        catch (Exception ex)
        {
            error = $"Could not read plugin.json: {ex.Message}";
            return false;
        }

        if (manifest is null)
        {
            error = "Invalid plugin.json manifest (requires id, executable, and at least one extension).";
            return false;
        }

        string safeFolderName = SanitizeFolderName(manifest.Id);
        if (string.IsNullOrEmpty(safeFolderName))
        {
            error = "Plugin id contains no valid filename characters.";
            return false;
        }

        string root = GetPluginsRoot();
        Directory.CreateDirectory(root);
        string targetDir = Path.Combine(root, safeFolderName);

        try
        {
            if (Directory.Exists(targetDir))
                Directory.Delete(targetDir, recursive: true);
            CopyDirectoryRecursive(sourceDir, targetDir);
            installedId = manifest.Id;
            return true;
        }
        catch (Exception ex)
        {
            error = $"Failed to install plugin: {ex.Message}";
            return false;
        }
    }

    public static bool Uninstall(string pluginDir, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(pluginDir))
        {
            error = "Invalid plugin directory.";
            return false;
        }

        string rootFull = Path.GetFullPath(GetPluginsRoot());
        if (!rootFull.EndsWith(Path.DirectorySeparatorChar))
            rootFull += Path.DirectorySeparatorChar;
        string targetFull = Path.GetFullPath(pluginDir);

        if (!targetFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetFull.TrimEnd(Path.DirectorySeparatorChar), rootFull.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            error = "Refused to delete path outside SharpExplorer plugins folder.";
            return false;
        }

        try
        {
            if (Directory.Exists(targetFull))
                Directory.Delete(targetFull, recursive: true);
            return true;
        }
        catch (Exception ex)
        {
            error = $"Failed to uninstall plugin: {ex.Message}";
            return false;
        }
    }

    private static string SanitizeFolderName(string id)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = id.Trim().Select(c => Array.IndexOf(invalid, c) >= 0 || c == '/' || c == '\\' ? '_' : c).ToArray();
        string s = new string(chars).Trim('.');
        return s.Replace("..", "_", StringComparison.Ordinal);
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.EnumerateFiles(sourceDir))
        {
            string destFile = Path.Combine(destDir, Path.GetFileName(file));
            File.Copy(file, destFile, overwrite: true);
        }
        foreach (string sub in Directory.EnumerateDirectories(sourceDir))
        {
            string destSub = Path.Combine(destDir, Path.GetFileName(sub));
            CopyDirectoryRecursive(sub, destSub);
        }
    }
}
