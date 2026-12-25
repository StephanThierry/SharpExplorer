using System.Security.Cryptography;

namespace SharpExplorer.Core.Utilities;

public sealed record FileChecksums(string Sha256, string Sha1, string Md5, string Crc32Hex);

public sealed record FolderDiffEntry(string RelativePath, string Status, long LeftSize, long RightSize);

public enum GitFileStatus : byte
{
    Clean = 0,
    Modified = 1,
    Added = 2,
    Deleted = 3,
    Untracked = 4,
    Ignored = 5,
}

/// <summary>
/// Milestone 5 utility suite (active default from `q-m5-utilities`):
/// - Checksum hashing (SHA-256, SHA-1, MD5, CRC32)
/// - File & Folder compare
/// - Git porcelain status badge parser
/// </summary>
public static class ExplorerUtilities
{
    public static FileChecksums ComputeChecksums(string filePath)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);

        uint crc = 0xFFFFFFFF;
        byte[] buf = new byte[64 * 1024];
        int read;
        while ((read = fs.Read(buf, 0, buf.Length)) > 0)
        {
            var span = buf.AsSpan(0, read);
            sha256.AppendData(span);
            sha1.AppendData(span);
            md5.AppendData(span);
            crc = UpdateCrc32(crc, span);
        }
        crc ^= 0xFFFFFFFF;

        return new FileChecksums(
            Convert.ToHexStringLower(sha256.GetHashAndReset()),
            Convert.ToHexStringLower(sha1.GetHashAndReset()),
            Convert.ToHexStringLower(md5.GetHashAndReset()),
            crc.ToString("x8"));
    }

    private static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int b = 0; b < 8; b++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return crc;
    }

    public static List<FolderDiffEntry> CompareFolders(string leftDir, string rightDir)
    {
        var leftFiles = Directory.EnumerateFiles(leftDir, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(leftDir, f), f => new FileInfo(f).Length, StringComparer.OrdinalIgnoreCase);
        var rightFiles = Directory.EnumerateFiles(rightDir, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(rightDir, f), f => new FileInfo(f).Length, StringComparer.OrdinalIgnoreCase);

        var allKeys = leftFiles.Keys.Union(rightFiles.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase);
        var diffs = new List<FolderDiffEntry>();

        foreach (var rel in allKeys)
        {
            bool inL = leftFiles.TryGetValue(rel, out long ls);
            bool inR = rightFiles.TryGetValue(rel, out long rs);

            if (inL && !inR) diffs.Add(new FolderDiffEntry(rel, "Only in left", ls, 0));
            else if (!inL && inR) diffs.Add(new FolderDiffEntry(rel, "Only in right", 0, rs));
            else if (ls != rs) diffs.Add(new FolderDiffEntry(rel, "Size differs", ls, rs));
            else
            {
                var hL = SHA256.HashData(File.ReadAllBytes(Path.Combine(leftDir, rel)));
                var hR = SHA256.HashData(File.ReadAllBytes(Path.Combine(rightDir, rel)));
                bool same = CryptographicOperations.FixedTimeEquals(hL, hR);
                diffs.Add(new FolderDiffEntry(rel, same ? "Identical" : "Content differs", ls, rs));
            }
        }
        return diffs;
    }

    public static Dictionary<string, GitFileStatus> ParseGitPorcelainStatus(string porcelainOutput)
    {
        var map = new Dictionary<string, GitFileStatus>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLine in porcelainOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (rawLine.Length < 4) continue;
            string xy = rawLine[..2];
            string path = rawLine[3..].Trim();
            var status = xy switch
            {
                "??" => GitFileStatus.Untracked,
                "!!" => GitFileStatus.Ignored,
                _ when xy.Contains('D') => GitFileStatus.Deleted,
                _ when xy.Contains('A') => GitFileStatus.Added,
                _ when xy.Contains('M') => GitFileStatus.Modified,
                _ => GitFileStatus.Clean,
            };
            map[path.Replace('/', '\\')] = status;
        }
        return map;
    }
}
