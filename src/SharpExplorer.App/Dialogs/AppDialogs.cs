using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SharpExplorer.Core.Model;
using SharpExplorer.Core.Operations;
using SharpExplorer.Core.Rename;
using SharpExplorer.Core.Settings;
using SharpExplorer.Core.Utilities;

namespace SharpExplorer.App.Dialogs;

public static class AppDialogs
{
    public static Window CreateStyledDialog(string title, double width, double height, Control content)
    {
        var mainIcon = (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow?.Icon;
        return new Window
        {
            Title = title,
            Icon = mainIcon,
            Width = width,
            Height = height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Background = (IBrush?)Application.Current?.Resources["SeBg"],
            Content = new Border
            {
                Padding = new Thickness(18),
                Child = content
            }
        };
    }

    public static async Task<bool> ConfirmRenameMergeAsync(Window owner, string sourceName, string targetName)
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

        var dlg = CreateStyledDialog("Merge Folders", 470, 210, root);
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
            Background = (IBrush?)Application.Current?.Resources["SeAccent"],
            Foreground = Brushes.White
        };
        cancelBtn.Click += (_, _) => { merge = false; dlg.Close(); };
        mergeBtn.Click += (_, _) => { merge = true; dlg.Close(); };
        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(mergeBtn);
        root.Children.Add(buttons);

        await dlg.ShowDialog(owner);
        return merge;
    }

    public static async Task<(bool Proceed, Dictionary<string, ConflictChoice> Choices)> ShowConflictDialogAsync(
        Window owner,
        IReadOnlyList<ConflictItem> conflicts)
    {
        bool proceed = false;
        var choices = new Dictionary<string, ConflictChoice>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in conflicts) choices[c.DestinationPath] = ConflictChoice.Skip;

        var list = new StackPanel { Spacing = 6 };
        foreach (var c in conflicts)
        {
            string dst = c.DestinationPath;
            var combo = new ComboBox
            {
                ItemsSource = new[] { "Skip", "Replace", "Keep both" },
                SelectedIndex = 0,
                Width = 120
            };
            combo.SelectionChanged += (_, _) =>
            {
                choices[dst] = combo.SelectedIndex switch
                {
                    1 => ConflictChoice.Replace,
                    2 => ConflictChoice.KeepBoth,
                    _ => ConflictChoice.Skip
                };
            };

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = Path.GetFileName(c.DestinationPath), FontWeight = FontWeight.SemiBold, FontSize = 12.5 },
                    new TextBlock { Text = $"Source: {c.SourceSize} B  ·  Existing: {c.DestinationSize} B", FontSize = 11, Opacity = 0.7 }
                }
            });
            Grid.SetColumn(combo, 1);
            row.Children.Add(combo);
            list.Children.Add(new Border
            {
                Padding = new Thickness(10, 8),
                CornerRadius = new CornerRadius(6),
                Background = (IBrush?)Application.Current?.Resources["SeSurface2"],
                Child = row
            });
        }

        var root = new DockPanel { LastChildFill = true };
        var header = new TextBlock
        {
            Text = $"{conflicts.Count} conflicting item(s) found — choose an action for each:",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 0, 10)
        };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 12, 0, 0)
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        var dlg = CreateStyledDialog("Resolve Conflicts", 560, 390, root);
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(16, 6), CornerRadius = new CornerRadius(6) };
        var apply = new Button
        {
            Content = "Apply",
            Padding = new Thickness(16, 6),
            CornerRadius = new CornerRadius(6),
            Background = (IBrush?)Application.Current?.Resources["SeAccent"],
            Foreground = Brushes.White
        };
        cancel.Click += (_, _) => dlg.Close();
        apply.Click += (_, _) => { proceed = true; dlg.Close(); };
        footer.Children.Add(cancel);
        footer.Children.Add(apply);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = list });

        await dlg.ShowDialog(owner);
        return (proceed, choices);
    }

    public static async Task<string?> PromptNameAsync(Window owner, string title, string prompt, string initialValue, string okButtonText)
    {
        string? result = null;
        var box = new TextBox { Text = initialValue, FontSize = 13 };
        var root = new StackPanel { Spacing = 12 };
        root.Children.Add(new TextBlock { Text = prompt, FontSize = 13.5, FontWeight = FontWeight.SemiBold });
        root.Children.Add(box);

        var dlg = CreateStyledDialog(title, 420, 165, root);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
        var ok = new Button
        {
            Content = okButtonText,
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(6),
            Background = (IBrush?)Application.Current?.Resources["SeAccent"],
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
            Background = (IBrush?)Application.Current?.Resources["SeSurface2"],
            BorderBrush = (IBrush?)Application.Current?.Resources["SeBorder"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14),
            Child = grid
        });
        var dlg = CreateStyledDialog("Properties", 500, 320, root);
        var closeBtn = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(16, 6), CornerRadius = new CornerRadius(6) };
        closeBtn.Click += (_, _) => dlg.Close();
        root.Children.Add(closeBtn);
        await dlg.ShowDialog(owner);
    }

    public static async Task<bool> ShowSettingsDialogAsync(Window owner, AppSettings settings)
    {
        bool saved = false;
        var chkQueue = new CheckBox { Content = "Run file operations one at a time (serial queue)", IsChecked = settings.QueueFileOps };
        var chkTree = new CheckBox { Content = "Show expandable folder tree in sidebar (Folder mode)", IsChecked = settings.SidebarFolderTree };
        var chkSpace = new CheckBox { Content = "Show drive space in sidebar tree", IsChecked = settings.SidebarDriveSpace };
        var chkFree = new CheckBox { Content = "Show free / total instead of used / total", IsChecked = settings.SidebarDriveFree };
        var chkCmd = new CheckBox { Content = "Allow address bar commands (fixed EXEC_EXTS)", IsChecked = settings.AddressCommands };
        var chkHidden = new CheckBox { Content = "Show hidden files", IsChecked = settings.ShowHidden };
        var chkBg = new CheckBox { Content = "Keep running in background on window close", IsChecked = settings.RunInBackground };
        var chkTc = new CheckBox { Content = "Total Commander key bindings (F5/F6)", IsChecked = settings.TcKeys };
        var chkWsl = new CheckBox { Content = "Strip Zone.Identifier when copying to WSL", IsChecked = settings.WslStripZoneIdentifier };
        var verifyCombo = new ComboBox
        {
            ItemsSource = new[] { "Off (moves still use Quick)", "Quick (sample check)", "Full (SHA-256)" },
            SelectedIndex = (int)settings.CopyVerify,
            Width = 240
        };

        var root = new StackPanel { Spacing = 10 };
        root.Children.Add(new TextBlock { Text = "SharpExplorer Settings", FontSize = 16, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        root.Children.Add(chkQueue);
        root.Children.Add(chkTree);
        root.Children.Add(chkSpace);
        root.Children.Add(chkFree);
        root.Children.Add(chkCmd);
        root.Children.Add(chkHidden);
        root.Children.Add(chkBg);
        root.Children.Add(chkTc);
        root.Children.Add(chkWsl);
        root.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Margin = new Thickness(0, 4, 0, 0),
            Children = { new TextBlock { Text = "Copy verification:", VerticalAlignment = VerticalAlignment.Center }, verifyCombo }
        });

        var dlg = CreateStyledDialog("Settings", 490, 465, root);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 14, 0, 0) };
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
        var save = new Button
        {
            Content = "Save",
            Padding = new Thickness(16, 6),
            CornerRadius = new CornerRadius(6),
            Background = (IBrush?)Application.Current?.Resources["SeAccent"],
            Foreground = Brushes.White
        };
        cancel.Click += (_, _) => dlg.Close();
        save.Click += (_, _) =>
        {
            settings.QueueFileOps = chkQueue.IsChecked == true;
            settings.SidebarFolderTree = chkTree.IsChecked == true;
            settings.SidebarDriveSpace = chkSpace.IsChecked == true;
            settings.SidebarDriveFree = chkFree.IsChecked == true;
            settings.AddressCommands = chkCmd.IsChecked == true;
            settings.ShowHidden = chkHidden.IsChecked == true;
            settings.RunInBackground = chkBg.IsChecked == true;
            settings.TcKeys = chkTc.IsChecked == true;
            settings.WslStripZoneIdentifier = chkWsl.IsChecked == true;
            settings.CopyVerify = (CopyVerifyMode)Math.Clamp(verifyCombo.SelectedIndex, 0, 2);
            saved = true;
            dlg.Close();
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        root.Children.Add(buttons);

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

        var dlg = CreateStyledDialog("Interrupted Transfers", 460, 195, root);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        var later = new Button { Content = "Later", Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
        var discard = new Button { Content = "Discard", Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
        var resume = new Button
        {
            Content = "Resume",
            Padding = new Thickness(16, 6),
            CornerRadius = new CornerRadius(6),
            Background = (IBrush?)Application.Current?.Resources["SeAccent"],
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
                    Foreground = s.ValidationError is not null ? Brushes.OrangeRed : ((IBrush?)Application.Current?.Resources["SeText"] ?? Brushes.White)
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
        var dlg = CreateStyledDialog("Bulk Rename", 640, 460, root);
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
        var apply = new Button
        {
            Content = "Apply Rename",
            Padding = new Thickness(16, 6),
            CornerRadius = new CornerRadius(6),
            Background = (IBrush?)Application.Current?.Resources["SeAccent"],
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
            Background = (IBrush?)Application.Current?.Resources["SeSurface2"],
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
            Background = (IBrush?)Application.Current?.Resources["SeSurface2"],
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(12),
            Child = body
        });
        var dlg = CreateStyledDialog("File Checksums", 600, 230, root);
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

        var dlg = CreateStyledDialog("Compare Folders", 700, 440, root);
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
            Background = (IBrush?)Application.Current?.Resources["SeSurface2"],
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
                            color = (IBrush?)Application.Current?.Resources["SeMuted"] ?? Brushes.Gray;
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
        var dlg = CreateStyledDialog(title, 440, 160, root);
        var ok = new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(18, 6), CornerRadius = new CornerRadius(6) };
        ok.Click += (_, _) => dlg.Close();
        root.Children.Add(ok);
        await dlg.ShowDialog(owner);
    }
}
