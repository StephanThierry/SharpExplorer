using System.Buffers.Binary;

namespace SharpExplorer.Core.Cache;

/// <summary>
/// Pure-managed, NativeAOT-safe EXIF orientation reader (tag `0x0112`, values 1..8).
/// Scans only container headers (up to 128 KB) without decoding pixels:
/// supports JPEG/JFIF (`APP1`), WebP (`EXIF`), PNG (`eXIf`), and TIFF (`II`/`MM`).
/// </summary>
public static class ImageOrientationReader
{
    private const int MaxHeaderScanBytes = 128 * 1024;
    private const ushort ExifTagOrientation = 0x0112;

    public static byte ReadOrientation(Stream stream)
    {
        if (stream is null || !stream.CanRead)
            return 1;

        long startPos = stream.CanSeek ? stream.Position : 0;
        try
        {
            byte[] buf = new byte[MaxHeaderScanBytes];
            int total = 0;
            while (total < buf.Length)
            {
                int read = stream.Read(buf, total, buf.Length - total);
                if (read <= 0) break;
                total += read;
            }
            return ParseOrientationFromHeader(buf.AsSpan(0, total));
        }
        catch
        {
            return 1;
        }
        finally
        {
            if (stream.CanSeek)
            {
                try { stream.Position = startPos; } catch { }
            }
        }
    }

    public static byte ParseOrientationFromHeader(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4)
            return 1;

        // JPEG / JFIF: FF D8
        if (data[0] == 0xFF && data[1] == 0xD8)
            return ParseJpegOrientation(data);

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (data.Length >= 8
            && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47
            && data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
        {
            return ParsePngOrientation(data);
        }

        // WebP: RIFF <size> WEBP
        if (data.Length >= 12
            && data[..4].SequenceEqual("RIFF"u8)
            && data.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return ParseWebPOrientation(data);
        }

        // Direct TIFF: II 2A 00 or MM 00 2A
        if ((data[0] == 'I' && data[1] == 'I' && data[2] == 0x2A && data[3] == 0x00)
            || (data[0] == 'M' && data[1] == 'M' && data[2] == 0x00 && data[3] == 0x2A))
        {
            return ParseTiffOrientation(data);
        }

        return 1;
    }

    public static (int DstWidth, int DstHeight) GetOrientedDimensions(int orientation, int srcWidth, int srcHeight)
        => orientation is 5 or 6 or 7 or 8
            ? (srcHeight, srcWidth)
            : (srcWidth, srcHeight);

    public static (int DstX, int DstY) MapPixel(int orientation, int x, int y, int srcWidth, int srcHeight) => orientation switch
    {
        2 => (srcWidth - 1 - x, y),                         // Flip horizontal
        3 => (srcWidth - 1 - x, srcHeight - 1 - y),         // Rotate 180°
        4 => (x, srcHeight - 1 - y),                        // Flip vertical
        5 => (y, x),                                        // Transpose
        6 => (srcHeight - 1 - y, x),                        // Rotate 90° CW
        7 => (srcHeight - 1 - y, srcWidth - 1 - x),         // Transverse
        8 => (y, srcWidth - 1 - x),                         // Rotate 270° CW (90° CCW)
        _ => (x, y),                                        // Normal (1)
    };

    private static byte ParseJpegOrientation(ReadOnlySpan<byte> data)
    {
        int pos = 2;
        while (pos < data.Length)
        {
            // Skip fill 0xFF bytes before marker
            while (pos < data.Length && data[pos] != 0xFF)
                pos++;
            while (pos < data.Length && data[pos] == 0xFF)
                pos++;
            if (pos >= data.Length)
                break;

            byte marker = data[pos++];
            // SOS (0xDA) or EOI (0xD9): metadata segment section has ended
            if (marker is 0xDA or 0xD9)
                break;
            // Standalone markers with no length field (RST0-RST7, TEM, SOI)
            if (marker is 0x01 or 0xD8 || marker is >= 0xD0 and <= 0xD7)
                continue;

            if (pos + 2 > data.Length)
                break;
            int segLen = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos, 2));
            if (segLen < 2 || pos + segLen > data.Length)
                break;

            ReadOnlySpan<byte> payload = data.Slice(pos + 2, segLen - 2);
            if (marker == 0xE1 && payload.Length >= 6 && payload[..6].SequenceEqual("Exif\0\0"u8))
            {
                byte orient = ParseTiffOrientation(payload[6..]);
                if (orient is >= 1 and <= 8)
                    return orient;
            }

            pos += segLen;
        }
        return 1;
    }

    private static byte ParsePngOrientation(ReadOnlySpan<byte> data)
    {
        int pos = 8;
        while (pos + 8 <= data.Length)
        {
            uint len = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(pos, 4));
            ReadOnlySpan<byte> type = data.Slice(pos + 4, 4);
            long payloadStart = pos + 8;
            if (payloadStart + len > data.Length)
                break;

            if (type.SequenceEqual("eXIf"u8))
                return ParseTiffOrientation(data.Slice((int)payloadStart, (int)len));

            if (type.SequenceEqual("IEND"u8))
                break;

            long next = payloadStart + len + 4; // skip CRC
            if (next <= pos || next > data.Length)
                break;
            pos = (int)next;
        }
        return 1;
    }

    private static byte ParseWebPOrientation(ReadOnlySpan<byte> data)
    {
        int pos = 12;
        while (pos + 8 <= data.Length)
        {
            ReadOnlySpan<byte> fourCc = data.Slice(pos, 4);
            uint len = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos + 4, 4));
            long payloadStart = pos + 8;
            if (payloadStart + len > data.Length)
                break;

            if (fourCc.SequenceEqual("EXIF"u8))
            {
                ReadOnlySpan<byte> payload = data.Slice((int)payloadStart, (int)len);
                if (payload.Length >= 6 && payload[..6].SequenceEqual("Exif\0\0"u8))
                    payload = payload[6..];
                return ParseTiffOrientation(payload);
            }

            long padded = len + (len & 1);
            long next = payloadStart + padded;
            if (next <= pos || next > data.Length)
                break;
            pos = (int)next;
        }
        return 1;
    }

    private static byte ParseTiffOrientation(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8)
            return 1;

        bool littleEndian;
        if (tiff[0] == 'I' && tiff[1] == 'I')
            littleEndian = true;
        else if (tiff[0] == 'M' && tiff[1] == 'M')
            littleEndian = false;
        else
            return 1;

        ushort magic = ReadU16(tiff.Slice(2, 2), littleEndian);
        if (magic != 0x002A)
            return 1;

        uint ifdOffset = ReadU32(tiff.Slice(4, 4), littleEndian);
        if (ifdOffset > int.MaxValue || (int)ifdOffset + 2 > tiff.Length)
            return 1;

        int pos = (int)ifdOffset;
        ushort entryCount = ReadU16(tiff.Slice(pos, 2), littleEndian);
        pos += 2;

        for (int i = 0; i < entryCount; i++)
        {
            if (pos + 12 > tiff.Length)
                break;

            ushort tag = ReadU16(tiff.Slice(pos, 2), littleEndian);
            if (tag == ExifTagOrientation)
            {
                ushort type = ReadU16(tiff.Slice(pos + 2, 2), littleEndian);
                // SHORT (type 3) or BYTE (type 1)
                ushort value = type == 1
                    ? tiff[pos + 8]
                    : ReadU16(tiff.Slice(pos + 8, 2), littleEndian);
                return value is >= 1 and <= 8 ? (byte)value : (byte)1;
            }
            pos += 12;
        }

        return 1;
    }

    private static ushort ReadU16(ReadOnlySpan<byte> s, bool littleEndian)
        => littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16BigEndian(s);

    private static uint ReadU32(ReadOnlySpan<byte> s, bool littleEndian)
        => littleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(s) : BinaryPrimitives.ReadUInt32BigEndian(s);
}
