using Microsoft.EntityFrameworkCore;
using Tasker.Core.Jobs;
using Tasker.Storage.Db.Models;

namespace Tasker.Storage.Db.Storages;

internal class JobStorage(AppDbContext context) : IJobStorage
{
    private const int MaxTypeLength = 100;

    public async Task Enqueue(string type, string payload, DateTimeOffset now, DateTimeOffset? nextAttemptAt = null, CancellationToken ct = default)
    {
        ValidateType(type);
        ArgumentNullException.ThrowIfNull(payload);
        context.Jobs.Add(new JobDbModel
        {
            Type = type,
            Payload = payload,
            CreatedAt = DbTime.ToDb(now),
            NextAttemptAt = DbTime.ToDb(nextAttemptAt ?? now)
        });
        await context.SaveChangesAsync(ct);
    }

    public async Task<JobClaim> Claim(string type, DateTimeOffset now, TimeSpan lease, int limit, int maxAttempts, CancellationToken ct = default)
    {
        ValidateType(type);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttempts);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lease, TimeSpan.Zero);

        var nowDb = DbTime.ToDb(now);
        var lockedUntilDb = DbTime.ToDb(now + lease);
        // Кандидаты читаются без блокировки строк, а UPDATE ниже повторяет условие готовности:
        // если задание успел взять другой воркер, обновится 0 строк и мы его пропустим.
        var candidates = await context.Jobs
            .AsNoTracking()
            .Where(x => x.Type == type && x.FaultedAt == null && x.NextAttemptAt <= nowDb
                && (x.LockedUntil == null || x.LockedUntil < nowDb))
            .OrderBy(x => x.NextAttemptAt)
            .ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.Payload, x.Attempts })
            .Take(limit)
            .ToArrayAsync(ct);

        var jobs = new List<ClaimedJob>();
        var givenUp = new List<AbandonedJob>();
        foreach (var candidate in candidates)
        {
            var due = context.Jobs.Where(x => x.Id == candidate.Id && x.Type == type && x.FaultedAt == null
                && x.Attempts == candidate.Attempts && x.NextAttemptAt <= nowDb
                && (x.LockedUntil == null || x.LockedUntil < nowDb));

            if (candidate.Attempts >= maxAttempts)
            {
                var error = "Attempts exhausted: the previous attempt did not record an outcome";
                var updated = await due.ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.FaultedAt, nowDb)
                    .SetProperty(x => x.LockedUntil, (DateTime?)null)
                    .SetProperty(x => x.LockToken, (Guid?)null)
                    .SetProperty(x => x.LastError, x => x.LastError ?? error), ct);
                if (updated > 0)
                {
                    var lastError = await context.Jobs.AsNoTracking().Where(x => x.Id == candidate.Id)
                        .Select(x => x.LastError).SingleOrDefaultAsync(ct);
                    givenUp.Add(new AbandonedJob(candidate.Id, type, candidate.Payload, candidate.Attempts, lastError));
                }
                continue;
            }

            var token = Guid.NewGuid();
            var taken = await due.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.LockedUntil, lockedUntilDb)
                .SetProperty(x => x.LockToken, token)
                .SetProperty(x => x.Attempts, x => x.Attempts + 1), ct);
            if (taken == 1)
                jobs.Add(new ClaimedJob(candidate.Id, type, candidate.Payload, candidate.Attempts + 1, token));
        }

        return new JobClaim(jobs.ToArray(), givenUp.ToArray());
    }

    public async Task<bool> Complete(ClaimedJob job, CancellationToken ct = default) =>
        await Locked(job).ExecuteDeleteAsync(ct) == 1;

    public async Task<bool> Retry(ClaimedJob job, DateTimeOffset nextAttemptAt, string error, CancellationToken ct = default) =>
        await Locked(job).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.NextAttemptAt, DbTime.ToDb(nextAttemptAt))
            .SetProperty(x => x.LockedUntil, (DateTime?)null)
            .SetProperty(x => x.LockToken, (Guid?)null)
            .SetProperty(x => x.LastError, error), ct) == 1;

    public async Task<bool> Release(ClaimedJob job, DateTimeOffset nextAttemptAt, string? error = null, CancellationToken ct = default)
    {
        var query = Locked(job);
        var next = DbTime.ToDb(nextAttemptAt);
        var updated = error == null
            ? await query.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.NextAttemptAt, next)
                .SetProperty(x => x.LockedUntil, (DateTime?)null)
                .SetProperty(x => x.LockToken, (Guid?)null)
                .SetProperty(x => x.Attempts, x => x.Attempts - 1), ct)
            : await query.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.NextAttemptAt, next)
                .SetProperty(x => x.LockedUntil, (DateTime?)null)
                .SetProperty(x => x.LockToken, (Guid?)null)
                .SetProperty(x => x.Attempts, x => x.Attempts - 1)
                .SetProperty(x => x.LastError, error), ct);
        return updated == 1;
    }

    public async Task<bool> Fail(ClaimedJob job, DateTimeOffset now, string error, bool erasePayload = false, CancellationToken ct = default)
    {
        var faultedAt = DbTime.ToDb(now);
        var query = Locked(job);
        var updated = erasePayload
            ? await query.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.FaultedAt, faultedAt)
                .SetProperty(x => x.LockedUntil, (DateTime?)null)
                .SetProperty(x => x.LockToken, (Guid?)null)
                .SetProperty(x => x.LastError, error)
                .SetProperty(x => x.Payload, ""), ct)
            : await query.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.FaultedAt, faultedAt)
                .SetProperty(x => x.LockedUntil, (DateTime?)null)
                .SetProperty(x => x.LockToken, (Guid?)null)
                .SetProperty(x => x.LastError, error), ct);
        return updated == 1;
    }

    private IQueryable<JobDbModel> Locked(ClaimedJob job) =>
        context.Jobs.Where(x => x.Id == job.Id && x.LockToken == job.LockToken);

    private static void ValidateType(string type)
    {
        if (string.IsNullOrWhiteSpace(type))
            throw new ArgumentException("Job type must not be empty", nameof(type));
        if (type.Length > MaxTypeLength)
            throw new ArgumentException($"Job type must be at most {MaxTypeLength} characters", nameof(type));
    }
}
