using System.Globalization;
using Dapper;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Notion;
using Npgsql;

namespace ControleGastos.Api.Features.Loans;

public interface ILoansRepository
{
    Task<IReadOnlyList<LoanDto>> ListAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<LoanDto> CreateAsync(Guid userId, LoanWriteCommand command, CancellationToken cancellationToken = default);
    Task<LoanDto?> UpdateAsync(Guid userId, long id, LoanWriteCommand command, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid userId, long id, CancellationToken cancellationToken = default);
}

public sealed class LoansRepository(
    IDatabaseConnectionFactory db,
    INotionOutboxRepository outbox,
    NotionOutboxSignal signal) : ILoansRepository
{
    public async Task<IReadOnlyList<LoanDto>> ListAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);

        const string sql = """
            SELECT
                id,
                despesa,
                pessoa,
                categoria,
                tipo_pagamento,
                banco,
                data,
                valor,
                situacao
            FROM money_os.emprestimos
            WHERE user_id = @UserId
            ORDER BY data DESC, id DESC
            """;

        var rows = await conn.QueryAsync<LoanRow>(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: cancellationToken));

        return rows.Select(MapRow).ToList();
    }

    public async Task<LoanDto> CreateAsync(Guid userId, LoanWriteCommand command, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        const string sql = """
            INSERT INTO money_os.emprestimos
                (user_id, despesa, data, valor, categoria, tipo_pagamento, banco, pessoa, situacao, criado_em)
            VALUES
                (@UserId, @Despesa, @Data, @Valor, @Categoria, @TipoPagamento, @Banco, @Pessoa, @Situacao, NOW())
            RETURNING
                id,
                despesa,
                pessoa,
                categoria,
                tipo_pagamento,
                banco,
                data,
                valor,
                situacao
            """;

        var row = await conn.QuerySingleAsync<LoanRow>(new CommandDefinition(
            sql, BuildParameters(userId, command), tx, cancellationToken: cancellationToken));

        await CommitAndNotifyAsync(
            conn,
            tx,
            userId,
            new NotionChange(row.id, null, NotionJobOperation.Create, ToData(command), [], NotionEntity.Loan),
            cancellationToken);
        return MapRow(row);
    }

    public async Task<LoanDto?> UpdateAsync(Guid userId, long id, LoanWriteCommand command, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        // RETURNING would give the new values, and the queue needs the previous ones.
        var before = await LockRowAsync(conn, tx, userId, id, cancellationToken);
        if (before is null)
        {
            return null;
        }

        const string sql = """
            UPDATE money_os.emprestimos
            SET
                despesa = @Despesa,
                data = @Data,
                valor = @Valor,
                categoria = @Categoria,
                tipo_pagamento = @TipoPagamento,
                banco = @Banco,
                pessoa = @Pessoa,
                situacao = @Situacao
            WHERE id = @Id AND user_id = @UserId
            RETURNING
                id,
                despesa,
                pessoa,
                categoria,
                tipo_pagamento,
                banco,
                data,
                valor,
                situacao
            """;

        var parameters = new DynamicParameters(BuildParameters(userId, command));
        parameters.Add("Id", id);
        var row = await conn.QuerySingleAsync<LoanRow>(
            new CommandDefinition(sql, parameters, tx, cancellationToken: cancellationToken));

        var previous = before.ToData();
        await CommitAndNotifyAsync(
            conn,
            tx,
            userId,
            new NotionChange(
                id,
                before.notion_id,
                NotionJobOperation.Update,
                previous,
                ToData(command).DiffFrom(previous),
                NotionEntity.Loan),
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

        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM money_os.emprestimos WHERE id = @Id AND user_id = @UserId",
            new { Id = id, UserId = userId },
            tx,
            cancellationToken: cancellationToken));

        await CommitAndNotifyAsync(
            conn,
            tx,
            userId,
            new NotionChange(
                id, before.notion_id, NotionJobOperation.Delete, before.ToData(), [], NotionEntity.Loan),
            cancellationToken);
        return true;
    }

    private static Task<NotionLoanRow?> LockRowAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        Guid userId,
        long id,
        CancellationToken cancellationToken) =>
        conn.QuerySingleOrDefaultAsync<NotionLoanRow>(new CommandDefinition(
            $"SELECT {NotionLoanRow.Columns} FROM money_os.emprestimos WHERE id = @Id AND user_id = @UserId FOR UPDATE",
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

    private static NotionTransactionData ToData(LoanWriteCommand command) => new(
        command.Description,
        command.Date,
        string.Empty,
        command.AmountCents / 100m,
        command.Bank,
        command.CategoryName,
        command.Person,
        command.Paid ? LoanFields.Paid : LoanFields.Unpaid,
        ToDbPaymentMethod(command.PaymentMethod));

    private static object BuildParameters(Guid userId, LoanWriteCommand command) => new
    {
        UserId = userId,
        Despesa = command.Description,
        Data = command.Date.ToDateTime(TimeOnly.MinValue),
        Valor = command.AmountCents / 100m,
        Categoria = command.CategoryName,
        TipoPagamento = ToDbPaymentMethod(command.PaymentMethod),
        Banco = command.Bank,
        Pessoa = command.Person,
        Situacao = command.Paid ? LoanFields.Paid : LoanFields.Unpaid,
    };

    internal static string NormalizePaymentMethod(string? raw) =>
        (raw ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "débito" or "debito" or "debit" => "debit",
            "crédito" or "credito" or "credit" => "credit",
            "boleto" => "boleto",
            _ => "pix",
        };

    internal static string ToDbPaymentMethod(string method) =>
        method switch
        {
            "debit" => "Débito",
            "credit" => "Crédito",
            "boleto" => "Boleto",
            _ => "Pix",
        };

    internal static LoanDto MapRow(LoanRow row)
    {
        var categoryName = DomainMappers.NormalizeCategoryName(row.categoria);
        var paid = string.Equals((row.situacao ?? string.Empty).Trim(), "pago", StringComparison.OrdinalIgnoreCase);

        return new LoanDto(
            Id: row.id.ToString(CultureInfo.InvariantCulture),
            Description: row.despesa.Trim(),
            Person: (row.pessoa ?? string.Empty).Trim(),
            CategoryId: DomainMappers.ToCategoryId(categoryName),
            PaymentMethod: NormalizePaymentMethod(row.tipo_pagamento),
            Bank: DomainMappers.NormalizeBank(row.banco),
            Date: row.data.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            AmountCents: DomainMappers.ToCents(row.valor),
            Paid: paid);
    }

    internal sealed record LoanRow(
        long id,
        string despesa,
        string? pessoa,
        string? categoria,
        string? tipo_pagamento,
        string? banco,
        DateOnly data,
        decimal valor,
        string? situacao);
}
