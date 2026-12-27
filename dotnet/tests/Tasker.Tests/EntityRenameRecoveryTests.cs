using Autofac;
using Tasker.Core.Dto;
using Tasker.Core.Statuses;
using Tasker.Core.Tasks;
using Tasker.Core.Workspace;
using Tasker.Storage.Files;
using Tasker.Storage.Files.Storages;
using Xunit;

namespace Tasker.Tests;

/// <summary>
/// Сбой переименования сущности: переименование и запись содержимого — не одна операция. Прежний порядок
/// (сначала новый файл, затем удаление старого) при сбое между шагами оставлял два файла одного id с разным
/// содержимым. Теперь файл сначала атомарно переносится на новое имя, затем в него пишется содержимое; а дубли,
/// оставшиеся от прежнего порядка (или от слияния git), убирает <see cref="EntityDuplicateRecovery"/>.
/// </summary>
public class EntityRenameRecoveryTests
{
    private static readonly DateTime OldStamp = new(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime NewStamp = new(2026, 1, 1, 10, 1, 0, DateTimeKind.Utc);

    private static string[] YamlFiles(string folder) =>
        Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*.yaml").Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray()!
            : [];

    private static string SavedCopyPath(string path) =>
        Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + ".dup.yaml");

    /// <summary>Остаток сбоя по прежнему порядку: новый файл уже записан, старый ещё не удалён.</summary>
    private static async Task<(string OldPath, string NewPath)> LeaveOldRenameLeftover(FilesHarness h, TaskItem task, TaskItem renamed)
    {
        var oldPath = h.Project.FindTaskFile(task.Id)!;
        var newPath = h.Project.TaskFile(task.Id, renamed.Title);
        await TaskFile.Write(newPath, renamed, default);
        File.SetLastWriteTimeUtc(oldPath, OldStamp);
        File.SetLastWriteTimeUtc(newPath, NewStamp);
        return (oldPath, newPath);
    }

    [Fact]
    public async Task Crash_after_the_atomic_rename_leaves_one_file_with_the_old_content_and_a_retry_completes_it()
    {
        using var h = new FilesHarness();
        var task = h.NewTask("Old title");
        var version = await h.Tasks.Add(task);
        var oldPath = h.Project.FindTaskFile(task.Id)!;
        var newPath = h.Project.TaskFile(task.Id, "New title");
        var renamed = (await h.Tasks.GetById(h.ProjectId, task.Id))! with { Title = "New title" };

        // Сбой ровно в точке между атомарным переносом файла и записью нового содержимого.
        YamlFile.RenameTestCheckpoint = phase =>
        {
            if (phase == "after-rename")
                throw new IOException("injected failure after rename");
        };
        try
        {
            await Assert.ThrowsAsync<IOException>(() => h.Tasks.Update(renamed, version));
        }
        finally
        {
            YamlFile.RenameTestCheckpoint = null;
        }

        // Файл один, он уже под новым именем, но с прежним содержимым и прежней версией: данные не потеряны.
        Assert.False(File.Exists(oldPath));
        Assert.True(File.Exists(newPath));
        Assert.Equal([Path.GetFileName(newPath)], YamlFiles(h.Project.Tasks));
        var afterCrash = (await h.Tasks.GetById(h.ProjectId, task.Id))!;
        Assert.Equal("Old title", afterCrash.Title);
        Assert.Equal(version, afterCrash.Version);
        Assert.Single(await h.Tasks.GetAll(h.ProjectId, new TaskFilter()));

        // Повтор с той же ожидаемой версией видит её (содержимое не менялось) и просто завершает запись.
        var newVersion = await h.Tasks.Update(afterCrash with { Title = "New title" }, version);
        Assert.NotNull(newVersion);
        var read = (await h.Tasks.GetById(h.ProjectId, task.Id))!;
        Assert.Equal("New title", read.Title);
        Assert.Equal(newVersion, read.Version);
        Assert.Equal([Path.GetFileName(newPath)], YamlFiles(h.Project.Tasks));
        Assert.Equal("New title", Assert.Single(await h.Tasks.GetAll(h.ProjectId, new TaskFilter())).Title);
    }

    [Fact]
    public async Task Opening_the_workspace_repairs_an_old_rename_leftover_and_keeps_the_loser_as_a_saved_copy()
    {
        using var h = new FilesHarness();
        var task = h.NewTask("Old title");
        var version = await h.Tasks.Add(task);
        var folder = h.Project.Tasks;
        var renamed = (await h.Tasks.GetById(h.ProjectId, task.Id))! with { Title = "New title" };
        var (oldPath, newPath) = await LeaveOldRenameLeftover(h, task, renamed);
        h.CloseContainers();

        // Открытие области (как после перезапуска) убирает дубль до первой сверки индекса.
        using var reopened = FileWorkspaceStorage.Open(h.Root);
        await reopened.Lifecycle.Start(default);

        var savedCopy = SavedCopyPath(oldPath);
        Assert.False(File.Exists(oldPath));
        Assert.True(File.Exists(newPath));
        Assert.True(File.Exists(savedCopy));
        Assert.Equal(new[] { Path.GetFileName(newPath), Path.GetFileName(savedCopy) }.Order(StringComparer.Ordinal),
            YamlFiles(folder));

        // Новый файл — канонический: его видят чтение по id и список.
        var read = (await reopened.Storage.Tasks.GetById(h.ProjectId, task.Id))!;
        Assert.Equal("New title", read.Title);
        Assert.NotEqual(version, read.Version);
        Assert.Equal("New title", Assert.Single(await reopened.Storage.Tasks.GetAll(h.ProjectId, new TaskFilter())).Title);

        // Проигравшая версия не удалена, а лежит рядом сохранённой копией и видна в проблемах области.
        Assert.Equal("Old title", (await TaskFile.Read(h.ProjectId, savedCopy, default))!.Title);
        Assert.Equal(version, (await TaskFile.Read(h.ProjectId, savedCopy, default))!.Version);
        var problem = Assert.Single((await reopened.Index.GetProblems(new Page(0, 50))).Data,
            x => x.Path.EndsWith(".dup.yaml", StringComparison.Ordinal));
        Assert.Contains("interrupted rename", problem.Error);

        // Сохранённая копия не сущность: в индекс она не попала и запись после восстановления работает как обычно.
        Assert.Equal(1, (await reopened.Storage.Tasks.GetRange(h.ProjectId, null, new Page(0, 50))).TotalCount);
        var next = await reopened.Storage.Tasks.Update(read with { Description = "after recovery" }, read.Version);
        Assert.NotNull(next);
        Assert.Equal("after recovery", (await reopened.Storage.Tasks.GetById(h.ProjectId, task.Id))!.Description);
    }

    [Fact]
    public async Task Reading_an_entity_repairs_its_duplicate_without_a_restart()
    {
        using var h = new FilesHarness();
        var task = h.NewTask("Old title");
        await h.Tasks.Add(task);
        var renamed = (await h.Tasks.GetById(h.ProjectId, task.Id))! with { Title = "New title" };
        var (oldPath, newPath) = await LeaveOldRenameLeftover(h, task, renamed);
        // Сверка (наблюдатель / tasker sync) уже увидела новый файл: в индексе две строки с одним id.
        var index = h.Container.Resolve<IWorkspaceIndex>();
        await index.Rescan();

        var read = (await h.Tasks.GetById(h.ProjectId, task.Id))!;

        Assert.Equal("New title", read.Title);
        Assert.False(File.Exists(oldPath));
        Assert.True(File.Exists(newPath));
        Assert.True(File.Exists(SavedCopyPath(oldPath)));
        Assert.Single(await h.Tasks.GetAll(h.ProjectId, new TaskFilter()));
        Assert.DoesNotContain((await h.Container.Resolve<IWorkspaceIndex>().GetProblems(new Page(0, 50))).Data,
            x => x.Error.StartsWith("Duplicate entity files", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Identical_duplicates_are_reduced_to_one_without_a_saved_copy()
    {
        using var h = new FilesHarness();
        var task = h.NewTask("Same title");
        await h.Tasks.Add(task);
        var original = h.Project.FindTaskFile(task.Id)!;
        var duplicate = Path.Combine(h.Project.Tasks, "copy-" + EntityFileNames.IdPrefix(task.Id) + ".yaml");
        File.Copy(original, duplicate);
        await h.Container.Resolve<IWorkspaceIndex>().Rescan();

        var read = (await h.Tasks.GetById(h.ProjectId, task.Id))!;

        Assert.Equal("Same title", read.Title);
        Assert.True(File.Exists(original));
        Assert.False(File.Exists(duplicate));
        Assert.False(File.Exists(SavedCopyPath(duplicate)));
        Assert.Equal([Path.GetFileName(original)], YamlFiles(h.Project.Tasks));
        Assert.Single(await h.Tasks.GetAll(h.ProjectId, new TaskFilter()));
    }

    [Fact]
    public async Task Conflicting_duplicates_with_equal_timestamps_are_reported_and_not_deleted()
    {
        using var h = new FilesHarness();
        var task = h.NewTask("Old title");
        await h.Tasks.Add(task);
        var renamed = (await h.Tasks.GetById(h.ProjectId, task.Id))! with { Title = "New title" };
        var (oldPath, newPath) = await LeaveOldRenameLeftover(h, task, renamed);
        // Время изменения обоим одинаковое: какой файл новее, решить нельзя — выбирать и удалять нечего.
        File.SetLastWriteTimeUtc(oldPath, OldStamp);
        File.SetLastWriteTimeUtc(newPath, OldStamp);
        h.CloseContainers();

        using var reopened = FileWorkspaceStorage.Open(h.Root);
        await reopened.Lifecycle.Start(default);

        Assert.True(File.Exists(oldPath));
        Assert.True(File.Exists(newPath));
        Assert.False(File.Exists(SavedCopyPath(oldPath)));
        var problems = (await reopened.Index.GetProblems(new Page(0, 100))).Data;
        Assert.Equal(2, problems.Count(x => x.Error.StartsWith("Duplicate entity files", StringComparison.Ordinal)));
        Assert.DoesNotContain(problems, x => x.Path.EndsWith(".dup.yaml", StringComparison.Ordinal));

        // Чтение не падает и не удаляет ни один из конфликтующих файлов.
        Assert.NotNull(await reopened.Storage.Tasks.GetById(h.ProjectId, task.Id));
        Assert.True(File.Exists(oldPath));
        Assert.True(File.Exists(newPath));
    }

    [Fact]
    public async Task Recovery_is_generic_for_other_entity_kinds_and_uses_their_file_names()
    {
        using var h = new FilesHarness();
        var statuses = h.Container.Resolve<IStatusStorage>();
        var status = new Status { Id = Guid.NewGuid(), ProjectId = h.ProjectId, Name = "Old", Color = "#808080", Version = "" };
        await statuses.Add(status);
        var oldPath = h.Project.EntityFile(EntityFolders.Statuses, status.Id, "Old");
        var newPath = h.Project.EntityFile(EntityFolders.Statuses, status.Id, "New");
        await StatusFile.Write(newPath, status with { Name = "New" }, default);
        File.SetLastWriteTimeUtc(oldPath, OldStamp);
        File.SetLastWriteTimeUtc(newPath, NewStamp);
        h.CloseContainers();

        using var reopened = FileWorkspaceStorage.Open(h.Root);
        await reopened.Lifecycle.Start(default);

        var read = (await reopened.Storage.Statuses.GetById(h.ProjectId, status.Id))!;
        Assert.Equal("New", read.Name);
        Assert.Equal("New", Assert.Single(await reopened.Storage.Statuses.GetAll(h.ProjectId)).Name);
        Assert.True(File.Exists(SavedCopyPath(oldPath)));
        Assert.Equal("Old", (await StatusFile.Read(h.ProjectId, SavedCopyPath(oldPath), default))!.Name);
    }
}
