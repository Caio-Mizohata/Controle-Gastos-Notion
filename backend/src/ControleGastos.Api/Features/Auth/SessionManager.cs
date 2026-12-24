using System.Security.Cryptography;
using System.Text;

namespace ControleGastos.Api.Features.Auth;

/// <summary>Issues, renews and ends cookie sessions. Only the SHA-256 of the token reaches the database.</summary>
public sealed class SessionManager(
    IAuthRepository repository,
    IHostEnvironment environment,
    TimeProvider timeProvider)
{
    public static readonly TimeSpan IdleLifetime = TimeSpan.FromDays(7);
    public static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan RenewInterval = TimeSpan.FromDays(1);

    // "__Host-" requires Secure, and development runs over plain HTTP.
    private bool IsSecure => !environment.IsDevelopment();
    public string CookieName => IsSecure ? "__Host-cg_session" : "cg_session";

    public static string HashToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public string? ReadTokenHash(HttpContext context) =>
        context.Request.Cookies.TryGetValue(CookieName, out var token) && !string.IsNullOrWhiteSpace(token)
            ? HashToken(token)
            : null;

    /// <summary>Always creates a new token, ending the session the browser had before.</summary>
    public async Task SignInAsync(HttpContext context, Guid userId, CancellationToken cancellationToken)
    {
        if (ReadTokenHash(context) is { } previous)
        {
            await repository.DeleteSessionAsync(previous, cancellationToken);
        }

        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var now = timeProvider.GetUtcNow();
        var expiresAt = now + IdleLifetime;

        await repository.CreateSessionAsync(
            HashToken(token), userId, now, expiresAt, now + AbsoluteLifetime, cancellationToken);
        context.Response.Cookies.Append(CookieName, token, CreateCookieOptions(expiresAt));
    }

    /// <summary>Validates the request cookie and extends the session at most once a day.</summary>
    public async Task<AuthSession?> ValidateAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (ReadTokenHash(context) is not { } tokenHash)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        var session = await repository.FindActiveSessionAsync(tokenHash, now, cancellationToken);
        if (session is null)
        {
            return null;
        }

        var renewedUntil = now + IdleLifetime;
        if (renewedUntil > session.AbsoluteExpiresAt)
        {
            renewedUntil = session.AbsoluteExpiresAt;
        }

        if (renewedUntil - session.ExpiresAt >= RenewInterval)
        {
            await repository.RenewSessionAsync(tokenHash, renewedUntil, cancellationToken);
            context.Response.Cookies.Append(
                CookieName, context.Request.Cookies[CookieName]!, CreateCookieOptions(renewedUntil));
        }

        return session;
    }

    public async Task SignOutAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (ReadTokenHash(context) is { } tokenHash)
        {
            await repository.DeleteSessionAsync(tokenHash, cancellationToken);
        }

        ClearCookie(context);
    }

    public void ClearCookie(HttpContext context) =>
        context.Response.Cookies.Delete(CookieName, CreateCookieOptions(expiresAt: null));

    private CookieOptions CreateCookieOptions(DateTimeOffset? expiresAt) => new()
    {
        HttpOnly = true,
        Secure = IsSecure,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        Expires = expiresAt,
    };
}
