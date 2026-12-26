using Dapper;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Common.Security;

namespace ControleGastos.Api.Features.Settings;

public interface ISettingsRepository
{
    Task<UserSettingsDto> GetAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Saves name and preferences. E-mail and Notion status have their own endpoints.</summary>
    Task<UserSettingsDto> UpdateAsync(
        Guid userId,
        UserSettingsDto settings,
        CancellationToken cancellationToken = default);
}

public sealed class SettingsRepository(
    IDatabaseConnectionFactory db,
    IUserSettingsStore store,
    ISecretProtector protector) : ISettingsRepository
{
    public async Task<UserSettingsDto> GetAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var state = await store.LoadAsync(userId, cancellationToken);
        var lastSyncAt = await ReadLastSyncTimestampAsync(userId, cancellationToken);

        var hasToken = !string.IsNullOrWhiteSpace(state.Notion.EncryptedToken);
        var isConnected = hasToken && protector.Unprotect(userId, state.Notion.EncryptedToken) is not null;

        return new UserSettingsDto(
            Profile: new UserProfileDto(state.Name, state.Email),
            Preferences: new UserPreferencesDto(state.Currency, state.MonthStartDay),
            Notion: new NotionIntegrationStatusDto(
                Connected: isConnected,
                WorkspaceName: state.Notion.WorkspaceName,
                DatabaseId: state.Notion.DatabaseId,
                DatabaseName: state.Notion.DatabaseName,
                LastSyncAt: lastSyncAt,
                StatusMessage: hasToken && !isConnected
                    ? "Não foi possível ler o token salvo. Conecte o Notion novamente."
                    : null,
                ColumnMapping: state.Notion.ColumnMapping,
                PushEnabled: state.Notion.PushEnabled,
                Loans: state.Notion.Loans));
    }

    public async Task<UserSettingsDto> UpdateAsync(
        Guid userId,
        UserSettingsDto settings,
        CancellationToken cancellationToken = default)
    {
        await store.SaveProfileAsync(
            userId,
            settings.Profile.Name.Trim(),
            Math.Clamp(settings.Preferences.MonthStartDay, 1, 28),
            cancellationToken);
        return await GetAsync(userId, cancellationToken);
    }

    private async Task<string?> ReadLastSyncTimestampAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!db.IsConfigured)
        {
            return null;
        }

        try
        {
            await using var conn = await db.OpenConnectionAsync(cancellationToken);
            const string sql = """
                SELECT executado_em
                FROM money_os.ccn_sync_logs
                WHERE user_id = @UserId
                ORDER BY executado_em DESC
                LIMIT 1
                """;

            var ts = await conn.ExecuteScalarAsync<DateTimeOffset?>(
                new CommandDefinition(sql, new { UserId = userId }, cancellationToken: cancellationToken));

            return ts?.ToString("O");
        }
        catch
        {
            return null;
        }
    }
}
