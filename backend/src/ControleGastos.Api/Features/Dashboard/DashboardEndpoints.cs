using System.Security.Claims;
using ControleGastos.Api.Features.Auth;

namespace ControleGastos.Api.Features.Dashboard;

public static class DashboardEndpoints
{
    public static RouteGroupBuilder MapDashboardEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/dashboard/summary", async (
            IDashboardRepository repo,
            DateOnly? referenceDate,
            int? monthStartDay,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var date = referenceDate ?? DateOnly.FromDateTime(DateTime.Today);
            var summary = await repo.GetSummaryAsync(user.GetRequiredUserId(), date, monthStartDay ?? 1, ct);
            return Results.Ok(summary);
        })
        .WithName("GetDashboardSummary");

        return api;
    }
}
