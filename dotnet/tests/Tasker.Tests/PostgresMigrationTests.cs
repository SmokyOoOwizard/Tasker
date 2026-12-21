using Autofac;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Tasker.Core;
using Tasker.Core.Links;
using Tasker.Storage.Db;
using Tasker.Storage.Db.Configs.Tasker;
using Tasker.Storage.Db.Models;
using Xunit;

namespace Tasker.Tests;

public class PostgresMigrationTests
{
    private static IContainer Open(string connectionString)
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule(new DbStorageModule(new DbConfigs { PostgresConnectionString = connectionString }));
        return builder.Build();
    }

    private static async Task<string?> CreateEmptyDatabaseAsync()
    {
        var admin = Environment.GetEnvironmentVariable("TASKER_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(admin)) return null;

        var database = "tasker_migrations_" + Guid.NewGuid().ToString("N");
        var adminBuilder = new NpgsqlConnectionStringBuilder(admin) { Database = "postgres" };
        await using (var connection = new NpgsqlConnection(adminBuilder.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE \"{database}\"";
            await command.ExecuteNonQueryAsync();
        }
        return new NpgsqlConnectionStringBuilder(admin) { Database = database }.ConnectionString;
    }

    private static async Task DropDatabaseAsync(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var database = builder.Database!;
        var admin = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" };
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(admin.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task MutateAsync(string connectionString, params string[] statements)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        foreach (var sql in statements)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task<bool> TableExistsAsync(string connectionString, string table)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = @table)";
        command.Parameters.AddWithValue("table", table);
        return (bool)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task A_new_postgres_database_has_the_baseline_and_survives_a_restart()
    {
        var connectionString = await CreateEmptyDatabaseAsync();
        if (connectionString == null) return;
        try
        {
            await using (var container = Open(connectionString))
            {
                await container.Resolve<IStorageLifecycle>().Start(default);
                await using var scope = container.BeginLifetimeScope();
                var db = scope.Resolve<AppDbContext>();
                var applied = await db.Database.GetAppliedMigrationsAsync();
                Assert.Contains(applied, x => x.EndsWith("_InitialCreate"));
                Assert.Contains(applied, x => x.EndsWith("_AddJobs"));
                Assert.Contains(applied, x => x.EndsWith("_AddRefreshTokenExpiresAtIndex"));
                Assert.Contains(applied, x => x.EndsWith("_AddRegistrationClaim"));
                db.Projects.Add(new ProjectDbModel { Id = Guid.NewGuid(), Name = "PG", CreatedAt = DateTime.UtcNow, Version = 1 });
                await db.SaveChangesAsync();
            }

            await using (var container = Open(connectionString))
            {
                await container.Resolve<IStorageLifecycle>().Start(default);
                await using var scope = container.BeginLifetimeScope();
                var db = scope.Resolve<AppDbContext>();
                Assert.Equal("PG", (await db.Projects.SingleAsync()).Name);
                Assert.Equal(1, await db.Projects.CountAsync());
            }
            Assert.True(await TableExistsAsync(connectionString, "task_activity"));
            Assert.True(await TableExistsAsync(connectionString, "task_activity_lock"));
            Assert.True(await TableExistsAsync(connectionString, "jobs"));
        }
        finally
        {
            await DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task An_existing_initial_schema_upgrades_to_the_jobs_migration()
    {
        var connectionString = await CreateEmptyDatabaseAsync();
        if (connectionString == null) return;
        try
        {
            await using (var container = Open(connectionString))
            {
                await using var scope = container.BeginLifetimeScope();
                var db = scope.Resolve<AppDbContext>();
                var first = db.GetService<IMigrationsAssembly>().Migrations.Keys.Order().First();
                await db.GetService<IMigrator>().MigrateAsync(first);
                var applied = await db.Database.GetAppliedMigrationsAsync();
                Assert.EndsWith("_InitialCreate", Assert.Single(applied));
            }
            Assert.False(await TableExistsAsync(connectionString, "jobs"));

            await using (var container = Open(connectionString))
                await container.Resolve<IStorageLifecycle>().Start(default);
            Assert.True(await TableExistsAsync(connectionString, "jobs"));
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" LIKE '%_AddJobs'";
            Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);
            command.CommandText = "SELECT COUNT(*) FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" LIKE '%_AddRefreshTokenExpiresAtIndex'";
            Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);
        }
        finally
        {
            await DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task A_legacy_postgres_database_without_history_is_adopted_and_keeps_its_data()
    {
        var connectionString = await CreateEmptyDatabaseAsync();
        if (connectionString == null) return;
        var projectId = Guid.NewGuid();
        try
        {
            await using (var container = Open(connectionString))
            {
                await container.Resolve<IStorageLifecycle>().Start(default);
                await using var scope = container.BeginLifetimeScope();
                var db = scope.Resolve<AppDbContext>();
                db.Projects.Add(new ProjectDbModel { Id = projectId, Name = "Legacy PG", CreatedAt = DateTime.UtcNow, Version = 1 });
                db.LinkTypes.Add(new LinkTypeDbModel
                {
                    Id = DefaultLinkTypes.IdOf(projectId, "blocks"),
                    ProjectId = projectId,
                    Name = "Blocks",
                    OutwardName = "blocks",
                    InwardName = "is blocked by",
                    Version = 1
                });
                await db.SaveChangesAsync();
            }

            await MutateAsync(connectionString,
                "DROP TABLE \"__EFMigrationsHistory\"",
                "DROP TABLE IF EXISTS \"__EFMigrationsLock\"",
                "DROP TABLE edit_locks",
                "ALTER TABLE link_types DROP COLUMN \"AllowCycles\"",
                "ALTER TABLE link_types DROP COLUMN \"Hierarchical\"",
                "ALTER TABLE statuses DROP COLUMN \"Icon\"",
                "ALTER TABLE tasks DROP COLUMN \"ExternalId\"",
                "ALTER TABLE tasks DROP COLUMN \"CreatedBy\"",
                "ALTER TABLE board_columns DROP COLUMN \"Query\"",
                "ALTER TABLE project_members DROP COLUMN \"AgentRights\"",
                "ALTER TABLE task_activity DROP COLUMN after_snapshot");

            await using (var container = Open(connectionString))
            {
                await container.Resolve<IStorageLifecycle>().Start(default);
                await using var scope = container.BeginLifetimeScope();
                var db = scope.Resolve<AppDbContext>();
                var project = await db.Projects.SingleAsync(x => x.Id == projectId);
                Assert.Equal("Legacy PG", project.Name);
                var blocks = await db.LinkTypes.SingleAsync(x => x.ProjectId == projectId && x.Name == "Blocks");
                Assert.False(blocks.AllowCycles);
                Assert.False(blocks.Hierarchical);
                var history = await db.Database.GetAppliedMigrationsAsync();
                Assert.Contains(history, x => x.EndsWith("_InitialCreate"));
                Assert.Contains(history, x => x.EndsWith("_AddJobs"));
                Assert.Contains(history, x => x.EndsWith("_AddRefreshTokenExpiresAtIndex"));
                Assert.Contains(history, x => x.EndsWith("_AddRegistrationClaim"));
            }
            Assert.True(await TableExistsAsync(connectionString, "edit_locks"));
            Assert.True(await TableExistsAsync(connectionString, "jobs"));
            Assert.True(await TableExistsAsync(connectionString, "task_activity_lock"));
        }
        finally
        {
            await DropDatabaseAsync(connectionString);
        }
    }
}
