namespace ControleGastos.Api.Features.Loans;

public sealed record LoanDto(
    string Id,
    string Description,
    string Person,
    string CategoryId,
    string PaymentMethod,
    string Bank,
    string Date,
    long AmountCents,
    bool Paid);

public sealed record UpsertLoanRequest(
    string? Description,
    string? Person,
    string? CategoryId,
    string? PaymentMethod,
    string? Bank,
    string? Date,
    long AmountCents,
    bool Paid);

public sealed record LoanWriteCommand(
    string Description,
    string Person,
    string CategoryName,
    string PaymentMethod,
    string Bank,
    DateOnly Date,
    long AmountCents,
    bool Paid);
