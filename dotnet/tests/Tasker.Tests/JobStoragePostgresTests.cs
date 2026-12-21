using Autofac;
using Tasker.Core;
using Tasker.Core.Jobs;
using Tasker.Storage.Db;
using Tasker.Storage.Db.Configs.Tasker;
using Xunit;

namespace Tasker.Tests;

public class JobStoragePostgresTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private static IContainer Open(string connection)
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule(new DbStorageModule(new DbConfigs { PostgresConnectionString = connection }));
        return builder.Build();
    }

    [Fact]
    public async Task Lease_blocks_a_second_claim_and_stale_token_cannot_write()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        if (database is null) return;
        await using var container = Open(database.ConnectionString);
        await container.Resolve<IStorageLifecycle>().Start(default);
        await using var scope = container.BeginLifetimeScope();
        var jobs = scope.Resolve<IJobStorage>();
        await jobs.Enqueue("work", "payload", Now);

        var first = Assert.Single((await jobs.Claim("work", Now, TimeSpan.FromMinutes(1), 10, 5)).Jobs);
        Assert.Empty((await jobs.Claim("work", Now, TimeSpan.FromMinutes(1), 10, 5)).Jobs);
        var second = Assert.Single((await jobs.Claim("work", Now.AddMinutes(2), TimeSpan.FromMinutes(1), 10, 5)).Jobs);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(2, second.Attempts);
        Assert.False(await jobs.Complete(first));
        Assert.False(await jobs.Retry(first, Now.AddMinutes(3), "stale"));
        Assert.False(await jobs.Release(first, Now));
        Assert.False(await jobs.Fail(first, Now, "stale"));
        Assert.True(await jobs.Complete(second));
    }

    [Fact]
    public async Task Retry_release_fail_and_exhausted_attempts_work()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        if (database is null) return;
        await using var container = Open(database.ConnectionString);
        await container.Resolve<IStorageLifecycle>().Start(default);
        await using var scope = container.BeginLifetimeScope();
        var jobs = scope.Resolve<IJobStorage>();

        await jobs.Enqueue("work", "retry", Now);
        var retry = Assert.Single((await jobs.Claim("work", Now, TimeSpan.FromMinutes(1), 10, 2)).Jobs);
        Assert.True(await jobs.Retry(retry, Now.AddMinutes(1), "boom"));
        Assert.Empty((await jobs.Claim("work", Now, TimeSpan.FromMinutes(1), 10, 2)).Jobs);
        var released = Assert.Single((await jobs.Claim("work", Now.AddMinutes(1), TimeSpan.FromMinutes(1), 10, 2)).Jobs);
        Assert.Equal(2, released.Attempts);
        Assert.True(await jobs.Release(released, Now.AddMinutes(1)));
        var again = Assert.Single((await jobs.Claim("work", Now.AddMinutes(1), TimeSpan.FromMinutes(1), 10, 2)).Jobs);
        Assert.Equal(2, again.Attempts);
        Assert.True(await jobs.Fail(again, Now.AddMinutes(1), "permanent", erasePayload: true));
        Assert.Empty((await jobs.Claim("work", Now.AddHours(1), TimeSpan.FromMinutes(1), 10, 2)).Jobs);

        await jobs.Enqueue("last", "payload", Now);
        Assert.Single((await jobs.Claim("last", Now, TimeSpan.FromMinutes(1), 10, 1)).Jobs);
        var exhausted = await jobs.Claim("last", Now.AddMinutes(2), TimeSpan.FromMinutes(1), 10, 1);
        Assert.Empty(exhausted.Jobs);
        Assert.Single(exhausted.GivenUp);
    }

    [Fact]
    public async Task Concurrent_workers_claim_each_job_once()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        if (database is null) return;
        await using var container = Open(database.ConnectionString);
        await container.Resolve<IStorageLifecycle>().Start(default);
        const int total = 40;
        await using (var setup = container.BeginLifetimeScope())
        {
            var jobs = setup.Resolve<IJobStorage>();
            for (var i = 0; i < total; i++) await jobs.Enqueue("race", $"payload-{i}", Now);
        }

        var workers = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            await using var scope = container.BeginLifetimeScope();
            var jobs = scope.Resolve<IJobStorage>();
            var taken = new List<long>();
            while (true)
            {
                var claim = await jobs.Claim("race", Now, TimeSpan.FromMinutes(5), 4, 5);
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
}
