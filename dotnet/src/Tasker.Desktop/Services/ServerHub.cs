using Tasker.Desktop.Models;

namespace Tasker.Desktop.Services;

/// <summary>
/// Owns every added server: the persisted profile registry, per-server sessions and
/// per-server workspace connections (each with its own client and caches, so live updates
/// and caches never mix between sources).
/// </summary>
public sealed class ServerHub : IAsyncDisposable
{
    private readonly IServerTokenStore _tokens;
    private readonly Func<ServerProfile, IServerTokenStore, TaskerServerSession>? _sessionFactory;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public ServerHub(
        IServerTokenStore? tokens = null,
        Func<ServerProfile, IServerTokenStore, TaskerServerSession>? sessionFactory = null)
    {
        _tokens = tokens ?? new FileServerTokenStore();
        _sessionFactory = sessionFactory;
    }

    public IServerTokenStore Tokens => _tokens;

    public IReadOnlyCollection<ServerProfile> Profiles =>
        _entries.Values.Select(entry => entry.Profile).ToArray();

    public bool Contains(string serverId) => _entries.ContainsKey(serverId);

    public ServerProfile? Find(string serverId) =>
        _entries.TryGetValue(serverId, out var entry) ? entry.Profile : null;

    /// <summary>Adds or updates a server profile. A changed URL starts a fresh session/client.</summary>
    public void Upsert(ServerProfile profile)
    {
        if (_entries.TryGetValue(profile.Id, out var existing))
        {
            if (string.Equals(existing.Profile.Url, profile.Url, StringComparison.Ordinal))
            {
                existing.Profile = profile;
                existing.Session?.UpdateProfile(profile);
                return;
            }

            DisposeEntry(existing);
            _tokens.RemoveRefreshToken(profile.Id);
        }

        _entries[profile.Id] = new Entry { Profile = profile };
    }

    public bool Remove(string serverId)
    {
        if (!_entries.Remove(serverId, out var entry))
        {
            return false;
        }

        DisposeEntry(entry);
        _tokens.RemoveRefreshToken(serverId);
        return true;
    }

    public TaskerServerSession GetOrCreateSession(string serverId)
    {
        var entry = GetEntry(serverId);
        entry.Session ??= _sessionFactory is not null
            ? _sessionFactory(entry.Profile, _tokens)
            : new TaskerServerSession(entry.Profile, _tokens);
        return entry.Session;
    }

    public TaskerWorkspaceConnection GetOrCreateConnection(string serverId)
    {
        var entry = GetEntry(serverId);
        if (entry.Connection is null)
        {
            var session = GetOrCreateSession(serverId);
            entry.Connection = new TaskerWorkspaceConnection(session);
        }

        return entry.Connection;
    }

    /// <summary>Connection for a synthetic workspace key, or null when the server was removed.</summary>
    public TaskerWorkspaceConnection? ConnectionForKey(string workspaceKey)
    {
        return ServerKeys.TryParse(workspaceKey, out var serverId) && _entries.ContainsKey(serverId)
            ? GetOrCreateConnection(serverId)
            : null;
    }

    /// <summary>
    /// Probes an address before the server is added. Uses the hub's transport factory so the
    /// wizard is testable without real network access.
    /// </summary>
    public async Task<ServerHealthResult> ProbeAddressAsync(
        string url,
        CancellationToken cancellationToken = default)
    {
        if (_sessionFactory is null)
        {
            return await TaskerServerSession.ProbeHealthAsync(url, cancellationToken).ConfigureAwait(false);
        }

        var probeProfile = new ServerProfile
        {
            Id = "__probe__",
            Name = string.Empty,
            Url = url,
        };
        var session = _sessionFactory(probeProfile, _tokens);
        try
        {
            return await session.ProbeHealthAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Health probe plus session refresh used by the «Серверы» screen.</summary>
    public async Task<ServerHealthResult> ProbeAsync(string serverId, CancellationToken cancellationToken = default)
    {
        GetEntry(serverId);
        var session = GetOrCreateSession(serverId);
        var health = await session.ProbeHealthAsync(cancellationToken).ConfigureAwait(false);
        if (!health.IsReachable || !health.IsTaskerServer)
        {
            session.MarkOffline();
            return health;
        }

        session.MarkReachable();
        if (session.HasStoredSession && session.State != ServerSessionState.Ready)
        {
            await session.EnsureSessionAsync(cancellationToken).ConfigureAwait(false);
        }

        return health;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var entry in _entries.Values)
        {
            DisposeEntry(entry);
        }

        _entries.Clear();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    private Entry GetEntry(string serverId)
    {
        return _entries.TryGetValue(serverId, out var entry)
            ? entry
            : throw new InvalidOperationException($"Server '{serverId}' is not registered");
    }

    private static void DisposeEntry(Entry entry)
    {
        if (entry.Connection is { } connection)
        {
            _ = connection.DisposeAsync();
            entry.Connection = null;
        }

        if (entry.Session is { } session)
        {
            _ = session.DisposeAsync();
            entry.Session = null;
        }
    }

    private sealed class Entry
    {
        public ServerProfile Profile { get; set; } = new();

        public TaskerServerSession? Session { get; set; }

        public TaskerWorkspaceConnection? Connection { get; set; }
    }
}
