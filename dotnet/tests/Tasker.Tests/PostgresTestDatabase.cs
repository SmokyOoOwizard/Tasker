using Npgsql;

namespace Tasker.Tests;

/// <summary>
/// Отдельная временная база для каждого Postgres-теста. Строка подключения берётся из
/// <c>TASKER_TEST_POSTGRES</c>; роль должна иметь право CREATE DATABASE.
/// </summary>
internal sealed class PostgresTestDatabase : IAsyncDisposable
{
    private const string EnvironmentVariable = "TASKER_TEST_POSTGRES";
    private readonly string _adminConnectionString;
    private readonly string _database;

    private PostgresTestDatabase(string adminConnectionString, string database, string connectionString)
    {
        _adminConnectionString = adminConnectionString;
        _database = database;
        ConnectionString = connectionString;
    }

    public string ConnectionString { get; }

    public static async Task<PostgresTestDatabase?> CreateAsync()
    {
        var configured = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(configured)) return null;

        var database = "tasker_test_" + Guid.NewGuid().ToString("N");
        var admin = new NpgsqlConnectionStringBuilder(configured) { Database = "postgres" };
        await using (var connection = new NpgsqlConnection(admin.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE \"{database}\"";
            await command.ExecuteNonQueryAsync();
        }

        var test = new NpgsqlConnectionStringBuilder(configured) { Database = database };
        return new PostgresTestDatabase(configured, database, test.ConnectionString);
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        var admin = new NpgsqlConnectionStringBuilder(_adminConnectionString) { Database = "postgres" };
        await using var connection = new NpgsqlConnection(admin.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)";
        await command.ExecuteNonQueryAsync();
    }
}
