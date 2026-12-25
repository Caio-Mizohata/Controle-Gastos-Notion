using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Categories;
using ControleGastos.Api.Features.Transactions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ControleGastos.Api.Tests;

public sealed class TransactionsWriteEndpointsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public TransactionsWriteEndpointsTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureServices(services =>
            {
                services.AddTestSession();
                services.RemoveAll<IDatabaseConnectionFactory>();
                services.RemoveAll<ITransactionsRepository>();
                services.RemoveAll<ICategoriesRepository>();

                services.AddSingleton<IDatabaseConnectionFactory, FakeDbFactory>();
                services.AddSingleton<ICategoriesRepository, FakeCategoriesRepo>();
                services.AddSingleton<ITransactionsRepository, InMemoryTransactionsRepo>();
            });
        });
    }

    [Fact]
    public async Task CreateUpdateAndDeleteTransaction_WorksEndToEnd()
    {
        using var client = _factory.CreateAuthenticatedClient();

        // POST valid
        var createRes = await client.PostAsJsonAsync("/api/transactions", new
        {
            title = "Supermercado",
            type = "expense",
            categoryId = "cat-alimentacao",
            bank = "C6 Bank",
            date = "2026-12-21",
            amountCents = 12_500,
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var created = await createRes.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetString();
        Assert.NotNull(id);
        Assert.Equal("Supermercado", created.GetProperty("title").GetString());
        Assert.Equal(12_500L, created.GetProperty("amountCents").GetInt64());

        // PUT update
        var updateRes = await client.PutAsJsonAsync($"/api/transactions/{id}", new
        {
            title = "Supermercado atualizado",
            type = "expense",
            categoryId = "cat-alimentacao",
            bank = "Santander",
            date = "2026-12-21",
            amountCents = 15_000,
        });
        Assert.Equal(HttpStatusCode.OK, updateRes.StatusCode);
        var updated = await updateRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Supermercado atualizado", updated.GetProperty("title").GetString());
        Assert.Equal(15_000L, updated.GetProperty("amountCents").GetInt64());

        // DELETE
        var deleteRes = await client.DeleteAsync($"/api/transactions/{id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteRes.StatusCode);

        // DELETE again -> 404
        var deleteAgain = await client.DeleteAsync($"/api/transactions/{id}");
        Assert.Equal(HttpStatusCode.NotFound, deleteAgain.StatusCode);
    }

    [Theory]
    [InlineData("", "expense", "cat-alimentacao", "2026-12-21", 1000, "Informe a descrição da transação.")]
    [InlineData("Almoço", "other", "cat-alimentacao", "2026-12-21", 1000, "Tipo inválido. Use 'income' ou 'expense'.")]
    [InlineData("Almoço", "expense", "cat-alimentacao", "2026-12-21", 0, "Informe um valor maior que zero.")]
    [InlineData("Almoço", "expense", "cat-alimentacao", "21/12/2026", 1000, "Informe uma data válida no formato YYYY-MM-DD.")]
    [InlineData("Almoço", "expense", "", "2026-12-21", 1000, "Selecione uma categoria.")]
    [InlineData("Almoço", "expense", "cat-servicos", "2026-12-21", 1000, "Categoria não encontrada. Atualize a página e selecione novamente.")]
    public async Task CreateTransaction_InvalidPayload_ReturnsBadRequestWithExpectedMessage(
        string title,
        string type,
        string categoryId,
        string date,
        long amountCents,
        string expectedMessage)
    {
        using var client = _factory.CreateAuthenticatedClient();

        var res = await client.PostAsJsonAsync("/api/transactions", new
        {
            title,
            type,
            categoryId,
            bank = "C6 Bank",
            date,
            amountCents,
        });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(expectedMessage, body.GetProperty("message").GetString());
    }

    private sealed class FakeDbFactory : IDatabaseConnectionFactory
    {
        public bool IsConfigured => false;
        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(new DatabaseHealthStatus("connected"));
    }

    private sealed class FakeCategoriesRepo : ICategoriesRepository
    {
        public Task<IReadOnlyList<CategoryDto>> ListAsync(Guid userId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CategoryDto>>([
                new CategoryDto("cat-alimentacao", "Alimentação", "transaction", "expense"),
            ]);

        public Task<IReadOnlyList<CategorySummaryDto>> ListSummaryAsync(Guid userId, DateOnly start, DateOnly end, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CategorySummaryDto>>([]);

        public Task<CategoryWriteResult> CreateAsync(Guid userId, CategoryWriteCommand command, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<CategoryWriteResult> UpdateAsync(Guid userId, string id, CategoryWriteCommand command, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<CategoryDeleteResult> DeleteAsync(Guid userId, string id, string? scope = null, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private sealed class InMemoryTransactionsRepo : ITransactionsRepository
    {
        private long _seq = 100;
        private readonly Dictionary<long, TransactionDto> _items = [];

        public Task<IReadOnlyList<TransactionDto>> ListAsync(Guid userId, TransactionQueryFilter filter, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TransactionDto>>(_items.Values.ToList());

        public Task<TransactionDto> CreateAsync(Guid userId, TransactionWriteCommand command, CancellationToken ct = default)
        {
            var id = ++_seq;
            var dto = new TransactionDto(
                id.ToString(),
                command.Title,
                command.Type,
                DomainMappers.ToCategoryId(command.CategoryName),
                command.Bank,
                command.Date.ToString("yyyy-MM-dd"),
                command.AmountCents);
            _items[id] = dto;
            return Task.FromResult(dto);
        }

        public Task<TransactionDto?> UpdateAsync(Guid userId, long id, TransactionWriteCommand command, CancellationToken ct = default)
        {
            if (!_items.ContainsKey(id)) return Task.FromResult<TransactionDto?>(null);
            var dto = new TransactionDto(
                id.ToString(),
                command.Title,
                command.Type,
                DomainMappers.ToCategoryId(command.CategoryName),
                command.Bank,
                command.Date.ToString("yyyy-MM-dd"),
                command.AmountCents);
            _items[id] = dto;
            return Task.FromResult<TransactionDto?>(dto);
        }

        public Task<bool> DeleteAsync(Guid userId, long id, CancellationToken ct = default) =>
            Task.FromResult(_items.Remove(id));
    }
}
