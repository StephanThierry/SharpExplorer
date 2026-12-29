using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace SharpExplorer.App.Services;

/// <summary>
/// Converts an image file (`.png`, `.jpg`, `.jpeg`, `.webp`, `.bmp`, `.gif`, or `.ico`) into a
/// persistent multi-size Windows `.ico` file stored under `%LocalAppData%\SharpExplorer\custom-icons\`
/// so shortcuts linked to it keep working everywhere in Windows, including outside SharpExplorer.
/// </summary>
public static class IconFileWriter
{
    private static readonly int[] IconSizes = [256, 64, 48, 32, 16];

    public static bool IsSupportedImageForIcon(string path)
    {
        string ext = Path.GetExtension(path);
        return ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".webp", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".gif", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ico", StringComparison.OrdinalIgnoreCase);
    }

    public static string GetCustomIconsDirectory(string? customIconsDir = null)
    {
        string dir = !string.IsNullOrWhiteSpace(customIconsDir)
            ? Environment.ExpandEnvironmentVariables(customIconsDir.Trim())
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SharpExplorer", "custom-icons");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string BuildTargetIcoPath(string shortcutPath, string? customIconsDir = null)
    {
        string dir = GetCustomIconsDirectory(customIconsDir);
        string prefix = BuildIconPrefix(shortcutPath);
        // Append a unique timestamp so Windows Shell and Explorer never serve a stale cached icon for the same .ico path.
        string ver = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Path.Combine(dir, $"{prefix}-{ver}.ico");
    }

    private static string BuildIconPrefix(string shortcutPath)
    {
        string baseName = Path.GetFileNameWithoutExtension(shortcutPath);
        foreach (char c in Path.GetInvalidFileNameChars())
            baseName = baseName.Replace(c, '_');
        if (baseName.Length > 40)
            baseName = baseName[..40];

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(shortcutPath.ToLowerInvariant()));
        string shortHash = Convert.ToHexString(hash)[..10].ToLowerInvariant();
        return $"{baseName}-{shortHash}";
    }

    public static void CleanupOldIconsForShortcut(string shortcutPath, string keepIcoPath, string? customIconsDir = null)
    {
        try
        {
            string dir = GetCustomIconsDirectory(customIconsDir);
            string prefix = BuildIconPrefix(shortcutPath);
            string keepFull = Path.GetFullPath(keepIcoPath);
            foreach (string file in Directory.EnumerateFiles(dir, $"{prefix}*.ico"))
            {
                if (string.Equals(Path.GetFullPath(file), keepFull, StringComparison.OrdinalIgnoreCase))
                    continue;
                try { File.Delete(file); } catch { }
            }
        }
        catch { }
    }

    /// <summary>
    /// Must be called on the UI thread (Avalonia RenderTargetBitmap requires UI thread).
    /// </summary>
    public static string CreateIconFromImage(string sourceImagePath, string shortcutPath, string? customIconsDir = null, bool cropToSquare = true)
    {
        string targetIco = BuildTargetIcoPath(shortcutPath, customIconsDir);

        if (Path.GetExtension(sourceImagePath).Equals(".ico", StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourceImagePath, targetIco, overwrite: true);
            return targetIco;
        }

        using var src = new Bitmap(sourceImagePath);
        return CreateIconFromBitmap(src, shortcutPath, customIconsDir, cropToSquare);
    }

    /// <summary>
    /// Converts an already-decoded Avalonia Bitmap (e.g. from the clipboard) into a persistent
    /// multi-size Windows `.ico` file. Must be called on the UI thread.
    /// </summary>
    public static string CreateIconFromBitmap(Bitmap src, string shortcutPath, string? customIconsDir = null, bool cropToSquare = true)
    {
        string targetIco = BuildTargetIcoPath(shortcutPath, customIconsDir);
        var pngFrames = new List<(int Size, byte[] Data)>(IconSizes.Length);

        double srcW = Math.Max(1, src.PixelSize.Width);
        double srcH = Math.Max(1, src.PixelSize.Height);
        double cropSide = Math.Min(srcW, srcH);
        var cropSrcRect = new Rect((srcW - cropSide) / 2.0, (srcH - cropSide) / 2.0, cropSide, cropSide);

        foreach (int sz in IconSizes)
        {
            using var rtb = new RenderTargetBitmap(new PixelSize(sz, sz), new Vector(96, 96));
            using (var ctx = rtb.CreateDrawingContext(clear: true))
            {
                if (cropToSquare)
                {
                    ctx.DrawImage(src, cropSrcRect, new Rect(0, 0, sz, sz));
                }
                else
                {
                    double scale = Math.Min(sz / srcW, sz / srcH);
                    double dw = srcW * scale;
                    double dh = srcH * scale;
                    var dest = new Rect((sz - dw) / 2.0, (sz - dh) / 2.0, dw, dh);
                    ctx.DrawImage(src, new Rect(0, 0, srcW, srcH), dest);
                }
            }
            using var ms = new MemoryStream();
            rtb.Save(ms);
            pngFrames.Add((sz, ms.ToArray()));
        }

        WritePngIco(targetIco, pngFrames);
        return targetIco;
    }

    private static void WritePngIco(string outputPath, IReadOnlyList<(int Size, byte[] Data)> frames)
    {
        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var bw = new BinaryWriter(fs);

        // ICONDIR header (6 bytes)
        bw.Write((ushort)0); // reserved
        bw.Write((ushort)1); // type: 1 = icon
        bw.Write((ushort)frames.Count);

        int offset = 6 + frames.Count * 16;
        for (int i = 0; i < frames.Count; i++)
        {
            var (sz, data) = frames[i];
            byte dim = sz >= 256 ? (byte)0 : (byte)sz;
            bw.Write(dim);            // width (0 = 256)
            bw.Write(dim);            // height (0 = 256)
            bw.Write((byte)0);        // color count
            bw.Write((byte)0);        // reserved
            bw.Write((ushort)1);      // color planes
            bw.Write((ushort)32);     // bits per pixel
            bw.Write((uint)data.Length);
            bw.Write((uint)offset);
            offset += data.Length;
        }

        for (int i = 0; i < frames.Count; i++)
            bw.Write(frames[i].Data);
    }
}
