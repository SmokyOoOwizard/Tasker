using Autofac;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Tasker.Core;
using Tasker.Core.Links;
using Tasker.Storage.Db;
using Tasker.Storage.Db.Configs.Tasker;
using Tasker.Storage.Db.Models;
using Xunit;

namespace Tasker.Tests;

public class DatabaseMigrationTests
{
    private static IContainer Open(string file)
    {
        var builder = new ContainerBuilder();
        builder.RegisterModule(new DbStorageModule(new DbConfigs { SqliteFile = file }));
        return builder.Build();
    }

    private static async Task ExecuteAsync(string file, params string[] statements)
    {
        await using var connection = new SqliteConnection($"Data Source={file}");
        await connection.OpenAsync();
        foreach (var sql in statements)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task<bool> TableExistsAsync(string file, string table)
    {
        await using var connection = new SqliteConnection($"Data Source={file}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
        command.Parameters.AddWithValue("$name", table);
        return (long)(await command.ExecuteScalarAsync())! != 0;
    }

    private static async Task<IReadOnlySet<string>> ColumnsAsync(string file, string table)
    {
        await using var connection = new SqliteConnection($"Data Source={file}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{table}\")";
        await using var reader = await command.ExecuteReaderAsync();
        var columns = new HashSet<string>(StringComparer.Ordinal);
        while (await reader.ReadAsync()) columns.Add(reader.GetString(1));
        return columns;
    }

    [Fact]
    public async Task A_new_sqlite_database_records_the_baseline_and_is_idempotent_on_restart()
    {
        var file = Path.Combine(Path.GetTempPath(), $"tasker-migrations-{Guid.NewGuid():N}.db");
        try
        {
            await using (var container = Open(file))
            {
                await container.Resolve<IStorageLifecycle>().Start(default);
                await using var scope = container.BeginLifetimeScope();
                var applied = await scope.Resolve<AppDbContext>().Database.GetAppliedMigrationsAsync();
                Assert.Contains(applied, x => x.EndsWith("_InitialCreate"));
                Assert.Contains(applied, x => x.EndsWith("_AddJobs"));
                Assert.Contains(applied, x => x.EndsWith("_AddRefreshTokenExpiresAtIndex"));
                Assert.Contains(applied, x => x.EndsWith("_AddRegistrationClaim"));
            }
            SqliteConnection.ClearAllPools();
            Assert.True(await TableExistsAsync(file, "task_activity"));
            Assert.True(await TableExistsAsync(file, "jobs"));
            Assert.Contains("CreatedBy", await ColumnsAsync(file, "tasks"));

            // A repeated startup does not re-apply the baseline or lose data.
            await ExecuteAsync(file, "INSERT INTO projects(Id, Name, CreatedAt, Version) VALUES ('11111111-1111-1111-1111-111111111111', 'Legacy', '2026-12-20 00:00:00', 1)");
            await using (var container = Open(file))
                await container.Resolve<IStorageLifecycle>().Start(default);
            Assert.True(await TableExistsAsync(file, "task_activity_lock"));
            await using (var connection = new SqliteConnection($"Data Source={file}"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM projects";
                Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }

    [Fact]
    public async Task An_existing_initial_schema_upgrades_to_the_jobs_migration()
    {
        var file = Path.Combine(Path.GetTempPath(), $"tasker-upgrade-{Guid.NewGuid():N}.db");
        try
        {
            await using (var container = Open(file))
            {
                await using var scope = container.BeginLifetimeScope();
                var db = scope.Resolve<AppDbContext>();
                var first = db.GetService<IMigrationsAssembly>().Migrations.Keys.Order().First();
                await db.GetService<IMigrator>().MigrateAsync(first);
                var applied = await db.Database.GetAppliedMigrationsAsync();
                Assert.EndsWith("_InitialCreate", Assert.Single(applied));
            }
            SqliteConnection.ClearAllPools();
            Assert.False(await TableExistsAsync(file, "jobs"));

            await using (var container = Open(file))
                await container.Resolve<IStorageLifecycle>().Start(default);
            Assert.True(await TableExistsAsync(file, "jobs"));
            await using var connection = new SqliteConnection($"Data Source={file}");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory WHERE MigrationId LIKE '%_AddJobs'";
            Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);
            command.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory WHERE MigrationId LIKE '%_AddRefreshTokenExpiresAtIndex'";
            Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }

    [Fact]
    public async Task A_legacy_sqlite_database_without_history_is_adopted_and_keeps_its_data()
    {
        var file = Path.Combine(Path.GetTempPath(), $"tasker-legacy-{Guid.NewGuid():N}.db");
        var projectId = Guid.NewGuid();
        try
        {
            await using (var container = Open(file))
            {
                await container.Resolve<IStorageLifecycle>().Start(default);
                await using var scope = container.BeginLifetimeScope();
                var db = scope.Resolve<AppDbContext>();
                db.Projects.Add(new ProjectDbModel { Id = projectId, Name = "Legacy", CreatedAt = DateTime.UtcNow, Version = 1 });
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
            SqliteConnection.ClearAllPools();

            // Turn the migrated database into an old EnsureCreated-era schema: no EF history,
            // missing tables, and columns that appeared in later releases.
            await ExecuteAsync(file,
                "DROP TABLE \"__EFMigrationsHistory\"",
                "DROP TABLE \"__EFMigrationsLock\"",
                "DROP TABLE \"edit_locks\"",
                "ALTER TABLE \"link_types\" DROP COLUMN \"AllowCycles\"",
                "ALTER TABLE \"link_types\" DROP COLUMN \"Hierarchical\"",
                "ALTER TABLE \"statuses\" DROP COLUMN \"Icon\"",
                "ALTER TABLE \"tasks\" DROP COLUMN \"ExternalId\"",
                "ALTER TABLE \"tasks\" DROP COLUMN \"CreatedBy\"",
                "ALTER TABLE \"board_columns\" DROP COLUMN \"Query\"",
                "ALTER TABLE \"project_members\" DROP COLUMN \"AgentRights\"",
                "ALTER TABLE \"task_activity\" DROP COLUMN \"after_snapshot\"");
            SqliteConnection.ClearAllPools();

            await using (var container = Open(file))
            {
                await container.Resolve<IStorageLifecycle>().Start(default);
                await using var scope = container.BeginLifetimeScope();
                var db = scope.Resolve<AppDbContext>();
                var project = await db.Projects.SingleAsync(x => x.Id == projectId);
                Assert.Equal("Legacy", project.Name);
                var blocks = await db.LinkTypes.SingleAsync(x => x.ProjectId == projectId && x.Name == "Blocks");
                Assert.False(blocks.AllowCycles);
                Assert.False(blocks.Hierarchical);
                Assert.Contains("AllowCycles", await ColumnsAsync(file, "link_types"));
                Assert.Contains("Hierarchical", await ColumnsAsync(file, "link_types"));
                Assert.Contains("CreatedBy", await ColumnsAsync(file, "tasks"));
                Assert.Contains("after_snapshot", await ColumnsAsync(file, "task_activity"));
                Assert.True(await TableExistsAsync(file, "edit_locks"));
                Assert.True(await TableExistsAsync(file, "jobs"));
                var history = await db.Database.GetAppliedMigrationsAsync();
                Assert.Contains(history, x => x.EndsWith("_InitialCreate"));
                Assert.Contains(history, x => x.EndsWith("_AddJobs"));
                Assert.Contains(history, x => x.EndsWith("_AddRefreshTokenExpiresAtIndex"));
                Assert.Contains(history, x => x.EndsWith("_AddRegistrationClaim"));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }

    [Fact]
    public async Task A_missing_table_is_recreated_on_start()
    {
        var file = Path.Combine(Path.GetTempPath(), $"tasker-repair-{Guid.NewGuid():N}.db");
        try
        {
            await using (var container = Open(file))
                await container.Resolve<IStorageLifecycle>().Start(default);
            SqliteConnection.ClearAllPools();
            await ExecuteAsync(file, "DROP TABLE \"edit_locks\"");
            SqliteConnection.ClearAllPools();

            await using (var container = Open(file))
                await container.Resolve<IStorageLifecycle>().Start(default);
            Assert.True(await TableExistsAsync(file, "edit_locks"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }
}
