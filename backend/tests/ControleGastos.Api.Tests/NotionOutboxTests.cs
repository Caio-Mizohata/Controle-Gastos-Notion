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
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace ControleGastos.Api.Tests;

/// <summary>Real API, SQL and queue, against an in-memory Notion.</summary>
[Collection(PostgresCollection.Name)]
public sealed class NotionOutboxTests : IClassFixture<WebApplicationFactory<Program>>, IAsyncLifetime
{
    private readonly PostgresFixture _db;
    private readonly SwitchableDatabase _database;
    private readonly FakeNotion _notion = new();
    private readonly WebApplicationFactory<Program> _factory;
    private HttpClient _client = null!;
    private Guid _userId;

    public NotionOutboxTests(PostgresFixture db, WebApplicationFactory<Program> factory)
    {
        _db = db;
        _database = new SwitchableDatabase(db);
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Auth:AllowRegistration", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDatabaseConnectionFactory>();
                services.AddSingleton<IDatabaseConnectionFactory>(_database);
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
    public async Task CreateEditAndDelete_ReachNotion_AndPullDoesNotBringItBack()
    {
        var id = await CreateAsync("Mercado", 100);
        await SyncAsync();
        var page = Assert.Single(_notion.LivePages);
        Assert.Equal(("Mercado", 100m), (FakeNotion.Title(page), FakeNotion.Amount(page)));
        Assert.EndsWith("arrow-down_red.svg", (string)page["icon"]!["external"]!["url"]!);

        await EditAsync(id, "Feira", 150);
        await SyncAsync();
        Assert.Equal(("Feira", 150m), (FakeNotion.Title(page), FakeNotion.Amount(page)));

        await DeleteAsync(id);
        await SyncAsync();
        Assert.Empty(_notion.LivePages);
        Assert.Equal(0, await PullAsync());
        Assert.Equal(["create:done", "update:done", "delete:done"], await JobsAsync());
        Assert.Equal(0, await ScalarAsync<int>("SELECT COUNT(*) FROM money_os.notion_outbox WHERE sent_snapshot IS NOT NULL"));
    }

    [PostgresFact]
    public async Task PushOff_QueuesNothing()
    {
        await SetPushAsync(false);
        var id = await CreateAsync("Mercado", 100);
        await EditAsync(id, "Feira", 150);
        await DeleteAsync(id);

        Assert.Empty(await JobsAsync());
    }

    [PostgresFact]
    public async Task HistoryWithoutPage_AndEditsWithoutChange_QueueNothing()
    {
        await SetPushAsync(false);
        var id = await CreateAsync("Antiga", 100);
        await SetPushAsync(true);
        await EditAsync(id, "Antiga editada", 100);
        await DeleteAsync(id);
        Assert.Empty(await JobsAsync());

        var linked = await CreateLinkedAsync("Mercado", 100);
        await EditAsync(linked, "Mercado", 100);
        Assert.Empty(await JobsAsync());
    }

    // The table of section 4.2 of the plan: open job, its state, the user's action and the queue after it.
    [PostgresTheory]
    [InlineData("create", "pending", false, "edit", "create:pending")]
    [InlineData("create", "paused", false, "edit", "create:paused")]
    [InlineData("create", "processing", false, "edit", "create:processing,update:pending")]
    [InlineData("create", "pending", true, "edit", "create:pending,update:pending")]
    [InlineData("update", "pending", false, "edit", "update:pending")]
    [InlineData("update", "paused", false, "edit", "update:paused")]
    [InlineData("update", "failed", false, "edit", "update:pending")]
    [InlineData("update", "conflict", false, "edit", "update:conflict")]
    [InlineData("update", "processing", false, "edit", "update:processing,update:pending")]
    [InlineData(null, null, false, "edit", "update:pending")]
    [InlineData("create", "pending", false, "delete", "create:cancelled")]
    [InlineData("create", "failed", false, "delete", "create:cancelled")]
    [InlineData("create", "processing", false, "delete", "create:processing,delete:pending")]
    [InlineData("create", "pending", true, "delete", "create:pending,delete:pending")]
    [InlineData("update", "pending", false, "delete", "delete:pending")]
    [InlineData("update", "paused", false, "delete", "delete:paused")]
    [InlineData("update", "failed", false, "delete", "delete:pending")]
    [InlineData("update", "conflict", false, "delete", "delete:conflict")]
    [InlineData("update", "processing", false, "delete", "update:processing,delete:pending")]
    [InlineData(null, null, false, "delete", "delete:pending")]
    public async Task Enqueue_FollowsTheTable(string? operation, string? status, bool sent, string action, string expected)
    {
        string id;
        if (operation == "create")
        {
            id = await CreateAsync("Mercado", 100);
        }
        else
        {
            id = await CreateLinkedAsync("Mercado", 100);
            if (operation == "update")
            {
                await EditAsync(id, "Mercado", 150);
            }
        }

        await _db.ExecuteAsync($"""
            UPDATE money_os.notion_outbox SET status = '{status}',
                sent_at = CASE WHEN {sent} THEN NOW() END,
                sent_snapshot = CASE WHEN {sent} THEN '{SnapshotJson}'::jsonb END
            """);

        await (action == "edit" ? EditAsync(id, "Feira", 200) : DeleteAsync(id));

        Assert.Equal(expected.Split(','), await JobsAsync());
        if (operation == "update")
        {
            // Grouping keeps what Notion still has; a job behind another starts from the last value.
            var last = await ScalarAsync<decimal>(
                "SELECT expected_valor FROM money_os.notion_outbox ORDER BY id DESC LIMIT 1");
            Assert.Equal(status == "processing" ? 150m : 100m, last);
        }

        if (action == "edit" && operation == "update" && status != "processing")
        {
            Assert.Equal("descricao,valor", await ScalarAsync<string>(
                "SELECT array_to_string(ARRAY(SELECT unnest(changed_fields) ORDER BY 1), ',') FROM money_os.notion_outbox"));
        }
    }

    [PostgresFact]
    public async Task CrudRollback_LeavesNoJob()
    {
        await _db.ExecuteAsync("""
            CREATE FUNCTION money_os.recusar() RETURNS trigger LANGUAGE plpgsql AS
                $$ BEGIN RAISE EXCEPTION 'recusado'; END $$;
            CREATE CONSTRAINT TRIGGER recusar AFTER INSERT ON money_os.notion_outbox
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION money_os.recusar();
            """);

        var response = await _client.PostAsJsonAsync("/api/transactions", Body("Mercado", 100));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Empty(await JobsAsync());
        Assert.Equal(0, await ScalarAsync<int>("SELECT COUNT(*) FROM money_os.ccn_transacoes"));
    }

    [PostgresFact]
    public async Task RenamingCategory_QueuesOnlyLinkedRowsOfTheUser()
    {
        var linked = await CreateLinkedAsync("Mercado", 100);
        await SetPushAsync(false);
        await CreateAsync("Sem página", 50);
        await SetPushAsync(true);
        using var other = await RegisterAsync("bruno@exemplo.com");
        await ConnectAsync(other);
        await other.PostAsJsonAsync("/api/transactions", Body("Do Bruno", 10));
        await _db.ExecuteAsync("DELETE FROM money_os.notion_outbox");

        var response = await _client.PutAsJsonAsync(
            "/api/categories/cat-casa", new { name = "Lar", scope = "transaction", kind = "expense" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.Equal(["update:pending"], await JobsAsync());
        Assert.Equal(long.Parse(linked), await ScalarAsync<long>("SELECT transaction_id FROM money_os.notion_outbox"));
        await SyncAsync();
        Assert.Equal("Lar", FakeNotion.Category(Assert.Single(_notion.LivePages)));
    }

    [PostgresTheory]
    [InlineData("pending")]
    [InlineData("paused")]
    [InlineData("failed")]
    [InlineData("conflict")]
    [InlineData("cancelled")]
    public async Task Pull_IgnoresPagesWaitingToBeDeleted(string status)
    {
        await DeleteAsync(await CreateLinkedAsync("Mercado", 100));
        await _db.ExecuteAsync($"UPDATE money_os.notion_outbox SET status = '{status}'");

        Assert.Equal(0, await PullAsync());
    }

    [PostgresFact]
    public async Task DeletingDuringCreate_ArchivesThePage()
    {
        var id = await CreateAsync("Mercado", 100);
        OnFirst("POST pages", () => DeleteAsync(id));

        await SyncAsync();

        Assert.Single(_notion.Pages);
        Assert.Empty(_notion.LivePages);
        Assert.Equal(["create:done", "delete:done"], await JobsAsync());
    }

    [PostgresFact]
    public async Task EditingDuringCreate_LeavesOnePageWithTheFinalData()
    {
        var id = await CreateAsync("Mercado", 100);
        OnFirst("POST pages", () => EditAsync(id, "Feira", 150));

        await SyncAsync();

        var page = Assert.Single(_notion.LivePages);
        Assert.Equal(("Feira", 150m), (FakeNotion.Title(page), FakeNotion.Amount(page)));
        Assert.Equal(["create:done", "update:done"], await JobsAsync());
    }

    [PostgresFact]
    public async Task LostCreateResponse_LinksThePageInsteadOfDuplicating()
    {
        await CreateAsync("Mercado", 100);
        LoseResponse("POST pages");
        await SyncAsync();
        Assert.Equal(["create:pending"], await JobsAsync());

        // Meanwhile the pull must not import the page that belongs to the pending creation.
        Assert.Equal(0, await PullAsync());

        // Within the first minute the worker waits instead of searching.
        await MakeDueAsync();
        await SyncAsync();
        Assert.Single(_notion.Requests, r => r == "POST pages");
        Assert.Equal(["create:pending"], await JobsAsync());

        await AgeSentAsync();
        await SyncAsync();

        var page = Assert.Single(_notion.LivePages);
        Assert.Equal(["create:done"], await JobsAsync());
        Assert.Equal((string)page["id"]!, (await ScalarAsync<Guid>("SELECT notion_page_id FROM money_os.ccn_transacoes")).ToString());
    }

    [PostgresFact]
    public async Task CreateThatNeverArrived_IsSentAgain()
    {
        await CreateAsync("Mercado", 100);
        FailOnce("POST pages", HttpStatusCode.BadGateway);
        await SyncAsync();
        Assert.Empty(_notion.Pages);

        await AgeSentAsync();
        await SyncAsync();

        Assert.Single(_notion.LivePages);
        Assert.Equal(["create:done"], await JobsAsync());
    }

    [PostgresFact]
    public async Task DeletingAnUncertainCreate_ArchivesThePageThatExists()
    {
        var id = await CreateAsync("Mercado", 100);
        LoseResponse("POST pages");
        await SyncAsync();
        await DeleteAsync(id);

        await AgeSentAsync();
        await SyncAsync();

        Assert.Empty(_notion.LivePages);
        Assert.Equal(["create:done", "delete:done"], await JobsAsync());
    }

    [PostgresFact]
    public async Task DeletingAnUncertainCreateThatNeverArrived_CancelsBoth()
    {
        var id = await CreateAsync("Mercado", 100);
        FailOnce("POST pages", HttpStatusCode.BadGateway);
        await SyncAsync();
        await DeleteAsync(id);

        await AgeSentAsync();
        await SyncAsync();

        Assert.Empty(_notion.Pages);
        Assert.Equal(["create:cancelled", "delete:cancelled"], await JobsAsync());
    }

    [PostgresFact]
    public async Task RefusedCreate_WithAnEditBehindIt_IsTriedAgainWithTheNewData()
    {
        var id = await CreateAsync("Mercado", 100);
        FailOnce("POST pages", HttpStatusCode.BadRequest, () => EditAsync(id, "Feira", 150));

        await SyncAsync();

        Assert.Equal("Feira", FakeNotion.Title(Assert.Single(_notion.LivePages)));
        Assert.Equal(["create:done", "update:cancelled"], await JobsAsync());
    }

    [PostgresFact]
    public async Task SeveralEditsBeforeSending_DoNotConflict()
    {
        var id = await CreateLinkedAsync("Mercado", 100);
        await EditAsync(id, "Mercado", 150);
        await EditAsync(id, "Mercado", 200);

        await SyncAsync();

        Assert.Equal(["update:done"], await JobsAsync());
        Assert.Equal(200m, FakeNotion.Amount(Assert.Single(_notion.LivePages)));
    }

    [PostgresFact]
    public async Task EditingTheAmountDuringAnUpdate_DoesNotConflict()
    {
        var id = await CreateLinkedAsync("Mercado", 100);
        await EditAsync(id, "Mercado", 150);
        OnFirst("PATCH", () => EditAsync(id, "Mercado", 200));

        await SyncAsync();

        Assert.Equal(["update:done", "update:done"], await JobsAsync());
        Assert.Equal(200m, FakeNotion.Amount(Assert.Single(_notion.LivePages)));
    }

    [PostgresFact]
    public async Task DeletingAfterALostUpdateResponse_DoesNotConflict()
    {
        var id = await CreateLinkedAsync("Mercado", 100);
        await EditAsync(id, "Mercado", 150);
        LoseResponse("PATCH");
        await SyncAsync();
        await DeleteAsync(id);
        await MakeDueAsync();
        await SyncAsync();

        Assert.Equal(["delete:done"], await JobsAsync());
        Assert.Empty(_notion.LivePages);
    }

    [PostgresFact]
    public async Task NameChangedOnlyInNotion_IsNotOverwritten()
    {
        var id = await CreateLinkedAsync("Mercado", 100);
        var page = Assert.Single(_notion.LivePages);
        FakeNotion.SetTitle(page, "Nome do Notion");
        await EditAsync(id, "Mercado", 150);

        await SyncAsync();

        Assert.Equal(("Nome do Notion", 150m), (FakeNotion.Title(page), FakeNotion.Amount(page)));
    }

    [PostgresTheory]
    [InlineData("update", "postgres_wins")]
    [InlineData("update", "notion_wins")]
    [InlineData("delete", "postgres_wins")]
    [InlineData("delete", "notion_wins")]
    public async Task AmountChangedInNotion_WaitsForTheUser(string operation, string choice)
    {
        var id = await CreateLinkedAsync("Mercado", 100);
        var page = Assert.Single(_notion.LivePages);
        FakeNotion.SetAmount(page, 999m);
        await (operation == "update" ? EditAsync(id, "Feira", 100) : DeleteAsync(id));
        await SyncAsync();
        Assert.Equal([$"{operation}:conflict"], await JobsAsync());
        Assert.Equal(999m, FakeNotion.Amount(page));

        var summary = await _client.GetFromJsonAsync<JsonElement>("/api/sync/notion/outbox");
        Assert.Equal(1, summary.GetProperty("conflicts").GetInt32());
        var item = Assert.Single(summary.GetProperty("items").EnumerateArray());
        var url = $"/api/sync/notion/outbox/{item.GetProperty("jobId").GetInt64()}";
        var comparison = await _client.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal(10_000, comparison.GetProperty("app").GetProperty("amountCents").GetInt64());
        Assert.Equal(99_900, comparison.GetProperty("notion").GetProperty("amountCents").GetInt64());

        var resolve = await _client.PostAsJsonAsync($"{url}/resolve", new { choice });
        Assert.Equal(HttpStatusCode.OK, resolve.StatusCode);
        await SyncAsync();

        Assert.Equal([$"{operation}:done"], await JobsAsync());
        var rows = await TransactionsAsync();
        if (choice == "notion_wins")
        {
            var row = Assert.Single(rows);
            Assert.Equal("Mercado", row.GetProperty("title").GetString());
            Assert.Equal(99_900, row.GetProperty("amountCents").GetInt64());
            Assert.Equal(0, await PullAsync());
        }
        else if (operation == "update")
        {
            Assert.Equal(("Feira", 100m), (FakeNotion.Title(page), FakeNotion.Amount(page)));
        }
        else
        {
            Assert.Empty(rows);
            Assert.Empty(_notion.LivePages);
        }

        Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsJsonAsync($"{url}/resolve", new { choice })).StatusCode);
    }

    [PostgresFact]
    public async Task KeepingAnInvalidNotionPage_IsRefused()
    {
        var id = await CreateLinkedAsync("Mercado", 100);
        FakeNotion.SetAmount(Assert.Single(_notion.LivePages), 0m);
        await EditAsync(id, "Feira", 100);
        await SyncAsync();

        var jobId = await ScalarAsync<long>("SELECT id FROM money_os.notion_outbox");
        var response = await _client.PostAsJsonAsync(
            $"/api/sync/notion/outbox/{jobId}/resolve", new { choice = "notion_wins" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["update:conflict"], await JobsAsync());
    }

    [PostgresFact]
    public async Task JobLeftInProcessing_IsResumed()
    {
        var id = await CreateLinkedAsync("Mercado", 100);
        await EditAsync(id, "Feira", 100);
        await _db.ExecuteAsync("UPDATE money_os.notion_outbox SET status = 'processing'");

        await SyncAsync();

        Assert.Equal(["update:done"], await JobsAsync());
    }

    [PostgresFact]
    public async Task UnauthorizedToken_PausesTheQueue_AndANewTokenResumesIt()
    {
        await CreateAsync("Um", 1);
        await CreateAsync("Dois", 2);
        FailOnce("POST pages", HttpStatusCode.Unauthorized);
        await SyncAsync();
        Assert.Equal(["create:paused", "create:paused"], await JobsAsync());

        await _client.PostAsJsonAsync("/api/integrations/notion/connect", new { token = "ntn_novo" });
        await SyncAsync();

        Assert.Equal(["create:done", "create:done"], await JobsAsync());
        Assert.Equal(2, _notion.LivePages.Count());
    }

    [PostgresFact]
    public async Task DisconnectingAndReconnecting_ResumesPausedJobs()
    {
        await CreateAsync("Mercado", 100);
        await _client.DeleteAsync("/api/integrations/notion");
        Assert.Equal(["create:paused"], await JobsAsync());
        await SyncAsync();
        Assert.Empty(_notion.Pages);

        await ConnectAsync(_client);
        await SyncAsync();

        Assert.Equal(["create:done"], await JobsAsync());
    }

    [PostgresFact]
    public async Task ChangingDatabase_MovesUnsentCreates_AndCancelsTheRest()
    {
        await DeleteAsync(await CreateLinkedAsync("Excluída", 100));
        await CreateAsync("Nova", 50);

        await ConnectAsync(_client, FakeNotion.OtherDatabaseId);
        await SyncAsync();

        Assert.Equal(["delete:cancelled", "create:done"], await JobsAsync());
        var page = Assert.Single(_notion.LivePages, p => FakeNotion.Title(p) == "Nova");
        Assert.Equal(FakeNotion.OtherDatabaseId, (string)page["parent"]!["database_id"]!);

        // Back to the first database, the deleted transaction stays deleted.
        await ConnectAsync(_client);
        Assert.Equal(0, await PullAsync());
    }

    [PostgresFact]
    public async Task PageFromAnotherDatabase_IsLeftAlone()
    {
        var id = await CreateLinkedAsync("Mercado", 100, FakeNotion.OtherDatabaseId);
        await EditAsync(id, "Feira", 100);
        await SyncAsync();

        Assert.Equal(["update:cancelled"], await JobsAsync());
        Assert.Equal("Mercado", FakeNotion.Title(Assert.Single(_notion.LivePages)));
    }

    [PostgresFact]
    public async Task PageGone_FailsUpdates_CancelsDeletes_AndRetryQueuesAgain()
    {
        var edited = await CreateLinkedAsync("Editada", 100);
        var deleted = await CreateLinkedAsync("Excluída", 100);
        await EditAsync(edited, "Outra", 100);
        await DeleteAsync(deleted);
        _notion.Pages.Clear();
        await SyncAsync();
        Assert.Equal(["update:failed", "delete:cancelled"], await JobsAsync());

        var retry = await _client.PostAsync("/api/sync/notion/outbox/retry", null);

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(["update:pending", "delete:cancelled"], await JobsAsync());
    }

    [PostgresFact]
    public async Task RateLimit_WaitsWithoutCountingTheAttempt_AndServerErrorsGiveUpAfterTheLimit()
    {
        await EditAsync(await CreateLinkedAsync("Mercado", 100), "Feira", 100);
        FailOnce("GET pages", HttpStatusCode.TooManyRequests);
        await SyncAsync();
        Assert.Equal(0, await ScalarAsync<int>("SELECT attempts FROM money_os.notion_outbox"));
        Assert.True(await ScalarAsync<bool>("SELECT next_attempt_at > NOW() FROM money_os.notion_outbox"));

        await _db.ExecuteAsync("UPDATE money_os.notion_outbox SET attempts = 49");
        await MakeDueAsync();
        FailOnce("GET pages", HttpStatusCode.InternalServerError);
        await SyncAsync();

        Assert.Equal(["update:failed"], await JobsAsync());
    }

    [PostgresFact]
    public async Task BusyLock_SkipsTheUser()
    {
        await CreateAsync("Mercado", 100);
        await using (await new NotionUserLock(_database).TryAcquireAsync(_userId, TimeSpan.Zero))
        {
            await SyncAsync();
            Assert.Equal(["create:pending"], await JobsAsync());
        }

        await SyncAsync();
        Assert.Equal(["create:done"], await JobsAsync());
    }

    [PostgresFact]
    public async Task Worker_SendsOnSignal_AndSurvivesADatabaseOutage()
    {
        using var worker = new NotionSyncWorker(
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            _database,
            _factory.Services.GetRequiredService<NotionOutboxSignal>(),
            NullLogger<NotionSyncWorker>.Instance)
        {
            PollInterval = TimeSpan.FromMilliseconds(200),
            FirstFailureDelay = TimeSpan.FromMilliseconds(50),
        };
        await worker.StartAsync(CancellationToken.None);
        await CreateAsync("Antes", 1);
        await WaitUntilAsync(() => _notion.LivePages.Count() == 1);

        _database.Offline = true;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await _client.GetAsync("/api/transactions")).StatusCode);
        await Task.Delay(500);
        Assert.False(worker.ExecuteTask!.IsCompleted);

        _database.Offline = false;
        await CreateAsync("Depois", 2);
        await WaitUntilAsync(() => _notion.LivePages.Count() == 2);
        await worker.StopAsync(CancellationToken.None);
    }

    [PostgresFact]
    public async Task CleanUp_KeepsCancelledDeletes()
    {
        await _db.ExecuteAsync($"""
            INSERT INTO money_os.notion_outbox (user_id, transaction_id, notion_database_id, operation, status, updated_at)
            SELECT '{_userId}', 1, 'x', operation, status, NOW() - age
            FROM (VALUES
                ('update', 'done', INTERVAL '8 days'),
                ('update', 'done', INTERVAL '6 days'),
                ('update', 'cancelled', INTERVAL '31 days'),
                ('delete', 'cancelled', INTERVAL '90 days'),
                ('update', 'failed', INTERVAL '90 days')) jobs(operation, status, age)
            """);

        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<INotionOutboxRepository>().CleanUpAsync();

        Assert.Equal(["update:done", "delete:cancelled", "update:failed"], await JobsAsync());
    }

    [PostgresTheory]
    [InlineData("postgres_wins")]
    [InlineData("notion_wins")]
    public async Task Names_AreAppliedOnlyWhenConfirmed(string choice)
    {
        await CreateLinkedAsync("Mercado", 100);
        await CreateLinkedAsync("Padaria", 20);
        await CreateLinkedAsync("Valor diferente", 30);
        foreach (var page in _notion.LivePages)
        {
            if (FakeNotion.Title(page) == "Valor diferente")
            {
                FakeNotion.SetAmount(page, 31);
            }

            FakeNotion.SetTitle(page, FakeNotion.Title(page) + " (Notion)");
        }

        var differences = await _client.GetFromJsonAsync<List<JsonElement>>("/api/sync/notion/names");
        Assert.Equal(2, differences!.Count);
        var confirmed = differences.Single(d => d.GetProperty("appTitle").GetString() == "Mercado");

        var response = await _client.PostAsJsonAsync("/api/sync/notion/names", new { choice, items = new[] { confirmed } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await SyncAsync();

        var titles = (await TransactionsAsync()).Select(t => t.GetProperty("title").GetString());
        var pages = _notion.LivePages.Select(FakeNotion.Title);
        Assert.Equal(choice == "notion_wins", titles.Contains("Mercado (Notion)"));
        Assert.Equal(choice == "postgres_wins", pages.Contains("Mercado"));
        Assert.Contains("Padaria", titles);
        Assert.Contains("Padaria (Notion)", pages);
    }

    [PostgresFact]
    public async Task Icons_ReachOnlyLinkedPagesWithoutOne()
    {
        await CreateLinkedAsync("Sem ícone", 100);
        var customized = await CreateLinkedAsync("Com emoji", 20);
        Assert.NotEmpty(customized);
        _notion.AddPage("Sem vínculo", 30);
        JsonObject Page(string title) => _notion.LivePages.Single(p => FakeNotion.Title(p) == title);
        Page("Com emoji")["icon"] = new JsonObject { ["type"] = "emoji", ["emoji"] = "🛒" };

        // A different amount neither blocks the icon nor is overwritten by it.
        FakeNotion.SetAmount(Page("Sem ícone"), 999m);

        await SetPushAsync(false);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsync("/api/sync/notion/icons", null)).StatusCode);
        await SetPushAsync(true);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsync("/api/sync/notion/icons", null)).StatusCode);
        Assert.Equal(["update:pending"], await JobsAsync());
        await SyncAsync();

        Assert.Equal(["update:done"], await JobsAsync());
        Assert.EndsWith("arrow-down_red.svg", (string)Page("Sem ícone")["icon"]!["external"]!["url"]!);
        Assert.Equal(999m, FakeNotion.Amount(Page("Sem ícone")));
        Assert.Equal("emoji", (string)Page("Com emoji")["icon"]!["type"]!);
        Assert.Null(Page("Sem vínculo")["icon"]);

        await _client.PostAsync("/api/sync/notion/icons", null);
        Assert.Equal(["update:done"], await JobsAsync());
    }

    [PostgresFact]
    public async Task EditingDuringAnIconUpdate_StillReportsTheConflict()
    {
        var id = await CreateLinkedAsync("Mercado", 100);
        FakeNotion.SetAmount(Assert.Single(_notion.LivePages), 999m);
        await _client.PostAsync("/api/sync/notion/icons", null);
        OnFirst("PATCH", () => EditAsync(id, "Mercado", 150));

        await SyncAsync();

        Assert.Equal(["update:done", "update:conflict"], await JobsAsync());
    }

    [PostgresFact]
    public async Task Queue_IsInvisibleAndImmutableToOthers()
    {
        var id = await CreateLinkedAsync("Mercado", 100);
        FakeNotion.SetAmount(Assert.Single(_notion.LivePages), 999m);
        await EditAsync(id, "Feira", 100);
        await SyncAsync();
        var jobId = await ScalarAsync<long>("SELECT id FROM money_os.notion_outbox");
        using var other = await RegisterAsync("bruno@exemplo.com");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await other.PutAsJsonAsync("/api/integrations/notion/push", new { enabled = true })).StatusCode);
        await ConnectAsync(other);

        var summary = await other.GetFromJsonAsync<JsonElement>("/api/sync/notion/outbox");
        Assert.Equal(0, summary.GetProperty("conflicts").GetInt32());
        Assert.Empty(summary.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/sync/notion/outbox/{jobId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync(
            $"/api/sync/notion/outbox/{jobId}/resolve", new { choice = "postgres_wins" })).StatusCode);
        await other.PostAsync("/api/sync/notion/outbox/retry", null);
        await other.PutAsJsonAsync("/api/integrations/notion/push", new { enabled = false });
        await other.DeleteAsync("/api/integrations/notion");
        await ConnectAsync(other);
        await other.PostAsync("/api/sync/notion/icons", null);
        Assert.Empty((await other.GetFromJsonAsync<List<JsonElement>>("/api/sync/notion/names"))!);

        Assert.Equal(["update:conflict"], await JobsAsync());
        Assert.True(await ScalarAsync<bool>(
            "SELECT notion_push_enabled FROM money_os.usuarios WHERE email = 'ana@exemplo.com'"));
    }

    private const string SnapshotJson = """{"descricao":"Mercado","data":"2026-12-15","valor":100}""";

    private async Task SyncAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<NotionOutboxProcessor>();
        processor.RequestInterval = TimeSpan.Zero;
        await processor.RunAsync(_userId);
    }

    private void OnFirst(string call, Func<Task> action) => _notion.Before = async current =>
    {
        if (current.StartsWith(call, StringComparison.Ordinal))
        {
            _notion.Before = null;
            await action();
        }

        return null;
    };

    private void FailOnce(string call, HttpStatusCode status, Func<Task>? action = null) => _notion.Before = async current =>
    {
        if (!current.StartsWith(call, StringComparison.Ordinal))
        {
            return null;
        }

        _notion.Before = null;
        await (action?.Invoke() ?? Task.CompletedTask);
        return new HttpResponseMessage(status);
    };

    private void LoseResponse(string call) => _notion.After = current =>
    {
        if (current.StartsWith(call, StringComparison.Ordinal))
        {
            _notion.After = null;
            throw new HttpRequestException("resposta perdida");
        }

        return Task.CompletedTask;
    };

    private Task MakeDueAsync() => _db.ExecuteAsync("UPDATE money_os.notion_outbox SET next_attempt_at = NOW()");

    private Task AgeSentAsync() => _db.ExecuteAsync(
        "UPDATE money_os.notion_outbox SET next_attempt_at = NOW(), sent_at = sent_at - INTERVAL '61 seconds'");

    private static object Body(string title, decimal amount) => new
    {
        title,
        type = "expense",
        categoryId = "Casa",
        bank = "C6 Bank",
        date = "2026-12-15",
        amountCents = (long)(amount * 100),
    };

    private async Task<string> CreateAsync(string title, decimal amount)
    {
        var response = await _client.PostAsJsonAsync("/api/transactions", Body(title, amount));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    /// <summary>A synchronized transaction with its page and an empty queue.</summary>
    private async Task<string> CreateLinkedAsync(string title, decimal amount, string databaseId = FakeNotion.DatabaseId)
    {
        await SetPushAsync(false);
        var id = await CreateAsync(title, amount);
        await SetPushAsync(true);
        var pageId = _notion.AddPage(title, amount, databaseId);
        await _db.ExecuteAsync($"UPDATE money_os.ccn_transacoes SET notion_page_id = '{pageId}' WHERE id = {id}");
        return id;
    }

    private async Task EditAsync(string id, string title, decimal amount) =>
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync($"/api/transactions/{id}", Body(title, amount))).StatusCode);

    private async Task DeleteAsync(string id) =>
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/transactions/{id}")).StatusCode);

    private async Task<List<JsonElement>> TransactionsAsync() =>
        (await _client.GetFromJsonAsync<List<JsonElement>>("/api/transactions"))!;

    private async Task<int> PullAsync()
    {
        var response = await _client.PostAsync("/api/sync/notion/pull", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("inserted").GetInt32();
    }

    private async Task SetPushAsync(bool enabled) =>
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync("/api/integrations/notion/push", new { enabled })).StatusCode);

    private static async Task ConnectAsync(HttpClient client, string databaseId = FakeNotion.DatabaseId)
    {
        await client.PostAsJsonAsync("/api/integrations/notion/connect", new { token = "ntn_teste" });
        await client.PutAsJsonAsync("/api/integrations/notion/database", new { databaseId, databaseName = "Gastos" });
        await client.PutAsJsonAsync("/api/integrations/notion/mapping", new
        {
            descriptionPropertyId = "t",
            datePropertyId = "d",
            amountPropertyId = "v",
            categoryPropertyId = "c",
        });
        var push = await client.PutAsJsonAsync("/api/integrations/notion/push", new { enabled = true });
        Assert.Equal(HttpStatusCode.OK, push.StatusCode);
    }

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

    private async Task<List<string>> JobsAsync()
    {
        await using var connection = await _db.OpenConnectionAsync();
        return (await connection.QueryAsync<string>(
            "SELECT operation || ':' || status FROM money_os.notion_outbox ORDER BY id")).ToList();
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = await _db.OpenConnectionAsync();
        return (await connection.ExecuteScalarAsync<T>(sql))!;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(100);
        }

        Assert.True(condition());
    }

    private sealed class SwitchableDatabase(PostgresFixture db) : IDatabaseConnectionFactory
    {
        public bool Offline { get; set; }
        public bool IsConfigured => db.IsConfigured;

        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) =>
            Offline ? throw new NpgsqlException("fora do ar") : db.OpenConnectionAsync(ct);

        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) => db.CheckHealthAsync(ct);
    }
}
