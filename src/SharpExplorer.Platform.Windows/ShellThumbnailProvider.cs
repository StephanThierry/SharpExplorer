using System.Runtime.InteropServices;

namespace SharpExplorer.Platform.Windows;

public readonly record struct ShellThumbnailBitmap(int Width, int Height, byte[] BgraPixels);

/// <summary>
/// NativeAOT-safe Windows Shell thumbnail extractor backed by direct COM vtable calls
/// to `IShellItemImageFactory::GetImage` and GDI32 `GetDIBits` (zero GDI+, zero reflection).
/// Provides native thumbnails for PDF, PSD, RAW camera files, HEIC/AVIF, Office docs, and 3D models.
/// </summary>
public static partial class ShellThumbnailProvider
{
    private const uint SIIGBF_BIGGERSIZEOK = 0x01;
    private const uint SIIGBF_ICONONLY = 0x04;
    private const uint SIIGBF_THUMBNAILONLY = 0x08;
    private const uint SIIGBF_INCACHEONLY = 0x10;
    private const uint BI_RGB = 0;
    private const uint DIB_RGB_COLORS = 0;

    private static readonly Guid IidIShellItemImageFactory = new("BCC18B79-BA16-442F-80C4-8A59C30C463B");

    public static bool IsShellThumbnailExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext)) return false;
        return ext.TrimStart('.').ToLowerInvariant() is
            "pdf" or "psd" or "ai" or "eps"
            or "cr2" or "cr3" or "nef" or "arw" or "dng" or "orf" or "rw2"
            or "heic" or "heif" or "avif" or "tiff" or "tif"
            or "docx" or "xlsx" or "pptx" or "epub"
            or "3mf" or "stl" or "obj" or "blend"
            or "lnk" or "url";
    }

    private static bool IsShortcutExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext)) return false;
        return ext.TrimStart('.').ToLowerInvariant() is "lnk" or "url";
    }

    /// <summary>
    /// Detects and strips the hollow 1px gray frame + empty transparent padding that Windows Shell
    /// wraps around legacy small icons (e.g. 32x32/48x48 .exe icons) when requesting large sizes.
    /// Full-size icons (such as 256x256 artwork) are left untouched.
    /// </summary>
    private static ShellThumbnailBitmap CropShortcutFrameAndPadding(int w, int h, byte[] pixels)
    {
        const byte AlphaThresh = 8;
        int stride = w * 4;

        bool FindBounds(int sx0, int sy0, int sx1, int sy1, out int minX, out int minY, out int maxX, out int maxY)
        {
            minX = w; minY = h; maxX = -1; maxY = -1;
            for (int y = sy0; y <= sy1; y++)
            {
                int row = y * stride;
                for (int x = sx0; x <= sx1; x++)
                {
                    if (pixels[row + x * 4 + 3] > AlphaThresh)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }
            return maxX >= minX && maxY >= minY;
        }

        if (!FindBounds(0, 0, w - 1, h - 1, out int bMinX, out int bMinY, out int bMaxX, out int bMaxY))
            return new ShellThumbnailBitmap(w, h, pixels);

        int bw = bMaxX - bMinX + 1;
        int bh = bMaxY - bMinY + 1;
        int cropMinX = bMinX, cropMinY = bMinY, cropMaxX = bMaxX, cropMaxY = bMaxY;

        // If the outer bounds form a large rectangle whose inner ring is completely empty,
        // it is Windows Shell's 1px fallback border around a tiny centered icon.
        if (bw >= 32 && bh >= 32 && bMaxX - bMinX >= 16 && bMaxY - bMinY >= 16)
        {
            static bool MatchesBg(byte[] px, int idx, byte b, byte g, byte r, byte a)
            {
                if (a <= AlphaThresh && px[idx + 3] <= AlphaThresh)
                    return true;
                return Math.Abs(px[idx] - b) <= 10
                    && Math.Abs(px[idx + 1] - g) <= 10
                    && Math.Abs(px[idx + 2] - r) <= 10
                    && Math.Abs(px[idx + 3] - a) <= 16;
            }

            for (int inset = 2; inset <= 8; inset++)
            {
                int x0 = bMinX + inset;
                int x1 = bMaxX - inset;
                int y0 = bMinY + inset;
                int y1 = bMaxY - inset;
                if (x1 - x0 < 12 || y1 - y0 < 12) break;

                // Sample interior background from the pixel just inside the frame corner
                int sampleIdx = y0 * stride + x0 * 4;
                byte bgB = pixels[sampleIdx];
                byte bgG = pixels[sampleIdx + 1];
                byte bgR = pixels[sampleIdx + 2];
                byte bgA = pixels[sampleIdx + 3];

                // Require a truly transparent ring (skips the border's semi-transparent inner highlight at inset=2..4
                // so we only lock onto the empty transparent interior at inset=5+, e.g. Spider-Man.exe).
                if (bgA > AlphaThresh)
                    continue;

                bool ringClear = true;
                for (int x = x0; x <= x1 && ringClear; x++)
                {
                    if (!MatchesBg(pixels, y0 * stride + x * 4, bgB, bgG, bgR, bgA)
                        || !MatchesBg(pixels, y1 * stride + x * 4, bgB, bgG, bgR, bgA))
                        ringClear = false;
                }
                for (int y = y0; y <= y1 && ringClear; y++)
                {
                    if (!MatchesBg(pixels, y * stride + x0 * 4, bgB, bgG, bgR, bgA)
                        || !MatchesBg(pixels, y * stride + x1 * 4, bgB, bgG, bgR, bgA))
                        ringClear = false;
                }

                if (!ringClear)
                    continue;

                // Find tight bounding box of the real inner icon (pixels differing from interior bg)
                int iMinX = w, iMinY = h, iMaxX = -1, iMaxY = -1;
                for (int y = y0; y <= y1; y++)
                {
                    int row = y * stride;
                    for (int x = x0; x <= x1; x++)
                    {
                        if (!MatchesBg(pixels, row + x * 4, bgB, bgG, bgR, bgA))
                        {
                            if (x < iMinX) iMinX = x;
                            if (x > iMaxX) iMaxX = x;
                            if (y < iMinY) iMinY = y;
                            if (y > iMaxY) iMaxY = y;
                        }
                    }
                }
                if (iMaxX >= iMinX && iMaxY >= iMinY)
                {
                    cropMinX = iMinX;
                    cropMinY = iMinY;
                    cropMaxX = iMaxX;
                    cropMaxY = iMaxY;
                }
                break;
            }
        }

        int cw = cropMaxX - cropMinX + 1;
        int ch = cropMaxY - cropMinY + 1;
        if (cw <= 0 || ch <= 0 || (cw >= w - 2 && ch >= h - 2))
            return new ShellThumbnailBitmap(w, h, pixels);

        // Keep square aspect if cropped content is nearly square, centered, without clipping.
        int side = Math.Max(cw, ch);
        if (side < w - 2 || side < h - 2)
        {
            int cx = cropMinX + cw / 2;
            int cy = cropMinY + ch / 2;
            int nx0 = Math.Clamp(cx - side / 2, 0, Math.Max(0, w - side));
            int ny0 = Math.Clamp(cy - side / 2, 0, Math.Max(0, h - side));
            if (nx0 <= cropMinX && nx0 + side - 1 >= cropMaxX && ny0 <= cropMinY && ny0 + side - 1 >= cropMaxY)
            {
                cropMinX = nx0;
                cropMinY = ny0;
                cw = side;
                ch = side;
            }
        }

        byte[] cropped = new byte[cw * ch * 4];
        int dstStride = cw * 4;
        for (int y = 0; y < ch; y++)
            Buffer.BlockCopy(pixels, (cropMinY + y) * stride + cropMinX * 4, cropped, y * dstStride, dstStride);

        return new ShellThumbnailBitmap(cw, ch, cropped);
    }

    /// <summary>
    /// Returns true only when a `.url` shortcut explicitly references a local `IconFile`
    /// (e.g. Steam game shortcuts). Plain external website shortcuts (`URL=https://...`)
    /// without a local `IconFile` are skipped so no thumbnail or browser icon is fetched.
    /// </summary>
    private static bool HasLocalUrlIcon(string urlFilePath)
    {
        try
        {
            var fi = new FileInfo(urlFilePath);
            if (!fi.Exists || fi.Length <= 0 || fi.Length > 64 * 1024)
                return false;

            using var sr = new StreamReader(urlFilePath);
            string? line;
            while ((line = sr.ReadLine()) is not null)
            {
                var span = line.AsSpan().Trim();
                if (!span.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
                    continue;

                string rawIcon = span["IconFile=".Length..].Trim().Trim('"').ToString();
                if (string.IsNullOrWhiteSpace(rawIcon))
                    return false;
                if (rawIcon.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || rawIcon.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    return false;

                string expanded = Environment.ExpandEnvironmentVariables(rawIcon);
                if (expanded.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                    return true;
                return File.Exists(expanded);
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    public static unsafe ShellThumbnailBitmap? TryExtractThumbnail(
        string fullPath,
        int targetSizePx,
        bool inCacheOnly = false)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
            return null;

        string ext = Path.GetExtension(fullPath);
        bool isShortcut = IsShortcutExtension(ext);
        if (ext.Equals(".url", StringComparison.OrdinalIgnoreCase) && !HasLocalUrlIcon(fullPath))
            return null;

        int size = isShortcut
            ? Math.Clamp(targetSizePx, 32, 256)
            : Math.Clamp(targetSizePx, 32, 768);
        nint factoryPtr = nint.Zero;
        nint hBitmap = nint.Zero;
        nint hdc = nint.Zero;

        try
        {
            Guid iid = IidIShellItemImageFactory;
            int hr = SHCreateItemFromParsingName(fullPath, nint.Zero, &iid, &factoryPtr);
            if (hr < 0 || factoryPtr == nint.Zero)
                return null;

            // Shortcuts (.lnk/.url) usually expose icons rather than thumbnail handlers.
            // Passing SIIGBF_ICONONLY gets the clean icon bitmap without Windows' framed 256x256 padding box.
            uint flags = (isShortcut ? SIIGBF_ICONONLY : SIIGBF_THUMBNAILONLY)
                | SIIGBF_BIGGERSIZEOK
                | (inCacheOnly ? SIIGBF_INCACHEONLY : 0u);
            var sz = new SIZE { cx = size, cy = size };

            // IShellItemImageFactory::GetImage is vtable slot 3
            nint* vtbl = *(nint**)factoryPtr;
            var getImage = (delegate* unmanaged[Stdcall]<nint, SIZE, uint, nint*, int>)vtbl[3];
            hr = getImage(factoryPtr, sz, flags, &hBitmap);
            if (hr < 0 || hBitmap == nint.Zero)
                return null;

            BITMAP bm = default;
            if (GetObjectW(hBitmap, sizeof(BITMAP), &bm) == 0 || bm.bmWidth <= 0 || bm.bmHeight <= 0)
                return null;

            int w = bm.bmWidth;
            int h = bm.bmHeight;
            byte[] pixels = new byte[w * h * 4];

            BITMAPINFOHEADER bi = new()
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = w,
                biHeight = -h, // top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BI_RGB,
                biSizeImage = (uint)pixels.Length,
            };

            hdc = CreateCompatibleDC(nint.Zero);
            if (hdc == nint.Zero)
                return null;

            fixed (byte* pPixels = pixels)
            {
                int lines = GetDIBits(hdc, hBitmap, 0, (uint)h, pPixels, &bi, DIB_RGB_COLORS);
                if (lines <= 0)
                    return null;
            }

            // Ensure opaque alpha when the shell handler returns 0x00 alpha across the entire image
            bool anyAlpha = false;
            for (int i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 0)
                {
                    anyAlpha = true;
                    break;
                }
            }
            if (!anyAlpha)
            {
                for (int i = 3; i < pixels.Length; i += 4)
                    pixels[i] = 255;
            }
            if (isShortcut)
            {
                return CropShortcutFrameAndPadding(w, h, pixels);
            }

            return new ShellThumbnailBitmap(w, h, pixels);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hdc != nint.Zero) DeleteDC(hdc);
            if (hBitmap != nint.Zero) DeleteObject(hBitmap);
            if (factoryPtr != nint.Zero)
            {
                nint* vtbl = *(nint**)factoryPtr;
                var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];
                release(factoryPtr);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public nint bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int SHCreateItemFromParsingName(string pszPath, nint pbc, Guid* riid, nint* ppv);

    [LibraryImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static unsafe partial int GetObjectW(nint hObject, int cbBuffer, void* lpvObject);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint ho);

    [LibraryImport("gdi32.dll")]
    private static unsafe partial int GetDIBits(nint hdc, nint hbm, uint start, uint cLines, void* lpvBits, BITMAPINFOHEADER* lpbmi, uint usage);
}
