using Tasker.Core.Locks;

namespace Tasker.Core.Workspace;

/// <summary>
/// Что изменилось: <c>entity</c> — project, task, taskType, linkType, field, enum, status, statusSet, board, series, comment,
/// <c>lock</c> (у сущности с этим id взяли или сняли блокировку на время правки; вид сущности в событии не указан)
/// или <c>unknown</c> (что-то изменилось — перечитать всё); id — если известен.
/// <c>projectId</c> — проект, к которому относится изменение (null — глобальное изменение или проект неизвестен).
/// <c>author</c> — кто изменил (REST-человек или агент MCP); null — фон, консоль, git или ручная правка.
/// </summary>
public sealed record WorkspaceChange(string Entity, Guid? ProjectId, Guid? Id, EditHolder? Author = null);

/// <summary>
/// Куда сообщают об изменениях данных. В локальном режиме это <c>WorkspaceEvents</c> рабочей области
/// (изменения файлов), на сервере — <c>ServerWorkspaceEvents</c> (успешные записи в хранилище).
/// Получатель — подписка GraphQL <c>workspaceChanges</c>; содержимое сущности в событие не попадает.
/// </summary>
public interface IWorkspaceChangeSink
{
    void Publish(WorkspaceChange change);
}
