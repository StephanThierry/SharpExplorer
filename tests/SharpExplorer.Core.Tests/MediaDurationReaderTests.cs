using System.Buffers.Binary;
using System.Text;
using SharpExplorer.Core.Cache;
using Xunit;

namespace SharpExplorer.Core.Tests;

public sealed class MediaDurationReaderTests
{
    private static string WriteTemp(string ext, byte[] data)
    {
        string path = Path.Combine(Path.GetTempPath(), $"se-media-{Guid.NewGuid():N}.{ext}");
        File.WriteAllBytes(path, data);
        return path;
    }

    [Fact]
    public void IsMediaExtension_And_FormatDurationSummary_WorkAsExpected()
    {
        Assert.True(MediaDurationReader.IsMediaExtension("mp4"));
        Assert.True(MediaDurationReader.IsMediaExtension(".MKV"));
        Assert.True(MediaDurationReader.IsMediaExtension("mp3"));
        Assert.True(MediaDurationReader.IsMediaExtension(".flac"));
        Assert.False(MediaDurationReader.IsMediaExtension("txt"));
        Assert.False(MediaDurationReader.IsMediaExtension("pdf"));

        Assert.Equal("Duration: 02:05", MediaDurationReader.FormatDurationSummary(1, 1, 125));
        Assert.Equal("Duration: …", MediaDurationReader.FormatDurationSummary(0, 1, 0, scanning: true));
        Assert.Equal("", MediaDurationReader.FormatDurationSummary(0, 1, 0, scanning: false));
        Assert.Equal("3 media · 01:05:10 total", MediaDurationReader.FormatDurationSummary(3, 3, 3910));
        Assert.Equal("2/3 media · 03:20 total (scanning…)", MediaDurationReader.FormatDurationSummary(2, 3, 200, scanning: true));
    }

    [Fact]
    public void TryReadDurationSeconds_ParsesWav()
    {
        // byteRate = 1000 B/s, data = 5000 B -> 5.0 s (allocate real payload so end - payload matches)
        const int dataSize = 5000;
        byte[] wav = new byte[44 + dataSize];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(wav, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(4, 4), 36 + dataSize);
        Encoding.ASCII.GetBytes("WAVE").CopyTo(wav, 8);
        Encoding.ASCII.GetBytes("fmt ").CopyTo(wav, 12);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(20, 2), 1); // PCM
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(22, 2), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(24, 4), 500);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(28, 4), 1000);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(32, 2), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(34, 2), 16);
        Encoding.ASCII.GetBytes("data").CopyTo(wav, 36);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(40, 4), dataSize);

        string path = WriteTemp("wav", wav);
        try
        {
            Assert.True(MediaDurationReader.TryReadDurationSeconds(path, out double sec));
            Assert.Equal(5.0, sec, precision: 3);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void TryReadDurationSeconds_ParsesMp4MvhdV0AndV1()
    {
        // v0: timescale=1000, duration=12500 -> 12.5s
        byte[] mvhdV0 = new byte[8 + 20];
        BinaryPrimitives.WriteUInt32BigEndian(mvhdV0.AsSpan(0, 4), (uint)mvhdV0.Length);
        Encoding.ASCII.GetBytes("mvhd").CopyTo(mvhdV0, 4);
        mvhdV0[8] = 0; // version 0
        BinaryPrimitives.WriteUInt32BigEndian(mvhdV0.AsSpan(8 + 12, 4), 1000);
        BinaryPrimitives.WriteUInt32BigEndian(mvhdV0.AsSpan(8 + 16, 4), 12500);

        byte[] moovV0 = new byte[8 + mvhdV0.Length];
        BinaryPrimitives.WriteUInt32BigEndian(moovV0.AsSpan(0, 4), (uint)moovV0.Length);
        Encoding.ASCII.GetBytes("moov").CopyTo(moovV0, 4);
        mvhdV0.CopyTo(moovV0, 8);

        string p0 = WriteTemp("mp4", moovV0);
        try
        {
            Assert.True(MediaDurationReader.TryReadDurationSeconds(p0, out double sec));
            Assert.Equal(12.5, sec, precision: 3);
        }
        finally { File.Delete(p0); }

        // v1: timescale=600, duration=18000 -> 30.0s
        byte[] mvhdV1 = new byte[8 + 32];
        BinaryPrimitives.WriteUInt32BigEndian(mvhdV1.AsSpan(0, 4), (uint)mvhdV1.Length);
        Encoding.ASCII.GetBytes("mvhd").CopyTo(mvhdV1, 4);
        mvhdV1[8] = 1; // version 1
        BinaryPrimitives.WriteUInt32BigEndian(mvhdV1.AsSpan(8 + 20, 4), 600);
        BinaryPrimitives.WriteUInt64BigEndian(mvhdV1.AsSpan(8 + 24, 8), 18000);

        byte[] moovV1 = new byte[8 + mvhdV1.Length];
        BinaryPrimitives.WriteUInt32BigEndian(moovV1.AsSpan(0, 4), (uint)moovV1.Length);
        Encoding.ASCII.GetBytes("moov").CopyTo(moovV1, 4);
        mvhdV1.CopyTo(moovV1, 8);

        string p1 = WriteTemp("m4a", moovV1);
        try
        {
            Assert.True(MediaDurationReader.TryReadDurationSeconds(p1, out double sec));
            Assert.Equal(30.0, sec, precision: 3);
        }
        finally { File.Delete(p1); }
    }

    [Fact]
    public void TryReadDurationSeconds_ParsesFlac()
    {
        // sampleRate=48000, totalSamples=48000*7 = 336000 -> 7.0s
        byte[] flac = new byte[42];
        Encoding.ASCII.GetBytes("fLaC").CopyTo(flac, 0);
        flac[4] = 0x80; // last=1, type=0 (STREAMINFO)
        flac[7] = 34;   // length=34
        uint sr = 48000;
        flac[18] = (byte)(sr >> 12);
        flac[19] = (byte)(sr >> 4);
        flac[20] = (byte)((sr & 0x0F) << 4);
        ulong samples = 336000;
        flac[21] = (byte)((samples >> 32) & 0x0F);
        flac[22] = (byte)(samples >> 24);
        flac[23] = (byte)(samples >> 16);
        flac[24] = (byte)(samples >> 8);
        flac[25] = (byte)samples;

        string path = WriteTemp("flac", flac);
        try
        {
            Assert.True(MediaDurationReader.TryReadDurationSeconds(path, out double sec));
            Assert.Equal(7.0, sec, precision: 3);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void TryReadDurationSeconds_ParsesMkvAndAvi()
    {
        // MKV: Segment -> Info -> Duration (float64 = 42500.0 ms -> 42.5 s)
        using var ms = new MemoryStream();
        ms.Write([0x18, 0x53, 0x80, 0x67, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]); // Segment unknown len
        ms.Write([0x15, 0x49, 0xA9, 0x66, 0x8B]); // Info, len = 11 (2 id + 1 size + 8 float64)
        ms.Write([0x44, 0x89, 0x88]); // Duration, len = 8
        byte[] f64 = new byte[8];
        BinaryPrimitives.WriteDoubleBigEndian(f64, 42500.0);
        ms.Write(f64);

        string mkv = WriteTemp("mkv", ms.ToArray());
        try
        {
            Assert.True(MediaDurationReader.TryReadDurationSeconds(mkv, out double sec));
            Assert.Equal(42.5, sec, precision: 3);
        }
        finally { File.Delete(mkv); }

        // AVI: RIFF AVI LIST hdrl avih (microSecPerFrame = 40000 (25fps), totalFrames = 250 -> 10.0s)
        byte[] avi = new byte[12 + 12 + 28];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(avi, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(avi.AsSpan(4, 4), (uint)(avi.Length - 8));
        Encoding.ASCII.GetBytes("AVI ").CopyTo(avi, 8);
        Encoding.ASCII.GetBytes("LIST").CopyTo(avi, 12);
        BinaryPrimitives.WriteUInt32LittleEndian(avi.AsSpan(16, 4), 4 + 28);
        Encoding.ASCII.GetBytes("hdrl").CopyTo(avi, 20);
        Encoding.ASCII.GetBytes("avih").CopyTo(avi, 24);
        BinaryPrimitives.WriteUInt32LittleEndian(avi.AsSpan(28, 4), 20);
        BinaryPrimitives.WriteUInt32LittleEndian(avi.AsSpan(32, 4), 40000);
        BinaryPrimitives.WriteUInt32LittleEndian(avi.AsSpan(32 + 16, 4), 250);

        string aviPath = WriteTemp("avi", avi);
        try
        {
            Assert.True(MediaDurationReader.TryReadDurationSeconds(aviPath, out double sec));
            Assert.Equal(10.0, sec, precision: 3);
        }
        finally { File.Delete(aviPath); }
    }

    [Fact]
    public void TryReadDurationSeconds_ParsesOggOpusAndMp3Cbr()
    {
        // Ogg Opus: granule = 48000 * 9 -> 9.0s
        byte[] ogg = new byte[64];
        Encoding.ASCII.GetBytes("OggS").CopyTo(ogg, 0);
        BinaryPrimitives.WriteInt64LittleEndian(ogg.AsSpan(6, 8), 48000L * 9);
        ogg[26] = 1;
        ogg[27] = 8;
        Encoding.ASCII.GetBytes("OpusHead").CopyTo(ogg, 28);

        string oggPath = WriteTemp("opus", ogg);
        try
        {
            Assert.True(MediaDurationReader.TryReadDurationSeconds(oggPath, out double sec));
            Assert.Equal(9.0, sec, precision: 3);
        }
        finally { File.Delete(oggPath); }

        // MP3 CBR: 128 kbps (= 16000 B/s), 160000 bytes -> 10.0s
        byte[] mp3 = new byte[160000];
        mp3[0] = 0xFF;
        mp3[1] = 0xFB; // MPEG1 Layer III, no CRC
        mp3[2] = 0x90; // 128 kbps, 44100 Hz
        mp3[3] = 0x00;

        string mp3Path = WriteTemp("mp3", mp3);
        try
        {
            Assert.True(MediaDurationReader.TryReadDurationSeconds(mp3Path, out double sec));
            Assert.Equal(10.0, sec, precision: 2);
        }
        finally { File.Delete(mp3Path); }
    }
}
