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

    private static readonly uint[] Crc32Table = BuildCrc32Table();

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int b = 0; b < 8; b++)
                c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320u : c >> 1;
            table[i] = c;
        }
        return table;
    }

    private static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < data.Length; i++)
            crc = (crc >> 8) ^ Crc32Table[(crc ^ data[i]) & 0xFF];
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
                using var leftStream = new FileStream(Path.Combine(leftDir, rel), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var rightStream = new FileStream(Path.Combine(rightDir, rel), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var hL = SHA256.HashData(leftStream);
                var hR = SHA256.HashData(rightStream);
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
            if ((xy[0] is 'R' or 'C' || xy[1] is 'R' or 'C') && path.Contains(" -> ", StringComparison.Ordinal))
            {
                int arrow = path.LastIndexOf(" -> ", StringComparison.Ordinal);
                path = path[(arrow + 4)..].Trim();
            }
            path = UnquoteGitPath(path);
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

    private static string UnquoteGitPath(string path)
    {
        if (path.Length >= 2 && path[0] == '"' && path[^1] == '"')
        {
            return path[1..^1]
                .Replace("\\\"", "\"", StringComparison.Ordinal)
                .Replace("\\\\", "\\", StringComparison.Ordinal);
        }
        return path;
    }
}
