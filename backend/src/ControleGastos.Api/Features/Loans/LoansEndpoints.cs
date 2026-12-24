using System.Globalization;
using System.Security.Claims;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Auth;
using ControleGastos.Api.Features.Categories;

namespace ControleGastos.Api.Features.Loans;

public static class LoansEndpoints
{
    public static RouteGroupBuilder MapLoansEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/loans", async (ILoansRepository repo, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var items = await repo.ListAsync(user.GetRequiredUserId(), ct);
            return Results.Ok(items);
        })
        .WithName("GetLoans");

        api.MapPost("/loans", async (
            UpsertLoanRequest request,
            ILoansRepository repo,
            ICategoriesRepository categoriesRepo,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var (command, error) = await ValidateAndBuildCommandAsync(
                user.GetRequiredUserId(), request, categoriesRepo, ct);
            if (error is not null || command is null)
            {
                return Results.BadRequest(new { message = error });
            }

            var created = await repo.CreateAsync(user.GetRequiredUserId(), command, ct);
            return Results.Created($"/api/loans/{created.Id}", created);
        })
        .WithName("CreateLoan");

        api.MapPut("/loans/{id}", async (
            string id,
            UpsertLoanRequest request,
            ILoansRepository repo,
            ICategoriesRepository categoriesRepo,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            if (!long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericId) || numericId <= 0)
            {
                return Results.BadRequest(new { message = "Identificador de empréstimo inválido." });
            }

            var (command, error) = await ValidateAndBuildCommandAsync(
                user.GetRequiredUserId(), request, categoriesRepo, ct);
            if (error is not null || command is null)
            {
                return Results.BadRequest(new { message = error });
            }

            var updated = await repo.UpdateAsync(user.GetRequiredUserId(), numericId, command, ct);
            return updated is null
                ? Results.NotFound(new { message = "Empréstimo não encontrado." })
                : Results.Ok(updated);
        })
        .WithName("UpdateLoan");

        api.MapDelete("/loans/{id}", async (
            string id,
            ILoansRepository repo,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            if (!long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericId) || numericId <= 0)
            {
                return Results.BadRequest(new { message = "Identificador de empréstimo inválido." });
            }

            var deleted = await repo.DeleteAsync(user.GetRequiredUserId(), numericId, ct);
            return deleted
                ? Results.NoContent()
                : Results.NotFound(new { message = "Empréstimo não encontrado." });
        })
        .WithName("DeleteLoan");

        return api;
    }

    private static async Task<(LoanWriteCommand? Command, string? Error)> ValidateAndBuildCommandAsync(
        Guid userId,
        UpsertLoanRequest request,
        ICategoriesRepository categoriesRepo,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Description))
        {
            return (null, "Informe a descrição do empréstimo.");
        }

        if (request.AmountCents <= 0)
        {
            return (null, "Informe um valor maior que zero.");
        }

        if (!DateOnly.TryParseExact(
                request.Date,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsedDate))
        {
            return (null, "Informe uma data válida no formato YYYY-MM-DD.");
        }

        var paymentMethod = (request.PaymentMethod ?? string.Empty).Trim().ToLowerInvariant();
        if (paymentMethod is not ("pix" or "debit" or "credit" or "boleto"))
        {
            return (null, "Forma de pagamento inválida. Use 'pix', 'debit', 'credit' ou 'boleto'.");
        }

        if (string.IsNullOrWhiteSpace(request.CategoryId))
        {
            return (null, "Selecione uma categoria.");
        }

        var categories = await categoriesRepo.ListAsync(userId, ct);
        var matchedCategory = categories.FirstOrDefault(c =>
            string.Equals(c.Id, request.CategoryId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(c.Name, request.CategoryId, StringComparison.OrdinalIgnoreCase));

        var categoryName = matchedCategory?.Name ?? request.CategoryId.Trim();
        var bank = DomainMappers.NormalizeBank(request.Bank);

        return (
            new LoanWriteCommand(
                Description: request.Description.Trim(),
                Person: (request.Person ?? string.Empty).Trim(),
                CategoryName: categoryName,
                PaymentMethod: paymentMethod,
                Bank: bank,
                Date: parsedDate,
                AmountCents: request.AmountCents,
                Paid: request.Paid),
            null);
    }
}
