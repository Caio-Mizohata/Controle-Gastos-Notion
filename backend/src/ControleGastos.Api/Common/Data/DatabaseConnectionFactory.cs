using Dapper;
using Npgsql;

namespace ControleGastos.Api.Common.Data;

public interface IDatabaseConnectionFactory
{
    bool IsConfigured { get; }
    Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken = default);
    Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken cancellationToken = default);
}

public sealed record DatabaseHealthStatus(string State, string? Detail = null);

public sealed class NpgsqlConnectionFactory : IDatabaseConnectionFactory, IAsyncDisposable
{
    private readonly NpgsqlDataSource? _dataSource;
    private readonly ILogger<NpgsqlConnectionFactory> _logger;

    public NpgsqlConnectionFactory(
        IConfiguration configuration,
        ILogger<NpgsqlConnectionFactory> logger)
    {
        _logger = logger;
        var connectionString = ResolveConnectionString(configuration);
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            var builder = new NpgsqlDataSourceBuilder(connectionString);
            _dataSource = builder.Build();
        }
    }

    private static string? ResolveConnectionString(IConfiguration configuration)
    {
        var explicitConn = configuration.GetConnectionString("NotionFinanceiro");
        if (!string.IsNullOrWhiteSpace(explicitConn))
        {
            return explicitConn;
        }

        var host = configuration["DB_HOST"];
        var database = configuration["DB_NAME"];
        var username = configuration["DB_USER"];
        var password = configuration["DB_PASSWORD"];

        if (string.IsNullOrWhiteSpace(host) ||
            string.IsNullOrWhiteSpace(database) ||
            string.IsNullOrWhiteSpace(username))
        {
            return null;
        }

        var port = int.TryParse(configuration["DB_PORT"], out var parsedPort) ? parsedPort : 5432;
        var csb = new NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = port,
            Database = database,
            Username = username,
            Password = password ?? string.Empty,
        };

        return csb.ConnectionString;
    }

    public bool IsConfigured => _dataSource is not null;

    public async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        if (_dataSource is null)
        {
            throw new InvalidOperationException(
                "Connection string 'ConnectionStrings:NotionFinanceiro' is not configured.");
        }

        return await _dataSource.OpenConnectionAsync(cancellationToken);
    }

    public async Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        if (_dataSource is null)
        {
            return new DatabaseHealthStatus(
                "not_configured",
                "Configure ConnectionStrings:NotionFinanceiro via dotnet user-secrets ou variável de ambiente.");
        }

        try
        {
            await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
            var ping = await connection.ExecuteScalarAsync<int>(
                new CommandDefinition("SELECT 1", cancellationToken: cancellationToken));

            return ping == 1
                ? new DatabaseHealthStatus("connected")
                : new DatabaseHealthStatus("unreachable", "Unexpected ping result.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Falha ao conectar ao PostgreSQL");
            return new DatabaseHealthStatus("unreachable");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync();
        }
    }
}
