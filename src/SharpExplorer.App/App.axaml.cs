using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using SharpExplorer.App.Views;
using SharpExplorer.Core.Settings;
using SharpExplorer.Platform.Abstractions;
using SharpExplorer.Platform.Posix;
using SharpExplorer.Platform.Windows;

namespace SharpExplorer.App;

public sealed class App : Application
{
    public static string? DemoCaptureDir { get; set; }
    public static IPlatformServices Platform { get; private set; } = null!;
    public static AppSettings Settings { get; set; } = new();
    public static string SettingsPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SharpExplorer",
        "settings.json");

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Platform = OperatingSystem.IsWindows() ? new WindowsPlatformServices() : new PosixPlatformServices();
        if (DemoCaptureDir is null)
            Settings = SettingsStore.Load(SettingsPath);
        ApplyTheme(Settings.Theme);
    }

    public static void ApplyTheme(ThemePreference pref)
    {
        if (Current is null) return;
        Current.RequestedThemeVariant = pref switch
        {
            ThemePreference.Light => ThemeVariant.Light,
            ThemePreference.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var main = new MainWindow(Platform, Settings, DemoCaptureDir is not null);
            desktop.MainWindow = main;

            if (DemoCaptureDir is not null)
            {
                string outDir = DemoCaptureDir;
                main.Opened += async (_, _) =>
                {
                    try
                    {
                        await main.RunDemoCaptureAsync(outDir);
                        desktop.Shutdown(0);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"Demo capture failed: {ex}");
                        desktop.Shutdown(1);
                    }
                };
            }
            else
            {
                desktop.Exit += (_, _) => SettingsStore.Save(SettingsPath, Settings);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
