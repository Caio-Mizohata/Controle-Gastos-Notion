using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Categories;
using ControleGastos.Api.Features.Loans;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ControleGastos.Api.Tests;

public sealed class LoansWriteEndpointsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly InMemoryLoansRepository _repo = new();

    public LoansWriteEndpointsTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureServices(services =>
            {
                services.AddTestSession();
                services.RemoveAll<IDatabaseConnectionFactory>();
                services.RemoveAll<ILoansRepository>();
                services.RemoveAll<ICategoriesRepository>();

                services.AddSingleton<IDatabaseConnectionFactory, NoOpDbFactory>();
                services.AddSingleton<ILoansRepository>(_repo);
                services.AddSingleton<ICategoriesRepository, StubCategoriesRepository>();
            });
        });
    }

    [Fact]
    public async Task CreateUpdateAndDeleteLoan_FollowContractAndValidation()
    {
        using var client = _factory.CreateAuthenticatedClient();

        var badRes = await client.PostAsJsonAsync("/api/loans", new
        {
            description = "Teste",
            person = "João",
            categoryId = "cat-lazer",
            paymentMethod = "dinheiro",
            bank = "Nubank",
            date = "2026-12-20",
            amountCents = 15000,
            paid = false,
        });
        Assert.Equal(HttpStatusCode.BadRequest, badRes.StatusCode);

        var unknownCategoryRes = await client.PostAsJsonAsync("/api/loans", new
        {
            description = "Teste",
            person = "João",
            categoryId = "cat-servicos",
            paymentMethod = "pix",
            bank = "Nubank",
            date = "2026-12-20",
            amountCents = 15000,
            paid = false,
        });
        Assert.Equal(HttpStatusCode.BadRequest, unknownCategoryRes.StatusCode);

        var createRes = await client.PostAsJsonAsync("/api/loans", new
        {
            description = "Ingresso show",
            person = "João",
            categoryId = "cat-lazer",
            paymentMethod = "credit",
            bank = "Nubank",
            date = "2026-12-20",
            amountCents = 15000,
            paid = false,
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var created = await createRes.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetString();
        Assert.Equal("Ingresso show", created.GetProperty("description").GetString());
        Assert.Equal("credit", created.GetProperty("paymentMethod").GetString());
        Assert.False(created.GetProperty("paid").GetBoolean());

        var updateRes = await client.PutAsJsonAsync($"/api/loans/{id}", new
        {
            description = "Ingresso show",
            person = "João",
            categoryId = "cat-lazer",
            paymentMethod = "pix",
            bank = "Nubank",
            date = "2026-12-20",
            amountCents = 15000,
            paid = true,
        });
        Assert.Equal(HttpStatusCode.OK, updateRes.StatusCode);
        var updated = await updateRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(updated.GetProperty("paid").GetBoolean());
        Assert.Equal("pix", updated.GetProperty("paymentMethod").GetString());

        var badIdRes = await client.PutAsJsonAsync("/api/loans/abc", new
        {
            description = "X",
            person = "Y",
            categoryId = "cat-lazer",
            paymentMethod = "pix",
            bank = "Nubank",
            date = "2026-12-20",
            amountCents = 100,
            paid = false,
        });
        Assert.Equal(HttpStatusCode.BadRequest, badIdRes.StatusCode);

        var notFoundRes = await client.DeleteAsync("/api/loans/99999");
        Assert.Equal(HttpStatusCode.NotFound, notFoundRes.StatusCode);

        var deleteRes = await client.DeleteAsync($"/api/loans/{id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteRes.StatusCode);
    }

    [Fact]
    public void MapRow_ConvertsDbValuesToApiDto()
    {
        var dto = LoansRepository.MapRow(new LoansRepository.LoanRow(
            id: 7,
            despesa: "  Mercado ",
            pessoa: " Maria ",
            categoria: "Alimentação",
            tipo_pagamento: "Débito",
            banco: null,
            data: new DateOnly(2026, 12, 15),
            valor: 42.50m,
            situacao: "Pago"));

        Assert.Equal("7", dto.Id);
        Assert.Equal("Mercado", dto.Description);
        Assert.Equal("Maria", dto.Person);
        Assert.Equal("cat-alimentacao", dto.CategoryId);
        Assert.Equal("debit", dto.PaymentMethod);
        Assert.Equal("Não informado", dto.Bank);
        Assert.Equal("2026-12-15", dto.Date);
        Assert.Equal(4250L, dto.AmountCents);
        Assert.True(dto.Paid);
    }

    private sealed class NoOpDbFactory : IDatabaseConnectionFactory
    {
        public bool IsConfigured => false;
        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(new DatabaseHealthStatus("connected"));
    }

    private sealed class StubCategoriesRepository : ICategoriesRepository
    {
        public Task<IReadOnlyList<CategoryDto>> ListAsync(Guid userId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CategoryDto>>([
                new CategoryDto("cat-lazer", "Lazer", "transaction", "both"),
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

    private sealed class InMemoryLoansRepository : ILoansRepository
    {
        private readonly Dictionary<long, LoanDto> _items = new();
        private long _nextId = 1;

        public Task<IReadOnlyList<LoanDto>> ListAsync(Guid userId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<LoanDto>>(_items.Values.ToList());

        public Task<LoanDto> CreateAsync(Guid userId, LoanWriteCommand command, CancellationToken ct = default)
        {
            var id = _nextId++;
            var dto = ToDto(id, command);
            _items[id] = dto;
            return Task.FromResult(dto);
        }

        public Task<LoanDto?> UpdateAsync(Guid userId, long id, LoanWriteCommand command, CancellationToken ct = default)
        {
            if (!_items.ContainsKey(id))
            {
                return Task.FromResult<LoanDto?>(null);
            }

            var dto = ToDto(id, command);
            _items[id] = dto;
            return Task.FromResult<LoanDto?>(dto);
        }

        public Task<bool> DeleteAsync(Guid userId, long id, CancellationToken ct = default) =>
            Task.FromResult(_items.Remove(id));

        private static LoanDto ToDto(long id, LoanWriteCommand c) => new(
            id.ToString(),
            c.Description,
            c.Person,
            DomainMappers.ToCategoryId(c.CategoryName),
            c.PaymentMethod,
            c.Bank,
            c.Date.ToString("yyyy-MM-dd"),
            c.AmountCents,
            c.Paid);
    }
}
