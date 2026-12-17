using Tasker.Core.IO;
using Tasker.Core.TaskSeries;
using Tasker.Storage.Files.Index;

namespace Tasker.Storage.Files.Storages;

/// <summary>
/// Блокировка записи между процессами (<c>.cache/write.lock</c>, та же, что берёт <see cref="YamlFile"/>) плюс
/// сверка индекса задач проекта: <c>git pull</c> мог принести файлы, о которых кэш ещё не знает,
/// а номер считается по индексу. Вложенный вызов и записи хранилищ внутри действия не ждут самих себя.
/// </summary>
internal class WriteScope(TaskerDirectory directory, WorkspaceIndex index) : IWriteScope
{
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

    public Task<T> Exclusive<T>(Guid projectId, Func<Task<T>> action, CancellationToken ct = default) =>
        FileLock.Run(directory.WriteLock, async () =>
        {
            // Незавершённая после аварии публикация должна попасть в индекс целиком, а не как префикс файлов.
            var recoveredProjects = await TaskBatchJournal.Recover(directory, ct);
            // В том числе проекты из recovery: иначе они останутся невидимыми в кэше до следующего полного сканирования.
            foreach (var id in recoveredProjects.Append(projectId).Distinct())
            {
                // Задачи всех папок проекта (вторая папка после слияния git — тоже задачи проекта).
                var tasks = directory.ProjectDirs(id).Select(x => x.Tasks).ToArray();
                await index.Refresh(tasks.Length > 0 ? tasks : [directory.Project(id).Tasks], ct);
            }
            return await action();
        }, ct);
}
