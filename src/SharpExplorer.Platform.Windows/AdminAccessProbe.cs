using System.Security.Principal;
using SharpExplorer.Core.Operations;

namespace SharpExplorer.Platform.Windows;

/// <summary>
/// Fast pre-flight access probe used to detect whether a transfer or delete operation
/// requires Windows Administrator privileges before starting a large scan/copy.
/// </summary>
public static class AdminAccessProbe
{
    public static bool IsProcessElevated()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool RequiresElevationForTransfer(
        TransferKind kind,
        IReadOnlyList<string> sources,
        string destinationDirectory,
        out string? reason)
    {
        reason = null;
        if (!OperatingSystem.IsWindows() || IsProcessElevated())
            return false;

        // 1. Check destination write access on the directory or its nearest existing ancestor
        if (!CanWriteToDirectory(destinationDirectory, out string? dstErr))
        {
            reason = dstErr ?? $"Write access denied to '{destinationDirectory}'.";
            return true;
        }

        // 2. Quick top-level read check on sources (and write/delete check on source parent for Move)
        for (int i = 0; i < sources.Count; i++)
        {
            string src = sources[i];
            if (string.IsNullOrWhiteSpace(src))
                continue;

            try
            {
                if (Directory.Exists(src))
                {
                    using var e = Directory.EnumerateFileSystemEntries(src).GetEnumerator();
                    _ = e.MoveNext();
                    if (kind == TransferKind.Move && !CanWriteToDirectory(src, out _))
                    {
                        reason = $"Admin privileges required to move '{src}'.";
                        return true;
                    }
                }
                else if (File.Exists(src))
                {
                    using var fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (kind == TransferKind.Move && Path.GetDirectoryName(src) is { Length: > 0 } parent && !CanWriteToDirectory(parent, out _))
                    {
                        reason = $"Admin privileges required to move '{src}'.";
                        return true;
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                reason = $"Access denied to '{src}'.";
                return true;
            }
            catch
            {
                // Non-permission error (missing path, sharing violation, etc.) handled by normal worker
            }
        }

        return false;
    }

    public static bool RequiresElevationForDelete(IReadOnlyList<string> paths, out string? reason)
    {
        reason = null;
        if (!OperatingSystem.IsWindows() || IsProcessElevated())
            return false;

        for (int i = 0; i < paths.Count; i++)
        {
            string p = paths[i];
            if (string.IsNullOrWhiteSpace(p))
                continue;

            string? checkDir = Directory.Exists(p) ? p : Path.GetDirectoryName(p);
            if (!string.IsNullOrEmpty(checkDir) && !CanWriteToDirectory(checkDir, out string? err))
            {
                reason = err ?? $"Delete access denied to '{p}'.";
                return true;
            }
        }

        return false;
    }

    public static bool CanWriteToDirectory(string directoryPath, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(directoryPath))
            return true;

        string? current;
        try
        {
            current = Path.GetFullPath(directoryPath);
        }
        catch
        {
            return true;
        }

        while (!string.IsNullOrEmpty(current) && !Directory.Exists(current))
        {
            string? parent = Path.GetDirectoryName(current);
            if (string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
                break;
            current = parent;
        }

        if (string.IsNullOrEmpty(current) || !Directory.Exists(current))
            return true;

        string probe = Path.Combine(current, $".sharpexplorer.probe.{Guid.NewGuid():N}");
        try
        {
            using (var fs = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            error = $"Write access denied to '{current}'.";
            return false;
        }
        catch
        {
            // Ignore non-ACL errors (disk full, read-only media, disconnected share)
            return true;
        }
    }
}
