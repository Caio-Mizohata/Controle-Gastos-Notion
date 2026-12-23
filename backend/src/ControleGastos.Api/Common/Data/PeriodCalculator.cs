namespace ControleGastos.Api.Common.Data;

public sealed record PeriodRange(
    DateOnly Start,
    DateOnly End,
    int Year,
    int Month,
    string Label,
    string ShortLabel);

public static class PeriodCalculator
{
    private static readonly string[] MonthNames =
    [
        "Janeiro", "Fevereiro", "Março", "Abril", "Maio", "Junho",
        "Julho", "Agosto", "Setembro", "Outubro", "Novembro", "Dezembro",
    ];

    private static readonly string[] MonthShortNames =
    [
        "Jan", "Fev", "Mar", "Abr", "Mai", "Jun",
        "Jul", "Ago", "Set", "Out", "Nov", "Dez",
    ];

    public static PeriodRange GetPeriodRange(DateOnly referenceDate, int monthStartDay = 1)
    {
        var clamped = Math.Clamp(monthStartDay, 1, 28);
        if (clamped == 1 || referenceDate.Day >= clamped)
        {
            return BuildForAnchor(referenceDate.Year, referenceDate.Month, clamped);
        }

        var prev = referenceDate.AddMonths(-1);
        return BuildForAnchor(prev.Year, prev.Month, clamped);
    }

    public static IReadOnlyList<PeriodRange> GetLastNPeriods(
        DateOnly referenceDate,
        int count,
        int monthStartDay = 1)
    {
        var clamped = Math.Clamp(monthStartDay, 1, 28);
        var current = GetPeriodRange(referenceDate, clamped);
        var anchor = new DateOnly(current.Year, current.Month, 1);

        var result = new List<PeriodRange>(count);
        for (var offset = -(count - 1); offset <= 0; offset++)
        {
            var target = anchor.AddMonths(offset);
            result.Add(BuildForAnchor(target.Year, target.Month, clamped));
        }

        return result;
    }

    private static PeriodRange BuildForAnchor(int year, int month, int clampedStartDay)
    {
        var startDay = Math.Min(clampedStartDay, DateTime.DaysInMonth(year, month));
        var start = new DateOnly(year, month, startDay);

        DateOnly end;
        if (clampedStartDay == 1)
        {
            end = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        }
        else
        {
            var next = start.AddMonths(1);
            var endDay = Math.Min(clampedStartDay - 1, DateTime.DaysInMonth(next.Year, next.Month));
            end = new DateOnly(next.Year, next.Month, endDay);
        }

        return new PeriodRange(
            Start: start,
            End: end,
            Year: year,
            Month: month,
            Label: $"{MonthNames[month - 1]} {year}",
            ShortLabel: MonthShortNames[month - 1]);
    }
}
