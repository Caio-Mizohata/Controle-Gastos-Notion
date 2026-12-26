using ControleGastos.Api.Features.Notion;

namespace ControleGastos.Api.Features.Settings;

public sealed record UserProfileDto(string Name, string Email);
public sealed record UserPreferencesDto(string Currency, int MonthStartDay);
public sealed record NotionIntegrationStatusDto(
    bool Connected,
    string? WorkspaceName = null,
    string? DatabaseId = null,
    string? DatabaseName = null,
    string? LastSyncAt = null,
    string? StatusMessage = null,
    NotionColumnMapping? ColumnMapping = null,
    bool PushEnabled = false,
    NotionBinding? Loans = null);

public sealed record UserSettingsDto(
    UserProfileDto Profile,
    UserPreferencesDto Preferences,
    NotionIntegrationStatusDto Notion);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
