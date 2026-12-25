using System.Net;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Common.Security;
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
            "GET /api/auth/me",
            "GET /api/categories",
            "GET /api/categories/summary",
            "GET /api/dashboard/summary",
            "GET /api/health",
            "GET /api/integrations/notion/databases/{id}/properties",
            "GET /api/loans",
            "GET /api/settings",
            "GET /api/sync/notion/names",
            "GET /api/sync/notion/outbox",
            "GET /api/sync/notion/outbox/{jobId:long}",
            "GET /api/transactions",
            "POST /api/auth/login",
            "POST /api/auth/logout",
            "POST /api/auth/logout-all",
            "POST /api/auth/register",
            "POST /api/categories",
            "POST /api/integrations/notion/connect",
            "POST /api/integrations/notion/databases",
            "POST /api/integrations/notion/test",
            "POST /api/loans",
            "POST /api/sync/notion/icons",
            "POST /api/sync/notion/names",
            "POST /api/sync/notion/outbox/retry",
            "POST /api/sync/notion/outbox/{jobId:long}/resolve",
            "POST /api/sync/notion/pull",
            "POST /api/transactions",
            "PUT /api/auth/email",
            "PUT /api/categories/{id}",
            "PUT /api/integrations/notion/database",
            "PUT /api/integrations/notion/mapping",
            "PUT /api/integrations/notion/push",
            "PUT /api/loans/{id}",
            "PUT /api/settings",
            "PUT /api/settings/password",
            "PUT /api/transactions/{id}",
        ];

        Assert.Equal(expectedRoutes, actualRoutes);
    }

    [Fact]
    public async Task EveryRouteExceptThePublicOnes_Returns401WithoutSession()
    {
        string[] publicRoutes = ["GET /api/health", "POST /api/auth/login", "POST /api/auth/register"];
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(ClientRequestMiddleware.HeaderName, "test");

        var routes = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(ep => (ep.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                .Select(method => (Method: method, Pattern: ep.RoutePattern.RawText ?? string.Empty)))
            .Where(route => !publicRoutes.Contains($"{route.Method} {route.Pattern}"))
            .ToList();
        Assert.NotEmpty(routes);

        foreach (var (method, pattern) in routes)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), pattern.Replace("{id}", "1").Replace("{jobId:long}", "1"));
            var response = await client.SendAsync(request);
            Assert.True(
                response.StatusCode == HttpStatusCode.Unauthorized,
                $"{method} {pattern} respondeu {(int)response.StatusCode} sem sessão.");
        }
    }

    private sealed class FakeDbFactory : IDatabaseConnectionFactory
    {
        public bool IsConfigured => false;
        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(new DatabaseHealthStatus("not_configured"));
    }
}
