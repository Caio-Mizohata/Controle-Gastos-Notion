using Microsoft.Extensions.Caching.Memory;

namespace ControleGastos.Api.Features.Notion;

/// <summary>Column names, types and options of each user's database, for five minutes.</summary>
public sealed class NotionSchemaCache(IMemoryCache cache)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    public IReadOnlyList<NotionPropertyInfo>? Get(Guid userId, string databaseId) =>
        cache.Get<IReadOnlyList<NotionPropertyInfo>>(Key(userId, databaseId));

    public void Set(Guid userId, string databaseId, IReadOnlyList<NotionPropertyInfo> schema) =>
        cache.Set(Key(userId, databaseId), schema, Lifetime);

    public void Invalidate(Guid userId, string? databaseId)
    {
        if (!string.IsNullOrEmpty(databaseId))
        {
            cache.Remove(Key(userId, databaseId));
        }
    }

    private static (string, Guid, string) Key(Guid userId, string databaseId) =>
        (nameof(NotionSchemaCache), userId, databaseId);
}
