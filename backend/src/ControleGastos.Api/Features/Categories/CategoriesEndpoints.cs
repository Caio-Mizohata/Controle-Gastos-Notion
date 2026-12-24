using System.Security.Claims;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Auth;

namespace ControleGastos.Api.Features.Categories;

public static class CategoriesEndpoints
{
    public static RouteGroupBuilder MapCategoriesEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/categories", async (ICategoriesRepository repo, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var items = await repo.ListAsync(user.GetRequiredUserId(), ct);
            return Results.Ok(items);
        })
        .WithName("GetCategories");

        api.MapGet("/categories/summary", async (
            ICategoriesRepository repo,
            DateOnly? start,
            DateOnly? end,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var period = PeriodCalculator.GetPeriodRange(DateOnly.FromDateTime(DateTime.Today));
            var items = await repo.ListSummaryAsync(user.GetRequiredUserId(), start ?? period.Start, end ?? period.End, ct);
            return Results.Ok(items);
        })
        .WithName("GetCategoriesSummary");

        api.MapPost("/categories", async (
            UpsertCategoryRequest request,
            ICategoriesRepository repo,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var (command, error) = ValidateAndBuildCommand(request);
            if (error is not null || command is null)
            {
                return Results.BadRequest(new { message = error });
            }

            var result = await repo.CreateAsync(user.GetRequiredUserId(), command, ct);
            return result.Status switch
            {
                CategoryWriteStatus.Conflict => Results.Conflict(new { message = result.Error }),
                _ => Results.Created($"/api/categories/{result.Category!.Id}", result.Category),
            };
        })
        .WithName("CreateCategory");

        api.MapPut("/categories/{id}", async (
            string id,
            UpsertCategoryRequest request,
            ICategoriesRepository repo,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var (command, error) = ValidateAndBuildCommand(request);
            if (error is not null || command is null)
            {
                return Results.BadRequest(new { message = error });
            }

            var result = await repo.UpdateAsync(user.GetRequiredUserId(), id, command, ct);
            return result.Status switch
            {
                CategoryWriteStatus.NotFound => Results.NotFound(new { message = result.Error }),
                CategoryWriteStatus.Conflict => Results.Conflict(new { message = result.Error }),
                _ => Results.Ok(result.Category),
            };
        })
        .WithName("UpdateCategory");

        api.MapDelete("/categories/{id}", async (
            string id,
            string? scope,
            ICategoriesRepository repo,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var result = await repo.DeleteAsync(user.GetRequiredUserId(), id, scope, ct);
            return result.Status switch
            {
                CategoryWriteStatus.NotFound => Results.NotFound(new { message = result.Error }),
                CategoryWriteStatus.Conflict => Results.Conflict(new { message = result.Error }),
                _ => Results.NoContent(),
            };
        })
        .WithName("DeleteCategory");

        return api;
    }

    private static (CategoryWriteCommand? Command, string? Error) ValidateAndBuildCommand(UpsertCategoryRequest request)
    {
        var rawName = (request.Name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return (null, "Informe o nome da categoria.");
        }

        var scope = (request.Scope ?? string.Empty).Trim().ToLowerInvariant();
        if (scope is not ("transaction" or "loan"))
        {
            return (null, "Escopo inválido. Use 'transaction' ou 'loan'.");
        }

        var kind = scope == "loan"
            ? "expense"
            : (request.Kind ?? string.Empty).Trim().ToLowerInvariant();

        if (kind is not ("income" or "expense" or "both"))
        {
            return (null, "Tipo inválido. Use 'income', 'expense' ou 'both'.");
        }

        var name = DomainMappers.NormalizeCategoryName(rawName);
        var id = DomainMappers.ToCategoryId(name);
        return (new CategoryWriteCommand(id, name, scope, kind), null);
    }
}
