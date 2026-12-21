using Autofac;
using Tasker.Core;
using Tasker.Core.Auth;
using Tasker.Storage.Db;
using Tasker.Storage.Db.Configs.Tasker;
using Xunit;

namespace Tasker.Tests;

public class RefreshTokenCleanupPostgresTests
{
    [Fact]
    public async Task Delete_expired_works_on_postgres()
    {
        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        await using var database = await PostgresTestDatabase.CreateAsync();
        if (database is null) return;
        var builder = new ContainerBuilder();
        builder.RegisterModule(new DbStorageModule(new DbConfigs { PostgresConnectionString = database.ConnectionString }));
        await using var container = builder.Build();
        await container.Resolve<IStorageLifecycle>().Start(default);
        await using var scope = container.BeginLifetimeScope();
        await RefreshTokenCleanupTestData.SeedAsync(scope, now);
        var tokens = scope.Resolve<IRefreshTokenStorage>();

        Assert.Equal(3, await tokens.DeleteExpired(now));
        foreach (var hash in RefreshTokenCleanupTestData.Kept)
            Assert.NotNull(await tokens.GetByHash(hash));
        foreach (var hash in RefreshTokenCleanupTestData.Expired)
            Assert.Null(await tokens.GetByHash(hash));
    }
}
