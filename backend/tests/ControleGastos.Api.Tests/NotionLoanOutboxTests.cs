using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Common.Security;
using ControleGastos.Api.Features.Notion;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ControleGastos.Api.Tests;

/// <summary>Loans through the real API, SQL and queue, against an in-memory Notion.</summary>
[Collection(PostgresCollection.Name)]
public sealed class NotionLoanOutboxTests : IClassFixture<WebApplicationFactory<Program>>, IAsyncLifetime
{
    private readonly PostgresFixture _db;
    private readonly FakeNotion _notion = new();
    private readonly WebApplicationFactory<Program> _factory;
    private HttpClient _client = null!;
    private Guid _userId;

    public NotionLoanOutboxTests(PostgresFixture db, WebApplicationFactory<Program> factory)
    {
        _db = db;
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Auth:AllowRegistration", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDatabaseConnectionFactory>();
                services.AddSingleton<IDatabaseConnectionFactory>(db);
                services.AddHttpClient("Notion").ConfigurePrimaryHttpMessageHandler(() => _notion);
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
        _client = await RegisterAsync("ana@exemplo.com");
        _userId = await ScalarAsync<Guid>("SELECT id FROM money_os.usuarios");
        await ConnectAsync(_client);
    }

    public Task DisposeAsync()
    {
        _client?.Dispose();
        return Task.CompletedTask;
    }

    [PostgresFact]
    public async Task CreatePayAndDelete_ReachNotion()
    {
        var id = await CreateAsync(Body());
        await SyncAsync();
        var page = Assert.Single(_notion.LivePages);
        Assert.Equal(FakeNotion.LoanDatabaseId, (string)page["parent"]!["database_id"]!);
        Assert.Equal(("Almoço", 100m, "Casa"), (FakeNotion.Title(page), FakeNotion.Amount(page), FakeNotion.Category(page)));
        Assert.Equal(("Bia", "Não pago", "Pix"),
            (FakeNotion.Person(page), FakeNotion.Status(page), FakeNotion.PaymentMethod(page)));
        Assert.Null(page["icon"]);
        Assert.Equal((string)page["id"]!,
            (await ScalarAsync<Guid>("SELECT notion_id FROM money_os.emprestimos")).ToString());

        await EditAsync(id, Body(person: "Caio", method: "credit", paid: true));
        await SyncAsync();
        Assert.Equal(("Caio", "Pago", "Crédito"),
            (FakeNotion.Person(page), FakeNotion.Status(page), FakeNotion.PaymentMethod(page)));

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/loans/{id}")).StatusCode);
        await SyncAsync();
        Assert.Empty(_notion.LivePages);
        Assert.Equal(["loan:create:done", "loan:update:done", "loan:delete:done"], await JobsAsync());
    }

    [PostgresFact]
    public async Task SameIdAsATransaction_DoesNotMixTheQueues()
    {
        await EnableTransactionsAsync();
        var loan = await CreateAsync(Body());
        var response = await _client.PostAsJsonAsync("/api/transactions", new
        {
            title = "Mercado", type = "expense", categoryId = "Casa", bank = "Nubank", date = "2026-12-15", amountCents = 5_000,
        });
        var transaction = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        Assert.Equal(loan, transaction);

        // Deleting the loan before it is sent must not cancel the transaction.
        await _client.DeleteAsync($"/api/loans/{loan}");
        Assert.Equal(["loan:create:cancelled", "transaction:create:pending"], await JobsAsync());
        await SyncAsync();

        Assert.Equal("Mercado", FakeNotion.Title(Assert.Single(_notion.LivePages)));
    }

    [PostgresFact]
    public async Task TurningLoansOff_PausesOnlyLoans_AndRetryLeavesThemPaused()
    {
        await EnableTransactionsAsync();
        await CreateAsync(Body());
        await SetPushAsync("loan", false);
        await SyncAsync();
        Assert.Equal(["loan:create:paused"], await JobsAsync());

        await _client.PostAsync("/api/sync/notion/outbox/retry", null);
        Assert.Equal(["loan:create:paused"], await JobsAsync());

        await SetPushAsync("loan", true);
        await SyncAsync();
        Assert.Equal(["loan:create:done"], await JobsAsync());
    }

    [PostgresFact]
    public async Task StatusColumnWithoutTheOptions_FailsVisibly_AndCanBeRetried()
    {
        _notion.StatusOptions = ["A fazer", "Feito"];
        await CreateAsync(Body());
        await SyncAsync();
        Assert.Equal(["loan:create:failed"], await JobsAsync());
        Assert.Empty(_notion.Pages);
        var item = (await _client.GetFromJsonAsync<JsonElement>("/api/sync/notion/outbox")).GetProperty("items")[0];
        Assert.Equal(("Almoço", "loan"), (item.GetProperty("title").GetString(), item.GetProperty("entity").GetString()));
        Assert.Contains("Situação", item.GetProperty("error").GetString());

        _notion.StatusOptions = ["Em aberto", "Pago"];
        await _client.PostAsync("/api/sync/notion/outbox/retry", null);
        await SyncAsync();
        Assert.Equal("Em aberto", FakeNotion.Status(Assert.Single(_notion.LivePages)));
    }

    [PostgresFact]
    public async Task LostCreateResponse_LinksThePageInsteadOfDuplicating()
    {
        await CreateAsync(Body());
        _notion.After = call =>
        {
            if (call == "POST pages")
            {
                _notion.After = null;
                throw new HttpRequestException("perdida");
            }

            return Task.CompletedTask;
        };
        await SyncAsync();
        Assert.Equal(["loan:create:pending"], await JobsAsync());

        await _db.ExecuteAsync("""
            UPDATE money_os.notion_outbox SET sent_at = sent_at - INTERVAL '61 seconds', next_attempt_at = NOW()
            """);
        await SyncAsync();

        Assert.Single(_notion.LivePages);
        Assert.Equal(["loan:create:done"], await JobsAsync());
    }

    [PostgresTheory]
    [InlineData("update", "postgres_wins")]
    [InlineData("update", "notion_wins")]
    [InlineData("delete", "postgres_wins")]
    [InlineData("delete", "notion_wins")]
    public async Task AmountChangedInNotion_WaitsForTheUser(string operation, string choice)
    {
        var id = await CreateAsync(Body());
        await SyncAsync();
        var page = Assert.Single(_notion.LivePages);
        FakeNotion.SetAmount(page, 999m);
        await (operation == "update"
            ? EditAsync(id, Body(description: "Jantar"))
            : _client.DeleteAsync($"/api/loans/{id}"));
        await SyncAsync();
        Assert.Equal(["loan:create:done", $"loan:{operation}:conflict"], await JobsAsync());

        var jobId = await ScalarAsync<long>("SELECT MAX(id) FROM money_os.notion_outbox");
        var comparison = await _client.GetFromJsonAsync<JsonElement>($"/api/sync/notion/outbox/{jobId}");
        var remote = comparison.GetProperty("notion");
        Assert.Equal(99_900, remote.GetProperty("amountCents").GetInt64());
        Assert.Equal("Bia", remote.GetProperty("person").GetString());
        Assert.False(remote.GetProperty("paid").GetBoolean());

        var resolve = await _client.PostAsJsonAsync($"/api/sync/notion/outbox/{jobId}/resolve", new { choice });
        Assert.Equal(HttpStatusCode.OK, resolve.StatusCode);
        await SyncAsync();

        var loans = (await _client.GetFromJsonAsync<List<JsonElement>>("/api/loans"))!;
        if (choice == "notion_wins")
        {
            var loan = Assert.Single(loans);
            Assert.Equal(("Almoço", 99_900L), (loan.GetProperty("description").GetString(), loan.GetProperty("amountCents").GetInt64()));
            Assert.Equal(("Bia", "pix"), (loan.GetProperty("person").GetString(), loan.GetProperty("paymentMethod").GetString()));
            Assert.Equal((string)page["id"]!,
                (await ScalarAsync<Guid>("SELECT notion_id FROM money_os.emprestimos")).ToString());
        }
        else if (operation == "update")
        {
            Assert.Equal(("Jantar", 100m), (FakeNotion.Title(page), FakeNotion.Amount(page)));
        }
        else
        {
            Assert.Empty(loans);
            Assert.Empty(_notion.LivePages);
        }
    }

    [PostgresFact]
    public async Task RenamingALoanCategory_ReachesNotion()
    {
        await CreateAsync(Body());
        await SyncAsync();
        var id = (await _client.GetFromJsonAsync<List<JsonElement>>("/api/categories"))!
            .Single(c => c.GetProperty("name").GetString() == "Casa" && c.GetProperty("scope").GetString() == "loan")
            .GetProperty("id").GetString();

        var response = await _client.PutAsJsonAsync(
            $"/api/categories/{id}", new { name = "Lar", scope = "loan", kind = "expense" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await SyncAsync();

        Assert.Equal("Lar", FakeNotion.Category(Assert.Single(_notion.LivePages)));
    }

    [PostgresFact]
    public async Task Configuration_SuggestsLoanColumns_AndRefusesUnknownEntities()
    {
        var properties = await _client.GetFromJsonAsync<JsonElement>(
            $"/api/integrations/notion/databases/{FakeNotion.LoanDatabaseId}/properties?entity=loan");
        var suggested = properties.GetProperty("suggestedMapping");
        Assert.Equal(("p", "s", "f"), (
            suggested.GetProperty("personPropertyId").GetString(),
            suggested.GetProperty("statusPropertyId").GetString(),
            suggested.GetProperty("paymentMethodPropertyId").GetString()));

        Assert.Equal(HttpStatusCode.BadRequest,
            (await PutAsync("push?entity=outra", new { enabled = true })).StatusCode);

        var loans = (await _client.GetFromJsonAsync<JsonElement>("/api/settings"))
            .GetProperty("notion").GetProperty("loans");
        Assert.True(loans.GetProperty("pushEnabled").GetBoolean());
    }

    [PostgresFact]
    public async Task ChoosingTheDatabaseOfTheOther_MovesItInsteadOfFailing()
    {
        await EnableTransactionsAsync();
        await CreateAsync(Body());

        var response = await PutAsync("database", new { databaseId = FakeNotion.LoanDatabaseId });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("otherReleased").GetBoolean());
        Assert.Equal(["loan:create:paused"], await JobsAsync());

        (await PutAsync("database?entity=loan", new { databaseId = FakeNotion.DatabaseId })).EnsureSuccessStatusCode();
        var notion = (await _client.GetFromJsonAsync<JsonElement>("/api/settings")).GetProperty("notion");
        Assert.Equal(FakeNotion.LoanDatabaseId, notion.GetProperty("databaseId").GetString());
        Assert.Equal(FakeNotion.DatabaseId, notion.GetProperty("loans").GetProperty("databaseId").GetString());
        Assert.False(notion.GetProperty("pushEnabled").GetBoolean());
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pull_ImportsLoansOnce_WithOrWithoutASavedMapping(bool mapped)
    {
        if (!mapped)
        {
            await _db.ExecuteAsync("UPDATE money_os.usuarios SET notion_loan_column_mapping = NULL");
        }

        _notion.AddPage("Mercado", 50);
        _notion.AddPage("Cinema", 40, FakeNotion.LoanDatabaseId);
        var page = _notion.LivePages.Single(p => FakeNotion.Title(p) == "Cinema");
        page["properties"]!["Pessoa"]!["rich_text"] = new JsonArray(new JsonObject { ["plain_text"] = "Bia" });
        page["properties"]!["Situação"]!["status"] = new JsonObject { ["name"] = "Pago" };
        page["properties"]!["Tipo de Pagamento"]!["select"] = new JsonObject { ["name"] = "Crédito" };

        Assert.Equal(1, await PullAsync());
        Assert.Equal(0, await PullAsync());

        var loan = Assert.Single((await _client.GetFromJsonAsync<List<JsonElement>>("/api/loans"))!);
        Assert.Equal(("Cinema", "Bia", "credit"), (
            loan.GetProperty("description").GetString(),
            loan.GetProperty("person").GetString(),
            loan.GetProperty("paymentMethod").GetString()));
        Assert.Equal((4_000L, true), (loan.GetProperty("amountCents").GetInt64(), loan.GetProperty("paid").GetBoolean()));
        Assert.Equal(0, await ScalarAsync<int>("SELECT COUNT(*) FROM money_os.ccn_transacoes"));
        Assert.Empty(await JobsAsync());

        // Deleted in the app and still waiting to be deleted in Notion.
        await SaveMappingAsync(_client);
        await _client.DeleteAsync($"/api/loans/{loan.GetProperty("id").GetString()}");
        Assert.Equal(0, await PullAsync());
    }

    [PostgresFact]
    public async Task LoansImportedAsTransactions_CanBeImportedAgain_AndDeletedWithoutTouchingNotion()
    {
        _notion.AddPage("Cinema", 40, FakeNotion.LoanDatabaseId);
        (await PutAsync("database", new { databaseId = FakeNotion.LoanDatabaseId })).EnsureSuccessStatusCode();
        (await _client.PostAsync("/api/sync/notion/pull", null)).EnsureSuccessStatusCode();

        (await PutAsync("database?entity=loan", new { databaseId = FakeNotion.LoanDatabaseId })).EnsureSuccessStatusCode();
        Assert.Equal(1, await PullAsync());

        await EnableTransactionsAsync();
        var wrong = await ScalarAsync<long>("SELECT id FROM money_os.ccn_transacoes");
        await _client.DeleteAsync($"/api/transactions/{wrong}");
        await SyncAsync();

        Assert.Equal(["transaction:delete:cancelled"], await JobsAsync());
        Assert.Single(_notion.LivePages);
    }

    [PostgresFact]
    public async Task OtherUsers_DoNotSeeOrChangeTheQueue()
    {
        await CreateAsync(Body());
        using var other = await RegisterAsync("bruno@exemplo.com");
        await ConnectAsync(other);
        await other.PostAsync("/api/sync/notion/outbox/retry", null);
        await other.DeleteAsync("/api/integrations/notion");

        var summary = await other.GetFromJsonAsync<JsonElement>("/api/sync/notion/outbox");
        Assert.Equal(0, summary.GetProperty("pending").GetInt32());
        Assert.Equal(["loan:create:pending"], await JobsAsync());
    }

    private static object Body(
        string description = "Almoço", string person = "Bia", string method = "pix", bool paid = false) => new
    {
        description, person, categoryId = "Casa", paymentMethod = method, bank = "Nubank", date = "2026-12-15",
        amountCents = 10_000, paid,
    };

    private async Task<string> CreateAsync(object body)
    {
        var response = await _client.PostAsJsonAsync("/api/loans", body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    private async Task EditAsync(string id, object body) =>
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync($"/api/loans/{id}", body)).StatusCode);

    private Task<HttpResponseMessage> PutAsync(string path, object body) =>
        _client.PutAsJsonAsync($"/api/integrations/notion/{path}", body);

    private async Task<int> PullAsync()
    {
        var response = await _client.PostAsync("/api/sync/notion/pull?entity=loan", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("inserted").GetInt32();
    }

    private async Task SetPushAsync(string entity, bool enabled) =>
        (await PutAsync($"push?entity={entity}", new { enabled })).EnsureSuccessStatusCode();

    private async Task EnableTransactionsAsync()
    {
        (await PutAsync("database", new { databaseId = FakeNotion.DatabaseId })).EnsureSuccessStatusCode();
        (await PutAsync("mapping", new
        {
            descriptionPropertyId = "t", datePropertyId = "d", amountPropertyId = "v", categoryPropertyId = "c",
        })).EnsureSuccessStatusCode();
        await SetPushAsync("transaction", true);
    }

    private static async Task ConnectAsync(HttpClient client)
    {
        const string root = "/api/integrations/notion";
        (await client.PostAsJsonAsync($"{root}/connect", new { token = "ntn_teste" })).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync($"{root}/database?entity=loan", new { databaseId = FakeNotion.LoanDatabaseId }))
            .EnsureSuccessStatusCode();
        await SaveMappingAsync(client);
        (await client.PutAsJsonAsync($"{root}/push?entity=loan", new { enabled = true })).EnsureSuccessStatusCode();
    }

    private static async Task SaveMappingAsync(HttpClient client) =>
        (await client.PutAsJsonAsync("/api/integrations/notion/mapping?entity=loan", new
        {
            descriptionPropertyId = "t", datePropertyId = "d", amountPropertyId = "v", categoryPropertyId = "c",
            personPropertyId = "p", statusPropertyId = "s", paymentMethodPropertyId = "f",
        })).EnsureSuccessStatusCode();

    private async Task<HttpClient> RegisterAsync(string email)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
        });
        client.DefaultRequestHeaders.Add(ClientRequestMiddleware.HeaderName, "test");
        var response = await client.PostAsJsonAsync(
            "/api/auth/register", new { name = "Teste", email, password = "girassol no telhado" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return client;
    }

    private async Task SyncAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<NotionOutboxProcessor>();
        processor.RequestInterval = TimeSpan.Zero;
        await processor.RunAsync(_userId);
    }

    private async Task<List<string>> JobsAsync()
    {
        await using var connection = await _db.OpenConnectionAsync();
        return (await connection.QueryAsync<string>(
            "SELECT entity || ':' || operation || ':' || status FROM money_os.notion_outbox ORDER BY id")).ToList();
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = await _db.OpenConnectionAsync();
        return (await connection.ExecuteScalarAsync<T>(sql))!;
    }
}
