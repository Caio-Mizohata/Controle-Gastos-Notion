using System.Text.Json;
using Dapper;
using ControleGastos.Api.Common.Data;
using Npgsql;

namespace ControleGastos.Api.Features.Notion;

public static class NotionJobOperation
{
    public const string Create = "create";
    public const string Update = "update";
    public const string Delete = "delete";
}

/// <summary>Done and Cancelled are final; every other status is "open".</summary>
public static class NotionJobStatus
{
    public const string Pending = "pending";
    public const string Processing = "processing";
    public const string Paused = "paused";
    public const string Conflict = "conflict";
    public const string Failed = "failed";
    public const string Done = "done";
    public const string Cancelled = "cancelled";
}

/// <summary>
/// One edit made in the app; TransactionId is the loan's id when Entity is a loan. Before is the row before the edit (for a creation, the new row).
/// </summary>
public sealed record NotionChange(
    long TransactionId,
    Guid? NotionPageId,
    string Operation,
    NotionTransactionData Before,
    IReadOnlyList<string> ChangedFields,
    string Entity = NotionEntity.Transaction);

/// <summary>What identifies a transaction whose Notion page is unknown or whose row was deleted.</summary>
public sealed record NotionSnapshot(string Descricao, DateOnly Data, decimal Valor)
{
    public static NotionSnapshot From(NotionTransactionData data) => new(data.Descricao.Trim(), data.Data, data.Valor);

    public bool Matches(ParsedNotionTransaction page) =>
        page.DataTransacao == Data &&
        DomainMappers.ToCents(page.Valor) == DomainMappers.ToCents(Valor) &&
        string.Equals(page.Descricao.Trim(), Descricao, StringComparison.Ordinal);
}

public sealed record NotionJob(
    long Id,
    Guid UserId,
    string Entity,
    long TransactionId,
    Guid? NotionPageId,
    string DatabaseId,
    string Operation,
    string Status,
    decimal? ExpectedValor,
    IReadOnlyList<string> ChangedFields,
    bool ForceOverwrite,
    DateTimeOffset? SentAt,
    NotionSnapshot? Snapshot,
    int Attempts,
    string? LastError);

public sealed record NotionLocalTransaction(NotionTransactionData Data, Guid? NotionPageId);

public sealed record NotionUncertainCreate(DateTimeOffset SentAt, NotionSnapshot Snapshot)
{
    /// <summary>Notion rounds created_time down to the minute.</summary>
    public static DateTimeOffset SearchStart(DateTimeOffset sentAt) =>
        new(sentAt.UtcTicks - (sentAt.UtcTicks % TimeSpan.TicksPerMinute), TimeSpan.Zero);

    public bool MayBe(ParsedNotionTransaction page) =>
        page.NotionCreatedAt >= SearchStart(SentAt) && Snapshot.Matches(page);
}

public interface INotionOutboxRepository
{
    /// <summary>
    /// Queues edits inside the caller's transaction, which must already hold the transaction rows.
    /// Returns whether there is something new to send; does nothing while sending is off.
    /// All changes of a call are of the same entity.
    /// </summary>
    Task<bool> EnqueueAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid userId,
        IReadOnlyList<NotionChange> changes,
        CancellationToken cancellationToken = default);

    // Used by the worker while it holds the user's lock.
    Task<IReadOnlyList<Guid>> ListUsersWithWorkAsync(CancellationToken cancellationToken = default);
    Task CleanUpAsync(CancellationToken cancellationToken = default);
    Task RecoverOrphansAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<NotionJob?> ClaimNextAsync(Guid userId, IReadOnlyList<string> entities, CancellationToken cancellationToken = default);
    Task<NotionLocalTransaction?> GetTransactionAsync(Guid userId, string entity, long transactionId, CancellationToken cancellationToken = default);
    Task MarkSentAsync(NotionJob job, NotionSnapshot snapshot, CancellationToken cancellationToken = default);
    Task CompleteAsync(NotionJob job, NotionPageState? page, decimal? valueInNotion, CancellationToken cancellationToken = default);
    Task CloseAsync(NotionJob job, string status, string error, CancellationToken cancellationToken = default);
    Task RescheduleAsync(NotionJob job, TimeSpan delay, bool countAttempt, bool notCreated, string? error, CancellationToken cancellationToken = default);
    Task PauseAfterDenialAsync(NotionJob job, bool notCreated, string error, CancellationToken cancellationToken = default);
    Task<IReadOnlySet<Guid>> FindKnownPagesAsync(Guid userId, string entity, CancellationToken cancellationToken = default);

    // Connection and database changes.
    Task PauseAsync(Guid userId, string entity, CancellationToken cancellationToken = default);
    Task ResumeAsync(Guid userId, string entity, CancellationToken cancellationToken = default);
    Task MoveToDatabaseAsync(Guid userId, string entity, string databaseId, CancellationToken cancellationToken = default);

    // Screen.
    Task<NotionOutboxSummary> GetSummaryAsync(Guid userId, int limit, int offset, CancellationToken cancellationToken = default);
    Task<NotionJob?> GetJobAsync(Guid userId, long jobId, CancellationToken cancellationToken = default);
    Task<int> RetryAsync(Guid userId, IReadOnlyList<string> entities, CancellationToken cancellationToken = default);
    Task<bool> KeepAppAsync(Guid userId, long jobId, CancellationToken cancellationToken = default);
    Task<bool> KeepNotionAsync(NotionJob job, ParsedNotionTransaction page, NotionColumnMapping mapping, CancellationToken cancellationToken = default);
}

/// <summary>Identity and dates of a page, as saved in the transaction. Loans keep only the identity.</summary>
public sealed record NotionPageState(Guid Id, DateTimeOffset? CreatedAt, DateTimeOffset? LastEditedAt);

public sealed class NotionOutboxRepository(IDatabaseConnectionFactory db) : INotionOutboxRepository
{
    internal const int MaxAttempts = 50;
    private const string DatabaseChangedError = "A base do Notion foi trocada.";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private const string JobColumns = """
        id AS Id,
        user_id AS UserId,
        entity AS Entity,
        transaction_id AS TransactionId,
        notion_page_id AS NotionPageId,
        notion_database_id AS DatabaseId,
        operation AS Operation,
        status AS Status,
        expected_valor AS ExpectedValor,
        array_to_string(changed_fields, ',') AS ChangedFields,
        force_overwrite AS ForceOverwrite,
        sent_at AS SentAt,
        sent_snapshot::text AS Snapshot,
        attempts AS Attempts,
        last_error AS LastError
        """;

    private const string IsOpen = "status NOT IN ('done', 'cancelled')";

    public async Task<bool> EnqueueAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid userId,
        IReadOnlyList<NotionChange> changes,
        CancellationToken cancellationToken = default)
    {
        if (changes.Count == 0)
        {
            return false;
        }

        var unit = new UnitOfWork(connection, transaction, cancellationToken);
        var databaseId = await unit.ScalarAsync<string?>(
            changes[0].Entity == NotionEntity.Loan
                ? """
                  SELECT notion_loan_database_id
                  FROM money_os.usuarios
                  WHERE id = @UserId
                    AND notion_loan_push_enabled
                    AND encrypted_notion_token IS NOT NULL
                    AND notion_loan_column_mapping IS NOT NULL
                  """
                : """
                  SELECT notion_database_id
                  FROM money_os.usuarios
                  WHERE id = @UserId
                    AND notion_push_enabled
                    AND encrypted_notion_token IS NOT NULL
                    AND notion_column_mapping IS NOT NULL
                  """,
            new { UserId = userId });

        var queued = false;
        foreach (var change in changes)
        {
            if (string.IsNullOrEmpty(databaseId))
            {
                if (change.Operation == NotionJobOperation.Delete)
                {
                    await CancelUnsentAsync(unit, userId, change);
                }

                continue;
            }

            queued |= change.Operation switch
            {
                NotionJobOperation.Create => await InsertAsync(unit, userId, databaseId, change),
                NotionJobOperation.Update => await EnqueueUpdateAsync(unit, userId, databaseId, change),
                _ => await EnqueueDeleteAsync(unit, userId, databaseId, change),
            };
        }

        return queued;
    }

    private static async Task<bool> EnqueueUpdateAsync(
        UnitOfWork unit,
        Guid userId,
        string databaseId,
        NotionChange change)
    {
        if (change.ChangedFields.Count == 0)
        {
            return false;
        }

        var open = await LockOpenJobsAsync(unit, userId, change.Entity, change.TransactionId);
        var create = open.FirstOrDefault(j => j.Operation == NotionJobOperation.Create);
        if (create is not null && IsUnsent(create))
        {
            return false;
        }

        if (open.LastOrDefault() is { Operation: NotionJobOperation.Update } last &&
            last.Status != NotionJobStatus.Processing)
        {
            // expected_valor stays: it is what Notion still has.
            await unit.ExecuteAsync(
                """
                UPDATE money_os.notion_outbox
                SET changed_fields = ARRAY(SELECT DISTINCT unnest(changed_fields || @Fields::text[])),
                    attempts = CASE WHEN status = 'failed' THEN 0 ELSE attempts END,
                    next_attempt_at = CASE WHEN status = 'failed' THEN NOW() ELSE next_attempt_at END,
                    last_error = CASE WHEN status = 'failed' THEN NULL ELSE last_error END,
                    status = CASE WHEN status = 'failed' THEN 'pending' ELSE status END,
                    updated_at = NOW()
                WHERE id = @Id AND user_id = @UserId
                """,
                new { last.Id, UserId = userId, Fields = change.ChangedFields.ToArray() });
            return true;
        }

        // Neither a page nor a creation on its way: history that was never sent.
        if (open.Count == 0 && change.NotionPageId is null)
        {
            return false;
        }

        return await InsertAsync(unit, userId, databaseId, change);
    }

    private static async Task<bool> EnqueueDeleteAsync(
        UnitOfWork unit,
        Guid userId,
        string databaseId,
        NotionChange change)
    {
        var open = await LockOpenJobsAsync(unit, userId, change.Entity, change.TransactionId);
        if (open.Any(j => j.Operation == NotionJobOperation.Create && IsUnsent(j)))
        {
            await CancelAsync(unit, userId, open.Select(j => j.Id), "O registro foi excluído antes do envio.");
            return false;
        }

        if (open.LastOrDefault() is { Operation: NotionJobOperation.Update } last &&
            last.Status != NotionJobStatus.Processing)
        {
            await unit.ExecuteAsync(
                """
                UPDATE money_os.notion_outbox
                SET operation = 'delete',
                    changed_fields = '{}',
                    force_overwrite = FALSE,
                    sent_snapshot = @Snapshot::jsonb,
                    attempts = CASE WHEN status = 'failed' THEN 0 ELSE attempts END,
                    next_attempt_at = CASE WHEN status = 'failed' THEN NOW() ELSE next_attempt_at END,
                    last_error = CASE WHEN status = 'failed' THEN NULL ELSE last_error END,
                    status = CASE WHEN status = 'failed' THEN 'pending' ELSE status END,
                    updated_at = NOW()
                WHERE id = @Id AND user_id = @UserId
                """,
                new { last.Id, UserId = userId, Snapshot = Serialize(NotionSnapshot.From(change.Before)) });
            return true;
        }

        if (open.Count == 0 && change.NotionPageId is null)
        {
            return false;
        }

        return await InsertAsync(unit, userId, databaseId, change);
    }

    private static async Task<bool> InsertAsync(
        UnitOfWork unit,
        Guid userId,
        string databaseId,
        NotionChange change)
    {
        await unit.ExecuteAsync(
            """
            INSERT INTO money_os.notion_outbox
                (user_id, entity, transaction_id, notion_page_id, notion_database_id, operation,
                 expected_valor, changed_fields, sent_snapshot)
            VALUES
                (@UserId, @Entity, @TransactionId, @NotionPageId, @DatabaseId, @Operation,
                 @ExpectedValor, @Fields::text[], @Snapshot::jsonb)
            """,
            new
            {
                UserId = userId,
                change.Entity,
                change.TransactionId,
                change.NotionPageId,
                DatabaseId = databaseId,
                change.Operation,
                ExpectedValor = change.Operation == NotionJobOperation.Create ? (decimal?)null : change.Before.Valor,
                Fields = change.ChangedFields.ToArray(),

                // The deleted row is the only copy of what the app had.
                Snapshot = change.Operation == NotionJobOperation.Delete
                    ? Serialize(NotionSnapshot.From(change.Before))
                    : null,
            });
        return true;
    }

    /// <summary>With sending off, deleting only drops jobs that lost their transaction.</summary>
    private static async Task CancelUnsentAsync(UnitOfWork unit, Guid userId, NotionChange change)
    {
        var open = await LockOpenJobsAsync(unit, userId, change.Entity, change.TransactionId);
        await CancelAsync(
            unit,
            userId,
            open.Where(j => j.Status != NotionJobStatus.Processing).Select(j => j.Id),
            "O registro foi excluído com o envio desligado.");
    }

    private static bool IsUnsent(NotionJob create) =>
        create.SentAt is null && create.Status != NotionJobStatus.Processing;

    public async Task<IReadOnlyList<Guid>> ListUsersWithWorkAsync(CancellationToken cancellationToken = default)
    {
        // No user_id filter: the worker serves every account. See backend/CLAUDE.md.
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        var users = await conn.QueryAsync<Guid>(new CommandDefinition(
            """
            SELECT DISTINCT user_id
            FROM money_os.notion_outbox
            WHERE (status = 'pending' AND next_attempt_at <= NOW()) OR status = 'processing'
            """,
            cancellationToken: cancellationToken));
        return users.ToList();
    }

    public async Task CleanUpAsync(CancellationToken cancellationToken = default)
    {
        // No user_id filter: see backend/CLAUDE.md. A cancelled delete still blocks the re-import of its page.
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            """
            DELETE FROM money_os.notion_outbox
            WHERE (status = 'done' AND updated_at < NOW() - INTERVAL '7 days')
               OR (status = 'cancelled' AND operation <> 'delete' AND updated_at < NOW() - INTERVAL '30 days')
            """,
            cancellationToken: cancellationToken));
    }

    public Task RecoverOrphansAsync(Guid userId, CancellationToken cancellationToken = default) =>
        ExecuteAsync(
            """
            UPDATE money_os.notion_outbox
            SET status = 'pending', next_attempt_at = NOW(), updated_at = NOW()
            WHERE user_id = @UserId AND status = 'processing'
            """,
            new { UserId = userId },
            cancellationToken);

    public async Task<NotionJob?> ClaimNextAsync(
        Guid userId,
        IReadOnlyList<string> entities,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        var row = await conn.QuerySingleOrDefaultAsync<JobRow>(new CommandDefinition(
            $"""
            UPDATE money_os.notion_outbox
            SET status = 'processing', updated_at = NOW()
            WHERE user_id = @UserId
              AND status = 'pending'
              AND id = (
                  SELECT job.id
                  FROM money_os.notion_outbox job
                  WHERE job.user_id = @UserId
                    AND job.entity = ANY(@Entities)
                    AND job.status = 'pending'
                    AND job.next_attempt_at <= NOW()
                    AND NOT EXISTS (
                        SELECT 1
                        FROM money_os.notion_outbox older
                        WHERE older.user_id = job.user_id
                          AND older.entity = job.entity
                          AND older.transaction_id = job.transaction_id
                          AND older.id < job.id
                          AND older.status NOT IN ('done', 'cancelled'))
                  ORDER BY job.id
                  LIMIT 1)
            RETURNING {JobColumns}
            """,
            new { UserId = userId, Entities = entities.ToArray() },
            cancellationToken: cancellationToken));
        return row?.ToJob();
    }

    public async Task<NotionLocalTransaction?> GetTransactionAsync(
        Guid userId,
        string entity,
        long transactionId,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        if (entity == NotionEntity.Loan)
        {
            var loan = await conn.QuerySingleOrDefaultAsync<NotionLoanRow>(new CommandDefinition(
                $"SELECT {NotionLoanRow.Columns} FROM money_os.emprestimos WHERE id = @Id AND user_id = @UserId",
                new { Id = transactionId, UserId = userId },
                cancellationToken: cancellationToken));
            return loan is null ? null : new NotionLocalTransaction(loan.ToData(), loan.notion_id);
        }

        var row = await conn.QuerySingleOrDefaultAsync<TransactionRow>(new CommandDefinition(
            """
            SELECT descricao, data_transacao, tipo, valor, banco, categoria, notion_page_id
            FROM money_os.ccn_transacoes
            WHERE id = @TransactionId AND user_id = @UserId
            """,
            new { TransactionId = transactionId, UserId = userId },
            cancellationToken: cancellationToken));
        return row is null
            ? null
            : new NotionLocalTransaction(
                new NotionTransactionData(
                    row.descricao, row.data_transacao, row.tipo, Math.Abs(row.valor), row.banco, row.categoria),
                row.notion_page_id);
    }

    public Task MarkSentAsync(
        NotionJob job,
        NotionSnapshot snapshot,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(
            """
            UPDATE money_os.notion_outbox
            SET sent_at = NOW(), sent_snapshot = @Snapshot::jsonb, updated_at = NOW()
            WHERE id = @Id AND user_id = @UserId
            """,
            new { job.Id, job.UserId, Snapshot = Serialize(snapshot) },
            cancellationToken);

    /// <summary>
    /// The page now holds valueInNotion. The next job of the transaction expects that value and,
    /// after a creation, learns which page it is.
    /// </summary>
    public Task CompleteAsync(
        NotionJob job,
        NotionPageState? page,
        decimal? valueInNotion,
        CancellationToken cancellationToken = default) =>
        InTransactionAsync(async unit =>
        {
            await LockTransactionRowAsync(unit, job);

            if (page is not null)
            {
                await unit.ExecuteAsync(
                    job.Entity == NotionEntity.Loan
                        ? "UPDATE money_os.emprestimos SET notion_id = @PageId WHERE id = @TransactionId AND user_id = @UserId"
                        : """
                    UPDATE money_os.ccn_transacoes
                    SET notion_page_id = @PageId,
                        notion_created_at = COALESCE(@CreatedAt, notion_created_at),
                        notion_last_edited_at = COALESCE(@LastEditedAt, notion_last_edited_at)
                    WHERE id = @TransactionId AND user_id = @UserId
                    """,
                    new { PageId = page.Id, page.CreatedAt, page.LastEditedAt, job.TransactionId, job.UserId });
            }

            await unit.ExecuteAsync(
                $"""
                UPDATE money_os.notion_outbox
                SET notion_page_id = COALESCE(@PageId, notion_page_id),
                    expected_valor = COALESCE(@ValueInNotion, expected_valor),
                    updated_at = NOW()
                WHERE user_id = @UserId AND entity = @Entity AND transaction_id = @TransactionId AND id > @Id AND {IsOpen}
                """,
                new { PageId = page?.Id, ValueInNotion = valueInNotion, job.UserId, job.Entity, job.TransactionId, job.Id });

            await SetStatusAsync(unit, job, NotionJobStatus.Done, error: null, page?.Id);
        }, cancellationToken);

    /// <summary>Ends a job that was not applied, handing over to the job waiting behind it, if any.</summary>
    public Task CloseAsync(
        NotionJob job,
        string status,
        string error,
        CancellationToken cancellationToken = default) =>
        InTransactionAsync(async unit =>
        {
            await LockTransactionRowAsync(unit, job);
            var open = await LockOpenJobsAsync(unit, job.UserId, job.Entity, job.TransactionId);
            var current = open.FirstOrDefault(j => j.Id == job.Id);
            if (current is null)
            {
                return;
            }

            // At most one job waits: later edits are grouped into it.
            var next = open.FirstOrDefault(j => j.Id > job.Id);
            if (next is null)
            {
                await SetStatusAsync(unit, job, status, error);
                return;
            }

            if (job.Operation == NotionJobOperation.Create)
            {
                await CloseCreateAsync(unit, job, current, next, status, error);
                return;
            }

            await unit.ExecuteAsync(
                """
                UPDATE money_os.notion_outbox
                SET expected_valor = @ExpectedValor,
                    changed_fields = CASE WHEN operation = 'update'
                        THEN ARRAY(SELECT DISTINCT unnest(changed_fields || @Fields::text[]))
                        ELSE changed_fields END,
                    force_overwrite = operation = 'update' AND (force_overwrite OR @ForceOverwrite),
                    updated_at = NOW()
                WHERE id = @NextId AND user_id = @UserId
                """,
                new
                {
                    NextId = next.Id,
                    job.UserId,
                    current.ExpectedValor,
                    Fields = current.ChangedFields.ToArray(),
                    current.ForceOverwrite,
                });
            await SetStatusAsync(unit, job, NotionJobStatus.Cancelled, error);
        }, cancellationToken);

    private static async Task CloseCreateAsync(
        UnitOfWork unit,
        NotionJob job,
        NotionJob current,
        NotionJob next,
        string status,
        string error)
    {
        if (status == NotionJobStatus.Cancelled ||
            (next.Operation == NotionJobOperation.Delete && current.SentAt is null))
        {
            await CancelAsync(unit, job.UserId, [job.Id, next.Id], error);
            return;
        }

        if (next.Operation == NotionJobOperation.Delete)
        {
            // The page may exist: the delete keeps waiting for the answer.
            await SetStatusAsync(unit, job, status, error);
            return;
        }

        await CancelAsync(unit, job.UserId, [next.Id], error);
        await unit.ExecuteAsync(
            """
            UPDATE money_os.notion_outbox
            SET status = 'pending', attempts = 0, next_attempt_at = NOW(), last_error = NULL, updated_at = NOW()
            WHERE id = @Id AND user_id = @UserId
            """,
            new { job.Id, job.UserId });
    }

    public async Task RescheduleAsync(
        NotionJob job,
        TimeSpan delay,
        bool countAttempt,
        bool notCreated,
        string? error,
        CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(
            """
            UPDATE money_os.notion_outbox
            SET status = 'pending',
                attempts = attempts + @Attempt,
                next_attempt_at = NOW() + @Delay,
                sent_at = CASE WHEN @NotCreated THEN NULL ELSE sent_at END,
                sent_snapshot = CASE WHEN @NotCreated AND operation = 'create' THEN NULL ELSE sent_snapshot END,
                last_error = @Error,
                updated_at = NOW()
            WHERE id = @Id AND user_id = @UserId AND status = 'processing'
            """,
            new { job.Id, job.UserId, Attempt = countAttempt ? 1 : 0, Delay = delay, NotCreated = notCreated, Error = error },
            cancellationToken);

        if (countAttempt && job.Attempts + 1 >= MaxAttempts)
        {
            await CloseAsync(job, NotionJobStatus.Failed, error ?? "Tentativas esgotadas.", cancellationToken);
        }
    }

    public Task PauseAfterDenialAsync(
        NotionJob job,
        bool notCreated,
        string error,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(
            """
            UPDATE money_os.notion_outbox
            SET status = 'paused',
                last_error = @Error,
                sent_at = CASE WHEN id = @Id AND @NotCreated THEN NULL ELSE sent_at END,
                sent_snapshot = CASE WHEN id = @Id AND @NotCreated AND operation = 'create' THEN NULL ELSE sent_snapshot END,
                updated_at = NOW()
            WHERE user_id = @UserId AND (status = 'pending' OR id = @Id)
            """,
            new { job.Id, job.UserId, NotCreated = notCreated, Error = error },
            cancellationToken);

    public async Task<IReadOnlySet<Guid>> FindKnownPagesAsync(
        Guid userId,
        string entity,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        return await ReadKnownPagesAsync(conn, userId, entity, cancellationToken);
    }

    /// <summary>
    /// Pages linked to a row of the entity, or waiting to be deleted. One statement, so a deletion
    /// committed meanwhile is seen on one side or the other.
    /// </summary>
    internal static async Task<HashSet<Guid>> ReadKnownPagesAsync(
        NpgsqlConnection connection,
        Guid userId,
        string entity,
        CancellationToken cancellationToken) =>
        (await connection.QueryAsync<Guid>(new CommandDefinition(
            """
            SELECT notion_page_id
            FROM money_os.ccn_transacoes
            WHERE @Entity = 'transaction' AND user_id = @UserId AND notion_page_id IS NOT NULL
            UNION
            SELECT notion_id
            FROM money_os.emprestimos
            WHERE @Entity = 'loan' AND user_id = @UserId AND notion_id IS NOT NULL
            UNION
            SELECT notion_page_id
            FROM money_os.notion_outbox
            WHERE user_id = @UserId AND entity = @Entity
              AND operation = 'delete' AND status <> 'done' AND notion_page_id IS NOT NULL
            """,
            new { UserId = userId, Entity = entity },
            cancellationToken: cancellationToken))).ToHashSet();

    /// <summary>Creations that may exist in Notion without a link here yet.</summary>
    internal static async Task<IReadOnlyList<NotionUncertainCreate>> ReadUncertainCreatesAsync(
        NpgsqlConnection connection,
        Guid userId,
        string entity,
        CancellationToken cancellationToken)
    {
        var rows = await connection.QueryAsync<JobRow>(new CommandDefinition(
            $"""
            SELECT {JobColumns}
            FROM money_os.notion_outbox
            WHERE user_id = @UserId AND entity = @Entity AND operation = 'create' AND sent_at IS NOT NULL AND {IsOpen}
            """,
            new { UserId = userId, Entity = entity },
            cancellationToken: cancellationToken));
        return rows
            .Select(row => row.ToJob())
            .Where(job => job.Snapshot is not null)
            .Select(job => new NotionUncertainCreate(job.SentAt!.Value, job.Snapshot!))
            .ToList();
    }

    public Task PauseAsync(Guid userId, string entity, CancellationToken cancellationToken = default) =>
        ExecuteAsync(
            """
            UPDATE money_os.notion_outbox
            SET status = 'paused', updated_at = NOW()
            WHERE user_id = @UserId AND entity = @Entity AND status = 'pending'
            """,
            new { UserId = userId, Entity = entity },
            cancellationToken);

    public Task ResumeAsync(Guid userId, string entity, CancellationToken cancellationToken = default) =>
        ExecuteAsync(
            """
            UPDATE money_os.notion_outbox
            SET status = 'pending', next_attempt_at = NOW(), last_error = NULL, updated_at = NOW()
            WHERE user_id = @UserId AND entity = @Entity AND status = 'paused'
            """,
            new { UserId = userId, Entity = entity },
            cancellationToken);

    public Task MoveToDatabaseAsync(
        Guid userId,
        string entity,
        string databaseId,
        CancellationToken cancellationToken = default) =>
        InTransactionAsync(async unit =>
        {
            var parameters = new { UserId = userId, Entity = entity, DatabaseId = databaseId, Error = DatabaseChangedError };

            // An unsent creation goes to the new database, along with whatever waits for it.
            await unit.ExecuteAsync(
                """
                UPDATE money_os.notion_outbox job
                SET notion_database_id = @DatabaseId, updated_at = NOW()
                WHERE job.user_id = @UserId
                  AND job.entity = @Entity
                  AND job.notion_database_id <> @DatabaseId
                  AND job.status NOT IN ('done', 'cancelled', 'processing')
                  AND EXISTS (
                      SELECT 1
                      FROM money_os.notion_outbox creation
                      WHERE creation.user_id = @UserId
                        AND creation.entity = job.entity
                        AND creation.transaction_id = job.transaction_id
                        AND creation.operation = 'create'
                        AND creation.sent_at IS NULL
                        AND creation.status NOT IN ('done', 'cancelled', 'processing'))
                """,
                parameters);

            await unit.ExecuteAsync(
                """
                UPDATE money_os.notion_outbox
                SET status = 'cancelled', sent_snapshot = NULL, last_error = @Error, updated_at = NOW()
                WHERE user_id = @UserId
                  AND entity = @Entity
                  AND notion_database_id <> @DatabaseId
                  AND status NOT IN ('done', 'cancelled', 'processing')
                """,
                parameters);
        }, cancellationToken);

    public async Task<NotionOutboxSummary> GetSummaryAsync(
        Guid userId,
        int limit,
        int offset,
        CancellationToken cancellationToken = default)
    {
        if (!db.IsConfigured)
        {
            return new NotionOutboxSummary(0, 0, 0, 0, null, []);
        }

        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        var counts = await conn.QuerySingleAsync<CountsRow>(new CommandDefinition(
            """
            SELECT
                COUNT(*) FILTER (WHERE status IN ('pending', 'processing')) AS pending,
                COUNT(*) FILTER (WHERE status = 'paused') AS paused,
                COUNT(*) FILTER (WHERE status = 'failed') AS failed,
                COUNT(*) FILTER (WHERE status = 'conflict') AS conflict,
                MAX(updated_at) FILTER (WHERE status = 'done') AS last_sent_at
            FROM money_os.notion_outbox
            WHERE user_id = @UserId
            """,
            new { UserId = userId },
            cancellationToken: cancellationToken));

        var items = await conn.QueryAsync<ItemRow>(new CommandDefinition(
            """
            SELECT
                job.id,
                job.entity,
                job.operation,
                job.status,
                COALESCE(tx.descricao, loan.despesa, job.sent_snapshot->>'descricao') AS title,
                job.last_error,
                job.updated_at
            FROM money_os.notion_outbox job
            LEFT JOIN money_os.ccn_transacoes tx
                ON job.entity = 'transaction' AND tx.id = job.transaction_id AND tx.user_id = job.user_id
            LEFT JOIN money_os.emprestimos loan
                ON job.entity = 'loan' AND loan.id = job.transaction_id AND loan.user_id = job.user_id
            WHERE job.user_id = @UserId AND job.status IN ('conflict', 'failed')
            ORDER BY job.status, job.id
            LIMIT @Limit OFFSET @Offset
            """,
            new { UserId = userId, Limit = limit, Offset = offset },
            cancellationToken: cancellationToken));

        return new NotionOutboxSummary(
            counts.pending,
            counts.paused,
            counts.failed,
            counts.conflict,
            counts.last_sent_at?.ToString("O"),
            items.Select(item => new NotionOutboxItem(
                item.id, item.operation, item.status, item.title, item.last_error, item.updated_at.ToString("O"), item.entity))
                .ToList());
    }

    public async Task<NotionJob?> GetJobAsync(
        Guid userId,
        long jobId,
        CancellationToken cancellationToken = default)
    {
        if (!db.IsConfigured)
        {
            return null;
        }

        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        var row = await conn.QuerySingleOrDefaultAsync<JobRow>(new CommandDefinition(
            $"SELECT {JobColumns} FROM money_os.notion_outbox WHERE id = @Id AND user_id = @UserId",
            new { Id = jobId, UserId = userId },
            cancellationToken: cancellationToken));
        return row?.ToJob();
    }

    /// <summary>Failed jobs, and those paused after a refusal: entities are the ones with sending on.</summary>
    public Task<int> RetryAsync(
        Guid userId,
        IReadOnlyList<string> entities,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(
            """
            UPDATE money_os.notion_outbox
            SET status = 'pending', attempts = 0, next_attempt_at = NOW(), last_error = NULL, updated_at = NOW()
            WHERE user_id = @UserId AND entity = ANY(@Entities) AND status IN ('failed', 'paused')
            """,
            new { UserId = userId, Entities = entities.ToArray() },
            cancellationToken);

    public async Task<bool> KeepAppAsync(Guid userId, long jobId, CancellationToken cancellationToken = default) =>
        await ExecuteAsync(
            """
            UPDATE money_os.notion_outbox
            SET status = 'pending',
                force_overwrite = TRUE,
                changed_fields = CASE WHEN operation = 'update'
                    THEN ARRAY(SELECT DISTINCT unnest(changed_fields || ARRAY['valor']))
                    ELSE changed_fields END,
                attempts = 0,
                next_attempt_at = NOW(),
                last_error = NULL,
                updated_at = NOW()
            WHERE id = @Id AND user_id = @UserId AND status = 'conflict'
            """,
            new { Id = jobId, UserId = userId },
            cancellationToken) > 0;

    /// <summary>False when the job left the conflict state or its row was deleted meanwhile.</summary>
    public async Task<bool> KeepNotionAsync(
        NotionJob job,
        ParsedNotionTransaction page,
        NotionColumnMapping mapping,
        CancellationToken cancellationToken = default)
    {
        var applied = false;
        await InTransactionAsync(async unit =>
        {
            await LockTransactionRowAsync(unit, job);
            var current = (await LockOpenJobsAsync(unit, job.UserId, job.Entity, job.TransactionId))
                .FirstOrDefault(j => j.Id == job.Id);

            // An edit may have turned the update into a delete while the page was being read.
            if (current?.Status != NotionJobStatus.Conflict || current.Operation != job.Operation)
            {
                return;
            }

            if (job.Entity == NotionEntity.Loan)
            {
                if (!await KeepNotionLoanAsync(unit, job, page, mapping))
                {
                    return;
                }
            }
            else if (job.Operation == NotionJobOperation.Delete)
            {
                await NotionSyncService.InsertPageAsync(
                    unit.Connection, unit.Transaction, job.UserId, page, unit.CancellationToken);
            }
            else if (await unit.ExecuteAsync(
                """
                UPDATE money_os.ccn_transacoes
                SET descricao = @Descricao,
                    data_transacao = @Data,
                    valor = @Valor,
                    tipo = CASE WHEN @HasType THEN @Tipo ELSE tipo END,
                    banco = CASE WHEN @HasBank THEN @Banco ELSE banco END,
                    categoria = CASE WHEN @HasCategory THEN @Categoria ELSE categoria END,
                    notion_last_edited_at = COALESCE(@LastEditedAt, notion_last_edited_at),
                    synced_at = NOW()
                WHERE id = @TransactionId AND user_id = @UserId
                """,
                new
                {
                    Descricao = page.Descricao.Trim(),
                    Data = page.DataTransacao!.Value.ToDateTime(TimeOnly.MinValue),
                    Valor = Math.Abs(page.Valor),
                    Tipo = DomainMappers.NormalizeTransactionType(page.Tipo) == "income" ? "Receita" : "Despesa",
                    Banco = page.Banco.Trim(),
                    Categoria = page.Categoria.Trim(),
                    HasType = !string.IsNullOrWhiteSpace(mapping.TypePropertyId),
                    HasBank = !string.IsNullOrWhiteSpace(mapping.BankPropertyId),
                    HasCategory = !string.IsNullOrWhiteSpace(mapping.CategoryPropertyId),
                    LastEditedAt = page.NotionLastEditedAt,
                    job.TransactionId,
                    job.UserId,
                }) == 0)
            {
                return;
            }

            await SetStatusAsync(unit, job, NotionJobStatus.Done, error: null);
            applied = true;
        }, cancellationToken);
        return applied;
    }

    private static async Task<bool> KeepNotionLoanAsync(
        UnitOfWork unit,
        NotionJob job,
        ParsedNotionTransaction page,
        NotionColumnMapping mapping)
    {
        var parameters = new
        {
            job.UserId,
            job.TransactionId,
            Despesa = page.Descricao.Trim(),
            Data = page.DataTransacao!.Value.ToDateTime(TimeOnly.MinValue),
            Valor = Math.Abs(page.Valor),
            Categoria = page.Categoria.Trim(),
            Banco = page.Banco.Trim(),
            Pessoa = (page.Pessoa ?? string.Empty).Trim(),
            Situacao = LoanFields.ToDbStatus(page.Situacao),
            TipoPagamento = LoanFields.ToDbPaymentMethod(page.FormaPagamento),
            HasCategory = !string.IsNullOrWhiteSpace(mapping.CategoryPropertyId),
            HasBank = !string.IsNullOrWhiteSpace(mapping.BankPropertyId),
            HasPerson = !string.IsNullOrWhiteSpace(mapping.PersonPropertyId),
            HasStatus = !string.IsNullOrWhiteSpace(mapping.StatusPropertyId),
            HasPaymentMethod = !string.IsNullOrWhiteSpace(page.FormaPagamento),
        };

        if (job.Operation == NotionJobOperation.Delete)
        {
            await NotionSyncService.InsertLoanPageAsync(
                unit.Connection, unit.Transaction, job.UserId, page, unit.CancellationToken);
            return true;
        }

        return await unit.ExecuteAsync(
            """
            UPDATE money_os.emprestimos
            SET despesa = @Despesa,
                data = @Data,
                valor = @Valor,
                categoria = CASE WHEN @HasCategory THEN @Categoria ELSE categoria END,
                banco = CASE WHEN @HasBank THEN @Banco ELSE banco END,
                pessoa = CASE WHEN @HasPerson THEN @Pessoa ELSE pessoa END,
                situacao = CASE WHEN @HasStatus THEN @Situacao ELSE situacao END,
                tipo_pagamento = CASE WHEN @HasPaymentMethod THEN @TipoPagamento ELSE tipo_pagamento END
            WHERE id = @TransactionId AND user_id = @UserId
            """,
            parameters) > 0;
    }

    /// <summary>Same lock order as the CRUD: the transaction or loan row first, then its jobs.</summary>
    private static Task LockTransactionRowAsync(UnitOfWork unit, NotionJob job) =>
        unit.ExecuteAsync(
            job.Entity == NotionEntity.Loan
                ? "SELECT 1 FROM money_os.emprestimos WHERE id = @TransactionId AND user_id = @UserId FOR UPDATE"
                : "SELECT 1 FROM money_os.ccn_transacoes WHERE id = @TransactionId AND user_id = @UserId FOR UPDATE",
            new { job.TransactionId, job.UserId });

    private static async Task<List<NotionJob>> LockOpenJobsAsync(
        UnitOfWork unit,
        Guid userId,
        string entity,
        long transactionId) =>
        (await unit.QueryAsync<JobRow>(
            $"""
            SELECT {JobColumns}
            FROM money_os.notion_outbox
            WHERE user_id = @UserId AND entity = @Entity AND transaction_id = @TransactionId AND {IsOpen}
            ORDER BY id
            FOR UPDATE
            """,
            new { UserId = userId, Entity = entity, TransactionId = transactionId }))
        .Select(row => row.ToJob())
        .ToList();

    private static Task CancelAsync(UnitOfWork unit, Guid userId, IEnumerable<long> ids, string error) =>
        unit.ExecuteAsync(
            """
            UPDATE money_os.notion_outbox
            SET status = 'cancelled', sent_snapshot = NULL, last_error = @Error, updated_at = NOW()
            WHERE user_id = @UserId AND id = ANY(@Ids)
            """,
            new { UserId = userId, Ids = ids.ToArray(), Error = error });

    private static Task SetStatusAsync(
        UnitOfWork unit,
        NotionJob job,
        string status,
        string? error,
        Guid? pageId = null) =>
        unit.ExecuteAsync(
            """
            UPDATE money_os.notion_outbox
            SET status = @Status,
                last_error = @Error,
                notion_page_id = COALESCE(@PageId, notion_page_id),
                sent_snapshot = CASE WHEN @Status IN ('done', 'cancelled') THEN NULL ELSE sent_snapshot END,
                updated_at = NOW()
            WHERE id = @Id AND user_id = @UserId
            """,
            new { job.Id, job.UserId, Status = status, Error = error, PageId = pageId });

    private static string Serialize(NotionSnapshot snapshot) => JsonSerializer.Serialize(snapshot, JsonOptions);

    /// <summary>Without a configured database there is no queue, and nothing to change.</summary>
    private async Task<int> ExecuteAsync(string sql, object parameters, CancellationToken cancellationToken)
    {
        if (!db.IsConfigured)
        {
            return 0;
        }

        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        return await conn.ExecuteAsync(new CommandDefinition(sql, parameters, cancellationToken: cancellationToken));
    }

    private async Task InTransactionAsync(Func<UnitOfWork, Task> action, CancellationToken cancellationToken)
    {
        if (!db.IsConfigured)
        {
            return;
        }

        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        await action(new UnitOfWork(conn, tx, cancellationToken));
        await tx.CommitAsync(cancellationToken);
    }

    private sealed record UnitOfWork(
        NpgsqlConnection Connection,
        NpgsqlTransaction Transaction,
        CancellationToken CancellationToken)
    {
        public Task<int> ExecuteAsync(string sql, object parameters) =>
            Connection.ExecuteAsync(Command(sql, parameters));

        public Task<IEnumerable<T>> QueryAsync<T>(string sql, object parameters) =>
            Connection.QueryAsync<T>(Command(sql, parameters));

        public Task<T?> ScalarAsync<T>(string sql, object parameters) =>
            Connection.ExecuteScalarAsync<T>(Command(sql, parameters));

        private CommandDefinition Command(string sql, object parameters) =>
            new(sql, parameters, Transaction, cancellationToken: CancellationToken);
    }

    private sealed class JobRow
    {
        public long Id { get; init; }
        public Guid UserId { get; init; }
        public string Entity { get; init; } = string.Empty;
        public long TransactionId { get; init; }
        public Guid? NotionPageId { get; init; }
        public string DatabaseId { get; init; } = string.Empty;
        public string Operation { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public decimal? ExpectedValor { get; init; }
        public string ChangedFields { get; init; } = string.Empty;
        public bool ForceOverwrite { get; init; }
        public DateTime? SentAt { get; init; }
        public string? Snapshot { get; init; }
        public int Attempts { get; init; }
        public string? LastError { get; init; }

        public NotionJob ToJob() => new(
            Id,
            UserId,
            Entity,
            TransactionId,
            NotionPageId,
            DatabaseId,
            Operation,
            Status,
            ExpectedValor,
            ChangedFields.Split(',', StringSplitOptions.RemoveEmptyEntries),
            ForceOverwrite,
            SentAt is { } sentAt ? new DateTimeOffset(sentAt.ToUniversalTime(), TimeSpan.Zero) : null,
            Snapshot is null ? null : JsonSerializer.Deserialize<NotionSnapshot>(Snapshot, JsonOptions),
            Attempts,
            LastError);
    }

    private sealed record TransactionRow(
        string descricao,
        DateOnly data_transacao,
        string tipo,
        decimal valor,
        string banco,
        string categoria,
        Guid? notion_page_id);

    private sealed record CountsRow(long pending, long paused, long failed, long conflict, DateTime? last_sent_at);

    private sealed record ItemRow(
        long id,
        string entity,
        string operation,
        string status,
        string? title,
        string? last_error,
        DateTime updated_at);
}
