using Avalonia;
using SharpExplorer.App.Services;

namespace SharpExplorer.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (AdminWorkerHost.HasWorkerFlag(args))
            return AdminWorkerHost.RunAsync(args).GetAwaiter().GetResult();

        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--demo-capture", StringComparison.OrdinalIgnoreCase))
            {
                App.DemoCaptureDir = Path.GetFullPath(args[i + 1]);
                break;
            }
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
