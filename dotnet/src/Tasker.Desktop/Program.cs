using Avalonia;
using Velopack;

namespace Tasker.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Velopack has to run before Avalonia: during install/update/uninstall the updater
        // starts the app with service arguments and Run() handles them and exits by itself.
        // In a normal local run this is a no-op and the app is simply not "installed".
        VelopackApp.Build().Run();

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
    }
}
