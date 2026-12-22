using Autofac;
using Microsoft.EntityFrameworkCore;
using Serilog;
using Tasker.Core;
using Tasker.Core.Auth;
using Tasker.Core.Jobs;
using Tasker.Storage.Db;
using Tasker.Storage.Db.Configs.Tasker;
using Tasker.Web.Auth;
using Tasker.Web.Jobs;
using Xunit;

namespace Tasker.Tests;

public class RefreshTokenCleanupJobTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private sealed class FrozenTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static JobWorkerOptions WorkerOptions() => new()
    {
        PollInterval = TimeSpan.FromHours(1),
        ErrorRetryDelay = TimeSpan.FromSeconds(1),
        LeaseDuration = TimeSpan.FromMinutes(1),
        BatchSize = 20,
        MaxAttempts = 3,
        InitialRetryDelay = TimeSpan.FromMinutes(1),
        MaxRetryDelay = TimeSpan.FromHours(1)
    };

    [Fact]
    public async Task Queued_cleanup_deletes_only_expired_tokens()
    {
        var time = new FrozenTime(Now);
        var logger = new LoggerConfiguration().CreateLogger();
        var builder = new ContainerBuilder();
        builder.RegisterModule(new DbStorageModule(new DbConfigs()));
        builder.RegisterInstance(time).As<TimeProvider>();
        builder.RegisterInstance(logger).As<ILogger>();
        builder.RegisterType<RefreshTokenCleanupHandler>().As<IJobHandler>().InstancePerLifetimeScope();
        await using var container = builder.Build();
        await container.Resolve<IStorageLifecycle>().Start(default);
        await using (var seed = container.BeginLifetimeScope())
            await RefreshTokenCleanupTestData.SeedAsync(seed, Now);

        var scheduler = new RefreshTokenCleanupScheduler(container, time, logger,
            new RefreshTokenCleanupOptions { Interval = TimeSpan.FromHours(1), ErrorRetryDelay = TimeSpan.FromMinutes(1) });
        var worker = new JobWorker(container, logger, time, WorkerOptions());
        Assert.True(await scheduler.EnqueueOnceAsync());
        Assert.Equal(1, await worker.RunOnceAsync());

        await using var verify = container.BeginLifetimeScope();
        var tokens = verify.Resolve<IRefreshTokenStorage>();
        foreach (var hash in RefreshTokenCleanupTestData.Kept)
            Assert.NotNull(await tokens.GetByHash(hash));
        foreach (var hash in RefreshTokenCleanupTestData.Expired)
            Assert.Null(await tokens.GetByHash(hash));
    }

    [Fact]
    public async Task Scheduler_starts_immediately_and_repeats_at_the_configured_interval()
    {
        var logger = new LoggerConfiguration().CreateLogger();
        var builder = new ContainerBuilder();
        builder.RegisterModule(new DbStorageModule(new DbConfigs()));
        await using var container = builder.Build();
        await container.Resolve<IStorageLifecycle>().Start(default);
        var scheduler = new RefreshTokenCleanupScheduler(container, TimeProvider.System, logger,
            new RefreshTokenCleanupOptions { Interval = TimeSpan.FromMilliseconds(100), ErrorRetryDelay = TimeSpan.FromMilliseconds(100) });

        await scheduler.StartAsync(CancellationToken.None);
        try
        {
            var repeated = false;
            for (var i = 0; i < 100; i++)
            {
                await using var scope = container.BeginLifetimeScope();
                if (await scope.Resolve<AppDbContext>().Jobs.CountAsync(x => x.Type == RefreshTokenCleanup.JobType) >= 2)
                {
                    repeated = true;
                    break;
                }
                await Task.Delay(50);
            }
            Assert.True(repeated);
        }
        finally
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await scheduler.StopAsync(stop.Token);
        }
    }
}
