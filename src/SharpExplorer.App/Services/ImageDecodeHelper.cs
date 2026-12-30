using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SharpExplorer.Core.Cache;

namespace SharpExplorer.App.Services;

/// <summary>
/// Decodes raster images and applies stored EXIF Orientation (values 2..8) so portrait
/// photos from phones and cameras render upright in thumbnails, Quick Preview, and Preview Pane.
/// </summary>
public static class ImageDecodeHelper
{
    public static Bitmap? DecodeOrientedToWidth(
        Stream stream,
        int maxWidthPx,
        BitmapInterpolationMode interpolationMode)
    {
        byte orientation = ImageOrientationReader.ReadOrientation(stream);
        if (stream.CanSeek)
            stream.Position = 0;

        Bitmap? raw;
        if (stream.CanSeek)
        {
            var native = new Bitmap(stream);
            if (native.PixelSize.Width > maxWidthPx)
            {
                native.Dispose();
                stream.Position = 0;
                raw = Bitmap.DecodeToWidth(stream, maxWidthPx, interpolationMode);
            }
            else
            {
                raw = native;
            }
        }
        else
        {
            raw = Bitmap.DecodeToWidth(stream, maxWidthPx, interpolationMode);
        }
        if (raw is null || orientation is <= 1 or > 8)
            return raw;

        try
        {
            return ApplyOrientation(raw, orientation);
        }
        catch
        {
            return raw;
        }
    }

    private static Bitmap ApplyOrientation(Bitmap raw, byte orientation)
    {
        int srcW = raw.PixelSize.Width;
        int srcH = raw.PixelSize.Height;
        if (srcW <= 0 || srcH <= 0)
            return raw;

        var (dstW, dstH) = ImageOrientationReader.GetOrientedDimensions(orientation, srcW, srcH);

        WriteableBitmap? srcTmp = null;
        WriteableBitmap? dst = null;
        bool succeeded = false;
        try
        {
            srcTmp = new WriteableBitmap(raw.PixelSize, raw.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);
            int[] srcPixels = new int[srcW * srcH];
            using (var srcBuf = srcTmp.Lock())
            {
                raw.CopyPixels(srcBuf, AlphaFormat.Premul);
                int rowInts = srcBuf.RowBytes / sizeof(int);
                if (rowInts == srcW)
                {
                    Marshal.Copy(srcBuf.Address, srcPixels, 0, srcPixels.Length);
                }
                else
                {
                    for (int y = 0; y < srcH; y++)
                        Marshal.Copy(srcBuf.Address + y * srcBuf.RowBytes, srcPixels, y * srcW, srcW);
                }
            }

            int[] dstPixels = new int[dstW * dstH];
            for (int y = 0; y < srcH; y++)
            {
                int srcRow = y * srcW;
                for (int x = 0; x < srcW; x++)
                {
                    var (dx, dy) = ImageOrientationReader.MapPixel(orientation, x, y, srcW, srcH);
                    dstPixels[dy * dstW + dx] = srcPixels[srcRow + x];
                }
            }

            dst = new WriteableBitmap(new PixelSize(dstW, dstH), raw.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var dstBuf = dst.Lock())
            {
                int rowInts = dstBuf.RowBytes / sizeof(int);
                if (rowInts == dstW)
                {
                    Marshal.Copy(dstPixels, 0, dstBuf.Address, dstPixels.Length);
                }
                else
                {
                    for (int y = 0; y < dstH; y++)
                        Marshal.Copy(dstPixels, y * dstW, dstBuf.Address + y * dstBuf.RowBytes, dstW);
                }
            }

            succeeded = true;
            return dst;
        }
        finally
        {
            srcTmp?.Dispose();
            if (succeeded)
                raw.Dispose();
            else
                dst?.Dispose();
        }
    }
}
