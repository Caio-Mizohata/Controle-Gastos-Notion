using System.Globalization;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Categories;

namespace ControleGastos.Api.Features.Transactions;

internal static class TransactionRequestValidator
{
    public static async Task<(TransactionWriteCommand? Command, string? Error)> ValidateAndBuildCommandAsync(
        Guid userId,
        UpsertTransactionRequest request,
        ICategoriesRepository categoriesRepo,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return (null, "Informe a descrição da transação.");
        }

        var normalizedType = request.Type?.Trim().ToLowerInvariant();
        if (normalizedType is not ("income" or "expense"))
        {
            return (null, "Tipo inválido. Use 'income' ou 'expense'.");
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
            new TransactionWriteCommand(
                Title: request.Title.Trim(),
                Type: normalizedType,
                CategoryName: categoryName,
                Bank: bank,
                Date: parsedDate,
                AmountCents: request.AmountCents),
            null);
    }
}
