using System.Security.Claims;
using ControleGastos.Api.Common.Security;
using ControleGastos.Api.Features.Auth;
using ControleGastos.Api.Features.Settings;

namespace ControleGastos.Api.Features.Notion;

/// <summary>Sending app edits to Notion: switch, queue, conflicts and names.</summary>
public static class NotionOutboxEndpoints
{
    private const int MaxPageSize = 100;

    public static RouteGroupBuilder MapNotionOutboxEndpoints(this RouteGroupBuilder api)
    {
        api.MapPut("/integrations/notion/push", async (
            NotionPushRequest request,
            IUserSettingsStore store,
            INotionOutboxRepository outbox,
            NotionOutboxSignal signal,
            ISecretProtector protector,
            ClaimsPrincipal user,
            CancellationToken ct,
            string entity = NotionEntity.Transaction) =>
        {
            if (!NotionEntity.All.Contains(entity))
            {
                return NotionEndpoints.UnknownEntity();
            }

            var userId = user.GetRequiredUserId();
            var notion = (await store.LoadAsync(userId, ct)).Notion;
            var binding = notion.Binding(entity);
            var ready = !string.IsNullOrEmpty(binding.DatabaseId) &&
                binding.ColumnMapping is not null &&
                !string.IsNullOrWhiteSpace(protector.Unprotect(userId, notion.EncryptedToken));
            if (request.Enabled && !ready)
            {
                return Results.BadRequest(new
                {
                    message = "Conecte o Notion, escolha a base e salve o mapeamento de colunas antes de ativar o envio.",
                });
            }

            await store.SaveNotionAsync(userId, notion.With(entity, binding with { PushEnabled = request.Enabled }), ct);
            if (request.Enabled)
            {
                await outbox.ResumeAsync(userId, entity, ct);
                signal.Notify();
            }
            else
            {
                await outbox.PauseAsync(userId, entity, ct);
            }

            return Results.Ok(new
            {
                enabled = request.Enabled,
                message = request.Enabled
                    ? "Envio ativado. As próximas alterações do app irão para o Notion."
                    : "Envio desativado. As alterações do app não irão mais para o Notion.",
            });
        })
        .WithName("SetNotionPush");

        api.MapGet("/sync/notion/outbox", async (
            INotionOutboxRepository outbox,
            ClaimsPrincipal user,
            CancellationToken ct,
            int limit = 20,
            int offset = 0) =>
            Results.Ok(await outbox.GetSummaryAsync(
                user.GetRequiredUserId(), Math.Clamp(limit, 1, MaxPageSize), Math.Max(offset, 0), ct)))
        .WithName("GetNotionOutbox");

        api.MapGet("/sync/notion/outbox/{jobId:long}", async (
            long jobId,
            INotionOutboxService service,
            ClaimsPrincipal user,
            CancellationToken ct) =>
            await service.CompareAsync(user.GetRequiredUserId(), jobId, ct) is { } comparison
                ? Results.Ok(comparison)
                : Results.NotFound(new { message = "Item não encontrado na fila." }))
        .WithName("CompareNotionOutboxJob");

        api.MapPost("/sync/notion/outbox/retry", async (
            IUserSettingsStore store,
            INotionOutboxRepository outbox,
            NotionOutboxSignal signal,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var userId = user.GetRequiredUserId();
            var notion = (await store.LoadAsync(userId, ct)).Notion;
            var enabled = NotionEntity.All.Where(entity => notion.Binding(entity).PushEnabled).ToList();
            if (enabled.Count == 0)
            {
                return Results.BadRequest(new { message = "Ative o envio ao Notion antes de tentar novamente." });
            }

            // With sending on, a job is only paused because Notion refused the access.
            var count = await outbox.RetryAsync(userId, enabled, ct);
            signal.Notify();
            return Results.Ok(new { count, message = $"{count} alteração(ões) de volta à fila." });
        })
        .WithName("RetryNotionOutbox");

        api.MapPost("/sync/notion/outbox/{jobId:long}/resolve", async (
            long jobId,
            ResolveNotionConflictRequest request,
            INotionOutboxRepository outbox,
            INotionOutboxService service,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            if (!IsChoice(request.Choice))
            {
                return Results.BadRequest(new { message = "Escolha manter o app ou o Notion." });
            }

            var userId = user.GetRequiredUserId();
            if (await outbox.GetJobAsync(userId, jobId, ct) is null)
            {
                return Results.NotFound(new { message = "Item não encontrado na fila." });
            }

            return ToResult(await service.ResolveAsync(userId, jobId, request.Choice, ct));
        })
        .WithName("ResolveNotionConflict");

        api.MapGet("/sync/notion/names", async (
            INotionOutboxService service,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var result = await service.ListNameDifferencesAsync(user.GetRequiredUserId(), ct);
            return result.Ok
                ? Results.Ok(result.Items)
                : Results.BadRequest(new { message = result.Message });
        })
        .WithName("ListNotionNameDifferences");

        api.MapPost("/sync/notion/names", async (
            ApplyNotionNamesRequest request,
            INotionOutboxService service,
            ClaimsPrincipal user,
            CancellationToken ct) =>
            !IsChoice(request.Choice) || request.Items is not { Count: > 0 }
                ? Results.BadRequest(new { message = "Selecione os nomes e a direção." })
                : ToResult(await service.ApplyNamesAsync(user.GetRequiredUserId(), request, ct)))
        .WithName("ApplyNotionNames");

        api.MapPost("/sync/notion/icons", async (
            INotionOutboxService service,
            ClaimsPrincipal user,
            CancellationToken ct) =>
            ToResult(await service.QueueIconsAsync(user.GetRequiredUserId(), ct)))
        .WithName("QueueNotionIcons");

        return api;
    }

    private static bool IsChoice(string? choice) =>
        choice is NotionOutboxService.AppWins or NotionOutboxService.NotionWins;

    private static IResult ToResult(NotionActionResult result) => result.Ok
        ? Results.Ok(new { message = result.Message })
        : Results.Conflict(new { message = result.Message });
}
