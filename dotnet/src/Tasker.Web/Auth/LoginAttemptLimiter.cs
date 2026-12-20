using System.Collections.Concurrent;
using Tasker.Web.Configs.Tasker;

namespace Tasker.Web.Auth;

/// <summary>
/// In-memory счётчик неудачных попыток входа и проверки текущего пароля. Считает раздельно
/// по субъекту (введённый логин или id пользователя) и по IP-адресу клиента.
/// </summary>
public sealed class LoginAttemptLimiter
{
    private readonly AuthConfigs _configs;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, Bucket> _buckets = new(StringComparer.Ordinal);
    private long _operations;

    public LoginAttemptLimiter(AuthConfigs configs, TimeProvider time)
    {
        if (configs.LoginAttemptLimit <= 0 || configs.LoginIpAttemptLimit <= 0 || configs.LoginAttemptWindow <= TimeSpan.Zero)
            throw new InvalidOperationException("Login attempt limits and window must be positive");
        _configs = configs;
        _time = time;
    }

    internal sealed class Lease
    {
        internal Lease(Bucket subject, Bucket ip)
        {
            Subject = subject;
            Ip = ip;
        }

        internal Bucket Subject { get; }
        internal Bucket Ip { get; }
        internal bool Finished { get; set; }
    }

    internal sealed class Bucket
    {
        public readonly object Sync = new();
        public DateTimeOffset ResetAt;
        public int Failures;
    }

    /// <summary>
    /// Резервирует попытку. null — лимит уже исчерпан; <paramref name="retryAfter"/> говорит, когда можно повторить.
    /// Неудачная попытка оставляет резерв в счётчике; успешная или отменённая освобождается методами ниже.
    /// </summary>
    internal Lease? TryBegin(string scope, string subject, string clientIp, out TimeSpan retryAfter)
    {
        var now = _time.GetUtcNow();
        PruneIfNeeded(now);
        var subjectKey = $"{scope}|subject|{subject}";
        var ipKey = $"{scope}|ip|{clientIp}";
        var subjectBucket = _buckets.GetOrAdd(subjectKey, _ => new Bucket());
        var ipBucket = _buckets.GetOrAdd(ipKey, _ => new Bucket());
        var subjectFirst = string.CompareOrdinal(subjectKey, ipKey) < 0;
        var first = subjectFirst ? subjectBucket : ipBucket;
        var second = subjectFirst ? ipBucket : subjectBucket;
        lock (first.Sync)
        lock (second.Sync)
        {
            var subjectRetry = RetryAfter(subjectBucket, now, _configs.LoginAttemptLimit);
            var ipRetry = RetryAfter(ipBucket, now, _configs.LoginIpAttemptLimit);
            retryAfter = subjectRetry > ipRetry ? subjectRetry : ipRetry;
            if (retryAfter > TimeSpan.Zero) return null;

            Reserve(subjectBucket, now);
            Reserve(ipBucket, now);
            return new Lease(subjectBucket, ipBucket);
        }
    }

    internal void Succeeded(Lease lease)
    {
        if (lease.Finished) return;
        lease.Finished = true;
        lock (lease.Subject.Sync)
        {
            lease.Subject.Failures = 0;
            lease.Subject.ResetAt = DateTimeOffset.MinValue;
        }
        Release(lease.Ip);
    }

    internal void Cancelled(Lease lease)
    {
        if (lease.Finished) return;
        lease.Finished = true;
        Release(lease.Subject);
        Release(lease.Ip);
    }

    private void Reserve(Bucket bucket, DateTimeOffset now)
    {
        if (bucket.Failures == 0 || bucket.ResetAt <= now)
        {
            bucket.Failures = 1;
            bucket.ResetAt = now + _configs.LoginAttemptWindow;
        }
        else
        {
            bucket.Failures++;
        }
    }

    private static TimeSpan RetryAfter(Bucket bucket, DateTimeOffset now, int limit) =>
        bucket.Failures >= limit && bucket.ResetAt > now ? bucket.ResetAt - now : TimeSpan.Zero;

    private void Release(Bucket bucket)
    {
        lock (bucket.Sync)
        {
            if (bucket.Failures > 0 && bucket.ResetAt > _time.GetUtcNow()) bucket.Failures--;
        }
    }

    private void PruneIfNeeded(DateTimeOffset now)
    {
        if ((Interlocked.Increment(ref _operations) & 0xff) != 0) return;
        foreach (var pair in _buckets)
        {
            lock (pair.Value.Sync)
            {
                if (pair.Value.ResetAt <= now) _buckets.TryRemove(pair);
            }
        }
    }
}
