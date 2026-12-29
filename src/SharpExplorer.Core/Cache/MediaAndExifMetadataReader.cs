using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace SharpExplorer.Core.Cache;

public readonly record struct ExtraColumnMetadata(
    string Duration = "",
    string Resolution = "",
    string Codec = "",
    string Bitrate = "",
    string ExifDateTaken = "",
    string ExifCamera = "");

/// <summary>
/// Pure-managed, NativeAOT-safe header-only metadata reader for:
/// - Image resolution (PNG, JPEG, GIF, BMP, WebP)
/// - JPEG EXIF Date Taken (0x9003 / 0x0132) and Camera Make/Model (0x010F / 0x0110)
/// - Video duration (delegates to MediaDurationReader)
/// </summary>
public static class MediaAndExifMetadataReader
{
    private const int MaxHeaderReadBytes = 128 * 1024;

    public static bool TryReadImageMetadata(
        string filePath,
        bool needResolution,
        bool needExif,
        out int width,
        out int height,
        out string exifDateTaken,
        out string exifCamera)
    {
        width = 0;
        height = 0;
        exifDateTaken = "";
        exifCamera = "";
        if (!needResolution && !needExif)
            return false;

        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096);
            int toRead = (int)Math.Min(fs.Length, MaxHeaderReadBytes);
            if (toRead < 12) return false;

            byte[] buf = new byte[toRead];
            int read = 0;
            while (read < toRead)
            {
                int n = fs.Read(buf, read, toRead - read);
                if (n <= 0) break;
                read += n;
            }
            var data = buf.AsSpan(0, read);

            // PNG
            if (read >= 24 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
            {
                if (needResolution)
                {
                    width = (int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(16, 4));
                    height = (int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(20, 4));
                }
                return width > 0 && height > 0;
            }

            // GIF
            if (read >= 10 && data[0] == 'G' && data[1] == 'I' && data[2] == 'F')
            {
                if (needResolution)
                {
                    width = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(6, 2));
                    height = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(8, 2));
                }
                return width > 0 && height > 0;
            }

            // BMP
            if (read >= 26 && data[0] == 'B' && data[1] == 'M')
            {
                if (needResolution)
                {
                    width = Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(data.Slice(18, 4)));
                    height = Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(data.Slice(22, 4)));
                }
                return width > 0 && height > 0;
            }

            // WebP
            if (read >= 30 && data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F'
                && data[8] == 'W' && data[9] == 'E' && data[10] == 'B' && data[11] == 'P')
            {
                if (needResolution)
                    TryParseWebpSize(data, out width, out height);
                return width > 0 && height > 0;
            }

            // JPEG
            if (read >= 4 && data[0] == 0xFF && data[1] == 0xD8)
            {
                ParseJpegSegments(data, needResolution, needExif, out width, out height, out exifDateTaken, out exifCamera);
                return (width > 0 && height > 0) || exifDateTaken.Length > 0 || exifCamera.Length > 0;
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    private static void TryParseWebpSize(ReadOnlySpan<byte> data, out int w, out int h)
    {
        w = 0; h = 0;
        if (data.Length < 30) return;
        var chunk = data.Slice(12, 4);
        if (chunk.SequenceEqual("VP8X"u8) && data.Length >= 30)
        {
            w = 1 + (data[24] | (data[25] << 8) | (data[26] << 16));
            h = 1 + (data[27] | (data[28] << 8) | (data[29] << 16));
        }
        else if (chunk.SequenceEqual("VP8 "u8) && data.Length >= 30)
        {
            if (data[23] == 0x9D && data[24] == 0x01 && data[25] == 0x2A)
            {
                w = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(26, 2)) & 0x3FFF;
                h = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(28, 2)) & 0x3FFF;
            }
        }
        else if (chunk.SequenceEqual("VP8L"u8) && data.Length >= 25 && data[20] == 0x2F)
        {
            uint bits = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(21, 4));
            w = (int)(bits & 0x3FFF) + 1;
            h = (int)((bits >> 14) & 0x3FFF) + 1;
        }
    }

    private static void ParseJpegSegments(
        ReadOnlySpan<byte> data,
        bool needResolution,
        bool needExif,
        out int width,
        out int height,
        out string exifDateTaken,
        out string exifCamera)
    {
        width = 0;
        height = 0;
        exifDateTaken = "";
        exifCamera = "";

        int pos = 2;
        while (pos + 4 <= data.Length)
        {
            if (data[pos] != 0xFF)
            {
                pos++;
                continue;
            }
            while (pos < data.Length && data[pos] == 0xFF) pos++;
            if (pos >= data.Length) break;

            byte marker = data[pos++];
            if (marker is 0xD9 or 0xDA) break; // EOI or SOS
            if (marker is 0x01 or >= 0xD0 and <= 0xD7) continue;

            if (pos + 2 > data.Length) break;
            int segLen = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos, 2));
            if (segLen < 2 || pos + segLen > data.Length) break;

            var seg = data.Slice(pos + 2, segLen - 2);

            // APP1 Exif
            if (needExif && marker == 0xE1 && seg.Length >= 14 && seg[..6].SequenceEqual("Exif\0\0"u8))
            {
                TryParseExifTiff(seg[6..], out string dt, out string cam);
                if (dt.Length > 0) exifDateTaken = dt;
                if (cam.Length > 0) exifCamera = cam;
            }

            // SOF0 / SOF1 / SOF2
            if (needResolution && width == 0 && marker is 0xC0 or 0xC1 or 0xC2 && seg.Length >= 5)
            {
                height = BinaryPrimitives.ReadUInt16BigEndian(seg.Slice(1, 2));
                width = BinaryPrimitives.ReadUInt16BigEndian(seg.Slice(3, 2));
            }

            bool gotRes = !needResolution || (width > 0 && height > 0);
            bool gotExif = !needExif || (exifDateTaken.Length > 0 && exifCamera.Length > 0);
            if (gotRes && gotExif) break;

            pos += segLen;
        }
    }

    private static void TryParseExifTiff(ReadOnlySpan<byte> tiff, out string dateTaken, out string camera)
    {
        dateTaken = "";
        camera = "";
        if (tiff.Length < 8) return;

        bool le;
        if (tiff[0] == 'I' && tiff[1] == 'I') le = true;
        else if (tiff[0] == 'M' && tiff[1] == 'M') le = false;
        else return;

        static ushort U16(ReadOnlySpan<byte> buf, int o, bool little) => little
            ? BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(o, 2))
            : BinaryPrimitives.ReadUInt16BigEndian(buf.Slice(o, 2));
        static uint U32(ReadOnlySpan<byte> buf, int o, bool little) => little
            ? BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(o, 4))
            : BinaryPrimitives.ReadUInt32BigEndian(buf.Slice(o, 4));

        if (U16(tiff, 2, le) != 42) return;
        int ifd0 = (int)U32(tiff, 4, le);

        string make = "", model = "", dateFallback = "", dateOrig = "";
        int exifIfdOffset = -1;

        static void ReadIfd(
            ReadOnlySpan<byte> buf,
            int offset,
            bool little,
            bool isExifSub,
            ref int subOffset,
            ref string mk,
            ref string mdl,
            ref string dtFb,
            ref string dtOrig)
        {
            if (offset < 0 || offset + 2 > buf.Length) return;
            int count = U16(buf, offset, little);
            int p = offset + 2;
            for (int i = 0; i < count && p + 12 <= buf.Length; i++, p += 12)
            {
                ushort tag = U16(buf, p, little);
                ushort type = U16(buf, p + 2, little);
                uint valCount = U32(buf, p + 4, little);
                int valOff = type == 2 && valCount <= 4 ? p + 8 : (int)U32(buf, p + 8, little);

                if (!isExifSub && tag == 0x8769)
                {
                    subOffset = (int)U32(buf, p + 8, little);
                }
                else if (type == 2 && valCount > 0 && valOff >= 0 && valOff + (int)valCount <= buf.Length)
                {
                    string s = Encoding.ASCII.GetString(buf.Slice(valOff, (int)valCount)).Trim('\0', ' ', '\r', '\n');
                    if (s.Length == 0) continue;

                    if (!isExifSub)
                    {
                        if (tag == 0x010F) mk = s;
                        else if (tag == 0x0110) mdl = s;
                        else if (tag == 0x0132) dtFb = s;
                    }
                    else
                    {
                        if (tag == 0x9003) dtOrig = s;
                    }
                }
            }
        }

        ReadIfd(tiff, ifd0, le, isExifSub: false, ref exifIfdOffset, ref make, ref model, ref dateFallback, ref dateOrig);
        if (exifIfdOffset > 0)
            ReadIfd(tiff, exifIfdOffset, le, isExifSub: true, ref exifIfdOffset, ref make, ref model, ref dateFallback, ref dateOrig);

        string rawDate = dateOrig.Length > 0 ? dateOrig : dateFallback;
        dateTaken = FormatExifDate(rawDate);

        if (model.Length > 0 && make.Length > 0 && !model.StartsWith(make, StringComparison.OrdinalIgnoreCase))
            camera = $"{make} {model}";
        else
            camera = model.Length > 0 ? model : make;
    }

    private static string FormatExifDate(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        if (DateTime.TryParseExact(
                raw,
                ["yyyy:MM:dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var dt))
        {
            return dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
        return raw;
    }

    public static string FormatBitrate(long bitsPerSecond)
    {
        if (bitsPerSecond <= 0) return "";
        if (bitsPerSecond >= 1_000_000)
            return $"{bitsPerSecond / 1_000_000.0:0.0} Mbps";
        return $"{Math.Max(1, bitsPerSecond / 1000)} kbps";
    }
}
