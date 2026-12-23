using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace ControleGastos.Api.Features.Notion;

internal static class NotionDatabaseReader
{
    public static async Task<(bool Ok, string? Error, List<ParsedNotionTransaction> Pages)> FetchAllDatabasePagesAsync(
        HttpClient client,
        string token,
        string databaseId,
        CancellationToken cancellationToken,
        NotionColumnMapping? mapping = null)
    {
        var pages = new List<ParsedNotionTransaction>();
        string? startCursor = null;
        var mappingValidated = false;

        try
        {
            while (true)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, $"databases/{databaseId}/query");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Add("Notion-Version", NotionApiClient.NotionVersion);

                var bodyJson = startCursor is null
                    ? """{"page_size":100}"""
                    : JsonSerializer.Serialize(new { page_size = 100, start_cursor = startCursor });
                request.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");

                using var response = await client.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    var code = (int)response.StatusCode;
                    var msg = code switch
                    {
                        401 => "Token do Notion inválido ou expirado.",
                        403 or 404 => "Base do Notion não encontrada ou sem permissão. Compartilhe a base com sua integração interna no Notion.",
                        _ => $"A API do Notion retornou erro ({code}) ao consultar a base.",
                    };
                    return (false, msg, pages);
                }

                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                var root = doc.RootElement;

                if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in results.EnumerateArray())
                    {
                        if (mapping is not null && !mappingValidated)
                        {
                            var missing = NotionPageParser.FindMissingMappedColumns(item, mapping);
                            if (missing.Count > 0)
                            {
                                return (
                                    false,
                                    "Uma ou mais colunas mapeadas não existem mais na base do Notion. Atualize o mapeamento em Configurações.",
                                    pages);
                            }

                            mappingValidated = true;
                        }

                        var parsed = NotionPageParser.ParsePage(item, mapping);
                        if (parsed is not null)
                        {
                            pages.Add(parsed);
                        }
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

            return (true, null, pages);
        }
        catch (Exception)
        {
            return (false, "Não foi possível consultar a API do Notion. Verifique sua conexão e tente novamente.", pages);
        }
    }
}
