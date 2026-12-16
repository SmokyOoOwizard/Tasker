using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;
using Tasker.Core.IO;
using Tasker.Core.Tasks;

namespace Tasker.Storage.Files.Storages;

/// <summary>
/// Durable публикация новых файлов задач. До commit-маркера задачи лежат вне папки проекта
/// и не видны индексу. После маркера публикация только продвигается вперёд: при следующей
/// секции записи недопубликованные файлы переносятся на место. Поэтому авария не оставляет
/// результатом успешный префикс пакета.
/// </summary>
internal static class TaskBatchJournal
{
    private const string ManifestName = "manifest.json";
    private const string StageName = "stage";
    // Test-only process crash synchronization; unset in normal operation.
    internal static Action<string>? CrashTestCheckpoint;
    internal sealed record Manifest(Guid ProjectId, bool Committed, string[] FileNames, string[]? Hashes = null);

    public static async Task<string[]> Add(TaskerDirectory directory, IReadOnlyList<TaskItem> tasks, CancellationToken ct)
    {
        if (tasks.Count == 0)
            return [];

        directory.EnsureServiceFilesIgnored(includeTransactions: true);

        var projectId = tasks[0].ProjectId;
        if (tasks.Any(x => x.ProjectId != projectId))
            throw new ArgumentException("All tasks in a batch must belong to the same project", nameof(tasks));
        if (tasks.Select(x => x.Id).Distinct().Count() != tasks.Count)
            throw new ArgumentException("A batch cannot contain the same task id twice", nameof(tasks));

        var project = directory.Project(projectId);
        if (!File.Exists(project.ProjectFile) && File.Exists(directory.DeletedProjectMarker(projectId)))
            throw Tasker.Core.TaskerErrors.Invalid($"ProjectId: project not found: {projectId}");

        var names = tasks.Select(x => Path.GetFileName(project.TaskFile(x.Id, x.Title))).ToArray();
        if (names.Distinct(PathRules.Comparer).Count() != names.Length)
            throw new IOException("A batch contains tasks with the same destination file name");
        if (names.Any(x => File.Exists(Path.Combine(project.Tasks, x))))
            throw new IOException("Cannot add task batch: a destination task file already exists");

        var folder = Path.Combine(directory.BatchTransactions, Guid.NewGuid().ToString("N"));
        var stage = Path.Combine(folder, StageName);
        var manifestPath = Path.Combine(folder, ManifestName);
        Directory.CreateDirectory(stage);

        try
        {
            var versions = new string[tasks.Count];
            for (var i = 0; i < tasks.Count; i++)
                versions[i] = await TaskFile.WriteDurable(Path.Combine(stage, names[i]), tasks[i], ct);

            var hashes = names.Select(name => Hash(Path.Combine(stage, name))).ToArray();

            // A non-committed journal is safe to discard: nothing in a project folder was touched.
            await WriteManifest(manifestPath, new Manifest(projectId, false, names, hashes), ct);
            CrashTestCheckpoint?.Invoke("before-commit");
            // This is the transaction commit point. From here recovery must finish, not roll back.
            var committed = new Manifest(projectId, true, names, hashes);
            await WriteManifest(manifestPath, committed, ct);
            await Publish(directory, folder, committed, ct);
            return versions;
        }
        catch
        {
            // Never remove a committed journal: it is the recovery instruction after a crash or a transient I/O failure.
            if (!await IsCommitted(manifestPath, CancellationToken.None))
                TryDelete(folder);
            throw;
        }
    }

    /// <summary>Вызывается под глобальной write-lock до обновления файлового индекса.</summary>
    /// <returns>Проекты, чьи файлы были опубликованы (или уже опубликованы до аварии) этим вызовом.</returns>
    public static async Task<Guid[]> Recover(TaskerDirectory directory, CancellationToken ct)
    {
        if (!Directory.Exists(directory.BatchTransactions))
            return [];

        var projects = new HashSet<Guid>();
        foreach (var folder in Directory.EnumerateDirectories(directory.BatchTransactions).OrderBy(x => x, PathRules.Comparer))
        {
            var path = Path.Combine(folder, ManifestName);
            Manifest? manifest;
            try
            {
                manifest = File.Exists(path)
                    ? JsonSerializer.Deserialize(await AtomicFile.ReadAllText(path, ct), BatchJournalJson.Default.Manifest)
                    : null;
            }
            catch (JsonException e)
            {
                throw new IOException($"Task batch journal '{Path.GetFileName(folder)}' is unreadable; repair or remove it only after checking staged files", e);
            }

            if (manifest is not { Committed: true })
            {
                TryDelete(folder);
                continue;
            }
            await Publish(directory, folder, manifest, ct);
            projects.Add(manifest.ProjectId);
        }
        return projects.ToArray();
    }

    private static async Task Publish(TaskerDirectory directory, string folder, Manifest manifest, CancellationToken ct)
    {
        var project = directory.Project(manifest.ProjectId);
        var stage = Path.Combine(folder, StageName);
        if (manifest.FileNames == null || (manifest.Hashes != null && manifest.Hashes.Length != manifest.FileNames.Length))
            throw new IOException($"Task batch journal '{Path.GetFileName(folder)}' has an invalid manifest");
        for (var i = 0; i < manifest.FileNames.Length; i++)
        {
            var name = manifest.FileNames[i];
            ct.ThrowIfCancellationRequested();
            if (Path.GetFileName(name) != name)
                throw new IOException($"Task batch journal '{Path.GetFileName(folder)}' contains an invalid destination name");

            var source = Path.Combine(stage, name);
            var destination = Path.Combine(project.Tasks, name);
            if (!File.Exists(source))
            {
                if (!File.Exists(destination))
                    throw new IOException($"Committed task batch '{Path.GetFileName(folder)}' lost '{name}' before publication");
                // Old journals have no digest. Do not guess whether this is our published file.
                if (manifest.Hashes == null || !StringComparer.Ordinal.Equals(Hash(destination), manifest.Hashes[i]))
                    throw new IOException($"Committed task batch '{Path.GetFileName(folder)}' cannot verify published task file '{name}'");
                continue;
            }

            if (manifest.Hashes != null && !StringComparer.Ordinal.Equals(Hash(source), manifest.Hashes[i]))
                throw new IOException($"Committed task batch '{Path.GetFileName(folder)}' has a damaged staged task file '{name}'");

            if (File.Exists(destination))
            {
                // A destination can exist only if this journal already published it. A different file is a real
                // concurrent/manual conflict and must not be overwritten during recovery.
                if (!AtomicFile.ReadAllBytesSync(source).AsSpan().SequenceEqual(AtomicFile.ReadAllBytesSync(destination)))
                    throw new IOException($"Committed task batch '{Path.GetFileName(folder)}' conflicts with existing task file '{name}'");
                AtomicFile.Delete(source);
                continue;
            }

            Directory.CreateDirectory(project.Tasks);
            AtomicFile.Move(source, destination, overwrite: false);
            CrashTestCheckpoint?.Invoke("after-publish");
        }
        TryDelete(folder);
        await Task.CompletedTask;
    }

    private static Task WriteManifest(string path, Manifest manifest, CancellationToken ct) =>
        AtomicFile.WriteAllTextDurable(path, JsonSerializer.Serialize(manifest, BatchJournalJson.Default.Manifest), ct);

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(AtomicFile.ReadAllBytesSync(path)));

    private static async Task<bool> IsCommitted(string path, CancellationToken ct)
    {
        try
        {
            return File.Exists(path) && JsonSerializer.Deserialize(await AtomicFile.ReadAllText(path, ct), BatchJournalJson.Default.Manifest) is { Committed: true };
        }
        catch (JsonException)
        {
            return true; // preserve an uncertain journal rather than deleting recoverable staged work.
        }
    }

    private static void TryDelete(string folder)
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (DirectoryNotFoundException) { }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(TaskBatchJournal.Manifest))]
internal partial class BatchJournalJson : JsonSerializerContext;
