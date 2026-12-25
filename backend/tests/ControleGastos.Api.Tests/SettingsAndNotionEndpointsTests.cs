using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Common.Security;
using ControleGastos.Api.Features.Notion;
using ControleGastos.Api.Features.Settings;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ControleGastos.Api.Tests;

public sealed class SettingsAndNotionEndpointsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly InMemoryUserSettingsStore _stateStore = new();
    private readonly WebApplicationFactory<Program> _factory;

    public SettingsAndNotionEndpointsTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureServices(services =>
            {
                services.AddTestSession();
                services.RemoveAll<IDatabaseConnectionFactory>();
                services.RemoveAll<IUserSettingsStore>();
                services.RemoveAll<INotionApiClient>();

                services.AddSingleton<IDatabaseConnectionFactory, NoDbFactory>();
                services.AddSingleton<IUserSettingsStore>(_stateStore);
                services.AddSingleton<INotionApiClient, StubNotionApiClient>();
            });
        });
    }

    [Fact]
    public async Task PutSettings_UpdatesProfileAndPreferences()
    {
        using var client = _factory.CreateAuthenticatedClient();

        var updateRes = await client.PutAsJsonAsync("/api/settings", new UserSettingsDto(
            Profile: new UserProfileDto("Usuário Teste", "usuario@exemplo.com"),
            Preferences: new UserPreferencesDto("BRL", 5),
            Notion: new NotionIntegrationStatusDto(false)));

        Assert.Equal(HttpStatusCode.OK, updateRes.StatusCode);
        var updated = await updateRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Usuário Teste", updated.GetProperty("profile").GetProperty("name").GetString());
        Assert.Equal(5, updated.GetProperty("preferences").GetProperty("monthStartDay").GetInt32());

        // The e-mail is the login: it only changes through PUT /api/auth/email, with the password.
        Assert.Equal(TestAuth.Email, updated.GetProperty("profile").GetProperty("email").GetString());
    }

    [Fact]
    public async Task ConnectNotion_EncryptsTokenAndNeverReturnsItInSettings()
    {
        using var client = _factory.CreateAuthenticatedClient();
        const string rawToken = "ntn_super_secret_token_999";

        var connectRes = await client.PostAsJsonAsync("/api/integrations/notion/connect", new
        {
            token = rawToken,
        });
        Assert.Equal(HttpStatusCode.OK, connectRes.StatusCode);
        var connectBody = await connectRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain(rawToken, connectBody);

        // Stored token must be encrypted (not equal to rawToken)
        var persisted = (await _stateStore.LoadAsync(TestAuth.UserId)).Notion;
        Assert.NotNull(persisted.EncryptedToken);
        Assert.NotEqual(rawToken, persisted.EncryptedToken);

        // GET /api/settings reports connected=true and never leaks the token or password hash
        var settingsRes = await client.GetAsync("/api/settings");
        Assert.Equal(HttpStatusCode.OK, settingsRes.StatusCode);
        var settingsRaw = await settingsRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain(rawToken, settingsRaw);
        Assert.DoesNotContain("passwordHash", settingsRaw, StringComparison.OrdinalIgnoreCase);

        var settingsJson = JsonDocument.Parse(settingsRaw).RootElement;
        Assert.True(settingsJson.GetProperty("notion").GetProperty("connected").GetBoolean());
        Assert.Equal("Finanças Pessoais", settingsJson.GetProperty("notion").GetProperty("workspaceName").GetString());

        // DELETE /api/integrations/notion clears stored token and flips connected to false
        var disconnectRes = await client.DeleteAsync("/api/integrations/notion");
        Assert.Equal(HttpStatusCode.OK, disconnectRes.StatusCode);

        var afterState = (await _stateStore.LoadAsync(TestAuth.UserId)).Notion;
        Assert.Null(afterState.EncryptedToken);

        var settingsAfter = await (await client.GetAsync("/api/settings")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(settingsAfter.GetProperty("notion").GetProperty("connected").GetBoolean());
    }

    [Fact]
    public void ParsePage_ExtractsNotionPropertiesAndIgnoresValorEfetivoFormula()
    {
        const string json = """
        {
          "id": "11111111-2222-3333-4444-555555555555",
          "created_time": "2026-12-20T12:00:00.000Z",
          "last_edited_time": "2026-12-20T12:05:00.000Z",
          "properties": {
            "Transação": { "type": "title", "title": [{ "plain_text": "Almoço restaurante" }] },
            "Data": { "type": "date", "date": { "start": "2026-12-20" } },
            "Tipo": { "type": "select", "select": { "name": "Despesa" } },
            "Valor": { "type": "number", "number": 45.90 },
            "Valor Efetivo": { "type": "formula", "formula": { "type": "number", "number": -45.90 } },
            "Banco": { "type": "select", "select": { "name": "C6 Bank" } },
            "Categoria": { "type": "select", "select": { "name": "Comida" } }
          }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var parsed = NotionPageParser.ParsePage(doc.RootElement);

        Assert.NotNull(parsed);
        Assert.Equal(Guid.Parse("11111111-2222-3333-4444-555555555555"), parsed.NotionPageId);
        Assert.Equal("Almoço restaurante", parsed.Descricao);
        Assert.Equal(new DateOnly(2026, 12, 20), parsed.DataTransacao);
        Assert.Equal("Despesa", parsed.Tipo);
        Assert.Equal(45.90m, parsed.Valor);
        Assert.Equal("C6 Bank", parsed.Banco);
        Assert.Equal("Comida", parsed.Categoria);
    }

    [Fact]
    public async Task PullTransactions_WithoutDatabaseId_FailsBeforeTouchingNotionOrDatabase()
    {
        var service = new NotionSyncService(null!, new ConfiguredDbFactory(), new InMemoryUserSettingsStore(), new FreeUserLock());

        var result = await service.PullTransactionsAsync(TestAuth.UserId, "ntn_teste");

        Assert.False(result.Ok);
        Assert.Contains("Selecione uma base", result.Message);
    }

    private sealed class ConfiguredDbFactory : IDatabaseConnectionFactory
    {
        public bool IsConfigured => true;
        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class NoDbFactory : IDatabaseConnectionFactory
    {
        public bool IsConfigured => false;
        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(new DatabaseHealthStatus("not_configured"));
    }

    private sealed class StubNotionApiClient : INotionApiClient
    {
        public Task<NotionConnectionResponse> TestTokenAsync(string token, CancellationToken ct = default)
        {
            if (token.StartsWith("ntn_", StringComparison.Ordinal))
            {
                return Task.FromResult(new NotionConnectionResponse(true, "Conexão validada.", "Finanças Pessoais"));
            }

            return Task.FromResult(new NotionConnectionResponse(false, "Token inválido."));
        }

        public Task<NotionDatabasesResponse> ListDatabasesAsync(string token, CancellationToken ct = default) =>
            Task.FromResult(new NotionDatabasesResponse(
                true,
                "1 base(s) encontrada(s).",
                [new NotionDatabaseSummary("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", "Gastos 2026")]));

        public Task<NotionDatabasePropertiesResponse> GetDatabasePropertiesAsync(string token, string databaseId, CancellationToken ct = default) =>
            Task.FromResult(new NotionDatabasePropertiesResponse(
                true,
                "3 coluna(s) encontrada(s).",
                [
                    new NotionPropertyInfo("title", "Item", "title", []),
                    new NotionPropertyInfo("dt", "Quando", "date", []),
                    new NotionPropertyInfo("amt", "Montante", "number", []),
                ],
                new NotionColumnMapping("title", "dt", "amt")));
    }
}
