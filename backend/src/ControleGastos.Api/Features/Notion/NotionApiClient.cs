using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace ControleGastos.Api.Features.Notion;

public interface INotionApiClient
{
    Task<NotionConnectionResponse> TestTokenAsync(
        string token,
        CancellationToken cancellationToken = default);

    Task<NotionDatabasesResponse> ListDatabasesAsync(
        string token,
        CancellationToken cancellationToken = default);

    Task<NotionDatabasePropertiesResponse> GetDatabasePropertiesAsync(
        string token,
        string databaseId,
        CancellationToken cancellationToken = default);
}

public sealed class NotionApiClient(IHttpClientFactory httpClientFactory) : INotionApiClient
{
    internal const string NotionVersion = "2022-06-28";

    public async Task<NotionConnectionResponse> TestTokenAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        var trimmed = token.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return new NotionConnectionResponse(
                false,
                "Informe o token de integração do Notion.");
        }

        try
        {
            var client = httpClientFactory.CreateClient("Notion");
            using var request = new HttpRequestMessage(HttpMethod.Get, "users/me");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", trimmed);
            request.Headers.Add("Notion-Version", NotionVersion);

            using var response = await client.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return new NotionConnectionResponse(
                    false,
                    response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden
                        ? "Token do Notion inválido ou sem permissão de acesso."
                        : $"O Notion respondeu com erro ({(int)response.StatusCode}).");
            }

            string? workspaceName = null;
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            if (doc.RootElement.TryGetProperty("bot", out var bot) &&
                bot.TryGetProperty("workspace_name", out var ws) &&
                ws.ValueKind == JsonValueKind.String)
            {
                workspaceName = ws.GetString();
            }
            else if (doc.RootElement.TryGetProperty("name", out var nameEl) &&
                     nameEl.ValueKind == JsonValueKind.String)
            {
                workspaceName = nameEl.GetString();
            }

            var label = string.IsNullOrWhiteSpace(workspaceName) ? "Notion" : workspaceName;
            return new NotionConnectionResponse(
                Ok: true,
                Message: $"Conexão validada com o workspace \"{label}\".",
                WorkspaceName: label);
        }
        catch (Exception)
        {
            return new NotionConnectionResponse(
                false,
                "Não foi possível alcançar a API do Notion. Verifique sua conexão e tente novamente.");
        }
    }

    public async Task<NotionDatabasesResponse> ListDatabasesAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        var databases = new List<NotionDatabaseSummary>();
        string? startCursor = null;

        try
        {
            var client = httpClientFactory.CreateClient("Notion");

            while (true)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "search");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Add("Notion-Version", NotionVersion);

                var bodyJson = startCursor is null
                    ? """{"filter":{"value":"database","property":"object"},"page_size":100}"""
                    : JsonSerializer.Serialize(new
                    {
                        filter = new { value = "database", property = "object" },
                        page_size = 100,
                        start_cursor = startCursor,
                    });
                request.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");

                using var response = await client.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    var code = (int)response.StatusCode;
                    return new NotionDatabasesResponse(
                        false,
                        code is 401 or 403
                            ? "Token do Notion inválido ou sem permissão para listar bases."
                            : $"O Notion respondeu com erro ({code}) ao listar as bases.",
                        []);
                }

                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                var root = doc.RootElement;

                if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in results.EnumerateArray())
                    {
                        if (!item.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String)
                        {
                            continue;
                        }

                        var id = idEl.GetString() ?? string.Empty;
                        var title = ExtractDatabaseTitle(item);
                        databases.Add(new NotionDatabaseSummary(id, title));
                    }
                }

                var hasMore = root.TryGetProperty("has_more", out var hm) && hm.ValueKind == JsonValueKind.True;
                startCursor = hasMore && root.TryGetProperty("next_cursor", out var nc) && nc.ValueKind == JsonValueKind.String
                    ? nc.GetString()
                    : null;

                if (!hasMore || string.IsNullOrEmpty(startCursor))
                {
                    break;
                }
            }

            return new NotionDatabasesResponse(true, $"{databases.Count} base(s) encontrada(s).", databases);
        }
        catch (Exception)
        {
            return new NotionDatabasesResponse(
                false,
                "Não foi possível listar as bases do Notion. Verifique sua conexão e tente novamente.",
                []);
        }
    }

    public async Task<NotionDatabasePropertiesResponse> GetDatabasePropertiesAsync(
        string token,
        string databaseId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("Notion");
            using var request = new HttpRequestMessage(HttpMethod.Get, $"databases/{databaseId}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("Notion-Version", NotionVersion);

            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var code = (int)response.StatusCode;
                return new NotionDatabasePropertiesResponse(
                    false,
                    code is 401 or 403 or 404
                        ? "Base do Notion não encontrada ou sem permissão."
                        : $"O Notion respondeu com erro ({code}) ao ler as colunas da base.",
                    [],
                    ErrorStatusCode: code);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = doc.RootElement;

            var properties = new List<NotionPropertyInfo>();
            if (root.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in props.EnumerateObject())
                {
                    var val = prop.Value;
                    var id = val.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                        ? idEl.GetString() ?? prop.Name
                        : prop.Name;
                    var name = val.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                        ? nameEl.GetString() ?? prop.Name
                        : prop.Name;
                    var type = val.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
                        ? typeEl.GetString() ?? "unknown"
                        : "unknown";
                    var options = ExtractSelectOptions(val, type);

                    properties.Add(new NotionPropertyInfo(id, name, type, options));
                }
            }

            var suggested = NotionPageParser.SuggestMapping(properties);
            return new NotionDatabasePropertiesResponse(
                true,
                $"{properties.Count} coluna(s) encontrada(s).",
                properties,
                suggested);
        }
        catch (Exception)
        {
            return new NotionDatabasePropertiesResponse(
                false,
                "Não foi possível consultar as colunas da base no Notion.",
                []);
        }
    }

    private static string ExtractDatabaseTitle(JsonElement db)
    {
        if (!db.TryGetProperty("title", out var titleArr) || titleArr.ValueKind != JsonValueKind.Array)
        {
            return "Base sem título";
        }

        var sb = new StringBuilder();
        foreach (var part in titleArr.EnumerateArray())
        {
            if (part.TryGetProperty("plain_text", out var pt) && pt.ValueKind == JsonValueKind.String)
            {
                sb.Append(pt.GetString());
            }
        }

        var text = sb.ToString().Trim();
        return string.IsNullOrEmpty(text) ? "Base sem título" : text;
    }

    private static IReadOnlyList<string> ExtractSelectOptions(JsonElement prop, string type)
    {
        if (type is not ("select" or "status" or "multi_select"))
        {
            return [];
        }

        if (!prop.TryGetProperty(type, out var container) ||
            container.ValueKind != JsonValueKind.Object ||
            !container.TryGetProperty("options", out var optionsEl) ||
            optionsEl.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var options = new List<string>();
        foreach (var opt in optionsEl.EnumerateArray())
        {
            if (opt.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
            {
                var name = nameEl.GetString()?.Trim();
                if (!string.IsNullOrEmpty(name))
                {
                    options.Add(name);
                }
            }
        }

        return options;
    }
}
