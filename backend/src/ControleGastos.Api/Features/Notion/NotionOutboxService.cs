using System.Globalization;
using System.Text.Json;
using Dapper;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Common.Security;
using ControleGastos.Api.Features.Settings;

namespace ControleGastos.Api.Features.Notion;

public interface INotionOutboxService
{
    Task<NotionOutboxComparison?> CompareAsync(Guid userId, long jobId, CancellationToken cancellationToken = default);
    Task<NotionActionResult> ResolveAsync(Guid userId, long jobId, string choice, CancellationToken cancellationToken = default);
    Task<NotionNamesResult> ListNameDifferencesAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<NotionActionResult> ApplyNamesAsync(Guid userId, ApplyNotionNamesRequest request, CancellationToken cancellationToken = default);
    Task<NotionActionResult> QueueIconsAsync(Guid userId, CancellationToken cancellationToken = default);
}

/// <summary>Decisions that belong to the user: conflicts and names that differ on each side.</summary>
public sealed class NotionOutboxService(
    IDatabaseConnectionFactory db,
    INotionOutboxRepository outbox,
    INotionUserLock userLock,
    INotionPageWriter writer,
    IUserSettingsStore settingsStore,
    ISecretProtector protector,
    IHttpClientFactory httpClientFactory,
    NotionOutboxSignal signal) : INotionOutboxService
{
    public const string AppWins = "postgres_wins";
    public const string NotionWins = "notion_wins";
    internal static readonly TimeSpan LockWait = TimeSpan.FromSeconds(30);

    private static readonly NotionActionResult Busy =
        new(false, "Há uma sincronização em andamento. Tente novamente em instantes.");
    private static readonly NotionActionResult NotConnected =
        new(false, "Conecte o Notion, escolha a base e salve o mapeamento em Configurações.");

    public async Task<NotionOutboxComparison?> CompareAsync(
        Guid userId,
        long jobId,
        CancellationToken cancellationToken = default)
    {
        var job = await outbox.GetJobAsync(userId, jobId, cancellationToken);
        if (job is null)
        {
            return null;
        }

        var local = await outbox.GetTransactionAsync(userId, job.Entity, job.TransactionId, cancellationToken);
        var app = local is not null
            ? ToDto(local.Data)
            : job.Snapshot is { } deleted
                ? new NotionVersionDto(deleted.Descricao, FormatDate(deleted.Data), DomainMappers.ToCents(deleted.Valor))
                : null;

        var (page, error) = await ReadPageAsync(userId, job, cancellationToken);
        return new NotionOutboxComparison(
            job.Id,
            job.Operation,
            job.Status,
            error ?? job.LastError,
            app,
            NotionPagePayloadBuilder.ToData(page) is { } remote ? ToDto(remote) : null);
    }

    public async Task<NotionActionResult> ResolveAsync(
        Guid userId,
        long jobId,
        string choice,
        CancellationToken cancellationToken = default)
    {
        await using var handle = await userLock.TryAcquireAsync(userId, LockWait, cancellationToken);
        if (handle is null)
        {
            return Busy;
        }

        var job = await outbox.GetJobAsync(userId, jobId, cancellationToken);
        if (job is not { Status: NotionJobStatus.Conflict })
        {
            return new NotionActionResult(false, "Este conflito já foi resolvido.");
        }

        if (choice == AppWins)
        {
            if (!await outbox.KeepAppAsync(userId, jobId, cancellationToken))
            {
                return new NotionActionResult(false, "Este conflito já foi resolvido.");
            }

            signal.Notify();
            return new NotionActionResult(true, "Os dados do app serão enviados ao Notion.");
        }

        var (page, error) = await ReadPageAsync(userId, job, cancellationToken);
        if (page is null)
        {
            return new NotionActionResult(false, error!);
        }

        if (string.IsNullOrWhiteSpace(page.Descricao) || page.DataTransacao is null || page.Valor <= 0m)
        {
            return new NotionActionResult(
                false, "A página do Notion está sem descrição, data ou valor válido. Corrija-a e tente novamente.");
        }

        var mapping = (await settingsStore.LoadAsync(userId, cancellationToken)).Notion
            .Binding(job.Entity).ColumnMapping!;
        return await outbox.KeepNotionAsync(job, page, mapping, cancellationToken)
            ? new NotionActionResult(true, "O app foi atualizado com os dados do Notion.")
            : new NotionActionResult(false, "O registro mudou enquanto o conflito era resolvido. Confira e tente novamente.");
    }

    public async Task<NotionNamesResult> ListNameDifferencesAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var (target, _) = await LoadTargetAsync(userId, NotionEntity.Transaction, cancellationToken);
        if (target is null)
        {
            return new NotionNamesResult(false, NotConnected.Message, []);
        }

        var (ok, error, pages) = await NotionDatabaseReader.FetchAllDatabasePagesAsync(
            httpClientFactory.CreateClient("Notion"),
            target.Token,
            target.DatabaseId,
            cancellationToken,
            target.Mapping);
        if (!ok)
        {
            return new NotionNamesResult(false, error, []);
        }

        // Transactions with an open job already have their name on the way.
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        var rows = await conn.QueryAsync<LinkedRow>(new CommandDefinition(
            """
            SELECT tx.id, tx.notion_page_id, tx.descricao, tx.valor, tx.data_transacao
            FROM money_os.ccn_transacoes tx
            WHERE tx.user_id = @UserId
              AND tx.notion_page_id IS NOT NULL
              AND NOT EXISTS (
                  SELECT 1
                  FROM money_os.notion_outbox job
                  WHERE job.user_id = tx.user_id
                    AND job.entity = 'transaction'
                    AND job.transaction_id = tx.id
                    AND job.status NOT IN ('done', 'cancelled'))
            ORDER BY tx.data_transacao DESC, tx.id DESC
            """,
            new { UserId = userId },
            cancellationToken: cancellationToken));

        var byId = pages.DistinctBy(page => page.NotionPageId).ToDictionary(page => page.NotionPageId);
        var differences = rows
            .Where(row => byId.TryGetValue(row.notion_page_id, out var page) &&
                !string.IsNullOrWhiteSpace(page.Descricao) &&
                DomainMappers.ToCents(page.Valor) == DomainMappers.ToCents(row.valor) &&
                !string.Equals(page.Descricao.Trim(), row.descricao.Trim(), StringComparison.Ordinal))
            .Select(row => new NotionNameDifference(
                row.id,
                FormatDate(row.data_transacao)!,
                DomainMappers.ToCents(row.valor),
                row.descricao.Trim(),
                byId[row.notion_page_id].Descricao.Trim()))
            .ToList();
        return new NotionNamesResult(true, null, differences);
    }

    public async Task<NotionActionResult> ApplyNamesAsync(
        Guid userId,
        ApplyNotionNamesRequest request,
        CancellationToken cancellationToken = default)
    {
        await using var handle = await userLock.TryAcquireAsync(userId, LockWait, cancellationToken);
        if (handle is null)
        {
            return Busy;
        }

        var (target, pushEnabled) = await LoadTargetAsync(userId, NotionEntity.Transaction, cancellationToken);
        if (target is null)
        {
            return NotConnected;
        }

        if (request.Choice == AppWins && !pushEnabled)
        {
            return new NotionActionResult(false, "Ative o envio ao Notion para usar os nomes do app.");
        }

        // Compared again: only what the user saw and confirmed may be applied.
        var current = await ListNameDifferencesAsync(userId, cancellationToken);
        if (!current.Ok)
        {
            return new NotionActionResult(false, current.Message!);
        }

        var confirmed = request.Items.Select(i => (i.TransactionId, i.AppTitle, i.NotionTitle)).ToHashSet();
        var items = current.Items
            .Where(i => confirmed.Contains((i.TransactionId, i.AppTitle, i.NotionTitle)))
            .OrderBy(i => i.TransactionId)
            .ToList();

        var applied = 0;
        await using (var conn = await db.OpenConnectionAsync(cancellationToken))
        await using (var tx = await conn.BeginTransactionAsync(cancellationToken))
        {
            var changes = new List<NotionChange>();
            foreach (var item in items)
            {
                var row = await conn.QuerySingleOrDefaultAsync<LinkedRow>(new CommandDefinition(
                    """
                    SELECT id, notion_page_id, descricao, valor, data_transacao
                    FROM money_os.ccn_transacoes
                    WHERE id = @TransactionId AND user_id = @UserId AND TRIM(descricao) = @AppTitle
                    FOR UPDATE
                    """,
                    new { item.TransactionId, UserId = userId, item.AppTitle },
                    tx,
                    cancellationToken: cancellationToken));
                if (row is null)
                {
                    continue;
                }

                applied++;
                if (request.Choice == AppWins)
                {
                    changes.Add(new NotionChange(
                        row.id,
                        row.notion_page_id,
                        NotionJobOperation.Update,
                        new NotionTransactionData(
                            row.descricao, row.data_transacao, string.Empty, Math.Abs(row.valor), string.Empty, string.Empty),
                        [NotionFields.Description]));
                    continue;
                }

                await conn.ExecuteAsync(new CommandDefinition(
                    """
                    UPDATE money_os.ccn_transacoes
                    SET descricao = @NotionTitle, synced_at = NOW()
                    WHERE id = @TransactionId AND user_id = @UserId
                    """,
                    new { item.NotionTitle, item.TransactionId, UserId = userId },
                    tx,
                    cancellationToken: cancellationToken));
            }

            await outbox.EnqueueAsync(conn, tx, userId, changes, cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }

        if (request.Choice == AppWins)
        {
            signal.Notify();
        }

        var ignored = request.Items.Count - applied;
        var message = request.Choice == AppWins
            ? $"{applied} nome(s) do app serão enviados ao Notion."
            : $"{applied} nome(s) atualizados no app.";
        return new NotionActionResult(
            true, ignored > 0 ? $"{message} {ignored} mudaram desde a comparação e foram ignorados." : message);
    }

    /// <summary>Queues the linked pages that lack the icon of their type. The worker sends them.</summary>
    public async Task<NotionActionResult> QueueIconsAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var (target, pushEnabled) = await LoadTargetAsync(userId, NotionEntity.Transaction, cancellationToken);
        if (target is null)
        {
            return NotConnected;
        }

        if (!pushEnabled)
        {
            return new NotionActionResult(false, "Ative o envio ao Notion para aplicar os ícones.");
        }

        Dictionary<Guid, JsonElement> pages;
        try
        {
            pages = (await writer.FindPagesCreatedSinceAsync(
                    target.Token, target.DatabaseId, DateTimeOffset.UnixEpoch, cancellationToken))
                .DistinctBy(page => page.GetProperty("id").GetGuid())
                .ToDictionary(page => page.GetProperty("id").GetGuid());
        }
        catch (NotionApiException ex)
        {
            return new NotionActionResult(false, Describe(ex));
        }

        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        var rows = await conn.QueryAsync<IconRow>(new CommandDefinition(
            """
            SELECT id, notion_page_id, descricao, data_transacao, tipo, valor, banco, categoria
            FROM money_os.ccn_transacoes
            WHERE user_id = @UserId AND notion_page_id = ANY(@PageIds)
            ORDER BY id
            FOR UPDATE
            """,
            new { UserId = userId, PageIds = pages.Keys.ToArray() },
            tx,
            cancellationToken: cancellationToken));

        var changes = rows
            .Where(row => NotionTypeIcon.ForUpdate(row.tipo, pages[row.notion_page_id]) is not null)
            .Select(row => new NotionChange(
                row.id,
                row.notion_page_id,
                NotionJobOperation.Update,
                new NotionTransactionData(
                    row.descricao, row.data_transacao, row.tipo, Math.Abs(row.valor), row.banco, row.categoria),
                [NotionFields.Icon]))
            .ToList();
        var queued = await outbox.EnqueueAsync(conn, tx, userId, changes, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        if (queued)
        {
            signal.Notify();
        }

        return new NotionActionResult(true, changes.Count == 0
            ? "Todas as páginas vinculadas já têm ícone."
            : $"{changes.Count} página(s) na fila para receber o ícone.");
    }

    private static string Describe(NotionApiException error) => error.Kind switch
    {
        NotionErrorKind.NotFound => "A página ou a base não existe mais ou não está compartilhada com a integração.",
        NotionErrorKind.AccessDenied => "O Notion recusou o acesso. Confira o token e as permissões.",
        _ => "O Notion não respondeu. Tente novamente em instantes.",
    };

    private async Task<(ParsedNotionTransaction? Page, string? Error)> ReadPageAsync(
        Guid userId,
        NotionJob job,
        CancellationToken cancellationToken)
    {
        var (target, _) = await LoadTargetAsync(userId, job.Entity, cancellationToken);
        if (target is null)
        {
            return (null, NotConnected.Message);
        }

        if (job.NotionPageId is not { } pageId)
        {
            return (null, job.LastError ?? "Este registro ainda não tem página no Notion.");
        }

        JsonElement page;
        try
        {
            page = await writer.GetPageAsync(target.Token, pageId, cancellationToken);
        }
        catch (NotionApiException ex)
        {
            return (null, Describe(ex));
        }

        if (!NotionPages.BelongsTo(page, target.DatabaseId))
        {
            return (null, "A página não pertence à base configurada.");
        }

        if (NotionPages.IsInTrash(page))
        {
            return (null, "A página está na lixeira do Notion.");
        }

        return NotionPageParser.ParsePage(page, target.Mapping) is { } parsed
            ? (parsed, null)
            : (null, "Não foi possível ler a página do Notion.");
    }

    private async Task<(Target? Target, bool PushEnabled)> LoadTargetAsync(
        Guid userId,
        string entity,
        CancellationToken cancellationToken)
    {
        var notion = (await settingsStore.LoadAsync(userId, cancellationToken)).Notion;
        var binding = notion.Binding(entity);
        return db.IsConfigured &&
            binding is { DatabaseId: { Length: > 0 } databaseId, ColumnMapping: { } mapping } &&
            protector.Unprotect(userId, notion.EncryptedToken) is { Length: > 0 } token
                ? (new Target(token, databaseId, mapping), binding.PushEnabled)
                : (null, false);
    }

    private static NotionVersionDto ToDto(NotionTransactionData data) => new(
        data.Descricao.Trim(),
        FormatDate(data.Data),
        DomainMappers.ToCents(data.Valor),
        data.IsLoan ? null : DomainMappers.NormalizeTransactionType(data.Tipo),
        DomainMappers.NormalizeBank(data.Banco),
        DomainMappers.NormalizeCategoryName(data.Categoria),
        data.Pessoa,
        data.IsLoan ? LoanFields.IsPaid(data.Situacao) : null);

    private static string? FormatDate(DateOnly date) =>
        date == DateOnly.MinValue ? null : date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed record Target(string Token, string DatabaseId, NotionColumnMapping Mapping);

    private sealed record IconRow(
        long id,
        Guid notion_page_id,
        string descricao,
        DateOnly data_transacao,
        string tipo,
        decimal valor,
        string banco,
        string categoria);

    private sealed record LinkedRow(
        long id,
        Guid notion_page_id,
        string descricao,
        decimal valor,
        DateOnly data_transacao);
}
