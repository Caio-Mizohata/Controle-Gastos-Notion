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
