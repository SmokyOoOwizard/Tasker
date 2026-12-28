using System.ComponentModel;
using System.Diagnostics;

namespace Tasker.Tests;

/// <summary>
/// Надёжная остановка дерева процессов, запущенного тестом.
/// </summary>
internal static class ProcessTreeKill
{
    private const int ErrorAccessDenied = 5;

    /// <summary>
    /// Убивает <paramref name="process"/> вместе с дочерними процессами и дожидается его завершения.
    /// На Windows <see cref="Process.Kill(bool)"/> иногда падает с «Access is denied»
    /// (<see cref="AggregateException"/> из <see cref="Win32Exception"/>), если дочерний процесс
    /// (например, testhost, который уже останавливается) завершается между перечислением дерева и его
    /// остановкой. Это гонка, а не настоящая ошибка: после такой ошибки ждём выхода процесса и повторяем
    /// остановку оставшегося дерева, пока процесс не завершится. Настоящая ошибка (процесс жив и не
    /// останавливается до дедлайна) не скрывается: бросается <see cref="TimeoutException"/> с последней
    /// ошибкой остановки внутри.
    /// </summary>
    public static Task KillAsync(Process process, TimeSpan? timeout = null)
    {
        var limit = timeout ?? TimeSpan.FromSeconds(30);
        return KillAsync(
            () => process.HasExited,
            () => process.Kill(entireProcessTree: true),
            remaining => process.WaitForExitAsync().WaitAsync(remaining),
            limit,
            process.Id);
    }

    /// <summary>Ядро <see cref="KillAsync(Process, TimeSpan?)"/> с подменяемыми операциями — для тестов.</summary>
    internal static async Task KillAsync(
        Func<bool> hasExited,
        Action killTree,
        Func<TimeSpan, Task> waitForExit,
        TimeSpan limit,
        int? processId = null)
    {
        var deadline = DateTime.UtcNow + limit;
        Exception? lastError = null;
        while (true)
        {
            if (hasExited())
                return;

            try
            {
                killTree();
            }
            catch (InvalidOperationException) when (hasExited())
            {
                // Процесс завершился между проверкой и вызовом Kill.
                return;
            }
            catch (Win32Exception e) when (e.NativeErrorCode == ErrorAccessDenied)
            {
                lastError = e;
            }
            catch (AggregateException e) when (IsOnlyAccessDenied(e))
            {
                lastError = e;
            }

            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                break;
            try
            {
                await waitForExit(remaining);
            }
            catch (TimeoutException)
            {
                // Процесс ещё жив: следующая итерация повторит остановку оставшегося дерева.
            }
        }

        if (hasExited())
            return;

        var description = processId.HasValue ? processId.Value.ToString() : "Child process";
        throw new TimeoutException(
            $"{description} did not stop together with its process tree within {limit.TotalSeconds:0.#}s; the last termination error is attached.",
            lastError);
    }

    private static bool IsOnlyAccessDenied(AggregateException exception)
    {
        var inner = exception.Flatten().InnerExceptions;
        return inner.Count > 0 && inner.All(e => e is Win32Exception { NativeErrorCode: ErrorAccessDenied });
    }
}
