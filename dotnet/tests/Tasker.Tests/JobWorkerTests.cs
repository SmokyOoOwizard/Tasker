using Autofac;
using Microsoft.EntityFrameworkCore;
using Serilog;
using Tasker.Core;
using Tasker.Core.Jobs;
using Tasker.Storage.Db;
using Tasker.Storage.Db.Configs.Tasker;
using Tasker.Storage.Db.Models;
using Tasker.Web.Jobs;
using Xunit;

namespace Tasker.Tests;

public class JobWorkerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Handler(string type, Func<ClaimedJob, CancellationToken, Task> handle) : IJobHandler
    {
        public string Type { get; } = type;
        public List<ClaimedJob> Received { get; } = [];

        public Task Handle(ClaimedJob job, CancellationToken ct)
        {
            Received.Add(job);
            return handle(job, ct);
        }
    }

    private sealed class Env : IAsyncDisposable
    {
        private Env(IContainer container, JobWorker worker)
        {
            Container = container;
            Worker = worker;
        }

        public IContainer Container { get; }
        public JobWorker Worker { get; }

        public static async Task<Env> StartAsync(TimeProvider time, JobWorkerOptions options, params IJobHandler[] handlers)
        {
            var builder = new ContainerBuilder();
            builder.RegisterModule(new DbStorageModule(new DbConfigs()));
            foreach (var handler in handlers) builder.RegisterInstance(handler).As<IJobHandler>();
            var container = builder.Build();
            await container.Resolve<IStorageLifecycle>().Start(default);
            var worker = new JobWorker(container, new LoggerConfiguration().CreateLogger(), time, options);
            return new Env(container, worker);
        }

        public async Task WithStorage(Func<IJobStorage, Task> action)
        {
            await using var scope = Container.BeginLifetimeScope();
            await action(scope.Resolve<IJobStorage>());
        }

        public async Task<T> WithStorage<T>(Func<IJobStorage, Task<T>> action)
        {
            await using var scope = Container.BeginLifetimeScope();
            return await action(scope.Resolve<IJobStorage>());
        }

        public async Task<JobDbModel> SingleJob()
        {
            await using var scope = Container.BeginLifetimeScope();
            return await scope.Resolve<AppDbContext>().Jobs.AsNoTracking().SingleAsync();
        }

        public async ValueTask DisposeAsync() => await Container.DisposeAsync();
    }

    private static JobWorkerOptions Options(int maxAttempts = 3, TimeSpan? poll = null, int batchSize = 20) => new()
    {
        PollInterval = poll ?? TimeSpan.FromHours(1),
        ErrorRetryDelay = TimeSpan.FromSeconds(1),
        LeaseDuration = TimeSpan.FromMinutes(1),
        BatchSize = batchSize,
        MaxAttempts = maxAttempts,
        InitialRetryDelay = TimeSpan.FromMinutes(1),
        MaxRetryDelay = TimeSpan.FromHours(1)
    };

    [Fact]
    public async Task Run_once_handles_a_job_and_removes_it_from_the_queue()
    {
        var clock = new ManualClock(Now);
        var handler = new Handler("ok", (_, _) => Task.CompletedTask);
        await using var env = await Env.StartAsync(clock, Options(), handler);
        await env.WithStorage(jobs => jobs.Enqueue("ok", "hello", Now));

        Assert.Equal(1, await env.Worker.RunOnceAsync());
        Assert.Equal("hello", Assert.Single(handler.Received).Payload);
        Assert.Empty((await env.WithStorage(jobs => jobs.Claim("ok", Now, TimeSpan.FromMinutes(1), 10, 3))).Jobs);
    }

    [Fact]
    public async Task Failure_retries_with_backoff_then_fails_after_max_attempts()
    {
        var clock = new ManualClock(Now);
        var handler = new Handler("fail", (_, _) => throw new InvalidOperationException("boom"));
        await using var env = await Env.StartAsync(clock, Options(maxAttempts: 2), handler);
        await env.WithStorage(jobs => jobs.Enqueue("fail", "payload", Now));

        Assert.Equal(1, await env.Worker.RunOnceAsync());
        var retried = await env.SingleJob();
        Assert.Equal(1, retried.Attempts);
        Assert.Null(retried.FaultedAt);
        Assert.Equal(Now.AddMinutes(1).UtcDateTime, retried.NextAttemptAt);
        Assert.Null(retried.LockToken);
        Assert.Contains("boom", retried.LastError);

        Assert.Equal(0, await env.Worker.RunOnceAsync());
        clock.Now = Now.AddMinutes(1);
        Assert.Equal(1, await env.Worker.RunOnceAsync());
        var failed = await env.SingleJob();
        Assert.Equal(2, failed.Attempts);
        Assert.Equal(clock.Now.UtcDateTime, failed.FaultedAt);
        Assert.Null(failed.LockToken);
        Assert.Empty((await env.WithStorage(jobs => jobs.Claim("fail", clock.Now.AddHours(1), TimeSpan.FromMinutes(1), 10, 2))).Jobs);
    }

    [Fact]
    public async Task Permanent_failure_faults_a_job_before_the_attempt_limit()
    {
        var clock = new ManualClock(Now);
        var handler = new Handler("permanent", (_, _) => throw new JobPermanentException("bad payload"));
        await using var env = await Env.StartAsync(clock, Options(maxAttempts: 5), handler);
        await env.WithStorage(jobs => jobs.Enqueue("permanent", "payload", Now));

        Assert.Equal(1, await env.Worker.RunOnceAsync());
        var row = await env.SingleJob();
        Assert.Equal(1, row.Attempts);
        Assert.Equal(Now.UtcDateTime, row.FaultedAt);
        Assert.Contains("bad payload", row.LastError);
    }

    [Fact]
    public async Task Cancellation_releases_the_current_and_remaining_claimed_jobs_without_spending_attempts()
    {
        var clock = new ManualClock(Now);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new Handler("cancel", async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        });
        await using var env = await Env.StartAsync(clock, Options(batchSize: 2), handler);
        await env.WithStorage(async jobs =>
        {
            await jobs.Enqueue("cancel", "first", Now);
            await jobs.Enqueue("cancel", "second", Now);
        });

        using var cancellation = new CancellationTokenSource();
        var pass = env.Worker.RunOnceAsync(cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pass);

        var reclaim = await env.WithStorage(jobs => jobs.Claim("cancel", Now, TimeSpan.FromMinutes(1), 10, 5));
        Assert.Equal(2, reclaim.Jobs.Length);
        Assert.All(reclaim.Jobs, x => Assert.Equal(1, x.Attempts));
        Assert.Equal(["first", "second"], reclaim.Jobs.Select(x => x.Payload).Order().ToArray());
    }

    [Fact]
    public async Task Background_service_executes_jobs_and_cancels_on_stop()
    {
        var handled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new Handler("loop", (_, _) =>
        {
            handled.TrySetResult();
            return Task.CompletedTask;
        });
        await using var env = await Env.StartAsync(TimeProvider.System, Options(poll: TimeSpan.FromMilliseconds(10)), handler);
        await env.WithStorage(jobs => jobs.Enqueue("loop", "payload", DateTimeOffset.UtcNow));

        await env.Worker.StartAsync(CancellationToken.None);
        await handled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var stopTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await env.Worker.StopAsync(stopTimeout.Token);
        Assert.True(env.Worker.ExecuteTask!.IsCompleted);
        Assert.Single(handler.Received);
    }
}
