using ControleGastos.Api.Common.Data;

namespace ControleGastos.Api.Features.Categories;

public static class CategoriesEndpoints
{
    public static RouteGroupBuilder MapCategoriesEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/categories", async (ICategoriesRepository repo, CancellationToken ct) =>
        {
            var items = await repo.ListAsync(ct);
            return Results.Ok(items);
        })
        .WithName("GetCategories");

        api.MapGet("/categories/summary", async (
            ICategoriesRepository repo,
            DateOnly? start,
            DateOnly? end,
            CancellationToken ct) =>
        {
            var period = PeriodCalculator.GetPeriodRange(DateOnly.FromDateTime(DateTime.Today));
            var items = await repo.ListSummaryAsync(start ?? period.Start, end ?? period.End, ct);
            return Results.Ok(items);
        })
        .WithName("GetCategoriesSummary");

        return api;
    }
}
