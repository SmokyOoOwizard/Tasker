using Autofac;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Tasker.Core;
using Tasker.Core.Jobs;
using Tasker.Core.TaskSeries;
using Tasker.Storage.Db;
using Tasker.Storage.Db.Configs.Tasker;
using Xunit;

namespace Tasker.Tests;

public class JobStorageTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"tasker-jobs-{Guid.NewGuid():N}.db");
    private IContainer _container = null!;

    public async Task InitializeAsync()
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule(new DbStorageModule(new DbConfigs { SqliteFile = _file }));
        _container = builder.Build();
        await _container.Resolve<IStorageLifecycle>().Start(default);
    }

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_file);
    }

    private async Task With(Func<IJobStorage, Task> action)
    {
        await using var scope = _container.BeginLifetimeScope();
        await action(scope.Resolve<IJobStorage>());
    }

    [Fact]
    public async Task Claim_takes_only_due_jobs_in_order_and_lease_makes_them_exclusive()
    {
        await With(async jobs =>
        {
            await jobs.Enqueue("work", "future", Now, Now.AddHours(1));
            await jobs.Enqueue("work", "due-1", Now);
            await jobs.Enqueue("work", "due-2", Now);
            await jobs.Enqueue("other", "other", Now);

            var first = await jobs.Claim("work", Now, TimeSpan.FromMinutes(1), 2, 5);
            Assert.Equal(["due-1", "due-2"], first.Jobs.Select(x => x.Payload));
            Assert.All(first.Jobs, x => Assert.Equal(1, x.Attempts));
            Assert.Equal(2, first.Jobs.Select(x => x.Id).Distinct().Count());

            var blocked = await jobs.Claim("work", Now.AddSeconds(30), TimeSpan.FromMinutes(1), 10, 5);
            Assert.Empty(blocked.Jobs);

            var afterLease = await jobs.Claim("work", Now.AddMinutes(2), TimeSpan.FromMinutes(1), 10, 5);
            Assert.Equal(["due-1", "due-2"], afterLease.Jobs.Select(x => x.Payload));
            Assert.All(afterLease.Jobs, x => Assert.Equal(2, x.Attempts));
            Assert.DoesNotContain(afterLease.Jobs, x => first.Jobs.Any(y => y.LockToken == x.LockToken));
            foreach (var job in afterLease.Jobs) Assert.True(await jobs.Complete(job));

            var future = await jobs.Claim("work", Now.AddHours(1), TimeSpan.FromMinutes(1), 10, 5);
            Assert.Equal(["future"], future.Jobs.Select(x => x.Payload));
        });
    }

    [Fact]
    public async Task Stale_attempt_cannot_complete_retry_release_or_fail()
    {
        await With(async jobs =>
        {
            await jobs.Enqueue("work", "payload", Now);
            var first = Assert.Single((await jobs.Claim("work", Now, TimeSpan.FromMinutes(1), 10, 5)).Jobs);
            var second = Assert.Single((await jobs.Claim("work", Now.AddMinutes(2), TimeSpan.FromMinutes(1), 10, 5)).Jobs);
            Assert.Equal(first.Id, second.Id);
            Assert.NotEqual(first.LockToken, second.LockToken);

            Assert.False(await jobs.Complete(first));
            Assert.False(await jobs.Retry(first, Now.AddMinutes(3), "stale"));
            Assert.False(await jobs.Release(first, Now));
            Assert.False(await jobs.Fail(first, Now, "stale"));

            await using var scope = _container.BeginLifetimeScope();
            var row = await scope.Resolve<AppDbContext>().Jobs.AsNoTracking().SingleAsync();
            Assert.Equal(second.LockToken, row.LockToken);
            Assert.Equal(2, row.Attempts);
            Assert.True(await jobs.Complete(second));
            Assert.Empty((await jobs.Claim("work", Now.AddMinutes(10), TimeSpan.FromMinutes(1), 10, 5)).Jobs);
        });
    }

    [Fact]
    public async Task Retry_preserves_attempt_and_saves_error_until_next_attempt()
    {
        await With(async jobs =>
        {
            await jobs.Enqueue("work", "payload", Now);
            var first = Assert.Single((await jobs.Claim("work", Now, TimeSpan.FromMinutes(1), 10, 5)).Jobs);
            Assert.True(await jobs.Retry(first, Now.AddMinutes(5), "boom"));

            Assert.Empty((await jobs.Claim("work", Now, TimeSpan.FromMinutes(1), 10, 5)).Jobs);
            var retried = Assert.Single((await jobs.Claim("work", Now.AddMinutes(5), TimeSpan.FromMinutes(1), 10, 5)).Jobs);
            Assert.Equal(first.Id, retried.Id);
            Assert.Equal(2, retried.Attempts);
            Assert.Equal("boom", (await JobRow(retried.Id)).LastError);
        });
    }

    [Fact]
    public async Task Release_returns_attempt_and_fail_marks_faulted_and_can_erase_payload()
    {
        await With(async jobs =>
        {
            await jobs.Enqueue("work", "secret", Now);
            var first = Assert.Single((await jobs.Claim("work", Now, TimeSpan.FromMinutes(1), 10, 5)).Jobs);
            Assert.True(await jobs.Release(first, Now, "busy"));

            var second = Assert.Single((await jobs.Claim("work", Now, TimeSpan.FromMinutes(1), 10, 5)).Jobs);
            Assert.Equal(first.Id, second.Id);
            Assert.Equal(1, second.Attempts);
            Assert.True(await jobs.Fail(second, Now.AddSeconds(1), "permanent", erasePayload: true));

            Assert.Empty((await jobs.Claim("work", Now.AddHours(1), TimeSpan.FromMinutes(1), 10, 5)).Jobs);
            var row = await JobRow(second.Id);
            Assert.NotNull(row.FaultedAt);
            Assert.Equal("permanent", row.LastError);
            Assert.Equal("", row.Payload);
            Assert.Null(row.LockToken);
            Assert.Null(row.LockedUntil);
        });
    }

    [Fact]
    public async Task Expired_last_attempt_is_given_up_during_claim()
    {
        await With(async jobs =>
        {
            await jobs.Enqueue("work", "payload", Now);
            var first = Assert.Single((await jobs.Claim("work", Now, TimeSpan.FromMinutes(1), 10, 1)).Jobs);
            var result = await jobs.Claim("work", Now.AddMinutes(2), TimeSpan.FromMinutes(1), 10, 1);
            Assert.Empty(result.Jobs);
            var givenUp = Assert.Single(result.GivenUp);
            Assert.Equal(first.Id, givenUp.Id);
            Assert.Equal(1, givenUp.Attempts);
            Assert.NotNull(givenUp.LastError);
            Assert.Empty((await jobs.Claim("work", Now.AddHours(1), TimeSpan.FromMinutes(1), 10, 1)).Jobs);
        });
    }

    [Fact]
    public async Task Enqueue_participates_in_the_current_transaction()
    {
        await using (var scope = _container.BeginLifetimeScope())
        {
            var jobs = scope.Resolve<IJobStorage>();
            var writes = scope.Resolve<IWriteScope>();
            await Assert.ThrowsAsync<InvalidOperationException>(() => writes.Exclusive(Guid.NewGuid(), async () =>
            {
                await jobs.Enqueue("work", "rolled-back", Now);
                return await Task.FromException<bool>(new InvalidOperationException("rollback"));
            }));
        }

        await With(async jobs =>
        {
            Assert.Empty((await jobs.Claim("work", Now, TimeSpan.FromMinutes(1), 10, 5)).Jobs);
        });
    }

    [Fact]
    public async Task Concurrent_workers_claim_each_job_once()
    {
        const int total = 24;
        await With(async jobs =>
        {
            for (var i = 0; i < total; i++) await jobs.Enqueue("race", $"payload-{i}", Now);
        });

        var workers = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            await using var scope = _container.BeginLifetimeScope();
            var jobs = scope.Resolve<IJobStorage>();
            var taken = new List<long>();
            while (true)
            {
                var claim = await jobs.Claim("race", Now, TimeSpan.FromMinutes(5), 3, 5);
                if (claim.Jobs.Length == 0) break;
                foreach (var job in claim.Jobs)
                {
                    taken.Add(job.Id);
                    Assert.True(await jobs.Complete(job));
                }
            }
            return taken;
        })).ToArray();

        var ids = (await Task.WhenAll(workers)).SelectMany(x => x).ToArray();
        Assert.Equal(total, ids.Length);
        Assert.Equal(total, ids.Distinct().Count());
    }

    private async Task<Tasker.Storage.Db.Models.JobDbModel> JobRow(long id)
    {
        await using var scope = _container.BeginLifetimeScope();
        return await scope.Resolve<AppDbContext>().Jobs.AsNoTracking().SingleAsync(x => x.Id == id);
    }
}
