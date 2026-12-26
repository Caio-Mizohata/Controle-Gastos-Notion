using System.Diagnostics;
using System.Text.Json;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Common.Security;
using ControleGastos.Api.Features.Settings;
using Npgsql;

namespace ControleGastos.Api.Features.Notion;

/// <summary>Sends one user's queue to Notion. The worker creates one per cycle and user.</summary>
public sealed class NotionOutboxProcessor(
    INotionOutboxRepository outbox,
    INotionUserLock userLock,
    INotionPageWriter writer,
    INotionApiClient notionClient,
    IUserSettingsStore settingsStore,
    ISecretProtector protector,
    NotionSchemaCache schemaCache,
    TimeProvider clock,
    ILogger<NotionOutboxProcessor> logger)
{
    internal const int BatchSize = 20;
    private static readonly TimeSpan UncertaintyWait = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan DefaultRateLimitWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(10),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1),
    ];

    private long _lastRequestAt;

    /// <summary>About two requests per second per user.</summary>
    internal TimeSpan RequestInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Returns true when the batch ended with work possibly left.</summary>
    public async Task<bool> RunAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var handle = await userLock.TryAcquireAsync(userId, TimeSpan.Zero, cancellationToken);
        if (handle is null)
        {
            return false;
        }

        // Holding the lock, any job in "processing" belongs to a run that died.
        await outbox.RecoverOrphansAsync(userId, cancellationToken);

        for (var i = 0; i < BatchSize; i++)
        {
            await handle.EnsureHeldAsync(cancellationToken);

            // Reloaded for each job: the user may turn sending off or change the database meanwhile.
            var targets = await LoadTargetsAsync(userId, cancellationToken);
            foreach (var entity in NotionEntity.All)
            {
                await (targets.TryGetValue(entity, out var target)
                    ? outbox.MoveToDatabaseAsync(userId, entity, target.DatabaseId, cancellationToken)
                    : outbox.PauseAsync(userId, entity, cancellationToken));
            }

            if (targets.Count == 0)
            {
                return false;
            }

            var job = await outbox.ClaimNextAsync(userId, targets.Keys.ToList(), cancellationToken);
            if (job is null || !await TryExecuteAsync(job, targets[job.Entity], cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns false when Notion is not answering, so the other jobs should wait too.</summary>
    private async Task<bool> TryExecuteAsync(NotionJob job, Target target, CancellationToken cancellationToken)
    {
        try
        {
            await (job.Operation switch
            {
                NotionJobOperation.Create => CreateAsync(job, target, cancellationToken),
                NotionJobOperation.Update => UpdateAsync(job, target, cancellationToken),
                _ => DeleteAsync(job, target, cancellationToken),
            });
            return true;
        }
        catch (NotionApiException ex)
        {
            logger.LogWarning(
                "Envio ao Notion falhou: job {JobId}, usuário {UserId}, {Operation}, HTTP {StatusCode}, tentativa {Attempt}",
                job.Id, job.UserId, job.Operation, ex.StatusCode, job.Attempts + 1);
            return await HandleFailureAsync(job, target, ex, cancellationToken);
        }
        catch (NotionMappingException ex)
        {
            schemaCache.Invalidate(job.UserId, target.DatabaseId);
            await outbox.CloseAsync(job, NotionJobStatus.Failed, ex.Message, cancellationToken);
            return true;
        }
        catch (Exception ex) when (
            ex is not NpgsqlException &&
            !(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            // One bad job must not hold the queue. Only the type is logged: messages may carry data.
            logger.LogError(
                "Erro inesperado no envio ao Notion: job {JobId}, usuário {UserId}, {Operation}, {ExceptionType}, tentativa {Attempt}",
                job.Id, job.UserId, job.Operation, ex.GetType().Name, job.Attempts + 1);
            await RetryLaterAsync(job, notCreated: false, "Erro inesperado ao enviar.", cancellationToken);
            return true;
        }
    }

    private async Task<bool> HandleFailureAsync(
        NotionJob job,
        Target target,
        NotionApiException error,
        CancellationToken cancellationToken)
    {
        switch (error.Kind)
        {
            case NotionErrorKind.RateLimited:
                await outbox.RescheduleAsync(
                    job,
                    error.RetryAfter ?? DefaultRateLimitWait,
                    countAttempt: false,
                    notCreated: IsNewRefusal(),
                    "O Notion pediu para aguardar.",
                    cancellationToken);
                return false;

            case NotionErrorKind.Busy:
                await RetryLaterAsync(job, IsNewRefusal(), "O Notion estava ocupado.", cancellationToken);
                return true;

            case NotionErrorKind.Uncertain:
                await RetryLaterAsync(job, notCreated: false, "O Notion não respondeu.", cancellationToken);
                return false;

            case NotionErrorKind.AccessDenied:
                await outbox.PauseAfterDenialAsync(
                    job,
                    IsNewRefusal(),
                    "O Notion recusou o acesso. Confira o token e as permissões da integração.",
                    cancellationToken);
                return false;

            case NotionErrorKind.NotFound when job.Operation == NotionJobOperation.Delete:
                await outbox.CloseAsync(
                    job, NotionJobStatus.Cancelled, "A página não existe mais ou não está compartilhada.", cancellationToken);
                return true;

            case NotionErrorKind.Rejected when target.SchemaFromCache && job.Operation != NotionJobOperation.Delete:
                // The columns may have changed since they were cached.
                schemaCache.Invalidate(job.UserId, target.DatabaseId);
                await RetryLaterAsync(job, IsNewRefusal(), "O Notion recusou os dados.", cancellationToken);
                return true;

            default:
                if (job.Operation == NotionJobOperation.Create && IsNewRefusal())
                {
                    await outbox.RescheduleAsync(
                        job, TimeSpan.Zero, countAttempt: false, notCreated: true, error: null, cancellationToken);
                }

                await outbox.CloseAsync(
                    job,
                    NotionJobStatus.Failed,
                    error.Kind == NotionErrorKind.NotFound
                        ? "A página ou a base não foi encontrada no Notion."
                        : "O Notion recusou os dados.",
                    cancellationToken);
                return true;
        }

        // The refusal proves that nothing was created only if it answered the creation itself,
        // and not the search for a page left by an earlier attempt.
        bool IsNewRefusal() => job.Operation != NotionJobOperation.Create || !target.SearchingEarlierPage;
    }

    private Task RetryLaterAsync(
        NotionJob job,
        bool notCreated,
        string error,
        CancellationToken cancellationToken) =>
        outbox.RescheduleAsync(
            job,
            RetryDelays[Math.Min(job.Attempts, RetryDelays.Length - 1)],
            countAttempt: true,
            notCreated,
            error,
            cancellationToken);

    private async Task CreateAsync(NotionJob job, Target target, CancellationToken cancellationToken)
    {
        if (job.SentAt is { } sentAt && job.Snapshot is { } sent)
        {
            // Until the search ends, a refusal says nothing about the page sent earlier.
            target.SearchingEarlierPage = true;

            var wait = sentAt + UncertaintyWait - clock.GetUtcNow();
            if (wait > TimeSpan.Zero)
            {
                await outbox.RescheduleAsync(
                    job, wait, countAttempt: false, notCreated: false, job.LastError, cancellationToken);
                return;
            }

            if (await FindEarlierPageAsync(job, target, new NotionUncertainCreate(sentAt, sent), cancellationToken)
                is { } found)
            {
                await outbox.CompleteAsync(job, StateOf(found), sent.Valor, cancellationToken);
                return;
            }

            target.SearchingEarlierPage = false;
        }

        var local = await outbox.GetTransactionAsync(job.UserId, job.Entity, job.TransactionId, cancellationToken);
        if (local is null || local.NotionPageId is not null)
        {
            await outbox.CloseAsync(
                job, NotionJobStatus.Cancelled, "O registro foi excluído ou já tem página.", cancellationToken);
            return;
        }

        var schema = await LoadSchemaAsync(job.UserId, target, cancellationToken);
        var payload = NotionPagePayloadBuilder.BuildCreate(local.Data, target.Mapping, schema);
        WarnSkipped(job, payload);

        await ThrottleAsync(cancellationToken);
        await outbox.MarkSentAsync(job, NotionSnapshot.From(local.Data), cancellationToken);
        var page = await writer.CreatePageAsync(
            target.Token, target.DatabaseId, payload.Properties, payload.Icon, cancellationToken);

        // Without a readable id the page exists but is unknown: the next attempt searches for it.
        var parsed = NotionPageParser.ParsePage(page, target.Mapping)
            ?? throw new NotionApiException(NotionErrorKind.Uncertain);
        await outbox.CompleteAsync(job, StateOf(parsed), local.Data.Valor, cancellationToken);
    }

    private async Task<ParsedNotionTransaction?> FindEarlierPageAsync(
        NotionJob job,
        Target target,
        NotionUncertainCreate sent,
        CancellationToken cancellationToken)
    {
        await ThrottleAsync(cancellationToken);
        var pages = await writer.FindPagesCreatedSinceAsync(
            target.Token, target.DatabaseId, NotionUncertainCreate.SearchStart(sent.SentAt), cancellationToken);
        var known = await outbox.FindKnownPagesAsync(job.UserId, job.Entity, cancellationToken);
        return pages
            .Select(page => NotionPageParser.ParsePage(page, target.Mapping))
            .OfType<ParsedNotionTransaction>()
            .Where(page => sent.MayBe(page) && !known.Contains(page.NotionPageId))
            .MinBy(page => page.NotionCreatedAt);
    }

    private async Task UpdateAsync(NotionJob job, Target target, CancellationToken cancellationToken)
    {
        var local = await outbox.GetTransactionAsync(job.UserId, job.Entity, job.TransactionId, cancellationToken);
        if (local is null || (job.NotionPageId ?? local.NotionPageId) is not { } pageId)
        {
            await outbox.CloseAsync(
                job, NotionJobStatus.Cancelled, "O registro foi excluído ou não tem página.", cancellationToken);
            return;
        }

        if (await ReadPageAsync(job, target, pageId, cancellationToken) is not { } page)
        {
            return;
        }

        if (NotionPages.IsInTrash(page))
        {
            await outbox.CloseAsync(
                job, NotionJobStatus.Failed, "A página está na lixeira do Notion. Restaure-a e tente novamente.", cancellationToken);
            return;
        }

        var remote = NotionPageParser.ParsePage(page, target.Mapping)
            ?? throw new NotionApiException(NotionErrorKind.Rejected);
        // The icon overwrites no data, so a different amount is left for the next real edit to report.
        var iconOnly = job.ChangedFields is [NotionFields.Icon];
        if (!iconOnly && !job.ForceOverwrite && !IsExpected(remote.Valor, job.ExpectedValor, local.Data.Valor))
        {
            await CloseAsConflictAsync(job, cancellationToken);
            return;
        }

        var schema = await LoadSchemaAsync(job.UserId, target, cancellationToken);
        var payload = NotionPagePayloadBuilder.BuildUpdate(
            local.Data, page, job.ChangedFields, target.Mapping, schema);
        WarnSkipped(job, payload);

        var state = StateOf(remote);
        if (payload.Properties.Count > 0 || payload.Icon is not null)
        {
            await ThrottleAsync(cancellationToken);
            var updated = await writer.UpdatePageAsync(
                target.Token, pageId, payload.Properties, payload.Icon, cancellationToken);
            state = NotionPageParser.ParsePage(updated, target.Mapping) is { } result ? StateOf(result) : state;
        }

        decimal? valueInNotion = iconOnly
            ? null
            : job.ChangedFields.Contains(NotionFields.Amount)
                ? local.Data.Valor
                : Math.Abs(remote.Valor);
        await outbox.CompleteAsync(job, state, valueInNotion, cancellationToken);
    }

    private async Task DeleteAsync(NotionJob job, Target target, CancellationToken cancellationToken)
    {
        if (job.NotionPageId is not { } pageId)
        {
            await outbox.CloseAsync(
                job, NotionJobStatus.Cancelled, "O registro não chegou a ter página.", cancellationToken);
            return;
        }

        if (await ReadPageAsync(job, target, pageId, cancellationToken) is not { } page)
        {
            return;
        }

        if (!NotionPages.IsInTrash(page))
        {
            var remote = NotionPageParser.ParsePage(page, target.Mapping)
                ?? throw new NotionApiException(NotionErrorKind.Rejected);
            if (!job.ForceOverwrite && !IsExpected(remote.Valor, job.ExpectedValor, job.Snapshot?.Valor))
            {
                await CloseAsConflictAsync(job, cancellationToken);
                return;
            }

            await ThrottleAsync(cancellationToken);
            await writer.ArchivePageAsync(target.Token, pageId, cancellationToken);
        }

        await outbox.CompleteAsync(job, page: null, valueInNotion: null, cancellationToken);
    }

    /// <summary>Null when the page belongs to another database, which ends the job.</summary>
    private async Task<JsonElement?> ReadPageAsync(
        NotionJob job,
        Target target,
        Guid pageId,
        CancellationToken cancellationToken)
    {
        await ThrottleAsync(cancellationToken);
        var page = await writer.GetPageAsync(target.Token, pageId, cancellationToken);
        if (NotionPages.BelongsTo(page, target.DatabaseId))
        {
            return page;
        }

        await outbox.CloseAsync(
            job, NotionJobStatus.Cancelled, "A página não pertence à base configurada.", cancellationToken);
        return null;
    }

    private Task CloseAsConflictAsync(NotionJob job, CancellationToken cancellationToken) =>
        outbox.CloseAsync(
            job, NotionJobStatus.Conflict, "O valor no Notion é diferente do esperado.", cancellationToken);

    /// <summary>
    /// The value already matching the app covers an earlier send whose answer was lost.
    /// </summary>
    private static bool IsExpected(decimal remote, decimal? expected, decimal? local)
    {
        var cents = DomainMappers.ToCents(remote);
        return (expected is { } e && cents == DomainMappers.ToCents(e)) ||
            (local is { } l && cents == DomainMappers.ToCents(l));
    }

    private async Task<IReadOnlyList<NotionPropertyInfo>> LoadSchemaAsync(
        Guid userId,
        Target target,
        CancellationToken cancellationToken)
    {
        if (schemaCache.Get(userId, target.DatabaseId) is { } cached)
        {
            target.SchemaFromCache = true;
            return cached;
        }

        await ThrottleAsync(cancellationToken);
        var response = await notionClient.GetDatabasePropertiesAsync(
            target.Token, target.DatabaseId, cancellationToken);
        if (!response.Ok)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new NotionApiException(
                response.ErrorStatusCode is { } status ? NotionApiException.Classify(status) : NotionErrorKind.Uncertain,
                response.ErrorStatusCode);
        }

        schemaCache.Set(userId, target.DatabaseId, response.Properties);
        return response.Properties;
    }

    /// <summary>The entities that can be sent now, each with its database.</summary>
    private async Task<Dictionary<string, Target>> LoadTargetsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var targets = new Dictionary<string, Target>();
        var notion = (await settingsStore.LoadAsync(userId, cancellationToken)).Notion;
        if (protector.Unprotect(userId, notion.EncryptedToken) is not { Length: > 0 } token)
        {
            return targets;
        }

        foreach (var entity in NotionEntity.All)
        {
            if (notion.Binding(entity) is
                { PushEnabled: true, DatabaseId: { Length: > 0 } databaseId, ColumnMapping: { } mapping })
            {
                targets[entity] = new Target(token, databaseId, mapping);
            }
        }

        return targets;
    }

    private void WarnSkipped(NotionJob job, NotionPayload payload)
    {
        if (payload.SkippedFields.Count > 0)
        {
            logger.LogWarning(
                "Campos não enviados ao Notion por causa do tipo ou das opções da coluna: job {JobId}, usuário {UserId}, {Fields}",
                job.Id, job.UserId, string.Join(", ", payload.SkippedFields));
        }
    }

    private async Task ThrottleAsync(CancellationToken cancellationToken)
    {
        if (_lastRequestAt != 0)
        {
            var remaining = RequestInterval - Stopwatch.GetElapsedTime(_lastRequestAt);
            if (remaining > TimeSpan.Zero)
            {
                await Task.Delay(remaining, cancellationToken);
            }
        }

        _lastRequestAt = Stopwatch.GetTimestamp();
    }

    private static NotionPageState StateOf(ParsedNotionTransaction page) =>
        new(page.NotionPageId, page.NotionCreatedAt, page.NotionLastEditedAt);

    private sealed class Target(string token, string databaseId, NotionColumnMapping mapping)
    {
        public string Token { get; } = token;
        public string DatabaseId { get; } = databaseId;
        public NotionColumnMapping Mapping { get; } = mapping;
        public bool SchemaFromCache { get; set; }
        public bool SearchingEarlierPage { get; set; }
    }
}

internal static class NotionPages
{
    public static bool BelongsTo(JsonElement page, string databaseId) =>
        page.TryGetProperty("parent", out var parent) &&
        parent.TryGetProperty("database_id", out var id) &&
        Guid.TryParse(id.GetString(), out var actual) &&
        Guid.TryParse(databaseId, out var expected) &&
        actual == expected;

    public static bool IsInTrash(JsonElement page) =>
        (page.TryGetProperty("archived", out var archived) && archived.ValueKind == JsonValueKind.True) ||
        (page.TryGetProperty("in_trash", out var trashed) && trashed.ValueKind == JsonValueKind.True);
}
