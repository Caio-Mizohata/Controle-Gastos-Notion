using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Common.Security;
using ControleGastos.Api.Features.Notion;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ControleGastos.Api.Tests;

/// <summary>Two real accounts, real cookies and real SQL: nothing from one may reach the other.</summary>
[Collection(PostgresCollection.Name)]
public sealed class UserIsolationTests : IClassFixture<WebApplicationFactory<Program>>, IAsyncLifetime
{
    private const string Password = "girassol no telhado";
    private const string PageId = "11111111-1111-1111-1111-111111111111";

    private readonly PostgresFixture _db;
    private readonly WebApplicationFactory<Program> _factory;
    private HttpClient _ana = null!;
    private HttpClient _bruno = null!;

    public UserIsolationTests(PostgresFixture db, WebApplicationFactory<Program> factory)
    {
        _db = db;
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Auth:AllowRegistration", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDatabaseConnectionFactory>();
                services.RemoveAll<INotionApiClient>();
                services.AddSingleton<IDatabaseConnectionFactory>(new SharedDatabase(db));
                services.AddSingleton<INotionApiClient, StubNotionClient>();
                services.AddHttpClient("Notion").ConfigurePrimaryHttpMessageHandler(() => new OnePageHandler());
            });
        });
    }

    public async Task InitializeAsync()
    {
        if (!_db.IsConfigured)
        {
            return;
        }

        await _db.ResetAsync();
        _ana = await RegisterAsync("Ana", "ana@exemplo.com");
        _bruno = await RegisterAsync("Bruno", "bruno@exemplo.com");
    }

    public Task DisposeAsync()
    {
        _ana?.Dispose();
        _bruno?.Dispose();
        return Task.CompletedTask;
    }

    [PostgresFact]
    public async Task Transactions_AreInvisibleAndImmutableToOthers()
    {
        var id = await CreateTransactionAsync(_ana, "Mercado", 12_345);

        Assert.Empty(await GetItemsAsync(_bruno, "/api/transactions"));
        Assert.Empty(await GetItemsAsync(_bruno, "/api/transactions?search=Mercado&type=expense&limit=10"));
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await _bruno.PutAsJsonAsync($"/api/transactions/{id}", Transaction("Invadido", 1))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _bruno.DeleteAsync($"/api/transactions/{id}")).StatusCode);

        var item = Assert.Single(await GetItemsAsync(_ana, "/api/transactions"));
        Assert.Equal("Mercado", item.GetProperty("title").GetString());
        Assert.Equal(12_345, item.GetProperty("amountCents").GetInt64());

        Assert.Equal(
            HttpStatusCode.OK,
            (await _ana.PutAsJsonAsync($"/api/transactions/{id}", Transaction("Feira", 1))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _ana.DeleteAsync($"/api/transactions/{id}")).StatusCode);
    }

    [PostgresFact]
    public async Task Loans_AreInvisibleAndImmutableToOthers()
    {
        var id = await CreateLoanAsync(_ana, "Almoço");

        Assert.Empty(await GetItemsAsync(_bruno, "/api/loans"));
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await _bruno.PutAsJsonAsync($"/api/loans/{id}", Loan("Invadido"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _bruno.DeleteAsync($"/api/loans/{id}")).StatusCode);

        var item = Assert.Single(await GetItemsAsync(_ana, "/api/loans"));
        Assert.Equal("Almoço", item.GetProperty("description").GetString());

        Assert.Equal(HttpStatusCode.OK, (await _ana.PutAsJsonAsync($"/api/loans/{id}", Loan("Jantar"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _ana.DeleteAsync($"/api/loans/{id}")).StatusCode);
    }

    [PostgresTheory]
    [InlineData("Transferência", "transaction")]
    [InlineData("Transferência", "loan")]
    [InlineData("Casa", "transaction")]
    [InlineData("Casa", "loan")]
    public async Task RenamingCategory_NeverTouchesOthers(string name, string scope)
    {
        var path = scope == "loan" ? "/api/loans" : "/api/transactions";
        foreach (var client in new[] { _ana, _bruno })
        {
            if (scope == "loan")
            {
                await CreateLoanAsync(client, "Item", name);
            }
            else
            {
                await CreateTransactionAsync(client, "Item", 100, name);
            }
        }

        // Notion data has the name without the accent, which the SQL matches in a separate OR.
        await _db.ExecuteAsync(
            "UPDATE money_os.emprestimos SET categoria = 'Transferencia' WHERE categoria = 'Transferência'");

        var before = Assert.Single(await GetItemsAsync(_bruno, path)).GetProperty("categoryId").GetString();
        var rename = await _ana.PutAsJsonAsync(
            $"/api/categories/{before}", new { name = "Renomeada", scope, kind = "expense" });

        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        Assert.Equal(
            "cat-renomeada",
            Assert.Single(await GetItemsAsync(_ana, path)).GetProperty("categoryId").GetString());
        Assert.Equal(before, Assert.Single(await GetItemsAsync(_bruno, path)).GetProperty("categoryId").GetString());
        Assert.DoesNotContain(
            await GetItemsAsync(_bruno, "/api/categories"),
            c => c.GetProperty("name").GetString() == "Renomeada");
    }

    [PostgresFact]
    public async Task Categories_CanRepeatAcrossUsers_AndUsageByOthersDoesNotBlockDeletion()
    {
        var category = new { name = "Transferência", scope = "transaction", kind = "expense" };
        Assert.Equal(HttpStatusCode.Created, (await _ana.PostAsJsonAsync("/api/categories", category)).StatusCode);
        Assert.Empty(await GetItemsAsync(_bruno, "/api/categories"));
        Assert.Equal(HttpStatusCode.Created, (await _bruno.PostAsJsonAsync("/api/categories", category)).StatusCode);
        await CreateTransactionAsync(_bruno, "Pix", 100, "Transferência");

        var id = Assert.Single(await GetItemsAsync(_ana, "/api/categories")).GetProperty("id").GetString();
        var url = $"/api/categories/{id}?scope=transaction";

        Assert.Equal(HttpStatusCode.Conflict, (await _bruno.DeleteAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _ana.DeleteAsync(url)).StatusCode);
        Assert.Empty(await GetItemsAsync(_ana, "/api/categories"));
        Assert.Single(await GetItemsAsync(_bruno, "/api/categories"));
        Assert.Empty(await GetItemsAsync(_ana, "/api/categories/summary?start=2026-01-01&end=2026-12-31"));
    }

    [PostgresTheory]
    [InlineData(1)]
    [InlineData(10)]
    public async Task Dashboard_CountsOnlyTheUsersOwnTransactions(int monthStartDay)
    {
        await CreateTransactionAsync(_ana, "Da Ana", 1_000, "Casa");
        await CreateTransactionAsync(_bruno, "Do Bruno", 70_000, "Carro");

        var summary = await _ana.GetFromJsonAsync<JsonElement>(
            $"/api/dashboard/summary?referenceDate=2026-12-20&monthStartDay={monthStartDay}");

        Assert.Equal(1_000, summary.GetProperty("expenseCents").GetInt64());
        Assert.Equal(
            1_000,
            summary.GetProperty("lastSixMonths").EnumerateArray().Sum(m => m.GetProperty("expenseCents").GetInt64()));
        Assert.Equal(
            1_000,
            Assert.Single(summary.GetProperty("expensesByCategory").EnumerateArray())
                .GetProperty("totalCents").GetInt64());
        Assert.Equal(
            "Da Ana",
            Assert.Single(summary.GetProperty("recentTransactions").EnumerateArray())
                .GetProperty("title").GetString());
    }

    [PostgresFact]
    public async Task Settings_AreSeparate_AndEmailInBodyIsIgnored()
    {
        var response = await _ana.PutAsJsonAsync("/api/settings", new
        {
            profile = new { name = "Ana Maria", email = "bruno@exemplo.com" },
            preferences = new { currency = "BRL", monthStartDay = 10 },
            notion = new { connected = true },
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var ana = await _ana.GetFromJsonAsync<JsonElement>("/api/settings");
        Assert.Equal("Ana Maria", ana.GetProperty("profile").GetProperty("name").GetString());
        Assert.Equal("ana@exemplo.com", ana.GetProperty("profile").GetProperty("email").GetString());
        Assert.Equal(10, ana.GetProperty("preferences").GetProperty("monthStartDay").GetInt32());
        Assert.False(ana.GetProperty("notion").GetProperty("connected").GetBoolean());

        var bruno = await _bruno.GetFromJsonAsync<JsonElement>("/api/settings");
        Assert.Equal("Bruno", bruno.GetProperty("profile").GetProperty("name").GetString());
        Assert.Equal(1, bruno.GetProperty("preferences").GetProperty("monthStartDay").GetInt32());
    }

    [PostgresFact]
    public async Task Notion_ConnectionAndSyncAreIndependent()
    {
        await ConnectNotionAsync(_ana);
        Assert.False(await IsNotionConnectedAsync(_bruno));
        Assert.Equal(HttpStatusCode.BadRequest, (await _bruno.PostAsync("/api/sync/notion/pull", null)).StatusCode);

        Assert.Equal(1, await PullAsync(_ana));
        Assert.Equal(0, await PullAsync(_ana));
        Assert.Empty(await GetItemsAsync(_bruno, "/api/transactions"));
        Assert.False((await _bruno.GetFromJsonAsync<JsonElement>("/api/settings"))
            .GetProperty("notion").TryGetProperty("lastSyncAt", out _));

        // The same Notion page may be imported by both.
        await ConnectNotionAsync(_bruno);
        Assert.Equal(1, await PullAsync(_bruno));
        Assert.Single(await GetItemsAsync(_ana, "/api/transactions"));

        // A token copied to another account must not decrypt.
        await _db.ExecuteAsync("""
            UPDATE money_os.usuarios SET encrypted_notion_token =
                (SELECT encrypted_notion_token FROM money_os.usuarios WHERE email = 'ana@exemplo.com')
            WHERE email = 'bruno@exemplo.com'
            """);
        Assert.True(await IsNotionConnectedAsync(_ana));
        Assert.False(await IsNotionConnectedAsync(_bruno));

        Assert.Equal(HttpStatusCode.OK, (await _bruno.DeleteAsync("/api/integrations/notion")).StatusCode);
        Assert.True(await IsNotionConnectedAsync(_ana));
    }

    [PostgresFact]
    public async Task Notion_RejectsDatabaseIdsThatAreNotGuids()
    {
        await ConnectNotionAsync(_ana);

        var select = await _ana.PutAsJsonAsync("/api/integrations/notion/database", new { databaseId = "../users" });
        var properties = await _ana.GetAsync("/api/integrations/notion/databases/users/properties");

        Assert.Equal(HttpStatusCode.BadRequest, select.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, properties.StatusCode);
    }

    [PostgresTheory]
    [InlineData("INSERT INTO money_os.ccn_transacoes (data_transacao, descricao, tipo, valor) VALUES ('2026-12-01', 'x', 'Despesa', 1)")]
    [InlineData("INSERT INTO money_os.emprestimos (despesa, data, valor) VALUES ('x', '2026-12-01', 1)")]
    [InlineData("INSERT INTO money_os.categorias (id, nome, scope, kind) VALUES ('x', 'x', 'loan', 'expense')")]
    [InlineData("INSERT INTO money_os.ccn_sync_logs (modo) VALUES ('pull')")]
    public async Task Database_RejectsRowsWithoutOwner(string sql)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() => _db.ExecuteAsync(sql));
        Assert.Equal(PostgresErrorCodes.NotNullViolation, error.SqlState);
    }

    [PostgresFact]
    public async Task Sessions_WorkAgainstRealSql()
    {
        using var otherDevice = CreateClient();
        var credentials = new { email = "ANA@exemplo.com", password = Password };
        Assert.Equal(HttpStatusCode.OK, (await otherDevice.PostAsJsonAsync("/api/auth/login", credentials)).StatusCode);

        var duplicate = await _bruno.PutAsJsonAsync(
            "/api/auth/email", new { currentPassword = Password, newEmail = "ana@exemplo.com" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var changed = await _ana.PutAsJsonAsync(
            "/api/settings/password", new { currentPassword = Password, newPassword = "novo girassol amarelo" });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _ana.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await otherDevice.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _bruno.GetAsync("/api/auth/me")).StatusCode);

        await using var connection = await _db.OpenConnectionAsync();
        await connection.ExecuteAsync("UPDATE money_os.sessoes SET expira_em = NOW() - INTERVAL '1 second'");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _ana.GetAsync("/api/auth/me")).StatusCode);
    }

    private async Task<HttpClient> RegisterAsync(string name, string email)
    {
        var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register", new { name, email, password = Password });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return client;
    }

    private HttpClient CreateClient()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
        });
        client.DefaultRequestHeaders.Add(ClientRequestMiddleware.HeaderName, "test");
        return client;
    }

    private static object Transaction(string title, long amountCents, string category = "Casa") => new
    {
        title,
        type = "expense",
        categoryId = category,
        bank = "C6 Bank",
        date = "2026-12-15",
        amountCents,
    };

    private static object Loan(string description, string category = "Casa") => new
    {
        description,
        person = "Carla",
        categoryId = category,
        paymentMethod = "pix",
        bank = "C6 Bank",
        date = "2026-12-15",
        amountCents = 3_290,
        paid = false,
    };

    private static async Task<string> CreateTransactionAsync(
        HttpClient client,
        string title,
        long amountCents,
        string category = "Casa") =>
        await ReadCreatedIdAsync(
            await client.PostAsJsonAsync("/api/transactions", Transaction(title, amountCents, category)));

    private static async Task<string> CreateLoanAsync(
        HttpClient client,
        string description,
        string category = "Casa") =>
        await ReadCreatedIdAsync(await client.PostAsJsonAsync("/api/loans", Loan(description, category)));

    private static async Task<string> ReadCreatedIdAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    private static async Task<List<JsonElement>> GetItemsAsync(HttpClient client, string url) =>
        (await client.GetFromJsonAsync<List<JsonElement>>(url))!;

    private static async Task ConnectNotionAsync(HttpClient client)
    {
        var connect = await client.PostAsJsonAsync("/api/integrations/notion/connect", new { token = "ntn_teste" });
        Assert.Equal(HttpStatusCode.OK, connect.StatusCode);
        var select = await client.PutAsJsonAsync(
            "/api/integrations/notion/database",
            new { databaseId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", databaseName = "Gastos" });
        Assert.Equal(HttpStatusCode.OK, select.StatusCode);
        var mapping = await client.PutAsJsonAsync(
            "/api/integrations/notion/mapping",
            new { descriptionPropertyId = "t", datePropertyId = "d", amountPropertyId = "v" });
        Assert.Equal(HttpStatusCode.OK, mapping.StatusCode);
    }

    private static async Task<bool> IsNotionConnectedAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/settings"))
            .GetProperty("notion").GetProperty("connected").GetBoolean();

    private static async Task<int> PullAsync(HttpClient client)
    {
        var response = await client.PostAsync("/api/sync/notion/pull", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("inserted").GetInt32();
    }

    // Keeps the host from disposing the fixture shared by the collection.
    private sealed class SharedDatabase(PostgresFixture db) : IDatabaseConnectionFactory
    {
        public bool IsConfigured => db.IsConfigured;
        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) => db.OpenConnectionAsync(ct);
        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) => db.CheckHealthAsync(ct);
    }

    private sealed class OnePageHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""
                    {
                      "results": [{
                        "id": "{{PageId}}",
                        "properties": {
                          "Item": { "id": "t", "type": "title", "title": [{ "plain_text": "Do Notion" }] },
                          "Data": { "id": "d", "type": "date", "date": { "start": "2026-12-01" } },
                          "Valor": { "id": "v", "type": "number", "number": 10.5 }
                        }
                      }],
                      "has_more": false
                    }
                    """, Encoding.UTF8, "application/json"),
            });
    }

    private sealed class StubNotionClient : INotionApiClient
    {
        public Task<NotionConnectionResponse> TestTokenAsync(string token, CancellationToken ct = default) =>
            Task.FromResult(new NotionConnectionResponse(true, "OK", "Workspace"));
        public Task<NotionDatabasesResponse> ListDatabasesAsync(string token, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<NotionDatabasePropertiesResponse> GetDatabasePropertiesAsync(string token, string databaseId, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}
