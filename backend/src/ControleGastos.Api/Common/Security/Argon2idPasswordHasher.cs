using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace ControleGastos.Api.Common.Security;

public interface IPasswordHashingService
{
    Task<string> HashAsync(string password, CancellationToken cancellationToken = default);
    Task<bool> VerifyAsync(string password, string encodedHash, CancellationToken cancellationToken = default);

    /// <summary>Same cost as <see cref="VerifyAsync"/>; used when the account does not exist.</summary>
    Task VerifyDummyAsync(string password, CancellationToken cancellationToken = default);
}

/// <summary>Too many hashes in progress. Mapped to HTTP 503.</summary>
public sealed class PasswordHasherBusyException() : Exception("Password hasher is busy.");

public sealed class Argon2idPasswordHasher : IPasswordHashingService
{
    // OWASP Password Storage Cheat Sheet: m=19 MiB, t=2, p=1.
    private const int MemoryKib = 19_456;
    private const int Iterations = 2;
    private const int Parallelism = 1;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    // Ceiling for stored parameters, so a corrupted row cannot exhaust the server.
    private const int MaxMemoryKib = 262_144;
    private const int MaxIterations = 10;
    private const int MaxParallelism = 4;

    private static readonly TimeSpan QueueTimeout = TimeSpan.FromSeconds(5);
    private static readonly byte[] DummySalt = RandomNumberGenerator.GetBytes(SaltBytes);

    // Each hash holds ~19 MiB, so concurrency is what bounds memory use.
    private readonly SemaphoreSlim _slots = new(Math.Clamp(Environment.ProcessorCount, 2, 8));

    public async Task<string> HashAsync(string password, CancellationToken cancellationToken = default)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = await ComputeAsync(
            password, salt, MemoryKib, Iterations, Parallelism, HashBytes, cancellationToken);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"$argon2id$v=19$m={MemoryKib},t={Iterations},p={Parallelism}${ToPhcBase64(salt)}${ToPhcBase64(hash)}");
    }

    public async Task<bool> VerifyAsync(
        string password,
        string encodedHash,
        CancellationToken cancellationToken = default)
    {
        // The library throws on an empty password.
        if (password.Length == 0 || !TryParse(encodedHash, out var parsed))
        {
            return false;
        }

        var actual = await ComputeAsync(
            password,
            parsed.Salt,
            parsed.MemoryKib,
            parsed.Iterations,
            parsed.Parallelism,
            parsed.Hash.Length,
            cancellationToken);
        return CryptographicOperations.FixedTimeEquals(actual, parsed.Hash);
    }

    public Task VerifyDummyAsync(string password, CancellationToken cancellationToken = default) =>
        ComputeAsync(password, DummySalt, MemoryKib, Iterations, Parallelism, HashBytes, cancellationToken);

    private async Task<byte[]> ComputeAsync(
        string password,
        byte[] salt,
        int memoryKib,
        int iterations,
        int parallelism,
        int length,
        CancellationToken cancellationToken)
    {
        if (!await _slots.WaitAsync(QueueTimeout, cancellationToken))
        {
            throw new PasswordHasherBusyException();
        }

        try
        {
            return await Task.Run(
                () =>
                {
                    using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(password))
                    {
                        Salt = salt,
                        MemorySize = memoryKib,
                        Iterations = iterations,
                        DegreeOfParallelism = parallelism,
                    };
                    return argon2.GetBytes(length);
                },
                CancellationToken.None);
        }
        finally
        {
            _slots.Release();
        }
    }

    private static bool TryParse(string? encoded, out ParsedHash parsed)
    {
        parsed = default;

        // "$argon2id$v=19$m=..,t=..,p=..$salt$hash"
        var parts = (encoded ?? string.Empty).Split('$');
        if (parts.Length != 6 || parts[0].Length != 0 || parts[1] != "argon2id" || parts[2] != "v=19")
        {
            return false;
        }

        var parameters = parts[3].Split(',');
        if (parameters.Length != 3 ||
            !TryReadParameter(parameters[0], "m=", MaxMemoryKib, out var memory) ||
            !TryReadParameter(parameters[1], "t=", MaxIterations, out var iterations) ||
            !TryReadParameter(parameters[2], "p=", MaxParallelism, out var parallelism) ||
            memory < 8 * parallelism ||
            !TryFromPhcBase64(parts[4], out var salt) ||
            !TryFromPhcBase64(parts[5], out var hash) ||
            salt.Length is < 8 or > 64 ||
            hash.Length is < 16 or > 64)
        {
            return false;
        }

        parsed = new ParsedHash(memory, iterations, parallelism, salt, hash);
        return true;
    }

    private static bool TryReadParameter(string text, string prefix, int max, out int value)
    {
        value = 0;
        return text.StartsWith(prefix, StringComparison.Ordinal) &&
            int.TryParse(text.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
            value >= 1 &&
            value <= max;
    }

    private static string ToPhcBase64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=');

    private static bool TryFromPhcBase64(string text, out byte[] bytes)
    {
        try
        {
            bytes = Convert.FromBase64String(text.PadRight(text.Length + ((4 - (text.Length % 4)) % 4), '='));
            return true;
        }
        catch (FormatException)
        {
            bytes = [];
            return false;
        }
    }

    private readonly record struct ParsedHash(
        int MemoryKib,
        int Iterations,
        int Parallelism,
        byte[] Salt,
        byte[] Hash);
}
