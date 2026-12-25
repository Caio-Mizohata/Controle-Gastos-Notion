using Dapper;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Settings;
using Npgsql;

namespace ControleGastos.Api.Features.Notion;

public interface INotionSyncService
{
    Task<NotionPullResult> PullTransactionsAsync(
        Guid userId,
        string token,
        CancellationToken cancellationToken = default);
}

public sealed class NotionSyncService(
    IHttpClientFactory httpClientFactory,
    IDatabaseConnectionFactory db,
    IUserSettingsStore settingsStore,
    INotionUserLock userLock) : INotionSyncService
{
    public async Task<NotionPullResult> PullTransactionsAsync(
        Guid userId,
        string token,
        CancellationToken cancellationToken = default)
    {
        if (!db.IsConfigured)
        {
            return new NotionPullResult(false, "Conexão com o PostgreSQL não está configurada.");
        }

        var notion = (await settingsStore.LoadAsync(userId, cancellationToken)).Notion;
        if (!Guid.TryParse(notion.DatabaseId, out var databaseId))
        {
            return new NotionPullResult(
                false,
                "Selecione uma base do Notion em Configurações antes de sincronizar.");
        }

        // Taken before reading Notion, so no page is created or deleted between the read and the insert.
        await using var handle = await userLock.TryAcquireAsync(
            userId, NotionOutboxService.LockWait, cancellationToken);
        if (handle is null)
        {
            return new NotionPullResult(
                false, "Já há uma sincronização em andamento. Tente novamente em instantes.");
        }

        var client = httpClientFactory.CreateClient("Notion");
        var (ok, errorMessage, pages) = await NotionDatabaseReader.FetchAllDatabasePagesAsync(
            client,
            token,
            databaseId.ToString("D"),
            cancellationToken,
            notion.ColumnMapping);
        if (!ok)
        {
            return new NotionPullResult(false, errorMessage ?? "Falha ao consultar a base do Notion.");
        }

        await using var conn = await db.OpenConnectionAsync(cancellationToken);

        var knownPages = await NotionOutboxRepository.ReadKnownPagesAsync(conn, userId, cancellationToken);
        var uncertainCreates = await NotionOutboxRepository.ReadUncertainCreatesAsync(conn, userId, cancellationToken);

        var inserted = 0;
        var ignoredExisting = 0;
        var skippedInvalid = 0;

        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        foreach (var page in pages)
        {
            // A page that may come from an unconfirmed creation is left for the worker to link.
            if (knownPages.Contains(page.NotionPageId) || uncertainCreates.Any(create => create.MayBe(page)))
            {
                ignoredExisting++;
                continue;
            }

            if (string.IsNullOrWhiteSpace(page.Descricao) || !page.DataTransacao.HasValue || page.Valor <= 0m)
            {
                skippedInvalid++;
                continue;
            }

            inserted += await InsertPageAsync(conn, tx, userId, page, cancellationToken);
            knownPages.Add(page.NotionPageId);
        }

        const string logSql = """
            INSERT INTO money_os.ccn_sync_logs
                (user_id, modo, lidos_fonte, inseridos_banco, ignorados_existentes, executado_em)
            VALUES
                (@UserId, 'pull', @Lidos, @Inseridos, @Ignorados, NOW())
            """;

        await conn.ExecuteAsync(
            new CommandDefinition(
                logSql,
                new
                {
                    UserId = userId,
                    Lidos = pages.Count,
                    Inseridos = inserted,
                    Ignorados = ignoredExisting,
                },
                transaction: tx,
                cancellationToken: cancellationToken));

        await tx.CommitAsync(cancellationToken);

        var summary = skippedInvalid > 0
            ? $"Sincronização concluída: {pages.Count} lido(s) do Notion, {inserted} novo(s) inserido(s), {ignoredExisting} já existente(s) e {skippedInvalid} incompleto(s) ignorado(s)."
            : $"Sincronização concluída: {pages.Count} lido(s) do Notion, {inserted} novo(s) inserido(s) e {ignoredExisting} já existente(s) ignorado(s).";

        return new NotionPullResult(
            Ok: true,
            Message: summary,
            ReadFromNotion: pages.Count,
            Inserted: inserted,
            IgnoredExisting: ignoredExisting,
            SkippedInvalid: skippedInvalid);
    }

    /// <summary>Inserts a valid page as a transaction. Returns 0 if it is already linked to one.</summary>
    internal static Task<int> InsertPageAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid userId,
        ParsedNotionTransaction page,
        CancellationToken cancellationToken) =>
        connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO money_os.ccn_transacoes
                (user_id, notion_page_id, data_transacao, descricao, tipo, valor, banco, categoria, origem, notion_created_at, notion_last_edited_at, synced_at, created_at)
            VALUES
                (@UserId, @NotionPageId, @DataTransacao, @Descricao, @Tipo, @Valor, @Banco, @Categoria, 'notion', @NotionCreatedAt, @NotionLastEditedAt, NOW(), NOW())
            ON CONFLICT (user_id, notion_page_id) WHERE notion_page_id IS NOT NULL DO NOTHING
            """,
            new
            {
                UserId = userId,
                page.NotionPageId,
                DataTransacao = page.DataTransacao!.Value.ToDateTime(TimeOnly.MinValue),
                Descricao = page.Descricao.Trim(),
                Tipo = DomainMappers.NormalizeTransactionType(page.Tipo) == "income" ? "Receita" : "Despesa",
                Valor = Math.Abs(page.Valor),
                Banco = string.IsNullOrWhiteSpace(page.Banco) ? "Não informado" : page.Banco.Trim(),
                Categoria = string.IsNullOrWhiteSpace(page.Categoria) ? "Sem categoria" : page.Categoria.Trim(),
                page.NotionCreatedAt,
                page.NotionLastEditedAt,
            },
            transaction,
            cancellationToken: cancellationToken));
}
