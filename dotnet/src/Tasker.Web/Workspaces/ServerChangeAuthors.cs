using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Tasker.Core.Locks;
using Tasker.Core.Users;

namespace Tasker.Web.Workspaces;

/// <summary>
/// Сервер: автор изменения — из обычной проверки входа запроса (JWT человека в REST, токен агента в MCP).
/// Автор кладётся в <see cref="ChangeAuthor"/> до вызова обработчика, чтобы декораторы хранилищ,
/// публикующие <see cref="Tasker.Core.Workspace.WorkspaceChange"/>, записали его в событие.
/// Чтения, GraphQL и запросы без входа (регистрация, вход) автора не получают.
/// </summary>
internal static class ServerChangeAuthors
{
    public static void UseServerChangeAuthors(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)
                || context.Request.Path.Value?.EndsWith(Graph.GraphSetup.Path, StringComparison.Ordinal) == true
                || context.RequestServices.GetRequiredService<ICurrentUser>().Id is null)
            {
                await next(context);
                return;
            }

            var author = await context.RequestServices.GetRequiredService<IEditorIdentity>().Current(context.RequestAborted);
            using (ChangeAuthor.Begin(author))
                await next(context);
        });
}
