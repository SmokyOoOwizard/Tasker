using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Serilog;
using Tasker.Core.Locks;
using Tasker.Core.Projects;
using Tasker.Core.Workspace;

namespace Tasker.Web.Workspaces;

/// <summary>
/// Уведомления об изменениях данных сервера. Один экземпляр на процесс: события приходят от записей,
/// выполненных через хранилище этого процесса (REST и MCP), и не попадают к другим экземплярам сервера —
/// при нескольких экземплярах нужны липкие сессии или внешний транспорт (пока не реализован).
/// <para>
/// События не содержат данных сущности — только вид, проект и id (см. <see cref="WorkspaceChange"/>):
/// клиент по ним перечитывает нужное. Одинаковые события за <see cref="Debounce"/> склеиваются.
/// Подписка <c>workspaceChanges</c> получает только проекты, доступные пользователю (см. <see cref="ServerProjectChangeFilter"/>).
/// </para>
/// </summary>
public sealed class ServerWorkspaceEvents : IWorkspaceChangeSink, IDisposable
{
    internal static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(150);

    private sealed record Subscription(
        Channel<WorkspaceChange> Channel,
        Func<WorkspaceChange, CancellationToken, ValueTask<bool>> Allowed);

    private readonly ConcurrentDictionary<Subscription, byte> _subscribers = new();
    private readonly object _gate = new();
    private readonly HashSet<WorkspaceChange> _pending = new();
    private readonly Timer _flush;
    private bool _disposed;

    public ServerWorkspaceEvents()
    {
        _flush = new Timer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public void Publish(WorkspaceChange change)
    {
        // Автор — из AsyncLocal текущего запроса (middleware REST/MCP): берём его до того,
        // как таймер склейки потеряет контекст запроса. У фоновых записей автора нет.
        if (change.Author == null && ChangeAuthor.Current is { } author)
            change = change with { Author = author };

        lock (_gate)
        {
            if (_disposed)
                return;
            _pending.Add(change);
            _flush.Change(Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Поток изменений, прошедших проверку <paramref name="allowed"/>. Проверка выполняется для каждого
    /// события, перед отдачей подписчику, — так потеря доступа перестаёт присылать чужие id.
    /// </summary>
    public IAsyncEnumerable<WorkspaceChange> Watch(
        Func<WorkspaceChange, CancellationToken, ValueTask<bool>> allowed, CancellationToken ct = default)
    {
        var channel = Channel.CreateBounded<WorkspaceChange>(new BoundedChannelOptions(1000)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });

        var subscription = new Subscription(channel, allowed);
        _subscribers.TryAdd(subscription, 0);
        var registration = ct.Register(() => _subscribers.TryRemove(subscription, out _));
        return Read(subscription, registration, ct);
    }

    private async IAsyncEnumerable<WorkspaceChange> Read(
        Subscription subscription,
        CancellationTokenRegistration registration,
        [EnumeratorCancellation] CancellationToken ct)
    {
        try
        {
            while (true)
            {
                WorkspaceChange change;
                try
                {
                    change = await subscription.Channel.Reader.ReadAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    yield break;
                }

                bool allowed;
                try
                {
                    allowed = await subscription.Allowed(change, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    yield break;
                }
                catch (Exception e)
                {
                    // Fail closed: если доступ проверить не удалось, событие не отдаём.
                    Log.Warning(e, "Server workspace change dropped: project access check failed");
                    allowed = false;
                }

                if (allowed)
                    yield return change;
            }
        }
        finally
        {
            _subscribers.TryRemove(subscription, out _);
            await registration.DisposeAsync();
            subscription.Channel.Writer.TryComplete();
        }
    }

    private void Flush()
    {
        WorkspaceChange[] changes;
        lock (_gate)
        {
            if (_pending.Count == 0)
                return;
            changes = _pending.ToArray();
            _pending.Clear();
        }

        foreach (var subscriber in _subscribers.Keys)
            foreach (var change in changes)
                subscriber.Channel.Writer.TryWrite(change);
    }

    public void Dispose()
    {
        Subscription[] all;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _pending.Clear();
        }

        _flush.Dispose();
        all = _subscribers.Keys.ToArray();
        _subscribers.Clear();
        foreach (var subscriber in all)
            subscriber.Channel.Writer.TryComplete();
    }
}

/// <summary>
/// Фильтр подписки сервера: событие проекта отдаётся, только если у текущего пользователя есть к нему доступ.
/// Доступ проверяется на каждом событии (не только при подписке) — снятие участия или удаление проекта
/// перестаёт присылать его дальнейшие изменения. Проект, который был доступен, но доступ пропал,
/// получает последнее событие вида <c>project</c>, чтобы интерфейс убрал его из списка.
/// </summary>
internal sealed class ServerProjectChangeFilter
{
    private readonly IProjectAccess _access;
    private readonly bool _allProjects;
    private readonly HashSet<Guid> _known = [];

    public ServerProjectChangeFilter(IProjectAccess access, Guid[]? visible)
    {
        _access = access;
        _allProjects = visible == null;
        if (visible != null)
            _known.UnionWith(visible);
    }

    public async ValueTask<bool> Allows(WorkspaceChange change, CancellationToken ct)
    {
        if (_allProjects)
            return true;
        if (change.ProjectId is not { } projectId)
            return false;

        if (await _access.CanAccess(projectId, ct))
        {
            _known.Add(projectId);
            return true;
        }

        // Доступ пропал (участника убрали или проект удалили): последнее событие проекта
        // пропускаем, чтобы клиент мог убрать его из списка, и забываем проект.
        if (change.Entity == "project" && _known.Remove(projectId))
            return true;

        _known.Remove(projectId);
        return false;
    }
}
