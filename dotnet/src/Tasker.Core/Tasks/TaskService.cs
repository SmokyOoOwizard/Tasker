using Tasker.Core.Dto;
using Tasker.Core.Fields;
using Tasker.Core.Projects;
using Tasker.Core.Statuses;
using Tasker.Core.Users;

namespace Tasker.Core.Tasks;

/// <param name="StatusId">Статус из набора типа задачи; null — первый статус набора.</param>
/// <param name="SeriesIds">Серии проекта, в которые сразу включить задачу (по номеру в каждой); null или пусто — без серий.</param>
/// <param name="Fields">Значения полей и дополнительные поля; обязательные поля типа и собственные обязательные должны получить значения.
/// Убирать поля (<see cref="TaskFieldChanges.RemoveFields"/>) у новой задачи нечего.</param>
/// <param name="Links">Связи новой задачи с другими задачами проекта. Создание и связи — одна операция: не удалась любая связь — задачи нет.</param>
/// <param name="Description">Описание задачи; null — без описания.</param>
public record CreateTask(string Title, string? Description, Guid TypeId, Guid? StatusId, Guid[]? SeriesIds = null, TaskFieldChanges? Fields = null, NewTaskLink[]? Links = null);

/// <summary>Связь новой задачи: <paramref name="TaskId"/> — другая задача; Outward — «новая —тип→ другая», Inward — «другая —тип→ новая».</summary>
public record NewTaskLink(Guid TypeId, Guid TaskId, Links.LinkDirection Direction = Links.LinkDirection.Outward);

/// <summary>Задача в атомарном пакете с необязательной локальной ссылкой <see cref="Ref"/>.</summary>
/// <remarks>
/// <see cref="CreateTask.Links"/> здесь намеренно не используется: он адресует уже существующие задачи по Guid,
/// изменение которых не входит в prepared batch. Все <see cref="Links"/> указывают только на <see cref="Ref"/>
/// другой задачи этого же пакета.
/// </remarks>
public record CreateBatchTask(string? Ref, CreateTask Task, BatchTaskLink[]? Links = null, string? ExternalId = null);

/// <summary>Связь с другой новой задачей пакета по её локальному <see cref="Ref"/>.</summary>
public record BatchTaskLink(Guid TypeId, string Ref, Links.LinkDirection Direction = Links.LinkDirection.Outward);

/// <summary>
/// Поля null — не меняются. Description: пустая строка — очистить.
/// При смене типа статус должен быть в наборе нового типа — иначе нужно передать и StatusId.
/// Version — версия, которую видел клиент (см. <see cref="Versioning"/>).
/// <para>
/// Fields — правка полей задачи (см. <see cref="TaskFieldChanges"/>). Смена типа: поля прежнего типа, у которых есть значения,
/// остаются дополнительными полями задачи (значение поля, общего у двух типов, сохраняется); обязательные поля нового типа
/// должны получить значения в этой же правке.
/// </para>
/// <para>
/// Обязательные поля проверяются, когда правка меняет содержимое задачи: заголовок, описание, тип или поля. Правка, которая меняет
/// только статус (перенос по доске, смена статуса), их не проверяет: пропущенное обязательное поле не мешает переносу.
/// </para>
/// </summary>
public record UpdateTask(string? Title, string? Description, Guid? TypeId, Guid? StatusId, string? Version, TaskFieldChanges? Fields = null);

public partial class TaskService(
    ITaskStorage tasks,
    ITaskTypeStorage types,
    IStatusSetStorage sets,
    TimeProvider time,
    TaskSeries.ISeriesStorage seriesStorage,
    TaskSeries.IWriteScope writes,
    Locks.EditLockService locks,
    IFieldStorage fields,
    IFieldEnumStorage enums,
    Links.TaskLinkService links,
    IStatusStorage statuses,
    Agents.AgentGuard guard,
    Comments.ITaskCommentStorage? comments = null,
    IUserStorage? users = null,
    ICurrentUser? currentUser = null,
    LocalHuman? human = null,
    IProjectMemberStorage? members = null,
    IProjectStorage? projects = null)
{
    public const int MaxTitleLength = 500;

    public const int MaxNewLinks = 100;

    /// <summary>Верхняя граница одной атомарной загрузки задач.</summary>
    public const int MaxBatchSize = 500;

    /// <summary>
    /// Создаёт подготовленный пакет задач как одну операцию хранилища. В отличие от последовательных
    /// <see cref="Create"/> все номера серий выделяются в одной секции записи, а задачи публикуются
    /// через <see cref="ITaskStorage.AddMany"/> только после проверки всего пакета.
    /// <para>
    /// Связи намеренно пока не поддержаны: связь с уже существующей задачей требует атомарно изменить
    /// и её файл, что не входит в контракт <c>AddMany</c>. Отклоняем такой запрос, а не обещаем
    /// атомарность, которой файловое хранилище не может обеспечить.
    /// </para>
    /// </summary>
    public async Task<TaskItem[]> CreateBatch(Guid projectId, IReadOnlyList<CreateTask> commands, CancellationToken ct = default)
    {
        await guard.Require(projectId, Agents.AgentRight.EditTasks, ct);
        if (commands.Count > MaxBatchSize)
            throw TaskerErrors.Invalid($"Tasks: at most {MaxBatchSize} tasks in a batch");
        if (commands.Any(x => x.Links is { Length: > 0 }))
            throw TaskerErrors.Invalid("Links: batch creation does not support links yet");
        if (commands.Count == 0)
            return [];

        return await CreateBatchCore(projectId, commands, null, ct);
    }

    /// <summary>
    /// Создаёт атомарный пакет, в котором связи разрешены только между его новыми задачами по локальному <c>ref</c>.
    /// Ни один существующий файл задачи не меняется: связи входят в подготовленные <see cref="TaskItem"/> до одного
    /// <see cref="ITaskStorage.AddMany"/>, поэтому Files storage может восстановить весь пакет после сбоя.
    /// </summary>
    public async Task<TaskItem[]> CreateBatch(Guid projectId, IReadOnlyList<CreateBatchTask> commands, CancellationToken ct = default)
    {
        await guard.Require(projectId, Agents.AgentRight.EditTasks, ct);
        if (commands.Count > MaxBatchSize)
            throw TaskerErrors.Invalid($"Tasks: at most {MaxBatchSize} tasks in a batch");
        if (commands.Count == 0)
            return [];

        var refs = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < commands.Count; index++)
        {
            var reference = commands[index].Ref;
            if (reference == null)
                continue;
            if (string.IsNullOrWhiteSpace(reference))
                throw TaskerErrors.Invalid("Ref: cannot be empty");
            if (!refs.TryAdd(reference, index))
                throw TaskerErrors.Invalid($"Ref: duplicate reference: {reference}");
            if (commands[index].Task.Links is { Length: > 0 })
                throw TaskerErrors.Invalid("Task.Links: batch links must use a local ref");
        }

        return await CreateBatchCore(projectId, commands.Select(x => x.Task).ToArray(),
            prepared => ApplyBatchLinks(projectId, commands, refs, prepared, ct), ct);
    }

    private async Task<TaskItem[]> CreateBatchCore(Guid projectId, IReadOnlyList<CreateTask> commands,
        Func<List<TaskItem>, Task<List<VersionedTaskUpdate>>>? applyLinks, CancellationToken ct, bool dryRun = false, IReadOnlyList<string?>? externalIds = null, bool scopeHeld = false)
    {
        if (commands.Any(x => x.Links is { Length: > 0 }))
            throw TaskerErrors.Invalid("Links: batch creation does not support links to existing tasks");

        async Task<TaskItem[]> Prepare()
        {
            var seriesNumbers = new Dictionary<Guid, int>();
            var knownSeries = new HashSet<Guid>();
            var prepared = new List<TaskItem>(commands.Count);
            var createdBy = dryRun ? await PreviewAuthor(ct) : await Author(ct);

            foreach (var (command, commandIndex) in commands.Select((command, index) => (command, index)))
            {
                var title = Validate.Name(command.Title, ErrorField.Title, MaxTitleLength);
                var (type, set) = await GetType(projectId, command.TypeId, ct);
                var statusId = command.StatusId ?? set.StatusIds.FirstOrDefault();
                EnsureStatusInSet(statusId, type, set);

                var ids = Validate.Distinct(command.SeriesIds, "SeriesIds");
                if (command.Fields?.RemoveFields is { Length: > 0 })
                    throw TaskerErrors.Invalid("RemoveFields: a new task has no fields to remove");

                var now = time.GetUtcNow();
                var task = new TaskItem
                {
                    Id = Guid.NewGuid(),
                    ProjectId = projectId,
                    Title = title,
                    ExternalId = externalIds?[commandIndex],
                    Description = Validate.Description(command.Description),
                    TypeId = type.Id,
                    StatusId = statusId,
                    CreatedBy = createdBy,
                    CreatedAt = now,
                    UpdatedAt = now,
                    Version = Versioning.New
                };
                var withFields = task with { Fields = await BuildFields(projectId, task, type, command.Fields, contentChanged: true, ct) };

                var numbers = new List<TaskSeries.TaskSeriesNumber>();
                foreach (var seriesId in ids)
                {
                    if (knownSeries.Add(seriesId) && await seriesStorage.GetById(projectId, seriesId, ct) == null)
                        throw TaskerErrors.Invalid($"SeriesIds: not found in the project: {seriesId}");
                    var next = seriesNumbers.TryGetValue(seriesId, out var current)
                        ? current + 1
                        : await tasks.GetMaxNumber(projectId, seriesId, ct) + 1;
                    seriesNumbers[seriesId] = next;
                    numbers.Add(new TaskSeries.TaskSeriesNumber(seriesId, next));
                }
                prepared.Add(withFields with { SeriesNumbers = numbers });
            }

            var updates = applyLinks != null ? await applyLinks(prepared) : [];

            if (dryRun)
                return prepared.ToArray();
            string[] versions;
            if (updates.Count == 0) versions = await tasks.AddMany(prepared, ct);
            else
            {
                foreach (var update in updates)
                    await locks.EnsureWritable(Locks.LockedEntity.Task, update.Task.Id, Subject(update.Task), ct);
                var result = await tasks.ApplyMixedBatch(prepared, updates, ct);
                if (result == null) throw TaskerErrors.Modified(Subject(updates[0].Task));
                versions = result.Value.Added;
            }
            return prepared.Select((task, index) => task with { Version = versions[index] }).ToArray();
        }
        return scopeHeld ? await Prepare() : await writes.Exclusive(projectId, Prepare, ct);
    }

    private async Task<List<VersionedTaskUpdate>> ApplyBatchLinks(Guid projectId, IReadOnlyList<CreateBatchTask> commands,
        IReadOnlyDictionary<string, int> refs, List<TaskItem> prepared, CancellationToken ct, bool dryRun = false,
        IReadOnlyDictionary<string, TaskItem>? resolved = null, bool linksAlreadyValidated = false)
    {
        if (commands.All(x => x.Links is not { Length: > 0 }))
            return [];

        // Read virtual defaults without writing so malformed local refs/types/graphs leave no link-type files.
        // SQLite still needs the default rows persisted immediately before inserting task_links.
        var types = (await links.LinkTypes(projectId, ct)).ToDictionary(x => x.Id);
        var edges = new List<BatchLinkEdge>();
        var seen = new HashSet<(Guid TypeId, Guid SourceId, Guid TargetId)>();
        var symmetric = new HashSet<(Guid TypeId, Guid FirstId, Guid SecondId)>();

        for (var itemIndex = 0; itemIndex < commands.Count; itemIndex++)
        {
            var requested = commands[itemIndex].Links;
            if (requested == null)
                continue;
            if (!linksAlreadyValidated && requested.Length > MaxNewLinks)
                throw TaskerErrors.Invalid($"Links: at most {MaxNewLinks} links at creation");

            foreach (var link in requested)
            {
                if (string.IsNullOrWhiteSpace(link.Ref))
                    throw TaskerErrors.Invalid("Links: ref cannot be empty");
                var targetId = refs.TryGetValue(link.Ref, out var targetIndex) ? prepared[targetIndex].Id
                    : resolved != null && resolved.TryGetValue(link.Ref, out var existingTarget) ? existingTarget.Id
                    : throw TaskerErrors.Invalid($"Links: ref not found or not yet available: {link.Ref}");
                if (!types.TryGetValue(link.TypeId, out var type))
                    throw TaskerErrors.Invalid($"TypeId: link type not found in the project: {link.TypeId}");

                var sourceId = prepared[itemIndex].Id;
                if (!Enum.IsDefined(link.Direction))
                    throw TaskerErrors.Invalid("Links: invalid direction");
                if (link.Direction == Links.LinkDirection.Inward)
                    (sourceId, targetId) = (targetId, sourceId);
                if (sourceId == targetId)
                    throw TaskerErrors.LinkSelf();
                if (!seen.Add((link.TypeId, sourceId, targetId)))
                    throw TaskerErrors.Invalid("Links: duplicate links");

                if (type.IsSymmetric)
                {
                    var (first, second) = sourceId.CompareTo(targetId) < 0 ? (sourceId, targetId) : (targetId, sourceId);
                    if (!symmetric.Add((type.Id, first, second)))
                        throw TaskerErrors.Invalid("Links: duplicate links");
                }
                edges.Add(new BatchLinkEdge(type, sourceId, targetId));
            }
        }

        var stored = await tasks.GetAll(projectId, new TaskFilter(), ct);
        var allEdges = stored.SelectMany(task => task.Links
            .Where(link => types.ContainsKey(link.TypeId))
            .Select(link => new BatchLinkEdge(types[link.TypeId], task.Id, link.TargetId))).Concat(edges).ToArray();
        EnsureNoBatchCycles(allEdges, edges, prepared.Concat(stored).ToArray());

        // SQLite enforces task_links.type_id as a FK. This is after all validation and remains
        // inside the write scope/transaction; Files follows the existing link-write convention.
        if (!dryRun)
            await links.EnsureDefaults(projectId, ct);
        var updates = new List<VersionedTaskUpdate>();
        foreach (var group in edges.GroupBy(x => x.SourceId))
        {
            var index = prepared.FindIndex(x => x.Id == group.Key);
            var additions = group.Select(x => new Links.TaskLink(x.Type.Id, x.TargetId)).ToArray();
            if (index >= 0)
                prepared[index] = prepared[index] with { Links = additions };
            else
            {
                var original = resolved?.Values.FirstOrDefault(x => x.Id == group.Key)
                    ?? stored.Single(x => x.Id == group.Key);
                var updated = original with { Links = original.Links.Concat(additions).Distinct().ToArray(), UpdatedAt = time.GetUtcNow() };
                if (updated.Links.Count() != original.Links.Count())
                    updates.Add(new(updated, original.Version));
            }
        }
        // Dry runs must enforce the same edit-lock checks as a real write.
        if (dryRun)
            foreach (var update in updates)
                await locks.EnsureWritable(Locks.LockedEntity.Task, update.Task.Id, Subject(update.Task), ct);
        return updates;
    }

    private static void EnsureNoBatchCycles(IReadOnlyList<BatchLinkEdge> all, IReadOnlyList<BatchLinkEdge> added, IReadOnlyList<TaskItem> tasks)
    {
        foreach (var group in added.Where(x => !x.Type.AllowCycles && !x.Type.IsSymmetric).GroupBy(x => x.Type.Id))
            ThrowForNewCycles(group.First().Type.Name, all.Where(x => x.Type.Id == group.Key), group, tasks);
        var hierarchy = added.Where(x => x.Type.Hierarchical && !x.Type.IsSymmetric).ToArray();
        if (hierarchy.Length > 0)
            ThrowForNewCycles("hierarchical links", all.Where(x => x.Type.Hierarchical && !x.Type.IsSymmetric), hierarchy, tasks);
    }

    private static void ThrowForNewCycles(string typeName, IEnumerable<BatchLinkEdge> all, IEnumerable<BatchLinkEdge> added, IReadOnlyList<TaskItem> tasks)
    {
        var graph = all.GroupBy(x => x.SourceId).ToDictionary(x => x.Key, x => x.Select(e => e.TargetId).ToArray());
        var titles = tasks.ToDictionary(x => x.Id, x => x.Title);
        foreach (var edge in added)
        {
            var parent = new Dictionary<Guid, Guid> { [edge.TargetId] = edge.TargetId };
            var queue = new Queue<Guid>();
            queue.Enqueue(edge.TargetId);
            while (queue.TryDequeue(out var current))
            {
                if (!graph.TryGetValue(current, out var targets)) continue;
                foreach (var target in targets)
                {
                    if (!parent.TryAdd(target, current)) continue;
                    if (parent.Count > Links.LinkCycles.MaxVisited)
                        throw TaskerErrors.Invalid($"Cycle check: more than {Links.LinkCycles.MaxVisited} tasks are reachable, cannot verify the link");
                    if (target == edge.SourceId)
                    {
                        var path = new List<Guid> { target };
                        while (path[^1] != edge.TargetId) path.Add(parent[path[^1]]);
                        path.Reverse();
                        path.Insert(0, edge.SourceId);
                        throw TaskerErrors.LinkCycle(typeName, path.Select(x => titles.GetValueOrDefault(x, ShortId.Of(x))).ToArray());
                    }
                    queue.Enqueue(target);
                }
            }
        }
    }

    private sealed record BatchLinkEdge(Links.LinkType Type, Guid SourceId, Guid TargetId);

    public async Task<TaskItem> Create(Guid projectId, CreateTask command, CancellationToken ct = default)
    {
        await guard.Require(projectId, Agents.AgentRight.EditTasks, ct);
        if (command.Links is not { Length: > 0 } newLinks)
            return await CreateCore(projectId, command, ct);

        if (newLinks.Length > MaxNewLinks)
            throw TaskerErrors.Invalid($"Links: at most {MaxNewLinks} links at creation");
        if (newLinks.Distinct().Count() != newLinks.Length)
            throw TaskerErrors.Invalid("Links: duplicate links");

        return await writes.Exclusive(projectId, async () =>
        {
            var created = await CreateCore(projectId, command, ct);
            try
            {
                foreach (var link in newLinks)
                {
                    var added = link.Direction == Links.LinkDirection.Inward
                        ? await links.Add(projectId, link.TaskId, link.TypeId, created.Id, null, ct)
                        : await links.Add(projectId, created.Id, link.TypeId, link.TaskId, null, ct);
                    if (added == null)
                        throw TaskerErrors.Invalid($"Links: task not found in the project: {link.TaskId}");
                }
            }
            catch
            {
                await Rollback(projectId, created.Id);
                throw;
            }

            return await tasks.GetById(projectId, created.Id, ct) ?? created;
        }, ct);
    }

    private async Task Rollback(Guid projectId, Guid id)
    {
        try
        {
            if (await tasks.GetById(projectId, id) is { } current)
            {
                await tasks.Delete(projectId, id, current.Version);
                await locks.Forget(Locks.LockedEntity.Task, id);
                await Links.TaskLinks.RemoveInbound(tasks, time, projectId, id, CancellationToken.None);
            }
        }
        catch
        {
        }
    }

    private async Task<TaskItem> CreateCore(Guid projectId, CreateTask command, CancellationToken ct)
    {
        var title = Validate.Name(command.Title, ErrorField.Title, MaxTitleLength);
        var (type, set) = await GetType(projectId, command.TypeId, ct);

        var statusId = command.StatusId ?? set.StatusIds.FirstOrDefault();
        EnsureStatusInSet(statusId, type, set);

        var seriesIds = Validate.Distinct(command.SeriesIds, "SeriesIds");
        if (command.Fields?.RemoveFields is { Length: > 0 })
            throw TaskerErrors.Invalid("RemoveFields: a new task has no fields to remove");

        var now = time.GetUtcNow();
        var task = new TaskItem
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            Title = title,
            Description = Validate.Description(command.Description),
            TypeId = type.Id,
            StatusId = statusId,
            CreatedBy = await Author(ct),
            CreatedAt = now,
            UpdatedAt = now,
            Version = Versioning.New
        };

        // Поля проверяются и задача записывается в одной атомарной секции: перечисление, на которое ссылается собственное поле,
        // и поле каталога нельзя удалить между проверкой и записью. Так же выбираются номера серий.
        if (seriesIds.Length == 0 && command.Fields == null && !type.Fields.Any(x => x.Required))
            return task with { Version = await tasks.Add(task, ct) };

        return await writes.Exclusive(projectId, async () =>
        {
            var withFields = task with { Fields = await BuildFields(projectId, task, type, command.Fields, contentChanged: true, ct) };

            var numbers = new List<TaskSeries.TaskSeriesNumber>();
            foreach (var seriesId in seriesIds)
            {
                if (await seriesStorage.GetById(projectId, seriesId, ct) == null)
                    throw TaskerErrors.Invalid($"SeriesIds: not found in the project: {seriesId}");
                numbers.Add(new TaskSeries.TaskSeriesNumber(seriesId, await tasks.GetMaxNumber(projectId, seriesId, ct) + 1));
            }

            var withNumbers = withFields with { SeriesNumbers = numbers };
            return withNumbers with { Version = await tasks.Add(withNumbers, ct) };
        }, ct);
    }

    /// <returns>null — задачи нет.</returns>
    public async Task<TaskItem?> Update(Guid projectId, Guid id, UpdateTask command, CancellationToken ct = default)
    {
        await guard.Require(projectId, Agents.AgentRight.EditTasks, ct);
        var task = await tasks.GetById(projectId, id, ct);
        if (task == null)
            return null;
        await locks.EnsureWritable(Locks.LockedEntity.Task, task.Id, Subject(task), ct);
        var expected = Versioning.Check(task.Version, command.Version, Subject(task));

        var (type, set) = await GetType(projectId, command.TypeId ?? task.TypeId, ct);
        var statusId = command.StatusId ?? task.StatusId;
        EnsureStatusInSet(statusId, type, set);

        var updated = task with
        {
            Title = command.Title == null ? task.Title : Validate.Name(command.Title, ErrorField.Title, MaxTitleLength),
            Description = command.Description == null ? task.Description : Validate.Description(command.Description),
            TypeId = type.Id,
            StatusId = statusId,
            UpdatedAt = time.GetUtcNow()
        };

        // Правка только статуса (перенос по доске, смена статуса) содержимого не меняет и обязательные поля не проверяет.
        var contentChanged = command.Title != null || command.Description != null || command.Fields != null || type.Id != task.TypeId;

        async Task<TaskItem> Write()
        {
            var withFields = contentChanged
                ? updated with { Fields = await BuildFields(projectId, task, type, command.Fields, contentChanged, ct) }
                : updated;

            var version = await tasks.Update(withFields, expected, ct) ?? throw Versioning.Modified(Subject(task));
            return withFields with { Version = version };
        }

        // Правка полей — в атомарной секции записи (см. Create).
        return command.Fields != null ? await writes.Exclusive(projectId, Write, ct) : await Write();
    }

    /// <summary>
    /// Поля задачи после правки: применённая правка, значения проверены по типам, обязательные поля заполнены (если правка меняет содержимое).
    /// Каталог и перечисления читаются, только если они нужны: правка заголовка задачи без полей их не трогает.
    /// </summary>
    private async Task<IReadOnlyList<TaskField>> BuildFields(
        Guid projectId, TaskItem task, TaskType type, TaskFieldChanges? changes, bool contentChanged, CancellationToken ct)
    {
        var needsRequiredCheck = contentChanged && (type.Fields.Any(x => x.Required) || task.Fields.Any(x => x.Own is { Required: true }));
        if (changes == null && !needsRequiredCheck)
            return TaskFieldRules.Normalize(task.Fields, type);

        var catalog = (await fields.GetAll(projectId, ct)).ToDictionary(x => x.Id);
        var enumerations = changes == null ? new Dictionary<Guid, FieldEnum>() : (await enums.GetAll(projectId, ct)).ToDictionary(x => x.Id);
        var needsPeople = catalog.Values.Any(x => x.Type == FieldType.Person)
            || task.Fields.Any(x => x.Own?.Type == FieldType.Person)
            || changes?.NewOwnFields?.Any(x => x.Type == FieldType.Person) == true;
        var people = needsPeople ? await People(projectId, ct) : null;

        var entries = TaskFieldRules.Normalize(
            TaskFieldRules.Apply(task.Fields, type, catalog, enumerations, changes, people is null ? null : people.Resolve), type);

        if (contentChanged)
        {
            var missing = TaskFieldRules.MissingRequired(entries, type, catalog);
            if (missing.Length > 0)
                throw TaskerErrors.RequiredFields(missing);
        }
        return entries;
    }

    /// <summary>
    /// Поля задачи с определениями: поля её типа, затем дополнительные и собственные. Поля, которых нет в каталоге
    /// (удалены в другой ветке), пропускаются.
    /// </summary>
    /// <returns>null — задачи нет.</returns>
    public Task<TaskFieldView[]?> GetFields(Guid projectId, Guid taskId, CancellationToken ct = default) =>
        writes.Read(projectId, () => GetFieldsCore(projectId, taskId, ct), ct);

    private async Task<TaskFieldView[]?> GetFieldsCore(Guid projectId, Guid taskId, CancellationToken ct)
    {
        var task = await tasks.GetById(projectId, taskId, ct);
        return task == null ? null : await GetFields(projectId, task, ct);
    }

    /// <summary>То же для уже прочитанной задачи (например, из списка).</summary>
    public async Task<TaskFieldView[]> GetFields(Guid projectId, TaskItem task, CancellationToken ct = default)
    {
        var type = await types.GetById(projectId, task.TypeId, ct)
            ?? throw TaskerErrors.EntityNotFound($"Task type {task.TypeId} of task {task.Id} not found (the project may have been deleted)");
        if (type.Fields.Count == 0 && task.Fields.Count == 0)
            return [];

        var catalog = (await fields.GetAll(projectId, ct)).ToDictionary(x => x.Id);
        var enumerations = (await enums.GetAll(projectId, ct)).ToDictionary(x => x.Id);
        var resolved = TaskFieldRules.Resolve(task.Fields, type, catalog);
        var people = resolved.Any(x => x.Type == FieldType.Person) ? await People(projectId, ct) : null;
        var userNames = people?.Users.ToDictionary(x => x.Id, x => x.Username);

        return resolved
            .Select(x => new TaskFieldView(
                x.Id, x.Name, x.Type, x.Multiple, x.EnumId, x.Required, x.Source, x.Values,
                FieldValues.Texts(x.Type, x.EnumId is { } enumId ? enumerations.GetValueOrDefault(enumId) : null, x.Values, userNames)))
            .ToArray();
    }

    /// <summary>
    /// Условия по полям из текста клиента (имя поля — без учёта регистра; оно стоит до первого из знаков <c>= ! &lt; &gt; :</c>, которых
    /// в именах нет). После имени:
    /// <list type="bullet">
    /// <item><c>=</c>, <c>!=</c> — равенство и «ни одно значение не равно» (подходят и задачи без значения), для всех типов; значение — как при записи
    /// (у enum — id или название);</item>
    /// <item><c>&gt;</c>, <c>&gt;=</c>, <c>&lt;</c>, <c>&lt;=</c> — только int, float и date;</item>
    /// <item><c>:set</c>, <c>:unset</c> — у поля есть значение или нет (поле, не подключённое к задаче, значения не имеет); <c>:attached</c>, <c>:detached</c> —
    /// поле подключено к задаче (у поля каталога: входит в её тип или добавлено ей; у собственного поля: оно есть у задачи) или нет.</item>
    /// </list>
    /// Значение разбирается после знака целиком, поэтому <c>Note=x:y</c> — значение «x:y». Условия объединяются по И.
    /// <para>
    /// Имя ищется среди полей каталога и среди собственных полей задач (<see cref="OwnField"/>). Есть поле каталога — значение разбирается по его типу, и
    /// условию подходят также собственные поля с этим именем и <b>тем же типом</b> (с другим типом — пропускаются). Поля каталога нет — смотрятся собственные
    /// поля задач проекта с этим именем: при одном типе значение разбирается по нему, при нескольких — ошибка со списком типов (указать тип в условии
    /// пока нельзя). Поля каталога с недопустимым нынешним правилом именем (созданные раньше) находятся по имени, если в нём нет знаков <c>= ! &lt; &gt; :</c>.
    /// </para>
    /// </summary>
    /// <returns>null — условий нет.</returns>
    /// <exception cref="TaskerValidationException">Нет знака или слова после имени, нет такого поля, у собственных полей несколько типов, оператор не подходит типу поля, значение не подходит типу.</exception>
    public async Task<FieldCondition[]?> ParseFieldFilters(Guid projectId, IEnumerable<string>? expressions, CancellationToken ct = default)
    {
        var list = expressions?.ToArray();
        if (list is not { Length: > 0 })
            return null;

        var catalog = await fields.GetAll(projectId, ct);
        TaskType[]? taskTypes = null;
        var result = new List<FieldCondition>();
        foreach (var expression in list)
        {
            var at = expression.IndexOfAny(OperatorChars);
            if (at <= 0)
                throw TaskerErrors.Invalid(
                    $"Field filter '{expression}': expected 'Name=value' (also !=, >, >=, <, <=) or 'Name:set|unset|attached|detached'");
            var name = expression[..at].Trim();
            var target = await ResolveFilterField(projectId, expression, name, catalog, ct);

            if (expression[at] == ':')
            {
                var word = expression[(at + 1)..].Trim();
                var presence = word.ToLowerInvariant() switch
                {
                    "set" => FieldOperator.Set,
                    "unset" => FieldOperator.Unset,
                    "attached" => FieldOperator.Attached,
                    "detached" => FieldOperator.Detached,
                    _ => throw TaskerErrors.Invalid($"Field filter '{expression}': unknown ':{word}' (use :set, :unset, :attached or :detached)")
                };
                Guid[]? typeIds = null;
                if (presence is FieldOperator.Attached or FieldOperator.Detached && target.FieldId is { } fieldId)
                {
                    taskTypes ??= await types.GetAll(projectId, ct);
                    typeIds = taskTypes.Where(x => x.Fields.Any(f => f.FieldId == fieldId)).Select(x => x.Id).ToArray();
                }
                result.Add(new FieldCondition(target.Name, target.Type, presence, FieldId: target.FieldId, TypeIds: typeIds));
                continue;
            }

            result.Add(await ParseComparison(projectId, expression, target, at, ct));
        }
        return result.ToArray();
    }

    /// <summary>Поле условия: имя, тип, по которому разбирается значение, перечисление и поле каталога (если оно есть).</summary>
    private record FilterField(string Name, FieldType Type, Guid? EnumId, Guid? FieldId);

    private async Task<FilterField> ResolveFilterField(
        Guid projectId, string expression, string name, IReadOnlyCollection<FieldDefinition> catalog, CancellationToken ct)
    {
        if (catalog.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) is { } field)
            return new FilterField(field.Name, field.Type, field.EnumId, field.Id);

        var kinds = await tasks.GetOwnFieldKinds(projectId, FieldNames.Key(name), ct);
        return kinds.Length switch
        {
            0 => throw TaskerErrors.Invalid(
                $"Field filter '{expression}': no field '{name}' in the project's catalog and no task has an own field with this name"),
            1 => new FilterField(name, kinds[0].Type, kinds[0].EnumId, null),
            _ => throw TaskerErrors.Invalid(
                $"Field filter '{expression}': tasks have own fields '{name}' of several types ({string.Join(", ", await KindNames(projectId, kinds, ct))}) " +
                "and the catalog has no such field, so the value cannot be read")
        };
    }

    private async Task<string[]> KindNames(Guid projectId, OwnFieldKind[] kinds, CancellationToken ct)
    {
        var enumerations = kinds.Any(x => x.EnumId != null) ? await enums.GetAll(projectId, ct) : [];
        return kinds
            .Select(x => x.EnumId is { } id && enumerations.FirstOrDefault(e => e.Id == id) is { } e
                ? $"enum '{e.Name}'"
                : x.Type.ToString().ToLowerInvariant())
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static readonly char[] OperatorChars = ['=', '!', '<', '>', ':'];

    // Двузнаковые раньше однозначных: «>=» не должно читаться как «>» со значением «=…».
    private static readonly (string Text, FieldOperator Operator)[] Operators =
    [
        ("!=", FieldOperator.NotEqual), (">=", FieldOperator.GreaterOrEqual), ("<=", FieldOperator.LessOrEqual),
        ("=", FieldOperator.Equal), (">", FieldOperator.Greater), ("<", FieldOperator.Less)
    ];

    private async Task<FieldCondition> ParseComparison(Guid projectId, string expression, FilterField field, int at, CancellationToken ct)
    {
        var (text, op) = Operators.FirstOrDefault(x => string.CompareOrdinal(expression, at, x.Text, 0, x.Text.Length) == 0);
        if (text == null)
            throw TaskerErrors.Invalid($"Field filter '{expression}': expected one of = != > >= < <= after the name '{field.Name}'");

        var ordered = op is FieldOperator.Greater or FieldOperator.GreaterOrEqual or FieldOperator.Less or FieldOperator.LessOrEqual;
        if (ordered && field.Type is not (FieldType.Int or FieldType.Float or FieldType.Date))
            throw TaskerErrors.Invalid(
                $"Field filter '{expression}': '{text}' does not apply to field '{field.Name}' of type {field.Type.ToString().ToLowerInvariant()} " +
                "(only int, float and date can be compared; use = or !=)");

        FieldEnum? enumeration = null;
        if (field.EnumId is { } enumId)
            enumeration = await enums.GetById(projectId, enumId, ct);
        var people = field.Type == FieldType.Person ? await People(projectId, ct) : null;
        var value = FieldValues.Normalize(field.Name, field.Type, false, enumeration, [expression[(at + text.Length)..]], people is null ? null : people.Resolve)[0];
        double? number = ordered && field.Type is (FieldType.Int or FieldType.Float) ? FieldNumbers.Parse(value) : null;
        return new FieldCondition(field.Name, field.Type, op, value, number, field.FieldId);
    }

    /// <summary>
    /// Страница задач проекта по фильтру и условиям по полям (см. <see cref="ParseFieldFilters"/>) — для списков клиентам.
    /// <paramref name="descriptionLength"/>: -1 — полное описание, 0 — без описания, N — первые N символов (см. <see cref="DescriptionPreview"/>).
    /// <paramref name="sort"/> — порядок текстом клиента (<see cref="ParseSort"/>: <c>status,-updated,Estimate</c>); null или пусто — по умолчанию (по времени создания).
    /// Порядок не меняет ни отбор, ни <c>TotalCount</c>.
    /// </summary>
    public Task<ListDto<TaskListItem>> List(
        Guid projectId, TaskFilter? filter, IEnumerable<string>? fieldFilters, Page page, int descriptionLength = DescriptionPreview.Full,
        CancellationToken ct = default, string? sort = null, string? query = null) =>
        writes.Read(projectId, () => ListCore(projectId, filter, fieldFilters, page, descriptionLength, ct, sort, query), ct);

    /// <summary>
    /// Собственные поля, реально записанные у задач проекта (имя, тип, enum и multiple).
    /// Нужны UI, чтобы предлагать их в field-фильтре без обхода задач в клиенте.
    /// </summary>
    public async Task<OwnField[]> GetOwnFields(Guid projectId, CancellationToken ct = default)
    {
        return (await tasks.GetOwnFields(projectId, ct))
            .GroupBy(field => (FieldNames.Key(field.Name), field.Type, field.EnumId))
            .Select(group =>
            {
                var first = group.First();
                return first with
                {
                    Required = group.Any(field => field.Required),
                    Multiple = group.Any(field => field.Multiple),
                };
            })
            .OrderBy(field => field.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(field => field.Type)
            .ToArray();
    }

    private async Task<ListDto<TaskListItem>> ListCore(
        Guid projectId, TaskFilter? filter, IEnumerable<string>? fieldFilters, Page page, int descriptionLength,
        CancellationToken ct, string? sort, string? query)
    {
        DescriptionPreview.Check(descriptionLength);
        filter = await ListFilter(projectId, filter, fieldFilters, sort, query, ct);
        var found = await tasks.GetRange(projectId, filter, page, ct);
        return new ListDto<TaskListItem>
        {
            TotalCount = found.TotalCount, Offset = found.Offset, Limit = found.Limit,
            Data = await Preview(projectId, found.Data, descriptionLength, ct)
        };
    }

    /// <summary>Фильтр списка клиента: заданный фильтр, условия по полям (<see cref="ParseFieldFilters"/>) и порядок (<see cref="ParseSort"/>) вместе.</summary>
    private async Task<TaskFilter?> ListFilter(Guid projectId, TaskFilter? filter, IEnumerable<string>? fieldFilters, string? sort, string? query, CancellationToken ct)
    {
        var conditions = await ParseFieldFilters(projectId, fieldFilters, ct);
        var parsed = await ParseQuery(projectId, query, ct);
        var keys = parsed?.Sort ?? await ParseSort(projectId, sort, ct);
        if (conditions == null && keys == null && parsed == null && filter?.SearchContains == null)
            return filter;

        var combined = new TaskFilter
        {
            Ids = filter?.Ids,
            TypeIds = filter?.TypeIds, StatusIds = filter?.StatusIds, SeriesIds = filter?.SeriesIds, TitleContains = filter?.TitleContains,
            SearchContains = filter?.SearchContains,
            LinkTypeIds = filter?.LinkTypeIds, FieldIds = filter?.FieldIds, EnumIds = filter?.EnumIds,
            // Условия, уже заданные фильтром (например, условия колонки доски), и условия клиента — вместе, по И.
            FieldValues = conditions == null ? filter?.FieldValues : [.. filter?.FieldValues ?? [], .. conditions],
            Sort = keys ?? filter?.Sort,
            Predicate = Combine(filter?.Predicate, parsed?.Predicate)
        };
        if (combined.SearchContains is not { } search)
            return combined;

        var seriesPrefixes = (await seriesStorage.GetAll(projectId, ct)).ToDictionary(x => x.Id, x => x.Prefix);
        var typeNames = (await types.GetAll(projectId, ct)).ToDictionary(x => x.Id, x => x.Name);
        var fieldDefinitions = (await fields.GetAll(projectId, ct)).ToDictionary(x => x.Id);
        var enumerations = (await enums.GetAll(projectId, ct)).ToDictionary(x => x.Id);
        var prefilter = new TaskSearchPrefilter(
            search,
            typeNames
                .Where(pair => TaskSortNames.Fold(pair.Value).Contains(search, StringComparison.Ordinal))
                .Select(pair => pair.Key)
                .ToArray(),
            fieldDefinitions.Values
                .Where(field => TaskSortNames.Fold(field.Name).Contains(search, StringComparison.Ordinal))
                .Select(field => field.Id)
                .ToArray(),
            enumerations.Values
                .SelectMany(value => value.Values)
                .Where(value => TaskSortNames.Fold(value.Name).Contains(search, StringComparison.Ordinal))
                .Select(value => value.Id.ToString("D"))
                .Distinct(StringComparer.Ordinal)
                .ToArray());
        // Хранилище сначала сужает выборку своим индексом/SQL до кандидатов; точное совпадение
        // (Unicode, ссылки, подписи enum, имена собственных полей) проверяется только по ним.
        var candidates = await tasks.GetAll(
            projectId,
            combined.WithoutSearch().WithSearchPrefilter(prefilter),
            ct);
        if (candidates.Length == 0)
            return combined.WithSearchMatches([]);

        var matchedIds = candidates
            .Where(task => TaskFilter.MatchesSearch(
                task,
                search,
                seriesPrefixes,
                typeNames,
                fieldDefinitions,
                enumerations))
            .Select(task => task.Id)
            .ToArray();
        return combined.WithSearchMatches(matchedIds);
    }

    /// <summary>
    /// Список задач деревом: эпик (задача с дочерними по иерархическим связям, <see cref="Links.LinkType.Hierarchical"/>) и под ним его дочерние задачи, и так вглубь
    /// (<see cref="TaskHierarchy"/>). Правила:
    /// <list type="bullet">
    /// <item>Фильтры (тип, статус, серия, поля) действуют на каждую задачу отдельно. Дочерняя задача, подошедшая под фильтр, при неподходящем эпике
    /// идёт на верхнем уровне как обычная; у задачи с несколькими родителями — под каждым подошедшим, на верхний уровень — только если не подошёл ни один.</item>
    /// <item>Задача с несколькими родителями показывается под каждым (<see cref="TaskTreeItem.Repeated"/>); <see cref="TaskTreeList.TotalCount"/> считает уникальные задачи.</item>
    /// <item><paramref name="page"/> — страница верхнего уровня: поддеревья показываются целиком и не разрываются между страницами.</item>
    /// <item>Порядок (<paramref name="sort"/>, как в <see cref="List"/>) — и на верхнем уровне, и среди дочерних каждого родителя.</item>
    /// </list>
    /// Загрузка: id найденных задач в порядке списка (одним запросом), иерархические связи проекта (id, одним запросом на тип) и затем только показанные задачи;
    /// все задачи проекта в память не читаются. Нет иерархических связей — это обычная страница <see cref="List"/> (все строки на верхнем уровне).
    /// </summary>
    public Task<TaskTreeList> ListTree(
        Guid projectId, TaskFilter? filter, IEnumerable<string>? fieldFilters, Page page, int descriptionLength = DescriptionPreview.Full,
        CancellationToken ct = default, string? sort = null, Guid? parentId = null, int levels = TaskHierarchy.MaxDepth, string? query = null) =>
        writes.Read(projectId, () => ListTreeCore(projectId, filter, fieldFilters, page, descriptionLength, ct, sort, parentId, levels, query), ct);

    private async Task<TaskTreeList> ListTreeCore(
        Guid projectId, TaskFilter? filter, IEnumerable<string>? fieldFilters, Page page, int descriptionLength,
        CancellationToken ct, string? sort, Guid? parentId, int levels, string? query)
    {
        DescriptionPreview.Check(descriptionLength);
        filter = await ListFilter(projectId, filter, fieldFilters, sort, query, ct);
        var hierarchy = await LoadHierarchy(projectId, ct);

        if (hierarchy.IsEmpty && parentId == null)
        {
            var flat = await tasks.GetRange(projectId, filter, page, ct);
            return new TaskTreeList
            {
                TotalCount = flat.TotalCount, TopLevelCount = flat.TotalCount, Offset = flat.Offset, Limit = flat.Limit,
                Data = (await Preview(projectId, flat.Data, descriptionLength, hierarchy, ct)).Select(x => new TaskTreeItem(x, 0, false)).ToArray()
            };
        }

        var ordered = await tasks.GetIds(projectId, filter, ct);
        var position = new Dictionary<Guid, int>(ordered.Length);
        for (var i = 0; i < ordered.Length; i++)
            position[ordered[i]] = i;
        var level = parentId is { } parent ? hierarchy.ChildrenOf(parent, position) : hierarchy.TopLevel(ordered);

        var rows = hierarchy.Rows(level.Skip(page.Offset).Take(page.Limit), position, levels, parentId);
        var loaded = new Dictionary<Guid, TaskItem>();
        foreach (var chunk in rows.Select(x => x.Id).Distinct().Chunk(500))
        {
            foreach (var task in await tasks.GetAll(projectId, new TaskFilter { Ids = chunk }, ct))
                loaded[task.Id] = task;
        }

        var items = (await Preview(projectId, loaded.Values, descriptionLength, hierarchy, ct)).ToDictionary(x => x.Id);
        return new TaskTreeList
        {
            TotalCount = ordered.Length, TopLevelCount = level.Count, Offset = page.Offset, Limit = page.Limit,
            // Задачу, удалённую между запросами, пропускаем вместе с её строкой.
            Data = rows.Where(x => items.ContainsKey(x.Id))
                .Select(x => new TaskTreeItem(items[x.Id], x.Depth, x.Repeated, hierarchy.ShownChildCount(x.Id, position))).ToArray()
        };
    }

    public const int MaxAncestorRequest = 1000;
    public const int MaxAncestors = 2000;

    public Task<TaskRef[]> Ancestors(Guid projectId, IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        writes.Read(projectId, () => AncestorsCore(projectId, ids, ct), ct);

    private async Task<TaskRef[]> AncestorsCore(Guid projectId, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count > MaxAncestorRequest)
            throw TaskerErrors.Invalid($"ids: at most {MaxAncestorRequest}");
        var hierarchy = await LoadHierarchy(projectId, ct);
        var found = hierarchy.AncestorsOf(ids, MaxAncestors);
        var result = new List<TaskRef>(found.Count);
        foreach (var chunk in found.Chunk(500))
            foreach (var task in await tasks.GetAll(projectId, new TaskFilter { Ids = chunk }, ct))
                result.Add(new TaskRef(task.Id, task.Title, task.SeriesNumbers, hierarchy.ParentsOf(task.Id)));
        return [.. result];
    }

    /// <summary>Иерархические связи проекта: пусто, если иерархических типов нет или связей по ним ещё нет.</summary>
    private async Task<TaskHierarchy> LoadHierarchy(Guid projectId, CancellationToken ct)
    {
        var edges = new List<Links.LinkEdge>();
        foreach (var typeId in await links.HierarchicalTypeIds(projectId, ct))
            edges.AddRange(await tasks.GetLinkEdges(projectId, typeId, ct));
        return edges.Count == 0 ? TaskHierarchy.Empty : new TaskHierarchy(edges);
    }

    /// <summary>
    /// Задачи в виде записей списка (см. <see cref="TaskListItem"/>): описание усечено до <paramref name="descriptionLength"/>
    /// (-1 — полное, 0 — без), плюс число связей — исходящие и входящие и иерархия (<see cref="TaskListItem.ParentIds"/>, <see cref="TaskListItem.ChildCount"/>).
    /// Входящие связи и иерархия считаются запросами на весь список, а не на задачу.
    /// Единственное место усечения: списки MCP, REST и консоли идут через него.
    /// </summary>
    public Task<TaskListItem[]> Preview(Guid projectId, IReadOnlyCollection<TaskItem> items, int descriptionLength, CancellationToken ct = default) =>
        writes.Read(projectId, () => PreviewCore(projectId, items, descriptionLength, ct), ct);

    private async Task<TaskListItem[]> PreviewCore(Guid projectId, IReadOnlyCollection<TaskItem> items, int descriptionLength, CancellationToken ct)
    {
        DescriptionPreview.Check(descriptionLength);
        var hierarchy = await LoadHierarchy(projectId, ct);
        return await Preview(projectId, items, descriptionLength, hierarchy, ct);
    }

    private async Task<TaskListItem[]> Preview(
        Guid projectId, IReadOnlyCollection<TaskItem> items, int descriptionLength, TaskHierarchy hierarchy, CancellationToken ct)
    {
        var inbound = await tasks.CountLinkedTo(projectId, items.Select(x => x.Id).ToArray(), ct);
        return items
            .Select(x => new TaskListItem(x, descriptionLength, x.Links.Count + inbound.GetValueOrDefault(x.Id), hierarchy.ParentsOf(x.Id), hierarchy.ChildCount(x.Id)))
            .ToArray();
    }

    /// <summary>Задача с видом её полей (см. <see cref="TaskDetails"/>).</summary>
    public async Task<TaskDetails> Describe(Guid projectId, TaskItem task, CancellationToken ct = default)
    {
        var fieldViews = await GetFields(projectId, task, ct);
        var all = await links.GetLinks(projectId, task, ct);
        return new TaskDetails(task, fieldViews, all.Take(Links.TaskLinkService.MaxViewed).ToArray(), all.Length);
    }

    /// <returns>null — задачи нет.</returns>
    public Task<TaskDetails?> Describe(Guid projectId, Guid taskId, CancellationToken ct = default) =>
        writes.Read<TaskDetails?>(projectId, async () =>
            await tasks.GetById(projectId, taskId, ct) is { } task ? await Describe(projectId, task, ct) : null, ct);

    /// <summary>На задачи ничего не ссылается, поэтому удаление без проверок ссылок.</summary>
    /// <returns>false — задачи нет.</returns>
    public async Task<bool> Delete(Guid projectId, Guid id, string? version, CancellationToken ct = default)
    {
        await guard.Require(projectId, Agents.AgentRight.DeleteTasks, ct);
        var task = await tasks.GetById(projectId, id, ct);
        if (task == null)
            return false;
        await locks.EnsureWritable(Locks.LockedEntity.Task, task.Id, Subject(task), ct);
        var expected = Versioning.Check(task.Version, version, Subject(task));

        if (!await tasks.Delete(projectId, id, expected, ct))
            throw Versioning.Modified(Subject(task));
        await locks.Forget(Locks.LockedEntity.Task, task.Id, ct);
        await Links.TaskLinks.RemoveInbound(tasks, time, projectId, task.Id, ct);
        if (comments != null)
            await comments.DeleteByTask(projectId, task.Id, ct);
        return true;
    }

    private static ErrorSubject Subject(TaskItem task) => ErrorSubject.Task(task.Title);

    /// <summary>
    /// Автор новой задачи — текущий пользователь. В консоли и десктопе его claim ещё может отсутствовать
    /// (пользователь области создаётся при первом изменении), тогда его создаёт <see cref="LocalHuman.Ensure"/>.
    /// Нет пользователей вовсе (например, голый сервис в тестах) — автора не записываем.
    /// </summary>
    private async Task<Guid?> Author(CancellationToken ct)
    {
        if (currentUser?.Id is { } id)
            return id;
        return users != null && human != null ? await human.Ensure(users, ct) : null;
    }

    /// <summary>Автор для dry-run: тот же, что записала бы настоящая правка, но без создания пользователя области.</summary>
    private async Task<Guid?> PreviewAuthor(CancellationToken ct)
    {
        if (currentUser?.Id is { } id)
            return id;
        return users != null && human != null ? await human.Find(users, ct) : null;
    }

    private async Task<PersonDirectory?> People(Guid projectId, CancellationToken ct) =>
        await PersonDirectory.Load(users, members, projectId, ct);

    /// <summary>
    /// Убирает пользователя из всех значений полей типа <see cref="FieldType.Person"/>: при удалении пользователя
    /// (<paramref name="projectId"/> null — во всех проектах) или исключении из проекта. Значения полей типа без
    /// оставшихся значений убираются из задачи, как при обычной правке. Автор (<see cref="TaskItem.CreatedBy"/>)
    /// не меняется — это история. Возвращает число изменённых задач.
    /// </summary>
    public async Task<int> ClearPersonValues(Guid userId, Guid? projectId = null, CancellationToken ct = default)
    {
        var targets = new List<Guid>();
        if (projectId is { } single)
            targets.Add(single);
        else if (projects != null)
        {
            for (var offset = 0;;)
            {
                var page = await projects.GetRange(null, new Page(offset, Page.MaxLimit), ct);
                targets.AddRange(page.Data.Select(x => x.Id));
                offset += page.Data.Length;
                if (page.Data.Length == 0 || offset >= page.TotalCount)
                    break;
            }
        }

        var value = userId.ToString("D");
        var cleared = 0;
        foreach (var target in targets)
        {
            var catalog = (await fields.GetAll(target, ct)).ToDictionary(x => x.Id);
            var taskTypes = (await types.GetAll(target, ct)).ToDictionary(x => x.Id);
            foreach (var task in await tasks.GetAll(target, new TaskFilter(), ct))
            {
                if (!task.Fields.Any(x => x.Values.Contains(value, StringComparer.Ordinal) && IsPersonField(x, catalog)))
                    continue;
                var updated = await TaskSeries.TaskRewrites.Modify(
                    tasks, time, task, x => WithoutPersonValue(x, catalog, taskTypes, value), 3, ct);
                if (updated != null)
                    cleared++;
            }
        }
        return cleared;
    }

    private static bool IsPersonField(TaskField field, IReadOnlyDictionary<Guid, FieldDefinition> catalog) =>
        field.Own?.Type == FieldType.Person
        || (field.Own == null && catalog.TryGetValue(field.FieldId, out var definition) && definition.Type == FieldType.Person);

    private static TaskItem? WithoutPersonValue(
        TaskItem task, IReadOnlyDictionary<Guid, FieldDefinition> catalog, IReadOnlyDictionary<Guid, TaskType> taskTypes, string userId)
    {
        var changed = false;
        var entries = new List<TaskField>();
        foreach (var entry in task.Fields)
        {
            if (!entry.Values.Contains(userId, StringComparer.Ordinal) || !IsPersonField(entry, catalog))
            {
                entries.Add(entry);
                continue;
            }

            var values = entry.Values.Where(x => !string.Equals(x, userId, StringComparison.Ordinal)).ToArray();
            changed = true;
            // Поле типа без значений в задаче не записывается (см. TaskFieldRules.Normalize); дополнительное и собственное остаются.
            var isTypeField = entry.Own == null && taskTypes.TryGetValue(task.TypeId, out var type)
                && type.Fields.Any(x => x.FieldId == entry.FieldId);
            if (values.Length == 0 && isTypeField)
                continue;
            entries.Add(entry with { Values = values });
        }
        return changed ? task with { Fields = entries } : null;
    }

    private async Task<(TaskType Type, StatusSet Set)> GetType(Guid projectId, Guid typeId, CancellationToken ct)
    {
        var type = await types.GetById(projectId, typeId, ct)
            ?? throw TaskerErrors.Invalid($"TypeId: not found in the project: {typeId}");

        // Набор типа всегда в том же проекте — это проверяется при создании и изменении типа.
        var set = await sets.GetById(projectId, type.StatusSetId, ct)
            ?? throw TaskerErrors.EntityNotFound($"Status set {type.StatusSetId} of task type {type.Id} not found (the project may have been deleted)");

        return (type, set);
    }

    private static void EnsureStatusInSet(Guid statusId, TaskType type, StatusSet set)
    {
        if (!set.StatusIds.Contains(statusId))
            throw TaskerErrors.Invalid($"StatusId: status {statusId} is not in the status set of task type '{type.Name}'");
    }

    // ---- серии и номера ----

    /// <summary>
    /// Включает задачу в серию: она получает следующий номер (максимум серии + 1) под <see cref="TaskSeries.IWriteScope"/>.
    /// Уже в этой серии — возвращает задачу как есть.
    /// </summary>
    /// <returns>null — нет задачи или серии.</returns>
    public Task<TaskItem?> AddToSeries(Guid projectId, Guid taskId, Guid seriesId, string? version, CancellationToken ct = default) =>
        writes.Exclusive<TaskItem?>(projectId, async () =>
        {
            await guard.Require(projectId, Agents.AgentRight.EditTasks, ct);
            var task = await tasks.GetById(projectId, taskId, ct);
            if (task == null || await seriesStorage.GetById(projectId, seriesId, ct) == null)
                return null;
            await locks.EnsureWritable(Locks.LockedEntity.Task, task.Id, Subject(task), ct);
            var expected = Versioning.Check(task.Version, version, Subject(task));

            if (task.SeriesNumbers.Any(x => x.SeriesId == seriesId))
                return task;

            var number = await tasks.GetMaxNumber(projectId, seriesId, ct) + 1;
            return await Save(task, [.. task.SeriesNumbers, new TaskSeries.TaskSeriesNumber(seriesId, number)], expected, ct);
        }, ct);

    /// <summary>Убирает задачу из серии (её номер освобождается). Не в серии — возвращает задачу как есть.</summary>
    /// <returns>null — задачи нет.</returns>
    public Task<TaskItem?> RemoveFromSeries(Guid projectId, Guid taskId, Guid seriesId, string? version, CancellationToken ct = default) =>
        writes.Exclusive<TaskItem?>(projectId, async () =>
        {
            await guard.Require(projectId, Agents.AgentRight.EditTasks, ct);
            var task = await tasks.GetById(projectId, taskId, ct);
            if (task == null)
                return null;
            await locks.EnsureWritable(Locks.LockedEntity.Task, task.Id, Subject(task), ct);
            var expected = Versioning.Check(task.Version, version, Subject(task));

            if (task.SeriesNumbers.All(x => x.SeriesId != seriesId))
                return task;

            return await Save(task, task.SeriesNumbers.Where(x => x.SeriesId != seriesId).ToArray(), expected, ct);
        }, ct);

    /// <summary>
    /// Убирает из серии задачу с этим номером. Несколько задач с таким номером (дубликат) — ошибка со списком их id.
    /// </summary>
    /// <returns>null — в серии нет задачи с таким номером.</returns>
    public Task<TaskItem?> RemoveFromSeriesByNumber(Guid projectId, Guid seriesId, int number, CancellationToken ct = default) =>
        writes.Exclusive<TaskItem?>(projectId, async () =>
        {
            await guard.Require(projectId, Agents.AgentRight.EditTasks, ct);
            var found = await tasks.FindByNumber(projectId, seriesId, number, ct);
            if (found.Length == 0)
                return null;
            if (found.Length > 1)
                throw TaskerErrors.Invalid(
                    $"Several tasks have number {number} in the series: {string.Join(", ", found.Select(x => x.Id))}; remove by task id instead");

            var task = found[0];
            await locks.EnsureWritable(Locks.LockedEntity.Task, task.Id, Subject(task), ct);
            return await Save(task, task.SeriesNumbers.Where(x => x.SeriesId != seriesId).ToArray(), task.Version, ct);
        }, ct);

    /// <summary>
    /// Меняет номер задачи в серии: <paramref name="to"/> — этот номер (он должен быть свободен), null — следующий свободный (максимум + 1).
    /// </summary>
    /// <returns>null — нет задачи, серии или задача не в серии.</returns>
    /// <exception cref="TaskerConflictException"><paramref name="to"/> меньше 1 или уже занят другой задачей.</exception>
    public Task<TaskItem?> Renumber(Guid projectId, Guid taskId, Guid seriesId, int? to, string? version, CancellationToken ct = default) =>
        writes.Exclusive<TaskItem?>(projectId, async () =>
        {
            await guard.Require(projectId, Agents.AgentRight.ManageSeries, ct);
            var task = await tasks.GetById(projectId, taskId, ct);
            if (task == null || await seriesStorage.GetById(projectId, seriesId, ct) == null)
                return null;
            await locks.EnsureWritable(Locks.LockedEntity.Task, task.Id, Subject(task), ct);
            var expected = Versioning.Check(task.Version, version, Subject(task));

            var current = task.SeriesNumbers.FirstOrDefault(x => x.SeriesId == seriesId);
            if (current == null)
                return null;

            int number;
            if (to == null)
                number = await tasks.GetMaxNumber(projectId, seriesId, ct) + 1;
            else
            {
                number = to.Value;
                if (number < 1)
                    throw TaskerErrors.TaskNumberInvalid(number);
                if ((await tasks.FindByNumber(projectId, seriesId, number, ct)).Any(x => x.Id != taskId))
                    throw TaskerErrors.TaskNumberTaken(number);
                if (number == current.Number)
                    return task;
            }

            var numbers = task.SeriesNumbers.Select(x => x.SeriesId == seriesId ? x with { Number = number } : x).ToArray();
            return await Save(task, numbers, expected, ct);
        }, ct);

    /// <summary>Задачи по ссылке: Guid — одна или ни одной; «ПРЕФИКС-номер» — все с этим номером (дубликат — несколько). Нет серии с таким префиксом — пусто.</summary>
    /// <param name="allowIdPrefix">
    /// Принимать и короткий id — первые 8 и более шестнадцатеричных символов Guid (<see cref="ShortId"/>): одна задача или ни одной.
    /// REST этого не разрешает, консоль и MCP — да.
    /// </param>
    /// <exception cref="TaskerValidationException">
    /// Ссылка не похожа ни на Guid, ни на «ПРЕФИКС-номер»; префикс id подходит нескольким задачам (в сообщении — их полные id).
    /// </exception>
    public Task<TaskItem[]> Resolve(Guid projectId, string reference, CancellationToken ct = default, bool allowIdPrefix = false) =>
        writes.Read(projectId, () => ResolveCore(projectId, reference, ct, allowIdPrefix), ct);

    private async Task<TaskItem[]> ResolveCore(Guid projectId, string reference, CancellationToken ct, bool allowIdPrefix)
    {
        var parsed = TaskSeries.TaskReference.Parse(reference, allowIdPrefix);
        if (parsed.Id is { } id)
            return await tasks.GetById(projectId, id, ct) is { } task ? [task] : [];
        if (parsed.IdKey is { } key)
            return await FindByIdPrefix(projectId, key, ct);

        // Серий с одним префиксом должно быть не больше одной; если после слияния их несколько — ищем во всех.
        var found = new Dictionary<Guid, TaskItem>();
        foreach (var series in (await seriesStorage.GetAll(projectId, ct)).Where(x => x.Prefix == parsed.Prefix))
        foreach (var task in await tasks.FindByNumber(projectId, series.Id, parsed.Number!.Value, ct))
            found[task.Id] = task;

        return found.Values.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToArray();
    }

    /// <summary>
    /// Id задачи из текста клиента: полный Guid (задача не проверяется — это дело вызывающего) или префикс id (<see cref="ShortId"/>), который
    /// подходит ровно одной задаче проекта.
    /// </summary>
    /// <returns>null — задачи с таким префиксом нет.</returns>
    /// <exception cref="TaskerValidationException">Текст не id и не префикс id; префикс подходит нескольким задачам.</exception>
    public async Task<Guid?> ResolveId(Guid projectId, string id, CancellationToken ct = default)
    {
        var parsed = TaskSeries.TaskReference.TryParse(id, allowIdPrefix: true);
        if (parsed?.Id is { } guid)
            return guid;
        if (parsed?.IdKey is not { } key)
            throw TaskerErrors.Invalid($"'{id}' is not a task id: give the full id or its first {ShortId.Length}+ hex characters");

        var found = await FindByIdPrefix(projectId, key, ct);
        return found.Length == 0 ? null : found[0].Id;
    }

    private async Task<TaskItem[]> FindByIdPrefix(Guid projectId, string key, CancellationToken ct)
    {
        var found = await tasks.FindByIdPrefix(projectId, key, ct);
        return found.Length > 1
            ? throw TaskerErrors.Invalid(
                $"Several tasks start with '{key.Replace("-", "")}', use a longer prefix or the full id: {string.Join(", ", found.Select(x => x.Id))}")
            : found;
    }

    private async Task<TaskItem> Save(TaskItem task, IReadOnlyList<TaskSeries.TaskSeriesNumber> numbers, string expected, CancellationToken ct)
    {
        var updated = task with { SeriesNumbers = numbers, UpdatedAt = time.GetUtcNow() };
        var version = await tasks.Update(updated, expected, ct) ?? throw Versioning.Modified(Subject(task));
        return updated with { Version = version };
    }
}
