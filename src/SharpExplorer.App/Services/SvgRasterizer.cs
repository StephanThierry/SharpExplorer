using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace SharpExplorer.App.Services;

/// <summary>
/// Lightweight, zero-dependency, NativeAOT-safe SVG rasterizer built on Avalonia's Skia renderer.
/// Supports `<svg>`, `<g>`, `<path>`, `<rect>`, `<circle>`, `<ellipse>`, `<line>`, `<polyline>`,
/// `<polygon>`, fills/strokes/opacity/linecaps/linejoins, rounded rects, `currentColor`, and
/// basic `translate`/`scale`/`rotate` transforms.
/// </summary>
public static class SvgRasterizer
{
    private readonly record struct SvgStyle(
        string? Fill,
        string? Stroke,
        double StrokeWidth,
        double Opacity,
        double FillOpacity,
        double StrokeOpacity,
        PenLineCap LineCap,
        PenLineJoin LineJoin);

    public static Bitmap? RenderFileToBitmap(string fullPath, int maxDimensionPx, Color defaultCurrentColor)
        => RenderFileToBitmap(fullPath, maxDimensionPx, defaultCurrentColor, out _);

    public static Bitmap? RenderFileToBitmap(string fullPath, int maxDimensionPx, Color defaultCurrentColor, out string? error)
    {
        error = null;
        try
        {
            string xml;
            bool isSvgz = fullPath.EndsWith(".svgz", StringComparison.OrdinalIgnoreCase);
            using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (isSvgz)
            {
                using var gz = new GZipStream(fs, CompressionMode.Decompress);
                using var sr = new StreamReader(gz, Encoding.UTF8);
                xml = sr.ReadToEnd();
            }
            else
            {
                using var sr = new StreamReader(fs, Encoding.UTF8);
                xml = sr.ReadToEnd();
            }
            return RenderXmlToBitmap(xml, maxDimensionPx, defaultCurrentColor, out error);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    public static Bitmap? RenderXmlToBitmap(string xml, int maxDimensionPx, Color defaultCurrentColor)
        => RenderXmlToBitmap(xml, maxDimensionPx, defaultCurrentColor, out _);

    public static Bitmap? RenderXmlToBitmap(string xml, int maxDimensionPx, Color defaultCurrentColor, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(xml))
        {
            error = "SVG file is empty.";
            return null;
        }
        try
        {
            var doc = new XmlDocument { XmlResolver = null };
            using var sr = new StringReader(xml.TrimStart());
            using var xr = XmlReader.Create(sr, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                IgnoreComments = true,
            });
            doc.Load(xr);

            var root = doc.DocumentElement;
            if (root is null || !string.Equals(root.LocalName, "svg", StringComparison.OrdinalIgnoreCase))
            {
                error = "Not a valid SVG document.";
                return null;
            }

            double vbX = 0, vbY = 0, vbW = 0, vbH = 0;
            string? vbAttr = root.GetAttribute("viewBox");
            if (!string.IsNullOrWhiteSpace(vbAttr))
            {
                var nums = ParseNumbers(vbAttr);
                if (nums.Count >= 4 && nums[2] > 0 && nums[3] > 0)
                {
                    vbX = nums[0];
                    vbY = nums[1];
                    vbW = nums[2];
                    vbH = nums[3];
                }
            }

            if (vbW <= 0 || vbH <= 0)
            {
                vbW = ParseLength(root.GetAttribute("width"), 100);
                vbH = ParseLength(root.GetAttribute("height"), 100);
            }
            if (vbW <= 0) vbW = 100;
            if (vbH <= 0) vbH = 100;

            double scale = Math.Min(maxDimensionPx / vbW, maxDimensionPx / vbH);
            int pxW = Math.Clamp((int)Math.Ceiling(vbW * scale), 16, 1280);
            int pxH = Math.Clamp((int)Math.Ceiling(vbH * scale), 16, 1280);

            var rtb = new RenderTargetBitmap(new PixelSize(pxW, pxH), new Vector(96, 96));
            using (var ctx = rtb.CreateDrawingContext())
            {
                var fitMatrix = Matrix.CreateTranslation(-vbX, -vbY) * Matrix.CreateScale(pxW / vbW, pxH / vbH);
                using var _ = ctx.PushTransform(fitMatrix);

                var baseStyle = new SvgStyle(
                    Fill: GetNullIfEmpty(root.GetAttribute("fill")) ?? "#000000",
                    Stroke: GetNullIfEmpty(root.GetAttribute("stroke")),
                    StrokeWidth: ParseLength(root.GetAttribute("stroke-width"), 1.0),
                    Opacity: ParseDouble(root.GetAttribute("opacity"), 1.0),
                    FillOpacity: ParseDouble(root.GetAttribute("fill-opacity"), 1.0),
                    StrokeOpacity: ParseDouble(root.GetAttribute("stroke-opacity"), 1.0),
                    LineCap: ParseLineCap(root.GetAttribute("stroke-linecap"), PenLineCap.Flat),
                    LineJoin: ParseLineJoin(root.GetAttribute("stroke-linejoin"), PenLineJoin.Miter));

                foreach (XmlNode child in root.ChildNodes)
                {
                    if (child is XmlElement el)
                        DrawElement(ctx, el, baseStyle, defaultCurrentColor);
                }
            }
            return rtb;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    private static void DrawElement(DrawingContext ctx, XmlElement el, SvgStyle parentStyle, Color currentColor)
    {
        string tag = el.LocalName.ToLowerInvariant();
        if (tag is "defs" or "style" or "title" or "desc" or "metadata" or "clippath" or "lineargradient" or "radialgradient")
            return;

        var style = MergeStyle(el, parentStyle);
        if (style.Opacity <= 0.001) return;

        using var opacityDisp = style.Opacity < 0.999 ? ctx.PushOpacity(Math.Clamp(style.Opacity, 0, 1)) : default;
        var transform = ParseTransform(el.GetAttribute("transform"));
        using var transformDisp = transform.HasValue ? ctx.PushTransform(transform.Value) : default;

        if (tag is "g" or "svg" or "a")
        {
            foreach (XmlNode child in el.ChildNodes)
            {
                if (child is XmlElement ce)
                    DrawElement(ctx, ce, style, currentColor);
            }
            return;
        }

        IBrush? fill = ResolveBrush(style.Fill, style.FillOpacity, currentColor);
        IPen? pen = ResolvePen(style, currentColor);
        if (fill is null && pen is null) return;

        try
        {
            switch (tag)
            {
                case "path":
                {
                    string d = el.GetAttribute("d");
                    if (!string.IsNullOrWhiteSpace(d))
                        ctx.DrawGeometry(fill, pen, Geometry.Parse(d));
                    break;
                }
                case "rect":
                {
                    double x = ParseDouble(el.GetAttribute("x"), 0);
                    double y = ParseDouble(el.GetAttribute("y"), 0);
                    double w = ParseDouble(el.GetAttribute("width"), 0);
                    double h = ParseDouble(el.GetAttribute("height"), 0);
                    double rx = ParseDouble(el.GetAttribute("rx"), 0);
                    double ry = ParseDouble(el.GetAttribute("ry"), rx);
                    if (w > 0 && h > 0)
                        ctx.DrawRectangle(fill, pen, new Rect(x, y, w, h), rx, ry);
                    break;
                }
                case "circle":
                {
                    double cx = ParseDouble(el.GetAttribute("cx"), 0);
                    double cy = ParseDouble(el.GetAttribute("cy"), 0);
                    double r = ParseDouble(el.GetAttribute("r"), 0);
                    if (r > 0)
                        ctx.DrawEllipse(fill, pen, new Point(cx, cy), r, r);
                    break;
                }
                case "ellipse":
                {
                    double cx = ParseDouble(el.GetAttribute("cx"), 0);
                    double cy = ParseDouble(el.GetAttribute("cy"), 0);
                    double rx = ParseDouble(el.GetAttribute("rx"), 0);
                    double ry = ParseDouble(el.GetAttribute("ry"), 0);
                    if (rx > 0 && ry > 0)
                        ctx.DrawEllipse(fill, pen, new Point(cx, cy), rx, ry);
                    break;
                }
                case "line":
                {
                    if (pen is not null)
                    {
                        double x1 = ParseDouble(el.GetAttribute("x1"), 0);
                        double y1 = ParseDouble(el.GetAttribute("y1"), 0);
                        double x2 = ParseDouble(el.GetAttribute("x2"), 0);
                        double y2 = ParseDouble(el.GetAttribute("y2"), 0);
                        ctx.DrawLine(pen, new Point(x1, y1), new Point(x2, y2));
                    }
                    break;
                }
                case "polyline":
                case "polygon":
                {
                    var pts = ParseNumbers(el.GetAttribute("points"));
                    if (pts.Count >= 4)
                    {
                        var geo = new StreamGeometry();
                        using (var gc = geo.Open())
                        {
                            gc.BeginFigure(new Point(pts[0], pts[1]), isFilled: fill is not null);
                            for (int i = 2; i + 1 < pts.Count; i += 2)
                                gc.LineTo(new Point(pts[i], pts[i + 1]));
                            gc.EndFigure(isClosed: tag == "polygon");
                        }
                        ctx.DrawGeometry(fill, pen, geo);
                    }
                    break;
                }
            }
        }
        catch
        {
            // Skip malformed individual SVG primitives without failing the whole preview
        }
    }

    private static SvgStyle MergeStyle(XmlElement el, SvgStyle parent)
    {
        var fill = GetNullIfEmpty(el.GetAttribute("fill")) ?? parent.Fill;
        var stroke = GetNullIfEmpty(el.GetAttribute("stroke")) ?? parent.Stroke;
        double strokeW = ParseDouble(el.GetAttribute("stroke-width"), parent.StrokeWidth);
        double opacity = ParseDouble(el.GetAttribute("opacity"), 1.0);
        double fillOp = ParseDouble(el.GetAttribute("fill-opacity"), parent.FillOpacity);
        double strokeOp = ParseDouble(el.GetAttribute("stroke-opacity"), parent.StrokeOpacity);
        var cap = ParseLineCap(el.GetAttribute("stroke-linecap"), parent.LineCap);
        var join = ParseLineJoin(el.GetAttribute("stroke-linejoin"), parent.LineJoin);

        string inline = el.GetAttribute("style");
        if (!string.IsNullOrWhiteSpace(inline))
        {
            foreach (var part in inline.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = part.IndexOf(':');
                if (colon <= 0) continue;
                string k = part[..colon].Trim().ToLowerInvariant();
                string v = part[(colon + 1)..].Trim();
                switch (k)
                {
                    case "fill": fill = v; break;
                    case "stroke": stroke = v; break;
                    case "stroke-width": strokeW = ParseLength(v, strokeW); break;
                    case "opacity": opacity = ParseDouble(v, opacity); break;
                    case "fill-opacity": fillOp = ParseDouble(v, fillOp); break;
                    case "stroke-opacity": strokeOp = ParseDouble(v, strokeOp); break;
                    case "stroke-linecap": cap = ParseLineCap(v, cap); break;
                    case "stroke-linejoin": join = ParseLineJoin(v, join); break;
                }
            }
        }

        return new SvgStyle(fill, stroke, strokeW, opacity, fillOp, strokeOp, cap, join);
    }

    private static IBrush? ResolveBrush(string? spec, double opacity, Color currentColor)
    {
        if (string.IsNullOrWhiteSpace(spec) || string.Equals(spec, "none", StringComparison.OrdinalIgnoreCase))
            return null;
        if (spec.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
            return new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(opacity * 255, 0, 255), currentColor.R, currentColor.G, currentColor.B));

        Color c;
        if (string.Equals(spec, "currentColor", StringComparison.OrdinalIgnoreCase))
            c = currentColor;
        else if (!Color.TryParse(spec, out c))
            return null;

        byte a = (byte)Math.Clamp((c.A / 255.0) * opacity * 255.0, 0, 255);
        return new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
    }

    private static IPen? ResolvePen(SvgStyle s, Color currentColor)
    {
        if (s.StrokeWidth <= 0) return null;
        var brush = ResolveBrush(s.Stroke, s.StrokeOpacity, currentColor);
        return brush is null ? null : new Pen(brush, s.StrokeWidth, lineCap: s.LineCap, lineJoin: s.LineJoin);
    }

    private static Matrix? ParseTransform(string? attr)
    {
        if (string.IsNullOrWhiteSpace(attr)) return null;
        Matrix result = Matrix.Identity;
        bool any = false;
        int idx = 0;
        while (idx < attr.Length)
        {
            int open = attr.IndexOf('(', idx);
            if (open < 0) break;
            int close = attr.IndexOf(')', open);
            if (close < 0) break;
            string name = attr[idx..open].Trim().TrimStart(',').Trim().ToLowerInvariant();
            var args = ParseNumbers(attr[(open + 1)..close]);
            switch (name)
            {
                case "translate" when args.Count >= 1:
                    result = Matrix.CreateTranslation(args[0], args.Count >= 2 ? args[1] : 0) * result;
                    any = true;
                    break;
                case "scale" when args.Count >= 1:
                    result = Matrix.CreateScale(args[0], args.Count >= 2 ? args[1] : args[0]) * result;
                    any = true;
                    break;
                case "rotate" when args.Count >= 1:
                    double rad = args[0] * Math.PI / 180.0;
                    if (args.Count >= 3)
                        result = (Matrix.CreateTranslation(-args[1], -args[2]) * Matrix.CreateRotation(rad) * Matrix.CreateTranslation(args[1], args[2])) * result;
                    else
                        result = Matrix.CreateRotation(rad) * result;
                    any = true;
                    break;
            }
            idx = close + 1;
        }
        return any ? result : null;
    }

    private static string? GetNullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static double ParseDouble(string? s, double fallback)
    {
        if (string.IsNullOrWhiteSpace(s)) return fallback;
        string clean = s.Trim().TrimEnd('%');
        return double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)
            ? (s.TrimEnd().EndsWith('%') ? v / 100.0 : v)
            : fallback;
    }

    private static double ParseLength(string? s, double fallback)
    {
        if (string.IsNullOrWhiteSpace(s)) return fallback;
        string t = s.Trim();
        foreach (string suffix in new[] { "px", "pt", "em", "rem", "cm", "mm", "in" })
        {
            if (t.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                t = t[..^suffix.Length].Trim();
                break;
            }
        }
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : fallback;
    }

    private static PenLineCap ParseLineCap(string? s, PenLineCap fallback) => s?.Trim().ToLowerInvariant() switch
    {
        "round" => PenLineCap.Round,
        "square" => PenLineCap.Square,
        "butt" => PenLineCap.Flat,
        _ => fallback,
    };

    private static PenLineJoin ParseLineJoin(string? s, PenLineJoin fallback) => s?.Trim().ToLowerInvariant() switch
    {
        "round" => PenLineJoin.Round,
        "bevel" => PenLineJoin.Bevel,
        "miter" => PenLineJoin.Miter,
        _ => fallback,
    };

    private static List<double> ParseNumbers(string raw)
    {
        var list = new List<double>();
        if (string.IsNullOrWhiteSpace(raw)) return list;
        int i = 0;
        while (i < raw.Length)
        {
            while (i < raw.Length && (char.IsWhiteSpace(raw[i]) || raw[i] == ',')) i++;
            int start = i;
            if (i < raw.Length && (raw[i] == '-' || raw[i] == '+')) i++;
            while (i < raw.Length && (char.IsDigit(raw[i]) || raw[i] == '.')) i++;
            if (i < raw.Length && (raw[i] == 'e' || raw[i] == 'E'))
            {
                i++;
                if (i < raw.Length && (raw[i] == '-' || raw[i] == '+')) i++;
                while (i < raw.Length && char.IsDigit(raw[i])) i++;
            }
            if (i > start && double.TryParse(raw.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                list.Add(v);
            else if (i == start)
                i++;
        }
        return list;
    }
}
