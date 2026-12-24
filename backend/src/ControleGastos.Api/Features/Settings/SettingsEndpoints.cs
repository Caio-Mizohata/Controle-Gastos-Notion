using System.Security.Claims;
using ControleGastos.Api.Features.Auth;

namespace ControleGastos.Api.Features.Settings;

public static class SettingsEndpoints
{
    public static RouteGroupBuilder MapSettingsEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/settings", async (ISettingsRepository repo, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var settings = await repo.GetAsync(user.GetRequiredUserId(), ct);
            return Results.Ok(settings);
        })
        .WithName("GetSettings");

        api.MapPut("/settings", async (
            UserSettingsDto request,
            ISettingsRepository repo,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            if (request.Profile is null || request.Preferences is null)
            {
                return Results.BadRequest(new { message = "Informe perfil e preferências." });
            }

            if (string.IsNullOrWhiteSpace(request.Profile.Name) || request.Profile.Name.Trim().Length > 100)
            {
                return Results.BadRequest(new { message = "Informe seu nome (até 100 caracteres)." });
            }

            if (request.Preferences.MonthStartDay is < 1 or > 28)
            {
                return Results.BadRequest(new { message = "O dia de início do mês deve estar entre 1 e 28." });
            }

            var updated = await repo.UpdateAsync(user.GetRequiredUserId(), request, ct);
            return Results.Ok(updated);
        })
        .WithName("UpdateSettings");

        api.MapPut("/settings/password", AuthEndpoints.ChangePasswordAsync)
            .AddEndpointFilter(AuthEndpoints.MapBusyHasherTo503)
            .WithName("ChangePassword");

        return api;
    }
}
