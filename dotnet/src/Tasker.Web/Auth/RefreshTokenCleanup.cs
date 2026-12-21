using Autofac;
using Microsoft.Extensions.Hosting;
using Serilog;
using Tasker.Core.Auth;
using Tasker.Core.Jobs;

namespace Tasker.Web.Auth;

/// <summary>Периодическая уборка истёкших refresh-токенов через очередь заданий.</summary>
public static class RefreshTokenCleanup
{
    public const string JobType = "auth.refresh-token-cleanup";
}

public sealed record RefreshTokenCleanupOptions
{
    /// <summary>Как часто ставить задание очистки; первый проход — сразу при старте сервера.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromDays(1);

    /// <summary>Пауза после ошибки постановки задания (например, БД временно недоступна).</summary>
    public TimeSpan ErrorRetryDelay { get; init; } = TimeSpan.FromHours(1);
}

/// <summary>Обработчик задания очистки. Повторная доставка безопасна: удаление идемпотентно.</summary>
public sealed class RefreshTokenCleanupHandler(IRefreshTokenStorage tokens, TimeProvider time, ILogger logger) : IJobHandler
{
    public string Type => RefreshTokenCleanup.JobType;

    public async Task Handle(ClaimedJob job, CancellationToken ct)
    {
        var deleted = await tokens.DeleteExpired(time.GetUtcNow(), ct);
        if (deleted > 0)
            logger.Information("Deleted {Count} expired refresh tokens", deleted);
    }
}

/// <summary>
/// Ставит задание очистки сразу при старте и далее раз в сутки. Само удаление выполняет
/// <see cref="RefreshTokenCleanupHandler"/> через общий <see cref="IJobStorage"/>.
/// </summary>
public sealed class RefreshTokenCleanupScheduler(
    ILifetimeScope scope,
    TimeProvider time,
    ILogger logger,
    RefreshTokenCleanupOptions options) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.Interval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.ErrorRetryDelay, TimeSpan.Zero);

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = options.Interval;
            try
            {
                if (await EnqueueOnceAsync(stoppingToken))
                    delay = options.Interval;
                else
                    delay = options.ErrorRetryDelay;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await Task.Delay(delay, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Поставить одно задание очистки. false — ошибка постановки уже записана в лог.</summary>
    public async Task<bool> EnqueueOnceAsync(CancellationToken ct = default)
    {
        try
        {
            await using var iteration = scope.BeginLifetimeScope();
            await iteration.Resolve<IJobStorage>().Enqueue(RefreshTokenCleanup.JobType, "", time.GetUtcNow(), ct: ct);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            logger.Error(e, "Could not enqueue refresh-token cleanup");
            return false;
        }
    }
}
