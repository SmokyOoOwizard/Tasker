using Tasker.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Serilog;
using Tasker.Mcp;
using Tasker.Web.Auth;
using Tasker.Web.Graph;
using Tasker.Web.Workspaces;
using System.Net;
using System.Text;

namespace Tasker.Web;

/// <summary>
/// Общий веб-слой: API и встроенный фронтенд.
/// Подключается одинаково на сервере (Tasker.Server) и в локальном режиме.
/// </summary>
public static class TaskerWebExtensions
{
    public static WebApplication MapTasker(this WebApplication app)
    {
        var mode = app.Services.GetRequiredService<TaskerHost>().Mode;
        var frontend = CreateFrontendProvider();

        if (mode == TaskerMode.Local)
        {
            app.UseLoopbackOnly();
            app.UseWorkspaces();
            app.UseLocalHuman();
            app.UseChangeAuthors();
        }

        app.Use(TaskerApi.HandleErrors);
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = frontend });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = frontend });

        // Явно и после UseWorkspaces: маршрут выбирается по пути уже без префикса /w/{key}.
        app.UseRouting();

        if (mode == TaskerMode.Server)
        {
            // IP-адрес клиента для ограничения попыток входа. По умолчанию ASP.NET Core доверяет
            // X-Forwarded-For только от loopback-прокси; другой прокси настраивается стандартно.
            app.UseForwardedHeaders();
            app.UseAuthentication();
            app.UseAuthorization();
            // После проверки входа (в том числе токена агента в MCP): автор записи — текущий пользователь.
            app.UseServerChangeAuthors();
        }

        var api = app.MapGroup("/api");
        api.MapGet("/health", () => Results.Ok(new HealthStatus("ok", mode.ToString())))
            .RespondsOk<HealthStatus>("getHealth");
        api.MapTaskerApi(mode);
        api.MapTaskerGraph();

        if (mode == TaskerMode.Server)
            app.MapTaskerMcp(requireAgentToken: true);

        // Неизвестный путь под /api — 404 JSON-клиенту. Без этого GET попадал бы в SPA-fallback
        // (200 с index.html), а POST/PATCH/DELETE — в 405 от него же.
        api.Map("{*path}", () => Results.Json(ApiError.From(TaskerErrors.EntityNotFound()), statusCode: StatusCodes.Status404NotFound)).ExcludeFromDescription();

        // SPA: все неизвестные не-API маршруты отдают index.html фронтенда.
        app.MapFallbackToFile("index.html", new StaticFileOptions { FileProvider = frontend });

        return app;
    }

    /// <summary>
    /// Демон MCP (<c>tasker-mcpd</c>, создан с <c>localMcp: true</c>): MCP рабочих областей — один адрес <c>/mcp</c>, область — аргумент вызова.
    /// Работает как десктоп (режим Local): без токена, только запросы с этой машины, от имени локального агента области.
    /// </summary>
    /// <param name="mapExtra">Дополнительные маршруты хоста (управление демоном) — они не привязаны к рабочей области.</param>
    public static WebApplication MapTaskerMcpHost(this WebApplication app, Action<IEndpointRouteBuilder>? mapExtra = null)
    {
        var webUi = app.Services.GetRequiredService<LocalWebUiState>();
        app.UseLoopbackOnly();
        app.UseWorkspaces();
        app.UseLocalHuman();
        app.UseChangeAuthors();
        app.Use(TaskerApi.HandleErrors);

        var frontend = CreateFrontendProvider();
        app.Use(async (context, next) =>
        {
            if (webUi.Enabled && context.Request.PathBase == PathString.Empty && context.Request.Path == "/" && HttpMethods.IsGet(context.Request.Method))
            {
                var registry = context.RequestServices.GetRequiredService<WorkspaceRegistry>();
                var opened = registry.OpenedWithKeys.Select(x => (x.Key, x.Location.Name, x.Location.Path)).ToArray();
                if (opened.Length == 1)
                {
                    context.Response.Redirect($"{WorkspaceRouting.BasePath(opened[0].Key)}/", permanent: false);
                    return;
                }
                context.Response.ContentType = "text/html; charset=utf-8";
                await context.Response.WriteAsync(WorkspaceChooser(opened));
                return;
            }
            await next();
        });
        app.UseWhen(context => webUi.Enabled, web =>
        {
            web.UseDefaultFiles(new DefaultFilesOptions { FileProvider = frontend });
            web.UseStaticFiles(new StaticFileOptions { FileProvider = frontend });
        });
        app.UseRouting();

        app.MapGet("/api/health", () => Results.Ok(new { status = "ok", mode = "McpDaemon" }));
        var api = app.MapGroup("/api");
        api.MapTaskerApi(TaskerMode.Local);
        api.MapTaskerGraph();
        api.Map("{*path}", () => Results.Json(ApiError.From(TaskerErrors.EntityNotFound()), statusCode: StatusCodes.Status404NotFound)).ExcludeFromDescription();
        mapExtra?.Invoke(app);
        app.MapTaskerMcp(requireAgentToken: false);
        app.MapFallback(async context =>
        {
            var index = webUi.Enabled && context.Request.PathBase != PathString.Empty
                ? frontend.GetFileInfo("index.html")
                : null;
            if (index is not { Exists: true })
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.SendFileAsync(index);
        });

        return app;
    }

    private static string WorkspaceChooser(IReadOnlyList<(string Key, string Name, string Path)> workspaces)
    {
        var html = new StringBuilder("""
            <!doctype html>
            <html lang="ru">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>Tasker — рабочие области</title>
              <style>
                :root { color-scheme: dark light; --bg: #0f1013; --panel: #14151a; --line: #2c2f38; --tx: #e4e5e9; --mut: #8b8f99; --acc: #7b83f5; }
                @media (prefers-color-scheme: light) { :root { --bg: #f5f3ef; --panel: #fff; --line: #d8d4cd; --tx: #24221f; --mut: #6f6b65; --acc: #c64b2f; } }
                * { box-sizing: border-box; }
                body { margin: 0; padding: 12vh 20px; background: var(--bg); color: var(--tx); font: 15px/1.45 -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif; }
                main { width: min(640px, 100%); margin: 0 auto; }
                h1 { margin: 0 0 4px; font-size: 25px; }
                p { margin: 0 0 20px; color: var(--mut); }
                ul { list-style: none; margin: 0; padding: 0; border: 1px solid var(--line); border-radius: 12px; background: var(--panel); overflow: hidden; }
                li + li { border-top: 1px solid var(--line); }
                a { display: flex; align-items: baseline; gap: 10px; padding: 11px 14px; color: var(--tx); text-decoration: none; }
                a:hover { background: color-mix(in srgb, var(--acc) 12%, transparent); }
                .name { font-weight: 600; }
                .path { margin-left: auto; color: var(--mut); font-size: 12px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
                code { color: var(--tx); }
              </style>
            </head>
            <body><main><h1>Tasker</h1>
            """);
        if (workspaces.Count == 0)
        {
            html.Append("""<p>Нет открытых рабочих областей. Добавьте папку командой <code>tasker mcp workspace add &lt;путь&gt;</code>.</p>""");
        }
        else
        {
            html.Append("<p>Открытые рабочие области</p><ul>");
            foreach (var workspace in workspaces.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                var key = Uri.EscapeDataString(workspace.Key);
                html.Append($"<li><a href=\"/w/{key}/\"><span class=\"name\">{WebUtility.HtmlEncode(workspace.Name)}</span><span class=\"path\">{WebUtility.HtmlEncode(workspace.Path)}</span></a></li>");
            }
            html.Append("</ul>");
        }
        html.Append("</main></body></html>");
        return html.ToString();
    }

    // Если frontend/dist не был собран перед сборкой .NET (свежий clone, worktree),
    // манифеста встроенных файлов нет — API всё равно поднимаем, просто без страниц.
    private static IFileProvider CreateFrontendProvider()
    {
        var assembly = typeof(TaskerWebExtensions).Assembly;
        if (!assembly.GetManifestResourceNames().Contains("Microsoft.Extensions.FileProviders.Embedded.Manifest.xml"))
        {
            Log.Warning("Frontend is not embedded: run `npm run build` in frontend/ before building .NET");
            return new NullFileProvider();
        }

        return new ManifestEmbeddedFileProvider(assembly, "wwwroot");
    }
}
