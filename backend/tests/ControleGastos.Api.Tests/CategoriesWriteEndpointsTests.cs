using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Categories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ControleGastos.Api.Tests;

public sealed class CategoriesWriteEndpointsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public CategoriesWriteEndpointsTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureServices(services =>
            {
                services.AddTestSession();
                services.RemoveAll<IDatabaseConnectionFactory>();
                services.RemoveAll<ICategoriesRepository>();

                services.AddSingleton<IDatabaseConnectionFactory, NoOpDbFactory>();
                services.AddSingleton<ICategoriesRepository, InMemoryCategoriesRepository>();
            });
        });
    }

    [Fact]
    public async Task PostCategory_ValidPayload_ReturnsCreated()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var response = await client.PostAsJsonAsync("/api/categories", new
        {
            name = "Educação",
            scope = "transaction",
            kind = "expense",
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("cat-educacao", json.GetProperty("id").GetString());
        Assert.Equal("Educação", json.GetProperty("name").GetString());
        Assert.Equal("transaction", json.GetProperty("scope").GetString());
        Assert.Equal("expense", json.GetProperty("kind").GetString());
    }

    [Fact]
    public async Task PostCategory_DuplicateInSameScope_ReturnsConflict()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var response = await client.PostAsJsonAsync("/api/categories", new
        {
            name = "Moradia",
            scope = "transaction",
            kind = "expense",
        });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task PostCategory_InvalidScope_ReturnsBadRequest()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var response = await client.PostAsJsonAsync("/api/categories", new
        {
            name = "Investimentos",
            scope = "invalid",
            kind = "income",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PutCategory_UpdatesAndReturnsOk()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var response = await client.PutAsJsonAsync("/api/categories/cat-moradia", new
        {
            name = "Casa",
            scope = "transaction",
            kind = "expense",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("cat-casa", json.GetProperty("id").GetString());
        Assert.Equal("Casa", json.GetProperty("name").GetString());
    }

    [Fact]
    public async Task DeleteCategory_InUseReturnsConflict_UnusedReturnsNoContent()
    {
        using var client = _factory.CreateAuthenticatedClient();

        var conflictRes = await client.DeleteAsync("/api/categories/cat-em-uso?scope=transaction");
        Assert.Equal(HttpStatusCode.Conflict, conflictRes.StatusCode);

        var okRes = await client.DeleteAsync("/api/categories/cat-livre?scope=loan");
        Assert.Equal(HttpStatusCode.NoContent, okRes.StatusCode);
    }

    private sealed class NoOpDbFactory : IDatabaseConnectionFactory
    {
        public bool IsConfigured => false;
        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) =>
            Task.FromResult(new DatabaseHealthStatus("connected"));
    }

    private sealed class InMemoryCategoriesRepository : ICategoriesRepository
    {
        private readonly List<CategoryDto> _items =
        [
            new("cat-moradia", "Moradia", "transaction", "expense"),
            new("cat-em-uso", "Em Uso", "transaction", "expense"),
            new("cat-livre", "Livre", "loan", "expense"),
        ];

        public Task<IReadOnlyList<CategoryDto>> ListAsync(Guid userId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CategoryDto>>(_items.ToList());

        public Task<IReadOnlyList<CategorySummaryDto>> ListSummaryAsync(Guid userId, DateOnly start, DateOnly end, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CategorySummaryDto>>([]);

        public Task<CategoryWriteResult> CreateAsync(Guid userId, CategoryWriteCommand command, CancellationToken ct = default)
        {
            if (_items.Any(c => c.Scope == command.Scope && c.Id == command.Id))
            {
                return Task.FromResult(new CategoryWriteResult(CategoryWriteStatus.Conflict, Error: "Duplicada."));
            }
            var created = new CategoryDto(command.Id, command.Name, command.Scope, command.Kind);
            _items.Add(created);
            return Task.FromResult(new CategoryWriteResult(CategoryWriteStatus.Ok, created));
        }

        public Task<CategoryWriteResult> UpdateAsync(Guid userId, string id, CategoryWriteCommand command, CancellationToken ct = default)
        {
            var idx = _items.FindIndex(c => c.Id == id && c.Scope == command.Scope);
            if (idx < 0)
            {
                return Task.FromResult(new CategoryWriteResult(CategoryWriteStatus.NotFound, Error: "Não encontrada."));
            }
            var updated = new CategoryDto(command.Id, command.Name, command.Scope, command.Kind);
            _items[idx] = updated;
            return Task.FromResult(new CategoryWriteResult(CategoryWriteStatus.Ok, updated));
        }

        public Task<CategoryDeleteResult> DeleteAsync(Guid userId, string id, string? scope = null, CancellationToken ct = default)
        {
            if (id == "cat-em-uso")
            {
                return Task.FromResult(new CategoryDeleteResult(CategoryWriteStatus.Conflict, "Em uso."));
            }
            var removed = _items.RemoveAll(c => c.Id == id && (scope is null || c.Scope == scope));
            return Task.FromResult(removed > 0
                ? new CategoryDeleteResult(CategoryWriteStatus.Ok)
                : new CategoryDeleteResult(CategoryWriteStatus.NotFound, "Não encontrada."));
        }
    }
}
