using System.Diagnostics;

namespace ControleGastos.Api.Common.Logging;

public sealed class RequestLoggingMiddleware(
    RequestDelegate next,
    ILogger<RequestLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var method = context.Request.Method;
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(sem rota)";
        var traceId = Activity.Current?.Id ?? context.TraceIdentifier;

        try
        {
            await next(context);
        }
        finally
        {
            var statusCode = context.Response.StatusCode;
            var elapsedMs = Math.Round(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds, 1);
            var level = statusCode >= 500 ? LogLevel.Error : LogLevel.Information;

            logger.Log(
                level,
                "HTTP {Method} {Route} respondeu {StatusCode} em {ElapsedMs} ms (trace {TraceId})",
                method,
                route,
                statusCode,
                elapsedMs,
                traceId);
        }
    }
}
