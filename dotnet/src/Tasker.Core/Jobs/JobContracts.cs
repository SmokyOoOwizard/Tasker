namespace Tasker.Core.Jobs;

/// <summary>Задание, взятое из очереди. Действия с ним возможны только с этим <see cref="LockToken"/>.</summary>
public sealed record ClaimedJob(long Id, string Type, string Payload, int Attempts, Guid LockToken);

/// <summary>Задание, у которого при взятии закончились попытки; строка остаётся сданной для диагностики.</summary>
public sealed record AbandonedJob(long Id, string Type, string Payload, int Attempts, string? LastError);

/// <summary>Результат взятия пачки: задания в работе и задания, сданные из-за исчерпания попыток.</summary>
public sealed record JobClaim(ClaimedJob[] Jobs, AbandonedJob[] GivenUp);

/// <summary>
/// Очередь фоновых заданий. Одно задание — одна строка; тело — непрозрачная строка (обычно JSON).
/// Захват попытки выдаёт lease и токен: только этот токен может записать итог. Просроченный lease
/// позволяет другому воркеру взять задание заново; поэтому обработчик должен быть идемпотентным
/// (доставка at-least-once).
/// </summary>
public interface IJobStorage
{
    /// <summary>Поставить задание в очередь в текущем scope (и его транзакции, если она открыта).</summary>
    Task Enqueue(string type, string payload, DateTimeOffset now, DateTimeOffset? nextAttemptAt = null, CancellationToken ct = default);

    /// <summary>
    /// Атомарно взять до <paramref name="limit"/> готовых заданий одного типа. Каждое взятое задание
    /// получает новый <see cref="ClaimedJob.LockToken"/> и +1 к числу попыток. Задания с исчерпанными
    /// попытками помечаются сданными и возвращаются в <see cref="JobClaim.GivenUp"/>.
    /// </summary>
    Task<JobClaim> Claim(string type, DateTimeOffset now, TimeSpan lease, int limit, int maxAttempts, CancellationToken ct = default);

    /// <summary>Удалить выполненное задание. false — токен попытки уже не актуален.</summary>
    Task<bool> Complete(ClaimedJob job, CancellationToken ct = default);

    /// <summary>Вернуть задание на повтор после ошибки (попытка уже потрачена при захвате).</summary>
    Task<bool> Retry(ClaimedJob job, DateTimeOffset nextAttemptAt, string error, CancellationToken ct = default);

    /// <summary>
    /// Вернуть задание в очередь, не считая попытку потраченной (например, при штатной остановке).
    /// <paramref name="error"/> null — сохранить прежний текст ошибки.
    /// </summary>
    Task<bool> Release(ClaimedJob job, DateTimeOffset nextAttemptAt, string? error = null, CancellationToken ct = default);

    /// <summary>Сдать задание после окончательной ошибки; при необходимости стереть тело.</summary>
    Task<bool> Fail(ClaimedJob job, DateTimeOffset now, string error, bool erasePayload = false, CancellationToken ct = default);
}

/// <summary>Обработчик одного типа фоновых заданий. Регистрируется в Autofac как <see cref="IJobHandler"/>.</summary>
public interface IJobHandler
{
    string Type { get; }

    Task Handle(ClaimedJob job, CancellationToken ct);
}

/// <summary>Ошибка, которую бессмысленно повторять: воркер сдаёт задание сразу, не дожидаясь лимита попыток.</summary>
public sealed class JobPermanentException(string message, Exception? innerException = null) : Exception(message, innerException);
