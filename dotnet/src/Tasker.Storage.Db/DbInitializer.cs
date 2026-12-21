using System.Data;
using System.Data.Common;
using Autofac;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Hosting;
using Tasker.Core;

namespace Tasker.Storage.Db;

/// <summary>
/// Приводит схему базы к текущей версии: применяет EF-миграции, а базу,
/// созданную старой версией через EnsureCreated (без истории миграций),
/// сначала догоняет idempotent-ремонтом и помечает все известные миграции применёнными:
/// ремонт уже довёл схему до текущей модели.
/// </summary>
internal class DbInitializer(ILifetimeScope scope) : IHostedService, IStorageLifecycle
{
    public Task StartAsync(CancellationToken ct) => Start(ct);

    public async Task Start(CancellationToken ct)
    {
        // Файл SQLite открывают несколько процессов: если два создают схему одновременно, проигравший
        // получает «table already exists» или «database is locked» — повторяем, схема уже будет на месте.
        for (var attempt = 1;; attempt++)
        {
            try
            {
                await using var inner = scope.BeginLifetimeScope();
                var context = inner.Resolve<AppDbContext>();
                await DbSchemaMigrator.UpgradeAsync(context, ct);
                return;
            }
            catch (SqliteException) when (attempt < 5)
            {
                await Task.Delay(100 * attempt, ct);
            }
        }
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}

internal static class DbSchemaMigrator
{
    public static async Task UpgradeAsync(AppDbContext context, CancellationToken ct)
    {
        var history = context.GetService<IHistoryRepository>();
        var migrations = context.GetService<IMigrationsAssembly>();
        var migrationIds = migrations.Migrations.Keys.Order(StringComparer.Ordinal).ToArray();
        if (migrationIds.Length == 0)
            throw new InvalidOperationException("Tasker.Storage.Db has no EF Core migrations");

        var historyExists = await history.ExistsAsync(ct);
        var hasApplicationTables = await HasApplicationTablesAsync(context, ct);
        var applied = historyExists ? await history.GetAppliedMigrationsAsync(ct) : [];

        // До появления миграций Tasker создавал схему через EnsureCreated и не вёл историю.
        // Такую базу можно принять только после приведения её схемы к текущей: иначе
        // миграция попытается создать уже существующие таблицы или столбцы и упадёт.
        if (hasApplicationTables && applied.Count == 0)
        {
            await LegacySchemaRepair.EnsureAsync(context, ct);
            await history.CreateIfNotExistsAsync(ct);
            // Ремонт строит все таблицы, столбцы и индексы по текущей модели, поэтому после него
            // миграции уже нечего выполнять: отмечаем их все, иначе следующая добавленная миграция
            // попытается создать таблицу, которую ремонт уже создал.
            foreach (var migrationId in migrationIds)
                await context.Database.ExecuteSqlRawAsync(
                    history.GetInsertScript(new HistoryRow(migrationId, ProductInfo.GetVersion())), ct);
        }

        await context.Database.MigrateAsync(ct);

        // Раньше ремонт схемы выполнялся при каждом старте. Он остаётся страховкой для
        // старых/повреждённых баз, где, например, вручную удалили таблицу или колонку:
        // операции ниже идемпотентны и не меняют уже актуальную схему.
        await LegacySchemaRepair.EnsureAsync(context, ct);
    }

    private static async Task<bool> HasApplicationTablesAsync(AppDbContext context, CancellationToken ct)
    {
        var connection = context.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close) await connection.OpenAsync(ct);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = context.Database.IsSqlite()
                ? "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' AND name <> '__EFMigrationsHistory')"
                : "SELECT EXISTS(SELECT 1 FROM information_schema.tables WHERE table_schema = current_schema() AND table_name <> '__EFMigrationsHistory')";
            return Convert.ToInt64(await command.ExecuteScalarAsync(ct) ?? 0) != 0;
        }
        finally
        {
            if (close) await connection.CloseAsync();
        }
    }
}

/// <summary>
/// Идемпотентное доведение старой схемы без истории миграций. EF-миграции отвечают
/// за версии схемы; этот код нужен только для принятия баз, созданных до их появления,
/// и для восстановления объектов, удалённых вручную в уже существующей базе.
/// </summary>
internal static class LegacySchemaRepair
{
#pragma warning disable EF1002 // identifiers are fixed constants in this file, not user input
    private static readonly (string Table, string Column, string Sqlite, string Postgres)[] Columns =
    [
        ("link_types", "AllowCycles", "INTEGER NOT NULL DEFAULT 1", "boolean NOT NULL DEFAULT TRUE"),
        ("link_types", "Hierarchical", "INTEGER NOT NULL DEFAULT 0", "boolean NOT NULL DEFAULT FALSE"),
        ("tasks", "ExternalId", "TEXT NULL", "text NULL"),
        ("tasks", "CreatedBy", "TEXT NULL", "uuid NULL"),
        ("statuses", "Icon", "TEXT NULL", "character varying(16) NULL"),
        ("board_columns", "Query", "TEXT NULL", "text NULL"),
        ("project_members", "AgentRights", "INTEGER NULL", "integer NULL"),
    ];

    public static async Task EnsureAsync(AppDbContext context, CancellationToken ct)
    {
        var script = context.Database.GenerateCreateScript().Split(';');
        var tables = script.Select(x => Normalize(x.Trim())).Where(x => x.StartsWith("CREATE TABLE ", StringComparison.Ordinal) && !x.Contains("\"__EFMigrationsHistory\"", StringComparison.Ordinal));
        foreach (var sql in tables) await context.Database.ExecuteSqlRawAsync(sql, ct);

        var allowCyclesWasAdded = await AddColumn(context, "link_types", "AllowCycles", "INTEGER NOT NULL DEFAULT 1", "boolean NOT NULL DEFAULT TRUE", ct);
        foreach (var column in Columns.Skip(1))
            await AddColumn(context, column.Table, column.Column, column.Sqlite, column.Postgres, ct);

        // Do this only after both link-type columns exist: the EF query reads both.
        if (allowCyclesWasAdded)
        {
            foreach (var type in await context.LinkTypes.ToArrayAsync(ct))
                if (type.Id == Core.Links.DefaultLinkTypes.IdOf(type.ProjectId, "blocks"))
                    type.AllowCycles = false;
            await context.SaveChangesAsync(ct);
        }

        await EnsureActivityAsync(context, ct);

        var indexes = script.Select(x => Normalize(x.Trim())).Where(x => x.StartsWith("CREATE INDEX ", StringComparison.Ordinal) || x.StartsWith("CREATE UNIQUE INDEX ", StringComparison.Ordinal));
        foreach (var sql in indexes) await context.Database.ExecuteSqlRawAsync(sql, ct);
    }

    private static string Normalize(string sql)
    {
        if (sql.StartsWith("CREATE TABLE ", StringComparison.Ordinal))
            return "CREATE TABLE IF NOT EXISTS " + sql["CREATE TABLE ".Length..];
        if (sql.StartsWith("CREATE UNIQUE INDEX ", StringComparison.Ordinal))
            return "CREATE UNIQUE INDEX IF NOT EXISTS " + sql["CREATE UNIQUE INDEX ".Length..];
        if (sql.StartsWith("CREATE INDEX ", StringComparison.Ordinal))
            return "CREATE INDEX IF NOT EXISTS " + sql["CREATE INDEX ".Length..];
        return sql;
    }

    private static async Task<bool> AddColumn(AppDbContext context, string table, string column, string sqliteType, string postgresType, CancellationToken ct)
    {
        try
        {
            await context.Database.ExecuteSqlRawAsync($"SELECT \"{column}\" FROM \"{table}\" WHERE 1 = 0", ct);
            return false;
        }
        catch (DbException)
        {
            // Столбца нет — добавляем ниже.
        }

        await context.Database.ExecuteSqlRawAsync(context.Database.IsSqlite()
            ? $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {sqliteType}"
            : $"ALTER TABLE \"{table}\" ADD COLUMN IF NOT EXISTS \"{column}\" {postgresType}", ct);
        return true;
    }

    private static async Task EnsureActivityAsync(AppDbContext context, CancellationToken ct)
    {
        var sequence = context.Database.IsSqlite()
            ? "INTEGER PRIMARY KEY AUTOINCREMENT"
            : "BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY";
        await context.Database.ExecuteSqlRawAsync($"""
            CREATE TABLE IF NOT EXISTS task_activity (
                seq {sequence}, agent TEXT NOT NULL, project TEXT, task TEXT,
                operation INTEGER NOT NULL, outcome INTEGER NOT NULL, at_ticks BIGINT NOT NULL,
                before_snapshot TEXT NULL, after_snapshot TEXT NULL, tool TEXT NULL,
                entity_kind TEXT NULL, entity_id TEXT NULL, comment_before TEXT NULL,
                comment_after TEXT NULL, entity_before TEXT NULL, entity_after TEXT NULL
            )
            """, ct);
        foreach (var column in new[] { "before_snapshot", "after_snapshot", "tool", "entity_kind", "entity_id", "comment_before", "comment_after", "entity_before", "entity_after" })
            await AddColumn(context, "task_activity", column, "TEXT NULL", "TEXT NULL", ct);

        await context.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS task_activity_agent_seq ON task_activity(agent, seq DESC)", ct);
        await context.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS task_activity_lock (id INTEGER PRIMARY KEY)", ct);
        await context.Database.ExecuteSqlRawAsync(context.Database.IsSqlite()
            ? "INSERT OR IGNORE INTO task_activity_lock(id) VALUES (1)"
            : "INSERT INTO task_activity_lock(id) VALUES (1) ON CONFLICT (id) DO NOTHING", ct);
    }
#pragma warning restore EF1002
}
