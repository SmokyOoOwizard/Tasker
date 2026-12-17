namespace Tasker.Desktop.Services;

public sealed record DesktopLaunchOptions(string? WorkspacePath, bool SmokeTest)
{
    public string? WorkspaceName
    {
        get
        {
            if (string.IsNullOrWhiteSpace(WorkspacePath))
            {
                return null;
            }

            var trimmed = Path.TrimEndingDirectorySeparator(WorkspacePath);
            var name = Path.GetFileName(trimmed);
            if (string.Equals(name, ".tasker", StringComparison.OrdinalIgnoreCase))
            {
                name = Path.GetFileName(Path.GetDirectoryName(trimmed));
            }

            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
    }

    public static DesktopLaunchOptions Parse(IReadOnlyList<string> args)
    {
        string? workspace = null;
        var smoke = false;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg == "--smoke-test")
            {
                smoke = true;
            }
            else if (arg == "--workspace" && i + 1 < args.Count)
            {
                workspace = args[++i];
            }
            else if (arg.StartsWith("--workspace=", StringComparison.OrdinalIgnoreCase))
            {
                workspace = arg["--workspace=".Length..];
            }
        }

        return new DesktopLaunchOptions(
            string.IsNullOrWhiteSpace(workspace) ? null : Path.GetFullPath(workspace),
            smoke);
    }
}
