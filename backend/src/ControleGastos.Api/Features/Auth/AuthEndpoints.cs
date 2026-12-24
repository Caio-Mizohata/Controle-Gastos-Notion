using System.Net.Mail;
using System.Security.Claims;
using ControleGastos.Api.Common.Security;

namespace ControleGastos.Api.Features.Auth;

public static class AuthEndpoints
{
    private const string InvalidCredentials = "E-mail ou senha inválidos.";
    private const string WrongCurrentPassword = "A senha atual informada está incorreta.";
    private const string EmailTaken = "Este e-mail já está cadastrado.";
    private const int MaxNameLength = 100;
    private const int MaxEmailLength = 254;

    public static bool IsRegistrationOpen(IConfiguration configuration) =>
        configuration.GetValue("Auth:AllowRegistration", false);

    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").AddEndpointFilter(MapBusyHasherTo503);

        auth.MapPost("/register", RegisterAsync)
            .AllowAnonymous()
            .RequireRateLimiting(AuthRateLimiting.PerIpPolicy)
            .WithName("Register");

        auth.MapPost("/login", LoginAsync)
            .AllowAnonymous()
            .RequireRateLimiting(AuthRateLimiting.PerIpPolicy)
            .WithName("Login");

        auth.MapPost("/logout", async (
            HttpContext context,
            SessionManager sessions,
            ILoggerFactory loggers,
            CancellationToken ct) =>
        {
            await sessions.SignOutAsync(context, ct);
            Audit(loggers).LogInformation("Logout do usuário {UserId}", context.User.GetRequiredUserId());
            return Results.NoContent();
        })
        .WithName("Logout");

        auth.MapPost("/logout-all", async (
            HttpContext context,
            IAuthRepository repository,
            SessionManager sessions,
            ILoggerFactory loggers,
            CancellationToken ct) =>
        {
            var userId = context.User.GetRequiredUserId();
            await repository.DeleteAllSessionsAsync(userId, ct);
            sessions.ClearCookie(context);
            Audit(loggers).LogInformation("Todas as sessões do usuário {UserId} foram revogadas", userId);
            return Results.NoContent();
        })
        .WithName("LogoutAll");

        auth.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new AuthUserDto(
            user.GetRequiredUserId(),
            user.FindFirstValue(ClaimTypes.Name) ?? string.Empty,
            user.FindFirstValue(ClaimTypes.Email) ?? string.Empty)))
        .WithName("GetCurrentUser");

        auth.MapPut("/email", ChangeEmailAsync).WithName("ChangeEmail");

        return api;
    }

    /// <summary>Handler of PUT /api/settings/password.</summary>
    public static async Task<IResult> ChangePasswordAsync(
        Settings.ChangePasswordRequest request,
        HttpContext context,
        IAuthRepository repository,
        IPasswordHashingService hasher,
        SessionManager sessions,
        AccountAttemptLimiter limiter,
        ILoggerFactory loggers,
        CancellationToken ct)
    {
        if (PasswordPolicy.Validate(request.NewPassword) is { } passwordError)
        {
            return Results.BadRequest(new { message = passwordError });
        }

        var userId = context.User.GetRequiredUserId();
        if (await ConfirmPasswordAsync(userId, request.CurrentPassword, context, repository, hasher, limiter, loggers, ct)
            is { } failure)
        {
            return failure;
        }

        var hash = await hasher.HashAsync(request.NewPassword, ct);
        await repository.UpdatePasswordAsync(userId, hash, sessions.ReadTokenHash(context), ct);
        Audit(loggers).LogInformation(
            "Senha do usuário {UserId} alterada; outras sessões revogadas", userId);
        return Results.Ok(new { message = "Sua senha de acesso foi atualizada." });
    }

    public static async ValueTask<object?> MapBusyHasherTo503(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (PasswordHasherBusyException)
        {
            context.HttpContext.Response.Headers.RetryAfter = "5";
            return Results.Json(
                new { message = "Servidor ocupado. Tente novamente em instantes." },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRequest request,
        HttpContext context,
        IConfiguration configuration,
        IAuthRepository repository,
        IPasswordHashingService hasher,
        SessionManager sessions,
        ILoggerFactory loggers,
        CancellationToken ct)
    {
        if (!IsRegistrationOpen(configuration))
        {
            return Results.Json(
                new { message = "O cadastro de novas contas está fechado." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length is 0 or > MaxNameLength)
        {
            return Results.BadRequest(new { message = $"Informe seu nome (até {MaxNameLength} caracteres)." });
        }

        if (!TryNormalizeEmail(request.Email, out var email))
        {
            return Results.BadRequest(new { message = "Informe um e-mail válido." });
        }

        if (PasswordPolicy.Validate(request.Password) is { } passwordError)
        {
            return Results.BadRequest(new { message = passwordError });
        }

        var hash = await hasher.HashAsync(request.Password!, ct);
        var user = new AuthUser(Guid.NewGuid(), name, email, hash);
        if (!await repository.TryCreateUserAsync(user, ct))
        {
            return Results.Conflict(new { message = EmailTaken });
        }

        await sessions.SignInAsync(context, user.Id, ct);
        Audit(loggers).LogInformation("Conta {UserId} criada", user.Id);
        return Results.Created("/api/auth/me", new { user = new AuthUserDto(user.Id, name, email) });
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        HttpContext context,
        IAuthRepository repository,
        IPasswordHashingService hasher,
        SessionManager sessions,
        AccountAttemptLimiter limiter,
        ILoggerFactory loggers,
        CancellationToken ct)
    {
        var password = request.Password ?? string.Empty;
        if (!TryNormalizeEmail(request.Email, out var email) ||
            password.Length is 0 or > PasswordPolicy.MaxLength)
        {
            return Unauthorized(InvalidCredentials);
        }

        if (!limiter.TryAcquire($"login:{email}", context))
        {
            return TooManyAttempts();
        }

        var user = await repository.FindByEmailAsync(email, ct);
        if (user is null)
        {
            // Same cost as a real check, so response time does not reveal which e-mails exist.
            await hasher.VerifyDummyAsync(password, ct);
            Audit(loggers).LogWarning("Falha de login: conta inexistente");
            return Unauthorized(InvalidCredentials);
        }

        if (!await hasher.VerifyAsync(password, user.PasswordHash, ct))
        {
            Audit(loggers).LogWarning("Falha de login do usuário {UserId}", user.Id);
            return Unauthorized(InvalidCredentials);
        }

        await sessions.SignInAsync(context, user.Id, ct);
        Audit(loggers).LogInformation("Login do usuário {UserId}", user.Id);
        return Results.Ok(new { user = new AuthUserDto(user.Id, user.Name, user.Email) });
    }

    private static async Task<IResult> ChangeEmailAsync(
        ChangeEmailRequest request,
        HttpContext context,
        IAuthRepository repository,
        IPasswordHashingService hasher,
        SessionManager sessions,
        AccountAttemptLimiter limiter,
        ILoggerFactory loggers,
        CancellationToken ct)
    {
        if (!TryNormalizeEmail(request.NewEmail, out var email))
        {
            return Results.BadRequest(new { message = "Informe um e-mail válido." });
        }

        var userId = context.User.GetRequiredUserId();
        if (await ConfirmPasswordAsync(userId, request.CurrentPassword, context, repository, hasher, limiter, loggers, ct)
            is { } failure)
        {
            return failure;
        }

        if (!await repository.TryUpdateEmailAsync(userId, email, sessions.ReadTokenHash(context), ct))
        {
            return Results.Conflict(new { message = EmailTaken });
        }

        Audit(loggers).LogInformation(
            "E-mail do usuário {UserId} alterado; outras sessões revogadas", userId);
        return Results.Ok(new
        {
            user = new AuthUserDto(userId, context.User.FindFirstValue(ClaimTypes.Name) ?? string.Empty, email),
        });
    }

    /// <summary>Returns null when the current password is right; otherwise the response to send.</summary>
    private static async Task<IResult?> ConfirmPasswordAsync(
        Guid userId,
        string? currentPassword,
        HttpContext context,
        IAuthRepository repository,
        IPasswordHashingService hasher,
        AccountAttemptLimiter limiter,
        ILoggerFactory loggers,
        CancellationToken ct)
    {
        if (!limiter.TryAcquire($"confirm:{userId:D}", context))
        {
            return TooManyAttempts();
        }

        var user = await repository.FindByIdAsync(userId, ct);
        if (user is not null &&
            currentPassword is { Length: > 0 and <= PasswordPolicy.MaxLength } &&
            await hasher.VerifyAsync(currentPassword, user.PasswordHash, ct))
        {
            return null;
        }

        Audit(loggers).LogWarning("Confirmação de senha incorreta do usuário {UserId}", userId);
        return Results.BadRequest(new { message = WrongCurrentPassword });
    }

    internal static bool TryNormalizeEmail(string? raw, out string email)
    {
        email = (raw ?? string.Empty).Trim().ToLowerInvariant();
        return email.Length is > 0 and <= MaxEmailLength &&
            MailAddress.TryCreate(email, out var parsed) &&
            parsed.Address == email &&
            !email.Any(char.IsWhiteSpace);
    }

    private static IResult Unauthorized(string message) =>
        Results.Json(new { message }, statusCode: StatusCodes.Status401Unauthorized);

    private static IResult TooManyAttempts() => Results.Json(
        new { message = AuthRateLimiting.RejectionMessage },
        statusCode: StatusCodes.Status429TooManyRequests);

    private static ILogger Audit(ILoggerFactory loggers) => loggers.CreateLogger("ControleGastos.Auth");
}
