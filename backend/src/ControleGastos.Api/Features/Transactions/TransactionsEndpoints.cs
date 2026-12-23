using System.Globalization;
using ControleGastos.Api.Features.Categories;

namespace ControleGastos.Api.Features.Transactions;

public static class TransactionsEndpoints
{
    public static RouteGroupBuilder MapTransactionsEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/transactions", async (
            ITransactionsRepository repo,
            string? search,
            DateOnly? start,
            DateOnly? end,
            string? type,
            string? category,
            string? bank,
            int? limit,
            int? offset,
            CancellationToken ct) =>
        {
            var items = await repo.ListAsync(
                new TransactionQueryFilter(search, start, end, type, category, bank, limit, offset),
                ct);
            return Results.Ok(items);
        })
        .WithName("GetTransactions");

        api.MapPost("/transactions", async (
            UpsertTransactionRequest request,
            ITransactionsRepository repo,
            ICategoriesRepository categoriesRepo,
            CancellationToken ct) =>
        {
            var (command, error) = await TransactionRequestValidator.ValidateAndBuildCommandAsync(request, categoriesRepo, ct);
            if (error is not null || command is null)
            {
                return Results.BadRequest(new { message = error });
            }

            var created = await repo.CreateAsync(command, ct);
            return Results.Created($"/api/transactions/{created.Id}", created);
        })
        .WithName("CreateTransaction");

        api.MapPut("/transactions/{id}", async (
            string id,
            UpsertTransactionRequest request,
            ITransactionsRepository repo,
            ICategoriesRepository categoriesRepo,
            CancellationToken ct) =>
        {
            if (!long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericId) || numericId <= 0)
            {
                return Results.BadRequest(new { message = "Identificador de movimentação inválido." });
            }

            var (command, error) = await TransactionRequestValidator.ValidateAndBuildCommandAsync(request, categoriesRepo, ct);
            if (error is not null || command is null)
            {
                return Results.BadRequest(new { message = error });
            }

            var updated = await repo.UpdateAsync(numericId, command, ct);
            return updated is null
                ? Results.NotFound(new { message = "Movimentação não encontrada." })
                : Results.Ok(updated);
        })
        .WithName("UpdateTransaction");

        api.MapDelete("/transactions/{id}", async (
            string id,
            ITransactionsRepository repo,
            CancellationToken ct) =>
        {
            if (!long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericId) || numericId <= 0)
            {
                return Results.BadRequest(new { message = "Identificador de movimentação inválido." });
            }

            var deleted = await repo.DeleteAsync(numericId, ct);
            return deleted
                ? Results.NoContent()
                : Results.NotFound(new { message = "Movimentação não encontrada." });
        })
        .WithName("DeleteTransaction");

        return api;
    }
}
