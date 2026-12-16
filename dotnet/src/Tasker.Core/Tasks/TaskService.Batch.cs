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
    /// выданные им id и номера предварительны. Существующие задачи не изменяются.
    /// Continue разрешает ссылки на существующие задачи и ранее созданные строки; прямые ссылки на новые строки запрещены.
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
            if (mode == BatchMode.Atomic && results.Any(x => x?.Status == BatchItemStatus.Error))
                return Finish();

            if (mode == BatchMode.Continue)
            {
                foreach (var i in pending)
                {
                    try
                    {
                        var c = commands[i];
                        var resolved = commands.Select((x, n) => (x.Ref, Result: results[n]))
                            .Where(x => x.Ref != null && x.Result?.Task != null && x.Result.Status is BatchItemStatus.Created or BatchItemStatus.Existing or BatchItemStatus.Validated)
                            .ToDictionary(x => x.Ref!, x => x.Result!.Task!, StringComparer.Ordinal);
                        var made = await CreateBatchCore(projectId, [c.Task],
                            p => ApplyBatchLinks(projectId, [c], new Dictionary<string, int>(StringComparer.Ordinal), p, ct, dryRun, resolved),
                            ct, dryRun, [c.ExternalId], true);
                        results[i] = new(i, c.Ref, c.ExternalId, dryRun ? BatchItemStatus.Validated : BatchItemStatus.Created, made[0]);
                    }
                    catch (TaskerException e) { results[i] = new(i, commands[i].Ref, commands[i].ExternalId, BatchItemStatus.Error, Error: e.Message); }
                }
            }
            else if (pending.Count > 0)
            {
                try
                {
                    var batch = pending.Select(i => commands[i]).ToArray();
                    var map = batch.Select((c, i) => (c.Ref, i)).Where(x => x.Ref != null).ToDictionary(x => x.Ref!, x => x.i, StringComparer.Ordinal);
                    var resolved = commands.Select((x, i) => (x.Ref, Result: results[i]))
                        .Where(x => x.Ref != null && x.Result?.Status == BatchItemStatus.Existing)
                        .ToDictionary(x => x.Ref!, x => x.Result!.Task!, StringComparer.Ordinal);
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
                    foreach (var i in pending) results[i] = new(i, commands[i].Ref, commands[i].ExternalId, BatchItemStatus.Error, Error: e.Message);
                }
            }
            return Finish();

            BatchResult Finish() => new(results.Select((r, i) => r ?? new BatchItemResult(i, commands[i].Ref, commands[i].ExternalId, BatchItemStatus.NotCreated)).ToArray());
        }, ct);
    }
}
