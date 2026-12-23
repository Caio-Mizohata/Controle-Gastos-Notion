using System.Globalization;
using Dapper;
using ControleGastos.Api.Common.Data;

namespace ControleGastos.Api.Features.Transactions;

public interface ITransactionsRepository
{
    Task<IReadOnlyList<TransactionDto>> ListAsync(
        TransactionQueryFilter filter,
        CancellationToken cancellationToken = default);

    Task<TransactionDto> CreateAsync(
        TransactionWriteCommand command,
        CancellationToken cancellationToken = default);

    Task<TransactionDto?> UpdateAsync(
        long id,
        TransactionWriteCommand command,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long id, CancellationToken cancellationToken = default);
}

public sealed class TransactionsRepository(IDatabaseConnectionFactory db) : ITransactionsRepository
{
    public async Task<IReadOnlyList<TransactionDto>> ListAsync(
        TransactionQueryFilter filter,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);

        var where = new List<string>();
        var parameters = new DynamicParameters();

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            where.Add("descricao ILIKE @Search");
            parameters.Add("Search", $"%{filter.Search.Trim()}%");
        }

        if (filter.Start.HasValue)
        {
            where.Add("data_transacao >= @Start");
            parameters.Add("Start", filter.Start.Value.ToDateTime(TimeOnly.MinValue));
        }

        if (filter.End.HasValue)
        {
            where.Add("data_transacao <= @End");
            parameters.Add("End", filter.End.Value.ToDateTime(TimeOnly.MinValue));
        }

        if (!string.IsNullOrWhiteSpace(filter.Type))
        {
            if (string.Equals(filter.Type, "income", StringComparison.OrdinalIgnoreCase))
            {
                where.Add("LOWER(TRIM(tipo)) IN ('receita', 'entrada', 'income')");
            }
            else if (string.Equals(filter.Type, "expense", StringComparison.OrdinalIgnoreCase))
            {
                where.Add("LOWER(TRIM(tipo)) NOT IN ('receita', 'entrada', 'income')");
            }
        }

        if (!string.IsNullOrWhiteSpace(filter.Category))
        {
            where.Add("LOWER(TRIM(categoria)) = LOWER(TRIM(@Category))");
            parameters.Add("Category", filter.Category);
        }

        if (!string.IsNullOrWhiteSpace(filter.Bank))
        {
            where.Add("LOWER(TRIM(banco)) = LOWER(TRIM(@Bank))");
            parameters.Add("Bank", filter.Bank);
        }

        var whereSql = where.Count > 0 ? $"WHERE {string.Join(" AND ", where)}" : string.Empty;
        var limitSql = filter.Limit is > 0 ? "LIMIT @Limit" : string.Empty;
        var offsetSql = filter.Offset is > 0 ? "OFFSET @Offset" : string.Empty;

        if (filter.Limit is > 0)
        {
            parameters.Add("Limit", filter.Limit.Value);
        }

        if (filter.Offset is > 0)
        {
            parameters.Add("Offset", filter.Offset.Value);
        }

        var sql = $"""
            SELECT
                id,
                descricao,
                tipo,
                categoria,
                banco,
                data_transacao,
                valor
            FROM money_os.ccn_transacoes
            {whereSql}
            ORDER BY data_transacao DESC, id DESC
            {limitSql}
            {offsetSql}
            """;

        var rows = await conn.QueryAsync<TransactionRow>(
            new CommandDefinition(sql, parameters, cancellationToken: cancellationToken));

        return rows.Select(MapRow).ToList();
    }

    public async Task<TransactionDto> CreateAsync(
        TransactionWriteCommand command,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);

        var dbTipo = command.Type == "income" ? "Receita" : "Despesa";
        var valor = command.AmountCents / 100m;
        var dbCategoria = ToDbCategoryName(command.CategoryName);

        const string sql = """
            INSERT INTO money_os.ccn_transacoes
                (data_transacao, descricao, tipo, valor, banco, categoria, origem, synced_at, created_at)
            VALUES
                (@DataTransacao, @Descricao, @Tipo, @Valor, @Banco, @Categoria, 'app', NOW(), NOW())
            RETURNING
                id,
                descricao,
                tipo,
                categoria,
                banco,
                data_transacao,
                valor
            """;

        var row = await conn.QuerySingleAsync<TransactionRow>(
            new CommandDefinition(
                sql,
                new
                {
                    DataTransacao = command.Date.ToDateTime(TimeOnly.MinValue),
                    Descricao = command.Title,
                    Tipo = dbTipo,
                    Valor = valor,
                    Banco = command.Bank,
                    Categoria = dbCategoria,
                },
                cancellationToken: cancellationToken));

        return MapRow(row);
    }

    public async Task<TransactionDto?> UpdateAsync(
        long id,
        TransactionWriteCommand command,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);

        var dbTipo = command.Type == "income" ? "Receita" : "Despesa";
        var valor = command.AmountCents / 100m;
        var dbCategoria = ToDbCategoryName(command.CategoryName);

        const string sql = """
            UPDATE money_os.ccn_transacoes
            SET
                data_transacao = @DataTransacao,
                descricao = @Descricao,
                tipo = @Tipo,
                valor = @Valor,
                banco = @Banco,
                categoria = @Categoria,
                synced_at = NOW()
            WHERE id = @Id
            RETURNING
                id,
                descricao,
                tipo,
                categoria,
                banco,
                data_transacao,
                valor
            """;

        var row = await conn.QuerySingleOrDefaultAsync<TransactionRow>(
            new CommandDefinition(
                sql,
                new
                {
                    Id = id,
                    DataTransacao = command.Date.ToDateTime(TimeOnly.MinValue),
                    Descricao = command.Title,
                    Tipo = dbTipo,
                    Valor = valor,
                    Banco = command.Bank,
                    Categoria = dbCategoria,
                },
                cancellationToken: cancellationToken));

        return row is null ? null : MapRow(row);
    }

    public async Task<bool> DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);

        const string sql = "DELETE FROM money_os.ccn_transacoes WHERE id = @Id";
        var affected = await conn.ExecuteAsync(
            new CommandDefinition(sql, new { Id = id }, cancellationToken: cancellationToken));

        return affected > 0;
    }

    private static string ToDbCategoryName(string categoryName) =>
        string.Equals(categoryName.Trim(), "Transferência", StringComparison.OrdinalIgnoreCase)
            ? "Transferencia"
            : categoryName.Trim();

    internal static TransactionDto MapRow(TransactionRow row)
    {
        var categoryName = DomainMappers.NormalizeCategoryName(row.categoria);
        return new TransactionDto(
            Id: row.id.ToString(CultureInfo.InvariantCulture),
            Title: row.descricao.Trim(),
            Type: DomainMappers.NormalizeTransactionType(row.tipo),
            CategoryId: DomainMappers.ToCategoryId(categoryName),
            Bank: DomainMappers.NormalizeBank(row.banco),
            Date: row.data_transacao.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            AmountCents: DomainMappers.ToCents(row.valor));
    }

    internal sealed record TransactionRow(
        long id,
        string descricao,
        string tipo,
        string categoria,
        string banco,
        DateOnly data_transacao,
        decimal valor);
}
