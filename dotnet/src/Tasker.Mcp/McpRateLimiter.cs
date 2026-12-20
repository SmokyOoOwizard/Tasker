using System.Collections.Concurrent;
using Tasker.Mcp.Configs.Tasker;

namespace Tasker.Mcp;

/// <summary>Сервер: ограничение частоты HTTP-запросов к /mcp по id агента из токена.</summary>
public sealed class McpRateLimiter
{
    private readonly McpConfigs _configs;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.Ordinal);
    private long _operations;

    public McpRateLimiter(McpConfigs configs, TimeProvider time)
    {
        if (configs.RateLimit <= 0 || configs.RateWindow <= TimeSpan.Zero)
            throw new InvalidOperationException("MCP rate limit and window must be positive");
        _configs = configs;
        _time = time;
    }

    private sealed class Window
    {
        public readonly object Sync = new();
        public DateTimeOffset ResetAt;
        public int Count;
    }

    internal bool TryAcquire(string agentId, out TimeSpan retryAfter)
    {
        var now = _time.GetUtcNow();
        PruneIfNeeded(now);
        var window = _windows.GetOrAdd(agentId, _ => new Window());
        lock (window.Sync)
        {
            if (window.ResetAt <= now)
            {
                window.ResetAt = now + _configs.RateWindow;
                window.Count = 0;
            }
            if (window.Count >= _configs.RateLimit)
            {
                retryAfter = window.ResetAt - now;
                return false;
            }
            window.Count++;
            retryAfter = default;
            return true;
        }
    }

    private void PruneIfNeeded(DateTimeOffset now)
    {
        if ((Interlocked.Increment(ref _operations) & 0xff) != 0) return;
        foreach (var pair in _windows)
        {
            lock (pair.Value.Sync)
            {
                if (pair.Value.ResetAt <= now) _windows.TryRemove(pair);
            }
        }
    }
}
