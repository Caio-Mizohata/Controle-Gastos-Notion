using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;

namespace ControleGastos.Api.Features.Auth;

/// <summary>Limits password attempts per account, whatever the source IP. Temporary, never a lockout.</summary>
public sealed class AccountAttemptLimiter : IDisposable
{
    public const int MaxAttempts = 10;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(
        key => RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = MaxAttempts,
            Window = Window,
            QueueLimit = 0,
        }));

    public bool TryAcquire(string accountKey, HttpContext context)
    {
        // Hashed so attempted e-mails are not kept in memory.
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(accountKey)));
        using var lease = _limiter.AttemptAcquire(key);
        if (!lease.IsAcquired)
        {
            AuthRateLimiting.SetRetryAfter(context, lease);
        }

        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}

public static class AuthRateLimiting
{
    public const string PerIpPolicy = "auth-ip";
    public const int MaxRequestsPerIp = 30;
    public const string RejectionMessage = "Muitas tentativas. Aguarde alguns minutos e tente de novo.";

    public static IServiceCollection AddAuthRateLimiting(this IServiceCollection services)
    {
        services.AddSingleton<AccountAttemptLimiter>();
        return services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (rejected, ct) =>
            {
                SetRetryAfter(rejected.HttpContext, rejected.Lease);
                await rejected.HttpContext.Response.WriteAsJsonAsync(new { message = RejectionMessage }, ct);
            };
            options.AddPolicy(PerIpPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                ToPartitionKey(context.Connection.RemoteIpAddress),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = MaxRequestsPerIp,
                    Window = TimeSpan.FromMinutes(5),
                    QueueLimit = 0,
                }));
        });
    }

    public static void SetRetryAfter(HttpContext context, RateLimitLease lease)
    {
        if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.Response.Headers.RetryAfter =
                Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>One IPv6 client usually owns a whole /64, so the partition is the prefix.</summary>
    internal static string ToPartitionKey(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6
            ? Convert.ToHexString(address.GetAddressBytes().AsSpan(0, 8))
            : address.ToString();
    }
}
