using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;

namespace SharpExplorer.Core.Cache;

public sealed class ExternalPreviewPluginManifest
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Extensions { get; set; } = [];
    public string Executable { get; set; } = "";
    public List<string> Args { get; set; } = ["{path}"];
    public string Output { get; set; } = "text"; // "text" or "image"
    public int TimeoutSeconds { get; set; } = 10;
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ExternalPreviewPluginManifest))]
public sealed partial class PreviewPluginJsonContext : JsonSerializerContext;

/// <summary>
/// Pure, NativeAOT-safe, zero-dependency preview parsers for common file formats
/// (JSON, CSV/TSV, DOCX/XLSX/PPTX/EPUB XML, and basic PDF metadata).
/// </summary>
public static class PreviewParsers
{
    public const int MaxTextChars = 24 * 1024;
    public const int MaxNfoBytes = 96 * 1024;

    // Exact IBM CP437 mapping for bytes 0x80..0xFF (includes box-drawing & block-shading glyphs 0xB0..0xDF)
    private static readonly char[] Cp437HighBytes =
    [
        'Ç', 'ü', 'é', 'â', 'ä', 'à', 'å', 'ç', 'ê', 'ë', 'è', 'ï', 'î', 'ì', 'Ä', 'Å',
        'É', 'æ', 'Æ', 'ô', 'ö', 'ò', 'û', 'ù', 'ÿ', 'Ö', 'Ü', '¢', '£', '¥', '₧', 'ƒ',
        'á', 'í', 'ó', 'ú', 'ñ', 'Ñ', 'ª', 'º', '¿', '⌐', '¬', '½', '¼', '¡', '«', '»',
        '░', '▒', '▓', '│', '┤', '╡', '╢', '╖', '╕', '╣', '║', '╗', '╝', '╜', '╛', '┐',
        '└', '┴', '┬', '├', '─', '┼', '╞', '╟', '╚', '╔', '╩', '╦', '╠', '═', '╬', '╧',
        '╨', '╤', '╥', '╙', '╘', '╒', '╓', '╫', '╪', '┘', '┌', '█', '▄', '▌', '▐', '▀',
        'α', 'ß', 'Γ', 'π', 'Σ', 'σ', 'µ', 'τ', 'Φ', 'Θ', 'Ω', 'δ', '∞', 'φ', 'ε', '∩',
        '≡', '±', '≥', '≤', '⌠', '⌡', '÷', '≈', '°', '∙', '·', '√', 'ⁿ', '²', '■', '\u00A0',
    ];

    public static bool IsAsciiArtExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext)) return false;
        string clean = ext.Trim().TrimStart('.');
        return clean.Equals("nfo", StringComparison.OrdinalIgnoreCase)
            || clean.Equals("diz", StringComparison.OrdinalIgnoreCase)
            || clean.Equals("asc", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Decodes scene/ASCII-art `.nfo` / `.diz` / `.asc` files preserving exact column alignment.
    /// Detects BOMs and genuine UTF-8 box-drawing files while decoding classic IBM CP437 byte streams
    /// cleanly (avoiding false-positive UTF-8 collisions like 0xDB 0xB0 -> U+06F0).
    /// </summary>
    public static (string Text, string EncodingName) DecodeNfoBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
            return ("", "ASCII");

        string raw;
        string encName;

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            raw = Encoding.UTF8.GetString(bytes[3..]);
            encName = "UTF-8";
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            raw = Encoding.Unicode.GetString(bytes[2..]);
            encName = "UTF-16";
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            raw = Encoding.BigEndianUnicode.GetString(bytes[2..]);
            encName = "UTF-16";
        }
        else
        {
            bool hasHighByte = false;
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] >= 0x80) { hasHighByte = true; break; }
            }

            if (!hasHighByte)
            {
                raw = DecodeAsciiOrCp437(bytes);
                encName = "ASCII";
            }
            else if (TryDecodeGenuineUtf8Nfo(bytes, out string? utf8Text))
            {
                raw = utf8Text;
                encName = "UTF-8";
            }
            else
            {
                raw = DecodeAsciiOrCp437(bytes);
                encName = "CP437";
            }
        }

        return (NormalizeAndExpandTabs(raw, tabWidth: 8), encName);
    }

    private static bool TryDecodeGenuineUtf8Nfo(ReadOnlySpan<byte> bytes, out string utf8Text)
    {
        utf8Text = "";
        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            string decoded = strictUtf8.GetString(bytes);
            bool hasBoxOrBlock = false;
            bool hasSuspiciousTwoByte = false;
            for (int i = 0; i < decoded.Length; i++)
            {
                char ch = decoded[i];
                if (ch is >= '\u2500' and <= '\u259F')
                    hasBoxOrBlock = true;
                else if (ch is >= '\u0300' and <= '\u07FF')
                    hasSuspiciousTwoByte = true;
            }
            if (!hasBoxOrBlock && hasSuspiciousTwoByte)
                return false;

            utf8Text = decoded;
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static string DecodeAsciiOrCp437(ReadOnlySpan<byte> bytes)
    {
        var chars = new char[bytes.Length];
        for (int i = 0; i < bytes.Length; i++)
        {
            byte b = bytes[i];
            chars[i] = b == 0 ? ' ' : (b < 0x80 ? (char)b : Cp437HighBytes[b - 0x80]);
        }
        return new string(chars);
    }

    private static string NormalizeAndExpandTabs(string input, int tabWidth)
    {
        if (input.Length == 0) return "";
        var sb = new StringBuilder(input.Length + 64);
        int col = 0;
        for (int i = 0; i < input.Length; i++)
        {
            char ch = input[i];
            if (ch == '\r')
            {
                if (i + 1 < input.Length && input[i + 1] == '\n')
                    i++;
                sb.Append('\n');
                col = 0;
            }
            else if (ch == '\n')
            {
                sb.Append('\n');
                col = 0;
            }
            else if (ch == '\t')
            {
                int spaces = tabWidth - (col % tabWidth);
                sb.Append(' ', spaces);
                col += spaces;
            }
            else
            {
                sb.Append(ch);
                col++;
            }
        }
        return sb.ToString();
    }

    public static ExternalPreviewPluginManifest? ParsePluginManifest(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var m = JsonSerializer.Deserialize(json, PreviewPluginJsonContext.Default.ExternalPreviewPluginManifest);
            if (m is null || string.IsNullOrWhiteSpace(m.Id) || string.IsNullOrWhiteSpace(m.Executable) || m.Extensions.Count == 0)
                return null;
            return m;
        }
        catch
        {
            return null;
        }
    }

    public static string? TryFormatJson(string rawJson, int maxChars = MaxTextChars)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) return "";
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
            {
                doc.WriteTo(writer);
            }
            string formatted = Encoding.UTF8.GetString(ms.ToArray());
            return Truncate(formatted, maxChars);
        }
        catch
        {
            return null;
        }
    }

    public static string FormatCsvPreview(string raw, char delimiter = ',', int maxRows = 60, int maxColWidth = 28)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var rows = new List<string[]>();
        foreach (var line in raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            rows.Add(ParseDelimitedLine(line, delimiter));
            if (rows.Count >= maxRows) break;
        }
        if (rows.Count == 0) return "";

        int cols = 0;
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Length > cols) cols = rows[i].Length;
        cols = Math.Min(cols, 12);

        var widths = new int[cols];
        for (int r = 0; r < rows.Count; r++)
        {
            for (int c = 0; c < Math.Min(rows[r].Length, cols); c++)
            {
                int len = Math.Min(rows[r][c].Length, maxColWidth);
                if (len > widths[c]) widths[c] = len;
            }
        }

        var sb = new StringBuilder();
        for (int r = 0; r < rows.Count; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (c > 0) sb.Append("  │  ");
                string cell = c < rows[r].Length ? rows[r][c] : "";
                if (cell.Length > maxColWidth) cell = cell[..(maxColWidth - 1)] + "…";
                sb.Append(cell.PadRight(widths[c]));
            }
            sb.AppendLine();
            if (r == 0 && rows.Count > 1)
            {
                for (int c = 0; c < cols; c++)
                {
                    if (c > 0) sb.Append("──┼──");
                    sb.Append(new string('─', Math.Max(1, widths[c])));
                }
                sb.AppendLine();
            }
        }
        return Truncate(sb.ToString(), MaxTextChars);
    }

    private static string[] ParseDelimitedLine(string line, char delimiter)
    {
        var cells = new List<string>();
        var cur = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (ch == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    cur.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (ch == delimiter && !inQuotes)
            {
                cells.Add(cur.ToString().Trim());
                cur.Clear();
            }
            else
            {
                cur.Append(ch);
            }
        }
        cells.Add(cur.ToString().Trim());
        return cells.ToArray();
    }

    public static string? ExtractOfficeText(string fullPath, string extension, int maxChars = MaxTextChars)
    {
        string ext = extension.TrimStart('.').ToLowerInvariant();
        using var zip = ZipFile.OpenRead(fullPath);

        if (ext == "docx")
        {
            var entry = zip.GetEntry("word/document.xml");
            return entry is null ? null : ExtractXmlText(entry, paragraphTag: "p", breakTag: "br", maxChars);
        }

        if (ext == "pptx")
        {
            var sb = new StringBuilder();
            var slides = zip.Entries
                .Where(e => e.FullName.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase)
                    && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase)
                .Take(12);

            int idx = 1;
            foreach (var slide in slides)
            {
                string txt = ExtractXmlText(slide, paragraphTag: "p", breakTag: "br", maxChars - sb.Length);
                if (!string.IsNullOrWhiteSpace(txt))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"── Slide {idx} ──");
                    sb.AppendLine(txt.Trim());
                    sb.AppendLine();
                }
                idx++;
                if (sb.Length >= maxChars) break;
            }
            return Truncate(sb.ToString().Trim(), maxChars);
        }

        if (ext == "xlsx")
        {
            var sb = new StringBuilder();
            var sheets = zip.Entries
                .Where(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase)
                    && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase)
                .Take(6)
                .ToList();

            var sharedStrings = new List<string>();
            var sstEntry = zip.GetEntry("xl/sharedStrings.xml");
            if (sstEntry is not null)
            {
                using var s = sstEntry.Open();
                using var xr = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true });
                var cur = new StringBuilder();
                bool inSi = false;
                while (xr.Read())
                {
                    if (xr.NodeType == XmlNodeType.Element && xr.LocalName == "si") { inSi = true; cur.Clear(); }
                    else if (xr.NodeType == XmlNodeType.Text && inSi) cur.Append(xr.Value);
                    else if (xr.NodeType == XmlNodeType.EndElement && xr.LocalName == "si")
                    {
                        sharedStrings.Add(cur.ToString());
                        inSi = false;
                        if (sharedStrings.Count >= 5000) break;
                    }
                }
            }

            if (sheets.Count > 0)
            {
                using var s = sheets[0].Open();
                using var xr = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true });
                var rowValues = new List<string>();
                string? cellType = null;
                bool inVal = false;
                int rowCount = 0;

                while (xr.Read() && rowCount < 50 && sb.Length < maxChars)
                {
                    if (xr.NodeType == XmlNodeType.Element)
                    {
                        if (xr.LocalName == "row") rowValues.Clear();
                        else if (xr.LocalName == "c") cellType = xr.GetAttribute("t");
                        else if (xr.LocalName == "v" || xr.LocalName == "t") inVal = true;
                    }
                    else if (xr.NodeType == XmlNodeType.Text && inVal)
                    {
                        string v = xr.Value;
                        if (cellType == "s" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int si)
                            && si >= 0 && si < sharedStrings.Count)
                            rowValues.Add(sharedStrings[si]);
                        else
                            rowValues.Add(v);
                    }
                    else if (xr.NodeType == XmlNodeType.EndElement)
                    {
                        if (xr.LocalName == "v" || xr.LocalName == "t") inVal = false;
                        else if (xr.LocalName == "row" && rowValues.Count > 0)
                        {
                            sb.AppendLine(string.Join("  │  ", rowValues.Take(10)));
                            rowCount++;
                        }
                    }
                }
            }

            return Truncate(sb.ToString().Trim(), maxChars);
        }

        return null;
    }

    private static string ExtractXmlText(ZipArchiveEntry entry, string paragraphTag, string breakTag, int maxChars)
    {
        var sb = new StringBuilder();
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true });
        while (reader.Read() && sb.Length < maxChars)
        {
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace)
                sb.Append(reader.Value);
            else if (reader.NodeType == XmlNodeType.Element && reader.LocalName == breakTag)
                sb.AppendLine();
            else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == paragraphTag)
                sb.AppendLine();
        }
        return Truncate(sb.ToString(), maxChars);
    }

    public static (string? Version, string? PageHint, Dictionary<string, string> Info) ParsePdfMetadata(byte[] headerAndTailBytes)
    {
        var info = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (headerAndTailBytes.Length == 0)
            return (null, null, info);

        string ascii = Encoding.Latin1.GetString(headerAndTailBytes);
        string? version = null;
        int hdr = ascii.IndexOf("%PDF-", StringComparison.Ordinal);
        if (hdr >= 0 && hdr + 8 <= ascii.Length)
            version = ascii.Substring(hdr + 5, 3).Trim();

        int pageMatches = 0;
        int idx = 0;
        while ((idx = ascii.IndexOf("/Type /Page", idx, StringComparison.Ordinal)) >= 0)
        {
            int next = idx + 11;
            if (next < ascii.Length && ascii[next] != 's')
                pageMatches++;
            idx = next;
        }
        string? pageHint = pageMatches > 0 ? $"{pageMatches}+" : null;

        foreach (string key in new[] { "Title", "Author", "Subject", "Creator", "Producer" })
        {
            string marker = $"/{key} (";
            int k = ascii.IndexOf(marker, StringComparison.Ordinal);
            if (k < 0) continue;
            int start = k + marker.Length;
            int end = ascii.IndexOf(')', start);
            if (end > start && end - start < 240)
            {
                string val = ascii[start..end].Trim();
                if (val.Length > 0 && val.All(c => c >= 32 && c < 127))
                    info[key] = val;
            }
        }

        return (version, pageHint, info);
    }

    public static (string? Version, int Width, int Height, string ColorMode) ParseXcfHeader(ReadOnlySpan<byte> header)
    {
        // GIMP XCF header: "gimp xcf " (9 bytes) + version ("file" or "v001".."v014", 4 bytes) + NUL (1 byte)
        // followed by big-endian uint32 width (offset 14), height (offset 18), base_type (offset 22: 0=RGB, 1=Grayscale, 2=Indexed)
        if (header.Length < 26)
            return (null, 0, 0, "Unknown");

        var magic = "gimp xcf "u8;
        if (!header[..9].SequenceEqual(magic))
            return (null, 0, 0, "Unknown");

        string ver = Encoding.ASCII.GetString(header.Slice(9, 4)).Trim('\0', ' ');
        int width = (header[14] << 24) | (header[15] << 16) | (header[16] << 8) | header[17];
        int height = (header[18] << 24) | (header[19] << 16) | (header[20] << 8) | header[21];
        int baseType = (header[22] << 24) | (header[23] << 16) | (header[24] << 8) | header[25];

        string mode = baseType switch
        {
            0 => "RGB",
            1 => "Grayscale",
            2 => "Indexed",
            _ => "Unknown",
        };
        return (ver, width, height, mode);
    }

    private static string Truncate(string s, int maxChars)
        => s.Length <= maxChars ? s : s[..maxChars] + $"{Environment.NewLine}{Environment.NewLine}… (truncated)";
}
