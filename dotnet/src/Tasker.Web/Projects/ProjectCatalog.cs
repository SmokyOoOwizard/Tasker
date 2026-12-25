using System.Text.Json.Serialization;
using Autofac;
using Tasker.Core.Dto;
using Tasker.Core.Projects;
using Tasker.Storage.Files.Workspaces;
using Tasker.Web.Workspaces;

namespace Tasker.Web.Projects;

/// <summary>Откуда берутся проекты: локальная папка (рабочая область демона) или сервер.</summary>
public enum ProjectProviderKind
{
    [JsonStringEnumMemberName("local-folder")]
    LocalFolder,
    Server,
}

/// <summary>
/// Готовность провайдера. <see cref="Opening"/> и <see cref="Error"/> бывают только у локальной папки:
/// их знает демон (область из настроек ещё открывается или не открылась).
/// </summary>
public enum ProjectProviderState
{
    Ready,
    Opening,
    Error,
}

/// <summary>
/// Провайдер проектов в <c>GET /api/project-catalog</c>.
/// <para>
/// В локальном режиме <see cref="Id"/> — <see cref="WorkspaceLocation.Id"/> (хэш канонического пути):
/// он не меняется, пока папка открывается или не открылась. <see cref="Key"/> — ключ рабочей области
/// (часть адреса <c>/w/{key}</c>); null, пока область не открыта. <see cref="BasePath"/> — готовый префикс
/// существующих REST/GraphQL этой области (с экранированным ключом), пустой, пока область не открыта.
/// У сервера один провайдер: <c>id=server</c>, <c>basePath=""</c>, <c>path=null</c>.
/// </para>
/// </summary>
public sealed record ProjectCatalogProvider(
    string Id,
    string Name,
    ProjectProviderKind Kind,
    string? Path,
    string[] PathSegments,
    string BasePath,
    ProjectProviderState State,
    string? Error,
    string? Key);

/// <summary>Проект в каталоге: поля проекта и провайдер, в котором он найден.</summary>
public sealed record ProjectCatalogProject(Guid Id, string Name, DateTimeOffset CreatedAt, string Version, string ProviderId);

/// <summary>Ответ <c>GET /api/project-catalog</c>: все провайдеры и все доступные проекты.</summary>
public sealed record ProjectCatalogResponse(ProjectCatalogProvider[] Providers, ProjectCatalogProject[] Projects);

/// <summary>Провайдер из настроек хоста, который ещё не открыт (opening) или не открылся (error).</summary>
public sealed record PendingProjectProvider(string Path, ProjectProviderState State, string? Error);

/// <summary>
/// Провайдеры, которых ещё нет в <see cref="WorkspaceRegistry"/>, но которые знает хост:
/// демон публикует области из настроек, которые открываются или не открылись.
/// </summary>
public interface IProjectCatalogPendingProviders
{
    IReadOnlyList<PendingProjectProvider> Get();
}

/// <summary>
/// Сборка каталога проектов. Локально обходит все открытые рабочие области (не только область из
/// <c>/w/{key}</c> адреса запроса), сервер берёт проекты из <see cref="ProjectService"/> — с доступом
/// по участию текущего пользователя.
/// </summary>
public static class ProjectCatalog
{
    public const string ServerProviderId = "server";
    public const string ServerProviderName = "Server";

    public static async Task<ProjectCatalogResponse> ForServer(ProjectService projects, CancellationToken ct = default)
    {
        var all = await ReadAll(projects.GetRange, ct);
        var provider = new ProjectCatalogProvider(
            ServerProviderId, ServerProviderName, ProjectProviderKind.Server, null, [], "",
            ProjectProviderState.Ready, null, null);

        return new ProjectCatalogResponse(
            [provider],
            all.Select(x => new ProjectCatalogProject(x.Id, x.Name, x.CreatedAt, x.Version, ServerProviderId)).ToArray());
    }

    public static async Task<ProjectCatalogResponse> ForLocal(
        WorkspaceRegistry registry, IProjectCatalogPendingProviders? pending = null, CancellationToken ct = default)
    {
        var providers = new List<ProjectCatalogProvider>();
        var projects = new List<ProjectCatalogProject>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        var workspaces = registry.EnterOpenedForReading();
        try
        {
            foreach (var workspace in workspaces)
            {
                var location = workspace.Location;
                seen.Add(location.Id);
                var provider = new ProjectCatalogProvider(
                    location.Id, location.Name, ProjectProviderKind.LocalFolder, location.Path,
                    PathSegments(location.Path), BasePath(workspace.Key), ProjectProviderState.Ready, null, workspace.Key);

                try
                {
                    var storage = workspace.Scope.Resolve<IProjectStorage>();
                    var all = await ReadAll((page, token) => storage.GetRange(null, page, token), ct);
                    projects.AddRange(all.Select(x => new ProjectCatalogProject(
                        x.Id, x.Name, x.CreatedAt, x.Version, provider.Id)));
                }
                catch (Exception e) when (!(e is OperationCanceledException && ct.IsCancellationRequested))
                {
                    // Одна недоступная область не должна убирать остальных из каталога.
                    provider = provider with { State = ProjectProviderState.Error, Error = e.Message, BasePath = "" };
                }

                providers.Add(provider);
            }
        }
        finally
        {
            // Вход был взят в реестре: область не закроется, пока не отпустим.
            foreach (var workspace in workspaces)
                workspace.Exit();
        }

        if (pending != null)
        {
            foreach (var item in pending.Get())
            {
                try
                {
                    var location = WorkspaceLocation.Files(item.Path);
                    if (!seen.Add(location.Id))
                        continue; // открытую область реестр уже назвал (её состояние важнее)

                    providers.Add(new ProjectCatalogProvider(
                        location.Id, location.Name, ProjectProviderKind.LocalFolder, location.Path,
                        PathSegments(location.Path), "", item.State, item.Error, null));
                }
                catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException
                                              or UnauthorizedAccessException)
                {
                    // Путь сломан — пропускаем именно этого провайдера, каталог остаётся доступен.
                }
            }
        }

        return new ProjectCatalogResponse(
            providers.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id, StringComparer.Ordinal).ToArray(),
            projects.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.ProviderId, StringComparer.Ordinal).ThenBy(x => x.Id).ToArray());
    }

    private static async Task<List<Project>> ReadAll(
        Func<Page, CancellationToken, Task<ListDto<Project>>> read, CancellationToken ct)
    {
        var all = new List<Project>();
        var offset = 0;
        while (true)
        {
            var page = await read(new Page(offset, Page.MaxLimit), ct);
            all.AddRange(page.Data);
            offset += page.Data.Length;
            if (page.Data.Length == 0 || offset >= page.TotalCount)
                return all;
        }
    }

    /// <summary>Путь, закодированный в адресе <c>/w/{key}</c>, — именно его подставляют клиенты в старые API.</summary>
    private static string BasePath(string key) => $"/w/{Uri.EscapeDataString(key)}";

    /// <summary>Полный путь по частям: без корневого «/»; на Windows первый сегмент — диск.</summary>
    internal static string[] PathSegments(string path)
    {
        var root = System.IO.Path.GetPathRoot(path) ?? "";
        var rest = path[root.Length..];
        var parts = rest.Split(
            [System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);

        if (OperatingSystem.IsWindows() && root.Length > 0)
        {
            var disk = root.TrimEnd('\\', '/');
            if (disk.Length > 0)
                return [disk, .. parts];
        }

        return parts;
    }
}
