namespace Tasker.Core.Tasks;

/// <summary>Atomic отклоняет весь пакет при ошибке; Continue сохраняет допустимые строки.</summary>
public enum BatchMode { Atomic, Continue }
public enum BatchItemStatus { Created, Existing, Validated, Error, NotCreated }
public record BatchItemResult(int Index, string? Ref, string? ExternalId, BatchItemStatus Status, TaskItem? Task = null, string? Error = null);
public record BatchResult(BatchItemResult[] Items);

public partial class TaskService
{
    /// <summary>
    /// Создание с отчётом. ExternalId сравнивается ordinal в рамках проекта; существующая задача
    /// возвращается без изменений. Повторяющиеся ключи в запросе запрещены. Dry-run ничего не записывает;
    /// выданные им id и номера предварительны. Существующая задача может участвовать в новых связях.
    /// Continue обрабатывает связанные новые строки как атомарные компоненты, включая ссылки вперёд.
    /// Ошибка любой строки или графа отклоняет весь её компонент; независимые компоненты продолжаются.
    /// </summary>
    public async Task<BatchResult> ImportBatch(Guid projectId, IReadOnlyList<CreateBatchTask> commands,
        BatchMode mode = BatchMode.Atomic, bool dryRun = false, CancellationToken ct = default)
    {
        await guard.Require(projectId, Agents.AgentRight.EditTasks, ct);
        if (commands.Count > MaxBatchSize)
            throw TaskerErrors.Invalid($"Tasks: at most {MaxBatchSize} tasks in a batch");
        if (!Enum.IsDefined(mode)) throw TaskerErrors.Invalid("Mode: invalid batch mode");
        return await writes.Exclusive(projectId, async () =>
        {
            // A broken task may already own an externalId. Treating it as absent would turn
            // a retry into a duplicate; refuse the import until the workspace is readable.
            if (commands.Any(x => x.ExternalId != null) && await tasks.CountUnreadable(projectId, ct) > 0)
                throw TaskerErrors.Invalid("ExternalId: cannot ensure idempotency while task files are unreadable; repair the workspace first");
            var results = new BatchItemResult?[commands.Count];
            var external = new HashSet<string>(StringComparer.Ordinal);
            var refs = new HashSet<string>(StringComparer.Ordinal);
            var existing = (await tasks.GetAll(projectId, new TaskFilter(), ct))
                .Where(x => x.ExternalId != null).GroupBy(x => x.ExternalId!, StringComparer.Ordinal)
                .ToDictionary(x => x.Key, x => x.ToArray(), StringComparer.Ordinal);
            var pending = new List<int>();
            for (var i = 0; i < commands.Count; i++)
            {
                var c = commands[i];
                string? error = null;
                if (c.ExternalId != null && (string.IsNullOrWhiteSpace(c.ExternalId) || c.ExternalId.Length > 500)) error = "ExternalId: expected 1–500 non-blank characters";
                else if (c.ExternalId != null && !external.Add(c.ExternalId)) error = "ExternalId: duplicate in batch";
                else if (c.Ref != null && (string.IsNullOrWhiteSpace(c.Ref) || !refs.Add(c.Ref))) error = "Ref: empty or duplicate";
                else if (c.ExternalId != null && existing.TryGetValue(c.ExternalId, out var matches))
                {
                    if (matches.Length != 1) error = "ExternalId: multiple existing tasks";
                    else results[i] = new(i, c.Ref, c.ExternalId, BatchItemStatus.Existing, matches[0]);
                }
                if (error != null) results[i] = new(i, c.Ref, c.ExternalId, BatchItemStatus.Error, Error: error);
                else if (results[i] == null) pending.Add(i);
            }

            // A retry is a no-op only when explicitly requested links are already present.
            // Never claim success for a link whose target is new or whose stored edge differs.
            if (commands.Select((c, i) => (c, i)).Any(x => results[x.i]?.Status == BatchItemStatus.Existing && x.c.Links is { Length: > 0 }))
            {
                var resolvedRefs = commands.Select((c, i) => (c.Ref, Result: results[i]))
                    .Where(x => x.Ref != null && x.Result?.Status == BatchItemStatus.Existing)
                    .ToDictionary(x => x.Ref!, x => x.Result!.Task!, StringComparer.Ordinal);
                var linkTypes = (await links.LinkTypes(projectId, ct)).ToDictionary(x => x.Id);
                for (var i = 0; i < commands.Count; i++)
                {
                    if (results[i]?.Status != BatchItemStatus.Existing || commands[i].Links is not { Length: > 0 } requested)
                        continue;
                    var source = results[i]!.Task!;
                    if (requested.Length > MaxNewLinks || requested.Distinct().Count() != requested.Length)
                    {
                        results[i] = new(i, commands[i].Ref, commands[i].ExternalId, BatchItemStatus.Error,
                            Error: "Links: too many or duplicate links");
                        continue;
                    }
                    foreach (var link in requested)
                    {
                        // New targets are prepared with their component below.
                        if (!string.IsNullOrWhiteSpace(link.Ref) && commands.Select((c, j) => (c, j))
                            .Any(x => x.c.Ref == link.Ref && results[x.j] == null))
                            continue;
                        var valid = !string.IsNullOrWhiteSpace(link.Ref) && Enum.IsDefined(link.Direction)
                            && resolvedRefs.TryGetValue(link.Ref, out var target)
                            && linkTypes.TryGetValue(link.TypeId, out var type)
                            && target.Id != source.Id
                            && (link.Direction == Links.LinkDirection.Outward
                                ? source.Links.Contains(new Links.TaskLink(link.TypeId, target.Id)) || (type.IsSymmetric && target.Links.Contains(new Links.TaskLink(link.TypeId, source.Id)))
                                : target.Links.Contains(new Links.TaskLink(link.TypeId, source.Id)) || (type.IsSymmetric && source.Links.Contains(new Links.TaskLink(link.TypeId, target.Id))));
                        if (valid) continue;
                        results[i] = new(i, commands[i].Ref, commands[i].ExternalId, BatchItemStatus.Error,
                            Error: "Links: existing task does not already have the requested link to an existing ref");
                        break;
                    }
                }
            }
            // A failed existing declaration must also reject each new target in its component.
            for (var i = 0; i < commands.Count; i++)
                if (results[i]?.Status == BatchItemStatus.Error)
                    foreach (var link in commands[i].Links ?? [])
                        for (var j = 0; j < commands.Count; j++)
                            if (link.Ref != null && commands[j].Ref == link.Ref && results[j] == null)
                                results[j] = new(j, commands[j].Ref, commands[j].ExternalId, BatchItemStatus.Error,
                                    Error: $"Component not created: row {i} failed: {results[i]!.Error}");
            if (mode == BatchMode.Atomic && results.Any(x => x?.Status == BatchItemStatus.Error))
                return Finish();

            // Translate links declared on existing rows into the equivalent reverse declaration
            // on their new target, so all writes go through mixed-batch version/lock checks.
            (CreateBatchTask[] Batch, Dictionary<string, TaskItem> Resolved) BuildBatch(List<int> indices)
            {
                var batch = indices.Select(i => commands[i]).ToArray();
                var resolved = commands.Select((c, i) => (c.Ref, Result: results[i]))
                    .Where(x => x.Ref != null && x.Result?.Status == BatchItemStatus.Existing)
                    .ToDictionary(x => x.Ref!, x => x.Result!.Task!, StringComparer.Ordinal);
                var targets = indices.Select((i, j) => (commands[i].Ref, j)).Where(x => x.Ref != null)
                    .ToDictionary(x => x.Ref!, x => x.j, StringComparer.Ordinal);
                for (var i = 0; i < commands.Count; i++)
                {
                    if (results[i]?.Status != BatchItemStatus.Existing) continue;
                    foreach (var link in commands[i].Links ?? [])
                    {
                        if (link.Ref == null || !targets.TryGetValue(link.Ref, out var target)) continue;
                        if (!Enum.IsDefined(link.Direction)) throw TaskerErrors.Invalid("Links: invalid direction");
                        var key = $"\0existing-{Guid.NewGuid():N}";
                        while (targets.ContainsKey(key) || resolved.ContainsKey(key)) key += "_";
                        resolved[key] = results[i]!.Task!;
                        var reverse = link with { Ref = key, Direction = link.Direction == Links.LinkDirection.Outward
                            ? Links.LinkDirection.Inward : Links.LinkDirection.Outward };
                        batch[target] = batch[target] with { Links = [.. batch[target].Links ?? [], reverse] };
                    }
                }
                return (batch, resolved);
            }

            if (mode == BatchMode.Continue)
            {
                // Weakly connected new rows must be prepared together: either direction of a
                // link can place the stored edge on either endpoint. This also validates cycles
                // over the complete component before its single AddMany.
                var byRef = commands.Select((c, i) => (c.Ref, Index: i))
                    .Where(x => !string.IsNullOrWhiteSpace(x.Ref))
                    .GroupBy(x => x.Ref!, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First().Index, StringComparer.Ordinal);
                var newRows = Enumerable.Range(0, commands.Count)
                    .Where(i => results[i]?.Status != BatchItemStatus.Existing).ToHashSet();
                var neighbours = newRows.ToDictionary(i => i, _ => new HashSet<int>());
                foreach (var i in newRows)
                    foreach (var link in commands[i].Links ?? [])
                        if (link.Ref != null && byRef.TryGetValue(link.Ref, out var target) && newRows.Contains(target))
                        {
                            neighbours[i].Add(target);
                            neighbours[target].Add(i);
                        }
                // Components touching the same existing task must share one snapshot/write,
                // including dry-run; otherwise later components can overwrite earlier edges.
                var touching = new Dictionary<int, List<int>>();
                foreach (var i in newRows)
                    foreach (var link in commands[i].Links ?? [])
                        if (link.Ref != null && byRef.TryGetValue(link.Ref, out var target)
                            && results[target]?.Status == BatchItemStatus.Existing)
                        {
                            if (!touching.TryGetValue(target, out var rows)) touching[target] = rows = [];
                            rows.Add(i);
                        }
                for (var i = 0; i < commands.Count; i++)
                    if (results[i]?.Status == BatchItemStatus.Existing)
                        foreach (var link in commands[i].Links ?? [])
                            if (link.Ref != null && byRef.TryGetValue(link.Ref, out var target) && newRows.Contains(target))
                            {
                                if (!touching.TryGetValue(i, out var rows)) touching[i] = rows = [];
                                rows.Add(target);
                            }
                foreach (var rows in touching.Values)
                    foreach (var i in rows.Skip(1))
                    {
                        neighbours[rows[0]].Add(i);
                        neighbours[i].Add(rows[0]);
                    }
                void FailExistingSources(IEnumerable<int> component, string error)
                {
                    var refsInComponent = component.Select(i => commands[i].Ref).Where(x => x != null).ToHashSet(StringComparer.Ordinal);
                    for (var i = 0; i < commands.Count; i++)
                        if (results[i]?.Status == BatchItemStatus.Existing && (commands[i].Links ?? []).Any(x => refsInComponent.Contains(x.Ref)))
                            results[i] = new(i, commands[i].Ref, commands[i].ExternalId, BatchItemStatus.Error, Error: error);
                }
                var visited = new HashSet<int>();
                foreach (var first in pending)
                {
                    if (!visited.Add(first)) continue;
                    var component = new List<int>();
                    var queue = new Queue<int>();
                    queue.Enqueue(first);
                    while (queue.TryDequeue(out var i))
                    {
                        component.Add(i);
                        foreach (var n in neighbours[i]) if (visited.Add(n)) queue.Enqueue(n);
                    }
                    component.Sort();
                    try
                    {
                        var failed = component.FirstOrDefault(i => results[i]?.Status == BatchItemStatus.Error, -1);
                        if (failed >= 0)
                        {
                            FailExistingSources(component, $"Component not created: row {failed} failed: {results[failed]!.Error}");
                            foreach (var i in component.Where(i => results[i] == null))
                                results[i] = new(i, commands[i].Ref, commands[i].ExternalId, BatchItemStatus.Error,
                                    Error: $"Component not created: row {failed} failed: {results[failed]!.Error}");
                            continue;
                        }
                        var (batch, resolved) = BuildBatch(component);
                        var map = batch.Select((c, i) => (c.Ref, i)).Where(x => x.Ref != null)
                            .ToDictionary(x => x.Ref!, x => x.i, StringComparer.Ordinal);
                        var made = await CreateBatchCore(projectId, batch.Select(x => x.Task).ToArray(),
                            p => ApplyBatchLinks(projectId, batch, map, p, ct, dryRun, resolved),
                            ct, dryRun, batch.Select(x => x.ExternalId).ToArray(), true);
                        for (var j = 0; j < component.Count; j++)
                        {
                            var i = component[j];
                            results[i] = new(i, commands[i].Ref, commands[i].ExternalId,
                                dryRun ? BatchItemStatus.Validated : BatchItemStatus.Created, made[j]);
                        }
                    }
                    catch (TaskerException e)
                    {
                        FailExistingSources(component, $"Component not created: {e.Message}");
                        foreach (var i in component)
                            results[i] = new(i, commands[i].Ref, commands[i].ExternalId, BatchItemStatus.Error,
                                Error: $"Component not created: {e.Message}");
                    }
                }
            }
            else if (pending.Count > 0)
            {
                try
                {
                    var (batch, resolved) = BuildBatch(pending);
                    var map = batch.Select((c, i) => (c.Ref, i)).Where(x => x.Ref != null).ToDictionary(x => x.Ref!, x => x.i, StringComparer.Ordinal);
                    var made = await CreateBatchCore(projectId, batch.Select(x => x.Task).ToArray(),
                        p => ApplyBatchLinks(projectId, batch, map, p, ct, dryRun, resolved), ct, dryRun, batch.Select(x => x.ExternalId).ToArray(), true);
                    for (var j = 0; j < pending.Count; j++)
                    {
                        var i = pending[j];
                        results[i] = new(i, commands[i].Ref, commands[i].ExternalId, dryRun ? BatchItemStatus.Validated : BatchItemStatus.Created, made[j]);
                    }
                }
                catch (TaskerException e)
                {
                    // Whole-graph validation cannot always attribute an error to one row.
                    for (var i = 0; i < commands.Count; i++)
                        if (results[i]?.Status == BatchItemStatus.Existing && (commands[i].Links ?? []).Any(x => pending.Any(j => commands[j].Ref == x.Ref)))
                            results[i] = new(i, commands[i].Ref, commands[i].ExternalId, BatchItemStatus.Error, Error: e.Message);
                    foreach (var i in pending) results[i] = new(i, commands[i].Ref, commands[i].ExternalId, BatchItemStatus.Error, Error: e.Message);
                }
            }
            if (!dryRun)
                for (var i = 0; i < results.Length; i++)
                    if (results[i]?.Status == BatchItemStatus.Existing && results[i]!.Task is { } old)
                    {
                        var current = await tasks.GetById(projectId, old.Id, ct);
                        if (current != null) results[i] = results[i]! with { Task = current };
                    }
            return Finish();

            BatchResult Finish() => new(results.Select((r, i) => r ?? new BatchItemResult(i, commands[i].Ref, commands[i].ExternalId, BatchItemStatus.NotCreated)).ToArray());
        }, ct);
    }
}
