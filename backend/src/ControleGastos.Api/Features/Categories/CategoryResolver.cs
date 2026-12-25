using ControleGastos.Api.Common.Data;

namespace ControleGastos.Api.Features.Categories;

public static class CategoryResolver
{
    public const string NotFoundMessage = "Categoria não encontrada. Atualize a página e selecione novamente.";

    private const string IdPrefix = "cat-";

    /// <summary>
    /// Name to store for a requested category (id or plain name). Null when it is an id that no longer exists:
    /// storing it would turn the id into a category name, here and in Notion.
    /// </summary>
    public static string? ResolveName(IReadOnlyList<CategoryDto> categories, string requested, string scope)
    {
        var value = requested.Trim();

        // Ids come first: a category wrongly named "cat-servicos" must not capture the id of "Serviços".
        var byId = categories
            .Where(c => string.Equals(c.Id, value, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => string.Equals(c.Scope, scope, StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();
        if (byId is not null)
        {
            return byId.Name;
        }

        if (value.StartsWith(IdPrefix, StringComparison.OrdinalIgnoreCase))
        {
            // Rows with an empty category are read with this id, but it is not listed.
            var uncategorized = DomainMappers.NormalizeCategoryName(null);
            return string.Equals(value, DomainMappers.ToCategoryId(uncategorized), StringComparison.OrdinalIgnoreCase)
                ? uncategorized
                : null;
        }

        return categories.FirstOrDefault(c => string.Equals(c.Name, value, StringComparison.OrdinalIgnoreCase))?.Name
            ?? value;
    }
}
