using System.Buffers.Binary;
using System.Globalization;

namespace SharpExplorer.Core.Cache;

/// <summary>
/// Pure-managed, NativeAOT-safe header-only media duration reader (zero external CLI calls).
/// Supports ISO BMFF (MP4/MOV/M4A/M4V/3GP), Matroska/WebM/MKA, WAV, FLAC, AVI, Ogg/Opus, and MP3.
/// </summary>
public static class MediaDurationReader
{
    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Video
        "mp4", "m4v", "mov", "3gp", "3g2", "mkv", "webm", "avi", "wmv", "ts", "m2ts", "mpg", "mpeg", "flv", "lrf",
        // Audio
        "mp3", "m4a", "wav", "flac", "ogg", "opus", "oga", "wma", "aac", "aif", "aiff", "mka",
    };

    private static readonly int[] Mpeg1Layer3Bitrates = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0];
    private static readonly int[] Mpeg2Layer3Bitrates = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0];
    private static readonly int[] Mpeg1SampleRates = [44100, 48000, 32000, 0];
    private static readonly int[] Mpeg2SampleRates = [22050, 24000, 16000, 0];
    private static readonly int[] Mpeg25SampleRates = [11025, 12000, 8000, 0];

    public static bool IsMediaExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext)) return false;
        return MediaExtensions.Contains(ext.Trim().TrimStart('.'));
    }

    public static string FormatDurationSummary(int resolvedCount, int totalMediaCount, double totalSeconds, bool scanning = false)
    {
        if (totalMediaCount <= 0)
            return "";

        if (totalMediaCount == 1)
        {
            if (scanning && resolvedCount == 0)
                return "Duration: …";
            if (resolvedCount == 0)
                return "";
            return $"Duration: {VideoPreviewHelper.FormatTimestamp(totalSeconds)}";
        }

        if (resolvedCount == 0)
            return scanning ? $"{totalMediaCount} media (scanning…)" : "";

        string ts = VideoPreviewHelper.FormatTimestamp(totalSeconds);
        return scanning
            ? $"{resolvedCount}/{totalMediaCount} media · {ts} total (scanning…)"
            : $"{resolvedCount} media · {ts} total";
    }

    public static bool TryReadDurationSeconds(string filePath, out double durationSeconds)
    {
        durationSeconds = 0;
        if (string.IsNullOrWhiteSpace(filePath)) return false;

        string ext = Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant();
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096);
            if (fs.Length < 12) return false;

            bool ok = ext switch
            {
                "mp4" or "m4v" or "m4a" or "mov" or "3gp" or "3g2" or "lrf" => TryReadIsoBmffDuration(fs, out durationSeconds),
                "mkv" or "webm" or "mka" => TryReadMatroskaDuration(fs, out durationSeconds),
                "wav" => TryReadWavDuration(fs, out durationSeconds),
                "flac" => TryReadFlacDuration(fs, out durationSeconds),
                "avi" => TryReadAviDuration(fs, out durationSeconds),
                "ogg" or "opus" or "oga" => TryReadOggDuration(fs, out durationSeconds),
                "mp3" => TryReadMp3Duration(fs, out durationSeconds),
                _ => false,
            };
            return ok && double.IsFinite(durationSeconds) && durationSeconds > 0 && durationSeconds < 365.0 * 24 * 3600;
        }
        catch
        {
            durationSeconds = 0;
            return false;
        }
    }

    private static bool TryReadIsoBmffDuration(FileStream fs, out double seconds)
    {
        seconds = 0;
        return SearchIsoBoxes(fs, 0, fs.Length, depth: 0, out seconds);
    }

    private static bool SearchIsoBoxes(FileStream fs, long start, long end, int depth, out double seconds)
    {
        seconds = 0;
        if (depth > 4) return false;

        Span<byte> hdr = stackalloc byte[16];
        long pos = start;
        int guard = 0;
        while (pos + 8 <= end && guard++ < 512)
        {
            fs.Position = pos;
            if (!ReadExact(fs, hdr[..8])) return false;

            uint size32 = BinaryPrimitives.ReadUInt32BigEndian(hdr[..4]);
            uint type = BinaryPrimitives.ReadUInt32BigEndian(hdr.Slice(4, 4));
            long headerSize = 8;
            long boxSize = size32;

            if (size32 == 1)
            {
                if (pos + 16 > end || !ReadExact(fs, hdr.Slice(8, 8))) return false;
                boxSize = (long)BinaryPrimitives.ReadUInt64BigEndian(hdr.Slice(8, 8));
                headerSize = 16;
            }
            else if (size32 == 0)
            {
                boxSize = end - pos;
            }

            if (boxSize < headerSize || pos + boxSize > end)
                return false;

            long payloadStart = pos + headerSize;
            long boxEnd = pos + boxSize;

            if (type == 0x6D6F6F76u) // "moov"
                return SearchIsoBoxes(fs, payloadStart, boxEnd, depth + 1, out seconds);

            if (type == 0x6D766864u) // "mvhd"
            {
                long avail = boxEnd - payloadStart;
                if (avail < 20) return false;
                Span<byte> buf = stackalloc byte[32];
                int need = (int)Math.Min(avail, 32);
                fs.Position = payloadStart;
                if (!ReadExact(fs, buf[..need])) return false;

                byte version = buf[0];
                if (version == 0 && need >= 20)
                {
                    uint timescale = BinaryPrimitives.ReadUInt32BigEndian(buf.Slice(12, 4));
                    uint duration = BinaryPrimitives.ReadUInt32BigEndian(buf.Slice(16, 4));
                    if (timescale == 0 || duration == 0 || duration == uint.MaxValue) return false;
                    seconds = duration / (double)timescale;
                    return true;
                }
                if (version == 1 && need >= 32)
                {
                    uint timescale = BinaryPrimitives.ReadUInt32BigEndian(buf.Slice(20, 4));
                    ulong duration = BinaryPrimitives.ReadUInt64BigEndian(buf.Slice(24, 8));
                    if (timescale == 0 || duration == 0 || duration == ulong.MaxValue) return false;
                    seconds = duration / (double)timescale;
                    return true;
                }
                return false;
            }

            pos = boxEnd;
        }
        return false;
    }

    private static bool TryReadMatroskaDuration(FileStream fs, out double seconds)
    {
        seconds = 0;
        long end = fs.Length;
        long pos = 0;
        int guard = 0;

        while (pos < end && guard++ < 64)
        {
            fs.Position = pos;
            if (!TryReadEbmlId(fs, out uint id) || !TryReadEbmlVint(fs, out ulong size, out bool unknown))
                return false;

            long payloadStart = fs.Position;
            long elemEnd = unknown ? end : Math.Min(end, payloadStart + (long)Math.Min(size, (ulong)end));

            if (id == 0x18538067u) // Segment
                return ParseMatroskaSegment(fs, payloadStart, elemEnd, out seconds);

            if (unknown || elemEnd <= pos) return false;
            pos = elemEnd;
        }
        return false;
    }

    private static bool ParseMatroskaSegment(FileStream fs, long start, long end, out double seconds)
    {
        seconds = 0;
        long pos = start;
        int guard = 0;

        while (pos < end && guard++ < 64)
        {
            fs.Position = pos;
            if (!TryReadEbmlId(fs, out uint id) || !TryReadEbmlVint(fs, out ulong size, out bool unknown))
                return false;

            long payloadStart = fs.Position;
            long elemEnd = unknown ? end : Math.Min(end, payloadStart + (long)Math.Min(size, (ulong)end));

            if (id == 0x1549A966u) // Info
                return ParseMatroskaInfo(fs, payloadStart, elemEnd, out seconds);

            if (unknown || elemEnd <= pos) return false;
            pos = elemEnd;
        }
        return false;
    }

    private static bool ParseMatroskaInfo(FileStream fs, long start, long end, out double seconds)
    {
        seconds = 0;
        ulong timestampScale = 1_000_000;
        double rawDuration = 0;
        bool hasDuration = false;
        long pos = start;
        int guard = 0;
        Span<byte> buf = stackalloc byte[8];

        while (pos < end && guard++ < 128)
        {
            fs.Position = pos;
            if (!TryReadEbmlId(fs, out uint id) || !TryReadEbmlVint(fs, out ulong size, out bool unknown))
                break;

            long payloadStart = fs.Position;
            if (unknown) break;
            long elemEnd = Math.Min(end, payloadStart + (long)Math.Min(size, (ulong)end));
            long len = elemEnd - payloadStart;

            if (id == 0x2AD7B1u && len is > 0 and <= 8) // TimestampScale
            {
                buf[..(int)len].Clear();
                if (ReadExact(fs, buf[..(int)len]))
                {
                    ulong val = 0;
                    for (int i = 0; i < (int)len; i++)
                        val = (val << 8) | buf[i];
                    if (val > 0) timestampScale = val;
                }
            }
            else if (id == 0x4489u && len is 4 or 8) // Duration (float32 or float64 BE)
            {
                if (ReadExact(fs, buf[..(int)len]))
                {
                    rawDuration = len == 4
                        ? BinaryPrimitives.ReadSingleBigEndian(buf[..4])
                        : BinaryPrimitives.ReadDoubleBigEndian(buf[..8]);
                    hasDuration = rawDuration > 0 && double.IsFinite(rawDuration);
                }
            }

            if (elemEnd <= pos) break;
            pos = elemEnd;
        }

        if (!hasDuration) return false;
        seconds = rawDuration * (timestampScale / 1_000_000_000.0);
        return true;
    }

    private static bool TryReadEbmlId(Stream s, out uint id)
    {
        id = 0;
        int first = s.ReadByte();
        if (first < 0) return false;

        int mask = 0x80;
        int len = 1;
        while (len <= 4 && (first & mask) == 0)
        {
            mask >>= 1;
            len++;
        }
        if (len > 4) return false;

        id = (uint)first;
        for (int i = 1; i < len; i++)
        {
            int b = s.ReadByte();
            if (b < 0) return false;
            id = (id << 8) | (uint)b;
        }
        return true;
    }

    private static bool TryReadEbmlVint(Stream s, out ulong value, out bool isUnknown)
    {
        value = 0;
        isUnknown = false;
        int first = s.ReadByte();
        if (first < 0) return false;

        int mask = 0x80;
        int len = 1;
        while (len <= 8 && (first & mask) == 0)
        {
            mask >>= 1;
            len++;
        }
        if (len > 8) return false;

        ulong dataMask = (ulong)(mask - 1);
        value = (ulong)first & dataMask;
        ulong allOnes = dataMask;
        for (int i = 1; i < len; i++)
        {
            int b = s.ReadByte();
            if (b < 0) return false;
            value = (value << 8) | (uint)b;
            allOnes = (allOnes << 8) | 0xFFUL;
        }
        isUnknown = value == allOnes;
        return true;
    }

    private static bool TryReadWavDuration(FileStream fs, out double seconds)
    {
        seconds = 0;
        Span<byte> hdr = stackalloc byte[12];
        fs.Position = 0;
        if (!ReadExact(fs, hdr) || !hdr[..4].SequenceEqual("RIFF"u8) || !hdr.Slice(8, 4).SequenceEqual("WAVE"u8))
            return false;

        uint byteRate = 0;
        long dataSize = -1;
        long pos = 12;
        long end = fs.Length;
        Span<byte> ch = stackalloc byte[16];
        int guard = 0;

        while (pos + 8 <= end && guard++ < 128)
        {
            fs.Position = pos;
            if (!ReadExact(fs, ch[..8])) break;
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(ch.Slice(4, 4));
            long payload = pos + 8;

            if (ch[..4].SequenceEqual("fmt "u8) && size >= 16 && payload + 16 <= end)
            {
                if (!ReadExact(fs, ch)) return false;
                byteRate = BinaryPrimitives.ReadUInt32LittleEndian(ch.Slice(8, 4));
            }
            else if (ch[..4].SequenceEqual("data"u8))
            {
                dataSize = Math.Min(size, end - payload);
                if (byteRate > 0) break;
            }

            long padded = size + (size & 1);
            if (payload + padded <= pos) break;
            pos = payload + padded;
        }

        if (byteRate == 0 || dataSize <= 0) return false;
        seconds = dataSize / (double)byteRate;
        return true;
    }

    private static bool TryReadFlacDuration(FileStream fs, out double seconds)
    {
        seconds = 0;
        Span<byte> buf = stackalloc byte[42];
        fs.Position = 0;
        if (!ReadExact(fs, buf) || !buf[..4].SequenceEqual("fLaC"u8))
            return false;

        byte blockType = (byte)(buf[4] & 0x7F);
        if (blockType != 0) return false; // STREAMINFO must be first block

        // STREAMINFO starts at byte 8; sample rate (20 bits) + channels (3) + bps (5) + total samples (36) start at offset 18 (8+10)
        int s = 18;
        uint sampleRate = ((uint)buf[s] << 12) | ((uint)buf[s + 1] << 4) | ((uint)buf[s + 2] >> 4);
        ulong totalSamples = (((ulong)buf[s + 3] & 0x0FUL) << 32)
            | ((ulong)buf[s + 4] << 24)
            | ((ulong)buf[s + 5] << 16)
            | ((ulong)buf[s + 6] << 8)
            | buf[s + 7];

        if (sampleRate == 0 || totalSamples == 0) return false;
        seconds = totalSamples / (double)sampleRate;
        return true;
    }

    private static bool TryReadAviDuration(FileStream fs, out double seconds)
    {
        seconds = 0;
        Span<byte> hdr = stackalloc byte[12];
        fs.Position = 0;
        if (!ReadExact(fs, hdr) || !hdr[..4].SequenceEqual("RIFF"u8) || !hdr.Slice(8, 4).SequenceEqual("AVI "u8))
            return false;

        long pos = 12;
        long end = fs.Length;
        Span<byte> ch = stackalloc byte[20];
        int guard = 0;

        while (pos + 12 <= end && guard++ < 64)
        {
            fs.Position = pos;
            if (!ReadExact(fs, ch[..8])) break;
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(ch.Slice(4, 4));
            if (ch[..4].SequenceEqual("LIST"u8) && size >= 4)
            {
                if (!ReadExact(fs, ch[..4])) break;
                if (ch[..4].SequenceEqual("hdrl"u8))
                {
                    long subPos = pos + 12;
                    long subEnd = Math.Min(end, pos + 8 + size);
                    if (subPos + 28 <= subEnd)
                    {
                        fs.Position = subPos;
                        if (ReadExact(fs, ch[..8]) && ch[..4].SequenceEqual("avih"u8))
                        {
                            uint avihSize = BinaryPrimitives.ReadUInt32LittleEndian(ch.Slice(4, 4));
                            if (avihSize >= 20 && ReadExact(fs, ch))
                            {
                                uint microSecPerFrame = BinaryPrimitives.ReadUInt32LittleEndian(ch[..4]);
                                uint totalFrames = BinaryPrimitives.ReadUInt32LittleEndian(ch.Slice(16, 4));
                                if (microSecPerFrame > 0 && totalFrames > 0)
                                {
                                    seconds = (totalFrames * (double)microSecPerFrame) / 1_000_000.0;
                                    return true;
                                }
                            }
                        }
                    }
                    return false;
                }
            }
            long padded = size + (size & 1);
            if (pos + 8 + padded <= pos) break;
            pos += 8 + padded;
        }
        return false;
    }

    private static bool TryReadOggDuration(FileStream fs, out double seconds)
    {
        seconds = 0;
        int headRead = (int)Math.Min(fs.Length, 4096);
        byte[] head = new byte[headRead];
        fs.Position = 0;
        if (!ReadExact(fs, head) || !head.AsSpan(0, 4).SequenceEqual("OggS"u8))
            return false;

        int sampleRate = 0;
        int segCount = head[26];
        int dataStart = 27 + segCount;
        if (dataStart + 8 <= head.Length)
        {
            var payload = head.AsSpan(dataStart);
            if (payload.Length >= 8 && payload[..8].SequenceEqual("OpusHead"u8))
                sampleRate = 48000;
            else if (payload.Length >= 16 && payload[0] == 1 && payload.Slice(1, 6).SequenceEqual("vorbis"u8))
                sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(12, 4));
        }
        if (sampleRate <= 0) return false;

        int tailLen = (int)Math.Min(fs.Length, 65536);
        byte[] tail = new byte[tailLen];
        fs.Position = fs.Length - tailLen;
        if (!ReadExact(fs, tail)) return false;

        for (int i = tail.Length - 27; i >= 0; i--)
        {
            if (tail[i] == 'O' && tail[i + 1] == 'g' && tail[i + 2] == 'g' && tail[i + 3] == 'S')
            {
                long granule = BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(i + 6, 8));
                if (granule > 0)
                {
                    seconds = granule / (double)sampleRate;
                    return true;
                }
            }
        }
        return false;
    }

    private static bool TryReadMp3Duration(FileStream fs, out double seconds)
    {
        seconds = 0;
        long audioStart = 0;
        Span<byte> id3 = stackalloc byte[10];
        fs.Position = 0;
        if (ReadExact(fs, id3) && id3[..3].SequenceEqual("ID3"u8))
        {
            int tagSize = ((id3[6] & 0x7F) << 21) | ((id3[7] & 0x7F) << 14) | ((id3[8] & 0x7F) << 7) | (id3[9] & 0x7F);
            audioStart = 10 + tagSize;
        }
        if (audioStart >= fs.Length - 4) return false;

        int scanLen = (int)Math.Min(fs.Length - audioStart, 65536);
        byte[] buf = new byte[scanLen];
        fs.Position = audioStart;
        if (!ReadExact(fs, buf)) return false;

        for (int i = 0; i <= buf.Length - 4; i++)
        {
            if (buf[i] != 0xFF || (buf[i + 1] & 0xE0) != 0xE0) continue;

            int versionBits = (buf[i + 1] >> 3) & 0x03; // 3 = MPEG1, 2 = MPEG2, 0 = MPEG2.5
            int layerBits = (buf[i + 1] >> 1) & 0x03;   // 1 = Layer III
            int brIdx = (buf[i + 2] >> 4) & 0x0F;
            int srIdx = (buf[i + 2] >> 2) & 0x03;
            int chanMode = (buf[i + 3] >> 6) & 0x03;    // 3 = Mono

            if (versionBits == 1 || layerBits != 1 || brIdx == 0 || brIdx == 15 || srIdx == 3)
                continue;

            int bitrateKbps = versionBits == 3 ? Mpeg1Layer3Bitrates[brIdx] : Mpeg2Layer3Bitrates[brIdx];
            int sampleRate = versionBits switch
            {
                3 => Mpeg1SampleRates[srIdx],
                2 => Mpeg2SampleRates[srIdx],
                _ => Mpeg25SampleRates[srIdx],
            };
            if (bitrateKbps <= 0 || sampleRate <= 0) continue;

            int samplesPerFrame = versionBits == 3 ? 1152 : 576;
            int sideInfoSize = versionBits == 3
                ? (chanMode == 3 ? 17 : 32)
                : (chanMode == 3 ? 9 : 17);

            // Check Xing / Info VBR header
            int xingPos = i + 4 + sideInfoSize;
            if (xingPos + 12 <= buf.Length &&
                (buf.AsSpan(xingPos, 4).SequenceEqual("Xing"u8) || buf.AsSpan(xingPos, 4).SequenceEqual("Info"u8)))
            {
                uint flags = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(xingPos + 4, 4));
                if ((flags & 0x01) != 0)
                {
                    uint totalFrames = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(xingPos + 8, 4));
                    if (totalFrames > 0)
                    {
                        seconds = totalFrames * (double)samplesPerFrame / sampleRate;
                        return true;
                    }
                }
            }

            // Check VBRI header
            int vbriPos = i + 4 + 32;
            if (vbriPos + 18 <= buf.Length && buf.AsSpan(vbriPos, 4).SequenceEqual("VBRI"u8))
            {
                uint totalFrames = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(vbriPos + 14, 4));
                if (totalFrames > 0)
                {
                    seconds = totalFrames * (double)samplesPerFrame / sampleRate;
                    return true;
                }
            }

            long payloadBytes = fs.Length - (audioStart + i);
            if (payloadBytes > 0)
            {
                seconds = (payloadBytes * 8.0) / (bitrateKbps * 1000.0);
                return true;
            }
        }

        return false;
    }

    private static bool ReadExact(Stream s, Span<byte> buffer)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int n = s.Read(buffer[total..]);
            if (n <= 0) return false;
            total += n;
        }
        return true;
    }
}
