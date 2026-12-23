namespace ControleGastos.Api.Features.Settings;

public static class SettingsEndpoints
{
    public static RouteGroupBuilder MapSettingsEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/settings", async (ISettingsRepository repo, CancellationToken ct) =>
        {
            var settings = await repo.GetAsync(ct);
            return Results.Ok(settings);
        })
        .WithName("GetSettings");

        api.MapPut("/settings", async (
            UserSettingsDto request,
            ISettingsRepository repo,
            CancellationToken ct) =>
        {
            if (request.Profile is null || request.Preferences is null)
            {
                return Results.BadRequest(new { message = "Informe perfil e preferências." });
            }

            if (request.Preferences.MonthStartDay is < 1 or > 28)
            {
                return Results.BadRequest(new { message = "O dia de início do mês deve estar entre 1 e 28." });
            }

            var updated = await repo.UpdateAsync(request, ct);
            return Results.Ok(updated);
        })
        .WithName("UpdateSettings");

        api.MapPut("/settings/password", async (
            ChangePasswordRequest request,
            ISettingsRepository repo,
            CancellationToken ct) =>
        {
            var (ok, message) = await repo.ChangePasswordAsync(
                request.CurrentPassword,
                request.NewPassword,
                ct);

            return ok
                ? Results.Ok(new { message })
                : Results.BadRequest(new { message });
        })
        .WithName("ChangePassword");

        return api;
    }
}
