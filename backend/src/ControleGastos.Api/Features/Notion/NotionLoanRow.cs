using ControleGastos.Api.Features.Loans;

namespace ControleGastos.Api.Features.Notion;

/// <summary>What a queue job is about: values of notion_outbox.entity and of the "entity" query parameter.</summary>
public static class NotionEntity
{
    public const string Transaction = "transaction";
    public const string Loan = "loan";

    public static readonly IReadOnlyList<string> All = [Transaction, Loan];
}

/// <summary>A loan as the queue reads it, with the SELECT list that fills it.</summary>
internal sealed record NotionLoanRow(
    long id,
    Guid? notion_id,
    string despesa,
    DateOnly data,
    decimal valor,
    string? categoria,
    string? tipo_pagamento,
    string? banco,
    string? pessoa,
    string? situacao)
{
    public const string Columns =
        "id, notion_id, despesa, data, valor, categoria, tipo_pagamento, banco, pessoa, situacao";

    public NotionTransactionData ToData() => new(
        despesa,
        data,
        string.Empty,
        Math.Abs(valor),
        banco ?? string.Empty,
        categoria ?? string.Empty,
        pessoa,
        situacao ?? LoanFields.Unpaid,
        tipo_pagamento);
}

/// <summary>Loan values as each side writes them.</summary>
internal static class LoanFields
{
    public const string Paid = "Pago";
    public const string Unpaid = "Não Pago";

    private static readonly string[] PaidNames = ["pago", "paga", "quitado", "paid"];
    private static readonly string[] UnpaidNames = ["nao pago", "nao paga", "pendente", "em aberto", "aberto", "unpaid"];

    public static bool IsPaid(string? status) => PaidNames.Contains(NotionPageParser.NormalizeKey(status ?? string.Empty));

    /// <summary>The option of the column with that meaning, or the app's own name for it.</summary>
    public static string ChooseStatus(bool paid, IReadOnlyList<string> options)
    {
        var names = paid ? PaidNames : UnpaidNames;
        return names
            .Select(name => options.FirstOrDefault(o => NotionPageParser.NormalizeKey(o) == name))
            .FirstOrDefault(option => option is not null)
            ?? (paid ? Paid : Unpaid);
    }

    public static string ToDbStatus(string? status) => IsPaid(status) ? Paid : Unpaid;

    public static string ToDbPaymentMethod(string? method) =>
        LoansRepository.ToDbPaymentMethod(LoansRepository.NormalizePaymentMethod(method));
}
