namespace ControleGastos.Api.Features.Transactions;

public sealed record TransactionDto(
    string Id,
    string Title,
    string Type,
    string CategoryId,
    string Bank,
    string Date,
    long AmountCents);

public sealed record UpsertTransactionRequest(
    string Title,
    string Type,
    string CategoryId,
    string Bank,
    string Date,
    long AmountCents);

public sealed record TransactionWriteCommand(
    string Title,
    string Type,
    string CategoryName,
    string Bank,
    DateOnly Date,
    long AmountCents);

public sealed record TransactionQueryFilter(
    string? Search = null,
    DateOnly? Start = null,
    DateOnly? End = null,
    string? Type = null,
    string? Category = null,
    string? Bank = null,
    int? Limit = null,
    int? Offset = null);
