using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Tasker.Core;
using Tasker.Daemon;
using Tasker.Daemon.Services;
using Tasker.Global;
using Tasker.Storage.Files.Workspaces;

namespace Tasker.Web;

/// <summary>Состояние и настройки локального MCP-демона для веб-админки.</summary>
internal static class LocalDaemonApi
{
    private sealed record LocalDaemonState(
        int Port,
        bool ServeWeb,
        bool Autostart,
        bool AutostartLoaded,
        string AutostartManager,
        LocalDaemonWorkspaceState[] Workspaces,
        LocalDaemonRuntimeState? Runtime);

    private sealed record LocalDaemonWorkspaceState(string Path, string Kind, string? Unsupported, string? State, string? Error);

    private sealed record LocalDaemonRuntimeState(
        int Pid,
        int Port,
        string Version,
        string Build,
        LocalDaemonWorkspaceRuntimeState[] Workspaces);

    private sealed record LocalDaemonWorkspaceRuntimeState(string Path, string State, string? Error);

    private sealed record LocalDaemonPatch(int? Port, bool? ServeWeb);

    private sealed record LocalDaemonWorkspaceAdd(string Path);

    private sealed record LocalDaemonWorkspaceChange(bool Added, string Path);

    private sealed record LocalDaemonAutostart(bool Enabled);

    private sealed record LocalDaemonActionAccepted(bool Accepted);

    public static void MapLocalDaemon(this IEndpointRouteBuilder root)
    {
        root.MapGet("/local-daemon", async (CancellationToken ct) =>
            Results.Ok(await State(ct)))
            .RespondsOk<LocalDaemonState>("getLocalDaemon");

        root.MapPatch("/local-daemon", async (LocalDaemonPatch command, CancellationToken ct) =>
        {
            var store = new SettingsStore();
            try
            {
                if (command.Port is { } port)
                    await store.SetPort(port, ct);
                if (command.ServeWeb is { } serveWeb)
                    await store.SetServeWeb(serveWeb, ct);
                return Results.Ok(await State(ct));
            }
            catch (SettingsException e)
            {
                throw TaskerErrors.Invalid(e.Message);
            }
        }).RespondsOk<LocalDaemonState>("updateLocalDaemon");

        root.MapPost("/local-daemon/workspaces", async (LocalDaemonWorkspaceAdd command, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(command.Path))
                throw TaskerErrors.Invalid("The workspace path is required");
            try
            {
                var location = WorkspaceLocation.Files(command.Path);
                var (entry, added) = await new SettingsStore().AddWorkspace(location, ct);
                return Results.Ok(new LocalDaemonWorkspaceChange(added, entry.Path));
            }
            catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
            {
                throw TaskerErrors.Invalid(e.Message);
            }
        }).RespondsOk<LocalDaemonWorkspaceChange>("addLocalDaemonWorkspace");

        root.MapDelete("/local-daemon/workspaces", async (string path, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(path))
                throw TaskerErrors.Invalid("The workspace path is required");
            var location = WorkspaceLocation.Files(path);
            var removed = await new SettingsStore().RemoveWorkspace(location, ct);
            return Results.Ok(new LocalDaemonWorkspaceChange(removed, location.Path));
        }).RespondsOk<LocalDaemonWorkspaceChange>("removeLocalDaemonWorkspace");

        root.MapPost("/local-daemon/autostart", (LocalDaemonAutostart command) =>
        {
            if (!StartConsole(["mcp", "autostart", command.Enabled ? "enable" : "disable"], out var problem))
                throw TaskerErrors.Invalid(problem ?? "Cannot start the tasker console");
            return Results.Ok(new LocalDaemonActionAccepted(true));
        }).RespondsOk<LocalDaemonActionAccepted>("setLocalDaemonAutostart");

        root.MapPost("/local-daemon/stop", () =>
        {
            if (!StartConsole(["mcp", "stop"], out var problem))
                throw TaskerErrors.Invalid(problem ?? "Cannot start the tasker console");
            return Results.Ok(new LocalDaemonActionAccepted(true));
        }).RespondsOk<LocalDaemonActionAccepted>("stopLocalDaemon");

        root.MapPost("/local-daemon/restart", () =>
        {
            if (!StartConsole(["mcp", "restart"], out var problem))
                throw TaskerErrors.Invalid(problem ?? "Cannot start the tasker console");
            return Results.Ok(new LocalDaemonActionAccepted(true));
        }).RespondsOk<LocalDaemonActionAccepted>("restartLocalDaemon");
    }

    private static async Task<LocalDaemonState> State(CancellationToken ct)
    {
        GlobalSettings settings;
        try
        {
            settings = new SettingsStore().Load();
        }
        catch (SettingsException e)
        {
            throw TaskerErrors.Invalid(e.Message);
        }

        var service = ServiceManagers.Create();
        var enabled = false;
        var loaded = false;
        var manager = service.Name;
        try
        {
            enabled = service.IsEnabled;
            loaded = enabled && await service.IsLoaded();
        }
        catch (Exception e) when (e is ServiceException or IOException or System.ComponentModel.Win32Exception)
        {
            // The state still has the settings and can show that autostart could not be checked.
        }

        DaemonStatus? status = null;
        try
        {
            status = await DaemonClient.GetStatus(ct);
        }
        catch (Exception)
        {
            // The caller itself is served by the daemon in local mode; absent status is not an error.
        }

        var workspaces = settings.Mcp.Workspaces.Select(workspace =>
        {
            var runtime = status?.Workspaces.FirstOrDefault(item => item.Path == workspace.Path);
            return new LocalDaemonWorkspaceState(
                workspace.Path,
                workspace.Kind.ToString().ToLowerInvariant(),
                workspace.Unsupported,
                runtime?.State.ToString().ToLowerInvariant(),
                runtime?.Error);
        }).ToArray();

        return new LocalDaemonState(
            settings.Mcp.Port,
            settings.Mcp.ServeWeb,
            enabled,
            loaded,
            manager,
            workspaces,
            status is null
                ? null
                : new LocalDaemonRuntimeState(
                    status.Pid,
                    status.Port,
                    status.Version,
                    status.Build,
                    status.Workspaces.Select(item => new LocalDaemonWorkspaceRuntimeState(
                        item.Path,
                        item.State.ToString().ToLowerInvariant(),
                        item.Error)).ToArray()));
    }

    private static bool StartConsole(string[] arguments, out string? problem)
    {
        problem = null;
        var file = FindConsole();
        if (file is null)
        {
            problem = "The tasker console is not found next to the daemon or in PATH";
            return false;
        }

        try
        {
            ProcessStartInfo info;
            if (OperatingSystem.IsWindows())
            {
                info = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true };
            }
            else
            {
                info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
                info.ArgumentList.Add("-c");
                info.ArgumentList.Add("exec \"$0\" \"$@\" >/dev/null 2>&1 </dev/null");
                info.ArgumentList.Add(file);
            }
            AppEnvironment.Apply(info);
            foreach (var argument in arguments)
                info.ArgumentList.Add(argument);
            using var process = Process.Start(info);
            return process is not null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            problem = e.Message;
            return false;
        }
    }

    private static string? FindConsole()
    {
        var explicitPath = AppEnvironment.Get("TASKER_CLI");
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
            return explicitPath;

        if (Environment.ProcessPath is { } process)
        {
            var directory = Path.GetDirectoryName(process);
            var name = OperatingSystem.IsWindows() ? "tasker.exe" : "tasker";
            if (directory is not null && Path.Combine(directory, name) is { } sibling && File.Exists(sibling))
                return sibling;
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        return path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(directory => Path.Combine(directory, OperatingSystem.IsWindows() ? "tasker.exe" : "tasker"))
            .FirstOrDefault(File.Exists);
    }
}
