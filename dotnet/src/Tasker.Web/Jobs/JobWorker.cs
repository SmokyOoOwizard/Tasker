using Autofac;
using Microsoft.Extensions.Hosting;
using Serilog;
using Tasker.Core.Jobs;

namespace Tasker.Web.Jobs;

/// <summary>
/// Фоновый воркер очереди <see cref="IJobStorage"/>: опрашивает зарегистрированные
/// <see cref="IJobHandler"/> и выполняет их задания. Обработчик должен быть идемпотентным:
/// после падения или потери аренды задание будет выполнено повторно.
/// </summary>
public sealed class JobWorker : BackgroundService
{
    private readonly ILifetimeScope _scope;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly JobWorkerOptions _options;

    public JobWorker(ILifetimeScope scope, ILogger logger, TimeProvider time, JobWorkerOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.BatchSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxAttempts);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.LeaseDuration, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.PollInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.ErrorRetryDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.InitialRetryDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxRetryDelay, options.InitialRetryDelay);
        _scope = scope;
        _logger = logger;
        _time = time;
        _options = options;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var pause = _options.PollInterval;
            try
            {
                if (await RunOnceAsync(stoppingToken) > 0)
                    pause = TimeSpan.Zero;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                _logger.Error(e, "Job worker pass failed");
                pause = _options.ErrorRetryDelay;
            }

            if (pause <= TimeSpan.Zero) continue;
            try
            {
                await Task.Delay(pause, _time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Выполнить один проход: взять пачки по каждому зарегистрированному типу и обработать их.
    /// Возвращает число заданий, для которых записан итог (выполнено, отложено или сдано).
    /// </summary>
    public async Task<int> RunOnceAsync(CancellationToken ct = default)
    {
        await using var iteration = _scope.BeginLifetimeScope();
        var storage = iteration.Resolve<IJobStorage>();
        var handlers = iteration.Resolve<IEnumerable<IJobHandler>>().ToArray();
        var duplicate = handlers.GroupBy(x => x.Type).FirstOrDefault(x => x.Count() > 1);
        if (duplicate != null)
            throw new InvalidOperationException($"Several job handlers are registered for type '{duplicate.Key}'");

        var processed = 0;
        foreach (var handler in handlers)
        {
            ct.ThrowIfCancellationRequested();
            var claim = await storage.Claim(handler.Type, _time.GetUtcNow(), _options.LeaseDuration,
                _options.BatchSize, _options.MaxAttempts, ct);
            foreach (var job in claim.GivenUp)
            {
                _logger.Error("Job {JobId} ({JobType}) gave up after {Attempts} attempts: {Error}",
                    job.Id, job.Type, job.Attempts, job.LastError);
                processed++;
            }
            processed += await ProcessAsync(storage, handler, claim.Jobs, ct);
        }
        return processed;
    }

    private async Task<int> ProcessAsync(IJobStorage storage, IJobHandler handler, ClaimedJob[] jobs, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            await ReleaseFromAsync(storage, jobs, 0);
            ct.ThrowIfCancellationRequested();
        }

        var processed = 0;
        for (var i = 0; i < jobs.Length; i++)
        {
            if (ct.IsCancellationRequested)
            {
                await ReleaseFromAsync(storage, jobs, i);
                ct.ThrowIfCancellationRequested();
            }

            var job = jobs[i];
            try
            {
                await handler.Handle(job, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                await ReleaseFromAsync(storage, jobs, i);
                throw;
            }
            catch (Exception e)
            {
                await RecordFailureAsync(storage, job, e);
                processed++;
                continue;
            }

            if (!await storage.Complete(job, CancellationToken.None))
                _logger.Warning("Job {JobId} ({JobType}) completed after its lease was lost", job.Id, job.Type);
            processed++;
        }
        return processed;
    }

    private async Task RecordFailureAsync(IJobStorage storage, ClaimedJob job, Exception failure)
    {
        var error = failure.ToString();
        if (failure is JobPermanentException || job.Attempts >= _options.MaxAttempts)
        {
            var written = await storage.Fail(job, _time.GetUtcNow(), error, ct: CancellationToken.None);
            if (written)
                _logger.Error(failure, "Job {JobId} ({JobType}) failed permanently after {Attempts} attempts",
                    job.Id, job.Type, job.Attempts);
            else
                _logger.Warning("Job {JobId} ({JobType}) failed after its lease was lost", job.Id, job.Type);
            return;
        }

        var nextAttemptAt = _time.GetUtcNow() + _options.RetryDelay(job.Attempts);
        var retried = await storage.Retry(job, nextAttemptAt, error, CancellationToken.None);
        if (retried)
            _logger.Warning(failure, "Job {JobId} ({JobType}) attempt {Attempts} failed; retry at {NextAttemptAt}",
                job.Id, job.Type, job.Attempts, nextAttemptAt);
        else
            _logger.Warning("Job {JobId} ({JobType}) failed after its lease was lost", job.Id, job.Type);
    }

    private async Task ReleaseFromAsync(IJobStorage storage, ClaimedJob[] jobs, int start)
    {
        for (var i = start; i < jobs.Length; i++)
        {
            try
            {
                if (!await storage.Release(jobs[i], _time.GetUtcNow(), ct: CancellationToken.None))
                    _logger.Warning("Job {JobId} ({JobType}) was not released because its lease was lost", jobs[i].Id, jobs[i].Type);
            }
            catch (Exception e)
            {
                _logger.Error(e, "Could not release job {JobId} ({JobType}) during shutdown", jobs[i].Id, jobs[i].Type);
            }
        }
    }
}
