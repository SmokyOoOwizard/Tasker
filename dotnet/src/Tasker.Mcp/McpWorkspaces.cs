namespace Tasker.Mcp;

public enum McpWorkspaceStatus
{
    /// <summary>Открывается: первая сверка индекса ещё идёт.</summary>
    Opening,
    Open,
    /// <summary>Не открылась (папку удалили, диск не подключён…): причина — <see cref="McpWorkspace.Error"/>.</summary>
    Failed
}

/// <summary>Рабочая область, разрешённая агентам.</summary>
/// <param name="Name">Имя, которым агент выбирает область (аргумент <c>workspace</c>): имя папки, у одинаковых — с суффиксом (<c>Tasker-2</c>).</param>
/// <param name="Path">Канонический путь папки.</param>
/// <param name="Projects">Сколько проектов в области; заполняет <c>list_workspaces</c>, у неоткрытой области его нет.</param>
public sealed record McpWorkspace(string Name, string Path, McpWorkspaceStatus Status, int? Projects = null, string? Error = null);

/// <summary>Готовность провайдера проектов (рабочей области) для локального MCP — как <c>state</c> в <c>/api/project-catalog</c>.</summary>
public enum McpProviderState
{
    /// <summary>Область открыта: проекты доступны.</summary>
    Ready,
    /// <summary>Область из настроек ещё открывается.</summary>
    Opening,
    /// <summary>Область не открылась (или её файлы не читаются): причина — <see cref="McpProjectProvider.Error"/>.</summary>
    Error
}

/// <summary>
/// Провайдер проектов, доступный локальному MCP: рабочая область (папка) со своими проектами и пользователями.
/// <see cref="Id"/> — тот же стабильный id, что <c>providerId</c> у проекта в <c>/api/project-catalog</c>,
/// <see cref="Key"/> — тот же ключ, что в адресе <c>/w/{key}</c> и в прежнем аргументе <c>workspace</c>.
/// </summary>
/// <param name="Id">Хэш канонического пути; не меняется, пока область открывается или не открылась.</param>
/// <param name="Key">Ключ области; null, пока область не открыта.</param>
/// <param name="Name">Имя папки для показа (не уникально).</param>
/// <param name="Path">Канонический путь папки.</param>
/// <param name="State"><c>ready</c>, <c>opening</c> или <c>error</c>.</param>
/// <param name="ProjectCount">Сколько проектов у открытого провайдера; заполняет <c>list_project_providers</c>.</param>
/// <param name="Error">Причина <see cref="McpProviderState.Error"/>.</param>
public sealed record McpProjectProvider(
    string Id,
    string? Key,
    string Name,
    string Path,
    McpProviderState State,
    int? ProjectCount = null,
    string? Error = null);

/// <summary>
/// Провайдер, в контейнере которого выполняется текущий вызов MCP (локальный режим). Регистрируется в области
/// при её открытии, поэтому инструмент видит, какой провайдер выбрал фильтр аргументов.
/// </summary>
public interface IMcpProviderContext
{
    McpProjectProvider Provider { get; }
}

public sealed record McpProviderContext(McpProjectProvider Provider) : IMcpProviderContext;

/// <summary>
/// Открытая область на время одного вызова инструмента: контейнер, из которого берутся сервисы вызова. Освободить после вызова.
/// </summary>
public sealed class McpWorkspaceScope(McpProjectProvider provider, IServiceProvider services, Func<ValueTask> release) : IAsyncDisposable
{
    public McpProjectProvider Provider { get; } = provider;

    /// <summary>Ключ области (имя из адреса); для неоткрытой — её имя.</summary>
    public string Name => Provider.Key ?? Provider.Name;

    /// <summary>Сервисы области: хранилища именно этой папки.</summary>
    public IServiceProvider Services { get; } = services;

    public ValueTask DisposeAsync() => release();
}

/// <summary>
/// Провайдеры проектов, которые MCP разрешает агентам: у демона — список из настроек (<c>tasker mcp workspace add</c>),
/// у десктопа — открытые вкладки. Других областей агент открыть не может: ни по имени, ни по пути.
/// Сервер (одна область, вход по токену) этого не использует — там аргументов <c>workspace</c> и <c>provider</c> нет.
/// </summary>
public interface IMcpWorkspaces
{
    /// <summary>Все разрешённые области в прежнем виде (<c>list_workspaces</c>), в том числе ещё не открытые, — по имени.</summary>
    IReadOnlyList<McpWorkspace> List();

    /// <summary>Те же области как провайдеры проектов: id, ключ, имя, путь и состояние (<c>list_project_providers</c>).</summary>
    IReadOnlyList<McpProjectProvider> Providers();

    /// <summary>
    /// Открытая разрешённая область по имени (без учёта регистра) или каноническому пути.
    /// null — такой области нет среди разрешённых либо она не открыта: для агента это одно и то же.
    /// </summary>
    McpWorkspaceScope? Enter(string nameOrPath);
}
