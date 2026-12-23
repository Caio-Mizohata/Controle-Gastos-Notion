using System.Text.Json;
using ControleGastos.Api.Features.Notion;
using ControleGastos.Api.Features.Settings;

namespace ControleGastos.Api.Common.Security;

public sealed record PersistedAppState
{
    public UserProfileDto Profile { get; init; } = new(string.Empty, string.Empty);
    public UserPreferencesDto Preferences { get; init; } = new("BRL", 1);
    public string? PasswordHash { get; init; }
    public string? EncryptedNotionToken { get; init; }
    public string? NotionWorkspaceName { get; init; }
    public string? NotionDatabaseId { get; init; }
    public string? NotionDatabaseName { get; init; }
    public NotionColumnMapping? NotionColumnMapping { get; init; }
}

public interface IAppStateStore
{
    Task<PersistedAppState> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(PersistedAppState state, CancellationToken cancellationToken = default);
}

/// <summary>
/// Persists non-transactional app settings and encrypted secrets in a local server file,
/// keeping the existing PostgreSQL schema in Notion_Financeiro completely untouched.
/// </summary>
public sealed class FileAppStateStore : IAppStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _filePath;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public FileAppStateStore(IConfiguration configuration)
    {
        var configured = configuration["AppState:Path"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            _filePath = configured;
        }
        else
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            _filePath = Path.Combine(home, ".controle-gastos", "app-state.json");
        }
    }

    public async Task<PersistedAppState> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(_filePath))
            {
                return new PersistedAppState();
            }

            await using var stream = File.OpenRead(_filePath);
            var loaded = await JsonSerializer.DeserializeAsync<PersistedAppState>(
                stream,
                JsonOptions,
                cancellationToken);
            return loaded ?? new PersistedAppState();
        }
        catch
        {
            return new PersistedAppState();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SaveAsync(PersistedAppState state, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await using var stream = File.Create(_filePath);
            await JsonSerializer.SerializeAsync(stream, state, JsonOptions, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }
}
