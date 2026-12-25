using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ControleGastos.Api.Common.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ControleGastos.Api.Tests;

public sealed class HealthEndpointsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public HealthEndpointsTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDatabaseConnectionFactory>();
                services.AddSingleton<IDatabaseConnectionFactory>(new FakeDatabaseConnectionFactory());
            });
        });
    }

    [Fact]
    public async Task GetHealth_ReturnsOkAndDatabaseStatus()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ok", payload.GetProperty("status").GetString());
        Assert.Equal("connected", payload.GetProperty("database").GetString());
    }

    [Theory]
    [InlineData("08006", HttpStatusCode.ServiceUnavailable)]
    [InlineData("57P03", HttpStatusCode.ServiceUnavailable)]
    [InlineData(null, HttpStatusCode.ServiceUnavailable)]
    [InlineData("42P01", HttpStatusCode.InternalServerError)]
    [InlineData("23505", HttpStatusCode.InternalServerError)]
    public async Task DatabaseFailure_Returns503OnlyWhenTheConnectionFailed(string? sqlState, HttpStatusCode expected)
    {
        const string detail = "segredo-interno";
        NpgsqlException error = sqlState is null
            ? new NpgsqlException(detail, new System.Net.Sockets.SocketException())
            : new PostgresException(detail, "ERROR", "ERROR", sqlState);
        using var client = _factory
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                services.AddTestSession();
                services.RemoveAll<IDatabaseConnectionFactory>();
                services.AddSingleton<IDatabaseConnectionFactory>(new FakeDatabaseConnectionFactory(error));
            }))
            .CreateAuthenticatedClient();

        var response = await client.GetAsync("/api/transactions");

        Assert.Equal(expected, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(detail, body);
        Assert.Equal(expected == HttpStatusCode.ServiceUnavailable, body.Contains("indispon"));
    }

    private sealed class FakeDatabaseConnectionFactory(Exception? error = null) : IDatabaseConnectionFactory
    {
        public bool IsConfigured => true;

        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken = default) =>
            throw error ?? new NotSupportedException("Unit tests must not open real PostgreSQL connections.");

        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new DatabaseHealthStatus("connected"));
    }
}
