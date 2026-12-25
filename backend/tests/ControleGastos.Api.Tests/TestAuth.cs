using System.Runtime.CompilerServices;
using ControleGastos.Api.Common.Security;
using ControleGastos.Api.Features.Auth;
using ControleGastos.Api.Features.Notion;
using ControleGastos.Api.Features.Settings;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ControleGastos.Api.Tests;

/// <summary>Signs tests in through the real cookie handler, backed by an in-memory repository.</summary>
internal static class TestAuth
{
    public const string CookieName = "__Host-cg_session";
    public const string Email = "teste@exemplo.com";
    public const string Password = "frase-secreta-de-teste";
    public static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private const string Token = "token-de-sessao-apenas-para-testes";
    private static readonly Lazy<string> PasswordHash = new(() =>
        new Argon2idPasswordHasher().HashAsync(Password).GetAwaiter().GetResult());

    public static IServiceCollection AddTestSession(this IServiceCollection services)
    {
        var repository = new InMemoryAuthRepository();
        repository.Users[UserId] = new AuthUser(UserId, "Usuário Teste", Email, PasswordHash.Value);
        var now = DateTimeOffset.UtcNow;
        repository.Sessions[SessionManager.HashToken(Token)] = new InMemoryAuthRepository.StoredSession(
            UserId, now.AddDays(7), now.AddDays(30));

        services.RemoveAll<IAuthRepository>();
        services.AddSingleton<IAuthRepository>(repository);
        return services;
    }

    public static HttpClient CreateAuthenticatedClient(this WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", $"{CookieName}={Token}");
        client.DefaultRequestHeaders.Add(ClientRequestMiddleware.HeaderName, "test");
        return client;
    }
}

internal sealed class InMemoryAuthRepository : IAuthRepository
{
    public sealed record StoredSession(Guid UserId, DateTimeOffset ExpiresAt, DateTimeOffset AbsoluteExpiresAt);

    public Dictionary<Guid, AuthUser> Users { get; } = [];
    public Dictionary<string, StoredSession> Sessions { get; } = [];

    public Task<bool> TryCreateUserAsync(AuthUser user, CancellationToken cancellationToken = default) =>
        Task.FromResult(Users.Values.All(u => u.Email != user.Email) && Users.TryAdd(user.Id, user));

    public Task<AuthUser?> FindByEmailAsync(string email, CancellationToken cancellationToken = default) =>
        Task.FromResult(Users.Values.FirstOrDefault(u => u.Email == email));

    public Task<AuthUser?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Users.GetValueOrDefault(userId));

    public Task CreateSessionAsync(
        string tokenHash,
        Guid userId,
        DateTimeOffset now,
        DateTimeOffset expiresAt,
        DateTimeOffset absoluteExpiresAt,
        CancellationToken cancellationToken = default)
    {
        Sessions.Add(tokenHash, new StoredSession(userId, expiresAt, absoluteExpiresAt));
        return Task.CompletedTask;
    }

    public Task<AuthSession?> FindActiveSessionAsync(
        string tokenHash,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (!Sessions.TryGetValue(tokenHash, out var session) ||
            session.ExpiresAt <= now ||
            session.AbsoluteExpiresAt <= now)
        {
            return Task.FromResult<AuthSession?>(null);
        }

        var user = Users[session.UserId];
        return Task.FromResult<AuthSession?>(new AuthSession(
            user.Id, user.Name, user.Email, session.ExpiresAt, session.AbsoluteExpiresAt));
    }

    public Task RenewSessionAsync(
        string tokenHash,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default)
    {
        Sessions[tokenHash] = Sessions[tokenHash] with { ExpiresAt = expiresAt };
        return Task.CompletedTask;
    }

    public Task DeleteSessionAsync(string tokenHash, CancellationToken cancellationToken = default)
    {
        Sessions.Remove(tokenHash);
        return Task.CompletedTask;
    }

    public Task DeleteAllSessionsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        Revoke(userId, keepTokenHash: null);
        return Task.CompletedTask;
    }

    public Task UpdatePasswordAsync(
        Guid userId,
        string passwordHash,
        string? keepTokenHash,
        CancellationToken cancellationToken = default)
    {
        Users[userId] = Users[userId] with { PasswordHash = passwordHash };
        Revoke(userId, keepTokenHash);
        return Task.CompletedTask;
    }

    public Task<bool> TryUpdateEmailAsync(
        Guid userId,
        string email,
        string? keepTokenHash,
        CancellationToken cancellationToken = default)
    {
        if (Users.Values.Any(u => u.Email == email && u.Id != userId))
        {
            return Task.FromResult(false);
        }

        Users[userId] = Users[userId] with { Email = email };
        Revoke(userId, keepTokenHash);
        return Task.FromResult(true);
    }

    private void Revoke(Guid userId, string? keepTokenHash)
    {
        foreach (var hash in Sessions.Where(s => s.Value.UserId == userId).Select(s => s.Key).ToList())
        {
            if (hash != keepTokenHash)
            {
                Sessions.Remove(hash);
            }
        }
    }
}

internal sealed class InMemoryUserSettingsStore(NotionState? notion = null) : IUserSettingsStore
{
    private readonly Dictionary<Guid, UserSettingsState> _states = [];

    public Task<UserSettingsState> LoadAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_states.GetValueOrDefault(userId) ??
            new UserSettingsState("Usuário Teste", TestAuth.Email, "BRL", 1, notion ?? new NotionState()));

    public async Task SaveProfileAsync(
        Guid userId,
        string name,
        int monthStartDay,
        CancellationToken cancellationToken = default) =>
        _states[userId] = await LoadAsync(userId, cancellationToken) with
        {
            Name = name,
            MonthStartDay = monthStartDay,
        };

    public async Task SaveNotionAsync(
        Guid userId,
        NotionState state,
        CancellationToken cancellationToken = default) =>
        _states[userId] = await LoadAsync(userId, cancellationToken) with { Notion = state };
}

/// <summary>For tests that never reach the database.</summary>
internal sealed class FreeUserLock : INotionUserLock
{
    public Task<INotionLockHandle?> TryAcquireAsync(Guid userId, TimeSpan wait, CancellationToken cancellationToken = default) =>
        Task.FromResult<INotionLockHandle?>(new Handle());

    private sealed class Handle : INotionLockHandle
    {
        public Task EnsureHeldAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

internal static class TestEnvironment
{
    /// <summary>
    /// Every test host writes its encryption keys here, never to the developer's profile, and
    /// leaves the queue alone: tests that need the worker run it themselves.
    /// </summary>
    [ModuleInitializer]
    internal static void Configure()
    {
        Environment.SetEnvironmentVariable(
            "DataProtection__KeysPath",
            Path.Combine(Path.GetTempPath(), "controle-gastos-tests", "keys"));
        Environment.SetEnvironmentVariable("Notion__SyncWorkerEnabled", "false");
    }
}
