namespace Tasker.Desktop.Services;

public sealed record DesktopLaunchOptions(string? WorkspacePath, bool SmokeTest)
{
    public string? WorkspaceName
    {
        get => NameFromPath(WorkspacePath);
    }

    /// <summary>Workspace folder name; understands both path separators regardless of OS.</summary>
    public static string? NameFromPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        var trimmed = path.TrimEnd('/', '\\');
        if (trimmed.Length == 0)
            return null;

        var name = LastSegment(trimmed);
        if (string.Equals(name, ".tasker", StringComparison.OrdinalIgnoreCase))
        {
            var parent = trimmed[..^name.Length].TrimEnd('/', '\\');
            if (parent.Length > 0)
                name = LastSegment(parent);
        }

        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    private static string LastSegment(string path)
    {
        var at = path.LastIndexOfAny(['/', '\\']);
        return at >= 0 ? path[(at + 1)..] : path;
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
