using Serilog;
using Tasker.Core.Links;
using Tasker.Core.Projects;
using Tasker.Core.Tasks;
using Tasker.Core.TaskSeries;
using Tasker.Core.Workspace;
using Tasker.Daemon;
using Tasker.Global;
using Tasker.Mcp;
using Tasker.Storage.Files.Workspaces;
using Tasker.Web.Workspaces;

namespace Tasker.Daemon.Host;

/// <summary>
/// Держит открытыми ровно те рабочие области, что перечислены в настройках: добавили область командой
/// или из десктопа — демон открывает её, не перезапускаясь; убрали — закрывает. Область, которую открыть
/// не удалось (папку удалили, диск не подключён), не мешает остальным и пробуется снова при следующем
/// изменении настроек и по таймеру.
/// </summary>
internal sealed class WorkspaceSync : IAsyncDisposable
{
    private readonly WorkspaceRegistry registry;
    private readonly DaemonRuntimeState state;
    private readonly int port;
    internal Func<string, Task>? TestHook { get; set; }
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, (WorkspaceLease Lease, WorkspaceEntry Entry)> _open = new();
    private readonly Dictionary<string, string> _failed = new();
    // Последнее сообщенное состояние серий по областям: в лог пишем, только когда оно изменилось.
    private readonly Dictionary<string, string> _reported = new();
    // Последнее сообщенное состояние форматов файлов по областям: в лог пишем, только когда оно изменилось.
    private readonly Dictionary<string, (int Old, int Newer)> _formatsReported = new();
    // Проверка форматов запускается при открытии области ровно раз. Read-only endpoint только ждёт эту task,
    // не повторяя тяжёлую сверку файлов, серий и dry-run миграцию из /daemon/sync.
    private readonly object _formatChecksGate = new();
    private sealed class FormatState(Task<(int Old, int Newer)> check)
    {
        public Task<(int Old, int Newer)> Check = check;
        public readonly SemaphoreSlim SyncGate = new(1, 1);
        public bool Active = true;
    }
    private readonly Dictionary<string, FormatState> _formatChecks = new();
    private readonly HashSet<string> _unsupportedReported = new();
    private readonly Dictionary<string, DateTimeOffset> _lastCacheReconciles = new();
    private readonly Dictionary<string, IWorkspaceWatchStatus> _watchStatuses = new();
    private readonly CoalescingTask _statusRefresh;
    private IReadOnlyList<WorkspaceEntry> _desired = [];
    private bool _disposed;

    public WorkspaceSync(WorkspaceRegistry registry, DaemonRuntimeState state, int port)
    {
        this.registry = registry;
        this.state = state;
        this.port = port;
        _statusRefresh = new CoalescingTask(RefreshStatusAsync, e => Log.Warning(e, "Cannot refresh daemon workspace status"));
    }

    /// <summary>
    /// Сразу помечает области из настроек как открывающиеся — до того, как хост начнёт отвечать:
    /// иначе статус на миг показал бы «областей нет», и запуск счёл бы демон готовым раньше времени.
    /// </summary>
    public void Prepare(IReadOnlyList<WorkspaceEntry> desired)
    {
        _desired = desired;
        Publish(opening: desired.Select(x => x.Location.Id).ToHashSet());
    }

    /// <summary>Приводит открытые области к списку из настроек.</summary>
    public async Task Apply(IReadOnlyList<WorkspaceEntry> desired)
    {
        await _gate.WaitAsync();
        try
        {
            _desired = desired;
            if (!_disposed)
                await Reconcile();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Сверяет индекс открытой области с файлами сейчас (по просьбе <c>tasker sync</c> или git-хука).
    /// Сверка идёт вне блокировки списка областей: долгая сверка не задерживает их открытие и закрытие.
    /// </summary>
    /// <returns>null — эта область не открыта в демоне.</returns>
    public async Task<SyncResult?> Sync(WorkspaceLocation location, CancellationToken ct)
    {
        WorkspaceLease lease;
        FormatState generation;
        await _gate.WaitAsync(ct);
        try
        {
            if (_disposed || !_open.TryGetValue(location.Id, out var open))
                return null;
            lease = await registry.Open(location, ct);
            lock (_formatChecksGate)
                generation = _formatChecks[location.Id];
        }
        finally
        {
            _gate.Release();
        }

        await using var heldLease = lease;
        await generation.SyncGate.WaitAsync(ct);
        try
        {
            lock (_formatChecksGate)
                if (!generation.Active) return null;
            var problems = await lease.Sync(SyncResult.ProblemsShown, ct);
            var series = await ComputeSeries(lease, ct);
            var formats = await CheckFormats(lease, ct);
            if (TestHook is { } syncHook) await syncHook("sync");
            lock (_formatChecksGate)
            {
                if (!generation.Active) return null;
                generation.Check = Task.FromResult(formats);
                Report(location.Id, location.Path, series);
                ReportFormats(location.Id, location.Path, formats);
            }
            return new SyncResult(location.Path, problems?.TotalCount ?? 0, problems?.Data ?? [])
            {
                Series = series,
                OldFormatCount = formats.Old,
                NewerFormatCount = formats.Newer
            };
        }
        finally { generation.SyncGate.Release(); }
    }

    /// <summary>
    /// Возвращает результат проверки форматов, начатой при открытии области. Ожидание не запускает новую проверку:
    /// клиент может безопасно вызвать метод одновременно с открытием области.
    /// </summary>
    public async Task<WorkspaceFormatCounts?> GetFormats(WorkspaceLocation location, CancellationToken ct)
    {
        FormatState? generation;
        Task<(int Old, int Newer)> check;
        lock (_formatChecksGate)
        {
            if (!_formatChecks.TryGetValue(location.Id, out generation)) return null;
            check = generation.Check;
        }
        try
        {
            var formats = await check.WaitAsync(ct);
            if (TestHook is { } readHook) await readHook("get");
            lock (_formatChecksGate)
            {
                if (!generation.Active) return null;
                // A sync may have replaced the initial task while this reader was waiting.
                if (generation.Check != check) return null;
                return new WorkspaceFormatCounts(location.Path, formats.Old, formats.Newer);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    public async Task<SearchResult?> Search(WorkspaceLocation location, SearchRequest request, CancellationToken ct)
    {
        WorkspaceLease lease;
        await _gate.WaitAsync(ct);
        try
        {
            if (_disposed || !_open.TryGetValue(location.Id, out var open))
                return null;
            lease = open.Lease;
        }
        finally
        {
            _gate.Release();
        }

        var hits = await lease.Resolve<Tasker.Core.Tasks.Search.TaskSearchService>().Search(request.ProjectId, request.Text, request.Limit, null, ct);
        return new SearchResult(hits);
    }

    /// <summary>Сводка по сериям через контейнер уже открытой области (хранилища и индекс — те же, второй раз не грузятся).</summary>
    internal static async Task<ProjectSeriesHealth[]> ComputeSeries(WorkspaceLease lease, CancellationToken ct)
    {
        try
        {
            return await SeriesReports.Compute(lease.Resolve<IProjectStorage>(), lease.Resolve<ITaskStorage>(), lease.Resolve<ISeriesStorage>(),
                lease.Resolve<ILinkTypeStorage>(), lease.Resolve<IWriteScope>(), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return [new ProjectSeriesHealth(Guid.Empty, "(workspace)", [], [], 0, 0, $"cannot check the series: {e.Message}")];
        }
    }

    private static async Task<(int Old, int Newer)> CheckFormats(WorkspaceLease lease, CancellationToken ct)
    {
        var report = await lease.Resolve<IFileMigration>().Run(new MigrationOptions(DryRun: true), ct);
        return (report.Migrated.Length, report.Newer.Length);
    }

    private void ReportFormats(string id, string path, (int Old, int Newer) formats)
    {
        lock (_formatsReported)
        {
            if (_formatsReported.TryGetValue(id, out var reported) && reported == formats)
                return;
            _formatsReported[id] = formats;
        }

        if (formats.Old > 0)
            Log.Warning("Workspace {Path}: {Count} file(s) are in an old format: run 'tasker migrate'", path, formats.Old);
        if (formats.Newer > 0)
            Log.Warning("Workspace {Path}: {Count} file(s) use a newer format: update Tasker", path, formats.Newer);
    }

    /// <summary>
    /// Пишет в лог, что не так с сериями: дубликат префикса — Error («требуется переименование»), остальное — Warning.
    /// Повторяет сообщение, только когда состояние области изменилось.
    /// </summary>
    private void Report(string id, string path, ProjectSeriesHealth[] series)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var linkWarnings = new List<string>();
        foreach (var project in series)
        {
            foreach (var conflict in project.PrefixConflicts)
                errors.Add($"project '{project.ProjectName}': series prefix '{conflict.Prefix}' is used by several series: {string.Join(", ", conflict.SeriesIds)}: {SeriesReports.PrefixHint}");
            foreach (var conflict in project.NumberConflicts)
                warnings.Add($"project '{project.ProjectName}': {conflict.Reference} is used by tasks {string.Join(", ", conflict.TaskIds)}");
            if (project.TasksWithInvalidSeries > 0)
                warnings.Add($"project '{project.ProjectName}': {project.TasksWithInvalidSeries} task(s) refer to a missing series (run 'tasker cleanup')");
            if (project.UnreadableSeriesFiles > 0)
                warnings.Add($"project '{project.ProjectName}': {project.UnreadableSeriesFiles} series file(s) cannot be read");
            foreach (var line in SeriesReports.DescribeLinks(project))
                linkWarnings.Add($"project '{project.ProjectName}': {line}");
            if (project.Error != null)
                warnings.Add($"project '{project.ProjectName}': {project.Error}");
        }

        var signature = string.Join('\n', errors.Concat(warnings).Concat(linkWarnings));
        lock (_reported)
        {
            if (_reported.GetValueOrDefault(id, "") == signature)
                return;
            _reported[id] = signature;
        }

        if (errors.Count > 0)
            Log.Error("Workspace {Path}: series rename required: {Problems}", path, string.Join("; ", errors));
        if (warnings.Count > 0)
            Log.Warning("Workspace {Path}: series need attention: {Problems}", path, string.Join("; ", warnings));
        if (linkWarnings.Count > 0)
            Log.Warning("Workspace {Path}: links need attention: {Problems}", path, string.Join("; ", linkWarnings));
    }

    /// <summary>Повторяет открытие областей, которые не открылись.</summary>
    public async Task Retry()
    {
        await _gate.WaitAsync();
        try
        {
            if (_failed.Count > 0 && !_disposed)
                await Reconcile();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Страховочная полная сверка: watcher может пропустить правку после сна, на сетевом томе или при
    /// переполнении буфера. Снимок областей берём под блокировкой, саму долгую работу — без неё.
    /// </summary>
    public async Task ReconcileCaches(CancellationToken ct = default)
    {
        (string Id, WorkspaceLocation Location, WorkspaceLease Lease)[] open;
        await _gate.WaitAsync(ct);
        try
        {
            if (_disposed)
                return;
            open = _open.Select(x => (x.Key, x.Value.Entry.Location, x.Value.Lease)).ToArray();
        }
        finally
        {
            _gate.Release();
        }

        foreach (var (id, location, lease) in open)
        {
            try
            {
                if (lease.ResolveOptional<IWorkspaceIndex>() is not { } index)
                    continue;
                await index.RescanInBatches(ct);
                var series = await ComputeSeries(lease, ct);
                Report(id, location.Path, series);

                await _gate.WaitAsync(ct);
                try
                {
                    // Пока сверяли, область могла быть закрыта или открыта заново.
                    if (!_disposed && _open.TryGetValue(id, out var current) && ReferenceEquals(current.Lease, lease))
                    {
                        _lastCacheReconciles[id] = DateTimeOffset.UtcNow;
                        Publish(opening: []);
                    }
                }
                finally
                {
                    _gate.Release();
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                // Одна недоступная папка не отменяет страховочную сверку остальных.
                Log.Warning(e, "Workspace {Path}: cache reconcile failed", location.Path);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_disposed)
                return;

            _disposed = true;
            foreach (var id in _watchStatuses.Keys.ToArray())
                UnsubscribeWatchStatus(id);
            lock (_formatChecksGate)
            {
                foreach (var generation in _formatChecks.Values) generation.Active = false;
                _formatChecks.Clear();
            }
            foreach (var (lease, _) in _open.Values)
                await lease.DisposeAsync();
            _open.Clear();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task Reconcile()
    {
        foreach (var entry in _desired.Where(x => x.Unsupported != null && _unsupportedReported.Add(x.Path)))
            Log.Warning("Workspace {Path} is not opened: {Reason}", entry.Path, entry.Unsupported);

        var wanted = _desired.Where(x => x.Unsupported == null).Select(x => (Entry: x, Location: x.Location)).DistinctBy(x => x.Location.Id).ToArray();
        var ids = wanted.Select(x => x.Location.Id).ToHashSet();

        foreach (var id in _open.Keys.Where(x => !ids.Contains(x)).ToArray())
        {
            Log.Information("Workspace removed from MCP: {Path}", _open[id].Entry.Path);
            UnsubscribeWatchStatus(id);
            lock (_formatChecksGate)
            {
                if (_formatChecks.Remove(id, out var generation)) generation.Active = false;
            }
            await _open[id].Lease.DisposeAsync();
            _open.Remove(id);
            _lastCacheReconciles.Remove(id);
            lock (_reported)
                _reported.Remove(id);
            lock (_formatsReported)
                _formatsReported.Remove(id);
        }
        foreach (var id in _failed.Keys.Where(x => !ids.Contains(x)).ToArray())
            _failed.Remove(id);

        Publish(opening: wanted.Where(x => !_open.ContainsKey(x.Location.Id)).Select(x => x.Location.Id).ToHashSet());

        var opened = new List<(WorkspaceLocation Location, Task<(int Old, int Newer)> FormatCheck)>();
        foreach (var (entry, location) in wanted.Where(x => !_open.ContainsKey(x.Location.Id)))
        {
            try
            {
                // Не создаём .tasker в папке, которой уже нет: открытие делает недостающие каталоги.
                if (!Directory.Exists(location.Path))
                    throw new DirectoryNotFoundException($"{location.Path} does not exist");

                // Тестовый крючок: искусственно медленное открытие области (проверка ожидания открытия в вызове MCP).
                if (int.TryParse(AppEnvironment.Get("TASKER_MCP_OPEN_DELAY_MS"), out var delay) && delay > 0)
                    await Task.Delay(delay);

                var lease = await registry.Open(location);
                _open[location.Id] = (lease, entry);
                SubscribeWatchStatus(location.Id, lease.ResolveOptional<IWorkspaceWatchStatus>());
                // Lifecycle выполнил первую полную сверку до успешного открытия области.
                _lastCacheReconciles[location.Id] = DateTimeOffset.UtcNow;
                _failed.Remove(location.Id);
                // Начинаем сразу, до публикации Open. GET /daemon/formats лишь ждёт этот single-flight task.
                var formatCheck = CheckFormats(lease, CancellationToken.None);
                lock (_formatChecksGate)
                    _formatChecks[location.Id] = new FormatState(formatCheck);
                opened.Add((location, formatCheck));
                Log.Information("Workspace available through MCP: {Path}, argument workspace=\"{Key}\" (address {Url})", location.Path, lease.Key, McpRegistration.LocalUrl(port));
            }
            catch (Exception e)
            {
                _failed[location.Id] = e.Message;
                Log.Warning("Cannot open workspace {Path}: {Error}", entry.Path, e.Message);
            }

            Publish(opening: wanted.Where(x => !_open.ContainsKey(x.Location.Id) && !_failed.ContainsKey(x.Location.Id)).Select(x => x.Location.Id).ToHashSet());
        }

        Publish(opening: []);

        // Состояние серий сообщаем после открытия, когда статус уже опубликован: сверка серий не задерживает готовность.
        foreach (var (location, formatCheck) in opened)
        {
            try
            {
                var lease = _open[location.Id].Lease;
                Report(location.Id, location.Path, await ComputeSeries(lease, CancellationToken.None));
                ReportFormats(location.Id, location.Path, await formatCheck);
            }
            catch (Exception e)
            {
                Log.Warning(e, "Workspace {Path}: cannot check the series", location.Path);
            }
        }
    }

    private void Publish(HashSet<string> opening) =>
        state.SetWorkspaces(_desired
            .Select(x => (Entry: x, Id: x.Location.Id))
            .DistinctBy(x => x.Id)
            .Select(x => x.Entry.Unsupported is { } unsupported
                ? new WorkspaceStatus(x.Entry.Kind, x.Entry.Path, WorkspaceState.Failed, null, unsupported)
                : _open.TryGetValue(x.Id, out var open)
                ? new WorkspaceStatus(x.Entry.Kind, x.Entry.Path, WorkspaceState.Open, open.Lease.Key, null,
                    _lastCacheReconciles.GetValueOrDefault(x.Id), open.Lease.ResolveOptional<IWorkspaceWatchStatus>()?.PendingEvents ?? 0)
                : _failed.TryGetValue(x.Id, out var error)
                    ? new WorkspaceStatus(x.Entry.Kind, x.Entry.Path, WorkspaceState.Failed, null, error)
                    : new WorkspaceStatus(x.Entry.Kind, x.Entry.Path, opening.Contains(x.Id) ? WorkspaceState.Opening : WorkspaceState.Failed, null, null))
            .ToArray());

    private void SubscribeWatchStatus(string id, IWorkspaceWatchStatus? watchStatus)
    {
        if (watchStatus == null)
            return;
        UnsubscribeWatchStatus(id);
        _watchStatuses[id] = watchStatus;
        watchStatus.PendingEventsChanged += ScheduleStatusRefresh;
    }

    private void UnsubscribeWatchStatus(string id)
    {
        if (_watchStatuses.Remove(id, out var watchStatus))
            watchStatus.PendingEventsChanged -= ScheduleStatusRefresh;
    }

    private void ScheduleStatusRefresh()
    {
        _statusRefresh.Signal();
    }

    private async Task RefreshStatusAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (!_disposed)
                Publish(opening: []);
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>
/// Сводит частые сигналы к последовательным запускам. Сигнал во время публикации гарантирует
/// следующий проход, включая узкое окно между последней проверкой и снятием флага running.
/// </summary>
internal sealed class CoalescingTask(Func<Task> action, Action<Exception>? onError = null, Action? afterIdleCheck = null)
{
    private readonly Action? _afterIdleCheck = afterIdleCheck;
    private int _dirty;
    private int _running;

    public void Signal()
    {
        Volatile.Write(ref _dirty, 1);
        StartIfNeeded();
    }

    private void StartIfNeeded()
    {
        if (Interlocked.Exchange(ref _running, 1) == 0)
            _ = Run();
    }

    private async Task Run()
    {
        try
        {
            while (true)
            {
                Interlocked.Exchange(ref _dirty, 0);
                try
                {
                    await action();
                }
                catch (Exception e)
                {
                    onError?.Invoke(e);
                }

                if (Volatile.Read(ref _dirty) != 0)
                    continue;

                // В тесте позволяет детерминированно подать сигнал в последнем окне перед
                // снятием running; production не передаёт этот callback.
                _afterIdleCheck?.Invoke();
                break;
            }
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
            if (Volatile.Read(ref _dirty) != 0)
                StartIfNeeded();
        }
    }
}
