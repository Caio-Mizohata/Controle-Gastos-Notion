using ControleGastos.Api.Common.Data;
using Npgsql;

namespace ControleGastos.Api.Tests;

/// <summary>
/// Disposable PostgreSQL for SQL tests, from TEST_POSTGRES or backend/.env.test. Every test drops
/// and recreates the money_os schema, so only databases whose name ends in "_teste" are accepted.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime, IDatabaseConnectionFactory
{
    private const string RequiredSuffix = "_teste";
    private const long RunLock = 7_201_446_213;

    public static readonly string? ConnectionString = ReadConnectionString();

    private NpgsqlDataSource? _dataSource;
    private NpgsqlConnection? _lockConnection;

    public bool IsConfigured => _dataSource is not null;

    public async Task InitializeAsync()
    {
        if (ConnectionString is null)
        {
            return;
        }

        EnsureTestDatabase(new NpgsqlConnectionStringBuilder(ConnectionString).Database);
        _dataSource = NpgsqlDataSource.Create(ConnectionString);

        // Two simultaneous runs would drop each other's schema.
        _lockConnection = await _dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("SELECT current_database()", _lockConnection);
        EnsureTestDatabase((string?)await command.ExecuteScalarAsync());
        command.CommandText = $"SELECT pg_advisory_lock({RunLock})";
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        if (_lockConnection is not null)
        {
            await _lockConnection.DisposeAsync();
        }

        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync();
        }
    }

    public async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken = default) =>
        await (_dataSource ?? throw new InvalidOperationException("Test database is not configured."))
            .OpenConnectionAsync(cancellationToken);

    public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new DatabaseHealthStatus("connected"));

    public Task ResetAsync() => ExecuteAsync(DropSchemaSql + ReadSql("schema.sql"));

    public const string DropSchemaSql = "DROP SCHEMA IF EXISTS money_os CASCADE;\n";

    public static string ReadSql(string fileName) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName));

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = await OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    internal static void EnsureTestDatabase(string? database)
    {
        if (database?.EndsWith(RequiredSuffix, StringComparison.Ordinal) != true)
        {
            throw new InvalidOperationException(
                $"Os testes apagam o schema money_os e só rodam em bancos terminados em '{RequiredSuffix}'.");
        }
    }

    private static string? ReadConnectionString()
    {
        const string key = "TEST_POSTGRES";
        var fromEnvironment = Environment.GetEnvironmentVariable(key);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            return fromEnvironment;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, ".env.test");
            if (File.Exists(path))
            {
                return File.ReadLines(path)
                    .Select(line => line.Trim())
                    .FirstOrDefault(line => line.StartsWith($"{key}=", StringComparison.Ordinal))?[(key.Length + 1)..]
                    .Trim().Trim('"', '\'');
            }
        }

        return null;
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}

/// <summary>Skipped, visibly, when no test database is configured.</summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute() => Skip = PostgresSkip.Reason;
}

public sealed class PostgresTheoryAttribute : TheoryAttribute
{
    public PostgresTheoryAttribute() => Skip = PostgresSkip.Reason;
}

internal static class PostgresSkip
{
    public static string? Reason => PostgresFixture.ConnectionString is null
        ? "Defina TEST_POSTGRES em backend/.env.test para testar o SQL em um banco descartável."
        : null;
}

public sealed class PostgresGuardTests
{
    [Theory]
    [InlineData("Notion_Financeiro")]
    [InlineData("notion_financeiro_teste2")]
    [InlineData("")]
    [InlineData(null)]
    public void EnsureTestDatabase_RefusesOtherDatabases(string? database) =>
        Assert.Throws<InvalidOperationException>(() => PostgresFixture.EnsureTestDatabase(database));

    [Fact]
    public void EnsureTestDatabase_AcceptsTestDatabase() =>
        PostgresFixture.EnsureTestDatabase("notion_financeiro_teste");
}
