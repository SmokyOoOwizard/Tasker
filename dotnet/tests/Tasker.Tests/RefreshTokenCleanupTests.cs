using Autofac;
using Microsoft.Data.Sqlite;
using Tasker.Core;
using Tasker.Core.Auth;
using Tasker.Core.Users;
using Tasker.Storage.Db;
using Tasker.Storage.Db.Configs.Tasker;
using Tasker.Storage.Db.Models;
using Xunit;

namespace Tasker.Tests;

internal static class RefreshTokenCleanupTestData
{
    public static readonly string[] Expired = ["expired", "expired-revoked", "boundary"];
    public static readonly string[] Kept = ["active", "revoked-live"];

    public static async Task SeedAsync(ILifetimeScope scope, DateTimeOffset now)
    {
        var userId = Guid.NewGuid();
        var db = scope.Resolve<AppDbContext>();
        db.Users.Add(new UserDbModel
        {
            Id = userId,
            Username = "u" + userId.ToString("N")[..8],
            NormalizedUsername = "U" + userId.ToString("N")[..8],
            Kind = UserKind.Human,
            CreatedAt = now.UtcDateTime,
            SecurityStamp = Guid.NewGuid(),
            Version = 1
        });
        await db.SaveChangesAsync();

        var tokens = scope.Resolve<IRefreshTokenStorage>();
        async Task Add(string hash, DateTimeOffset expiresAt, DateTimeOffset? revokedAt)
        {
            await tokens.Add(new RefreshToken
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                FamilyId = Guid.NewGuid(),
                TokenHash = hash,
                CreatedAt = now.AddDays(-1),
                ExpiresAt = expiresAt,
                RevokedAt = revokedAt
            });
        }

        await Add("active", now.AddHours(1), null);
        await Add("revoked-live", now.AddHours(1), now.AddMinutes(-5));
        await Add("expired", now.AddHours(-1), null);
        await Add("expired-revoked", now.AddHours(-1), now.AddMinutes(-5));
        await Add("boundary", now, null);
    }
}

public class RefreshTokenCleanupTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"tasker-refresh-cleanup-{Guid.NewGuid():N}.db");
    private IContainer _container = null!;

    public async Task InitializeAsync()
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule(new DbStorageModule(new DbConfigs { SqliteFile = _file }));
        _container = builder.Build();
        await _container.Resolve<IStorageLifecycle>().Start(default);
    }

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_file);
    }

    [Fact]
    public async Task Delete_expired_removes_only_rows_with_expired_expiry()
    {
        await using var scope = _container.BeginLifetimeScope();
        await RefreshTokenCleanupTestData.SeedAsync(scope, Now);
        var tokens = scope.Resolve<IRefreshTokenStorage>();

        Assert.Equal(3, await tokens.DeleteExpired(Now));
        foreach (var hash in RefreshTokenCleanupTestData.Kept)
            Assert.NotNull(await tokens.GetByHash(hash));
        foreach (var hash in RefreshTokenCleanupTestData.Expired)
            Assert.Null(await tokens.GetByHash(hash));
        Assert.Equal(0, await tokens.DeleteExpired(Now));
    }
}
