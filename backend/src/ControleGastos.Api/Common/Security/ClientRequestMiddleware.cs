namespace ControleGastos.Api.Common.Security;

/// <summary>
/// CSRF protection for cookie sessions. Every write needs the X-CG-Client header, which another
/// site cannot send without a CORS preflight, and any Origin must be in Auth:AllowedOrigins.
/// The Electron proxy strips Origin, so its absence alone is not an error.
/// </summary>
public sealed class ClientRequestMiddleware(RequestDelegate next, IConfiguration configuration)
{
    public const string HeaderName = "X-CG-Client";

    private readonly HashSet<string> _allowedOrigins = new(
        configuration.GetSection("Auth:AllowedOrigins").Get<string[]>() ?? [],
        StringComparer.OrdinalIgnoreCase);

    public async Task InvokeAsync(HttpContext context)
    {
        if (IsWrite(context.Request.Method) && !IsTrusted(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { message = "Origem da requisição não autorizada." });
            return;
        }

        await next(context);
    }

    private static bool IsWrite(string method) =>
        !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method);

    private bool IsTrusted(HttpRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Headers[HeaderName]))
        {
            return false;
        }

        var origin = request.Headers.Origin.ToString();
        return origin.Length == 0 || _allowedOrigins.Contains(origin);
    }
}
