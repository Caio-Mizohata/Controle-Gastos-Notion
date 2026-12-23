using System.Globalization;
using System.Text;

namespace ControleGastos.Api.Common.Data;

public static class DomainMappers
{
    public static long ToCents(decimal reais) =>
        (long)Math.Round(Math.Abs(reais) * 100m, MidpointRounding.AwayFromZero);

    public static string NormalizeTransactionType(string? rawType)
    {
        var normalized = (rawType ?? string.Empty).Trim().ToLowerInvariant();
        return normalized is "receita" or "entrada" or "income" ? "income" : "expense";
    }

    public static string NormalizeCategoryName(string? rawCategory)
    {
        var trimmed = (rawCategory ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return "Sem categoria";
        }

        return string.Equals(trimmed, "Transferencia", StringComparison.OrdinalIgnoreCase)
            ? "Transferência"
            : trimmed;
    }

    public static string ToCategoryId(string categoryName)
    {
        var normalized = NormalizeCategoryName(categoryName).Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        var lastWasDash = false;

        foreach (var ch in normalized)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
                lastWasDash = false;
            }
            else if (!lastWasDash && sb.Length > 0)
            {
                sb.Append('-');
                lastWasDash = true;
            }
        }

        var slug = sb.ToString().TrimEnd('-');
        return string.IsNullOrEmpty(slug) ? "cat-sem-categoria" : $"cat-{slug}";
    }

    public static string NormalizeBank(string? rawBank)
    {
        var trimmed = (rawBank ?? string.Empty).Trim();
        return string.IsNullOrEmpty(trimmed) ? "Não informado" : trimmed;
    }
}
