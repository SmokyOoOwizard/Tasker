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
        // The browser URL is provider-agnostic now: `/` and `/projects/...`
        // must serve the SPA just like it already does on the server. The
        // provider is resolved from the catalog, not from the /w/<key> scope.
        app.MapFallback(async context =>
        {
            var index = webUi.Enabled ? frontend.GetFileInfo("index.html") : null;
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
