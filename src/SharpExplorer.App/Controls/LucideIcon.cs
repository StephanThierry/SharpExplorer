using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using PathShape = Avalonia.Controls.Shapes.Path;

namespace SharpExplorer.App.Controls;

/// <summary>
/// Crisp 24x24 Lucide Clean stroke icon pack (rounded caps/joins, 1.6px default stroke).
/// NativeAOT-safe and theme-aware.
/// </summary>
public static class LucideIcon
{
    public const double DefaultStroke = 1.6;

    // Navigation & actions
    public const string Back = "M15 18L9 12L15 6";
    public const string Forward = "M9 18L15 12L9 6";
    public const string Up = "M18 15L12 9L6 15";
    public const string Refresh = "M21 12A9 9 0 1 1 18.36 5.64M21 3V9H15";
    public const string Search = "M11 4A7 7 0 1 0 11 18A7 7 0 1 0 11 4ZM20 20L16.5 16.5";
    public const string Plus = "M12 5V19M5 12H19";
    public const string Close = "M18 6L6 18M6 6L18 18";
    public const string ChevronRight = "M9 18L15 12L9 6";
    public const string ChevronDown = "M6 9L12 15L18 9";

    // Views
    public const string Details = "M4 6H20M4 12H20M4 18H20";
    public const string List = "M9 6H20M9 12H20M9 18H20M4.5 6H4.51M4.5 12H4.51M4.5 18H4.51";
    public const string GridSm = "M4 4H7.5V7.5H4ZM10.25 4H13.75V7.5H10.25ZM16.5 4H20V7.5H16.5ZM4 10.25H7.5V13.75H4ZM10.25 10.25H13.75V13.75H10.25ZM16.5 10.25H20V13.75H16.5ZM4 16.5H7.5V20H4ZM10.25 16.5H13.75V20H10.25ZM16.5 16.5H20V20H16.5Z";
    public const string GridMd = "M4 4H10V10H4ZM14 4H20V10H14ZM4 14H10V20H4ZM14 14H20V20H14Z";
    public const string GridLg = "M5 3H19A2 2 0 0 1 21 5V19A2 2 0 0 1 19 21H5A2 2 0 0 1 3 19V5A2 2 0 0 1 5 3ZM21 15L16.5 10.5L6 21M8.5 7A1.5 1.5 0 1 0 8.5 10A1.5 1.5 0 1 0 8.5 7Z";

    // Toolbar toggles
    public const string SizePercent = "M3 7H11M3 12H8M3 17H14M19.5 6.5L16.5 12.5M16.5 5.2A1.2 1.2 0 1 0 16.5 7.6A1.2 1.2 0 1 0 16.5 5.2ZM19.5 11.4A1.2 1.2 0 1 0 19.5 13.8A1.2 1.2 0 1 0 19.5 11.4Z";
    public const string DualPane = "M5 4H19A2 2 0 0 1 21 6V18A2 2 0 0 1 19 20H5A2 2 0 0 1 3 18V6A2 2 0 0 1 5 4ZM12 4V20M6.5 9H9.5M6.5 13H8.5M14.5 9H17.5M14.5 13H16.5";
    public const string PreviewPane = "M5 4H19A2 2 0 0 1 21 6V18A2 2 0 0 1 19 20H5A2 2 0 0 1 3 18V6A2 2 0 0 1 5 4ZM10 4V20M12.5 12C12.5 12 14 9.2 15.7 9.2C17.4 9.2 18.9 12 18.9 12C18.9 12 17.4 14.8 15.7 14.8C14 14.8 12.5 12 12.5 12ZM15.7 11A1 1 0 1 0 15.7 13A1 1 0 1 0 15.7 11Z";
    public const string Rename = "M12 20H21M16.5 3.5A2.1 2.1 0 0 1 19.5 6.5L7 19L3 20L4 16L16.5 3.5Z";
    public const string ThemeSun = "M12 8A4 4 0 1 0 12 16A4 4 0 1 0 12 8ZM12 2V4M12 20V22M4.93 4.93L6.34 6.34M17.66 17.66L19.07 19.07M2 12H4M20 12H22M6.34 17.66L4.93 19.07M19.07 4.93L17.66 6.34";
    public const string ThemeMoon = "M21 12.79A9 9 0 1 1 11.21 3A7 7 0 0 0 21 12.79Z";
    public const string Settings = "M12 9A3 3 0 1 0 12 15A3 3 0 1 0 12 9ZM19.4 15A1.65 1.65 0 0 0 19.73 16.82L19.79 16.88A2 2 0 1 1 16.96 19.71L16.9 19.65A1.65 1.65 0 0 0 15.08 19.32A1.65 1.65 0 0 0 14.08 20.83V21A2 2 0 1 1 10.08 21V20.91A1.65 1.65 0 0 0 9 19.4A1.65 1.65 0 0 0 7.18 19.73L7.12 19.79A2 2 0 1 1 4.29 16.96L4.35 16.9A1.65 1.65 0 0 0 4.68 15.08A1.65 1.65 0 0 0 3.17 14.08H3A2 2 0 1 1 3 10.08H3.09A1.65 1.65 0 0 0 4.6 9A1.65 1.65 0 0 0 4.27 7.18L4.21 7.12A2 2 0 1 1 7.04 4.29L7.1 4.35A1.65 1.65 0 0 0 8.92 4.68H9A1.65 1.65 0 0 0 10 3.17V3A2 2 0 1 1 14 3V3.09A1.65 1.65 0 0 0 15 4.6A1.65 1.65 0 0 0 16.82 4.27L16.88 4.21A2 2 0 1 1 19.71 7.04L19.65 7.1A1.65 1.65 0 0 0 19.32 8.92V9A1.65 1.65 0 0 0 20.83 10H21A2 2 0 1 1 21 14H20.91A1.65 1.65 0 0 0 19.4 15Z";

    // Sidebar & items
    public const string Folder = "M3 7A2 2 0 0 1 5 5H9L11 7H19A2 2 0 0 1 21 9V17A2 2 0 0 1 19 19H5A2 2 0 0 1 3 17Z";
    public const string File = "M14 2H6A2 2 0 0 0 4 4V20A2 2 0 0 0 6 22H18A2 2 0 0 0 20 20V8ZM14 2V8H20";
    public const string Video = "M4 6H15A2 2 0 0 1 17 8V16A2 2 0 0 1 15 18H4A2 2 0 0 1 2 16V8A2 2 0 0 1 4 6ZM22 8L17 12L22 16Z";
    public const string Pin = "M12 17V22M9 10.76A2 2 0 0 1 7.89 12.55L6.11 13.45A2 2 0 0 0 5 15.24V16A1 1 0 0 0 6 17H18A1 1 0 0 0 19 16V15.24A2 2 0 0 0 17.89 13.45L16.11 12.55A2 2 0 0 1 15 10.76V7A1 1 0 0 1 16 6A1 1 0 0 0 17 5V4A1 1 0 0 0 16 3H8A1 1 0 0 0 7 4V5A1 1 0 0 0 8 6A1 1 0 0 1 9 7Z";
    public const string Home = "M3 10.5L12 3L21 10.5V20A1 1 0 0 1 20 21H4A1 1 0 0 1 3 20ZM9 21V13H15V21";
    public const string Desktop = "M4 3H20A2 2 0 0 1 22 5V15A2 2 0 0 1 20 17H4A2 2 0 0 1 2 15V5A2 2 0 0 1 4 3ZM8 21H16M12 17V21";
    public const string Documents = "M14 2H6A2 2 0 0 0 4 4V20A2 2 0 0 0 6 22H18A2 2 0 0 0 20 20V8ZM14 2V8H20M8 13H16M8 17H13";
    public const string Downloads = "M12 3V15M7 10L12 15L17 10M4 20H20";

    // Drives
    public const string DriveLocal = "M5 6H19A2 2 0 0 1 21 8V16A2 2 0 0 1 19 18H5A2 2 0 0 1 3 16V8A2 2 0 0 1 5 6ZM3 13H21M7 15.5H7.01M10.5 15.5H10.51";
    public const string DriveHdd = "M6 2H18A2 2 0 0 1 20 4V20A2 2 0 0 1 18 22H6A2 2 0 0 1 4 20V4A2 2 0 0 1 6 2ZM12 5A5.5 5.5 0 1 0 12 16A5.5 5.5 0 1 0 12 5ZM12 9A1.5 1.5 0 1 0 12 12A1.5 1.5 0 1 0 12 9ZM7.5 19L10.8 12.2M15.5 19H16.5";
    public const string DriveExternal = "M8 4H16A2 2 0 0 1 18 6V16A2 2 0 0 1 16 18H8A2 2 0 0 1 6 16V6A2 2 0 0 1 8 4ZM9 18V21H15V18M10 8H14";
    public const string DriveNetwork = "M4.5 4H19.5A1.5 1.5 0 0 1 21 5.5V8.5A1.5 1.5 0 0 1 19.5 10H4.5A1.5 1.5 0 0 1 3 8.5V5.5A1.5 1.5 0 0 1 4.5 4ZM4.5 14H19.5A1.5 1.5 0 0 1 21 15.5V18.5A1.5 1.5 0 0 1 19.5 20H4.5A1.5 1.5 0 0 1 3 18.5V15.5A1.5 1.5 0 0 1 4.5 14ZM7 7H7.01M7 17H7.01M12 10V14";
    public const string DriveOptical = "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3ZM12 9A3 3 0 1 0 12 15A3 3 0 1 0 12 9ZM12 3A9 9 0 0 1 18.36 5.64";

    public static Viewbox Create(string data, double size, IBrush stroke, double strokeThickness = DefaultStroke)
    {
        var path = new PathShape
        {
            Data = Geometry.Parse(data),
            Stroke = stroke,
            StrokeThickness = strokeThickness,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Fill = Brushes.Transparent,
        };
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(path);
        return new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = canvas,
        };
    }

    public static void SetStroke(object? content, IBrush stroke)
    {
        if (content is Viewbox vb && vb.Child is Canvas c && c.Children.Count > 0 && c.Children[0] is PathShape p)
            p.Stroke = stroke;
        else if (content is PathShape direct)
            direct.Stroke = stroke;
        else if (content is PathIcon pi)
            pi.Foreground = stroke;
    }

    public static void SetData(Viewbox vb, string data)
    {
        if (vb.Child is Canvas c && c.Children.Count > 0 && c.Children[0] is PathShape p)
            p.Data = Geometry.Parse(data);
    }
}
