using Avalonia.Controls;
using Tasker.Global;
using Tasker.Storage.Files.Workspaces;

namespace Tasker.Desktop.Services;

/// <summary>Real platform services used by the Avalonia application.</summary>
public static class DesktopPlatformServices
{
    public static PlatformServices Create(Func<TopLevel?> ownerProvider)
    {
        return new PlatformServices(
            new AvaloniaTrayService(ownerProvider),
            new AvaloniaFolderPickerService(ownerProvider),
            AutostartServiceFactory.Create(),
            NotificationServiceFactory.Create());
    }
}

/// <summary>Adds a folder to the daemon's allowed workspaces (same settings.json as the CLI).</summary>
public interface IWorkspaceRegistrar
{
    /// <returns>True when the workspace was added; false when it was already registered.</returns>
    ValueTask<bool> RegisterAsync(string path, CancellationToken cancellationToken = default);
}

/// <summary>
/// Registers a folder through <see cref="SettingsStore.AddWorkspace"/> so the running daemon
/// (which watches settings.json) opens it and publishes it in <c>/daemon/status</c>; this is
/// the same code path as <c>tasker mcp workspace add</c>. Writes are locked and atomic.
/// </summary>
public sealed class TaskerWorkspaceRegistrar : IWorkspaceRegistrar
{
    private readonly string? _dataDirectory;

    public TaskerWorkspaceRegistrar(string? dataDirectory = null)
    {
        _dataDirectory = dataDirectory;
    }

    public async ValueTask<bool> RegisterAsync(string path, CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(path);
        var location = WorkspaceLocation.Files(fullPath);
        var store = new SettingsStore(_dataDirectory);
        var (_, added) = await store.AddWorkspace(location, cancellationToken).ConfigureAwait(false);
        return added;
    }
}
