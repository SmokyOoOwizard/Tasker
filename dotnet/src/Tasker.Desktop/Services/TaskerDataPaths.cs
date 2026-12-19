namespace Tasker.Desktop.Services;

public static class TaskerDataPaths
{
    public static string Home
    {
        get
        {
            var home = Environment.GetEnvironmentVariable("TASKER_HOME");
            if (!string.IsNullOrWhiteSpace(home))
            {
                return Path.GetFullPath(home);
            }

            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local))
            {
                local = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".local",
                    "share");
            }

            return Path.Combine(local, "Tasker");
        }
    }

    public static string DesktopSettingsFile => Path.Combine(Home, "desktop.json");

    public static string DaemonInfoFile => Path.Combine(Home, "mcp", "daemon.json");
}
