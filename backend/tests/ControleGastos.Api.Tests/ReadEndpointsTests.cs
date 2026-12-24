using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Categories;
using ControleGastos.Api.Features.Dashboard;
using ControleGastos.Api.Features.Loans;
using ControleGastos.Api.Features.Settings;
using ControleGastos.Api.Features.Transactions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ControleGastos.Api.Tests;

public sealed class ReadEndpointsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public ReadEndpointsTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureServices(services =>
            {
                services.AddTestSession();
                services.RemoveAll<IDatabaseConnectionFactory>();
                services.RemoveAll<IDashboardRepository>();
                services.RemoveAll<ITransactionsRepository>();
                services.RemoveAll<ICategoriesRepository>();
                services.RemoveAll<ILoansRepository>();
                services.RemoveAll<ISettingsRepository>();

                services.AddSingleton<IDatabaseConnectionFactory, NoOpDbFactory>();
                services.AddSingleton<IDashboardRepository, StubDashboardRepository>();
                services.AddSingleton<ITransactionsRepository, StubTransactionsRepository>();
                services.AddSingleton<ICategoriesRepository, StubCategoriesRepository>();
                services.AddSingleton<ILoansRepository, StubLoansRepository>();
                services.AddSingleton<ISettingsRepository, StubSettingsRepository>();
            });
        });
    }

    [Fact]
    public async Task GetDashboardSummary_ReturnsAggregatedPayload()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var response = await client.GetAsync("/api/dashboard/summary?referenceDate=2026-12-21");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(345_000L, json.GetProperty("balanceCents").GetInt64());
        Assert.Equal(640_000L, json.GetProperty("incomeCents").GetInt64());
        Assert.Equal(295_000L, json.GetProperty("expenseCents").GetInt64());
    }

    [Fact]
    public async Task GetTransactionsCategoriesLoansAndSettings_ReturnOk()
    {
        using var client = _factory.CreateAuthenticatedClient();

        var txRes = await client.GetAsync("/api/transactions");
        Assert.Equal(HttpStatusCode.OK, txRes.StatusCode);
        var txs = await txRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, txs.GetArrayLength());

        var catRes = await client.GetAsync("/api/categories");
        Assert.Equal(HttpStatusCode.OK, catRes.StatusCode);
        var cats = await catRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Transferência", cats[0].GetProperty("name").GetString());

        var loanRes = await client.GetAsync("/api/loans");
        Assert.Equal(HttpStatusCode.OK, loanRes.StatusCode);
        var loans = await loanRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, loans.GetArrayLength());

        var settingsRes = await client.GetAsync("/api/settings");
        Assert.Equal(HttpStatusCode.OK, settingsRes.StatusCode);
        var settings = await settingsRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("BRL", settings.GetProperty("preferences").GetProperty("currency").GetString());
    }

    private sealed class NoOpDbFactory : IDatabaseConnectionFactory
    {
        public bool IsConfigured => false;
        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) =>
            Task.FromResult(new DatabaseHealthStatus("connected"));
    }

    private sealed class StubDashboardRepository : IDashboardRepository
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(Guid userId, DateOnly referenceDate, int monthStartDay = 1, CancellationToken ct = default) =>
            Task.FromResult(new DashboardSummaryDto(
                PeriodLabel: "Dezembro 2026",
                PeriodStart: "2026-12-01",
                PeriodEnd: "2026-12-31",
                BalanceCents: 345_000,
                IncomeCents: 640_000,
                ExpenseCents: 295_000,
                SixMonthAverageIncomeCents: 566_667,
                LastSixMonths: [],
                ExpensesByCategory: [],
                RecentTransactions: []));
    }

    private sealed class StubTransactionsRepository : ITransactionsRepository
    {
        public Task<IReadOnlyList<TransactionDto>> ListAsync(Guid userId, TransactionQueryFilter filter, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TransactionDto>>([
                new TransactionDto("1", "Salário", "income", "cat-salario", "Santander", "2026-12-05", 520_000),
            ]);

        public Task<TransactionDto> CreateAsync(Guid userId, TransactionWriteCommand command, CancellationToken ct = default) =>
            Task.FromResult(new TransactionDto("99", command.Title, command.Type, DomainMappers.ToCategoryId(command.CategoryName), command.Bank, command.Date.ToString("yyyy-MM-dd"), command.AmountCents));

        public Task<TransactionDto?> UpdateAsync(Guid userId, long id, TransactionWriteCommand command, CancellationToken ct = default) =>
            Task.FromResult<TransactionDto?>(id == 1
                ? new TransactionDto("1", command.Title, command.Type, DomainMappers.ToCategoryId(command.CategoryName), command.Bank, command.Date.ToString("yyyy-MM-dd"), command.AmountCents)
                : null);

        public Task<bool> DeleteAsync(Guid userId, long id, CancellationToken ct = default) =>
            Task.FromResult(id == 1);
    }

    private sealed class StubCategoriesRepository : ICategoriesRepository
    {
        public Task<IReadOnlyList<CategoryDto>> ListAsync(Guid userId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CategoryDto>>([
                new CategoryDto("cat-transferencia", "Transferência", "transaction", "both"),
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

    private sealed class StubLoansRepository : ILoansRepository
    {
        public Task<IReadOnlyList<LoanDto>> ListAsync(Guid userId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<LoanDto>>([]);

        public Task<LoanDto> CreateAsync(Guid userId, LoanWriteCommand command, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<LoanDto?> UpdateAsync(Guid userId, long id, LoanWriteCommand command, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(Guid userId, long id, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubSettingsRepository : ISettingsRepository
    {
        public Task<UserSettingsDto> GetAsync(Guid userId, CancellationToken ct = default) =>
            Task.FromResult(new UserSettingsDto(
                new UserProfileDto("Usuário Teste", "usuario@exemplo.com"),
                new UserPreferencesDto("BRL", 1),
                new NotionIntegrationStatusDto(true, LastSyncAt: "2026-12-21T17:00:00Z")));

        public Task<UserSettingsDto> UpdateAsync(Guid userId, UserSettingsDto settings, CancellationToken ct = default) =>
            Task.FromResult(settings);
    }
}
