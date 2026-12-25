using System.Security.Claims;
using ControleGastos.Api.Common.Security;
using ControleGastos.Api.Features.Auth;
using ControleGastos.Api.Features.Settings;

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
            IUserSettingsStore store,
            INotionOutboxRepository outbox,
            NotionOutboxSignal signal,
            NotionSchemaCache schemaCache,
            ClaimsPrincipal user,
            ISecretProtector protector,
            CancellationToken ct) =>
        {
            var token = (request.Token ?? string.Empty).Trim();
            var check = await notionClient.TestTokenAsync(token, ct);
            if (!check.Ok)
            {
                return Results.Ok(check);
            }

            var current = (await store.LoadAsync(user.GetRequiredUserId(), ct)).Notion;
            var protectedToken = protector.Protect(user.GetRequiredUserId(), token);
            await store.SaveNotionAsync(
                user.GetRequiredUserId(),
                current with
                {
                    EncryptedToken = protectedToken,
                    WorkspaceName = check.WorkspaceName,
                    DatabaseName = check.DatabaseName ?? current.DatabaseName,
                },
                ct);

            // A new token replaces one that Notion may have refused.
            if (current.PushEnabled)
            {
                await outbox.ResumeAsync(user.GetRequiredUserId(), ct);
                signal.Notify();
            }

            schemaCache.Invalidate(user.GetRequiredUserId(), current.DatabaseId);

            var workspace = check.WorkspaceName ?? "Notion";
            return Results.Ok(new NotionConnectionResponse(
                Ok: true,
                Message: $"Notion conectado com sucesso ao workspace \"{workspace}\".",
                WorkspaceName: check.WorkspaceName,
                DatabaseName: check.DatabaseName ?? current.DatabaseName));
        })
        .WithName("ConnectNotion");

        api.MapDelete("/integrations/notion", async (
            IUserSettingsStore store,
            INotionOutboxRepository outbox,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            await store.SaveNotionAsync(
                user.GetRequiredUserId(),
                new NotionState(),
                ct);
            await outbox.PauseAsync(user.GetRequiredUserId(), ct);

            return Results.Ok(new NotionConnectionResponse(
                Ok: true,
                Message: "A integração com o Notion foi desconectada."));
        })
        .WithName("DisconnectNotion");

        api.MapPost("/integrations/notion/databases", async (
            IUserSettingsStore store,
            ClaimsPrincipal user,
            ISecretProtector protector,
            INotionApiClient notionClient,
            CancellationToken ct) =>
        {
            var notion = (await store.LoadAsync(user.GetRequiredUserId(), ct)).Notion;
            var token = protector.Unprotect(user.GetRequiredUserId(), notion.EncryptedToken);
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
            IUserSettingsStore store,
            INotionOutboxRepository outbox,
            NotionSchemaCache schemaCache,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var rawId = (request.DatabaseId ?? string.Empty).Trim();
            if (!Guid.TryParse(rawId, out var parsed))
            {
                return Results.BadRequest(new { message = "Selecione uma base do Notion." });
            }

            var normalizedId = parsed.ToString("D");
            var current = (await store.LoadAsync(user.GetRequiredUserId(), ct)).Notion;
            var changedDatabase = !string.Equals(current.DatabaseId, normalizedId, StringComparison.OrdinalIgnoreCase);

            await store.SaveNotionAsync(
                user.GetRequiredUserId(),
                current with
                {
                    DatabaseId = normalizedId,
                    DatabaseName = string.IsNullOrWhiteSpace(request.DatabaseName)
                        ? current.DatabaseName
                        : request.DatabaseName.Trim(),
                    ColumnMapping = changedDatabase ? null : current.ColumnMapping,

                    // Sending needs a mapping, and the new database has none yet.
                    PushEnabled = !changedDatabase && current.PushEnabled,
                },
                ct);

            if (changedDatabase)
            {
                await outbox.PauseAsync(user.GetRequiredUserId(), ct);
                await outbox.MoveToDatabaseAsync(user.GetRequiredUserId(), normalizedId, ct);
                schemaCache.Invalidate(user.GetRequiredUserId(), normalizedId);
            }

            return Results.Ok(new
            {
                databaseId = normalizedId,
                databaseName = request.DatabaseName?.Trim(),
                mappingCleared = changedDatabase,
                pushDisabled = changedDatabase && current.PushEnabled,
                message = changedDatabase
                    ? current.PushEnabled
                        ? "Base do Notion atualizada. Salve o mapeamento de colunas e ative o envio novamente."
                        : "Base do Notion atualizada. Confira o mapeamento de colunas."
                    : "Base do Notion mantida.",
            });
        })
        .WithName("SelectNotionDatabase");

        api.MapGet("/integrations/notion/databases/{id}/properties", async (
            string id,
            IUserSettingsStore store,
            ClaimsPrincipal user,
            ISecretProtector protector,
            INotionApiClient notionClient,
            CancellationToken ct) =>
        {
            // The id goes into the Notion API path, so only a GUID is accepted.
            if (!Guid.TryParse(id, out var databaseId))
            {
                return Results.BadRequest(new { message = "Identificador da base do Notion inválido." });
            }

            var notion = (await store.LoadAsync(user.GetRequiredUserId(), ct)).Notion;
            var token = protector.Unprotect(user.GetRequiredUserId(), notion.EncryptedToken);
            if (string.IsNullOrWhiteSpace(token))
            {
                return Results.BadRequest(new
                {
                    message = "Conecte sua integração do Notion em Configurações antes de consultar as colunas.",
                });
            }

            var result = await notionClient.GetDatabasePropertiesAsync(token, databaseId.ToString("D"), ct);
            return result.Ok
                ? Results.Ok(result)
                : Results.BadRequest(new { message = result.Message });
        })
        .WithName("GetNotionDatabaseProperties");

        api.MapPut("/integrations/notion/mapping", async (
            NotionColumnMapping request,
            IUserSettingsStore store,
            NotionSchemaCache schemaCache,
            ClaimsPrincipal user,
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

            var current = (await store.LoadAsync(user.GetRequiredUserId(), ct)).Notion;
            await store.SaveNotionAsync(user.GetRequiredUserId(), current with { ColumnMapping = normalizedMapping }, ct);
            schemaCache.Invalidate(user.GetRequiredUserId(), current.DatabaseId);

            return Results.Ok(new
            {
                mapping = normalizedMapping,
                message = "Mapeamento de colunas salvo com sucesso.",
            });
        })
        .WithName("SaveNotionColumnMapping");

        api.MapPost("/sync/notion/pull", async (
            IUserSettingsStore store,
            ClaimsPrincipal user,
            ISecretProtector protector,
            INotionSyncService syncService,
            CancellationToken ct) =>
        {
            var notion = (await store.LoadAsync(user.GetRequiredUserId(), ct)).Notion;
            var token = protector.Unprotect(user.GetRequiredUserId(), notion.EncryptedToken);
            if (string.IsNullOrWhiteSpace(token))
            {
                return Results.BadRequest(new
                {
                    message = "Conecte sua integração do Notion em Configurações antes de sincronizar.",
                });
            }

            var result = await syncService.PullTransactionsAsync(user.GetRequiredUserId(), token, ct);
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

        api.MapNotionOutboxEndpoints();

        return api;
    }
}
