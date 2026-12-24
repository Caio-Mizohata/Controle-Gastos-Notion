using Dapper;
using ControleGastos.Api.Common.Data;
using Npgsql;

namespace ControleGastos.Api.Features.Auth;

public sealed record AuthUser(Guid Id, string Name, string Email, string PasswordHash);

public sealed record AuthSession(
    Guid UserId,
    string UserName,
    string UserEmail,
    DateTimeOffset ExpiresAt,
    DateTimeOffset AbsoluteExpiresAt);

public interface IAuthRepository
{
    /// <summary>Returns false when the e-mail is already registered.</summary>
    Task<bool> TryCreateUserAsync(AuthUser user, CancellationToken cancellationToken = default);
    Task<AuthUser?> FindByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task<AuthUser?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Creates the session and removes the expired ones.</summary>
    Task CreateSessionAsync(
        string tokenHash,
        Guid userId,
        DateTimeOffset now,
        DateTimeOffset expiresAt,
        DateTimeOffset absoluteExpiresAt,
        CancellationToken cancellationToken = default);
    Task<AuthSession?> FindActiveSessionAsync(
        string tokenHash,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);
    Task RenewSessionAsync(string tokenHash, DateTimeOffset expiresAt, CancellationToken cancellationToken = default);
    Task DeleteSessionAsync(string tokenHash, CancellationToken cancellationToken = default);
    Task DeleteAllSessionsAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Updates the password and revokes every session except <paramref name="keepTokenHash"/>.</summary>
    Task UpdatePasswordAsync(
        Guid userId,
        string passwordHash,
        string? keepTokenHash,
        CancellationToken cancellationToken = default);

    /// <summary>Same revocation rule as the password. Returns false when the e-mail is taken.</summary>
    Task<bool> TryUpdateEmailAsync(
        Guid userId,
        string email,
        string? keepTokenHash,
        CancellationToken cancellationToken = default);
}

public sealed class AuthRepository(IDatabaseConnectionFactory db) : IAuthRepository
{
    private const string SelectUserSql = "SELECT id, nome, email, senha_hash FROM money_os.usuarios";

    private const string RevokeOthersSql = """
        DELETE FROM money_os.sessoes
        WHERE user_id = @UserId AND (@KeepTokenHash::text IS NULL OR token_hash <> @KeepTokenHash)
        """;

    public async Task<bool> TryCreateUserAsync(AuthUser user, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO money_os.usuarios (id, nome, email, senha_hash)
            VALUES (@Id, @Name, @Email, @PasswordHash)
            """;

        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        try
        {
            await conn.ExecuteAsync(new CommandDefinition(sql, user, cancellationToken: cancellationToken));
            return true;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return false;
        }
    }

    public async Task<AuthUser?> FindByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        var row = await conn.QuerySingleOrDefaultAsync<UserRow>(new CommandDefinition(
            $"{SelectUserSql} WHERE LOWER(TRIM(email)) = LOWER(TRIM(@Email))",
            new { Email = email },
            cancellationToken: cancellationToken));
        return row?.ToUser();
    }

    public async Task<AuthUser?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        var row = await conn.QuerySingleOrDefaultAsync<UserRow>(new CommandDefinition(
            $"{SelectUserSql} WHERE id = @UserId",
            new { UserId = userId },
            cancellationToken: cancellationToken));
        return row?.ToUser();
    }

    public async Task CreateSessionAsync(
        string tokenHash,
        Guid userId,
        DateTimeOffset now,
        DateTimeOffset expiresAt,
        DateTimeOffset absoluteExpiresAt,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            DELETE FROM money_os.sessoes WHERE expira_em <= @Now OR expira_max_em <= @Now;
            INSERT INTO money_os.sessoes (token_hash, user_id, criado_em, expira_em, expira_max_em)
            VALUES (@TokenHash, @UserId, @Now, @ExpiresAt, @AbsoluteExpiresAt);
            """;

        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                TokenHash = tokenHash,
                UserId = userId,
                Now = now,
                ExpiresAt = expiresAt,
                AbsoluteExpiresAt = absoluteExpiresAt,
            },
            cancellationToken: cancellationToken));
    }

    public async Task<AuthSession?> FindActiveSessionAsync(
        string tokenHash,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT u.id, u.nome, u.email, s.expira_em, s.expira_max_em
            FROM money_os.sessoes s
            JOIN money_os.usuarios u ON u.id = s.user_id
            WHERE s.token_hash = @TokenHash AND s.expira_em > @Now AND s.expira_max_em > @Now
            """;

        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        var row = await conn.QuerySingleOrDefaultAsync<SessionRow>(new CommandDefinition(
            sql,
            new { TokenHash = tokenHash, Now = now },
            cancellationToken: cancellationToken));
        return row is null
            ? null
            : new AuthSession(row.id, row.nome, row.email, ToUtc(row.expira_em), ToUtc(row.expira_max_em));
    }

    public async Task RenewSessionAsync(
        string tokenHash,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            """
            UPDATE money_os.sessoes
            SET expira_em = LEAST(@ExpiresAt, expira_max_em)
            WHERE token_hash = @TokenHash
            """,
            new { TokenHash = tokenHash, ExpiresAt = expiresAt },
            cancellationToken: cancellationToken));
    }

    public async Task DeleteSessionAsync(string tokenHash, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM money_os.sessoes WHERE token_hash = @TokenHash",
            new { TokenHash = tokenHash },
            cancellationToken: cancellationToken));
    }

    public async Task DeleteAllSessionsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM money_os.sessoes WHERE user_id = @UserId",
            new { UserId = userId },
            cancellationToken: cancellationToken));
    }

    public Task UpdatePasswordAsync(
        Guid userId,
        string passwordHash,
        string? keepTokenHash,
        CancellationToken cancellationToken = default) =>
        UpdateUserAndRevokeAsync(
            "UPDATE money_os.usuarios SET senha_hash = @Value WHERE id = @UserId",
            userId, passwordHash, keepTokenHash, cancellationToken);

    public async Task<bool> TryUpdateEmailAsync(
        Guid userId,
        string email,
        string? keepTokenHash,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await UpdateUserAndRevokeAsync(
                "UPDATE money_os.usuarios SET email = @Value WHERE id = @UserId",
                userId, email, keepTokenHash, cancellationToken);
            return true;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return false;
        }
    }

    private async Task UpdateUserAndRevokeAsync(
        string updateSql,
        Guid userId,
        string value,
        string? keepTokenHash,
        CancellationToken cancellationToken)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            updateSql,
            new { UserId = userId, Value = value },
            tx,
            cancellationToken: cancellationToken));
        await conn.ExecuteAsync(new CommandDefinition(
            RevokeOthersSql,
            new { UserId = userId, KeepTokenHash = keepTokenHash },
            tx,
            cancellationToken: cancellationToken));
        await tx.CommitAsync(cancellationToken);
    }

    private static DateTimeOffset ToUtc(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private sealed record UserRow(Guid id, string nome, string email, string senha_hash)
    {
        public AuthUser ToUser() => new(id, nome, email, senha_hash);
    }

    private sealed record SessionRow(
        Guid id,
        string nome,
        string email,
        DateTime expira_em,
        DateTime expira_max_em);
}
