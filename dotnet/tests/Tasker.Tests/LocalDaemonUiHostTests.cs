using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Tasker.Storage.Files.Workspaces;
using Tasker.Web;
using Tasker.Web.Workspaces;
using Xunit;

namespace Tasker.Tests;

public class LocalDaemonUiHostTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(
        Path.GetTempPath(), "tasker-tests-" + Guid.NewGuid().ToString("N"))).FullName;

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        Directory.Delete(_folder, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task The_local_host_redirects_its_root_to_the_only_open_workspace()
    {
        var builder = TaskerWebApp.CreateBuilder<WebTestModule>([], TaskerMode.Local, localMcp: true);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.MapTaskerMcpHost();
        await app.StartAsync();
        try
        {
            var registry = app.Services.GetRequiredService<WorkspaceRegistry>();
            await using var lease = await registry.Open(WorkspaceLocation.Files(_folder));
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
            using var root = await http.GetAsync($"{address}/");

            Assert.Equal(HttpStatusCode.Redirect, root.StatusCode);
            Assert.Equal($"{lease.BasePath}/", root.Headers.Location!.ToString());

            var webUi = app.Services.GetRequiredService<LocalWebUiState>();
            webUi.Enabled = false;
            using var disabledRoot = await http.GetAsync($"{address}/");
            using var disabledWorkspace = await http.GetAsync($"{address}{lease.BasePath}/");
            Assert.Equal(HttpStatusCode.NotFound, disabledRoot.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, disabledWorkspace.StatusCode);

            webUi.Enabled = true;
            using var enabledRoot = await http.GetAsync($"{address}/");
            Assert.Equal(HttpStatusCode.Redirect, enabledRoot.StatusCode);
        }
        finally
        {
            await app.StopAsync();
        }
    }
}
