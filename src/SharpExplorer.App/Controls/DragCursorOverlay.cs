using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SharpExplorer.Platform.Windows;

namespace SharpExplorer.App.Controls;

/// <summary>
/// Click-through, non-activating floating file/folder badge that follows the cursor
/// during internal drag-and-drop so the user clearly sees they are carrying file(s)
/// along with the live drop action (Move / Copy / Shortcut / Drop menu).
/// </summary>
public static class DragCursorOverlay
{
    private const int OffsetX = 16;
    private const int OffsetY = 18;

    private static Window? _window;
    private static Border? _actionPill;
    private static TextBlock? _actionText;
    private static DispatcherTimer? _followTimer;
    private static bool _isDark = true;

    public static void Begin(IReadOnlyList<string> sourcePaths, bool isDark, bool isRightDrag)
    {
        End();
        if (sourcePaths.Count == 0)
            return;

        _isDark = isDark;

        bool single = sourcePaths.Count == 1;
        bool isDir = single && Directory.Exists(sourcePaths[0]);
        string label;
        if (single)
        {
            string name = Path.GetFileName(sourcePaths[0].TrimEnd('\\', '/'));
            if (string.IsNullOrEmpty(name)) name = sourcePaths[0];
            label = name.Length > 26 ? name[..23] + "…" : name;
        }
        else
        {
            label = $"{sourcePaths.Count} items";
        }

        var cardBg = new SolidColorBrush(Color.Parse(isDark ? "#EB161B22" : "#F0FFFFFF"));
        var cardBorder = new SolidColorBrush(Color.Parse(isDark ? "#475569" : "#CBD5E1"));
        var textFg = new SolidColorBrush(Color.Parse(isDark ? "#E6EDF3" : "#18202B"));
        var iconFg = new SolidColorBrush(Color.Parse(isDir ? (isDark ? "#FBBF24" : "#D97706") : (isDark ? "#60A5FA" : "#2563EB")));

        var iconHost = new Grid { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center };
        iconHost.Children.Add(LucideIcon.Create(isDir ? LucideIcon.Folder : LucideIcon.File, 17, iconFg, 1.8));
        if (!single)
        {
            var countBadge = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.Parse("#2563EB")),
                Padding = new Thickness(4, 0),
                MinWidth = 15,
                Height = 14,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -4, -3),
                Child = new TextBlock
                {
                    Text = sourcePaths.Count > 99 ? "99+" : sourcePaths.Count.ToString(),
                    FontSize = 9,
                    FontWeight = FontWeight.Bold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            iconHost.Children.Add(countBadge);
        }

        var actionText = new TextBlock
        {
            Text = isRightDrag ? "Drop menu" : "",
            FontSize = 10,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White
        };
        var actionPill = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 2),
            Margin = new Thickness(6, 0, 0, 0),
            Background = new SolidColorBrush(Color.Parse("#D97706")),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = isRightDrag,
            Child = actionText
        };
        _actionText = actionText;
        _actionPill = actionPill;

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                iconHost,
                new TextBlock
                {
                    Text = label,
                    FontSize = 11.5,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = textFg,
                    VerticalAlignment = VerticalAlignment.Center
                },
                actionPill
            }
        };

        var card = new Border
        {
            Background = cardBg,
            BorderBrush = cardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 5),
            BoxShadow = BoxShadows.Parse("0 4 12 0 #44000000"),
            IsHitTestVisible = false,
            Child = row
        };

        var win = new Window
        {
            SystemDecorations = SystemDecorations.None,
            Background = Brushes.Transparent,
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            ShowInTaskbar = false,
            CanResize = false,
            IsHitTestVisible = false,
            Focusable = false,
            ShowActivated = false,
            Topmost = true,
            SizeToContent = SizeToContent.WidthAndHeight,
            Content = card
        };

        if (OperatingSystem.IsWindows() && Win32DragDropHelper.TryGetCursorScreenPosition(out int sx, out int sy))
            win.Position = new PixelPoint(sx + OffsetX, sy + OffsetY);

        win.Opened += (_, _) =>
        {
            if (OperatingSystem.IsWindows() && win.TryGetPlatformHandle() is { Handle: not 0 } ph)
                Win32DragDropHelper.MakeClickThroughTopMostOverlay(ph.Handle);
        };

        _window = win;
        win.Show();

        _followTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _followTimer.Tick += (_, _) =>
        {
            var cur = _window;
            if (cur is null)
            {
                _followTimer?.Stop();
                return;
            }
            if (OperatingSystem.IsWindows())
            {
                if (!Win32DragDropHelper.IsLogicalLeftMouseButtonDown() && !Win32DragDropHelper.IsLogicalRightMouseButtonDown())
                {
                    End();
                    return;
                }
                if (Win32DragDropHelper.TryGetCursorScreenPosition(out int x, out int y))
                    cur.Position = new PixelPoint(x + OffsetX, y + OffsetY);
            }
        };
        _followTimer.Start();
    }

    public static void UpdateAction(DragDropAllowedEffects action, bool isRightDrag)
    {
        if (_window is null || _actionPill is null || _actionText is null)
            return;

        if (action == DragDropAllowedEffects.None)
        {
            _actionPill.IsVisible = false;
            return;
        }

        var (text, hex) = isRightDrag
            ? (action == DragDropAllowedEffects.Move ? "Menu · Move" : "Menu · Copy", _isDark ? "#D97706" : "#B45309")
            : action switch
            {
                DragDropAllowedEffects.Copy => ("Copy", "#059669"),
                DragDropAllowedEffects.Move => ("Move", "#2563EB"),
                DragDropAllowedEffects.Link => ("Shortcut", "#7C3AED"),
                _ => ("", "#475569"),
            };

        if (text.Length == 0)
        {
            _actionPill.IsVisible = false;
            return;
        }

        _actionText.Text = text;
        _actionPill.Background = new SolidColorBrush(Color.Parse(hex));
        _actionPill.IsVisible = true;
    }

    public static void End()
    {
        _followTimer?.Stop();
        _followTimer = null;
        var win = _window;
        _window = null;
        _actionPill = null;
        _actionText = null;
        if (win is not null)
        {
            try { win.Close(); }
            catch { }
        }
    }
}
