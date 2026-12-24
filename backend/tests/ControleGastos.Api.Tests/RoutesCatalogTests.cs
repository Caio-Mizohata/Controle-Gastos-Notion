using ControleGastos.Api.Common.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ControleGastos.Api.Tests;

public sealed class RoutesCatalogTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public RoutesCatalogTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDatabaseConnectionFactory>();
                services.AddSingleton<IDatabaseConnectionFactory, FakeDbFactory>();
            });
        });
    }

    [Fact]
    public void RegisteredApiRoutes_MatchExpectedCatalog()
    {
        var dataSource = _factory.Services.GetRequiredService<EndpointDataSource>();

        var actualRoutes = dataSource.Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(ep =>
            {
                var methods = ep.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
                var pattern = ep.RoutePattern.RawText ?? string.Empty;
                return methods.Select(m => $"{m} {pattern}");
            })
            .OrderBy(r => r, StringComparer.Ordinal)
            .ToArray();

        string[] expectedRoutes =
        [
            "DELETE /api/categories/{id}",
            "DELETE /api/integrations/notion",
            "DELETE /api/loans/{id}",
            "DELETE /api/transactions/{id}",
            "GET /api/categories",
            "GET /api/categories/summary",
            "GET /api/dashboard/summary",
            "GET /api/health",
            "GET /api/integrations/notion/databases/{id}/properties",
            "GET /api/loans",
            "GET /api/settings",
            "GET /api/transactions",
            "POST /api/categories",
            "POST /api/integrations/notion/connect",
            "POST /api/integrations/notion/databases",
            "POST /api/integrations/notion/test",
            "POST /api/loans",
            "POST /api/sync/notion/pull",
            "POST /api/transactions",
            "PUT /api/categories/{id}",
            "PUT /api/integrations/notion/database",
            "PUT /api/integrations/notion/mapping",
            "PUT /api/loans/{id}",
            "PUT /api/settings",
            "PUT /api/settings/password",
            "PUT /api/transactions/{id}",
        ];

        Assert.Equal(expectedRoutes, actualRoutes);
    }

    private sealed class FakeDbFactory : IDatabaseConnectionFactory
    {
        public bool IsConfigured => false;
        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(new DatabaseHealthStatus("not_configured"));
    }
}
