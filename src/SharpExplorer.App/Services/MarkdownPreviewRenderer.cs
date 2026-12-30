using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace SharpExplorer.App.Services;

/// <summary>
/// Lightweight, zero-dependency, NativeAOT-safe Markdown → Avalonia controls renderer
/// for the Preview Pane. Supports headings, paragraphs, inline bold/italic/code/links,
/// bullet/numbered/task lists, fenced code blocks, blockquotes, horizontal rules,
/// GFM pipe tables, and local images (resolved relative to the markdown file's folder).
/// </summary>
public static class MarkdownPreviewRenderer
{
    private static readonly Regex ImageRegex = new(@"^!\[(?<alt>[^\]]*)\]\((?<src><[^>]+>|[^)\s]+)(?:\s+""[^""]*"")?\)\s*$", RegexOptions.Compiled);
    private static readonly Regex HtmlImgRegex = new(@"<img\b[^>]*\bsrc\s*=\s*[""'](?<src>[^""']+)[""'][^>]*/?>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex HtmlAltRegex = new(@"\balt\s*=\s*[""'](?<alt>[^""']*)[""']", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex HtmlWidthRegex = new(@"\bwidth\s*=\s*[""']?(?<width>\d+)[""']?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex HtmlAlignCenterRegex = new(@"\balign\s*=\s*[""']center[""']", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex OrderedListRegex = new(@"^\s*(\d+)\.\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex InlineRegex = new(
        @"<br\s*/?>|`(?<code>[^`]+)`|<code>(?<htmlCode>.*?)</code>|<sub>(?<sub>.*?)</sub>|<sup>(?<sup>.*?)</sup>|<(?:b|strong)>(?<htmlBold>.*?)</(?:b|strong)>|<(?:i|em)>(?<htmlItalic>.*?)</(?:i|em)>|\\(?<escaped>[\\*_`\[\]<>#\-+])|\*\*(?<bold>.+?)\*\*|(?<!\*)\*(?<italic>[^*\n]+?)\*(?!\*)|\[(?<linkText>[^\]]+)\]\((?<linkUrl>[^)]+)\)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

    public sealed record ThemePalette(
        IBrush Text,
        IBrush Muted,
        IBrush Surface2,
        IBrush Border,
        IBrush Accent,
        IBrush AccentBg);

    public static Control Render(
        string markdown,
        string baseDirectory,
        ThemePalette palette,
        CancellationToken ct,
        List<Bitmap>? ownedBitmaps = null)
    {
        var root = new StackPanel { Spacing = 8 };
        string[] lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        int i = 0;
        while (i < lines.Length)
        {
            string line = lines[i];
            string trimmed = line.Trim();

            if (trimmed.Length == 0)
            {
                i++;
                continue;
            }

            // Fenced code block
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                i++;
                var codeLines = new List<string>();
                while (i < lines.Length && !lines[i].Trim().StartsWith("```", StringComparison.Ordinal))
                {
                    codeLines.Add(lines[i]);
                    i++;
                }
                if (i < lines.Length) i++; // consume closing fence

                var codeText = new SelectableTextBlock
                {
                    Text = string.Join(Environment.NewLine, codeLines),
                    FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New, monospace"),
                    FontSize = 11.2,
                    Foreground = palette.Text,
                    TextWrapping = TextWrapping.NoWrap,
                    Margin = new Thickness(10, 8, 10, 8)
                };
                var codeScroll = new ScrollViewer
                {
                    AllowAutoHide = false,
                    HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                    Content = codeText
                };
                root.Children.Add(new Border
                {
                    Background = palette.Surface2,
                    BorderBrush = palette.Border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    ClipToBounds = true,
                    Child = codeScroll
                });
                continue;
            }

            // Horizontal rule
            if (IsHorizontalRule(trimmed))
            {
                root.Children.Add(new Border
                {
                    Height = 1,
                    Background = palette.Border,
                    Margin = new Thickness(0, 4)
                });
                i++;
                continue;
            }

            // Headings (# .. ######)
            if (TryParseHeading(trimmed, out int level, out string headingText))
            {
                double fontSize = level switch
                {
                    1 => 19,
                    2 => 16,
                    3 => 14,
                    4 => 13,
                    _ => 12.2
                };
                var hBlock = BuildInlineTextBlock(headingText, palette, fontSize, FontWeight.SemiBold);
                if (level <= 2)
                {
                    root.Children.Add(new StackPanel
                    {
                        Spacing = 4,
                        Margin = new Thickness(0, level == 1 ? 2 : 6, 0, 2),
                        Children =
                        {
                            hBlock,
                            new Border { Height = 1, Background = palette.Border, Opacity = 0.7 }
                        }
                    });
                }
                else
                {
                    hBlock.Margin = new Thickness(0, 4, 0, 0);
                    root.Children.Add(hBlock);
                }
                i++;
                continue;
            }

            // Standalone image ![alt](path)
            var imgMatch = ImageRegex.Match(trimmed);
            if (imgMatch.Success)
            {
                string alt = imgMatch.Groups["alt"].Value;
                string rawSrc = imgMatch.Groups["src"].Value.Trim('<', '>');
                root.Children.Add(BuildImageControl(alt, rawSrc, baseDirectory, palette, ct, ownedBitmaps));
                i++;
                continue;
            }

            // HTML image block (e.g. <img src="..." alt="..." /> or <p align="center"><img ... /></p>)
            if (TryConsumeHtmlImageBlock(lines, ref i, out string htmlSrc, out string htmlAlt, out double? htmlWidth, out bool htmlCenter))
            {
                root.Children.Add(BuildImageControl(htmlAlt, htmlSrc, baseDirectory, palette, ct, ownedBitmaps, htmlWidth, htmlCenter));
                continue;
            }

            // Blockquote
            if (trimmed.StartsWith('>'))
            {
                var qLines = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith('>'))
                {
                    string q = lines[i].TrimStart();
                    qLines.Add(q.Length > 1 && q[1] == ' ' ? q[2..] : q[1..]);
                    i++;
                }
                var qBlock = BuildInlineTextBlock(string.Join("\n", qLines), palette, 11.8, FontWeight.Normal, palette.Muted);
                root.Children.Add(new Border
                {
                    BorderBrush = palette.Accent,
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Background = palette.Surface2,
                    CornerRadius = new CornerRadius(0, 5, 5, 0),
                    Padding = new Thickness(10, 6),
                    Child = qBlock
                });
                continue;
            }

            // Simple GFM pipe table
            if (line.Contains('|') && i + 1 < lines.Length && IsTableSeparator(lines[i + 1]))
            {
                var tableRows = new List<string[]>();
                tableRows.Add(SplitTableRow(line));
                i += 2; // skip header + separator
                while (i < lines.Length && lines[i].Contains('|') && !string.IsNullOrWhiteSpace(lines[i]))
                {
                    tableRows.Add(SplitTableRow(lines[i]));
                    i++;
                }
                root.Children.Add(BuildTable(tableRows, palette));
                continue;
            }

            // Unordered / task list
            if (IsBulletLine(line))
            {
                var listPanel = new StackPanel { Spacing = 3, Margin = new Thickness(4, 0, 0, 0) };
                while (i < lines.Length && IsBulletLine(lines[i]))
                {
                    string bl = lines[i].TrimStart();
                    string content = bl[2..].TrimStart();
                    string bullet = "•";
                    if (content.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase))
                    {
                        bullet = "☑";
                        content = content[4..];
                    }
                    else if (content.StartsWith("[ ] ", StringComparison.Ordinal))
                    {
                        bullet = "☐";
                        content = content[4..];
                    }
                    listPanel.Children.Add(BuildListRow(bullet, content, palette));
                    i++;
                }
                root.Children.Add(listPanel);
                continue;
            }

            // Ordered list
            if (OrderedListRegex.IsMatch(line))
            {
                var listPanel = new StackPanel { Spacing = 3, Margin = new Thickness(4, 0, 0, 0) };
                while (i < lines.Length)
                {
                    var om = OrderedListRegex.Match(lines[i]);
                    if (!om.Success) break;
                    listPanel.Children.Add(BuildListRow($"{om.Groups[1].Value}.", om.Groups[2].Value, palette));
                    i++;
                }
                root.Children.Add(listPanel);
                continue;
            }

            // Paragraph (merge consecutive plain lines)
            var paraLines = new List<string>();
            while (i < lines.Length)
            {
                string pl = lines[i];
                string pt = pl.Trim();
                if (pt.Length == 0
                    || pt.StartsWith('#')
                    || pt.StartsWith("```", StringComparison.Ordinal)
                    || pt.StartsWith('>')
                    || IsHorizontalRule(pt)
                    || IsBulletLine(pl)
                    || OrderedListRegex.IsMatch(pl)
                    || ImageRegex.IsMatch(pt)
                    || IsHtmlImageBlockStart(pt))
                    break;
                paraLines.Add(pt);
                i++;
            }
            if (paraLines.Count > 0)
                root.Children.Add(BuildInlineTextBlock(string.Join(" ", paraLines), palette, 12, FontWeight.Normal));
            else
                i++;
        }

        return root;
    }

    private static bool IsHorizontalRule(string trimmed)
        => trimmed.Length >= 3
           && (trimmed.All(c => c is '-' or ' ') && trimmed.Count(c => c == '-') >= 3
               || trimmed.All(c => c is '*' or ' ') && trimmed.Count(c => c == '*') >= 3
               || trimmed.All(c => c is '_' or ' ') && trimmed.Count(c => c == '_') >= 3);

    private static bool TryParseHeading(string trimmed, out int level, out string text)
    {
        level = 0;
        text = "";
        int hashes = 0;
        while (hashes < trimmed.Length && hashes < 6 && trimmed[hashes] == '#')
            hashes++;
        if (hashes == 0 || hashes >= trimmed.Length || trimmed[hashes] != ' ')
            return false;
        level = hashes;
        text = trimmed[(hashes + 1)..].Trim();
        return true;
    }

    private static bool IsBulletLine(string line)
    {
        string t = line.TrimStart();
        return t.StartsWith("- ", StringComparison.Ordinal)
               || t.StartsWith("* ", StringComparison.Ordinal)
               || t.StartsWith("+ ", StringComparison.Ordinal);
    }

    private static bool IsTableSeparator(string line)
    {
        string t = line.Trim();
        if (!t.Contains('-') || !t.Contains('|')) return false;
        return t.All(c => c is '|' or '-' or ':' or ' ' or '\t');
    }

    private static string[] SplitTableRow(string line)
    {
        string t = line.Trim();
        if (t.StartsWith('|')) t = t[1..];
        if (t.EndsWith('|')) t = t[..^1];
        return t.Split('|').Select(c => c.Trim()).ToArray();
    }

    private static Control BuildTable(List<string[]> rows, ThemePalette palette)
    {
        int colCount = rows.Max(r => r.Length);
        var grid = new Grid();
        for (int c = 0; c < colCount; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        for (int r = 0; r < rows.Count; r++)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        for (int r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            for (int c = 0; c < colCount; c++)
            {
                string cellText = c < row.Length ? row[c] : "";
                var cellTb = BuildInlineTextBlock(
                    cellText,
                    palette,
                    11.4,
                    r == 0 ? FontWeight.SemiBold : FontWeight.Normal,
                    wrap: cellText.Length > 48);
                if (cellText.Length > 48)
                    cellTb.MaxWidth = 380;
                var cell = new Border
                {
                    BorderBrush = palette.Border,
                    BorderThickness = new Thickness(0, 0, c < colCount - 1 ? 1 : 0, r < rows.Count - 1 ? 1 : 0),
                    Background = r == 0 ? palette.Surface2 : Brushes.Transparent,
                    Padding = new Thickness(8, 5),
                    Child = cellTb
                };
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }

        return new ScrollViewer
        {
            AllowAutoHide = false,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new Border
            {
                BorderBrush = palette.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                ClipToBounds = true,
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = grid
            }
        };
    }

    private static Control BuildListRow(string marker, string content, ThemePalette palette)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        row.Children.Add(new TextBlock
        {
            Text = marker,
            FontSize = 12,
            Foreground = palette.Muted,
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Top
        });
        var body = BuildInlineTextBlock(content, palette, 12, FontWeight.Normal);
        Grid.SetColumn(body, 1);
        row.Children.Add(body);
        return row;
    }

    private static bool IsHtmlImageBlockStart(string trimmed)
        => trimmed.StartsWith("<img", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("<p ", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("<p>", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("<div ", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("<div>", StringComparison.OrdinalIgnoreCase);

    private static bool TryConsumeHtmlImageBlock(
        string[] lines,
        ref int index,
        out string src,
        out string alt,
        out double? width,
        out bool center)
    {
        src = "";
        alt = "";
        width = null;
        center = false;

        string firstTrimmed = lines[index].Trim();
        if (!IsHtmlImageBlockStart(firstTrimmed))
            return false;

        int end = index;
        var sb = new System.Text.StringBuilder();
        bool isWrapper = firstTrimmed.StartsWith("<p", StringComparison.OrdinalIgnoreCase)
                         || firstTrimmed.StartsWith("<div", StringComparison.OrdinalIgnoreCase);
        string closeTag = firstTrimmed.StartsWith("<div", StringComparison.OrdinalIgnoreCase) ? "</div>" : "</p>";

        while (end < lines.Length && end - index < 12)
        {
            string lt = lines[end].Trim();
            sb.Append(' ').Append(lt);
            if (!isWrapper && lt.Contains('>'))
                break;
            if (isWrapper && lt.Contains(closeTag, StringComparison.OrdinalIgnoreCase))
                break;
            end++;
        }

        string block = sb.ToString();
        var imgMatch = HtmlImgRegex.Match(block);
        if (!imgMatch.Success)
            return false;

        src = imgMatch.Groups["src"].Value.Trim();
        var altMatch = HtmlAltRegex.Match(imgMatch.Value);
        if (altMatch.Success)
            alt = altMatch.Groups["alt"].Value;
        var widthMatch = HtmlWidthRegex.Match(imgMatch.Value);
        if (widthMatch.Success && double.TryParse(widthMatch.Groups["width"].Value, out double w) && w > 0)
            width = w;
        center = HtmlAlignCenterRegex.IsMatch(block);

        index = Math.Min(end + 1, lines.Length);
        return true;
    }

    private static Control BuildImageControl(
        string alt,
        string rawSrc,
        string baseDirectory,
        ThemePalette palette,
        CancellationToken ct,
        List<Bitmap>? ownedBitmaps,
        double? maxWidthHint = null,
        bool center = false)
    {
        // External URLs are shown as a placeholder (no unexpected network requests)
        if (rawSrc.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || rawSrc.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return new Border
            {
                Background = palette.Surface2,
                BorderBrush = palette.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6),
                Child = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(alt) ? $"External image: {rawSrc}" : $"Image: {alt} ({rawSrc})",
                    FontSize = 11.2,
                    Foreground = palette.Muted,
                    TextWrapping = TextWrapping.Wrap
                }
            };
        }

        string unescaped = Uri.UnescapeDataString(rawSrc.Replace('/', Path.DirectorySeparatorChar));
        string resolvedPath = Path.IsPathRooted(unescaped)
            ? unescaped
            : Path.GetFullPath(Path.Combine(baseDirectory, unescaped));

        var img = new Image
        {
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            MaxHeight = 1200,
            HorizontalAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Left
        };
        if (maxWidthHint is double mw)
            img.MaxWidth = mw;
        var holder = new Border
        {
            Background = palette.Surface2,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6),
            ClipToBounds = true,
            HorizontalAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Left,
            Child = img
        };

        var panel = new StackPanel
        {
            Spacing = 3,
            HorizontalAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Stretch
        };
        panel.Children.Add(holder);
        if (!string.IsNullOrWhiteSpace(alt))
        {
            panel.Children.Add(new TextBlock
            {
                Text = alt,
                FontSize = 10.8,
                Foreground = palette.Muted,
                FontStyle = FontStyle.Italic,
                TextAlignment = center ? TextAlignment.Center : TextAlignment.Left,
                TextWrapping = TextWrapping.Wrap
            });
        }

        _ = Task.Run(() =>
        {
            Bitmap? bmp = null;
            try
            {
                if (!ct.IsCancellationRequested && File.Exists(resolvedPath))
                {
                    using var fs = new FileStream(resolvedPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);
                    bmp = ImageDecodeHelper.DecodeOrientedToWidth(fs, 1600, BitmapInterpolationMode.MediumQuality);
                }
            }
            catch { }

            Dispatcher.UIThread.Post(() =>
            {
                if (ct.IsCancellationRequested)
                {
                    bmp?.Dispose();
                    return;
                }
                if (bmp is not null)
                {
                    ownedBitmaps?.Add(bmp);
                    double scale = TopLevel.GetTopLevel(img)?.RenderScaling ?? 1.0;
                    if (scale <= 0) scale = 1.0;
                    double naturalDipW = bmp.PixelSize.Width / scale;
                    img.MaxWidth = maxWidthHint is double mw ? Math.Min(mw, naturalDipW) : naturalDipW;
                    img.Source = bmp;
                }
                else
                {
                    holder.Child = new TextBlock
                    {
                        Text = string.IsNullOrWhiteSpace(alt) ? $"Image not found: {rawSrc}" : $"Image not found: {alt}",
                        FontSize = 11.2,
                        Foreground = palette.Muted
                    };
                }
            });
        }, ct);

        return panel;
    }

    private static SelectableTextBlock BuildInlineTextBlock(
        string text,
        ThemePalette palette,
        double fontSize,
        FontWeight baseWeight,
        IBrush? baseForeground = null,
        bool wrap = true)
    {
        var tb = new SelectableTextBlock
        {
            FontSize = fontSize,
            FontWeight = baseWeight,
            Foreground = baseForeground ?? palette.Text,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            Padding = text.Contains('`') || text.Contains("<code", StringComparison.OrdinalIgnoreCase)
                ? new Thickness(0, 0, 10, 0)
                : default,
            Inlines = new InlineCollection()
        };

        AppendInlines(tb.Inlines, text, palette, fontSize, baseWeight, FontStyle.Normal, baseForeground ?? palette.Text, null);
        return tb;
    }

    private static void AppendInlines(
        InlineCollection inlines,
        string text,
        ThemePalette palette,
        double fontSize,
        FontWeight weight,
        FontStyle style,
        IBrush foreground,
        TextDecorationCollection? decorations)
    {
        int lastIdx = 0;
        foreach (Match m in InlineRegex.Matches(text))
        {
            if (m.Index > lastIdx)
            {
                inlines.Add(new Run(text[lastIdx..m.Index])
                {
                    FontSize = fontSize,
                    FontWeight = weight,
                    FontStyle = style,
                    Foreground = foreground,
                    TextDecorations = decorations
                });
            }

            if (m.Value.StartsWith("<br", StringComparison.OrdinalIgnoreCase))
            {
                inlines.Add(new LineBreak());
            }
            else if (m.Groups["escaped"].Success)
            {
                inlines.Add(new Run(m.Groups["escaped"].Value)
                {
                    FontSize = fontSize,
                    FontWeight = weight,
                    FontStyle = style,
                    Foreground = foreground,
                    TextDecorations = decorations
                });
            }
            else if (m.Groups["code"].Success || m.Groups["htmlCode"].Success)
            {
                string codeVal = m.Groups["code"].Success ? m.Groups["code"].Value : m.Groups["htmlCode"].Value;
                inlines.Add(new Run($"\u00A0{codeVal}\u00A0")
                {
                    FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New, monospace"),
                    FontSize = Math.Max(9.5, fontSize - 0.8),
                    FontWeight = weight,
                    FontStyle = style,
                    Background = palette.Surface2,
                    Foreground = foreground,
                    TextDecorations = decorations
                });
            }
            else if (m.Groups["sub"].Success)
            {
                AppendInlines(inlines, m.Groups["sub"].Value, palette, Math.Max(9.5, fontSize - 1.8), weight, style, palette.Muted, decorations);
            }
            else if (m.Groups["sup"].Success)
            {
                AppendInlines(inlines, m.Groups["sup"].Value, palette, Math.Max(9.5, fontSize - 1.8), weight, style, foreground, decorations);
            }
            else if (m.Groups["bold"].Success || m.Groups["htmlBold"].Success)
            {
                string val = m.Groups["bold"].Success ? m.Groups["bold"].Value : m.Groups["htmlBold"].Value;
                AppendInlines(inlines, val, palette, fontSize, FontWeight.Bold, style, foreground, decorations);
            }
            else if (m.Groups["italic"].Success || m.Groups["htmlItalic"].Success)
            {
                string val = m.Groups["italic"].Success ? m.Groups["italic"].Value : m.Groups["htmlItalic"].Value;
                AppendInlines(inlines, val, palette, fontSize, weight, FontStyle.Italic, foreground, decorations);
            }
            else if (m.Groups["linkText"].Success)
            {
                AppendInlines(inlines, m.Groups["linkText"].Value, palette, fontSize, weight, style, palette.Accent, TextDecorations.Underline);
            }

            lastIdx = m.Index + m.Length;
        }

        if (lastIdx < text.Length)
        {
            inlines.Add(new Run(text[lastIdx..])
            {
                FontSize = fontSize,
                FontWeight = weight,
                FontStyle = style,
                Foreground = foreground,
                TextDecorations = decorations
            });
        }
    }
}
