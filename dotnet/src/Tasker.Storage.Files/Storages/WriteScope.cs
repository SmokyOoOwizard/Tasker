using System.Collections.Immutable;
using Tasker.Core.IO;
using Tasker.Core.TaskSeries;
using Tasker.Storage.Files.Index;

namespace Tasker.Storage.Files.Storages;

/// <summary>
/// Блокировка записи между процессами (<c>.cache/write.lock</c>, та же, что берёт <see cref="YamlFile"/>) плюс
/// сверка индекса задач проекта: <c>git pull</c> мог принести файлы, о которых кэш ещё не знает,
/// а номер считается по индексу. Вложенный вызов того же проекта не делает ещё одну сверку: внешний
/// уже держит блокировку записи и проверил индекс. Перед действием под блокировкой завершается
/// подтверждённый журнал пакетной записи, а проекты из восстановления попадают в индекс.
/// </summary>
internal class WriteScope(TaskerDirectory directory, WorkspaceIndex index) : IWriteScope
{
    private static readonly AsyncLocal<ImmutableHashSet<string>?> Active = new();
    private static readonly ImmutableHashSet<string> NoActive = ImmutableHashSet.Create<string>(PathRules.Comparer);

    public bool IsInside => Active.Value is { Count: > 0 };

    public Task<T> Read<T>(Guid projectId, Func<Task<T>> action, CancellationToken ct = default) =>
        FileLock.Run(directory.WriteLock, async () =>
        {
            var recovered = await TaskBatchJournal.Recover(directory, ct);
            foreach (var id in recovered)
            {
                var folders = directory.ProjectDirs(id).Select(x => x.Tasks).ToArray();
                await index.Refresh(folders.Length > 0 ? folders : [directory.Project(id).Tasks], ct);
            }
            return await action();
        }, ct);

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
                // Незавершённая после аварии публикация должна попасть в индекс целиком, а не как префикс файлов.
                var recoveredProjects = await TaskBatchJournal.Recover(directory, ct);
                // В том числе проекты из recovery: иначе они останутся невидимыми в кэше до следующего полного сканирования.
                // Это не собственная запись: даже уже внесённые другим процессом изменения
                // должны породить уведомление клиентам. Внешний файл мог измениться без
                // изменения mtime каталога, поэтому сверяем всю папку.
                foreach (var id in recoveredProjects.Append(projectId).Distinct())
                {
                    // Задачи всех папок проекта (вторая папка после слияния git — тоже задачи проекта).
                    var tasks = directory.ProjectDirs(id).Select(x => x.Tasks).ToArray();
                    await index.RefreshForExclusive(tasks.Length > 0 ? tasks : [directory.Project(id).Tasks], ct);
                }
                return await action();
            }
            finally
            {
                Active.Value = active;
            }
        }, ct);
    }
}
