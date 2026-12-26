using System.Text.Json;
using Dapper;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Notion;

namespace ControleGastos.Api.Features.Settings;

public sealed record NotionState(
    string? EncryptedToken = null,
    string? WorkspaceName = null,
    string? DatabaseId = null,
    string? DatabaseName = null,
    NotionColumnMapping? ColumnMapping = null,
    bool PushEnabled = false,
    NotionBinding? Loans = null)
{
    public NotionBinding Binding(string entity) => entity == NotionEntity.Loan
        ? Loans ?? new NotionBinding()
        : new NotionBinding(DatabaseId, DatabaseName, ColumnMapping, PushEnabled);

    public NotionState With(string entity, NotionBinding binding) => entity == NotionEntity.Loan
        ? this with { Loans = binding }
        : this with
        {
            DatabaseId = binding.DatabaseId,
            DatabaseName = binding.DatabaseName,
            ColumnMapping = binding.ColumnMapping,
            PushEnabled = binding.PushEnabled,
        };
}

public sealed record UserSettingsState(
    string Name,
    string Email,
    string Currency,
    int MonthStartDay,
    NotionState Notion);

/// <summary>Per-user preferences and Notion connection, stored in money_os.usuarios.</summary>
public interface IUserSettingsStore
{
    Task<UserSettingsState> LoadAsync(Guid userId, CancellationToken cancellationToken = default);
    Task SaveProfileAsync(
        Guid userId,
        string name,
        int monthStartDay,
        CancellationToken cancellationToken = default);
    Task SaveNotionAsync(Guid userId, NotionState notion, CancellationToken cancellationToken = default);
}

public sealed class UserSettingsStore(IDatabaseConnectionFactory db) : IUserSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<UserSettingsState> LoadAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                nome,
                email,
                moeda,
                dia_inicio_mes,
                encrypted_notion_token,
                notion_workspace_name,
                notion_database_id,
                notion_database_name,
                notion_column_mapping::text AS notion_column_mapping,
                notion_push_enabled,
                notion_loan_database_id,
                notion_loan_database_name,
                notion_loan_column_mapping::text AS notion_loan_column_mapping,
                notion_loan_push_enabled
            FROM money_os.usuarios
            WHERE id = @UserId
            """;

        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        var row = await conn.QuerySingleAsync<SettingsRow>(new CommandDefinition(
            sql,
            new { UserId = userId },
            cancellationToken: cancellationToken));

        return new UserSettingsState(
            row.nome,
            row.email,
            row.moeda,
            row.dia_inicio_mes,
            new NotionState(
                row.encrypted_notion_token,
                row.notion_workspace_name,
                row.notion_database_id,
                row.notion_database_name,
                ReadMapping(row.notion_column_mapping),
                row.notion_push_enabled,
                new NotionBinding(
                    row.notion_loan_database_id,
                    row.notion_loan_database_name,
                    ReadMapping(row.notion_loan_column_mapping),
                    row.notion_loan_push_enabled)));
    }

    private static NotionColumnMapping? ReadMapping(string? json) =>
        json is null ? null : JsonSerializer.Deserialize<NotionColumnMapping>(json, JsonOptions);

    private static string? WriteMapping(NotionColumnMapping? mapping) =>
        mapping is null ? null : JsonSerializer.Serialize(mapping, JsonOptions);

    public async Task SaveProfileAsync(
        Guid userId,
        string name,
        int monthStartDay,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE money_os.usuarios SET nome = @Name, dia_inicio_mes = @MonthStartDay WHERE id = @UserId",
            new { UserId = userId, Name = name, MonthStartDay = monthStartDay },
            cancellationToken: cancellationToken));
    }

    public async Task SaveNotionAsync(
        Guid userId,
        NotionState notion,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE money_os.usuarios
            SET
                encrypted_notion_token = @EncryptedToken,
                notion_workspace_name = @WorkspaceName,
                notion_database_id = @DatabaseId,
                notion_database_name = @DatabaseName,
                notion_column_mapping = @ColumnMapping::jsonb,
                notion_push_enabled = @PushEnabled,
                notion_loan_database_id = @LoanDatabaseId,
                notion_loan_database_name = @LoanDatabaseName,
                notion_loan_column_mapping = @LoanColumnMapping::jsonb,
                notion_loan_push_enabled = @LoanPushEnabled
            WHERE id = @UserId
            """;

        var loans = notion.Binding(NotionEntity.Loan);
        await using var conn = await db.OpenConnectionAsync(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                UserId = userId,
                notion.EncryptedToken,
                notion.WorkspaceName,
                notion.DatabaseId,
                notion.DatabaseName,
                ColumnMapping = WriteMapping(notion.ColumnMapping),
                notion.PushEnabled,
                LoanDatabaseId = loans.DatabaseId,
                LoanDatabaseName = loans.DatabaseName,
                LoanColumnMapping = WriteMapping(loans.ColumnMapping),
                LoanPushEnabled = loans.PushEnabled,
            },
            cancellationToken: cancellationToken));
    }

    private sealed record SettingsRow(
        string nome,
        string email,
        string moeda,
        int dia_inicio_mes,
        string? encrypted_notion_token,
        string? notion_workspace_name,
        string? notion_database_id,
        string? notion_database_name,
        string? notion_column_mapping,
        bool notion_push_enabled,
        string? notion_loan_database_id,
        string? notion_loan_database_name,
        string? notion_loan_column_mapping,
        bool notion_loan_push_enabled);
}
