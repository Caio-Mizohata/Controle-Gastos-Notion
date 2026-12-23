using ControleGastos.Api.Features.Transactions;

namespace ControleGastos.Api.Features.Dashboard;

public sealed record MonthlySeriesPointDto(
    string Start,
    string End,
    string Label,
    string ShortLabel,
    long IncomeCents,
    long ExpenseCents);

public sealed record CategoryBreakdownItemDto(
    string CategoryId,
    string CategoryName,
    long TotalCents,
    decimal Percentage);

public sealed record DashboardSummaryDto(
    string PeriodLabel,
    string PeriodStart,
    string PeriodEnd,
    long BalanceCents,
    long IncomeCents,
    long ExpenseCents,
    long SixMonthAverageIncomeCents,
    IReadOnlyList<MonthlySeriesPointDto> LastSixMonths,
    IReadOnlyList<CategoryBreakdownItemDto> ExpensesByCategory,
    IReadOnlyList<TransactionDto> RecentTransactions);
