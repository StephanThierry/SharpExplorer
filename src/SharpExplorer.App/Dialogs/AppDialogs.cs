using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using SharpExplorer.App.Services;
using SharpExplorer.Core.Model;
using SharpExplorer.Core.Operations;
using SharpExplorer.Core.Rename;
using SharpExplorer.Core.Settings;
using SharpExplorer.Core.Utilities;

namespace SharpExplorer.App.Dialogs;

public readonly record struct ThumbnailCacheSummary(
    int GridFiles,
    long GridBytes,
    int VideoPreviewFiles,
    long VideoPreviewBytes,
    long MaxDiskBytes,
    int MaxDiskAgeDays,
    string? CacheRootPath);

public static class AppDialogs
{
    public static bool IsDarkActive(Window? owner = null)
        => (owner?.ActualThemeVariant ?? Application.Current?.ActualThemeVariant) == ThemeVariant.Dark;

    public static IBrush ResolveThemeBrush(string key, Window? owner = null)
    {
        var variant = owner?.ActualThemeVariant ?? Application.Current?.ActualThemeVariant ?? ThemeVariant.Dark;
        return ResolveThemeBrushForDark(key, variant == ThemeVariant.Dark);
    }

    public static IBrush ResolveThemeBrushForDark(string key, bool isDark)
    {
        var variant = isDark ? ThemeVariant.Dark : ThemeVariant.Light;
        if (Application.Current is { } app && app.TryFindResource(key, variant, out var res) && res is IBrush brush)
            return brush;

        string hex = (key, isDark) switch
        {
            ("SeBg", true) => "#0E1116",
            ("SeBg", false) => "#F4F6F9",
            ("SeSurface", true) => "#161B22",
            ("SeSurface", false) => "#FFFFFF",
            ("SeSurface2", true) => "#1E2530",
            ("SeSurface2", false) => "#ECEFF4",
            ("SeBorder", true) => "#2C3542",
            ("SeBorder", false) => "#D2D9E2",
            ("SeText", true) => "#E6EDF3",
            ("SeText", false) => "#18202B",
            ("SeMuted", true) => "#8B96A5",
            ("SeMuted", false) => "#5B6675",
            ("SeAccent", true) => "#2563EB",
            ("SeAccent", false) => "#2563EB",
            ("SeAccentBg", true) => "#1D3557",
            ("SeAccentBg", false) => "#DBEAFE",
            _ => isDark ? "#161B22" : "#FFFFFF",
        };
        return new SolidColorBrush(Color.Parse(hex));
    }

    public static Window CreateStyledDialog(
        string title,
        double width,
        double height,
        Control content,
        Window? owner = null,
        bool canResize = false,
        Thickness? padding = null)
    {
        var mainIcon = (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow?.Icon;
        var bg = ResolveThemeBrush("SeBg", owner);
        var fg = ResolveThemeBrush("SeText", owner);
        var variant = owner?.ActualThemeVariant ?? Application.Current?.ActualThemeVariant;
        return new Window
        {
            Title = title,
            Icon = mainIcon,
            Width = width,
            Height = height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = canResize,
            RequestedThemeVariant = variant,
            Background = bg,
            Foreground = fg,
            Content = new Border
            {
                Background = bg,
                Padding = padding ?? new Thickness(18),
                Child = content
            }
        };
    }

    public static async Task<bool> ShowConfirmAsync(Window owner, string title, string message, string confirmLabel = "Confirm", bool isDanger = false)
    {
        bool confirmed = false;
        var root = new StackPanel { Spacing = 14 };
        root.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        root.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 12.5,
            Opacity = 0.85,
            TextWrapping = TextWrapping.Wrap
        });

        var dlg = CreateStyledDialog(title, 460, 210, root, owner);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 10, 0, 0)
        };
        var cancelBtn = new Button { Content = "Cancel", Padding = new Thickness(16, 6), CornerRadius = new CornerRadius(6) };
        var confirmBtn = new Button
        {
            Content = confirmLabel,
            Padding = new Thickness(16, 6),
            CornerRadius = new CornerRadius(6),
            Background = isDanger ? new SolidColorBrush(Color.Parse("#DC2626")) : ResolveThemeBrush("SeAccent", owner),
            Foreground = Brushes.White
        };
        cancelBtn.Click += (_, _) => { confirmed = false; dlg.Close(); };
        confirmBtn.Click += (_, _) => { confirmed = true; dlg.Close(); };
        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(confirmBtn);
        root.Children.Add(buttons);

        await dlg.ShowDialog(owner);
        return confirmed;
    }

    public static async Task<(bool Merge, bool AlwaysMerge)> ConfirmRenameMergeAsync(Window owner, string sourceName, string targetName)
    {
        bool merge = false;
        var root = new StackPanel { Spacing = 14 };
        root.Children.Add(new TextBlock
        {
            Text = $"A folder named \"{targetName}\" already exists.",
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        root.Children.Add(new TextBlock
        {
            Text = $"Do you want to merge the contents of \"{sourceName}\" into \"{targetName}\"? Conflicting files will be resolved using the single-list conflict prompt, and the source folder will only be removed once empty.",
            FontSize = 12.5,
            Opacity = 0.85,
            TextWrapping = TextWrapping.Wrap
        });
        var alwaysMergeCheck = new CheckBox
        {
            Content = "Always merge (can be disabled in Settings)",
            FontSize = 12.2,
            Margin = new Thickness(0, 2, 0, 0)
        };
        root.Children.Add(alwaysMergeCheck);

        var dlg = CreateStyledDialog("Merge Folders", 470, 240, root, owner);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 10, 0, 0)
        };
        var cancelBtn = new Button { Content = "Cancel", Padding = new Thickness(16, 6), CornerRadius = new CornerRadius(6) };
        var mergeBtn = new Button
        {
            Content = "Merge Folders",
            Padding = new Thickness(16, 6),
            CornerRadius = new CornerRadius(6),
            Background = ResolveThemeBrush("SeAccent", owner),
            Foreground = Brushes.White
        };
        cancelBtn.Click += (_, _) => { merge = false; dlg.Close(); };
        mergeBtn.Click += (_, _) => { merge = true; dlg.Close(); };
        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(mergeBtn);
        root.Children.Add(buttons);

        await dlg.ShowDialog(owner);
        return (merge, merge && alwaysMergeCheck.IsChecked == true);
    }

    private static string FormatSizeInMb(long bytes)
    {
        if (bytes < 0) bytes = 0;
        double mb = bytes / (1024.0 * 1024.0);
        if (mb >= 1024.0)
            return $"{(mb / 1024.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)} GB ({mb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} MB)";
        if (mb >= 1.0)
            return $"{mb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} MB";
        return $"{mb.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)} MB";
    }

    public static async Task<(bool Proceed, ConflictResolutionPolicy Policy)> ShowConflictDialogAsync(
        Window owner,
        ConflictSummary summary)
    {
        bool proceed = false;
        var selectedPolicy = new ConflictResolutionPolicy(ConflictRule.SkipIdentical, VerifyWithSha256: false);
        var mutedFg = ResolveThemeBrush("SeMuted", owner);
        var surface2 = ResolveThemeBrush("SeSurface2", owner);
        var borderBrush = ResolveThemeBrush("SeBorder", owner);

        var root = new StackPanel { Spacing = 12 };

        root.Children.Add(new TextBlock
        {
            Text = summary.TotalCount == 1
                ? "1 conflicting file found"
                : $"{summary.TotalCount:N0} conflicting files found",
            FontSize = 15,
            FontWeight = FontWeight.SemiBold
        });

        if (summary.TotalCount == 1 && !string.IsNullOrEmpty(summary.SingleFileName))
        {
            string srcDate = summary.SingleSourceModifiedUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "-";
            string dstDate = summary.SingleDestinationModifiedUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "-";
            root.Children.Add(new Border
            {
                Padding = new Thickness(10, 8),
                CornerRadius = new CornerRadius(6),
                Background = surface2,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                Child = new StackPanel
                {
                    Spacing = 3,
                    Children =
                    {
                        new TextBlock { Text = summary.SingleFileName, FontWeight = FontWeight.SemiBold, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = $"Source  : {FormatSizeInMb(summary.SingleSourceSize)}  ·  {srcDate}", FontSize = 11.2, Foreground = mutedFg },
                        new TextBlock { Text = $"Existing: {FormatSizeInMb(summary.SingleDestinationSize)}  ·  {dstDate}", FontSize = 11.2, Foreground = mutedFg },
                    }
                }
            });
        }
        else
        {
            var statsGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto"),
            };
            Border MakeStat(string label, int count, int col, int rowIdx)
            {
                var b = new Border
                {
                    Padding = new Thickness(10, 6),
                    Margin = new Thickness(col == 0 ? 0 : 4, rowIdx == 0 ? 0 : 4, col == 0 ? 4 : 0, rowIdx == 0 ? 4 : 0),
                    CornerRadius = new CornerRadius(6),
                    Background = surface2,
                    BorderBrush = borderBrush,
                    BorderThickness = new Thickness(1),
                    Child = new StackPanel
                    {
                        Spacing = 1,
                        Children =
                        {
                            new TextBlock { Text = label, FontSize = 10.5, Foreground = mutedFg },
                            new TextBlock { Text = count.ToString("N0"), FontSize = 13.5, FontWeight = FontWeight.SemiBold }
                        }
                    }
                };
                Grid.SetColumn(b, col);
                Grid.SetRow(b, rowIdx);
                return b;
            }
            statsGrid.Children.Add(MakeStat("Identical (size + date ±2s)", summary.IdenticalCount, 0, 0));
            statsGrid.Children.Add(MakeStat("Source newer", summary.SourceNewerCount, 1, 0));
            statsGrid.Children.Add(MakeStat("Source older", summary.SourceOlderCount, 0, 1));
            statsGrid.Children.Add(MakeStat("Different size", summary.DifferentSizeCount, 1, 1));
            root.Children.Add(statsGrid);
        }

        var ruleCombo = new ComboBox
        {
            ItemsSource = new[]
            {
                "Skip identical (replace changed)",
                "Skip all existing",
                "Replace all existing",
                "Replace if source is newer",
                "Replace if different size",
                "Keep both (add (1) suffix)",
                "Keep 1 unique (add _01 if different)",
            },
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var shaCheck = new CheckBox
        {
            Content = "Verify identical files with SHA-256 (slower on many/large files)",
            FontSize = 11.5,
            IsChecked = false
        };

        var hintText = new TextBlock
        {
            FontSize = 11,
            Foreground = mutedFg,
            TextWrapping = TextWrapping.Wrap
        };

        void UpdatePolicyAndHint()
        {
            ConflictRule rule = ruleCombo.SelectedIndex switch
            {
                1 => ConflictRule.Skip,
                2 => ConflictRule.Replace,
                3 => ConflictRule.ReplaceIfNewer,
                4 => ConflictRule.ReplaceIfDifferentSize,
                5 => ConflictRule.KeepBoth,
                6 => ConflictRule.KeepOneUnique,
                _ => ConflictRule.SkipIdentical
            };
            bool useSha = shaCheck.IsChecked == true;
            selectedPolicy = new ConflictResolutionPolicy(rule, useSha);
            shaCheck.IsEnabled = rule is ConflictRule.SkipIdentical or ConflictRule.KeepOneUnique;

            hintText.Text = rule switch
            {
                ConflictRule.SkipIdentical => useSha
                    ? "Skips files with matching SHA-256 hash. Replaces files with different content."
                    : "Fast default: skips files with matching size and modified date (±2s). Replaces changed files.",
                ConflictRule.Skip => "Leaves all existing destination files untouched and only transfers new files.",
                ConflictRule.Replace => "Overwrites all existing destination files with the source files.",
                ConflictRule.ReplaceIfNewer => "Overwrites only when the source file is newer than the destination (±2s tolerance).",
                ConflictRule.ReplaceIfDifferentSize => "Overwrites only when source and destination file sizes differ.",
                ConflictRule.KeepBoth => "Keeps existing files and saves conflicting source files with a (1) suffix.",
                ConflictRule.KeepOneUnique => useSha
                    ? "Skips files with matching SHA-256 hash (deletes source on Move). Saves different files with _01 suffix."
                    : "Skips files matching size + modified date (±2s) (deletes source on Move). Saves different files with _01 suffix.",
                _ => ""
            };
        }

        ruleCombo.SelectionChanged += (_, _) => UpdatePolicyAndHint();
        shaCheck.IsCheckedChanged += (_, _) => UpdatePolicyAndHint();
        UpdatePolicyAndHint();

        root.Children.Add(new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = "Action for all conflicts:", FontSize = 12, FontWeight = FontWeight.SemiBold },
                ruleCombo,
                shaCheck,
                hintText
            }
        });

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 6, 0, 0)
        };
        var dlg = CreateStyledDialog("Resolve Conflicts", 500, summary.TotalCount == 1 ? 350 : 375, root, owner, canResize: false);
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(16, 6), CornerRadius = new CornerRadius(6) };
        var apply = new Button
        {
            Content = "Apply",
            Padding = new Thickness(16, 6),
            CornerRadius = new CornerRadius(6),
            Background = ResolveThemeBrush("SeAccent", owner),
            Foreground = Brushes.White
        };
        cancel.Click += (_, _) => dlg.Close();
        apply.Click += (_, _) => { proceed = true; dlg.Close(); };
        footer.Children.Add(cancel);
        footer.Children.Add(apply);
        root.Children.Add(footer);

        await dlg.ShowDialog(owner);
        return (proceed, selectedPolicy);
    }

    public static async Task<string?> PromptNameAsync(Window owner, string title, string prompt, string initialValue, string okButtonText)
    {
        string? result = null;
        var box = new TextBox { Text = initialValue, FontSize = 13 };
        var root = new StackPanel { Spacing = 12 };
        root.Children.Add(new TextBlock { Text = prompt, FontSize = 13.5, FontWeight = FontWeight.SemiBold });
        root.Children.Add(box);

        var dlg = CreateStyledDialog(title, 420, 165, root, owner);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
        var ok = new Button
        {
            Content = okButtonText,
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(6),
            Background = ResolveThemeBrush("SeAccent", owner),
            Foreground = Brushes.White
        };
        void Submit()
        {
            result = box.Text?.Trim();
            dlg.Close();
        }
        cancel.Click += (_, _) => dlg.Close();
        ok.Click += (_, _) => Submit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) { Submit(); e.Handled = true; }
            else if (e.Key == Avalonia.Input.Key.Escape) { dlg.Close(); e.Handled = true; }
        };
        dlg.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        root.Children.Add(buttons);

        await dlg.ShowDialog(owner);
        return result;
    }

    public static Task<string?> PromptRenameAsync(Window owner, string currentName)
        => PromptNameAsync(owner, "Rename Item", "Enter a new name:", currentName, "Rename");

    public static async Task<string?> ConfirmTcTransferAsync(
        Window owner,
        bool isMove,
        IReadOnlyList<string> itemNames,
        string defaultDestinationDir)
    {
        string? confirmedPath = null;
        string verb = isMove ? "Move" : "Copy";
        string title = isMove ? "Move Files (F6)" : "Copy Files (F5)";
        string countText = itemNames.Count == 1 ? "1 item" : $"{itemNames.Count} items";
        string preview = itemNames.Count <= 3
            ? string.Join(", ", itemNames)
            : $"{string.Join(", ", itemNames.Take(3))}, +{itemNames.Count - 3} more";

        var box = new TextBox
        {
            Text = defaultDestinationDir,
            FontSize = 13,
            FontFamily = new FontFamily("Consolas")
        };

        var root = new StackPanel { Spacing = 10 };
        root.Children.Add(new TextBlock
        {
            Text = $"{verb} {countText} to:",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold
        });
        root.Children.Add(new TextBlock
        {
            Text = preview,
            FontSize = 11.5,
            Opacity = 0.72,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        root.Children.Add(box);

        var dlg = CreateStyledDialog(title, 500, 215, root, owner);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0)
        };
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
        var ok = new Button
        {
            Content = verb,
            Padding = new Thickness(16, 6),
            CornerRadius = new CornerRadius(6),
            Background = ResolveThemeBrush("SeAccent", owner),
            Foreground = Brushes.White,
            FontWeight = FontWeight.SemiBold
        };
        void Submit()
        {
            confirmedPath = box.Text?.Trim();
            dlg.Close();
        }
        cancel.Click += (_, _) => { confirmedPath = null; dlg.Close(); };
        ok.Click += (_, _) => Submit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Submit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { confirmedPath = null; dlg.Close(); e.Handled = true; }
        };
        dlg.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        root.Children.Add(buttons);

        await dlg.ShowDialog(owner);
        return confirmedPath;
    }

    public static async Task ShowPropertiesDialogAsync(Window owner, string path)
    {
        string name = Path.GetFileName(path.TrimEnd('\\', '/'));
        if (string.IsNullOrEmpty(name)) name = path;

        string kind = "Unknown";
        string sizeText = "—";
        string createdText = "—";
        string modifiedText = "—";
        string attrsText = "—";

        try
        {
            if (Directory.Exists(path))
            {
                var di = new DirectoryInfo(path);
                kind = "Folder";
                createdText = di.CreationTime.ToString("yyyy-MM-dd HH:mm:ss");
                modifiedText = di.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss");
                attrsText = di.Attributes.ToString();
                try
                {
                    int count = di.EnumerateFileSystemInfos().Take(10000).Count();
                    sizeText = count >= 10000 ? "10,000+ direct items" : $"{count} direct item(s)";
                }
                catch
                {
                    sizeText = "Inaccessible";
                }
            }
            else if (File.Exists(path))
            {
                var fi = new FileInfo(path);
                kind = string.IsNullOrEmpty(fi.Extension) ? "File" : $"{fi.Extension.TrimStart('.').ToUpperInvariant()} File";
                sizeText = $"{DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0, fi.Length))} ({fi.Length:N0} bytes)";
                createdText = fi.CreationTime.ToString("yyyy-MM-dd HH:mm:ss");
                modifiedText = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss");
                attrsText = fi.Attributes.ToString();
            }
        }
        catch (Exception ex)
        {
            attrsText = $"Error: {ex.Message}";
        }

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("100,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,Auto")
        };

        void AddRow(int r, string label, string value, bool mono = false)
        {
            var margin = r < 6 ? new Thickness(0, 0, 0, 8) : new Thickness(0);
            var lbl = new TextBlock { Text = label, FontSize = 12, Opacity = 0.72, VerticalAlignment = VerticalAlignment.Top, Margin = margin };
            Grid.SetRow(lbl, r);
            grid.Children.Add(lbl);

            var val = new TextBlock
            {
                Text = value,
                FontSize = 12,
                FontFamily = mono ? new FontFamily("Consolas") : FontFamily.Default,
                TextWrapping = TextWrapping.Wrap,
                Margin = margin
            };
            Grid.SetRow(val, r);
            Grid.SetColumn(val, 1);
            grid.Children.Add(val);
        }

        AddRow(0, "Name", name);
        AddRow(1, "Kind", kind);
        AddRow(2, "Location", path, mono: true);
        AddRow(3, "Size", sizeText, mono: true);
        AddRow(4, "Created", createdText, mono: true);
        AddRow(5, "Modified", modifiedText, mono: true);
        AddRow(6, "Attributes", attrsText, mono: true);

        var root = new StackPanel { Spacing = 14 };
        root.Children.Add(new TextBlock { Text = $"Properties — {name}", FontSize = 15, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        root.Children.Add(new Border
        {
            Background = ResolveThemeBrush("SeSurface2", owner),
            BorderBrush = ResolveThemeBrush("SeBorder", owner),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14),
            Child = grid
        });
        var dlg = CreateStyledDialog("Properties", 500, 320, root, owner);
        var closeBtn = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(16, 6), CornerRadius = new CornerRadius(6) };
        closeBtn.Click += (_, _) => dlg.Close();
        root.Children.Add(closeBtn);
        await dlg.ShowDialog(owner);
    }

    private static Control BuildSettingsLayout(
        AppSettings settings,
        bool isDark,
        Action? onCancel,
        Action? onSave,
        Action<PointerPressedEventArgs>? onHeaderPressed = null,
        Window? owner = null,
        Func<ThumbnailCacheSummary>? getThumbSummary = null,
        Func<Task>? clearThumbCacheAsync = null,
        Action<string>? openCacheFolder = null,
        PreviewPluginHost? previewPlugins = null)
    {
        var bg = ResolveThemeBrushForDark("SeBg", isDark);
        var surface = ResolveThemeBrushForDark("SeSurface", isDark);
        var surface2 = ResolveThemeBrushForDark("SeSurface2", isDark);
        var border = ResolveThemeBrushForDark("SeBorder", isDark);
        var text = ResolveThemeBrushForDark("SeText", isDark);
        var muted = ResolveThemeBrushForDark("SeMuted", isDark);
        var accentBg = ResolveThemeBrushForDark("SeAccentBg", isDark);
        var accentIcon = new SolidColorBrush(Color.Parse(isDark ? "#60A5FA" : "#2563EB"));
        var primaryBtnBg = new SolidColorBrush(Color.Parse("#2563EB"));

        var themeCombo = new ComboBox
        {
            ItemsSource = new[] { "System default", "Light", "Dark" },
            SelectedIndex = (int)settings.Theme,
            Width = 170
        };
        var defaultFolderCombo = new ComboBox
        {
            ItemsSource = new[] { "First pinned", "First folder", "Restore all tabs" },
            SelectedIndex = Math.Clamp((int)settings.DefaultFolder, 0, 2),
            Width = 210
        };
        var chkTree = new CheckBox { Content = "Show expandable folder tree in sidebar (Folder mode)", IsChecked = settings.SidebarFolderTree, Foreground = text, FontSize = 12.8 };
        var chkSpace = new CheckBox { Content = "Show drive space in sidebar", IsChecked = settings.SidebarDriveSpace, Foreground = text, FontSize = 12.8 };
        var chkFree = new CheckBox { Content = "Show free / total instead of used / total", IsChecked = settings.SidebarDriveFree, IsEnabled = settings.SidebarDriveSpace, Foreground = text, FontSize = 12.5, Margin = new Thickness(24, 0, 0, 0) };
        var chkShowQa = new CheckBox { Content = "Show Quick Access section", IsChecked = settings.ShowQuickAccess, Foreground = text, FontSize = 12.8 };
        var chkQaHome = new CheckBox { Content = "Home", IsChecked = settings.ShowQuickAccessHome, IsEnabled = settings.ShowQuickAccess, Foreground = text, FontSize = 12.2, Margin = new Thickness(0, 0, 14, 0) };
        var chkQaDesktop = new CheckBox { Content = "Desktop", IsChecked = settings.ShowQuickAccessDesktop, IsEnabled = settings.ShowQuickAccess, Foreground = text, FontSize = 12.2, Margin = new Thickness(0, 0, 14, 0) };
        var chkQaDocs = new CheckBox { Content = "Documents", IsChecked = settings.ShowQuickAccessDocuments, IsEnabled = settings.ShowQuickAccess, Foreground = text, FontSize = 12.2, Margin = new Thickness(0, 0, 14, 0) };
        var chkQaDownloads = new CheckBox { Content = "Downloads", IsChecked = settings.ShowQuickAccessDownloads, IsEnabled = settings.ShowQuickAccess, Foreground = text, FontSize = 12.2, Margin = new Thickness(0, 0, 14, 0) };
        var chkQaRecycle = new CheckBox { Content = "Recycle Bin", IsChecked = settings.ShowQuickAccessRecycleBin, IsEnabled = settings.ShowQuickAccess, Foreground = text, FontSize = 12.2 };
        chkShowQa.IsCheckedChanged += (_, _) =>
        {
            bool enabled = chkShowQa.IsChecked == true;
            chkQaHome.IsEnabled = enabled;
            chkQaDesktop.IsEnabled = enabled;
            chkQaDocs.IsEnabled = enabled;
            chkQaDownloads.IsEnabled = enabled;
            chkQaRecycle.IsEnabled = enabled;
        };
        var chkSecCloud = new CheckBox { Content = "Cloud", IsChecked = settings.ShowSidebarCloud, Foreground = text, FontSize = 12.5, Margin = new Thickness(0, 0, 18, 0) };
        var chkSecWsl = new CheckBox { Content = "WSL", IsChecked = settings.ShowSidebarWsl, Foreground = text, FontSize = 12.5, Margin = new Thickness(0, 0, 18, 0) };
        var chkSecLibraries = new CheckBox { Content = "Libraries", IsChecked = settings.ShowSidebarLibraries, Foreground = text, FontSize = 12.5, Margin = new Thickness(0, 0, 18, 0) };
        var chkSecDevices = new CheckBox { Content = "Devices", IsChecked = settings.ShowSidebarDevices, Foreground = text, FontSize = 12.5, Margin = new Thickness(0, 0, 18, 0) };
        var chkSecGroups = new CheckBox { Content = "Groups", IsChecked = settings.ShowSidebarGroups, Foreground = text, FontSize = 12.5 };

        chkSpace.IsCheckedChanged += (_, _) => chkFree.IsEnabled = chkSpace.IsChecked == true;

        var chkQueue = new CheckBox { Content = "Run file operations one at a time (serial FIFO queue)", IsChecked = settings.QueueFileOps, Foreground = text, FontSize = 12.8 };
        var verifyCombo = new ComboBox
        {
            ItemsSource = new[] { "Off (moves still use Quick)", "Quick (sample check)", "Full (SHA-256)" },
            SelectedIndex = Math.Clamp((int)settings.CopyVerify, 0, 2),
            Width = 220
        };
        var plainDragCombo = new ComboBox
        {
            ItemsSource = new[] { "OS default (Move same, Copy cross)", "Always move", "Always copy" },
            SelectedIndex = Math.Clamp((int)settings.PlainDrag, 0, 2),
            Width = 240
        };
        var chkWsl = new CheckBox { Content = "Strip Zone.Identifier when copying to WSL", IsChecked = settings.WslStripZoneIdentifier, Foreground = text, FontSize = 12.8 };
        var chkAlwaysMerge = new CheckBox { Content = "Always merge when renaming a folder to an existing folder name", IsChecked = settings.AlwaysMergeRenamedFolders, Foreground = text, FontSize = 12.8 };

        var dangerFg = new SolidColorBrush(Color.Parse(isDark ? "#F87171" : "#DC2626"));
        var dangerBg = new SolidColorBrush(Color.Parse(isDark ? "#2A1519" : "#FEF2F2"));
        var dangerBorder = new SolidColorBrush(Color.Parse(isDark ? "#7F1D1D" : "#FECACA"));
        var warnFill = new SolidColorBrush(Color.Parse("#F59E0B"));
        var normalFill = new SolidColorBrush(Color.Parse(isDark ? "#3B82F6" : "#2563EB"));

        ThumbnailCacheSummary? lastSummary = null;
        string? cacheRootPath = null;

        var thumbPrimaryLabel = new TextBlock
        {
            Text = getThumbSummary is not null ? "Calculating cache size…" : "Disk cache cap: 1 GB (FNV-1a verified)",
            FontSize = 12.8,
            FontWeight = FontWeight.SemiBold,
            Foreground = text
        };
        var thumbBreakdownLabel = new TextBlock
        {
            Text = getThumbSummary is not null
                ? "Scanning grid/folder thumbnails and video preview frames…"
                : "Grid, folder mini-gallery, shell, and video preview frames",
            FontSize = 11.2,
            Foreground = muted,
            TextWrapping = TextWrapping.Wrap
        };
        var thumbProgressFill = new Border
        {
            Height = 6,
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(3),
            Background = normalFill,
            Width = 0
        };
        var thumbProgressTrack = new Border
        {
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Background = surface2,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = thumbProgressFill
        };
        var thumbPathLabel = new TextBlock
        {
            Text = "Location: %LocalAppData%\\SharpExplorer (thumbs\\ & video-thumbs\\)",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 10.8,
            Foreground = muted,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var thumbInfoLabel = new TextBlock
        {
            Text = "Caches decoded image, video, PDF/shell, and folder mini-gallery thumbnails on disk with FNV-1a integrity verification. Entries exceeding the configured cache cap are pruned automatically.",
            FontSize = 11.2,
            Foreground = muted,
            TextWrapping = TextWrapping.Wrap
        };
        var thumbCacheSizeInput = new NumericUpDown
        {
            Minimum = 64,
            Maximum = 65536,
            Increment = 128,
            FormatString = "0",
            Value = Math.Clamp(settings.ThumbnailCacheSizeMb, 64, 65536),
            Width = 148,
            VerticalAlignment = VerticalAlignment.Center
        };
        var thumbCacheSizeRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        thumbCacheSizeRow.Children.Add(new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Thumbnail cache size (MB)", FontSize = 12.6, FontWeight = FontWeight.Medium, Foreground = text },
                new TextBlock { Text = "Default: 1024 MB (1 GB). Older entries are pruned automatically when exceeded.", FontSize = 11.2, Foreground = muted }
            }
        });
        Grid.SetColumn(thumbCacheSizeInput, 1);
        thumbCacheSizeRow.Children.Add(thumbCacheSizeInput);

        string defaultCustomIconsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SharpExplorer",
            "custom-icons");
        var customIconsBox = new TextBox
        {
            Text = settings.CustomIconsDirectory ?? "",
            Watermark = defaultCustomIconsDir,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        var customIconsBrowseBtn = new Button
        {
            Content = "Browse…",
            FontSize = 11.5,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center
        };
        customIconsBrowseBtn.Click += async (_, _) =>
        {
            if (owner is null || TopLevel.GetTopLevel(owner)?.StorageProvider is not { } sp) return;
            var picked = await sp.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions
            {
                Title = "Select custom shortcut icons folder",
                AllowMultiple = false
            });
            if (picked.Count > 0 && Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(picked[0]) is { } folder)
                customIconsBox.Text = folder;
        };
        var customIconsResetBtn = new Button
        {
            Content = "Reset",
            FontSize = 11.5,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center
        };
        customIconsResetBtn.Click += (_, _) => customIconsBox.Text = "";

        var customIconsInputGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,Auto,6,Auto") };
        customIconsInputGrid.Children.Add(customIconsBox);
        Grid.SetColumn(customIconsBrowseBtn, 2);
        customIconsInputGrid.Children.Add(customIconsBrowseBtn);
        Grid.SetColumn(customIconsResetBtn, 4);
        customIconsInputGrid.Children.Add(customIconsResetBtn);

        var customIconsRow = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = "Custom shortcut icons folder", FontSize = 12.6, FontWeight = FontWeight.Medium, Foreground = text },
                new TextBlock { Text = "Stores generated .ico files for .lnk and .url shortcuts (blank = default LocalAppData folder).", FontSize = 11.2, Foreground = muted, TextWrapping = TextWrapping.Wrap },
                customIconsInputGrid
            }
        };

        void UpdateProgressBarWidth()
        {
            if (lastSummary is not { } s || s.MaxDiskBytes <= 0)
            {
                thumbProgressFill.Width = 0;
                return;
            }
            double trackW = thumbProgressTrack.Bounds.Width;
            if (trackW <= 2) trackW = 540;
            long totalBytes = Math.Max(0L, s.GridBytes + s.VideoPreviewBytes);
            double ratio = Math.Clamp((double)totalBytes / s.MaxDiskBytes, 0.0, 1.0);
            thumbProgressFill.Width = totalBytes > 0 ? Math.Max(4, trackW * ratio) : 0;
            thumbProgressFill.Background = ratio > 0.80 ? warnFill : normalFill;
        }
        thumbProgressTrack.PropertyChanged += (_, e) =>
        {
            if (e.Property == Border.BoundsProperty)
                UpdateProgressBarWidth();
        };

        var openCacheBtn = new Button
        {
            Content = "Open Cache Folder",
            Padding = new Thickness(12, 5),
            CornerRadius = new CornerRadius(6),
            Background = surface2,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            Foreground = text,
            FontSize = 11.5,
            IsEnabled = false
        };
        var refreshCacheBtn = new Button
        {
            Content = "Refresh Size",
            Padding = new Thickness(12, 5),
            CornerRadius = new CornerRadius(6),
            Background = surface2,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            Foreground = text,
            FontSize = 11.5,
            IsEnabled = getThumbSummary is not null
        };
        var clearThumbBtn = new Button
        {
            Content = "Delete cache",
            Padding = new Thickness(12, 5),
            CornerRadius = new CornerRadius(6),
            Background = dangerBg,
            BorderBrush = dangerBorder,
            BorderThickness = new Thickness(1),
            Foreground = dangerFg,
            FontSize = 11.5,
            FontWeight = FontWeight.Medium,
            IsEnabled = clearThumbCacheAsync is not null
        };

        void ApplySummary(ThumbnailCacheSummary s, string? overridePrimary = null)
        {
            lastSummary = s;
            cacheRootPath = s.CacheRootPath;
            long totalBytes = Math.Max(0L, s.GridBytes + s.VideoPreviewBytes);
            long capBytes = Math.Max(1L, s.MaxDiskBytes);
            double pct = Math.Clamp((double)totalBytes * 100.0 / capBytes, 0.0, 999.0);
            string totalStr = DriveSpaceFormatter.FormatCompactBytes((ulong)totalBytes);
            string capStr = DriveSpaceFormatter.FormatCompactBytes((ulong)capBytes);
            string gridStr = DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0L, s.GridBytes));
            string videoStr = DriveSpaceFormatter.FormatCompactBytes((ulong)Math.Max(0L, s.VideoPreviewBytes));

            thumbPrimaryLabel.Text = overridePrimary ?? $"{totalStr} used of {capStr} cap ({pct:0.#}%)";
            thumbBreakdownLabel.Text = $"{s.GridFiles:N0} grid & folder thumbnails ({gridStr}) · {s.VideoPreviewFiles:N0} video strip frames ({videoStr})";
            if (!string.IsNullOrWhiteSpace(s.CacheRootPath))
            {
                thumbPathLabel.Text = $"Location: {s.CacheRootPath} (thumbs\\ & video-thumbs\\)";
                ToolTip.SetTip(thumbPathLabel, s.CacheRootPath);
            }
            thumbInfoLabel.Text = $"Caches decoded image, video, PDF/shell, and folder mini-gallery thumbnails on disk with FNV-1a integrity verification. Entries exceeding the {capStr} cap are pruned automatically.";
            openCacheBtn.IsEnabled = openCacheFolder is not null && !string.IsNullOrWhiteSpace(s.CacheRootPath);
            UpdateProgressBarWidth();
        }

        async Task RefreshThumbSummaryAsync(string? overridePrimary = null)
        {
            if (getThumbSummary is null) return;
            refreshCacheBtn.IsEnabled = false;
            try
            {
                var summary = await Task.Run(getThumbSummary);
                Dispatcher.UIThread.Post(() => ApplySummary(summary, overridePrimary));
            }
            catch
            {
                Dispatcher.UIThread.Post(() => thumbPrimaryLabel.Text = "Unable to read disk cache statistics");
            }
            finally
            {
                Dispatcher.UIThread.Post(() => refreshCacheBtn.IsEnabled = true);
            }
        }

        openCacheBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(cacheRootPath))
            {
                openCacheFolder?.Invoke(cacheRootPath);
                onCancel?.Invoke();
            }
        };
        refreshCacheBtn.Click += (_, _) => _ = RefreshThumbSummaryAsync();
        clearThumbBtn.Click += async (_, _) =>
        {
            if (clearThumbCacheAsync is null) return;
            var cur = lastSummary;
            int totalFiles = cur is { } cs ? cs.GridFiles + cs.VideoPreviewFiles : 0;
            long totalBytes = cur is { } cb ? Math.Max(0L, cb.GridBytes + cb.VideoPreviewBytes) : 0L;
            string formattedBytes = DriveSpaceFormatter.FormatCompactBytes((ulong)totalBytes);

            if (owner is not null)
            {
                string prompt = totalFiles > 0
                    ? $"Delete {totalFiles:N0} cached thumbnail file(s) ({formattedBytes})?"
                    : "Delete all cached thumbnail files?";
                if (!await ShowConfirmAsync(owner, "Delete Thumbnail Cache", prompt, confirmLabel: "Delete cache", isDanger: true))
                    return;
            }

            clearThumbBtn.IsEnabled = false;
            refreshCacheBtn.IsEnabled = false;
            thumbPrimaryLabel.Text = "Deleting cached thumbnails…";
            try
            {
                await clearThumbCacheAsync();
                string note = totalBytes > 0
                    ? $"Cache reset — freed {formattedBytes} (0 B used)"
                    : "Cache reset (0 files · 0 B)";
                await RefreshThumbSummaryAsync(note);
                if (getThumbSummary is null)
                    thumbPrimaryLabel.Text = note;
            }
            catch
            {
                thumbPrimaryLabel.Text = "Failed to clear some cache files";
            }
            finally
            {
                clearThumbBtn.IsEnabled = true;
                refreshCacheBtn.IsEnabled = getThumbSummary is not null;
            }
        };

        if (getThumbSummary is not null)
            _ = RefreshThumbSummaryAsync();

        var chkCmd = new CheckBox { Content = "Allow address bar commands (fixed EXEC_EXTS)", IsChecked = settings.AddressCommands, Foreground = text, FontSize = 12.8 };
        var chkSpringFolders = new CheckBox { Content = "Spring-loaded folders during drag (700 ms hover to open)", IsChecked = settings.SpringLoadedFolders, Foreground = text, FontSize = 12.8 };
        var navAnimCombo = new ComboBox
        {
            ItemsSource = new[] { "Auto (follow OS)", "Subtle slide", "Off" },
            SelectedIndex = Math.Clamp((int)settings.NavAnimation, 0, 2),
            Width = 190
        };
        var chkTc = new CheckBox { Content = "Total Commander key bindings (F5/F6)", IsChecked = settings.TcKeys, Foreground = text, FontSize = 12.8 };
        var chkTcConfirm = new CheckBox { Content = "Confirm destination path before F5/F6 copy or move", IsChecked = settings.TcConfirmOps, IsEnabled = settings.TcKeys, Foreground = text, FontSize = 12.5, Margin = new Thickness(24, 0, 0, 0) };
        chkTc.IsCheckedChanged += (_, _) => chkTcConfirm.IsEnabled = chkTc.IsChecked == true;
        var chkBg = new CheckBox { Content = "Keep running in background on window close", IsChecked = settings.RunInBackground, Foreground = text, FontSize = 12.8 };

        Border MakeCard(string sectionTitle, params Control[] children)
        {
            var stack = new StackPanel { Spacing = 9 };
            stack.Children.Add(new TextBlock
            {
                Text = sectionTitle,
                FontSize = 10.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = muted,
                LetterSpacing = 0.6,
                Margin = new Thickness(0, 0, 0, 2)
            });
            foreach (var c in children)
                stack.Children.Add(c);

            return new Border
            {
                Background = surface,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 13),
                Child = stack
            };
        }

        TextBlock Hint(string s) => new()
        {
            Text = s,
            FontSize = 11.2,
            Foreground = muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(28, -5, 0, 0)
        };

        var themeRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        themeRow.Children.Add(new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Theme", FontSize = 12.8, FontWeight = FontWeight.Medium, Foreground = text },
                new TextBlock { Text = "Applies immediately when saved", FontSize = 11.2, Foreground = muted }
            }
        });
        Grid.SetColumn(themeCombo, 1);
        themeRow.Children.Add(themeCombo);

        var defaultFolderRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        defaultFolderRow.Children.Add(new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Default folder", FontSize = 12.8, FontWeight = FontWeight.Medium, Foreground = text },
                new TextBlock { Text = "Location opened on startup", FontSize = 11.2, Foreground = muted }
            }
        });
        Grid.SetColumn(defaultFolderCombo, 1);
        defaultFolderRow.Children.Add(defaultFolderCombo);

        var verifyRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        verifyRow.Children.Add(new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Copy verification", FontSize = 12.8, FontWeight = FontWeight.Medium, Foreground = text },
                new TextBlock { Text = "Check destination integrity after transfers", FontSize = 11.2, Foreground = muted }
            }
        });
        Grid.SetColumn(verifyCombo, 1);
        verifyRow.Children.Add(verifyCombo);

        var dragRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        dragRow.Children.Add(new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Plain left-drag behavior", FontSize = 12.8, FontWeight = FontWeight.Medium, Foreground = text },
                new TextBlock { Text = "Ctrl=Copy, Shift=Move, Alt=Shortcut, Right-drag=Menu", FontSize = 11.2, Foreground = muted }
            }
        });
        Grid.SetColumn(plainDragCombo, 1);
        dragRow.Children.Add(plainDragCombo);

        var appearanceCard = MakeCard(
            "APPEARANCE & SIDEBAR",
            themeRow,
            defaultFolderRow,
            new Border { Height = 1, Background = border, Margin = new Thickness(0, 2) },
            chkTree,
            Hint("Switch between expandable folder tree and drive cards anytime from the sidebar header."),
            chkSpace,
            chkFree);

        var qaItemsRow = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(24, -2, 0, 2),
            Children = { chkQaHome, chkQaDesktop, chkQaDocs, chkQaDownloads, chkQaRecycle }
        };
        var extraSectionsRow = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 2, 0, 0),
            Children = { chkSecCloud, chkSecWsl, chkSecLibraries, chkSecDevices, chkSecGroups }
        };
        var sidebarSectionsCard = MakeCard(
            "SIDEBAR SECTIONS",
            chkShowQa,
            qaItemsRow,
            new Border { Height = 1, Background = border, Margin = new Thickness(0, 2) },
            new TextBlock { Text = "Visible sections", FontSize = 12, FontWeight = FontWeight.Medium, Foreground = muted },
            extraSectionsRow);

        var opsCard = MakeCard(
            "FILE OPERATIONS & SAFETY",
            chkQueue,
            Hint("Prevents disk thrashing during concurrent copies, moves, and deletes with live queue overlays."),
            new Border { Height = 1, Background = border, Margin = new Thickness(0, 2) },
            verifyRow,
            dragRow,
            chkWsl,
            chkAlwaysMerge);

        var thumbButtonsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 2, 0, 0),
            Children = { openCacheBtn, refreshCacheBtn, clearThumbBtn }
        };
        var thumbCard = MakeCard(
            "THUMBNAIL CACHE & STORAGE",
            thumbCacheSizeRow,
            customIconsRow,
            new Border { Height = 1, Background = border, Margin = new Thickness(0, 2) },
            thumbPrimaryLabel,
            thumbBreakdownLabel,
            thumbProgressTrack,
            new Border { Height = 1, Background = border, Margin = new Thickness(0, 2) },
            thumbPathLabel,
            thumbInfoLabel,
            thumbButtonsRow);

        var navAnimRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        navAnimRow.Children.Add(new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Folder transition animations", FontSize = 12.8, FontWeight = FontWeight.Medium, Foreground = text },
                new TextBlock { Text = "Directional slide on drill-in, Back/Up, and tab switch", FontSize = 11.2, Foreground = muted }
            }
        });
        Grid.SetColumn(navAnimCombo, 1);
        navAnimRow.Children.Add(navAnimCombo);

        var navCard = MakeCard(
            "NAVIGATION & BEHAVIOR",
            chkCmd,
            Hint("Lets you run allowed executables directly from the smart address bar."),
            chkSpringFolders,
            Hint("Hold dragged files over a folder to auto-open it without dropping."),
            navAnimRow,
            chkTc,
            chkTcConfirm,
            chkBg);

        // Preview Plugins card (external + built-in in 2 collapsible sections)
        var disabledPluginsDraft = new HashSet<string>(settings.DisabledPreviewPlugins ?? [], StringComparer.OrdinalIgnoreCase);
        bool externalPluginsCollapsed = true;
        bool builtInPluginsCollapsed = true;
        var externalPluginsPanel = new StackPanel { Spacing = 6, IsVisible = false };
        var builtInPluginsPanel = new StackPanel { Spacing = 6, IsVisible = false };
        var externalHeaderText = new TextBlock { FontSize = 11.8, FontWeight = FontWeight.SemiBold, Foreground = text };
        var builtInHeaderText = new TextBlock { FontSize = 11.8, FontWeight = FontWeight.SemiBold, Foreground = text };
        var pluginsStatusText = new TextBlock
        {
            Text = $"Plugins folder: {PluginInstaller.GetPluginsRoot()}",
            FontSize = 10.8,
            Foreground = muted,
            TextWrapping = TextWrapping.Wrap
        };

        void RefreshPluginsList()
        {
            externalPluginsPanel.Children.Clear();
            builtInPluginsPanel.Children.Clear();
            if (previewPlugins is null)
            {
                externalHeaderText.Text = $"{(externalPluginsCollapsed ? "▸" : "▾")} External plugins (0)";
                builtInHeaderText.Text = $"{(builtInPluginsCollapsed ? "▸" : "▾")} Built-in plugins (0)";
                return;
            }

            var items = previewPlugins.ListPlugins(disabledPluginsDraft);
            var externalItems = items.Where(p => p.IsExternal).ToList();
            var builtInItems = items.Where(p => !p.IsExternal).ToList();

            // Map each extension handled by an enabled external plugin -> winning plugin id
            var extWinners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ep in externalItems)
            {
                if (!ep.IsEnabled) continue;
                foreach (var ext in ep.Extensions)
                {
                    string norm = ext.TrimStart('.');
                    if (!extWinners.ContainsKey(norm))
                        extWinners[norm] = ep.Id;
                }
            }

            externalHeaderText.Text = $"{(externalPluginsCollapsed ? "▸" : "▾")} External plugins ({externalItems.Count})";
            builtInHeaderText.Text = $"{(builtInPluginsCollapsed ? "▸" : "▾")} Built-in plugins ({builtInItems.Count})";
            externalPluginsPanel.IsVisible = !externalPluginsCollapsed;
            builtInPluginsPanel.IsVisible = !builtInPluginsCollapsed;

            Border BuildPluginRow(PreviewPluginInfo pInfo)
            {
                var rowGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                var chk = new CheckBox
                {
                    IsChecked = pInfo.IsEnabled,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                };
                chk.IsCheckedChanged += (_, _) =>
                {
                    if (chk.IsChecked == true)
                        disabledPluginsDraft.Remove(pInfo.Id);
                    else
                        disabledPluginsDraft.Add(pInfo.Id);
                    RefreshPluginsList();
                };
                rowGrid.Children.Add(chk);

                var extSummary = string.Join(" ", pInfo.Extensions.Take(8).Select(e => "." + e.TrimStart('.')));
                if (pInfo.Extensions.Count > 8) extSummary += " …";

                // Check if an enabled external plugin overrides this built-in handler
                string? overriddenBy = null;
                if (!pInfo.IsExternal && pInfo.IsEnabled)
                {
                    var winners = pInfo.Extensions
                        .Select(e => extWinners.TryGetValue(e.TrimStart('.'), out var w) ? w : null)
                        .Where(w => w is not null)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    if (winners.Count > 0)
                        overriddenBy = string.Join(", ", winners);
                }

                var infoStack = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
                var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                titleRow.Children.Add(new TextBlock { Text = pInfo.Name, FontSize = 12.2, FontWeight = FontWeight.Medium, Foreground = text });
                if (overriddenBy is not null)
                {
                    titleRow.Children.Add(new Border
                    {
                        Background = new SolidColorBrush(Color.Parse(isDark ? "#3D2E14" : "#FEF3C7")),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(5, 1),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = "Overridden",
                            FontSize = 9.8,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = new SolidColorBrush(Color.Parse(isDark ? "#FBBF24" : "#B45309"))
                        }
                    });
                }
                infoStack.Children.Add(titleRow);
                string subLine = overriddenBy is not null
                    ? $"{pInfo.Id}  ·  {extSummary}  ·  fallback (overridden by {overriddenBy})"
                    : $"{pInfo.Id}  ·  {extSummary}";
                infoStack.Children.Add(new TextBlock { Text = subLine, FontSize = 10.8, Foreground = muted, TextTrimming = TextTrimming.CharacterEllipsis });
                Grid.SetColumn(infoStack, 1);
                rowGrid.Children.Add(infoStack);

                if (pInfo.IsExternal && !string.IsNullOrWhiteSpace(pInfo.DirectoryPath))
                {
                    var uninstBtn = new Button
                    {
                        Content = "Uninstall",
                        FontSize = 10.8,
                        Padding = new Thickness(8, 3),
                        CornerRadius = new CornerRadius(5),
                        Background = surface2,
                        BorderBrush = border,
                        BorderThickness = new Thickness(1),
                        Foreground = new SolidColorBrush(Color.Parse(isDark ? "#FCA5A5" : "#DC2626")),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    uninstBtn.Click += async (_, _) =>
                    {
                        if (owner is not null && !await ShowConfirmAsync(owner, "Uninstall Plugin", $"Remove '{pInfo.Name}' ({pInfo.Id})?", confirmLabel: "Uninstall", isDanger: true))
                            return;
                        if (PluginInstaller.Uninstall(pInfo.DirectoryPath!, out var err))
                        {
                            disabledPluginsDraft.Remove(pInfo.Id);
                            previewPlugins.ReloadExternalPlugins();
                            pluginsStatusText.Text = $"Uninstalled {pInfo.Id}.";
                            RefreshPluginsList();
                        }
                        else
                        {
                            pluginsStatusText.Text = err ?? "Uninstall failed.";
                        }
                    };
                    Grid.SetColumn(uninstBtn, 2);
                    rowGrid.Children.Add(uninstBtn);
                }

                return new Border
                {
                    Background = surface2,
                    BorderBrush = border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 6),
                    Child = rowGrid
                };
            }

            if (externalItems.Count == 0)
                externalPluginsPanel.Children.Add(new TextBlock { Text = "No external plugins installed.", FontSize = 11.2, Foreground = muted, Margin = new Thickness(4, 2) });
            else
                foreach (var p in externalItems)
                    externalPluginsPanel.Children.Add(BuildPluginRow(p));

            foreach (var p in builtInItems)
                builtInPluginsPanel.Children.Add(BuildPluginRow(p));
        }

        var externalHeaderBtn = new Button
        {
            Content = externalHeaderText,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = surface2,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 6)
        };
        externalHeaderBtn.Click += (_, _) =>
        {
            externalPluginsCollapsed = !externalPluginsCollapsed;
            RefreshPluginsList();
        };

        var builtInHeaderBtn = new Button
        {
            Content = builtInHeaderText,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = surface2,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 6)
        };
        builtInHeaderBtn.Click += (_, _) =>
        {
            builtInPluginsCollapsed = !builtInPluginsCollapsed;
            RefreshPluginsList();
        };

        RefreshPluginsList();

        var installZipBtn = new Button
        {
            Content = "Install .zip…",
            FontSize = 11.5,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6),
            Background = surface2,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            Foreground = text
        };
        installZipBtn.Click += async (_, _) =>
        {
            if (owner is null || previewPlugins is null) return;
            var picked = await owner.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "Select SharpExplorer Plugin (.zip)",
                AllowMultiple = false,
                FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Plugin Archive (*.zip)") { Patterns = ["*.zip"] }]
            });
            string? path = picked.FirstOrDefault()?.Path.LocalPath;
            if (string.IsNullOrWhiteSpace(path)) return;
            if (PluginInstaller.InstallFromZip(path, out var installedId, out var err))
            {
                previewPlugins.ReloadExternalPlugins();
                pluginsStatusText.Text = $"Installed plugin: {installedId}";
                RefreshPluginsList();
            }
            else
            {
                pluginsStatusText.Text = err ?? "Failed to install plugin.";
            }
        };

        var installFolderBtn = new Button
        {
            Content = "Install folder…",
            FontSize = 11.5,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6),
            Background = surface2,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            Foreground = text
        };
        installFolderBtn.Click += async (_, _) =>
        {
            if (owner is null || previewPlugins is null) return;
            var picked = await owner.StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions
            {
                Title = "Select Plugin Folder (containing plugin.json)",
                AllowMultiple = false
            });
            string? path = picked.FirstOrDefault()?.Path.LocalPath;
            if (string.IsNullOrWhiteSpace(path)) return;
            if (PluginInstaller.InstallFromFolder(path, out var installedId, out var err))
            {
                previewPlugins.ReloadExternalPlugins();
                pluginsStatusText.Text = $"Installed plugin: {installedId}";
                RefreshPluginsList();
            }
            else
            {
                pluginsStatusText.Text = err ?? "Failed to install plugin.";
            }
        };

        var reloadPluginsBtn = new Button
        {
            Content = "Reload",
            FontSize = 11.5,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6),
            Background = surface2,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            Foreground = text
        };
        reloadPluginsBtn.Click += (_, _) =>
        {
            previewPlugins?.ReloadExternalPlugins();
            pluginsStatusText.Text = "Reloaded external plugins.";
            RefreshPluginsList();
        };

        var openPluginsDirBtn = new Button
        {
            Content = "Open folder",
            FontSize = 11.5,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6),
            Background = surface2,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            Foreground = text
        };
        openPluginsDirBtn.Click += (_, _) =>
        {
            string root = PluginInstaller.GetPluginsRoot();
            try { Directory.CreateDirectory(root); } catch { }
            openCacheFolder?.Invoke(root);
        };

        var pluginsBtnRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { installZipBtn, installFolderBtn, reloadPluginsBtn, openPluginsDirBtn }
        };

        var pluginsCard = MakeCard(
            "PREVIEW PLUGINS",
            Hint("Priority: enabled External plugins always override Built-in handlers (built-in handlers act as fallback)."),
            builtInHeaderBtn,
            builtInPluginsPanel,
            externalHeaderBtn,
            externalPluginsPanel,
            pluginsStatusText,
            pluginsBtnRow);

        // Header bar
        var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,12,*") };
        headerGrid.Children.Add(new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(9),
            Background = accentBg,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new PathIcon
            {
                Data = Geometry.Parse("M19.14 12.94c.04-.3.06-.61.06-.94 0-.32-.02-.64-.07-.94l2.03-1.58a.49.49 0 0 0 .12-.61l-1.92-3.32a.49.49 0 0 0-.59-.22l-2.39.96c-.5-.38-1.03-.7-1.62-.94l-.36-2.54a.484.484 0 0 0-.48-.41h-3.84c-.24 0-.43.17-.47.41l-.36 2.54c-.59.24-1.13.57-1.62.94l-2.39-.96a.49.49 0 0 0-.59.22L2.74 8.87c-.12.21-.08.47.12.61l2.03 1.58c-.05.3-.09.63-.09.94s.02.64.07.94l-2.03 1.58a.49.49 0 0 0-.12.61l1.92 3.32c.12.22.37.29.59.22l2.39-.96c.5.38 1.03.7 1.62.94l.36 2.54c.05.24.24.41.48.41h3.84c.24 0 .44-.17.47-.41l.36-2.54c.59-.24 1.13-.56 1.62-.94l2.39.96c.22.08.47 0 .59-.22l1.92-3.32c.12-.22.07-.47-.12-.61l-2.01-1.58zM12 15.6c-1.98 0-3.6-1.62-3.6-3.6s1.62-3.6 3.6-3.6 3.6 1.62 3.6 3.6-1.62 3.6-3.6 3.6z"),
                Width = 18,
                Height = 18,
                Foreground = accentIcon,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        });
        var titleStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock { Text = "Settings", FontSize = 16.5, FontWeight = FontWeight.SemiBold, Foreground = text });
        titleStack.Children.Add(new TextBlock { Text = "Configure appearance, sidebar, file operations, and shortcuts", FontSize = 11.5, Foreground = muted });
        Grid.SetColumn(titleStack, 2);
        headerGrid.Children.Add(titleStack);

        var headerBorder = new Border
        {
            Background = surface,
            BorderBrush = border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = onHeaderPressed is not null ? new Thickness(20, 14, 140, 14) : new Thickness(20, 14),
            Child = headerGrid
        };
        if (onHeaderPressed is not null)
        {
            headerBorder.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(headerBorder).Properties.IsLeftButtonPressed)
                    onHeaderPressed(e);
            };
        }

        // Footer bar
        var footerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,8,Auto") };
        footerGrid.Children.Add(new TextBlock
        {
            Text = "Saved to settings.json",
            FontSize = 11.2,
            Foreground = muted,
            VerticalAlignment = VerticalAlignment.Center
        });
        var cancelBtn = new Button
        {
            Content = "Cancel",
            Padding = new Thickness(16, 6),
            CornerRadius = new CornerRadius(6),
            Background = surface2,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            Foreground = text
        };
        var saveBtn = new Button
        {
            Content = "Save Changes",
            Padding = new Thickness(18, 6),
            CornerRadius = new CornerRadius(6),
            Background = primaryBtnBg,
            Foreground = Brushes.White,
            FontWeight = FontWeight.SemiBold
        };
        cancelBtn.Click += (_, _) => onCancel?.Invoke();
        saveBtn.Click += (_, _) =>
        {
            settings.Theme = (ThemePreference)Math.Clamp(themeCombo.SelectedIndex, 0, 2);
            settings.DefaultFolder = (StartupFolderMode)Math.Clamp(defaultFolderCombo.SelectedIndex, 0, 2);
            settings.SidebarFolderTree = chkTree.IsChecked == true;
            settings.SidebarDriveSpace = chkSpace.IsChecked == true;
            settings.SidebarDriveFree = chkFree.IsChecked == true;
            settings.ShowQuickAccess = chkShowQa.IsChecked == true;
            settings.ShowQuickAccessHome = chkQaHome.IsChecked == true;
            settings.ShowQuickAccessDesktop = chkQaDesktop.IsChecked == true;
            settings.ShowQuickAccessDocuments = chkQaDocs.IsChecked == true;
            settings.ShowQuickAccessDownloads = chkQaDownloads.IsChecked == true;
            settings.ShowQuickAccessRecycleBin = chkQaRecycle.IsChecked == true;
            settings.ShowSidebarCloud = chkSecCloud.IsChecked == true;
            settings.ShowSidebarWsl = chkSecWsl.IsChecked == true;
            settings.ShowSidebarLibraries = chkSecLibraries.IsChecked == true;
            settings.ShowSidebarDevices = chkSecDevices.IsChecked == true;
            settings.ShowSidebarGroups = chkSecGroups.IsChecked == true;
            settings.QueueFileOps = chkQueue.IsChecked == true;
            settings.CopyVerify = (CopyVerifyMode)Math.Clamp(verifyCombo.SelectedIndex, 0, 2);
            settings.PlainDrag = (PlainDragMode)Math.Clamp(plainDragCombo.SelectedIndex, 0, 2);
            settings.WslStripZoneIdentifier = chkWsl.IsChecked == true;
            settings.AlwaysMergeRenamedFolders = chkAlwaysMerge.IsChecked == true;
            settings.ThumbnailCacheSizeMb = (int)Math.Clamp((double)(thumbCacheSizeInput.Value ?? 1024m), 64, 65536);
            settings.CustomIconsDirectory = (customIconsBox.Text ?? "").Trim();
            settings.AddressCommands = chkCmd.IsChecked == true;
            settings.SpringLoadedFolders = chkSpringFolders.IsChecked == true;
            settings.NavAnimation = (NavAnimMode)Math.Clamp(navAnimCombo.SelectedIndex, 0, 2);
            settings.TcKeys = chkTc.IsChecked == true;
            settings.TcConfirmOps = chkTcConfirm.IsChecked == true;
            settings.RunInBackground = chkBg.IsChecked == true;
            settings.DisabledPreviewPlugins = disabledPluginsDraft.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
            onSave?.Invoke();
        };
        Grid.SetColumn(cancelBtn, 1);
        footerGrid.Children.Add(cancelBtn);
        Grid.SetColumn(saveBtn, 3);
        footerGrid.Children.Add(saveBtn);

        var footerBorder = new Border
        {
            Background = surface,
            BorderBrush = border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 12),
            Child = footerGrid
        };

        var bodyScroll = new ScrollViewer
        {
            Background = bg,
            Content = new StackPanel
            {
                Spacing = 12,
                Margin = new Thickness(20, 16),
                Children = { appearanceCard, sidebarSectionsCard, opsCard, thumbCard, pluginsCard, navCard }
            }
        };

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Background = bg };
        root.Children.Add(headerBorder);
        Grid.SetRow(bodyScroll, 1);
        root.Children.Add(bodyScroll);
        Grid.SetRow(footerBorder, 2);
        root.Children.Add(footerBorder);
        return root;
    }

    public static Control CreateSettingsPreviewVisual(AppSettings settings, bool isDark)
        => new Border
        {
            Width = 660,
            Height = 610,
            Background = ResolveThemeBrushForDark("SeBg", isDark),
            BorderBrush = ResolveThemeBrushForDark("SeBorder", isDark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            ClipToBounds = true,
            Child = BuildSettingsLayout(settings.Clone(), isDark, onCancel: null, onSave: null)
        };

    public static async Task<bool> ShowSettingsDialogAsync(
        Window owner,
        AppSettings settings,
        Func<ThumbnailCacheSummary>? getThumbSummary = null,
        Func<Task>? clearThumbCacheAsync = null,
        Action<string>? openCacheFolder = null,
        PreviewPluginHost? previewPlugins = null)
    {
        bool saved = false;
        Window? dlg = null;
        var content = BuildSettingsLayout(
            settings,
            IsDarkActive(owner),
            onCancel: () => dlg?.Close(),
            onSave: () => { saved = true; dlg?.Close(); },
            onHeaderPressed: e => dlg?.BeginMoveDrag(e),
            owner: owner,
            getThumbSummary: getThumbSummary,
            clearThumbCacheAsync: clearThumbCacheAsync,
            openCacheFolder: openCacheFolder,
            previewPlugins: previewPlugins);

        dlg = CreateStyledDialog("Settings — SharpExplorer", 650, 620, content, owner, canResize: true, padding: new Thickness(0));
        dlg.ExtendClientAreaToDecorationsHint = true;
        dlg.ExtendClientAreaChromeHints = Avalonia.Platform.ExtendClientAreaChromeHints.PreferSystemChrome;
        dlg.ExtendClientAreaTitleBarHeightHint = 64;
        dlg.MinWidth = 540;
        dlg.MinHeight = 460;
        dlg.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                dlg.Close();
                e.Handled = true;
            }
        };

        await dlg.ShowDialog(owner);
        return saved;
    }

    public static async Task<string> ShowResumeJournalDialogAsync(Window owner, int interruptedCount)
    {
        string choice = "later";
        var root = new StackPanel { Spacing = 12 };
        root.Children.Add(new TextBlock
        {
            Text = $"{interruptedCount} interrupted file transfer(s) found",
            FontSize = 15,
            FontWeight = FontWeight.SemiBold
        });
        root.Children.Add(new TextBlock
        {
            Text = "A previous copy or move did not finish before SharpExplorer closed. Would you like to resume it, discard the journal, or decide later?",
            FontSize = 12.5,
            Opacity = 0.85,
            TextWrapping = TextWrapping.Wrap
        });

        var dlg = CreateStyledDialog("Interrupted Transfers", 460, 195, root, owner);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        var later = new Button { Content = "Later", Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
        var discard = new Button { Content = "Discard", Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
        var resume = new Button
        {
            Content = "Resume",
            Padding = new Thickness(16, 6),
            CornerRadius = new CornerRadius(6),
            Background = ResolveThemeBrush("SeAccent", owner),
            Foreground = Brushes.White
        };
        later.Click += (_, _) => { choice = "later"; dlg.Close(); };
        discard.Click += (_, _) => { choice = "discard"; dlg.Close(); };
        resume.Click += (_, _) => { choice = "resume"; dlg.Close(); };
        buttons.Children.Add(later);
        buttons.Children.Add(discard);
        buttons.Children.Add(resume);
        root.Children.Add(buttons);

        await dlg.ShowDialog(owner);
        return choice;
    }

    public static async Task<bool> ShowBulkRenameDialogAsync(Window owner, IReadOnlyList<BulkRenameInput> items)
    {
        bool applied = false;
        var patternBox = new TextBox { Watermark = "Pattern e.g. photo_{date}_{n:000} (leave blank to keep name)", FontSize = 12.5 };
        var findBox = new TextBox { Watermark = "Find text", FontSize = 12.5 };
        var replaceBox = new TextBox { Watermark = "Replace with", FontSize = 12.5 };
        var prefixBox = new TextBox { Watermark = "Prefix", FontSize = 12.5 };
        var suffixBox = new TextBox { Watermark = "Suffix", FontSize = 12.5 };
        var caseCombo = new ComboBox { ItemsSource = new[] { "Unchanged", "lower", "UPPER", "Title Case" }, SelectedIndex = 0, Width = 140 };
        var previewList = new StackPanel { Spacing = 3 };
        var errorText = new TextBlock { FontSize = 11.5, Foreground = Brushes.OrangeRed, IsVisible = false };

        BulkRenamePlan currentPlan = BulkRenamePlanner.Plan(items, new BulkRenameOptions());

        void RebuildPreview()
        {
            var opts = new BulkRenameOptions(
                Find: string.IsNullOrEmpty(findBox.Text) ? null : findBox.Text,
                Replace: replaceBox.Text,
                Pattern: string.IsNullOrEmpty(patternBox.Text) ? null : patternBox.Text,
                Prefix: prefixBox.Text,
                Suffix: suffixBox.Text,
                CaseMode: (RenameCaseMode)Math.Clamp(caseCombo.SelectedIndex, 0, 3));
            currentPlan = BulkRenamePlanner.Plan(items, opts);
            previewList.Children.Clear();
            foreach (var s in currentPlan.Steps.Take(40))
            {
                string oldName = Path.GetFileName(s.SourcePath);
                string newName = Path.GetFileName(s.FinalPath);
                string line = s.ValidationError is not null
                    ? $"{oldName}  →  {newName}   [ERROR: {s.ValidationError}]"
                    : $"{oldName}  →  {newName}";
                previewList.Children.Add(new TextBlock
                {
                    Text = line,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11.5,
                    Foreground = s.ValidationError is not null ? Brushes.OrangeRed : ResolveThemeBrush("SeText", owner)
                });
            }
            errorText.IsVisible = currentPlan.HasErrors;
            errorText.Text = "Fix highlighted validation errors before applying.";
        }

        patternBox.TextChanged += (_, _) => RebuildPreview();
        findBox.TextChanged += (_, _) => RebuildPreview();
        replaceBox.TextChanged += (_, _) => RebuildPreview();
        prefixBox.TextChanged += (_, _) => RebuildPreview();
        suffixBox.TextChanged += (_, _) => RebuildPreview();
        caseCombo.SelectionChanged += (_, _) => RebuildPreview();
        RebuildPreview();

        var root = new DockPanel { LastChildFill = true };
        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 10) };
        top.Children.Add(new TextBlock { Text = $"Bulk Rename ({items.Count} items · two-phase safe swap)", FontSize = 14.5, FontWeight = FontWeight.SemiBold });
        top.Children.Add(patternBox);
        var row1 = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*") };
        row1.Children.Add(findBox);
        Grid.SetColumn(replaceBox, 2);
        row1.Children.Add(replaceBox);
        top.Children.Add(row1);
        var row2 = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*,8,Auto") };
        row2.Children.Add(prefixBox);
        Grid.SetColumn(suffixBox, 2);
        row2.Children.Add(suffixBox);
        Grid.SetColumn(caseCombo, 4);
        row2.Children.Add(caseCombo);
        top.Children.Add(row2);
        top.Children.Add(errorText);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        var dlg = CreateStyledDialog("Bulk Rename", 640, 460, root, owner);
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
        var apply = new Button
        {
            Content = "Apply Rename",
            Padding = new Thickness(16, 6),
            CornerRadius = new CornerRadius(6),
            Background = ResolveThemeBrush("SeAccent", owner),
            Foreground = Brushes.White
        };
        cancel.Click += (_, _) => dlg.Close();
        apply.Click += (_, _) =>
        {
            if (currentPlan.HasErrors) return;
            var res = BulkRenameExecutor.Execute(currentPlan);
            if (!res.Succeeded)
            {
                errorText.Text = res.ErrorMessage ?? "Bulk rename failed (rolled back).";
                errorText.IsVisible = true;
                return;
            }
            applied = true;
            dlg.Close();
        };
        footer.Children.Add(cancel);
        footer.Children.Add(apply);
        root.Children.Add(footer);
        root.Children.Add(new Border
        {
            Background = ResolveThemeBrush("SeSurface2", owner),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(10),
            Child = new ScrollViewer { Content = previewList }
        });

        await dlg.ShowDialog(owner);
        return applied;
    }

    public static async Task ShowChecksumsDialogAsync(Window owner, string filePath)
    {
        var body = new TextBlock { Text = "Computing SHA-256, SHA-1, MD5, and CRC32…", FontFamily = new FontFamily("Consolas"), FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var root = new StackPanel { Spacing = 12 };
        root.Children.Add(new TextBlock { Text = $"Checksums — {Path.GetFileName(filePath)}", FontSize = 14.5, FontWeight = FontWeight.SemiBold });
        root.Children.Add(new Border
        {
            Background = ResolveThemeBrush("SeSurface2", owner),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(12),
            Child = body
        });
        var dlg = CreateStyledDialog("File Checksums", 600, 230, root, owner);
        var ok = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(16, 6), CornerRadius = new CornerRadius(6) };
        ok.Click += (_, _) => dlg.Close();
        root.Children.Add(ok);

        dlg.Opened += async (_, _) =>
        {
            try
            {
                var sums = await Task.Run(() => ExplorerUtilities.ComputeChecksums(filePath));
                body.Text = $"SHA-256: {sums.Sha256}\nSHA-1:   {sums.Sha1}\nMD5:     {sums.Md5}\nCRC32:   {sums.Crc32Hex}";
            }
            catch (Exception ex)
            {
                body.Text = $"Error computing checksums: {ex.Message}";
            }
        };

        await dlg.ShowDialog(owner);
    }

    public static async Task ShowFolderCompareDialogAsync(Window owner, string leftDir, string rightDir)
    {
        var summary = new TextBlock
        {
            Text = "Comparing folders…",
            FontSize = 12.5,
            Opacity = 0.85
        };
        var rowsPanel = new StackPanel { Spacing = 4 };
        var root = new DockPanel { LastChildFill = true };

        var header = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(new TextBlock { Text = "Folder Compare", FontSize = 15, FontWeight = FontWeight.SemiBold });
        header.Children.Add(new TextBlock
        {
            Text = $"Left: {leftDir}   ⇄   Right: {rightDir}",
            FontSize = 11.5,
            Opacity = 0.7,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        header.Children.Add(summary);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var dlg = CreateStyledDialog("Compare Folders", 700, 440, root, owner);
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };
        var closeBtn = new Button { Content = "Close", Padding = new Thickness(16, 6), CornerRadius = new CornerRadius(6) };
        closeBtn.Click += (_, _) => dlg.Close();
        footer.Children.Add(closeBtn);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        root.Children.Add(new Border
        {
            Background = ResolveThemeBrush("SeSurface2", owner),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(10),
            Child = new ScrollViewer { Content = rowsPanel }
        });

        dlg.Opened += async (_, _) =>
        {
            try
            {
                var diffs = await Task.Run(() => ExplorerUtilities.CompareFolders(leftDir, rightDir));
                int identical = 0, different = 0, leftOnly = 0, rightOnly = 0;
                rowsPanel.Children.Clear();

                foreach (var d in diffs)
                {
                    IBrush color;
                    switch (d.Status)
                    {
                        case "Identical":
                            identical++;
                            color = ResolveThemeBrush("SeMuted", owner);
                            break;
                        case "Only in left":
                            leftOnly++;
                            color = SolidColorBrush.Parse("#3B82F6");
                            break;
                        case "Only in right":
                            rightOnly++;
                            color = SolidColorBrush.Parse("#A855F7");
                            break;
                        default:
                            different++;
                            color = SolidColorBrush.Parse("#F59E0B");
                            break;
                    }

                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,120") };
                    row.Children.Add(new TextBlock
                    {
                        Text = d.RelativePath,
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 11.5,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    var statusText = new TextBlock
                    {
                        Text = d.Status,
                        FontSize = 11,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = color,
                        Margin = new Thickness(10, 0)
                    };
                    Grid.SetColumn(statusText, 1);
                    row.Children.Add(statusText);

                    var sizeText = new TextBlock
                    {
                        Text = $"{d.LeftSize} / {d.RightSize} B",
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 11,
                        Opacity = 0.75,
                        HorizontalAlignment = HorizontalAlignment.Right
                    };
                    Grid.SetColumn(sizeText, 2);
                    row.Children.Add(sizeText);

                    rowsPanel.Children.Add(row);
                }

                if (diffs.Count == 0)
                    rowsPanel.Children.Add(new TextBlock { Text = "Both folders are empty.", Opacity = 0.7, FontSize = 12.5 });

                summary.Text = $"{identical} identical  ·  {different} different  ·  {leftOnly} left-only  ·  {rightOnly} right-only";
            }
            catch (Exception ex)
            {
                summary.Text = $"Compare failed: {ex.Message}";
            }
        };

        await dlg.ShowDialog(owner);
    }

    public static async Task ShowNoticeAsync(Window owner, string title, string message)
    {
        var root = new StackPanel { Spacing = 12 };
        root.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13 });
        var dlg = CreateStyledDialog(title, 440, 160, root, owner);
        var ok = new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(18, 6), CornerRadius = new CornerRadius(6) };
        ok.Click += (_, _) => dlg.Close();
        root.Children.Add(ok);
        await dlg.ShowDialog(owner);
    }
}
