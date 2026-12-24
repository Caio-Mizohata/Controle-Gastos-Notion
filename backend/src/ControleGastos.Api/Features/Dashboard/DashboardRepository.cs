using Dapper;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Transactions;

namespace ControleGastos.Api.Features.Dashboard;

public interface IDashboardRepository
{
    Task<DashboardSummaryDto> GetSummaryAsync(
        Guid userId,
        DateOnly referenceDate,
        int monthStartDay = 1,
        CancellationToken cancellationToken = default);
}

public sealed class DashboardRepository(IDatabaseConnectionFactory db) : IDashboardRepository
{
    public async Task<DashboardSummaryDto> GetSummaryAsync(
        Guid userId,
        DateOnly referenceDate,
        int monthStartDay = 1,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);

        var clampedDay = Math.Clamp(monthStartDay, 1, 28);
        var currentPeriod = PeriodCalculator.GetPeriodRange(referenceDate, clampedDay);
        var sixPeriods = PeriodCalculator.GetLastNPeriods(referenceDate, 6, clampedDay);
        var windowStart = sixPeriods[0].Start.ToDateTime(TimeOnly.MinValue);
        var windowEnd = sixPeriods[^1].End.ToDateTime(TimeOnly.MinValue);
        var currentStart = currentPeriod.Start.ToDateTime(TimeOnly.MinValue);
        var currentEnd = currentPeriod.End.ToDateTime(TimeOnly.MinValue);

        // 1. Current period totals aggregated in PostgreSQL
        const string totalsSql = """
            SELECT
                COALESCE(SUM(ABS(valor)) FILTER (WHERE LOWER(TRIM(tipo)) IN ('receita', 'entrada', 'income')), 0) AS income_total,
                COALESCE(SUM(ABS(valor)) FILTER (WHERE LOWER(TRIM(tipo)) NOT IN ('receita', 'entrada', 'income')), 0) AS expense_total
            FROM money_os.ccn_transacoes
            WHERE user_id = @UserId AND data_transacao >= @Start AND data_transacao <= @End
            """;

        var totals = await conn.QuerySingleAsync<PeriodTotalsRow>(
            new CommandDefinition(totalsSql, new { UserId = userId, Start = currentStart, End = currentEnd }, cancellationToken: cancellationToken));

        var incomeCents = DomainMappers.ToCents(totals.income_total);
        var expenseCents = DomainMappers.ToCents(totals.expense_total);
        var balanceCents = incomeCents - expenseCents;

        // 2. 6-month series: use vw_resumo_mensal when monthStartDay == 1, or indexed range query otherwise
        List<MonthlySeriesPointDto> series;
        if (clampedDay == 1)
        {
            const string monthlyViewSql = """
                SELECT
                    mes_referencia,
                    COALESCE(total_receitas, 0) AS total_receitas,
                    COALESCE(total_despesas, 0) AS total_despesas
                FROM money_os.vw_resumo_mensal
                WHERE user_id = @UserId AND mes_referencia >= @WindowStart AND mes_referencia <= @WindowEnd
                ORDER BY mes_referencia ASC
                """;

            var viewRows = (await conn.QueryAsync<MonthlyViewRow>(
                new CommandDefinition(
                    monthlyViewSql,
                    new { UserId = userId, WindowStart = windowStart, WindowEnd = windowEnd },
                    cancellationToken: cancellationToken)))
                .ToDictionary(r => (r.mes_referencia.Year, r.mes_referencia.Month));

            series = sixPeriods.Select(p =>
            {
                viewRows.TryGetValue((p.Year, p.Month), out var row);
                return new MonthlySeriesPointDto(
                    Start: p.Start.ToString("yyyy-MM-dd"),
                    End: p.End.ToString("yyyy-MM-dd"),
                    Label: p.Label,
                    ShortLabel: p.ShortLabel,
                    IncomeCents: row is not null ? DomainMappers.ToCents(row.total_receitas) : 0L,
                    ExpenseCents: row is not null ? DomainMappers.ToCents(row.total_despesas) : 0L);
            }).ToList();
        }
        else
        {
            const string rangeSql = """
                SELECT
                    data_transacao,
                    tipo,
                    valor
                FROM money_os.ccn_transacoes
                WHERE user_id = @UserId AND data_transacao >= @WindowStart AND data_transacao <= @WindowEnd
                """;

            var windowRows = (await conn.QueryAsync<WindowRow>(
                new CommandDefinition(
                    rangeSql,
                    new { UserId = userId, WindowStart = windowStart, WindowEnd = windowEnd },
                    cancellationToken: cancellationToken))).ToList();

            series = sixPeriods.Select(p =>
            {
                decimal inc = 0m;
                decimal exp = 0m;
                foreach (var r in windowRows)
                {
                    var d = r.data_transacao;
                    if (d < p.Start || d > p.End) continue;
                    if (DomainMappers.NormalizeTransactionType(r.tipo) == "income")
                        inc += Math.Abs(r.valor);
                    else
                        exp += Math.Abs(r.valor);
                }

                return new MonthlySeriesPointDto(
                    Start: p.Start.ToString("yyyy-MM-dd"),
                    End: p.End.ToString("yyyy-MM-dd"),
                    Label: p.Label,
                    ShortLabel: p.ShortLabel,
                    IncomeCents: DomainMappers.ToCents(inc),
                    ExpenseCents: DomainMappers.ToCents(exp));
            }).ToList();
        }

        var sixMonthAverageIncomeCents = series.Count > 0
            ? (long)Math.Round(series.Sum(s => s.IncomeCents) / (decimal)series.Count, MidpointRounding.AwayFromZero)
            : 0L;

        // 3. Expenses by category for donut chart (GROUP BY in PostgreSQL)
        const string categorySql = """
            SELECT
                COALESCE(NULLIF(TRIM(categoria), ''), 'Sem categoria') AS categoria,
                COALESCE(SUM(ABS(valor)), 0) AS total_valor
            FROM money_os.ccn_transacoes
            WHERE user_id = @UserId AND data_transacao >= @Start
              AND data_transacao <= @End
              AND LOWER(TRIM(tipo)) NOT IN ('receita', 'entrada', 'income')
            GROUP BY COALESCE(NULLIF(TRIM(categoria), ''), 'Sem categoria')
            ORDER BY total_valor DESC
            """;

        var categoryRows = await conn.QueryAsync<CategoryTotalRow>(
            new CommandDefinition(categorySql, new { UserId = userId, Start = currentStart, End = currentEnd }, cancellationToken: cancellationToken));

        var mergedCategories = new Dictionary<string, (string Name, decimal Total)>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in categoryRows)
        {
            var name = DomainMappers.NormalizeCategoryName(row.categoria);
            var id = DomainMappers.ToCategoryId(name);
            mergedCategories[id] = mergedCategories.TryGetValue(id, out var existing)
                ? (existing.Name, existing.Total + row.total_valor)
                : (name, row.total_valor);
        }

        var expensesByCategory = mergedCategories
            .Select(kvp =>
            {
                var cents = DomainMappers.ToCents(kvp.Value.Total);
                var pct = expenseCents > 0
                    ? Math.Round((cents / (decimal)expenseCents) * 100m, 1, MidpointRounding.AwayFromZero)
                    : 0m;
                return new CategoryBreakdownItemDto(kvp.Key, kvp.Value.Name, cents, pct);
            })
            .OrderByDescending(c => c.TotalCents)
            .ToList();

        // 4. Recent 5 transactions (LIMIT 5 in PostgreSQL)
        const string recentSql = """
            SELECT
                id,
                descricao,
                tipo,
                categoria,
                banco,
                data_transacao,
                valor
            FROM money_os.ccn_transacoes
            WHERE user_id = @UserId AND data_transacao >= @Start AND data_transacao <= @End
            ORDER BY data_transacao DESC, id DESC
            LIMIT 5
            """;

        var recentRows = await conn.QueryAsync<TransactionsRepository.TransactionRow>(
            new CommandDefinition(recentSql, new { UserId = userId, Start = currentStart, End = currentEnd }, cancellationToken: cancellationToken));

        var recentTransactions = recentRows.Select(TransactionsRepository.MapRow).ToList();

        return new DashboardSummaryDto(
            PeriodLabel: currentPeriod.Label,
            PeriodStart: currentPeriod.Start.ToString("yyyy-MM-dd"),
            PeriodEnd: currentPeriod.End.ToString("yyyy-MM-dd"),
            BalanceCents: balanceCents,
            IncomeCents: incomeCents,
            ExpenseCents: expenseCents,
            SixMonthAverageIncomeCents: sixMonthAverageIncomeCents,
            LastSixMonths: series,
            ExpensesByCategory: expensesByCategory,
            RecentTransactions: recentTransactions);
    }

    private sealed record PeriodTotalsRow(decimal income_total, decimal expense_total);
    private sealed record MonthlyViewRow(DateOnly mes_referencia, decimal total_receitas, decimal total_despesas);
    private sealed record WindowRow(DateOnly data_transacao, string tipo, decimal valor);
    private sealed record CategoryTotalRow(string categoria, decimal total_valor);
}
