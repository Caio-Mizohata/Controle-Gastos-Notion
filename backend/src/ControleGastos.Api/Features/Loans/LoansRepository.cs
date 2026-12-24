using System.Globalization;
using Dapper;
using ControleGastos.Api.Common.Data;

namespace ControleGastos.Api.Features.Loans;

public interface ILoansRepository
{
    Task<IReadOnlyList<LoanDto>> ListAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<LoanDto> CreateAsync(Guid userId, LoanWriteCommand command, CancellationToken cancellationToken = default);
    Task<LoanDto?> UpdateAsync(Guid userId, long id, LoanWriteCommand command, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid userId, long id, CancellationToken cancellationToken = default);
}

public sealed class LoansRepository(IDatabaseConnectionFactory db) : ILoansRepository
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

        var row = await conn.QuerySingleAsync<LoanRow>(
            new CommandDefinition(
                sql,
                BuildParameters(userId, command),
                cancellationToken: cancellationToken));

        return MapRow(row);
    }

    public async Task<LoanDto?> UpdateAsync(Guid userId, long id, LoanWriteCommand command, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);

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

        var row = await conn.QuerySingleOrDefaultAsync<LoanRow>(
            new CommandDefinition(sql, parameters, cancellationToken: cancellationToken));

        return row is null ? null : MapRow(row);
    }

    public async Task<bool> DeleteAsync(Guid userId, long id, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);

        const string sql = "DELETE FROM money_os.emprestimos WHERE id = @Id AND user_id = @UserId";
        var affected = await conn.ExecuteAsync(
            new CommandDefinition(sql, new { Id = id, UserId = userId }, cancellationToken: cancellationToken));

        return affected > 0;
    }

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
        Situacao = command.Paid ? "Pago" : "Não Pago",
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
