using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ControleGastos.Api.Features.Notion;

public enum NotionErrorKind
{
    /// <summary>429: nothing was done.</summary>
    RateLimited,

    /// <summary>409: nothing was done, and trying again may work.</summary>
    Busy,

    /// <summary>5xx, timeout or network: the request may have been applied.</summary>
    Uncertain,

    /// <summary>401 or 403.</summary>
    AccessDenied,

    NotFound,

    /// <summary>Any other 4xx: trying again gives the same answer.</summary>
    Rejected,
}

/// <summary>Carries no response body, token or transaction data, so it is safe to log.</summary>
public sealed class NotionApiException(
    NotionErrorKind kind,
    int? statusCode = null,
    TimeSpan? retryAfter = null) : Exception($"Notion: {kind} ({statusCode?.ToString(CultureInfo.InvariantCulture) ?? "sem resposta"})")
{
    public NotionErrorKind Kind { get; } = kind;
    public int? StatusCode { get; } = statusCode;
    public TimeSpan? RetryAfter { get; } = retryAfter;

    public static NotionErrorKind Classify(int statusCode) => statusCode switch
    {
        429 => NotionErrorKind.RateLimited,
        409 => NotionErrorKind.Busy,
        401 or 403 => NotionErrorKind.AccessDenied,
        404 => NotionErrorKind.NotFound,
        >= 500 => NotionErrorKind.Uncertain,
        _ => NotionErrorKind.Rejected,
    };
}

/// <summary>Reads and writes single pages. Every failure is a <see cref="NotionApiException"/>.</summary>
public interface INotionPageWriter
{
    Task<JsonElement> GetPageAsync(string token, Guid pageId, CancellationToken cancellationToken = default);

    Task<JsonElement> CreatePageAsync(
        string token,
        string databaseId,
        JsonObject properties,
        JsonObject? icon = null,
        CancellationToken cancellationToken = default);

    Task<JsonElement> UpdatePageAsync(
        string token,
        Guid pageId,
        JsonObject properties,
        JsonObject? icon = null,
        CancellationToken cancellationToken = default);

    Task ArchivePageAsync(string token, Guid pageId, CancellationToken cancellationToken = default);

    /// <summary>Pages created from that moment on, oldest first.</summary>
    Task<IReadOnlyList<JsonElement>> FindPagesCreatedSinceAsync(
        string token,
        string databaseId,
        DateTimeOffset since,
        CancellationToken cancellationToken = default);
}

public sealed class NotionPageWriter(IHttpClientFactory httpClientFactory) : INotionPageWriter
{
    public Task<JsonElement> GetPageAsync(string token, Guid pageId, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Get, $"pages/{pageId:D}", token, body: null, cancellationToken);

    public Task<JsonElement> CreatePageAsync(
        string token,
        string databaseId,
        JsonObject properties,
        JsonObject? icon = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "pages",
            token,
            WithIcon(
                new JsonObject
                {
                    ["parent"] = new JsonObject { ["database_id"] = databaseId },
                    ["properties"] = properties,
                },
                icon),
            cancellationToken);

    public Task<JsonElement> UpdatePageAsync(
        string token,
        Guid pageId,
        JsonObject properties,
        JsonObject? icon = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Patch,
            $"pages/{pageId:D}",
            token,
            WithIcon(new JsonObject { ["properties"] = properties }, icon),
            cancellationToken);

    public Task ArchivePageAsync(string token, Guid pageId, CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Patch,
            $"pages/{pageId:D}",
            token,
            new JsonObject { ["archived"] = true },
            cancellationToken);

    public async Task<IReadOnlyList<JsonElement>> FindPagesCreatedSinceAsync(
        string token,
        string databaseId,
        DateTimeOffset since,
        CancellationToken cancellationToken = default)
    {
        var pages = new List<JsonElement>();
        string? cursor = null;
        do
        {
            var body = new JsonObject
            {
                ["page_size"] = 100,
                ["filter"] = new JsonObject
                {
                    ["timestamp"] = "created_time",
                    ["created_time"] = new JsonObject
                    {
                        ["on_or_after"] = since.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    },
                },
                ["sorts"] = new JsonArray(
                    new JsonObject { ["timestamp"] = "created_time", ["direction"] = "ascending" }),
            };
            if (cursor is not null)
            {
                body["start_cursor"] = cursor;
            }

            var result = await SendAsync(
                HttpMethod.Post, $"databases/{databaseId}/query", token, body, cancellationToken);
            if (result.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
            {
                pages.AddRange(results.EnumerateArray());
            }

            cursor = result.TryGetProperty("has_more", out var more) && more.ValueKind == JsonValueKind.True &&
                result.TryGetProperty("next_cursor", out var next)
                    ? next.GetString()
                    : null;
        }
        while (!string.IsNullOrEmpty(cursor));

        return pages;
    }

    private static JsonObject WithIcon(JsonObject body, JsonObject? icon)
    {
        if (icon is not null)
        {
            body["icon"] = icon;
        }

        return body;
    }

    private async Task<JsonElement> SendAsync(
        HttpMethod method,
        string path,
        string token,
        JsonObject? body,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("Notion-Version", NotionApiClient.NotionVersion);
            if (body is not null)
            {
                request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            }

            var client = httpClientFactory.CreateClient("Notion");
            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                throw new NotionApiException(
                    NotionApiException.Classify(status), status, ReadRetryAfter(response));
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return document.RootElement.Clone();
        }
        catch (Exception ex) when (
            ex is HttpRequestException or IOException or JsonException ||
            (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new NotionApiException(NotionErrorKind.Uncertain);
        }
    }

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.TooManyRequests || response.Headers.RetryAfter is not { } header)
        {
            return null;
        }

        var delay = header.Delta ?? header.Date - DateTimeOffset.UtcNow;
        return delay > TimeSpan.Zero ? delay : null;
    }
}
