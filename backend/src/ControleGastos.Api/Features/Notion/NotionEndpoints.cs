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
            foreach (var entity in NotionEntity.All)
            {
                var binding = current.Binding(entity);
                if (binding.PushEnabled)
                {
                    await outbox.ResumeAsync(user.GetRequiredUserId(), entity, ct);
                    signal.Notify();
                }

                schemaCache.Invalidate(user.GetRequiredUserId(), binding.DatabaseId);
            }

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
            foreach (var entity in NotionEntity.All)
            {
                await outbox.PauseAsync(user.GetRequiredUserId(), entity, ct);
            }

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
            CancellationToken ct,
            string entity = NotionEntity.Transaction) =>
        {
            if (!NotionEntity.All.Contains(entity))
            {
                return UnknownEntity();
            }

            var rawId = (request.DatabaseId ?? string.Empty).Trim();
            if (!Guid.TryParse(rawId, out var parsed))
            {
                return Results.BadRequest(new { message = "Selecione uma base do Notion." });
            }

            var normalizedId = parsed.ToString("D");
            var notion = (await store.LoadAsync(user.GetRequiredUserId(), ct)).Notion;

            // A shared database would be imported twice, so choosing it here releases it there.
            var other = entity == NotionEntity.Loan ? NotionEntity.Transaction : NotionEntity.Loan;
            var otherReleased = string.Equals(
                notion.Binding(other).DatabaseId, normalizedId, StringComparison.OrdinalIgnoreCase);
            if (otherReleased)
            {
                notion = notion.With(other, new NotionBinding());
            }

            var current = notion.Binding(entity);
            var changedDatabase = !string.Equals(current.DatabaseId, normalizedId, StringComparison.OrdinalIgnoreCase);

            await store.SaveNotionAsync(
                user.GetRequiredUserId(),
                notion.With(entity, current with
                {
                    DatabaseId = normalizedId,
                    DatabaseName = string.IsNullOrWhiteSpace(request.DatabaseName)
                        ? current.DatabaseName
                        : request.DatabaseName.Trim(),
                    ColumnMapping = changedDatabase ? null : current.ColumnMapping,

                    // Sending needs a mapping, and the new database has none yet.
                    PushEnabled = !changedDatabase && current.PushEnabled,
                }),
                ct);

            if (otherReleased)
            {
                await outbox.PauseAsync(user.GetRequiredUserId(), other, ct);
            }

            if (changedDatabase)
            {
                await outbox.PauseAsync(user.GetRequiredUserId(), entity, ct);
                await outbox.MoveToDatabaseAsync(user.GetRequiredUserId(), entity, normalizedId, ct);
                schemaCache.Invalidate(user.GetRequiredUserId(), normalizedId);
            }

            return Results.Ok(new
            {
                databaseId = normalizedId,
                databaseName = request.DatabaseName?.Trim(),
                mappingCleared = changedDatabase,
                pushDisabled = changedDatabase && current.PushEnabled,
                otherReleased,
                message = otherReleased
                    ? entity == NotionEntity.Loan
                        ? "Base de empréstimos salva. Ela estava em Movimentações, que ficou sem base: escolha outra lá."
                        : "Base de movimentações salva. Ela estava em Empréstimos, que ficou sem base: escolha outra lá."
                    : changedDatabase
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
            CancellationToken ct,
            string entity = NotionEntity.Transaction) =>
        {
            if (!NotionEntity.All.Contains(entity))
            {
                return UnknownEntity();
            }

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
            if (entity == NotionEntity.Loan)
            {
                result = result with { SuggestedMapping = NotionPageParser.SuggestLoanMapping(result.Properties) };
            }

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
            CancellationToken ct,
            string entity = NotionEntity.Transaction) =>
        {
            if (!NotionEntity.All.Contains(entity))
            {
                return UnknownEntity();
            }

            if (string.IsNullOrWhiteSpace(request.DescriptionPropertyId) ||
                string.IsNullOrWhiteSpace(request.DatePropertyId) ||
                string.IsNullOrWhiteSpace(request.AmountPropertyId))
            {
                return Results.BadRequest(new
                {
                    message = "Mapeie as colunas obrigatórias: Descrição, Data e Valor.",
                });
            }

            var isLoan = entity == NotionEntity.Loan;
            var normalizedMapping = new NotionColumnMapping(
                DescriptionPropertyId: request.DescriptionPropertyId.Trim(),
                DatePropertyId: request.DatePropertyId.Trim(),
                AmountPropertyId: request.AmountPropertyId.Trim(),
                TypePropertyId: isLoan ? null : TrimToNull(request.TypePropertyId),
                BankPropertyId: TrimToNull(request.BankPropertyId),
                CategoryPropertyId: TrimToNull(request.CategoryPropertyId),
                IncomeTypeValues: isLoan ? null : request.IncomeTypeValues?
                    .Select(v => v.Trim())
                    .Where(v => !string.IsNullOrEmpty(v))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                PersonPropertyId: isLoan ? TrimToNull(request.PersonPropertyId) : null,
                StatusPropertyId: isLoan ? TrimToNull(request.StatusPropertyId) : null,
                PaymentMethodPropertyId: isLoan ? TrimToNull(request.PaymentMethodPropertyId) : null);

            var notion = (await store.LoadAsync(user.GetRequiredUserId(), ct)).Notion;
            var binding = notion.Binding(entity);
            await store.SaveNotionAsync(
                user.GetRequiredUserId(),
                notion.With(entity, binding with { ColumnMapping = normalizedMapping }),
                ct);
            schemaCache.Invalidate(user.GetRequiredUserId(), binding.DatabaseId);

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
            CancellationToken ct,
            string entity = NotionEntity.Transaction) =>
        {
            if (!NotionEntity.All.Contains(entity))
            {
                return UnknownEntity();
            }

            var notion = (await store.LoadAsync(user.GetRequiredUserId(), ct)).Notion;
            var token = protector.Unprotect(user.GetRequiredUserId(), notion.EncryptedToken);
            if (string.IsNullOrWhiteSpace(token))
            {
                return Results.BadRequest(new
                {
                    message = "Conecte sua integração do Notion em Configurações antes de sincronizar.",
                });
            }

            var result = await syncService.PullAsync(user.GetRequiredUserId(), token, entity, ct);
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

    internal static IResult UnknownEntity() =>
        Results.BadRequest(new { message = "Use 'transaction' ou 'loan' em entity." });

    private static string? TrimToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
