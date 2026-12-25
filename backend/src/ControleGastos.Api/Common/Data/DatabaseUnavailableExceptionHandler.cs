using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace ControleGastos.Api.Common.Data;

/// <summary>Answers 503 when PostgreSQL is unreachable. SQL errors keep the default 500.</summary>
public sealed class DatabaseUnavailableExceptionHandler(
    ILogger<DatabaseUnavailableExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (!IsConnectionFailure(exception))
        {
            return false;
        }

        logger.LogError("PostgreSQL indisponível ({ExceptionType})", exception.GetType().Name);
        httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await httpContext.Response.WriteAsJsonAsync(
            new { message = "O banco de dados está indisponível no momento. Tente novamente em instantes." },
            cancellationToken);
        return true;
    }

    internal static bool IsConnectionFailure(Exception exception) => exception switch
    {
        // Class 08: connection errors; 57P01-57P03: server shutting down or starting; 53300: no free slots.
        PostgresException pg => pg.SqlState.StartsWith("08", StringComparison.Ordinal) ||
            pg.SqlState is "57P01" or "57P02" or "57P03" or "53300",
        NpgsqlException => true,
        _ => false,
    };
}
