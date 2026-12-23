using Dapper;
using ControleGastos.Api.Common.Data;

namespace ControleGastos.Api.Features.Categories;

public interface ICategoriesRepository
{
    Task<IReadOnlyList<CategoryDto>> ListAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CategorySummaryDto>> ListSummaryAsync(
        DateOnly start,
        DateOnly end,
        CancellationToken cancellationToken = default);
}

public sealed class CategoriesRepository(IDatabaseConnectionFactory db) : ICategoriesRepository
{
    public async Task<IReadOnlyList<CategoryDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);

        const string sql = """
            SELECT
                TRIM(categoria) AS name,
                BOOL_OR(LOWER(TRIM(tipo)) IN ('receita', 'entrada', 'income')) AS has_income,
                BOOL_OR(LOWER(TRIM(tipo)) NOT IN ('receita', 'entrada', 'income')) AS has_expense
            FROM money_os.ccn_transacoes
            WHERE categoria IS NOT NULL AND TRIM(categoria) <> ''
            GROUP BY TRIM(categoria)
            ORDER BY TRIM(categoria) ASC
            """;

        const string loansSql = """
            SELECT DISTINCT TRIM(categoria) AS name
            FROM money_os.emprestimos
            WHERE categoria IS NOT NULL AND TRIM(categoria) <> ''
            ORDER BY TRIM(categoria) ASC
            """;

        var rows = await conn.QueryAsync<CategoryRow>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));

        var loanCategoryNames = await conn.QueryAsync<string>(
            new CommandDefinition(loansSql, cancellationToken: cancellationToken));

        // Deduplicate normalized names within each scope (e.g. "Transferencia" and "Transferência")
        var merged = new Dictionary<(string Id, string Scope), (string Name, bool HasIncome, bool HasExpense)>(
            CategoryKeyComparer.Instance);

        foreach (var row in rows)
        {
            var name = DomainMappers.NormalizeCategoryName(row.name);
            var key = (DomainMappers.ToCategoryId(name), "transaction");
            if (merged.TryGetValue(key, out var existing))
            {
                merged[key] = (existing.Name, existing.HasIncome || row.has_income, existing.HasExpense || row.has_expense);
            }
            else
            {
                merged[key] = (name, row.has_income, row.has_expense);
            }
        }

        foreach (var rawName in loanCategoryNames)
        {
            var name = DomainMappers.NormalizeCategoryName(rawName);
            var key = (DomainMappers.ToCategoryId(name), "loan");
            merged.TryAdd(key, (name, false, true));
        }

        return merged
            .Select(kvp => new CategoryDto(
                Id: kvp.Key.Id,
                Name: kvp.Value.Name,
                Scope: kvp.Key.Scope,
                Kind: kvp.Value.HasIncome && kvp.Value.HasExpense
                    ? "both"
                    : kvp.Value.HasIncome ? "income" : "expense"))
            .OrderBy(c => c.Scope, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<CategorySummaryDto>> ListSummaryAsync(
        DateOnly start,
        DateOnly end,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);

        const string sql = """
            SELECT
                TRIM(categoria) AS name,
                BOOL_OR(LOWER(TRIM(tipo)) IN ('receita', 'entrada', 'income')) AS has_income,
                BOOL_OR(LOWER(TRIM(tipo)) NOT IN ('receita', 'entrada', 'income')) AS has_expense,
                COALESCE(SUM(ABS(valor)) FILTER (WHERE data_transacao >= @Start AND data_transacao <= @End), 0) AS total_valor,
                COUNT(*) FILTER (WHERE data_transacao >= @Start AND data_transacao <= @End) AS qtd
            FROM money_os.ccn_transacoes
            WHERE categoria IS NOT NULL AND TRIM(categoria) <> ''
            GROUP BY TRIM(categoria)
            ORDER BY total_valor DESC, TRIM(categoria) ASC
            """;

        var rows = await conn.QueryAsync<CategorySummaryRow>(
            new CommandDefinition(
                sql,
                new
                {
                    Start = start.ToDateTime(TimeOnly.MinValue),
                    End = end.ToDateTime(TimeOnly.MinValue),
                },
                cancellationToken: cancellationToken));

        var merged = new Dictionary<string, (string Name, bool HasIncome, bool HasExpense, decimal Total, int Count)>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            var name = DomainMappers.NormalizeCategoryName(row.name);
            var id = DomainMappers.ToCategoryId(name);
            if (merged.TryGetValue(id, out var existing))
            {
                merged[id] = (
                    existing.Name,
                    existing.HasIncome || row.has_income,
                    existing.HasExpense || row.has_expense,
                    existing.Total + row.total_valor,
                    existing.Count + (int)row.qtd);
            }
            else
            {
                merged[id] = (name, row.has_income, row.has_expense, row.total_valor, (int)row.qtd);
            }
        }

        return merged
            .Select(kvp => new CategorySummaryDto(
                Category: new CategoryDto(
                    Id: kvp.Key,
                    Name: kvp.Value.Name,
                    Scope: "transaction",
                    Kind: kvp.Value.HasIncome && kvp.Value.HasExpense
                        ? "both"
                        : kvp.Value.HasIncome ? "income" : "expense"),
                TotalCents: DomainMappers.ToCents(kvp.Value.Total),
                Count: kvp.Value.Count))
            .OrderByDescending(x => x.TotalCents)
            .ThenBy(x => x.Category.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private sealed record CategoryRow(string name, bool has_income, bool has_expense);
    private sealed record CategorySummaryRow(string name, bool has_income, bool has_expense, decimal total_valor, long qtd);

    private sealed class CategoryKeyComparer : IEqualityComparer<(string Id, string Scope)>
    {
        public static readonly CategoryKeyComparer Instance = new();

        public bool Equals((string Id, string Scope) x, (string Id, string Scope) y) =>
            StringComparer.OrdinalIgnoreCase.Equals(x.Id, y.Id) &&
            StringComparer.OrdinalIgnoreCase.Equals(x.Scope, y.Scope);

        public int GetHashCode((string Id, string Scope) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Id),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Scope));
    }
}
