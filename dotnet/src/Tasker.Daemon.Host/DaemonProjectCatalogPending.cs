using Tasker.Daemon;
using Tasker.Global;
using Tasker.Web.Projects;

namespace Tasker.Daemon.Host;

/// <summary>
/// Области из настроек, которые ещё открываются или не открылись: их знает только состояние демона.
/// Здоровые области каталог берёт из <see cref="Tasker.Web.Workspaces.WorkspaceRegistry"/>.
/// </summary>
internal sealed class DaemonProjectCatalogPendingProviders(DaemonRuntimeState state) : IProjectCatalogPendingProviders
{
    public IReadOnlyList<PendingProjectProvider> Get() =>
        state.Snapshot().Workspaces
            .Where(x => x.Kind == WorkspaceKind.Files && x.State != WorkspaceState.Open)
            .Select(x => new PendingProjectProvider(
                x.Path,
                x.State == WorkspaceState.Opening ? ProjectProviderState.Opening : ProjectProviderState.Error,
                x.Error))
            .ToArray();
}
