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
    private static readonly AsyncLocal<Action<string>?> Checkpoint = new();
    internal static Action<string>? CrashTestCheckpoint { get => Checkpoint.Value; set => Checkpoint.Value = value; }
    internal sealed record MixedEntry(string Destination, string? Original, string? OriginalHash, string Hash, string Stage);
    internal sealed record Manifest(Guid ProjectId, bool Committed, string[] FileNames, string[]? Hashes = null, MixedEntry[]? Mixed = null, bool ProjectRelative = false);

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
        if (manifest.Mixed != null)
        {
            PublishMixed(directory, folder, manifest);
            return;
        }
        var project = directory.Project(manifest.ProjectId);
        var stage = Path.Combine(folder, StageName);
        if (manifest.FileNames == null || (manifest.Hashes != null && manifest.Hashes.Length != manifest.FileNames.Length))
            throw new IOException($"Task batch journal '{Path.GetFileName(folder)}' has an invalid manifest");
        // Upgrade a legacy journal only while every staged file is still present. Persist the
        // digests atomically before moving anything: a crash then leaves either the original
        // fully staged journal or a verifiable modern journal, never an unverifiable prefix.
        if (manifest.Hashes == null)
        {
            foreach (var name in manifest.FileNames)
                if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name || !File.Exists(Path.Combine(stage, name)))
                    throw new IOException($"Committed task batch '{Path.GetFileName(folder)}' cannot verify legacy staged task file '{name}'");
            manifest = manifest with { Hashes = manifest.FileNames.Select(name => Hash(Path.Combine(stage, name))).ToArray() };
            await WriteManifest(Path.Combine(folder, ManifestName), manifest, ct);
        }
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
        await Task.CompletedTask;
    }

    public static async Task<(string[] Added, string[] Updated)?> Mixed(TaskerDirectory directory,
        IReadOnlyList<TaskItem> adds, IReadOnlyList<VersionedTaskUpdate> updates,
        Func<Guid, Guid, Task<string?>> resolve, CancellationToken ct)
    {
        var all = adds.Concat(updates.Select(x => x.Task)).ToArray();
        if (all.Select(x => x.ProjectId).Distinct().Skip(1).Any() || all.Select(x => x.Id).Distinct().Count() != all.Length)
            throw new ArgumentException("Mixed batch must have one project and distinct task IDs");
        if (all.Length == 0) return ([], []);
        var project = directory.Project(all[0].ProjectId);
        if (!File.Exists(project.ProjectFile) && File.Exists(directory.DeletedProjectMarker(all[0].ProjectId)))
            throw Tasker.Core.TaskerErrors.Invalid($"ProjectId: project not found: {all[0].ProjectId}");
        var originals = new string?[all.Length];
        for (var i = 0; i < all.Length; i++)
        {
            var path = await resolve(all[i].ProjectId, all[i].Id);
            if (i < adds.Count)
            {
                if (path != null) throw new IOException("Task already exists");
            }
            else
            {
                if (path == null || !File.Exists(path) || YamlFile.VersionOf(AtomicFile.ReadAllBytesSync(path)) != updates[i - adds.Count].ExpectedVersion)
                    return null;
                originals[i] = path;
            }
        }
        // A project-relative journal must not silently remap an original from a second
        // directory of the same project. Refuse before the commit point instead.
        var projectDirs = directory.ProjectDirs(all[0].ProjectId);
        if (projectDirs.Length > 1 || originals.Any(path => path != null &&
            !PathRules.SamePath(Path.GetDirectoryName(path)!, project.Tasks)))
            throw new IOException("Mixed batch requires an unambiguous project directory");
        var destinations = all.Select(x => project.TaskFile(x.Id, x.Title)).ToArray();
        if (destinations.Distinct(PathRules.Comparer).Count() != all.Length)
            throw new IOException("Mixed batch contains duplicate destinations");
        directory.EnsureServiceFilesIgnored(includeTransactions: true);
        var folder = Path.Combine(directory.BatchTransactions, Guid.NewGuid().ToString("N"));
        var stage = Path.Combine(folder, StageName);
        var manifestPath = Path.Combine(folder, ManifestName);
        Directory.CreateDirectory(stage);
        try
        {
            var entries = new MixedEntry[all.Length];
            var versions = new string[all.Length];
            for (var i = 0; i < all.Length; i++)
            {
                var destination = project.TaskFile(all[i].Id, all[i].Title);
                if (File.Exists(destination) && (originals[i] == null || !PathRules.SamePath(destination, originals[i]!)))
                    throw new IOException("Mixed batch destination already exists");
                var name = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var staged = Path.Combine(stage, name);
                versions[i] = await TaskFile.WriteDurable(staged, all[i], ct);
                entries[i] = new MixedEntry(Path.GetRelativePath(project.Tasks, destination),
                    originals[i] == null ? null : Path.GetRelativePath(project.Tasks, originals[i]!),
                    originals[i] == null ? null : Hash(originals[i]!), Hash(staged), name);
            }
            // Recheck after staging, before the commit marker. External writers do not take our lock.
            for (var i = 0; i < updates.Count; i++)
            {
                var path = originals[adds.Count + i]!;
                if (!File.Exists(path) || YamlFile.VersionOf(AtomicFile.ReadAllBytesSync(path)) != updates[i].ExpectedVersion || Hash(path) != entries[adds.Count + i].OriginalHash)
                { TryDelete(folder); return null; }
            }
            var manifest = new Manifest(all[0].ProjectId, false, [], Mixed: entries, ProjectRelative: true);
            await WriteManifest(manifestPath, manifest, ct);
            CrashTestCheckpoint?.Invoke("before-commit");
            manifest = manifest with { Committed = true };
            await WriteManifest(manifestPath, manifest, ct);
            await Publish(directory, folder, manifest, ct);
            return (versions[..adds.Count], versions[adds.Count..]);
        }
        catch
        {
            if (!await IsCommitted(manifestPath, CancellationToken.None)) TryDelete(folder);
            throw;
        }
    }

    private static void PublishMixed(TaskerDirectory directory, string folder, Manifest manifest)
    {
        string SafePath(string relative)
        {
            if (Path.IsPathRooted(relative)) throw new IOException("Invalid mixed journal path");
            var projects = directory.ProjectDirs(manifest.ProjectId);
            if (manifest.ProjectRelative)
            {
                if (projects.Length != 1 || Path.GetFileName(relative) != relative || relative is "." or "..")
                    throw new IOException("Ambiguous project or invalid mixed journal path");
                return Path.Combine(projects[0].Tasks, relative);
            }
            // Legacy workspace-relative paths: accept the original path when it still belongs to
            // this project. After a rename, remap only a recognizable project folder and only
            // when there is exactly one current project directory.
            var full = Path.GetFullPath(Path.Combine(directory.Root, relative));
            if (projects.Any(p => PathRules.SamePath(Path.GetDirectoryName(full)!, p.Tasks))) return full;
            var parts = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
            var id = manifest.ProjectId.ToString();
            if (projects.Length != 1 || parts.Length != 4 || parts[0] != "projects" || parts[2] != "tasks" ||
                (parts[1] != id && !parts[1].EndsWith("-" + id[..8], StringComparison.OrdinalIgnoreCase)) ||
                parts[3] is "." or ".." || Path.GetFileName(parts[3]) != parts[3] ||
                Directory.Exists(Path.Combine(directory.Projects, parts[1])))
                throw new IOException("Invalid or ambiguous legacy mixed journal path");
            return Path.Combine(projects[0].Tasks, parts[3]);
        }
        foreach (var entry in manifest.Mixed!)
        {
            if (Path.GetFileName(entry.Stage) != entry.Stage) throw new IOException("Invalid mixed journal stage");
            var source = Path.Combine(folder, StageName, entry.Stage);
            var dest = SafePath(entry.Destination);
            var original = entry.Original == null ? null : SafePath(entry.Original);
            var same = original != null && PathRules.SamePath(original, dest);
            if (File.Exists(source))
            {
                if (Hash(source) != entry.Hash) throw new IOException("Damaged mixed journal stage");
                if (original != null && (!File.Exists(original) || Hash(original) != entry.OriginalHash))
                    throw new IOException("Mixed journal original changed externally");
                if (!same && File.Exists(dest)) throw new IOException("Mixed journal destination exists");
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                AtomicFile.Move(source, dest, overwrite: same);
                CrashTestCheckpoint?.Invoke("after-publish");
            }
            else if (!File.Exists(dest) || Hash(dest) != entry.Hash)
                throw new IOException("Mixed journal published file changed or missing");
            if (original != null && !same && File.Exists(original))
            {
                if (Hash(original) != entry.OriginalHash) throw new IOException("Mixed journal original changed externally");
                AtomicFile.Delete(original);
            }
        }
    }

    // Called only under write.lock after a successful full index sync.
    public static async Task CompleteRecovery(TaskerDirectory directory)
    {
        if (!Directory.Exists(directory.BatchTransactions)) return;
        foreach (var folder in Directory.EnumerateDirectories(directory.BatchTransactions))
            if (await IsCommitted(Path.Combine(folder, ManifestName), CancellationToken.None))
                TryDelete(folder);
    }

    internal static void BeforeRecoveryIndexSync() => CrashTestCheckpoint?.Invoke("before-recovery-index-sync");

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
