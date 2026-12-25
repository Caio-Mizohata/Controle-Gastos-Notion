using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using ControleGastos.Api.Features.Notion;

namespace ControleGastos.Api.Tests;

public sealed class NotionPageWriterTests
{
    private readonly FakeNotion _notion = new();
    private readonly NotionPageWriter _writer;

    public NotionPageWriterTests() => _writer = new NotionPageWriter(new SingleClientFactory(_notion));

    [Fact]
    public async Task CreateUpdateAndArchive_ReachThePage()
    {
        var created = await _writer.CreatePageAsync(
            "ntn", FakeNotion.DatabaseId, new JsonObject { ["Valor"] = new JsonObject { ["number"] = 10 } });
        var id = Guid.Parse(created.GetProperty("id").GetString()!);
        await _writer.UpdatePageAsync("ntn", id, new JsonObject { ["Valor"] = new JsonObject { ["number"] = 20 } });
        await _writer.ArchivePageAsync("ntn", id);

        Assert.Equal(20m, FakeNotion.Amount(_notion.Pages[id]));
        Assert.Empty(_notion.LivePages);
        Assert.Equal(["POST pages", $"PATCH pages/{id}", $"PATCH pages/{id}"], _notion.Requests);
    }

    [Theory]
    [InlineData(429, NotionErrorKind.RateLimited)]
    [InlineData(409, NotionErrorKind.Busy)]
    [InlineData(500, NotionErrorKind.Uncertain)]
    [InlineData(503, NotionErrorKind.Uncertain)]
    [InlineData(401, NotionErrorKind.AccessDenied)]
    [InlineData(403, NotionErrorKind.AccessDenied)]
    [InlineData(404, NotionErrorKind.NotFound)]
    [InlineData(400, NotionErrorKind.Rejected)]
    public async Task Failures_AreClassified(int status, NotionErrorKind expected)
    {
        _notion.Before = _ =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)status);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
            return Task.FromResult<HttpResponseMessage?>(response);
        };

        var error = await Assert.ThrowsAsync<NotionApiException>(() => _writer.GetPageAsync("ntn", Guid.NewGuid()));

        Assert.Equal(expected, error.Kind);
        Assert.Equal(status, error.StatusCode);
        Assert.Equal(status == 429 ? TimeSpan.FromSeconds(7) : null, error.RetryAfter);
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(TaskCanceledException))]
    public async Task NetworkFailures_AreUncertain(Type exception)
    {
        _notion.After = _ => throw (Exception)Activator.CreateInstance(exception)!;

        var error = await Assert.ThrowsAsync<NotionApiException>(() => _writer.ArchivePageAsync("ntn", _notion.AddPage("x", 1)));

        Assert.Equal(NotionErrorKind.Uncertain, error.Kind);
    }

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false)
        {
            BaseAddress = new Uri("https://api.notion.com/v1/"),
        };
    }
}
