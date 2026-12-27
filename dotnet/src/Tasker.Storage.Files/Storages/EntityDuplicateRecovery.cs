using Tasker.Core.IO;
using Tasker.Core.Workspace;
using Tasker.Storage.Files.Index;

namespace Tasker.Storage.Files.Storages;

/// <summary>
/// Дубли файлов одной сущности: несколько файлов с одним id (например, после сбоя переименования в прежней версии —
/// новый файл уже записан, прежний ещё не удалён, содержимое разное). Настоящий id — поле внутри файла, поэтому индекс
/// и <see cref="EntityFiles{T}"/> видят такую пару как две сущности с одним id: списки дублируются, номера серий конфликтуют,
/// а чтение по id выбирает произвольный файл.
/// <para>
/// Восстановление: файл с самым свежим <c>LastWriteTimeUtc</c> (новый файл сбойного переименования) считается каноническим.
/// Проигравший файл не удаляется: с тем же содержимым — удаляется как точная копия, с другим — переносится рядом под именем
/// <c>&lt;имя&gt;.dup.yaml</c>, которое не распознаётся как файл сущности (индекс и <c>tasker migrate</c> его не читают),
/// и остаётся проблемой области (<see cref="SavedCopyProblems"/>), пока человек его не сравнит и не удалит. Так никакие
/// данные не теряются. Если время изменения у файлов одинаковое, а содержимое разное, выбор не делается: файлы остаются как
/// есть, а дубль id виден в проблемах области (<see cref="WorkspaceIndex.GetProblems"/>).
/// </para>
/// </summary>
internal static class EntityDuplicateRecovery
{
    /// <summary>Суффикс сохранённой копии проигравшего файла: <c>имя.dup.yaml</c> (по длине как <c>.tmp</c> у атомарной записи).</summary>
    private const string ConflictSuffix = ".dup";
    public const string ConflictExtension = ConflictSuffix + YamlFile.Extension;

    public const string SavedCopyReason =
        "Saved copy of an entity file after an interrupted rename: the newer file is in use; compare and delete this copy";

    public static string DuplicateReason(Guid id) =>
        $"Duplicate entity files with id {id}: an interrupted rename leaves the old and the new file; the newest file is used after recovery, compare and delete the rest";

    private sealed record Candidate(string Path, string? Name, string Content, DateTime Modified);

    /// <summary>
    /// Находит и убирает дубли во всей области. Вызывается при открытии области (<see cref="FileWorkspaceRecovery"/>) под
    /// блокировкой записи, до первой сверки индекса. Возвращает изменённые пути.
    /// </summary>
    public static async Task<List<string>> RecoverAll(TaskerDirectory directory, CancellationToken ct)
    {
        var folders = new ProjectFolders(directory);
        var groups = new Dictionary<(IndexKind Kind, Guid ProjectId, string Id8), List<(string Path, LayoutEntry Layout)>>();
        if (Directory.Exists(directory.Root))
        {
            try
            {
                foreach (var full in Directory.EnumerateFiles(directory.Root, "*" + YamlFile.Extension,
                             new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                {
                    ct.ThrowIfCancellationRequested();
                    var relative = Path.GetRelativePath(directory.Root, full).Replace('\\', '/');
                    // Сохранённые копии (.dup.yaml) и чужие файлы сюда не попадают: их не классифицирует WorkspaceLayout.
                    if (WorkspaceLayout.Classify(relative, folders) is not { } layout) continue;
                    if (layout.ProjectId is not { } projectId || EntityFolders.Find(layout.Kind) is null) continue;
                    var id8 = layout.Id is { } named ? EntityFileNames.IdPrefix(named) : layout.IdPrefix;
                    if (id8 == null) continue;
                    var key = (layout.Kind, projectId, id8);
                    if (!groups.TryGetValue(key, out var list))
                        groups[key] = list = [];
                    list.Add((full, layout));
                }
            }
            catch (DirectoryNotFoundException)
            {
                // Папку убрали посреди обхода (например, git checkout) — остатки дублей доберёт следующее открытие.
            }
        }

        var changed = new List<string>();
        foreach (var ((kind, projectId, _), candidates) in groups)
        {
            // Обычно в группе один файл: читаем содержимое только когда имя говорит о нескольких файлах с одним id8.
            if (candidates.Count < 2)
                continue;
            var folder = EntityFolders.Find(kind);
            if (folder == null)
                continue;

            var valid = new Dictionary<Guid, List<string>>();
            foreach (var (path, layout) in candidates)
            {
                var head = await Peek(folder, projectId, path, ct);
                if (head == null)
                    continue;
                // Как в индексе: id из содержимого должен согласовываться с именем (у старого имени — полный Guid, у нового — суффикс).
                var sameName = layout.Id is { } named
                    ? head.Id == named
                    : layout.IdPrefix is { } prefix && EntityFileNames.IdPrefix(head.Id) == prefix;
                if (!sameName)
                    continue;
                if (!valid.TryGetValue(head.Id, out var list))
                    valid[head.Id] = list = [];
                list.Add(path);
            }

            foreach (var (id, paths) in valid)
            {
                if (paths.Count > 1)
                    changed.AddRange(await Resolve(directory, folder, projectId, id, paths, ct));
            }
        }
        return changed;
    }

    /// <summary>
    /// Перепроверяет и убирает дубли одной сущности (под блокировкой записи). Зовётся из <see cref="EntityFiles{T}.Resolve"/>,
    /// когда чтение по id нашло больше одного файла. Возвращает изменённые пути (их надо заново сверить в индексе).
    /// </summary>
    public static Task<string[]> RecoverFor(
        TaskerDirectory directory, EntityFolder folder, Guid projectId, Guid id, CancellationToken ct) =>
        FileLock.Run(directory.WriteLock, async () =>
        {
            var paths = directory.ProjectDirs(projectId).SelectMany(x => x.FindFiles(folder, id)).ToArray();
            if (paths.Length < 2)
                return [];
            return (await Resolve(directory, folder, projectId, id, paths, ct)).ToArray();
        }, ct);

    /// <summary>Сохранённые копии проигравших файлов — проблемы области, пока их не удалят вручную.</summary>
    public static List<WorkspaceProblem> SavedCopyProblems(TaskerDirectory directory)
    {
        var result = new List<WorkspaceProblem>();
        if (!Directory.Exists(directory.Root))
            return result;
        foreach (var path in Directory.EnumerateFiles(directory.Root, "*" + ConflictExtension,
                     new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
        {
            if (PathRules.IsInside(directory.Cache, path))
                continue;
            var relative = Path.GetRelativePath(directory.Root, path).Replace('\\', '/');
            result.Add(new WorkspaceProblem(relative, SavedCopyReason));
        }
        return result;
    }

    private static async Task<EntityHead?> Peek(EntityFolder folder, Guid projectId, string path, CancellationToken ct)
    {
        try
        {
            return await folder.Peek(projectId, path, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Нечитаемый или чужой файл — не сущность: его судьбой занимаются индекс и проблемы области.
            return null;
        }
    }

    /// <returns>Изменённые пути (удалённые, перенесённые копии); пусто — восстановить не удалось.</returns>
    private static async Task<List<string>> Resolve(
        TaskerDirectory directory, EntityFolder folder, Guid projectId, Guid id, IReadOnlyList<string> paths, CancellationToken ct)
    {
        var changed = new List<string>();
        var candidates = new List<Candidate>();
        foreach (var path in paths.Distinct(PathRules.Comparer))
        {
            var head = await Peek(folder, projectId, path, ct);
            if (head == null || head.Id != id)
                continue;
            byte[] bytes;
            try
            {
                bytes = await AtomicFile.ReadAllBytes(path, ct);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                continue;
            }
            var info = new FileInfo(path);
            if (info.Exists)
                candidates.Add(new Candidate(path, head.Name, YamlFile.VersionOf(bytes), info.LastWriteTimeUtc));
        }
        if (candidates.Count < 2)
            return changed;

        var winner = candidates[0];
        if (candidates.Select(x => x.Content).Distinct(StringComparer.Ordinal).Count() == 1)
        {
            // Содержимое побайтно одинаковое (с точностью до окончаний строк): любую копию можно удалить без потери данных.
            // Предпочитаем имя, соответствующее содержимому, затем порядок пути.
            winner = candidates
                .OrderByDescending(x => folder.IsCurrent(Path.GetFileName(x.Path), x.Name, id))
                .ThenBy(x => x.Path, StringComparer.Ordinal)
                .First();
        }
        else
        {
            var newest = candidates.OrderByDescending(x => x.Modified).ThenBy(x => x.Path, StringComparer.Ordinal).ToArray();
            if (newest[0].Modified == newest[1].Modified)
            {
                // Время одно у нескольких разных файлов: кто из них новее, не понять — ничего не удаляем.
                var current = candidates.Where(x => folder.IsCurrent(Path.GetFileName(x.Path), x.Name, id)).ToArray();
                if (current.Length != 1)
                    return changed;
                winner = current[0];
            }
            else
            {
                winner = newest[0];
            }
        }

        foreach (var loser in candidates.Where(x => !PathRules.SamePath(x.Path, winner.Path)))
        {
            if (StringComparer.Ordinal.Equals(loser.Content, winner.Content))
            {
                AtomicFile.Delete(loser.Path);
                changed.Add(loser.Path);
                continue;
            }

            var copy = SavedCopyPath(loser.Path);
            AtomicFile.Move(loser.Path, copy, overwrite: false);
            changed.Add(loser.Path);
            changed.Add(copy);
        }
        // Победитель мог быть ещё не в индексе (файл только что записан сбойным переименованием): сверяем и его.
        if (changed.Count > 0)
            changed.Add(winner.Path);
        return changed;
    }

    /// <summary>Путь для сохранённой копии рядом с исходным файлом: <c>имя.dup.yaml</c>, при занятом имени — <c>имя.dup-2.yaml</c>.</summary>
    private static string SavedCopyPath(string path)
    {
        var directory = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        var candidate = Path.Combine(directory, stem + ConflictSuffix + extension);
        for (var i = 2; File.Exists(candidate); i++)
            candidate = Path.Combine(directory, $"{stem}{ConflictSuffix}-{i}{extension}");
        return candidate;
    }
}
