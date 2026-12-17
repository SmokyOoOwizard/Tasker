using Tasker.Core.Dto;

namespace Tasker.Core.Workspace;

/// <summary>
/// Файл в .tasker, который не удалось прочитать (пока его не исправят, сущности нет в списках), или вторая папка проекта (её файлы в
/// списках, но папки нужно слить: <c>tasker cleanup</c>).
/// </summary>
/// <param name="Path">Путь относительно .tasker, через «/».</param>
/// <param name="Error">Что не так: конфликт слияния git, ошибка YAML, id не совпадает с именем файла, вторая папка проекта.</param>
public record WorkspaceProblem(string Path, string Error);

/// <summary>Файл, который изменился в индексе.</summary>
/// <param name="Path">Путь относительно .tasker, через «/»; пустой — вся папка.</param>
/// <param name="Id">
/// Id сущности — из содержимого файла, а не из его имени (файл называется по названию сущности). У удалённого файла — тот, что был
/// в индексе; null — файл не читается или это не файл сущности (папка, весь .tasker).
/// </param>
/// <param name="ProjectId">
/// Проект файла: папка проекта называется по его названию (<c>projects/&lt;название&gt;-&lt;id8&gt;</c>), и по пути id проекта не узнать.
/// null — файл не в проекте (пользователь, весь .tasker) или проект уже не узнать (папку удалили).
/// </param>
public record WorkspaceFileChange(string Path, Guid? Id, Guid? ProjectId = null);

/// <summary>
/// Индекс рабочей папки — только в файловом режиме (в БД индекс не нужен, сервис не зарегистрирован).
/// Файлы — источник правды, индекс — пересобираемый кэш для списков, как Library в Unity.
/// </summary>
public interface IWorkspaceIndex
{
    Task<ListDto<WorkspaceProblem>> GetProblems(Page page, CancellationToken ct = default);

    /// <summary>Сверяет индекс со всеми файлами — страховка на случай пропущенных событий файловой системы.</summary>
    Task Rescan(CancellationToken ct = default);

    /// <summary>
    /// Полная сверка, которая отпускает блокировку индекса между пакетами файлов. Предназначена для фоновой
    /// страховочной сверки демона: большой workspace не должен надолго задерживать другой процесс.
    /// </summary>
    Task RescanInBatches(CancellationToken ct = default);

    /// <summary>
    /// Файлы, которые изменились в индексе (добавлены, изменены, удалены) — после того, как изменение
    /// записано: списки уже его видят. Пути относительно .tasker, через «/», и id сущностей (<see cref="WorkspaceFileChange"/>).
    /// Вызывается не в UI-потоке.
    /// </summary>
    event Action<IReadOnlyList<WorkspaceFileChange>>? Changed;
}

/// <summary>Состояние очереди наблюдателя за файлами открытой рабочей области.</summary>
public interface IWorkspaceWatchStatus
{
    /// <summary>Сколько событий файловой системы ещё не передано в индекс.</summary>
    int PendingEvents { get; }

    /// <summary>Очередь watcher-а изменилась; подписчик может обновить свой статус.</summary>
    event Action? PendingEventsChanged;
}
