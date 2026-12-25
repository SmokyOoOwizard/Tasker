using Autofac.Core.Lifetime;
using Autofac.Extensions.DependencyInjection;
using Tasker.Mcp;
using Tasker.Storage.Files.Workspaces;

namespace Tasker.Web.Workspaces;

/// <summary>
/// Области, доступные агентам через MCP (<c>/mcp</c>): открытые в <see cref="WorkspaceRegistry"/>. Десктоп открывает область
/// вкладкой, демон — по списку из настроек: что открыто, то и разрешено; других папок агент открыть не может.
/// Имя области для агента — её ключ в реестре (имя папки, у одинаковых — с суффиксом «-2»), как в адресе интерфейса.
/// <para>
/// Для агента это ещё и провайдер проектов: <see cref="Providers"/> отдаёт <see cref="McpProjectProvider"/> с тем же
/// <c>id</c> (хэш пути) и <c>key</c>, что каталог <c>/api/project-catalog</c> и адрес <c>/w/{key}</c>.
/// </para>
/// </summary>
public sealed class McpWorkspaceCatalog(WorkspaceRegistry registry) : IMcpWorkspaces
{
    /// <summary>
    /// Разрешённые, но не открытые области (демон: ещё открываются или не открылись) — чтобы <c>list_workspaces</c> показывал и их.
    /// Задаёт хост, который знает об этом больше реестра.
    /// </summary>
    public Func<IReadOnlyList<McpWorkspace>> Unavailable { get; set; } = () => [];

    public IReadOnlyList<McpWorkspace> List()
    {
        var open = registry.OpenedWithKeys
            .Select(x => new McpWorkspace(x.Key, x.Location.Path, McpWorkspaceStatus.Open))
            .ToArray();
        var openPaths = open.Select(x => x.Path).ToHashSet(StringComparer.Ordinal);

        return open
            .Concat(Unavailable().Where(x => !openPaths.Contains(x.Path)))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Path, StringComparer.Ordinal)
            .ToArray();
    }

    public IReadOnlyList<McpProjectProvider> Providers()
    {
        var open = registry.OpenedWithKeys
            .Select(x => new McpProjectProvider(
                x.Location.Id, x.Key, x.Location.Name, x.Location.Path, McpProviderState.Ready))
            .ToArray();
        var openPaths = open.Select(x => x.Path).ToHashSet(StringComparer.Ordinal);

        return open
            .Concat(Unavailable().Where(x => !openPaths.Contains(x.Path)).Select(ToProvider))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Path, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Неоткрытая область из состояния хоста: id считается по тому же пути, ключа ещё нет.</summary>
    private static McpProjectProvider ToProvider(McpWorkspace workspace) => new(
        IdOf(workspace.Path),
        null,
        workspace.Name,
        workspace.Path,
        workspace.Status switch
        {
            McpWorkspaceStatus.Open => McpProviderState.Ready,
            McpWorkspaceStatus.Opening => McpProviderState.Opening,
            _ => McpProviderState.Error
        },
        Error: workspace.Error);

    private static string IdOf(string path)
    {
        try
        {
            return WorkspaceLocation.Files(path).Id;
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            // Сломанный путь не должен убирать остальных провайдеров из списка.
            return "";
        }
    }

    public McpWorkspaceScope? Enter(string nameOrPath)
    {
        // Как запрос в UseWorkspaces: закрывающаяся область (последнюю вкладку закрыли, демон убрал её из настроек) вызовов не принимает.
        if (registry.FindByNameOrPath(nameOrPath) is not { } workspace || !workspace.TryEnter())
            return null;

        try
        {
            var scope = workspace.Scope.BeginLifetimeScope(MatchingScopeLifetimeTags.RequestLifetimeScopeTag);
            var provider = new McpProjectProvider(
                workspace.Location.Id, workspace.Key, workspace.Location.Name, workspace.Location.Path, McpProviderState.Ready);
            return new McpWorkspaceScope(provider, new AutofacServiceProvider(scope), async () =>
            {
                try
                {
                    await scope.DisposeAsync();
                }
                finally
                {
                    workspace.Exit();
                }
            });
        }
        catch
        {
            workspace.Exit();
            throw;
        }
    }
}
