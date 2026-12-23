namespace ControleGastos.Api.Features.Loans;

public static class LoansEndpoints
{
    public static RouteGroupBuilder MapLoansEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/loans", async (ILoansRepository repo, CancellationToken ct) =>
        {
            var items = await repo.ListAsync(ct);
            return Results.Ok(items);
        })
        .WithName("GetLoans");

        return api;
    }
}
