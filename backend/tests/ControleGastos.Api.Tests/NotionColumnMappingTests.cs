using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Common.Security;
using ControleGastos.Api.Features.Notion;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ControleGastos.Api.Tests;

public sealed class NotionColumnMappingTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly InMemoryStateStore _stateStore = new();
    private readonly WebApplicationFactory<Program> _factory;

    public NotionColumnMappingTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDatabaseConnectionFactory>();
                services.RemoveAll<IAppStateStore>();
                services.RemoveAll<INotionApiClient>();

                services.AddSingleton<IDatabaseConnectionFactory, NoDbFactory>();
                services.AddSingleton<IAppStateStore>(_stateStore);
                services.AddSingleton<INotionApiClient, StubNotionClient>();
            });
        });
    }

    [Fact]
    public void ParsePage_WithCustomMappingAndCustomIncomeValues_ParsesCorrectly()
    {
        const string json = """
        {
          "id": "11111111-2222-3333-4444-555555555555",
          "properties": {
            "Nome do Lançamento": { "id": "col_title", "type": "title", "title": [{ "plain_text": "Freelance Design" }] },
            "Dia": { "id": "col_date", "type": "date", "date": { "start": "2026-12-15" } },
            "Quantia": { "id": "col_amount", "type": "number", "number": 1250.50 },
            "Fluxo": { "id": "col_type", "type": "select", "select": { "name": "Crédito" } },
            "Carteira": { "id": "col_bank", "type": "select", "select": { "name": "Nubank" } },
            "Grupo": { "id": "col_cat", "type": "select", "select": { "name": "Projetos" } }
          }
        }
        """;

        var mapping = new NotionColumnMapping(
            DescriptionPropertyId: "col_title",
            DatePropertyId: "col_date",
            AmountPropertyId: "col_amount",
            TypePropertyId: "col_type",
            BankPropertyId: "col_bank",
            CategoryPropertyId: "col_cat",
            IncomeTypeValues: ["Crédito", "Salário"]);

        using var doc = JsonDocument.Parse(json);
        var parsed = NotionPageParser.ParsePage(doc.RootElement, mapping);

        Assert.NotNull(parsed);
        Assert.Equal("Freelance Design", parsed.Descricao);
        Assert.Equal(new DateOnly(2026, 12, 15), parsed.DataTransacao);
        Assert.Equal(1250.50m, parsed.Valor);
        Assert.Equal("Receita", parsed.Tipo);
        Assert.Equal("Nubank", parsed.Banco);
        Assert.Equal("Projetos", parsed.Categoria);
    }

    [Fact]
    public void ParsePage_WithMappingWithoutOptionalColumns_UsesDefaults()
    {
        const string json = """
        {
          "id": "11111111-2222-3333-4444-555555555555",
          "properties": {
            "Item": { "id": "col_title", "type": "title", "title": [{ "plain_text": "Café" }] },
            "Quando": { "id": "col_date", "type": "date", "date": { "start": "2026-12-16" } },
            "Total": { "id": "col_amount", "type": "number", "number": 12.00 }
          }
        }
        """;

        var mapping = new NotionColumnMapping(
            DescriptionPropertyId: "col_title",
            DatePropertyId: "col_date",
            AmountPropertyId: "col_amount");

        using var doc = JsonDocument.Parse(json);
        var parsed = NotionPageParser.ParsePage(doc.RootElement, mapping);

        Assert.NotNull(parsed);
        Assert.Equal("Despesa", parsed.Tipo);
        Assert.Equal("Não informado", parsed.Banco);
        Assert.Equal("Sem categoria", parsed.Categoria);
    }

    [Fact]
    public async Task PullTransactions_WhenMappedColumnWasRemoved_ReturnsWarningInsteadOfDefaults()
    {
        var stateStore = new InMemoryStateStore(new PersistedAppState
        {
            NotionDatabaseId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
            NotionColumnMapping = new NotionColumnMapping(
                DescriptionPropertyId: "col_title",
                DatePropertyId: "col_date",
                AmountPropertyId: "col_removed_amount"),
        });

        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                {
                  "results": [
                    {
                      "id": "11111111-1111-1111-1111-111111111111",
                      "properties": {
                        "Item": { "id": "col_title", "type": "title", "title": [{ "plain_text": "Almoço" }] },
                        "Data": { "id": "col_date", "type": "date", "date": { "start": "2026-12-01" } }
                      }
                    }
                  ],
                  "has_more": false
                }
                """, Encoding.UTF8, "application/json"),
            }));

        var service = new NotionSyncService(
            new StubHttpClientFactory(handler),
            new StopAtDbOpenFactory(),
            new ConfigurationBuilder().Build(),
            stateStore);

        var result = await service.PullTransactionsAsync("ntn_token");

        Assert.False(result.Ok);
        Assert.Contains("colunas mapeadas não existem mais", result.Message);
    }

    [Fact]
    public async Task PullTransactions_PrefersSavedDatabaseIdOverEnvVar()
    {
        var requestedUrl = string.Empty;
        var stateStore = new InMemoryStateStore(new PersistedAppState
        {
            NotionDatabaseId = "11111111-1111-1111-1111-111111111111",
        });

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            requestedUrl = req.RequestUri?.ToString() ?? string.Empty;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        });

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["NOTION_DATABASE_ID"] = "99999999-9999-9999-9999-999999999999",
            })
            .Build();

        var service = new NotionSyncService(
            new StubHttpClientFactory(handler),
            new StopAtDbOpenFactory(),
            config,
            stateStore);

        await service.PullTransactionsAsync("ntn_token");

        Assert.Contains("11111111-1111-1111-1111-111111111111", requestedUrl);
    }

    [Fact]
    public async Task SelectDatabaseAndSaveMapping_EndpointsPersistAndClearMappingOnDatabaseSwitch()
    {
        using var client = _factory.CreateClient();

        // Connect first
        var connectRes = await client.PostAsJsonAsync("/api/integrations/notion/connect", new { token = "ntn_valid_123" });
        Assert.Equal(HttpStatusCode.OK, connectRes.StatusCode);

        // List databases
        var listRes = await client.PostAsync("/api/integrations/notion/databases", null);
        Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
        var listJson = await listRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, listJson.GetProperty("databases").GetArrayLength());

        // Select DB 1
        var select1 = await client.PutAsJsonAsync("/api/integrations/notion/database", new
        {
            databaseId = "aaaaaaaa-1111-1111-1111-111111111111",
            databaseName = "Base A",
        });
        Assert.Equal(HttpStatusCode.OK, select1.StatusCode);

        // Read properties
        var propsRes = await client.GetAsync("/api/integrations/notion/databases/aaaaaaaa-1111-1111-1111-111111111111/properties");
        Assert.Equal(HttpStatusCode.OK, propsRes.StatusCode);

        // Save invalid mapping -> 400
        var invalidMap = await client.PutAsJsonAsync("/api/integrations/notion/mapping", new
        {
            descriptionPropertyId = "",
            datePropertyId = "dt",
            amountPropertyId = "amt",
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidMap.StatusCode);

        // Save valid mapping -> 200
        var validMap = await client.PutAsJsonAsync("/api/integrations/notion/mapping", new
        {
            descriptionPropertyId = "title",
            datePropertyId = "dt",
            amountPropertyId = "amt",
            incomeTypeValues = new[] { "Crédito" },
        });
        Assert.Equal(HttpStatusCode.OK, validMap.StatusCode);
        Assert.NotNull((await _stateStore.LoadAsync()).NotionColumnMapping);

        // Switch to DB 2 -> clears saved mapping
        var select2 = await client.PutAsJsonAsync("/api/integrations/notion/database", new
        {
            databaseId = "bbbbbbbb-2222-2222-2222-222222222222",
            databaseName = "Base B",
        });
        Assert.Equal(HttpStatusCode.OK, select2.StatusCode);
        Assert.Null((await _stateStore.LoadAsync()).NotionColumnMapping);
    }

    private sealed class NoDbFactory : IDatabaseConnectionFactory
    {
        public bool IsConfigured => false;
        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(new DatabaseHealthStatus("not_configured"));
    }

    private sealed class StopAtDbOpenFactory : IDatabaseConnectionFactory
    {
        public bool IsConfigured => true;
        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) => throw new InvalidOperationException("Should not open DB");
        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class InMemoryStateStore(PersistedAppState? initial = null) : IAppStateStore
    {
        private PersistedAppState _state = initial ?? new();
        public Task<PersistedAppState> LoadAsync(CancellationToken ct = default) => Task.FromResult(_state);
        public Task SaveAsync(PersistedAppState state, CancellationToken ct = default)
        {
            _state = state;
            return Task.CompletedTask;
        }
    }

    private sealed class StubNotionClient : INotionApiClient
    {
        public Task<NotionConnectionResponse> TestTokenAsync(string token, CancellationToken ct = default) =>
            Task.FromResult(new NotionConnectionResponse(true, "OK", "Workspace"));

        public Task<NotionDatabasesResponse> ListDatabasesAsync(string token, CancellationToken ct = default) =>
            Task.FromResult(new NotionDatabasesResponse(true, "2 bases", [
                new NotionDatabaseSummary("aaaaaaaa-1111-1111-1111-111111111111", "Base A"),
                new NotionDatabaseSummary("bbbbbbbb-2222-2222-2222-222222222222", "Base B"),
            ]));

        public Task<NotionDatabasePropertiesResponse> GetDatabasePropertiesAsync(string token, string databaseId, CancellationToken ct = default) =>
            Task.FromResult(new NotionDatabasePropertiesResponse(true, "3 colunas", [
                new NotionPropertyInfo("title", "Item", "title", []),
                new NotionPropertyInfo("dt", "Data", "date", []),
                new NotionPropertyInfo("amt", "Valor", "number", []),
            ], new NotionColumnMapping("title", "dt", "amt")));
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { BaseAddress = new Uri("https://api.notion.com/v1/") };
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            responder(request, ct);
    }
}
