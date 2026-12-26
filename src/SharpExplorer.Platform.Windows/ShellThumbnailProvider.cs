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
            or "3mf" or "stl" or "obj" or "blend";
    }

    public static unsafe ShellThumbnailBitmap? TryExtractThumbnail(
        string fullPath,
        int targetSizePx,
        bool inCacheOnly = false)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
            return null;

        int size = Math.Clamp(targetSizePx, 32, 768);
        nint factoryPtr = nint.Zero;
        nint hBitmap = nint.Zero;
        nint hdc = nint.Zero;

        try
        {
            Guid iid = IidIShellItemImageFactory;
            int hr = SHCreateItemFromParsingName(fullPath, nint.Zero, &iid, &factoryPtr);
            if (hr < 0 || factoryPtr == nint.Zero)
                return null;

            uint flags = SIIGBF_THUMBNAILONLY | SIIGBF_BIGGERSIZEOK | (inCacheOnly ? SIIGBF_INCACHEONLY : 0u);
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
