using ControleGastos.Api.Common.Data;

namespace ControleGastos.Api.Tests;

public sealed class PeriodCalculatorTests
{
    [Fact]
    public void GetPeriodRange_CalendarMonth_ReturnsFirstToLastDay()
    {
        var period = PeriodCalculator.GetPeriodRange(new DateOnly(2026, 12, 21), 1);
        Assert.Equal(new DateOnly(2026, 12, 1), period.Start);
        Assert.Equal(new DateOnly(2026, 12, 31), period.End);
        Assert.Equal("Dezembro 2026", period.Label);
    }

    [Fact]
    public void GetPeriodRange_CustomStartDay_HandlesBeforeAndAfterCutoff()
    {
        var after = PeriodCalculator.GetPeriodRange(new DateOnly(2026, 12, 15), 10);
        Assert.Equal(new DateOnly(2026, 12, 10), after.Start);
        Assert.Equal(new DateOnly(2027, 1, 9), after.End);

        var before = PeriodCalculator.GetPeriodRange(new DateOnly(2026, 12, 5), 10);
        Assert.Equal(new DateOnly(2026, 11, 10), before.Start);
        Assert.Equal(new DateOnly(2026, 12, 9), before.End);
    }

    [Fact]
    public void DomainMappers_NormalizesTransferenciaAndCentsPrecisely()
    {
        Assert.Equal("Transferência", DomainMappers.NormalizeCategoryName("Transferencia"));
        Assert.Equal("cat-transferencia", DomainMappers.ToCategoryId("Transferência"));
        Assert.Equal("cat-transferencia", DomainMappers.ToCategoryId("Transferencia"));
        Assert.Equal(345_000L, DomainMappers.ToCents(3450.00m));
        Assert.Equal(566_667L, DomainMappers.ToCents(-5666.67m));
        Assert.Equal("income", DomainMappers.NormalizeTransactionType("Receita"));
        Assert.Equal("expense", DomainMappers.NormalizeTransactionType("Despesa"));
    }
}
