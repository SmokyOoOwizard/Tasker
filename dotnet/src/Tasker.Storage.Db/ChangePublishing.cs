using System.Reflection;
using System.Runtime.ExceptionServices;
using Autofac;
using Tasker.Core.Boards;
using Tasker.Core.Comments;
using Tasker.Core.Fields;
using Tasker.Core.Links;
using Tasker.Core.Projects;
using Tasker.Core.Statuses;
using Tasker.Core.Tasks;
using Tasker.Core.TaskSeries;
using Tasker.Core.Workspace;

namespace Tasker.Storage.Db;

/// <summary>
/// Обёртка хранилищ БД, сообщающая об успешных записях в <see cref="IWorkspaceChangeSink"/>.
/// Декоратор один на все методы интерфейса (DispatchProxy), поэтому новые пути записи через
/// существующие методы хранилищ не требуют отдельного издателя. Только запись, прошедшая
/// без исключения и вернувшая признак успеха, даёт событие; содержание сущности не публикуется.
/// </summary>
internal static class ChangePublishing
{
    /// <summary>Обернуть хранилище; без зарегистрированного получателя (тесты, не сервер) — как есть.</summary>
    public static T Decorate<T>(IComponentContext context, T inner) where T : class =>
        context.ResolveOptional<IWorkspaceChangeSink>() is { } sink
            ? ChangePublishingProxy<T>.Wrap(inner, sink)
            : inner;

    private static readonly MethodInfo ObserveGenericMethod =
        typeof(ChangePublishing).GetMethod(nameof(ObserveGeneric), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo ObserveVoidMethod =
        typeof(ChangePublishing).GetMethod(nameof(ObserveVoid), BindingFlags.NonPublic | BindingFlags.Static)!;

    internal static bool IsWrite(Type serviceType, MethodInfo method) =>
        EntityOf(serviceType) is not null && method.Name is "Add" or "Update" or "Delete" or "AddMany" or "ApplyMixedBatch" or "SetRights" or "Remove" or "DeleteByTask";

    internal static object? Observe(Type serviceType, MethodInfo method, object?[] args, object? result, IWorkspaceChangeSink sink)
    {
        if (result is not Task task)
        {
            PublishIfSuccess(serviceType, method, args, result, sink);
            return result;
        }

        var returnType = method.ReturnType;
        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
        {
            var resultType = returnType.GetGenericArguments()[0];
            return ObserveGenericMethod.MakeGenericMethod(resultType)
                .Invoke(null, [task, serviceType, method, args, sink]);
        }

        return ObserveVoidMethod.Invoke(null, [task, serviceType, method, args, sink]);
    }

    private static async Task<TResult> ObserveGeneric<TResult>(
        Task<TResult> task, Type serviceType, MethodInfo method, object?[] args, IWorkspaceChangeSink sink)
    {
        var value = await task.ConfigureAwait(false);
        PublishIfSuccess(serviceType, method, args, value, sink);
        return value;
    }

    private static async Task ObserveVoid(
        Task task, Type serviceType, MethodInfo method, object?[] args, IWorkspaceChangeSink sink)
    {
        await task.ConfigureAwait(false);
        PublishIfSuccess(serviceType, method, args, null, sink);
    }

    private static string? EntityOf(Type serviceType) =>
        serviceType == typeof(IProjectStorage) ? "project"
        : serviceType == typeof(ITaskStorage) ? "task"
        : serviceType == typeof(IStatusStorage) ? "status"
        : serviceType == typeof(IStatusSetStorage) ? "statusSet"
        : serviceType == typeof(ITaskTypeStorage) ? "taskType"
        : serviceType == typeof(ILinkTypeStorage) ? "linkType"
        : serviceType == typeof(IFieldStorage) ? "field"
        : serviceType == typeof(IFieldEnumStorage) ? "enum"
        : serviceType == typeof(IBoardStorage) ? "board"
        : serviceType == typeof(ISeriesStorage) ? "series"
        : serviceType == typeof(ITaskCommentStorage) ? "comment"
        : serviceType == typeof(IProjectMemberStorage) ? "project"
        : null;

    /// <summary>Разобрать результат успешного вызова метода-записи и опубликовать изменения.</summary>
    private static void PublishIfSuccess(
        Type serviceType, MethodInfo method, object?[] args, object? value, IWorkspaceChangeSink sink)
    {
        if (serviceType == typeof(ITaskStorage))
        {
            PublishTask(method.Name, args, value, sink);
            return;
        }

        if (serviceType == typeof(ITaskCommentStorage))
        {
            PublishComment(method.Name, args, value, sink);
            return;
        }

        if (serviceType == typeof(IProjectMemberStorage))
        {
            PublishMember(method.Name, args, value, sink);
            return;
        }

        if (EntityOf(serviceType) is not { } entity)
            return;

        switch (method.Name)
        {
            case "Add" when value is string:
            case "Update" when value is string:
                PublishEntity(entity, args[0], sink);
                break;
            case "Delete" when value is true:
                // У проекта Delete(id, version): проект и есть id. У остальных — Delete(projectId, id, version).
                sink.Publish(serviceType == typeof(IProjectStorage)
                    ? new WorkspaceChange(entity, (Guid)args[0]!, (Guid)args[0]!)
                    : new WorkspaceChange(entity, (Guid)args[0]!, (Guid)args[1]!));
                break;
        }
    }

    private static void PublishTask(string method, object?[] args, object? value, IWorkspaceChangeSink sink)
    {
        switch (method)
        {
            case "Add" when value is string:
                PublishTaskItem((TaskItem)args[0]!, sink);
                break;
            case "AddMany" when value is string[] { Length: > 0 }:
                foreach (var task in (IReadOnlyList<TaskItem>)args[0]!)
                    PublishTaskItem(task, sink);
                break;
            case "ApplyMixedBatch" when value is not null:
                foreach (var task in (IReadOnlyList<TaskItem>)args[0]!)
                    PublishTaskItem(task, sink);
                foreach (var update in (IReadOnlyList<VersionedTaskUpdate>)args[1]!)
                    PublishTaskItem(update.Task, sink);
                break;
            case "Update" when value is string:
                PublishTaskItem((TaskItem)args[0]!, sink);
                break;
            case "Delete" when value is true:
                sink.Publish(new WorkspaceChange("task", (Guid)args[0]!, (Guid)args[1]!));
                break;
        }
    }

    private static void PublishTaskItem(TaskItem task, IWorkspaceChangeSink sink) =>
        sink.Publish(new WorkspaceChange("task", task.ProjectId, task.Id));

    private static void PublishComment(string method, object?[] args, object? value, IWorkspaceChangeSink sink)
    {
        switch (method)
        {
            case "Add" when value is string:
                PublishComment((TaskComment)args[0]!, sink);
                break;
            case "Update" when value is string:
                PublishComment((TaskComment)args[0]!, sink);
                break;
            case "DeleteByTask" when value is int deleted && deleted > 0:
                // Комментарии удалены пачкой — id отдельных неизвестны; проект и вид говорят, что перечитать.
                sink.Publish(new WorkspaceChange("comment", (Guid)args[0]!, null));
                break;
            case "Delete" when value is true:
                sink.Publish(new WorkspaceChange("comment", (Guid)args[0]!, (Guid)args[1]!));
                break;
        }
    }

    private static void PublishComment(TaskComment comment, IWorkspaceChangeSink sink) =>
        sink.Publish(new WorkspaceChange("comment", comment.ProjectId, comment.Id));

    private static void PublishMember(string method, object?[] args, object? value, IWorkspaceChangeSink sink)
    {
        // Состав участников — часть проекта: любой его правке соответствует событие вида project.
        // Add — Task без результата (успех = отсутствие исключения), остальные возвращают bool.
        if (method == "Add" || value is true)
            sink.Publish(new WorkspaceChange("project", (Guid)args[0]!, (Guid)args[0]!));
    }

    private static void PublishEntity(string entity, object? entityObject, IWorkspaceChangeSink sink)
    {
        if (entityObject is Project project)
        {
            sink.Publish(new WorkspaceChange(entity, project.Id, project.Id));
            return;
        }

        if (entityObject is null)
            return;

        var type = entityObject.GetType();
        if (type.GetProperty("ProjectId")?.GetValue(entityObject) is Guid projectId
            && type.GetProperty("Id")?.GetValue(entityObject) is Guid id)
            sink.Publish(new WorkspaceChange(entity, projectId, id));
    }
}

/// <summary>Прозрачный декоратор интерфейса хранилища: методы-чтения просто пробрасываются.</summary>
internal class ChangePublishingProxy<T> : DispatchProxy where T : class
{
    private T _inner = null!;
    private IWorkspaceChangeSink _sink = null!;

    public static T Wrap(T inner, IWorkspaceChangeSink sink)
    {
        var proxy = DispatchProxy.Create<T, ChangePublishingProxy<T>>();
        var self = (ChangePublishingProxy<T>)(object)proxy;
        self._inner = inner;
        self._sink = sink;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
            throw new ArgumentNullException(nameof(targetMethod));

        object? result;
        try
        {
            result = targetMethod.Invoke(_inner, args);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }

        return ChangePublishing.IsWrite(typeof(T), targetMethod)
            ? ChangePublishing.Observe(typeof(T), targetMethod, args ?? [], result, _sink)
            : result;
    }
}
