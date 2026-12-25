using System.Net;
using System.Text;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Notion;
using ControleGastos.Api.Features.Settings;
using Npgsql;

namespace ControleGastos.Api.Tests;

public sealed class NotionPullTests
{
    private static readonly InMemoryUserSettingsStore SettingsWithDatabase = new(new NotionState
    {
        DatabaseId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
    });

    [Fact]
    public async Task PullTransactions_PaginatesWithCursorBeforeOpeningDatabase()
    {
        var receivedBodies = new List<string>();
        var callCount = 0;

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            callCount++;
            receivedBodies.Add(req.Content is not null ? await req.Content.ReadAsStringAsync(ct) : string.Empty);

            if (callCount == 1)
            {
                return JsonResponse(HttpStatusCode.OK, """
                {
                  "results": [
                    {
                      "id": "11111111-1111-1111-1111-111111111111",
                      "properties": {
                        "Transação": { "type": "title", "title": [{ "plain_text": "Item 1" }] },
                        "Data": { "type": "date", "date": { "start": "2026-12-01" } },
                        "Valor": { "type": "number", "number": 10.00 }
                      }
                    }
                  ],
                  "has_more": true,
                  "next_cursor": "cursor-page-2"
                }
                """);
            }

            return JsonResponse(HttpStatusCode.OK, """
            {
              "results": [
                {
                  "id": "22222222-2222-2222-2222-222222222222",
                  "properties": {
                    "Transação": { "type": "title", "title": [{ "plain_text": "Item 2" }] },
                    "Data": { "type": "date", "date": { "start": "2026-12-02" } },
                    "Valor": { "type": "number", "number": 20.00 }
                  }
                }
              ],
              "has_more": false,
              "next_cursor": null
            }
            """);
        });

        var service = new NotionSyncService(
            new StubHttpClientFactory(handler),
            new StopAtDbOpenFactory(),
            SettingsWithDatabase,
            new FreeUserLock());

        await Assert.ThrowsAsync<ReachedDbOpenException>(() => service.PullTransactionsAsync(TestAuth.UserId, "ntn_token"));

        Assert.Equal(2, callCount);
        Assert.DoesNotContain("start_cursor", receivedBodies[0]);
        Assert.Contains("cursor-page-2", receivedBodies[1]);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "Token do Notion inválido ou expirado.")]
    [InlineData(HttpStatusCode.Forbidden, "Base do Notion não encontrada ou sem permissão. Compartilhe a base com sua integração interna no Notion.")]
    [InlineData(HttpStatusCode.NotFound, "Base do Notion não encontrada ou sem permissão. Compartilhe a base com sua integração interna no Notion.")]
    [InlineData(HttpStatusCode.InternalServerError, "A API do Notion retornou erro (500) ao consultar a base.")]
    public async Task PullTransactions_NotionHttpError_ReturnsExpectedMessage(
        HttpStatusCode statusCode,
        string expectedMessage)
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(statusCode)));

        var service = new NotionSyncService(
            new StubHttpClientFactory(handler),
            new StopAtDbOpenFactory(),
            SettingsWithDatabase,
            new FreeUserLock());

        var result = await service.PullTransactionsAsync(TestAuth.UserId, "ntn_token");

        Assert.False(result.Ok);
        Assert.Equal(expectedMessage, result.Message);
    }

    [Fact]
    public async Task PullTransactions_MalformedJson_ReturnsConnectionErrorMessage()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.OK, "{ not valid json")));

        var service = new NotionSyncService(
            new StubHttpClientFactory(handler),
            new StopAtDbOpenFactory(),
            SettingsWithDatabase,
            new FreeUserLock());

        var result = await service.PullTransactionsAsync(TestAuth.UserId, "ntn_token");

        Assert.False(result.Ok);
        Assert.Equal("Não foi possível consultar a API do Notion. Verifique sua conexão e tente novamente.", result.Message);
    }

    [Fact]
    public async Task PullTransactions_WhenParsePageThrows_ReturnsConnectionErrorMessage()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.OK, """
            {
              "results": [
                {
                  "id": "11111111-1111-1111-1111-111111111111",
                  "properties": {
                    "Valor": { "type": "number", "number": 1e100 }
                  }
                }
              ],
              "has_more": false
            }
            """)));

        var service = new NotionSyncService(
            new StubHttpClientFactory(handler),
            new StopAtDbOpenFactory(),
            SettingsWithDatabase,
            new FreeUserLock());

        var result = await service.PullTransactionsAsync(TestAuth.UserId, "ntn_token");

        Assert.False(result.Ok);
        Assert.Equal("Não foi possível consultar a API do Notion. Verifique sua conexão e tente novamente.", result.Message);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private sealed class ReachedDbOpenException : Exception;

    private sealed class StopAtDbOpenFactory : IDatabaseConnectionFactory
    {
        public bool IsConfigured => true;
        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) =>
            throw new ReachedDbOpenException();
        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false)
            {
                BaseAddress = new Uri("https://api.notion.com/v1/"),
            };
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => responder(request, cancellationToken);
    }
}
