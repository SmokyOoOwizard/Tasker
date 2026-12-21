namespace Tasker.Web.Jobs;

/// <summary>Настройки фонового воркера очереди заданий.</summary>
public sealed record JobWorkerOptions
{
    /// <summary>Пауза, когда готовых заданий нет.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Пауза после сбоя прохода (например, БД временно недоступна).</summary>
    public TimeSpan ErrorRetryDelay { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Срок аренды задания. Если воркер упал, по его истечении задание возьмёт другой.</summary>
    public TimeSpan LeaseDuration { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Сколько заданий одного типа брать за один запрос.</summary>
    public int BatchSize { get; init; } = 20;

    /// <summary>Максимум попыток, включая первую; после него задание сдаётся.</summary>
    public int MaxAttempts { get; init; } = 5;

    /// <summary>Пауза перед повтором после первой ошибки; дальше удваивается.</summary>
    public TimeSpan InitialRetryDelay { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Потолок экспоненциально растущей паузы между повторами.</summary>
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromHours(1);

    /// <summary>Пауза перед следующей попыткой после ошибки под номером <paramref name="attempt"/>.</summary>
    public TimeSpan RetryDelay(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(attempt);
        var factor = Math.Pow(2, Math.Clamp(attempt - 1, 0, 30));
        var milliseconds = Math.Min(MaxRetryDelay.TotalMilliseconds, InitialRetryDelay.TotalMilliseconds * factor);
        return TimeSpan.FromMilliseconds(milliseconds);
    }
}
