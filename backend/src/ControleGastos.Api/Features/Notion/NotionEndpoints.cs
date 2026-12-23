using ControleGastos.Api.Common.Security;

namespace ControleGastos.Api.Features.Notion;

public static class NotionEndpoints
{
    public static RouteGroupBuilder MapNotionEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/integrations/notion/test", async (
            NotionTokenRequest request,
            INotionApiClient notionClient,
            CancellationToken ct) =>
        {
            var result = await notionClient.TestTokenAsync(request.Token ?? string.Empty, ct);
            return Results.Ok(result);
        })
        .WithName("TestNotionConnection");

        api.MapPost("/integrations/notion/connect", async (
            NotionTokenRequest request,
            INotionApiClient notionClient,
            IAppStateStore stateStore,
            ISecretProtector protector,
            CancellationToken ct) =>
        {
            var token = (request.Token ?? string.Empty).Trim();
            var check = await notionClient.TestTokenAsync(token, ct);
            if (!check.Ok)
            {
                return Results.Ok(check);
            }

            var current = await stateStore.LoadAsync(ct);
            var protectedToken = protector.Protect(token);
            await stateStore.SaveAsync(
                current with
                {
                    EncryptedNotionToken = protectedToken,
                    NotionWorkspaceName = check.WorkspaceName,
                    NotionDatabaseName = check.DatabaseName ?? current.NotionDatabaseName,
                },
                ct);

            var workspace = check.WorkspaceName ?? "Notion";
            return Results.Ok(new NotionConnectionResponse(
                Ok: true,
                Message: $"Notion conectado com sucesso ao workspace \"{workspace}\".",
                WorkspaceName: check.WorkspaceName,
                DatabaseName: check.DatabaseName ?? current.NotionDatabaseName));
        })
        .WithName("ConnectNotion");

        api.MapDelete("/integrations/notion", async (
            IAppStateStore stateStore,
            CancellationToken ct) =>
        {
            var current = await stateStore.LoadAsync(ct);
            await stateStore.SaveAsync(
                current with
                {
                    EncryptedNotionToken = null,
                    NotionWorkspaceName = null,
                    NotionDatabaseId = null,
                    NotionDatabaseName = null,
                    NotionColumnMapping = null,
                },
                ct);

            return Results.Ok(new NotionConnectionResponse(
                Ok: true,
                Message: "A integração com o Notion foi desconectada."));
        })
        .WithName("DisconnectNotion");

        api.MapPost("/integrations/notion/databases", async (
            IAppStateStore stateStore,
            ISecretProtector protector,
            INotionApiClient notionClient,
            CancellationToken ct) =>
        {
            var state = await stateStore.LoadAsync(ct);
            var token = protector.Unprotect(state.EncryptedNotionToken);
            if (string.IsNullOrWhiteSpace(token))
            {
                return Results.BadRequest(new
                {
                    message = "Conecte sua integração do Notion em Configurações antes de listar as bases.",
                });
            }

            var result = await notionClient.ListDatabasesAsync(token, ct);
            return result.Ok
                ? Results.Ok(result)
                : Results.BadRequest(new { message = result.Message });
        })
        .WithName("ListNotionDatabases");

        api.MapPut("/integrations/notion/database", async (
            SelectNotionDatabaseRequest request,
            IAppStateStore stateStore,
            CancellationToken ct) =>
        {
            var rawId = (request.DatabaseId ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(rawId))
            {
                return Results.BadRequest(new { message = "Selecione uma base do Notion." });
            }

            var normalizedId = Guid.TryParse(rawId, out var parsed) ? parsed.ToString("D") : rawId;
            var current = await stateStore.LoadAsync(ct);
            var changedDatabase = !string.Equals(current.NotionDatabaseId, normalizedId, StringComparison.OrdinalIgnoreCase);

            await stateStore.SaveAsync(
                current with
                {
                    NotionDatabaseId = normalizedId,
                    NotionDatabaseName = string.IsNullOrWhiteSpace(request.DatabaseName)
                        ? current.NotionDatabaseName
                        : request.DatabaseName.Trim(),
                    NotionColumnMapping = changedDatabase ? null : current.NotionColumnMapping,
                },
                ct);

            return Results.Ok(new
            {
                databaseId = normalizedId,
                databaseName = request.DatabaseName?.Trim(),
                mappingCleared = changedDatabase,
                message = changedDatabase
                    ? "Base do Notion atualizada. Confira o mapeamento de colunas."
                    : "Base do Notion mantida.",
            });
        })
        .WithName("SelectNotionDatabase");

        api.MapGet("/integrations/notion/databases/{id}/properties", async (
            string id,
            IAppStateStore stateStore,
            ISecretProtector protector,
            INotionApiClient notionClient,
            CancellationToken ct) =>
        {
            var state = await stateStore.LoadAsync(ct);
            var token = protector.Unprotect(state.EncryptedNotionToken);
            if (string.IsNullOrWhiteSpace(token))
            {
                return Results.BadRequest(new
                {
                    message = "Conecte sua integração do Notion em Configurações antes de consultar as colunas.",
                });
            }

            var result = await notionClient.GetDatabasePropertiesAsync(token, id.Trim(), ct);
            return result.Ok
                ? Results.Ok(result)
                : Results.BadRequest(new { message = result.Message });
        })
        .WithName("GetNotionDatabaseProperties");

        api.MapPut("/integrations/notion/mapping", async (
            NotionColumnMapping request,
            IAppStateStore stateStore,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.DescriptionPropertyId) ||
                string.IsNullOrWhiteSpace(request.DatePropertyId) ||
                string.IsNullOrWhiteSpace(request.AmountPropertyId))
            {
                return Results.BadRequest(new
                {
                    message = "Mapeie as colunas obrigatórias: Descrição, Data e Valor.",
                });
            }

            var normalizedMapping = new NotionColumnMapping(
                DescriptionPropertyId: request.DescriptionPropertyId.Trim(),
                DatePropertyId: request.DatePropertyId.Trim(),
                AmountPropertyId: request.AmountPropertyId.Trim(),
                TypePropertyId: string.IsNullOrWhiteSpace(request.TypePropertyId) ? null : request.TypePropertyId.Trim(),
                BankPropertyId: string.IsNullOrWhiteSpace(request.BankPropertyId) ? null : request.BankPropertyId.Trim(),
                CategoryPropertyId: string.IsNullOrWhiteSpace(request.CategoryPropertyId) ? null : request.CategoryPropertyId.Trim(),
                IncomeTypeValues: request.IncomeTypeValues?
                    .Select(v => v.Trim())
                    .Where(v => !string.IsNullOrEmpty(v))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList());

            var current = await stateStore.LoadAsync(ct);
            await stateStore.SaveAsync(current with { NotionColumnMapping = normalizedMapping }, ct);

            return Results.Ok(new
            {
                mapping = normalizedMapping,
                message = "Mapeamento de colunas salvo com sucesso.",
            });
        })
        .WithName("SaveNotionColumnMapping");

        api.MapPost("/sync/notion/pull", async (
            IAppStateStore stateStore,
            ISecretProtector protector,
            INotionSyncService syncService,
            CancellationToken ct) =>
        {
            var state = await stateStore.LoadAsync(ct);
            var token = protector.Unprotect(state.EncryptedNotionToken);
            if (string.IsNullOrWhiteSpace(token))
            {
                return Results.BadRequest(new
                {
                    message = "Conecte sua integração do Notion em Configurações antes de sincronizar.",
                });
            }

            var result = await syncService.PullTransactionsAsync(token, ct);
            if (!result.Ok)
            {
                return Results.BadRequest(new { message = result.Message });
            }

            return Results.Ok(new
            {
                message = result.Message,
                readFromNotion = result.ReadFromNotion,
                inserted = result.Inserted,
                ignoredExisting = result.IgnoredExisting,
                skippedInvalid = result.SkippedInvalid,
            });
        })
        .WithName("PullNotionSync");

        return api;
    }
}
