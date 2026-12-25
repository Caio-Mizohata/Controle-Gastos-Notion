using System.Diagnostics;
using Dapper;
using ControleGastos.Api.Common.Data;
using Npgsql;

namespace ControleGastos.Api.Features.Notion;

public interface INotionLockHandle : IAsyncDisposable
{
    /// <summary>Throws if the connection that holds the lock was lost.</summary>
    Task EnsureHeldAsync(CancellationToken cancellationToken = default);
}

/// <summary>Keeps the worker, the pull and conflict resolution from running together for one user.</summary>
public interface INotionUserLock
{
    /// <summary>Returns null when the lock is still taken after <paramref name="wait"/>.</summary>
    Task<INotionLockHandle?> TryAcquireAsync(
        Guid userId,
        TimeSpan wait,
        CancellationToken cancellationToken = default);
}

public sealed class NotionUserLock(IDatabaseConnectionFactory db) : INotionUserLock
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    public async Task<INotionLockHandle?> TryAcquireAsync(
        Guid userId,
        TimeSpan wait,
        CancellationToken cancellationToken = default)
    {
        var key = $"notion-sync:{userId:D}";
        var startedAt = Stopwatch.GetTimestamp();

        // Advisory locks belong to the session, so this connection stays open until the release.
        var connection = await db.OpenConnectionAsync(cancellationToken);
        try
        {
            while (true)
            {
                if (await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
                    "SELECT pg_try_advisory_lock(hashtextextended(@Key, 0))",
                    new { Key = key },
                    cancellationToken: cancellationToken)))
                {
                    return new Handle(connection, key);
                }

                if (Stopwatch.GetElapsedTime(startedAt) >= wait)
                {
                    await connection.DisposeAsync();
                    return null;
                }

                await Task.Delay(PollInterval, cancellationToken);
            }
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private sealed class Handle(NpgsqlConnection connection, string key) : INotionLockHandle
    {
        public Task EnsureHeldAsync(CancellationToken cancellationToken = default) =>
            connection.ExecuteAsync(new CommandDefinition("SELECT 1", cancellationToken: cancellationToken));

        public async ValueTask DisposeAsync()
        {
            try
            {
                await connection.ExecuteAsync(
                    "SELECT pg_advisory_unlock(hashtextextended(@Key, 0))", new { Key = key });
            }
            catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
            {
                // The session is gone, and PostgreSQL released the lock with it.
            }
            finally
            {
                await connection.DisposeAsync();
            }
        }
    }
}
