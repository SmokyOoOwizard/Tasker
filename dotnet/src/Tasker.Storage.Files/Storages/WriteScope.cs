using System.Collections.Immutable;
using Tasker.Core.IO;
using Tasker.Core.TaskSeries;
using Tasker.Storage.Files.Index;

namespace Tasker.Storage.Files.Storages;

/// <summary>
/// Блокировка записи между процессами (<c>.cache/write.lock</c>, та же, что берёт <see cref="YamlFile"/>) плюс
/// сверка индекса задач проекта: <c>git pull</c> мог принести файлы, о которых кэш ещё не знает,
/// а номер считается по индексу. Вложенный вызов того же проекта не делает ещё одну сверку: внешний
/// уже держит блокировку записи и проверил индекс.
/// </summary>
internal class WriteScope(TaskerDirectory directory, WorkspaceIndex index) : IWriteScope
{
    private static readonly AsyncLocal<ImmutableHashSet<string>?> Active = new();
    private static readonly ImmutableHashSet<string> NoActive = ImmutableHashSet.Create<string>(PathRules.Comparer);

    public bool IsInside => Active.Value is { Count: > 0 };

    public async Task<T> Exclusive<T>(Guid projectId, Func<Task<T>> action, CancellationToken ct = default)
    {
        var key = Path.GetFullPath(directory.WriteLock) + ":" + projectId;
        var active = Active.Value ?? NoActive;
        if (active.Contains(key))
            return await action();

        return await FileLock.Run(directory.WriteLock, async () =>
        {
            Active.Value = active.Add(key);
            try
            {
                // Это не собственная запись: даже уже внесённые другим процессом изменения
                // должны породить уведомление клиентам. Внешний файл мог измениться без
                // изменения mtime каталога, поэтому сверяем всю папку.
                var tasks = directory.ProjectDirs(projectId).Select(x => x.Tasks).ToArray();
                await index.RefreshForExclusive(tasks.Length > 0 ? tasks : [directory.Project(projectId).Tasks], ct);
                return await action();
            }
            finally
            {
                Active.Value = active;
            }
        }, ct);
    }
}
