using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Common.Logging;
using ControleGastos.Api.Features.Notion;
using ControleGastos.Api.Features.Transactions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ControleGastos.Api.Tests;

public sealed class RequestLoggingTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _baseFactory;

    public RequestLoggingTests(WebApplicationFactory<Program> factory)
    {
        _baseFactory = factory;
    }

    [Fact]
    public async Task RequestLogging_Logs200WithRouteTemplateAndHidesSensitiveValues()
    {
        var sink = new InMemoryLoggerProvider();
        using var factory = CreateFactory(sink, new OkTransactionsRepo());
        using var client = factory.CreateAuthenticatedClient();

        // 200 with route template {id} (not actual value 42)
        var deleteRes = await client.DeleteAsync("/api/transactions/42");
        Assert.Equal(HttpStatusCode.NoContent, deleteRes.StatusCode);

        var deleteLog = LastRequestLog(sink);
        Assert.Equal(LogLevel.Information, deleteLog.Level);
        Assert.Equal("DELETE", deleteLog.Fields["Method"]);
        Assert.Equal("/api/transactions/{id}", deleteLog.Fields["Route"]);
        Assert.Equal(204, deleteLog.Fields["StatusCode"]);
        Assert.DoesNotContain("transactions/42", deleteLog.Message);

        // Query string with sensitive search text must not appear in log
        var searchRes = await client.GetAsync("/api/transactions?search=SegredoUltraConfidencial");
        Assert.Equal(HttpStatusCode.OK, searchRes.StatusCode);
        var searchLog = LastRequestLog(sink);
        Assert.Equal("/api/transactions", searchLog.Fields["Route"]);
        Assert.DoesNotContain("SegredoUltraConfidencial", searchLog.Message);

        // Body with Notion token must not appear in log
        var notionRes = await client.PostAsJsonAsync("/api/integrations/notion/test", new { token = "ntn_secret_123456" });
        Assert.Equal(HttpStatusCode.OK, notionRes.StatusCode);
        var notionLog = LastRequestLog(sink);
        Assert.DoesNotContain("ntn_secret_123456", notionLog.Message);
    }

    [Fact]
    public async Task RequestLogging_Logs400_404WithoutRoute_And500WithRouteAndErrorLevel()
    {
        var sink = new InMemoryLoggerProvider();
        using var factory = CreateFactory(sink, new ThrowingTransactionsRepo());
        using var client = factory.CreateAuthenticatedClient();

        // 400
        var badRes = await client.DeleteAsync("/api/transactions/not-a-number");
        Assert.Equal(HttpStatusCode.BadRequest, badRes.StatusCode);
        var badLog = LastRequestLog(sink);
        Assert.Equal(LogLevel.Information, badLog.Level);
        Assert.Equal("/api/transactions/{id}", badLog.Fields["Route"]);
        Assert.Equal(400, badLog.Fields["StatusCode"]);

        // 404 without route
        var notFoundRes = await client.GetAsync("/api/rota-que-nao-existe");
        Assert.Equal(HttpStatusCode.NotFound, notFoundRes.StatusCode);
        var notFoundLog = LastRequestLog(sink);
        Assert.Equal(LogLevel.Information, notFoundLog.Level);
        Assert.Equal("(sem rota)", notFoundLog.Fields["Route"]);
        Assert.Equal(404, notFoundLog.Fields["StatusCode"]);

        // 500 with route and Error level
        var errorRes = await client.GetAsync("/api/transactions");
        Assert.Equal(HttpStatusCode.InternalServerError, errorRes.StatusCode);
        var errorLog = LastRequestLog(sink);
        Assert.Equal(LogLevel.Error, errorLog.Level);
        Assert.Equal("/api/transactions", errorLog.Fields["Route"]);
        Assert.Equal(500, errorLog.Fields["StatusCode"]);
    }

    private WebApplicationFactory<Program> CreateFactory(
        InMemoryLoggerProvider sink,
        ITransactionsRepository transactionsRepo) =>
        _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureLogging(logging =>
            {
                logging.AddProvider(sink);
            });
            builder.ConfigureServices(services =>
            {
                services.AddTestSession();
                services.RemoveAll<IDatabaseConnectionFactory>();
                services.RemoveAll<ITransactionsRepository>();
                services.RemoveAll<INotionApiClient>();

                services.AddSingleton<IDatabaseConnectionFactory, NoDbFactory>();
                services.AddSingleton(transactionsRepo);
                services.AddSingleton<INotionApiClient, OkNotionClient>();
            });
        });

    private static LogEntry LastRequestLog(InMemoryLoggerProvider sink) =>
        sink.Entries.Last(e => e.Category == typeof(RequestLoggingMiddleware).FullName);

    private sealed record LogEntry(
        string Category,
        LogLevel Level,
        string Message,
        IReadOnlyDictionary<string, object?> Fields);

    private sealed class InMemoryLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new InMemoryLogger(categoryName, Entries);
        public void Dispose() { }

        private sealed class InMemoryLogger(string category, ConcurrentQueue<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var fields = new Dictionary<string, object?>();
                if (state is IEnumerable<KeyValuePair<string, object?>> kvps)
                {
                    foreach (var kvp in kvps)
                    {
                        fields[kvp.Key] = kvp.Value;
                    }
                }

                entries.Enqueue(new LogEntry(category, logLevel, formatter(state, exception), fields));
            }
        }
    }

    private sealed class NoDbFactory : IDatabaseConnectionFactory
    {
        public bool IsConfigured => false;
        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(new DatabaseHealthStatus("not_configured"));
    }

    private sealed class OkNotionClient : INotionApiClient
    {
        public Task<NotionConnectionResponse> TestTokenAsync(string token, CancellationToken ct = default) =>
            Task.FromResult(new NotionConnectionResponse(true, "OK", "Workspace"));
        public Task<NotionDatabasesResponse> ListDatabasesAsync(string token, CancellationToken ct = default) =>
            Task.FromResult(new NotionDatabasesResponse(true, "OK", []));
        public Task<NotionDatabasePropertiesResponse> GetDatabasePropertiesAsync(string token, string databaseId, CancellationToken ct = default) =>
            Task.FromResult(new NotionDatabasePropertiesResponse(true, "OK", []));
    }

    private sealed class OkTransactionsRepo : ITransactionsRepository
    {
        public Task<IReadOnlyList<TransactionDto>> ListAsync(Guid userId, TransactionQueryFilter filter, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TransactionDto>>([]);
        public Task<TransactionDto> CreateAsync(Guid userId, TransactionWriteCommand command, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<TransactionDto?> UpdateAsync(Guid userId, long id, TransactionWriteCommand command, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid userId, long id, CancellationToken ct = default) =>
            Task.FromResult(true);
    }

    private sealed class ThrowingTransactionsRepo : ITransactionsRepository
    {
        public Task<IReadOnlyList<TransactionDto>> ListAsync(Guid userId, TransactionQueryFilter filter, CancellationToken ct = default) =>
            throw new InvalidOperationException("Simulated failure");
        public Task<TransactionDto> CreateAsync(Guid userId, TransactionWriteCommand command, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<TransactionDto?> UpdateAsync(Guid userId, long id, TransactionWriteCommand command, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid userId, long id, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}
