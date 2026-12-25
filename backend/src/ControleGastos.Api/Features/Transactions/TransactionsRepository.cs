using System.Globalization;
using Dapper;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Notion;
using Npgsql;

namespace ControleGastos.Api.Features.Transactions;

public interface ITransactionsRepository
{
    Task<IReadOnlyList<TransactionDto>> ListAsync(
        Guid userId,
        TransactionQueryFilter filter,
        CancellationToken cancellationToken = default);

    Task<TransactionDto> CreateAsync(
        Guid userId,
        TransactionWriteCommand command,
        CancellationToken cancellationToken = default);

    Task<TransactionDto?> UpdateAsync(
        Guid userId,
        long id,
        TransactionWriteCommand command,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid userId, long id, CancellationToken cancellationToken = default);
}

public sealed class TransactionsRepository(
    IDatabaseConnectionFactory db,
    INotionOutboxRepository outbox,
    NotionOutboxSignal signal) : ITransactionsRepository
{
    public async Task<IReadOnlyList<TransactionDto>> ListAsync(
        Guid userId,
        TransactionQueryFilter filter,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);

        var where = new List<string> { "user_id = @UserId" };
        var parameters = new DynamicParameters();
        parameters.Add("UserId", userId);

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

        var whereSql = $"WHERE {string.Join(" AND ", where)}";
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
        Guid userId,
        TransactionWriteCommand command,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        var data = ToData(command);

        const string sql = """
            INSERT INTO money_os.ccn_transacoes
                (user_id, data_transacao, descricao, tipo, valor, banco, categoria, origem, synced_at, created_at)
            VALUES
                (@UserId, @DataTransacao, @Descricao, @Tipo, @Valor, @Banco, @Categoria, 'app', NOW(), NOW())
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
                    UserId = userId,
                    DataTransacao = data.Data.ToDateTime(TimeOnly.MinValue),
                    data.Descricao,
                    data.Tipo,
                    data.Valor,
                    data.Banco,
                    data.Categoria,
                },
                tx,
                cancellationToken: cancellationToken));

        await CommitAndNotifyAsync(
            conn,
            tx,
            userId,
            new NotionChange(row.id, null, NotionJobOperation.Create, data, []),
            cancellationToken);
        return MapRow(row);
    }

    public async Task<TransactionDto?> UpdateAsync(
        Guid userId,
        long id,
        TransactionWriteCommand command,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        // RETURNING would give the new values, and the queue needs the previous ones.
        var before = await LockRowAsync(conn, tx, userId, id, cancellationToken);
        if (before is null)
        {
            return null;
        }

        var data = ToData(command);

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
            WHERE id = @Id AND user_id = @UserId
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
                    Id = id,
                    UserId = userId,
                    DataTransacao = data.Data.ToDateTime(TimeOnly.MinValue),
                    data.Descricao,
                    data.Tipo,
                    data.Valor,
                    data.Banco,
                    data.Categoria,
                },
                tx,
                cancellationToken: cancellationToken));

        var previous = before.ToData();
        await CommitAndNotifyAsync(
            conn,
            tx,
            userId,
            new NotionChange(
                id, before.notion_page_id, NotionJobOperation.Update, previous, data.DiffFrom(previous)),
            cancellationToken);
        return MapRow(row);
    }

    public async Task<bool> DeleteAsync(Guid userId, long id, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        var before = await LockRowAsync(conn, tx, userId, id, cancellationToken);
        if (before is null)
        {
            return false;
        }

        const string sql = "DELETE FROM money_os.ccn_transacoes WHERE id = @Id AND user_id = @UserId";
        await conn.ExecuteAsync(
            new CommandDefinition(sql, new { Id = id, UserId = userId }, tx, cancellationToken: cancellationToken));

        await CommitAndNotifyAsync(
            conn,
            tx,
            userId,
            new NotionChange(id, before.notion_page_id, NotionJobOperation.Delete, before.ToData(), []),
            cancellationToken);
        return true;
    }

    private static Task<LockedRow?> LockRowAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        Guid userId,
        long id,
        CancellationToken cancellationToken) =>
        conn.QuerySingleOrDefaultAsync<LockedRow>(new CommandDefinition(
            """
            SELECT descricao, data_transacao, tipo, valor, banco, categoria, notion_page_id
            FROM money_os.ccn_transacoes
            WHERE id = @Id AND user_id = @UserId
            FOR UPDATE
            """,
            new { Id = id, UserId = userId },
            tx,
            cancellationToken: cancellationToken));

    /// <summary>The edit and its job are saved together or not at all.</summary>
    private async Task CommitAndNotifyAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        Guid userId,
        NotionChange change,
        CancellationToken cancellationToken)
    {
        var queued = await outbox.EnqueueAsync(conn, tx, userId, [change], cancellationToken);
        await tx.CommitAsync(cancellationToken);
        if (queued)
        {
            signal.Notify();
        }
    }

    private static NotionTransactionData ToData(TransactionWriteCommand command) => new(
        command.Title,
        command.Date,
        command.Type == "income" ? "Receita" : "Despesa",
        command.AmountCents / 100m,
        command.Bank,
        ToDbCategoryName(command.CategoryName));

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

    private sealed record LockedRow(
        string descricao,
        DateOnly data_transacao,
        string tipo,
        decimal valor,
        string banco,
        string categoria,
        Guid? notion_page_id)
    {
        public NotionTransactionData ToData() =>
            new(descricao, data_transacao, tipo, Math.Abs(valor), banco, categoria);
    }
}
