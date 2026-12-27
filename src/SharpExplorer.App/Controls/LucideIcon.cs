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

    // Navigation & actions (Fluent Outline Win 11)
    public const string Back = "M19 12H5M5 12L11 6M5 12L11 18";
    public const string Forward = "M5 12H19M19 12L13 6M19 12L13 18";
    public const string Up = "M12 19V5M12 5L6 11M12 5L18 11";
    public const string Refresh = "M20 11A8 8 0 1 0 17.66 16.66M20 4V11H13";
    public const string Search = "M10.5 4A6.5 6.5 0 1 0 10.5 17A6.5 6.5 0 1 0 10.5 4ZM15.5 15.5L20 20";
    public const string Plus = "M12 5V19M5 12H19";
    public const string Close = "M17.5 6.5L6.5 17.5M6.5 6.5L17.5 17.5";
    public const string ChevronRight = "M9 18L15 12L9 6";
    public const string ChevronDown = "M6 9L12 15L18 9";

    // Views
    public const string Details = "M4 4H20A1 1 0 0 1 21 5V7A1 1 0 0 1 20 8H4A1 1 0 0 1 3 7V5A1 1 0 0 1 4 4ZM3 12H21M3 16.5H21M3 20H15";
    public const string List = "M8 6H20M8 12H20M8 18H20M4 6H4.01M4 12H4.01M4 18H4.01";
    public const string GridSm = "M5 4H7A1 1 0 0 1 8 5V7A1 1 0 0 1 7 8H5A1 1 0 0 1 4 7V5A1 1 0 0 1 5 4ZM11 4H13A1 1 0 0 1 14 5V7A1 1 0 0 1 13 8H11A1 1 0 0 1 10 7V5A1 1 0 0 1 11 4ZM17 4H19A1 1 0 0 1 20 5V7A1 1 0 0 1 19 8H17A1 1 0 0 1 16 7V5A1 1 0 0 1 17 4ZM5 10H7A1 1 0 0 1 8 11V13A1 1 0 0 1 7 14H5A1 1 0 0 1 4 13V11A1 1 0 0 1 5 10ZM11 10H13A1 1 0 0 1 14 11V13A1 1 0 0 1 13 14H11A1 1 0 0 1 10 13V11A1 1 0 0 1 11 10ZM17 10H19A1 1 0 0 1 20 11V13A1 1 0 0 1 19 14H17A1 1 0 0 1 16 13V11A1 1 0 0 1 17 10ZM5 16H7A1 1 0 0 1 8 17V19A1 1 0 0 1 7 20H5A1 1 0 0 1 4 19V17A1 1 0 0 1 5 16ZM11 16H13A1 1 0 0 1 14 17V19A1 1 0 0 1 13 20H11A1 1 0 0 1 10 19V17A1 1 0 0 1 11 16ZM17 16H19A1 1 0 0 1 20 17V19A1 1 0 0 1 19 20H17A1 1 0 0 1 16 19V17A1 1 0 0 1 17 16Z";
    public const string GridMd = "M5.5 4H9A1.5 1.5 0 0 1 10.5 5.5V9A1.5 1.5 0 0 1 9 10.5H5.5A1.5 1.5 0 0 1 4 9V5.5A1.5 1.5 0 0 1 5.5 4ZM15 4H18.5A1.5 1.5 0 0 1 20 5.5V9A1.5 1.5 0 0 1 18.5 10.5H15A1.5 1.5 0 0 1 13.5 9V5.5A1.5 1.5 0 0 1 15 4ZM5.5 13.5H9A1.5 1.5 0 0 1 10.5 15V18.5A1.5 1.5 0 0 1 9 20H5.5A1.5 1.5 0 0 1 4 18.5V15A1.5 1.5 0 0 1 5.5 13.5ZM15 13.5H18.5A1.5 1.5 0 0 1 20 15V18.5A1.5 1.5 0 0 1 18.5 20H15A1.5 1.5 0 0 1 13.5 18.5V15A1.5 1.5 0 0 1 15 13.5Z";
    public const string GridLg = "M6 4H18A2.5 2.5 0 0 1 20.5 6.5V17.5A2.5 2.5 0 0 1 18 20H6A2.5 2.5 0 0 1 3.5 17.5V6.5A2.5 2.5 0 0 1 6 4ZM3.5 15.5L8 11L12 15L15 12L20.5 17.5M8.5 7.2A1.3 1.3 0 1 0 8.5 9.8A1.3 1.3 0 1 0 8.5 7.2Z";

    // Toolbar toggles
    public const string SizePercent = "M4 4.5H12A1 1 0 0 1 13 5.5V6.7A1 1 0 0 1 12 7.7H4A1 1 0 0 1 3 6.7V5.5A1 1 0 0 1 4 4.5ZM4 10.4H8.5A1 1 0 0 1 9.5 11.4V12.6A1 1 0 0 1 8.5 13.6H4A1 1 0 0 1 3 12.6V11.4A1 1 0 0 1 4 10.4ZM4 16.3H14.5A1 1 0 0 1 15.5 17.3V18.5A1 1 0 0 1 14.5 19.5H4A1 1 0 0 1 3 18.5V17.3A1 1 0 0 1 4 16.3ZM20.5 7L16.5 17M16.5 6.6A0.9 0.9 0 1 0 16.5 8.4A0.9 0.9 0 1 0 16.5 6.6ZM20.5 15.6A0.9 0.9 0 1 0 20.5 17.4A0.9 0.9 0 1 0 20.5 15.6Z";
    public const string DualPane = "M5 4H19A2 2 0 0 1 21 6V18A2 2 0 0 1 19 20H5A2 2 0 0 1 3 18V6A2 2 0 0 1 5 4ZM12 4V20M6 8H9.5M6 12H9.5M6 16H8.5M14.5 8H18M14.5 12H18M14.5 16H17";
    public const string PreviewPane = "M5 4H19A2 2 0 0 1 21 6V18A2 2 0 0 1 19 20H5A2 2 0 0 1 3 18V6A2 2 0 0 1 5 4ZM10.5 4V20M6 8.5H8M6 12H8M13 15.5L15.5 12.5L18 15.5";
    public const string Rename = "M5 6H19A2 2 0 0 1 21 8V16A2 2 0 0 1 19 18H5A2 2 0 0 1 3 16V8A2 2 0 0 1 5 6ZM7 12H13M17 9V15";
    public const string ThemeSun = "M12 8.8A3.2 3.2 0 1 0 12 15.2A3.2 3.2 0 1 0 12 8.8ZM12 2.5V4.7M12 19.3V21.5M4.5 12H2.3M21.7 12H19.5M6.7 6.7L5.1 5.1M18.9 18.9L17.3 17.3M17.3 6.7L18.9 5.1M5.1 18.9L6.7 17.3";
    public const string ThemeMoon = "M21 12.79A9 9 0 1 1 11.21 3A7 7 0 0 0 21 12.79Z";
    public const string Settings = "M12 8.8A3.2 3.2 0 1 0 12 15.2A3.2 3.2 0 1 0 12 8.8ZM12 2.5V4.7M12 19.3V21.5M4.5 12H2.3M21.7 12H19.5M6.7 6.7L5.1 5.1M18.9 18.9L17.3 17.3M17.3 6.7L18.9 5.1M5.1 18.9L6.7 17.3";

    // Sidebar & items
    public const string Folder = "M3 6.5A2.5 2.5 0 0 1 5.5 4H9.1C9.76 4 10.4 4.26 10.87 4.73L12.1 6H18.5A2.5 2.5 0 0 1 21 8.5V17.5A2.5 2.5 0 0 1 18.5 20H5.5A2.5 2.5 0 0 1 3 17.5Z";
    public const string File = "M14 2H6A2 2 0 0 0 4 4V20A2 2 0 0 0 6 22H18A2 2 0 0 0 20 20V8ZM14 2V8H20";
    public const string Video = "M4 6H15A2 2 0 0 1 17 8V16A2 2 0 0 1 15 18H4A2 2 0 0 1 2 16V8A2 2 0 0 1 4 6ZM22 8L17 12L22 16Z";
    public const string Pin = "M14 4L20 10L18 12L15 11L11 15L12 18L10.5 19.5L7 16L3.5 19.5M7 16L3.5 12.5L5 11L8 12L12 8L11 5L13 3Z";
    public const string Home = "M3 10.5L12 3L21 10.5V20A1 1 0 0 1 20 21H4A1 1 0 0 1 3 20ZM9 21V13H15V21";
    public const string Desktop = "M4 3H20A2 2 0 0 1 22 5V15A2 2 0 0 1 20 17H4A2 2 0 0 1 2 15V5A2 2 0 0 1 4 3ZM8 21H16M12 17V21";
    public const string Documents = "M14 2H6A2 2 0 0 0 4 4V20A2 2 0 0 0 6 22H18A2 2 0 0 0 20 20V8ZM14 2V8H20M8 13H16M8 17H13";
    public const string Downloads = "M12 3V15M7 10L12 15L17 10M4 20H20";

    // Drives
    public const string DriveLocal = "M5.5 6H18.5L20.5 12.5V16A2 2 0 0 1 18.5 18H5.5A2 2 0 0 1 3.5 16V12.5L5.5 6ZM3.5 12.5H20.5M7.5 15.2H7.51M10.5 15.2H10.51";
    public const string DriveHdd = "M6 2H18A2 2 0 0 1 20 4V20A2 2 0 0 1 18 22H6A2 2 0 0 1 4 20V4A2 2 0 0 1 6 2ZM12 5A5.5 5.5 0 1 0 12 16A5.5 5.5 0 1 0 12 5ZM12 9A1.5 1.5 0 1 0 12 12A1.5 1.5 0 1 0 12 9ZM7.5 19L10.8 12.2M15.5 19H16.5";
    public const string DriveExternal = "M12 3V15M12 15L9 12M12 15L15 12M7 18H17A2 2 0 0 1 17 22H7A2 2 0 0 1 7 18Z";
    public const string DriveNetwork = "M5 4H19A2 2 0 0 1 21 6V12A2 2 0 0 1 19 14H5A2 2 0 0 1 3 12V6A2 2 0 0 1 5 4ZM12 14V18M6 18H18M10 18H14V20H10Z";
    public const string DriveNetworkOffline = "M5 4H19A2 2 0 0 1 21 6V12A2 2 0 0 1 19 14H5A2 2 0 0 1 3 12V6A2 2 0 0 1 5 4ZM12 14V18M6 18H18M10 18H14V20H10ZM3 3L21 21";
    public const string DriveOptical = "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3ZM12 9.4A2.6 2.6 0 1 0 12 14.6A2.6 2.6 0 1 0 12 9.4ZM12 12L18 6";
    public const string Eject = "M5 17H19V19H5ZM12 5L5 14H19Z";
    public const string Cloud = "M7 18H17A4 4 0 0 0 17.6 10.05A5.5 5.5 0 0 0 7 9.1A4.5 4.5 0 0 0 7 18Z";
    public const string Terminal = "M4 5H20A1 1 0 0 1 21 6V18A1 1 0 0 1 20 19H4A1 1 0 0 1 3 18V6A1 1 0 0 1 4 5ZM7 9L10.5 12L7 15M12.5 15H17";
    public const string Library = "M4 5H8V19H4ZM10 5H14V19H10ZM16 6L20 5.2L20 18.8L16 19Z";
    public const string Smartphone = "M8 3H16A2 2 0 0 1 18 5V19A2 2 0 0 1 16 21H8A2 2 0 0 1 6 19V5A2 2 0 0 1 8 3ZM11 17.5H13";
    public const string Trash = "M4 7H20M9 7V4H15V7M6 7L7 20H17L18 7";
    public const string Layers = "M12 3L3 8L12 13L21 8ZM3 12.5L12 17.5L21 12.5M3 16.5L12 21.5L21 16.5";
    public const string SidebarRail = "M4 4H20A2 2 0 0 1 22 6V18A2 2 0 0 1 20 20H4A2 2 0 0 1 2 18V6A2 2 0 0 1 4 4ZM9 4V20";
    public const string Info = "M12 2A10 10 0 1 0 12 22A10 10 0 1 0 12 2ZM12 16.5V11M12 7.5H12.01";
    public const string Pause = "M7 5H10V19H7ZM14 5H17V19H14Z";
    public const string Play = "M7 4L19 12L7 20Z";
    public const string Resume = "M5 5V19M9 5L19 12L9 19Z";
    public const string Zap = "M13 2L3 14H12L11 22L21 10H12L13 2Z";
    public const string RotateCcw = "M3 12A9 9 0 1 0 6 5.3L3 8M3 3V8H8";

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
