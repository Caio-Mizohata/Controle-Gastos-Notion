using Dapper;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Settings;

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
    IUserSettingsStore settingsStore) : INotionSyncService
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

        var existingIds = (await conn.QueryAsync<Guid>(
            new CommandDefinition(
                "SELECT notion_page_id FROM money_os.ccn_transacoes WHERE user_id = @UserId AND notion_page_id IS NOT NULL",
                new { UserId = userId },
                cancellationToken: cancellationToken)))
            .ToHashSet();

        var inserted = 0;
        var ignoredExisting = 0;
        var skippedInvalid = 0;

        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        const string insertSql = """
            INSERT INTO money_os.ccn_transacoes
                (user_id, notion_page_id, data_transacao, descricao, tipo, valor, banco, categoria, origem, notion_created_at, notion_last_edited_at, synced_at, created_at)
            VALUES
                (@UserId, @NotionPageId, @DataTransacao, @Descricao, @Tipo, @Valor, @Banco, @Categoria, 'notion', @NotionCreatedAt, @NotionLastEditedAt, NOW(), NOW())
            """;

        foreach (var page in pages)
        {
            if (existingIds.Contains(page.NotionPageId))
            {
                ignoredExisting++;
                continue;
            }

            if (string.IsNullOrWhiteSpace(page.Descricao) || !page.DataTransacao.HasValue || page.Valor <= 0m)
            {
                skippedInvalid++;
                continue;
            }

            var isIncome = DomainMappers.NormalizeTransactionType(page.Tipo) == "income";
            var dbTipo = isIncome ? "Receita" : "Despesa";
            var valorAbs = Math.Abs(page.Valor);

            await conn.ExecuteAsync(
                new CommandDefinition(
                    insertSql,
                    new
                    {
                        UserId = userId,
                        page.NotionPageId,
                        DataTransacao = page.DataTransacao.Value.ToDateTime(TimeOnly.MinValue),
                        Descricao = page.Descricao.Trim(),
                        Tipo = dbTipo,
                        Valor = valorAbs,
                        Banco = string.IsNullOrWhiteSpace(page.Banco) ? "Não informado" : page.Banco.Trim(),
                        Categoria = string.IsNullOrWhiteSpace(page.Categoria) ? "Sem categoria" : page.Categoria.Trim(),
                        page.NotionCreatedAt,
                        page.NotionLastEditedAt,
                    },
                    transaction: tx,
                    cancellationToken: cancellationToken));

            existingIds.Add(page.NotionPageId);
            inserted++;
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
}
