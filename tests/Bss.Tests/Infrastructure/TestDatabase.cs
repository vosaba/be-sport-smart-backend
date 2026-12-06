using Npgsql;

namespace Bss.Tests.Infrastructure;

/// <summary>
/// The two databases (core and identity) one test factory uses on the throwaway test server.
/// The server comes from BSS_TEST_POSTGRES (set by the `tests` compose service); the database names are
/// always bss_test_{name}_core and bss_test_{name}_identity, and they are dropped and recreated at the start.
/// </summary>
public sealed class TestDatabase
{
    public const string ServerVariable = "BSS_TEST_POSTGRES";
    public const string AllowOtherHostVariable = "BSS_TEST_POSTGRES_ALLOW_OTHER_HOST";
    private const string ExpectedHost = "db-test";
    private const string NamePrefix = "bss_test_";

    private readonly NpgsqlConnectionStringBuilder _server;

    public TestDatabase(string name)
    {
        var server = Environment.GetEnvironmentVariable(ServerVariable);
        if (string.IsNullOrWhiteSpace(server))
        {
            throw new InvalidOperationException(
                $"{ServerVariable} is not set. Run the backend tests in their container: " +
                "`docker compose --profile test run --rm tests` in ~/projects/run/be-sport-smart.");
        }

        _server = new NpgsqlConnectionStringBuilder(server);

        // Never point the tests at a real database (the production copy is `db`; 5432 and 5433 on the host
        // belong to another project). Only the compose `db-test` server is accepted unless explicitly allowed.
        if (!string.Equals(_server.Host, ExpectedHost, StringComparison.OrdinalIgnoreCase)
            && Environment.GetEnvironmentVariable(AllowOtherHostVariable) != "true")
        {
            throw new InvalidOperationException(
                $"{ServerVariable} points at host '{_server.Host}', not '{ExpectedHost}'. " +
                $"Set {AllowOtherHostVariable}=true only for another throwaway server.");
        }

        CoreDatabase = $"{NamePrefix}{name}_core";
        IdentityDatabase = $"{NamePrefix}{name}_identity";
    }

    public string CoreDatabase { get; }

    public string IdentityDatabase { get; }

    public string CoreConnectionString => ConnectionString(CoreDatabase, pooling: true);

    public string IdentityConnectionString => ConnectionString(IdentityDatabase, pooling: true);

    /// <summary>Drops both databases if they exist; the app's migrations create them again.</summary>
    public async Task ResetAsync()
    {
        await using var connection = new NpgsqlConnection(ConnectionString("postgres", pooling: false));
        await connection.OpenAsync();

        foreach (var database in new[] { CoreDatabase, IdentityDatabase })
        {
            if (!database.StartsWith(NamePrefix, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Refusing to drop '{database}'.");
            }

            await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", connection);
            await command.ExecuteNonQueryAsync();
        }
    }

    /// <summary>Runs a SQL script on the core database (used to load the golden fixture).</summary>
    public async Task ExecuteOnCoreAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString(CoreDatabase, pooling: false));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>A connection string to another database on the same test server (e.g. "postgres").</summary>
    public string ServerConnectionString(string database) => ConnectionString(database, pooling: false);

    private string ConnectionString(string database, bool pooling)
        => new NpgsqlConnectionStringBuilder(_server.ConnectionString)
        {
            Database = database,
            Pooling = pooling,
        }.ConnectionString;
}
