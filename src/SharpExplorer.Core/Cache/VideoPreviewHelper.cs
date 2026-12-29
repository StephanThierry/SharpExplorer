using System.Globalization;

namespace SharpExplorer.Core.Cache;

public readonly record struct VideoMetadata(double DurationSeconds, int Width, int Height, string Codec);

/// <summary>
/// Pure, NativeAOT-safe helpers for parsing `ffprobe` metadata output and computing
/// progressive video preview screenshot timestamps (default: 15%, 38%, 62%, 85%).
/// </summary>
public static class VideoPreviewHelper
{
    public const double GridThumbnailSeekSeconds = 12.0;

    public static readonly int[] DefaultSamplePercents = [15, 38, 62, 85];

    private static readonly double[] UnknownDurationFallbacks = [2.0, 10.0, 30.0, 60.0];

    /// <summary>
    /// Computes the seek timestamp for a video grid thumbnail: configured seek seconds (default 12 s),
    /// or the 50% midpoint (clamped inside the clip) when a known duration is shorter than the target.
    /// </summary>
    public static double ComputeGridThumbnailTimestamp(double knownDurationSeconds, double seekSeconds = GridThumbnailSeekSeconds)
    {
        double target = double.IsFinite(seekSeconds) && seekSeconds >= 0 ? seekSeconds : GridThumbnailSeekSeconds;
        if (double.IsFinite(knownDurationSeconds) && knownDurationSeconds > 0 && knownDurationSeconds < target)
            return Math.Max(0.0, Math.Min(knownDurationSeconds - 0.1, knownDurationSeconds * 0.5));
        return target;
    }

    public static VideoMetadata ParseFfprobeKeyValue(string stdout)
    {
        double duration = 0;
        int width = 0;
        int height = 0;
        string codec = "";

        if (string.IsNullOrWhiteSpace(stdout))
            return new VideoMetadata(duration, width, height, codec);

        foreach (var rawLine in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = rawLine.IndexOf('=');
            if (eq <= 0 || eq >= rawLine.Length - 1) continue;

            var key = rawLine.AsSpan(0, eq).Trim();
            var val = rawLine.AsSpan(eq + 1).Trim();

            if (key.Equals("duration", StringComparison.OrdinalIgnoreCase))
            {
                if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)
                    && double.IsFinite(d) && d > 0)
                {
                    duration = d;
                }
            }
            else if (key.Equals("width", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) && w > 0)
                    width = w;
            }
            else if (key.Equals("height", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) && h > 0)
                    height = h;
            }
            else if (key.Equals("codec_name", StringComparison.OrdinalIgnoreCase))
            {
                string s = val.ToString();
                if (!string.Equals(s, "N/A", StringComparison.OrdinalIgnoreCase))
                    codec = s;
            }
        }

        return new VideoMetadata(duration, width, height, codec);
    }

    public static double[] ComputeSampleTimestamps(double durationSeconds, ReadOnlySpan<int> percents)
    {
        var result = new double[percents.Length];
        if (!double.IsFinite(durationSeconds) || durationSeconds <= 0)
        {
            for (int i = 0; i < percents.Length; i++)
                result[i] = i < UnknownDurationFallbacks.Length ? UnknownDurationFallbacks[i] : UnknownDurationFallbacks[^1];
            return result;
        }

        double maxSec = Math.Max(0.0, durationSeconds - 0.1);
        for (int i = 0; i < percents.Length; i++)
        {
            double frac = Math.Clamp(percents[i], 0, 100) / 100.0;
            result[i] = Math.Clamp(durationSeconds * frac, 0.0, maxSec);
        }
        return result;
    }

    public static string FormatTimestamp(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
            seconds = 0;

        long total = (long)Math.Floor(seconds);
        long hours = total / 3600;
        long mins = (total % 3600) / 60;
        long secs = total % 60;

        return hours > 0
            ? string.Format(CultureInfo.InvariantCulture, "{0:D2}:{1:D2}:{2:D2}", hours, mins, secs)
            : string.Format(CultureInfo.InvariantCulture, "{0:D2}:{1:D2}", mins, secs);
    }
}
