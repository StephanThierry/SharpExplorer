using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using SharpExplorer.App.Controls;
using SharpExplorer.Core.Utilities;
using SharpExplorer.Platform.Abstractions;

namespace SharpExplorer.App.Dialogs;

/// <summary>
/// Resizable TreeSize-style Folder Size Analyzer window featuring parallel non-blocking scanning,
/// live hourglass indicators for in-progress subtrees, proportional gold bars, `% of Parent` bars,
/// sorting, and full right-click context menu integration.
/// </summary>
public sealed class TreeSizeWindow : Window
{
    private readonly IPlatformServices _platform;
    private readonly Action<string>? _openInMainWindow;
    private readonly Action<string>? _openInNewTab;
    private readonly bool _isDark;

    private FolderSizeNode _root;
    private readonly TreeSizeCanvas _canvas;
    private readonly ScrollBar _scrollBar;
    private readonly TextBlock _statusText;
    private readonly TextBlock _selectedPathText;
    private readonly Button _actionBtn;
    private readonly DispatcherTimer _refreshTimer;
    private readonly Stopwatch _stopwatch = new();
    private CancellationTokenSource? _scanCts;
    private bool _isScanning;
    private bool _updatingScrollBar;
    private ContextMenu? _activeMenu;

    public TreeSizeWindow(
        string rootPath,
        IPlatformServices platform,
        bool isDark,
        Action<string>? openInMainWindow = null,
        Action<string>? openInNewTab = null)
    {
        _platform = platform;
        _isDark = isDark;
        _openInMainWindow = openInMainWindow;
        _openInNewTab = openInNewTab;
        _root = FolderSizeScanner.CreateRoot(rootPath);

        Title = $"Folder Size Analyzer (TreeSize) — {_root.FullPath}";
        Icon = (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow?.Icon;
        Width = 1080;
        Height = 640;
        MinWidth = 760;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        RequestedThemeVariant = isDark ? ThemeVariant.Dark : ThemeVariant.Light;
        Background = AppDialogs.ResolveThemeBrushForDark("SeBg", isDark);

        _canvas = new TreeSizeCanvas { IsDarkTheme = isDark };
        _scrollBar = new ScrollBar { Orientation = Orientation.Vertical, Minimum = 0, Maximum = 0, AllowAutoHide = false };
        _statusText = new TextBlock { FontSize = 12, Opacity = 0.85, VerticalAlignment = VerticalAlignment.Center };
        _selectedPathText = new TextBlock
        {
            FontSize = 11.5,
            FontFamily = new FontFamily("Consolas"),
            Opacity = 0.78,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        _actionBtn = new Button { Content = "Stop", Padding = new Thickness(12, 4), CornerRadius = new CornerRadius(6), FontSize = 12 };
        var openBtn = new Button
        {
            Content = "Open Selected",
            Padding = new Thickness(12, 4),
            CornerRadius = new CornerRadius(6),
            FontSize = 12,
            Background = AppDialogs.ResolveThemeBrushForDark("SeAccent", isDark),
            Foreground = Brushes.White
        };

        var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,8,Auto") };
        var titleStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = $"Folder Size Analyzer — {_root.FullPath}",
            FontSize = 14.5,
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        titleStack.Children.Add(_statusText);
        headerGrid.Children.Add(titleStack);
        Grid.SetColumn(_actionBtn, 1);
        headerGrid.Children.Add(_actionBtn);
        Grid.SetColumn(openBtn, 3);
        headerGrid.Children.Add(openBtn);

        var headerBorder = new Border
        {
            Background = AppDialogs.ResolveThemeBrushForDark("SeSurface", isDark),
            BorderBrush = AppDialogs.ResolveThemeBrushForDark("SeBorder", isDark),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(14, 10),
            Child = headerGrid
        };

        var bodyGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        bodyGrid.Children.Add(_canvas);
        Grid.SetColumn(_scrollBar, 1);
        bodyGrid.Children.Add(_scrollBar);

        var footerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        footerGrid.Children.Add(_selectedPathText);
        var legend = new TextBlock
        {
            Text = "Hourglass = scanning subfolder  ·  Warning = access denied",
            FontSize = 11,
            Opacity = 0.7,
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(legend, 1);
        footerGrid.Children.Add(legend);

        var footerBorder = new Border
        {
            Background = AppDialogs.ResolveThemeBrushForDark("SeSurface", isDark),
            BorderBrush = AppDialogs.ResolveThemeBrushForDark("SeBorder", isDark),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(14, 6),
            Child = footerGrid
        };

        var rootGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        rootGrid.Children.Add(headerBorder);
        Grid.SetRow(bodyGrid, 1);
        rootGrid.Children.Add(bodyGrid);
        Grid.SetRow(footerBorder, 2);
        rootGrid.Children.Add(footerBorder);
        Content = rootGrid;

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _refreshTimer.Tick += (_, _) =>
        {
            RefreshView();
            UpdateStatusText();
        };

        _canvas.ScrollStateChanged += (off, vp, ext) =>
        {
            _updatingScrollBar = true;
            _scrollBar.Maximum = Math.Max(0, ext - vp);
            _scrollBar.ViewportSize = Math.Max(1, vp);
            _scrollBar.Value = off;
            _updatingScrollBar = false;
        };
        _scrollBar.ValueChanged += (_, e) =>
        {
            if (!_updatingScrollBar) _canvas.ScrollOffset = e.NewValue;
        };
        _canvas.SelectionChanged += n => _selectedPathText.Text = n?.FullPath ?? "";
        _canvas.RowToggled += n =>
        {
            n.IsExpanded = !n.IsExpanded;
            RefreshView(preserveSelection: n);
        };
        _canvas.SortChanged += (_, _) => RefreshView(preserveSelection: _canvas.SelectedNode);
        _canvas.ContextMenuRequested += ShowContextMenu;

        _actionBtn.Click += (_, _) =>
        {
            if (_isScanning) _scanCts?.Cancel();
            else StartScan();
        };
        openBtn.Click += (_, _) =>
        {
            var node = _canvas.SelectedNode ?? _root;
            string target = node.IsFile ? (Path.GetDirectoryName(node.FullPath) ?? _root.FullPath) : node.FullPath;
            _openInMainWindow?.Invoke(target);
        };

        Opened += (_, _) => StartScan();
        Closed += (_, _) =>
        {
            _refreshTimer.Stop();
            _scanCts?.Cancel();
            _scanCts?.Dispose();
            _scanCts = null;
        };
    }

    private void StartScan()
    {
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;

        _root = FolderSizeScanner.CreateRoot(_root.FullPath);
        _isScanning = true;
        _actionBtn.Content = "Stop";
        _stopwatch.Restart();
        RefreshView();
        UpdateStatusText();
        _refreshTimer.Start();

        _ = Task.Run(async () =>
        {
            await FolderSizeScanner.ScanAsync(_root, ct).ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _stopwatch.Stop();
                _isScanning = false;
                _refreshTimer.Stop();
                _actionBtn.Content = "Rescan";
                RefreshView(preserveSelection: _canvas.SelectedNode);
                UpdateStatusText(cancelled: ct.IsCancellationRequested);
            });
        });
    }

    private void RefreshView(FolderSizeNode? preserveSelection = null)
    {
        var rows = FolderSizeScanner.FlattenVisible(_root, _canvas.SortColumn, _canvas.SortDescending);
        _canvas.Bind(rows, preserveSelection ?? _canvas.SelectedNode);
    }

    private void UpdateStatusText(bool cancelled = false)
    {
        double sec = _stopwatch.Elapsed.TotalSeconds;
        string state = _isScanning
            ? "Scanning…"
            : (cancelled ? "Scan stopped" : "Scan complete");
        _statusText.Text = $"{state}  ·  {_root.FileCount:N0} files  ·  {_root.FolderCount:N0} folders  ·  {sec:0.0} s";
    }

    private void ShowContextMenu(FolderSizeNode? node, Point pt)
    {
        if (node is null) return;
        _activeMenu?.Close();

        string targetPath = node.IsFile ? (Path.GetDirectoryName(node.FullPath) ?? node.FullPath) : node.FullPath;
        var menu = new ContextMenu { Placement = pt.X >= 0 ? PlacementMode.Pointer : PlacementMode.Center };

        MenuItem MakeItem(string header, Action action, bool isDefault = false)
        {
            var mi = new MenuItem
            {
                Header = header,
                FontWeight = isDefault ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = new SolidColorBrush(Color.Parse(_isDark ? "#E6EDF3" : "#18202B"))
            };
            mi.Click += (_, _) => action();
            return mi;
        }

        menu.Items.Add(MakeItem("Open in SharpExplorer", () => _openInMainWindow?.Invoke(targetPath), isDefault: true));
        menu.Items.Add(MakeItem("Open in New Tab", () => _openInNewTab?.Invoke(targetPath)));
        if (node.HasExpandableChildren)
        {
            menu.Items.Add(MakeItem(node.IsExpanded ? "Collapse" : "Expand", () =>
            {
                node.IsExpanded = !node.IsExpanded;
                RefreshView(preserveSelection: node);
            }));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeItem("Copy Full Path", async () =>
        {
            var cb = TopLevel.GetTopLevel(this)?.Clipboard;
            if (cb is not null) await cb.SetTextAsync(node.FullPath);
        }));
        menu.Items.Add(MakeItem("Open Terminal Here", () => _platform.Launcher.OpenTerminal(targetPath, out _)));
        menu.Items.Add(MakeItem("Reveal in Explorer", () => _platform.Launcher.RevealInFileManager(node.FullPath, out _)));
        menu.Items.Add(MakeItem("Properties", async () =>
        {
            nint hwnd = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (!_platform.Launcher.ShowProperties(node.FullPath, hwnd, out _))
                await AppDialogs.ShowPropertiesDialogAsync(this, node.FullPath);
        }));

        menu.Closed += (_, _) => { if (ReferenceEquals(_activeMenu, menu)) _activeMenu = null; };
        _activeMenu = menu;
        menu.Open(_canvas);
    }

    /// <summary>
    /// Builds a standalone deterministic visual for `--demo-capture` so `m5-treesize-analyzer.png`
    /// renders crisply in `RenderTargetBitmap` without spawning a second OS window.
    /// </summary>
    public static Control CreateDemoCaptureVisual(bool isDark)
    {
        var root = FolderSizeScanner.CreateDemoFixture();
        var rows = FolderSizeScanner.FlattenVisible(root, TreeSizeSortColumn.Size, descending: true);
        var canvas = new TreeSizeCanvas { IsDarkTheme = isDark };
        canvas.Bind(rows);
        canvas.SelectIndex(0, ensureVisible: false);

        var bg = new SolidColorBrush(Color.Parse(isDark ? "#0E1116" : "#FFFFFF"));
        var surface = new SolidColorBrush(Color.Parse(isDark ? "#161B22" : "#F8FAFC"));
        var border = new SolidColorBrush(Color.Parse(isDark ? "#2C3542" : "#D2D9E2"));
        var text = new SolidColorBrush(Color.Parse(isDark ? "#E6EDF3" : "#18202B"));
        var muted = new SolidColorBrush(Color.Parse(isDark ? "#8B96A5" : "#5B6675"));
        var accent = new SolidColorBrush(Color.Parse(isDark ? "#60A5FA" : "#2563EB"));

        var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,8,Auto") };
        headerGrid.Children.Add(new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = @"Folder Size Analyzer (TreeSize) — C:\", FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = text },
                new TextBlock { Text = "Scanning…  ·  1,118,263 files  ·  270,177 folders  ·  1.4 s", FontSize = 12, Foreground = muted }
            }
        });
        var stopBtn = new Border
        {
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.Parse(isDark ? "#1E2530" : "#E2E8F0")),
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = "Stop", FontSize = 12, Foreground = text }
        };
        Grid.SetColumn(stopBtn, 1);
        headerGrid.Children.Add(stopBtn);
        var openBtn = new Border
        {
            CornerRadius = new CornerRadius(6),
            Background = accent,
            Padding = new Thickness(12, 5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = "Open Selected", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White }
        };
        Grid.SetColumn(openBtn, 3);
        headerGrid.Children.Add(openBtn);

        var footerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        footerGrid.Children.Add(new TextBlock { Text = @"C:\", FontFamily = new FontFamily("Consolas"), FontSize = 11.5, Foreground = muted });
        var legend = new TextBlock { Text = "Hourglass = scanning subfolder  ·  Warning = access denied", FontSize = 11, Foreground = muted };
        Grid.SetColumn(legend, 1);
        footerGrid.Children.Add(legend);

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        layout.Children.Add(new Border
        {
            Background = surface,
            BorderBrush = border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(14, 10),
            Child = headerGrid
        });
        Grid.SetRow(canvas, 1);
        layout.Children.Add(canvas);
        var footer = new Border
        {
            Background = surface,
            BorderBrush = border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(14, 7),
            Child = footerGrid
        };
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);

        return new Border
        {
            Width = 1160,
            Height = 560,
            Background = bg,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            ClipToBounds = true,
            Child = layout
        };
    }
}
