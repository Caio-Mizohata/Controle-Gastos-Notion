using Dapper;
using Microsoft.AspNetCore.Identity;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Common.Security;

namespace ControleGastos.Api.Features.Settings;

public interface ISettingsRepository
{
    Task<UserSettingsDto> GetAsync(CancellationToken cancellationToken = default);
    Task<UserSettingsDto> UpdateAsync(UserSettingsDto settings, CancellationToken cancellationToken = default);
    Task<(bool Ok, string Message)> ChangePasswordAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default);
}

public sealed class SettingsRepository(
    IDatabaseConnectionFactory db,
    IAppStateStore stateStore,
    IPasswordHasher<string> passwordHasher) : ISettingsRepository
{
    private const string SingleUserKey = "owner";

    public async Task<UserSettingsDto> GetAsync(CancellationToken cancellationToken = default)
    {
        var state = await stateStore.LoadAsync(cancellationToken);
        var lastSyncAt = await ReadLastSyncTimestampAsync(cancellationToken);

        var isConnected = !string.IsNullOrWhiteSpace(state.EncryptedNotionToken);

        return new UserSettingsDto(
            Profile: state.Profile,
            Preferences: state.Preferences,
            Notion: new NotionIntegrationStatusDto(
                Connected: isConnected,
                WorkspaceName: state.NotionWorkspaceName,
                DatabaseId: state.NotionDatabaseId,
                DatabaseName: state.NotionDatabaseName,
                LastSyncAt: lastSyncAt,
                ColumnMapping: state.NotionColumnMapping));
    }

    public async Task<UserSettingsDto> UpdateAsync(
        UserSettingsDto settings,
        CancellationToken cancellationToken = default)
    {
        var state = await stateStore.LoadAsync(cancellationToken);
        var clampedDay = Math.Clamp(settings.Preferences.MonthStartDay, 1, 28);

        var updated = state with
        {
            Profile = new UserProfileDto(
                settings.Profile.Name.Trim(),
                settings.Profile.Email.Trim()),
            Preferences = new UserPreferencesDto("BRL", clampedDay),
        };

        await stateStore.SaveAsync(updated, cancellationToken);
        return await GetAsync(cancellationToken);
    }

    public async Task<(bool Ok, string Message)> ChangePasswordAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 8)
        {
            return (false, "A nova senha deve ter pelo menos 8 caracteres.");
        }

        var state = await stateStore.LoadAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(state.PasswordHash))
        {
            var verify = passwordHasher.VerifyHashedPassword(
                SingleUserKey,
                state.PasswordHash,
                currentPassword ?? string.Empty);

            if (verify == PasswordVerificationResult.Failed)
            {
                return (false, "A senha atual informada está incorreta.");
            }
        }

        var newHash = passwordHasher.HashPassword(SingleUserKey, newPassword);
        await stateStore.SaveAsync(state with { PasswordHash = newHash }, cancellationToken);

        return (true, "Sua senha de acesso foi atualizada.");
    }

    private async Task<string?> ReadLastSyncTimestampAsync(CancellationToken cancellationToken)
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
                ORDER BY executado_em DESC
                LIMIT 1
                """;

            var ts = await conn.ExecuteScalarAsync<DateTimeOffset?>(
                new CommandDefinition(sql, cancellationToken: cancellationToken));

            return ts?.ToString("O");
        }
        catch
        {
            return null;
        }
    }
}
