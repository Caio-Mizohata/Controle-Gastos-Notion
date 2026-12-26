using Dapper;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Notion;
using Npgsql;

namespace ControleGastos.Api.Features.Categories;

public interface ICategoriesRepository
{
    Task<IReadOnlyList<CategoryDto>> ListAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CategorySummaryDto>> ListSummaryAsync(
        Guid userId,
        DateOnly start,
        DateOnly end,
        CancellationToken cancellationToken = default);
    Task<CategoryWriteResult> CreateAsync(Guid userId, CategoryWriteCommand command, CancellationToken cancellationToken = default);
    Task<CategoryWriteResult> UpdateAsync(Guid userId, string id, CategoryWriteCommand command, CancellationToken cancellationToken = default);
    Task<CategoryDeleteResult> DeleteAsync(Guid userId, string id, string? scope = null, CancellationToken cancellationToken = default);
}

public sealed class CategoriesRepository(
    IDatabaseConnectionFactory db,
    INotionOutboxRepository outbox,
    NotionOutboxSignal signal) : ICategoriesRepository
{
    public async Task<IReadOnlyList<CategoryDto>> ListAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);

        const string savedSql = """
            SELECT id, nome AS name, scope, kind
            FROM money_os.categorias
            WHERE user_id = @UserId
            """;

        const string sql = """
            SELECT
                TRIM(categoria) AS name,
                BOOL_OR(LOWER(TRIM(tipo)) IN ('receita', 'entrada', 'income')) AS has_income,
                BOOL_OR(LOWER(TRIM(tipo)) NOT IN ('receita', 'entrada', 'income')) AS has_expense
            FROM money_os.ccn_transacoes
            WHERE user_id = @UserId AND categoria IS NOT NULL AND TRIM(categoria) <> ''
            GROUP BY TRIM(categoria)
            ORDER BY TRIM(categoria) ASC
            """;

        const string loansSql = """
            SELECT DISTINCT TRIM(categoria) AS name
            FROM money_os.emprestimos
            WHERE user_id = @UserId AND categoria IS NOT NULL AND TRIM(categoria) <> ''
            ORDER BY TRIM(categoria) ASC
            """;

        var savedRows = await conn.QueryAsync<SavedCategoryRow>(
            new CommandDefinition(savedSql, new { UserId = userId }, cancellationToken: cancellationToken));

        var rows = await conn.QueryAsync<CategoryRow>(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: cancellationToken));

        var loanCategoryNames = await conn.QueryAsync<string>(
            new CommandDefinition(loansSql, new { UserId = userId }, cancellationToken: cancellationToken));

        var items = new Dictionary<(string Id, string Scope), CategoryDto>(CategoryKeyComparer.Instance);

        foreach (var saved in savedRows)
        {
            var name = DomainMappers.NormalizeCategoryName(saved.name);
            var key = (saved.id, saved.scope);
            items[key] = new CategoryDto(saved.id, name, saved.scope, saved.kind);
        }

        // Merge distinct categories from Notion/transactions that may not yet be in money_os.categorias
        var txDerived = new Dictionary<string, (string Name, bool HasIncome, bool HasExpense)>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var name = DomainMappers.NormalizeCategoryName(row.name);
            var id = DomainMappers.ToCategoryId(name);
            if (txDerived.TryGetValue(id, out var existing))
            {
                txDerived[id] = (existing.Name, existing.HasIncome || row.has_income, existing.HasExpense || row.has_expense);
            }
            else
            {
                txDerived[id] = (name, row.has_income, row.has_expense);
            }
        }

        foreach (var kvp in txDerived)
        {
            var key = (kvp.Key, "transaction");
            if (!items.ContainsKey(key))
            {
                items[key] = new CategoryDto(
                    Id: kvp.Key,
                    Name: kvp.Value.Name,
                    Scope: "transaction",
                    Kind: kvp.Value.HasIncome && kvp.Value.HasExpense
                        ? "both"
                        : kvp.Value.HasIncome ? "income" : "expense");
            }
        }

        foreach (var rawName in loanCategoryNames)
        {
            var name = DomainMappers.NormalizeCategoryName(rawName);
            var id = DomainMappers.ToCategoryId(name);
            var key = (id, "loan");
            items.TryAdd(key, new CategoryDto(id, name, "loan", "expense"));
        }

        return items.Values
            .OrderBy(c => c.Scope, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<CategorySummaryDto>> ListSummaryAsync(
        Guid userId,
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
            WHERE user_id = @UserId AND categoria IS NOT NULL AND TRIM(categoria) <> ''
            GROUP BY TRIM(categoria)
            ORDER BY total_valor DESC, TRIM(categoria) ASC
            """;

        var rows = await conn.QueryAsync<CategorySummaryRow>(
            new CommandDefinition(
                sql,
                new
                {
                    UserId = userId,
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

    public async Task<CategoryWriteResult> CreateAsync(Guid userId, CategoryWriteCommand command, CancellationToken cancellationToken = default)
    {
        var existing = await ListAsync(userId, cancellationToken);
        if (existing.Any(c =>
            string.Equals(c.Scope, command.Scope, StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(c.Id, command.Id, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(c.Name, command.Name, StringComparison.OrdinalIgnoreCase))))
        {
            return new CategoryWriteResult(
                CategoryWriteStatus.Conflict,
                Error: $"Já existe uma categoria \"{command.Name}\" neste escopo.");
        }

        await using var conn = await db.OpenConnectionAsync(cancellationToken);

        const string sql = """
            INSERT INTO money_os.categorias (user_id, id, nome, scope, kind, criado_em)
            VALUES (@UserId, @Id, @Name, @Scope, @Kind, NOW())
            """;

        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new { UserId = userId, command.Id, command.Name, command.Scope, command.Kind },
            cancellationToken: cancellationToken));

        return new CategoryWriteResult(
            CategoryWriteStatus.Ok,
            new CategoryDto(command.Id, command.Name, command.Scope, command.Kind));
    }

    public async Task<CategoryWriteResult> UpdateAsync(Guid userId, string id, CategoryWriteCommand command, CancellationToken cancellationToken = default)
    {
        var all = await ListAsync(userId, cancellationToken);
        var current = all.FirstOrDefault(c =>
            string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(c.Scope, command.Scope, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

        if (current is null)
        {
            return new CategoryWriteResult(CategoryWriteStatus.NotFound, Error: "Categoria não encontrada.");
        }

        var duplicate = all.Any(c =>
            !string.Equals(c.Id, current.Id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(c.Scope, command.Scope, StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(c.Id, command.Id, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(c.Name, command.Name, StringComparison.OrdinalIgnoreCase)));

        if (duplicate)
        {
            return new CategoryWriteResult(
                CategoryWriteStatus.Conflict,
                Error: $"Já existe uma categoria \"{command.Name}\" neste escopo.");
        }

        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        const string deleteOldSql = """
            DELETE FROM money_os.categorias
            WHERE user_id = @UserId AND id = @OldId AND scope = @OldScope
            """;

        const string upsertSql = """
            INSERT INTO money_os.categorias (user_id, id, nome, scope, kind, criado_em)
            VALUES (@UserId, @Id, @Name, @Scope, @Kind, NOW())
            ON CONFLICT (user_id, id, scope) DO UPDATE
            SET nome = EXCLUDED.nome, kind = EXCLUDED.kind
            """;

        if (!string.Equals(current.Id, command.Id, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(current.Scope, command.Scope, StringComparison.OrdinalIgnoreCase))
        {
            await conn.ExecuteAsync(new CommandDefinition(
                deleteOldSql,
                new { UserId = userId, OldId = current.Id, OldScope = current.Scope },
                transaction: tx,
                cancellationToken: cancellationToken));
        }

        await conn.ExecuteAsync(new CommandDefinition(
            upsertSql,
            new { UserId = userId, command.Id, command.Name, command.Scope, command.Kind },
            transaction: tx,
            cancellationToken: cancellationToken));

        var queued = false;
        if (!string.Equals(current.Name, command.Name, StringComparison.Ordinal))
        {
            var isLoan = string.Equals(current.Scope, "loan", StringComparison.OrdinalIgnoreCase);
            queued = isLoan
                ? await EnqueueLoanRenameAsync(conn, tx, userId, current.Name, command.Name, cancellationToken)
                : await EnqueueRenameAsync(conn, tx, userId, current.Name, command.Name, cancellationToken);

            var cascadeSql = isLoan
                ? """
                  UPDATE money_os.emprestimos
                  SET categoria = @NewName
                  WHERE user_id = @UserId
                    AND (LOWER(TRIM(categoria)) = LOWER(TRIM(@OldName))
                      OR (LOWER(TRIM(@OldName)) = 'transferência' AND LOWER(TRIM(categoria)) = 'transferencia'))
                  """
                : """
                  UPDATE money_os.ccn_transacoes
                  SET categoria = @NewName
                  WHERE user_id = @UserId
                    AND (LOWER(TRIM(categoria)) = LOWER(TRIM(@OldName))
                      OR (LOWER(TRIM(@OldName)) = 'transferência' AND LOWER(TRIM(categoria)) = 'transferencia'))
                  """;

            await conn.ExecuteAsync(new CommandDefinition(
                cascadeSql,
                new { UserId = userId, OldName = current.Name, NewName = command.Name },
                transaction: tx,
                cancellationToken: cancellationToken));
        }

        await tx.CommitAsync(cancellationToken);
        if (queued)
        {
            signal.Notify();
        }

        return new CategoryWriteResult(
            CategoryWriteStatus.Ok,
            new CategoryDto(command.Id, command.Name, command.Scope, command.Kind));
    }

    /// <summary>Locks the rows about to be renamed and queues them as edits of the category.</summary>
    private async Task<bool> EnqueueRenameAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        Guid userId,
        string oldName,
        string newName,
        CancellationToken cancellationToken)
    {
        var rows = await conn.QueryAsync<RenamedRow>(new CommandDefinition(
            """
            SELECT id, notion_page_id, descricao, data_transacao, tipo, valor, banco, categoria
            FROM money_os.ccn_transacoes
            WHERE user_id = @UserId
              AND (LOWER(TRIM(categoria)) = LOWER(TRIM(@OldName))
                OR (LOWER(TRIM(@OldName)) = 'transferência' AND LOWER(TRIM(categoria)) = 'transferencia'))
            ORDER BY id
            FOR UPDATE
            """,
            new { UserId = userId, OldName = oldName },
            tx,
            cancellationToken: cancellationToken));

        var newCategory = DomainMappers.NormalizeCategoryName(newName);
        var changes = rows
            .Where(row => DomainMappers.NormalizeCategoryName(row.categoria) != newCategory)
            .Select(row => new NotionChange(
                row.id,
                row.notion_page_id,
                NotionJobOperation.Update,
                new NotionTransactionData(
                    row.descricao, row.data_transacao, row.tipo, Math.Abs(row.valor), row.banco, row.categoria),
                [NotionFields.Category]))
            .ToList();
        return await outbox.EnqueueAsync(conn, tx, userId, changes, cancellationToken);
    }

    private async Task<bool> EnqueueLoanRenameAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        Guid userId,
        string oldName,
        string newName,
        CancellationToken cancellationToken)
    {
        var rows = await conn.QueryAsync<NotionLoanRow>(new CommandDefinition(
            $"""
            SELECT {NotionLoanRow.Columns}
            FROM money_os.emprestimos
            WHERE user_id = @UserId
              AND (LOWER(TRIM(categoria)) = LOWER(TRIM(@OldName))
                OR (LOWER(TRIM(@OldName)) = 'transferência' AND LOWER(TRIM(categoria)) = 'transferencia'))
            ORDER BY id
            FOR UPDATE
            """,
            new { UserId = userId, OldName = oldName },
            tx,
            cancellationToken: cancellationToken));

        var newCategory = DomainMappers.NormalizeCategoryName(newName);
        var changes = rows
            .Where(row => DomainMappers.NormalizeCategoryName(row.categoria) != newCategory)
            .Select(row => new NotionChange(
                row.id,
                row.notion_id,
                NotionJobOperation.Update,
                row.ToData(),
                [NotionFields.Category],
                NotionEntity.Loan))
            .ToList();
        return await outbox.EnqueueAsync(conn, tx, userId, changes, cancellationToken);
    }

    public async Task<CategoryDeleteResult> DeleteAsync(Guid userId, string id, string? scope = null, CancellationToken cancellationToken = default)
    {
        var all = await ListAsync(userId, cancellationToken);
        var current = string.IsNullOrWhiteSpace(scope)
            ? all.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase))
            : all.FirstOrDefault(c =>
                string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(c.Scope, scope, StringComparison.OrdinalIgnoreCase));

        if (current is null)
        {
            return new CategoryDeleteResult(CategoryWriteStatus.NotFound, "Categoria não encontrada.");
        }

        await using var conn = await db.OpenConnectionAsync(cancellationToken);

        var usageSql = string.Equals(current.Scope, "loan", StringComparison.OrdinalIgnoreCase)
            ? """
              SELECT EXISTS (
                  SELECT 1 FROM money_os.emprestimos
                  WHERE user_id = @UserId
                    AND (LOWER(TRIM(categoria)) = LOWER(TRIM(@Name))
                      OR (LOWER(TRIM(@Name)) = 'transferência' AND LOWER(TRIM(categoria)) = 'transferencia'))
              )
              """
            : """
              SELECT EXISTS (
                  SELECT 1 FROM money_os.ccn_transacoes
                  WHERE user_id = @UserId
                    AND (LOWER(TRIM(categoria)) = LOWER(TRIM(@Name))
                      OR (LOWER(TRIM(@Name)) = 'transferência' AND LOWER(TRIM(categoria)) = 'transferencia'))
              )
              """;

        var inUse = await conn.ExecuteScalarAsync<bool>(new CommandDefinition(
            usageSql,
            new { UserId = userId, current.Name },
            cancellationToken: cancellationToken));

        if (inUse)
        {
            return new CategoryDeleteResult(
                CategoryWriteStatus.Conflict,
                $"A categoria \"{current.Name}\" está em uso e não pode ser excluída.");
        }

        const string deleteSql = "DELETE FROM money_os.categorias WHERE user_id = @UserId AND id = @Id AND scope = @Scope";
        await conn.ExecuteAsync(new CommandDefinition(
            deleteSql,
            new { UserId = userId, current.Id, current.Scope },
            cancellationToken: cancellationToken));

        return new CategoryDeleteResult(CategoryWriteStatus.Ok);
    }

    private sealed record RenamedRow(
        long id,
        Guid? notion_page_id,
        string descricao,
        DateOnly data_transacao,
        string tipo,
        decimal valor,
        string banco,
        string categoria);
    private sealed record SavedCategoryRow(string id, string name, string scope, string kind);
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
