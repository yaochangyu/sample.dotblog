using System.Text.Json;
using Lab.Creds.Core.Data;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

namespace Lab.Creds.Core.Caching;

/// <summary>
/// 優先讀取 Redis 快取的 ApiKey 查詢服務；快取未命中時回源 PostgreSQL 並寫回 Redis。
/// </summary>
public sealed class RedisApiKeyCache(
    IConnectionMultiplexer redis,
    CredsDbContext db) : IApiKeyCache
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);
    private static string KeyPrefix(string keyId) => $"apikey:{keyId}";

    public async Task<CachedApiKey?> GetAsync(string keyId, CancellationToken ct = default)
    {
        var dbRedis = redis.GetDatabase();
        var cacheKey = KeyPrefix(keyId);

        var cachedJson = await dbRedis.StringGetAsync(cacheKey);
        if (cachedJson.HasValue)
        {
            return JsonSerializer.Deserialize<CachedApiKey>(cachedJson.ToString());
        }

        var entity = await db.ApiKeys
            .AsNoTracking()
            .Include(k => k.System)
            .Include(k => k.ApiKeyScopes)
                .ThenInclude(aks => aks.Scope)
            .FirstOrDefaultAsync(k => k.KeyId == keyId, ct);

        if (entity is null)
        {
            return null;
        }

        var enabledScopes = entity.ApiKeyScopes
            .Where(aks => aks.Scope.IsEnabled)
            .Select(aks => aks.Scope.Name)
            .ToArray();

        var item = new CachedApiKey(
            entity.Id,
            entity.SystemId,
            entity.System.IsEnabled,
            entity.KeyId,
            entity.Algorithm,
            entity.EncryptedSecret,
            entity.PublicKeyPem,
            entity.Status,
            entity.ExpiresAt,
            enabledScopes);

        await dbRedis.StringSetAsync(cacheKey, JsonSerializer.Serialize(item), CacheTtl);
        return item;
    }

    public Task InvalidateAsync(string keyId, CancellationToken ct = default)
    {
        var dbRedis = redis.GetDatabase();
        return dbRedis.KeyDeleteAsync(KeyPrefix(keyId));
    }

    public async Task InvalidateManyAsync(IEnumerable<string> keyIds, CancellationToken ct = default)
    {
        var keys = keyIds
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.Ordinal)
            .Select(k => (RedisKey)KeyPrefix(k))
            .ToArray();

        if (keys.Length > 0)
        {
            await redis.GetDatabase().KeyDeleteAsync(keys);
        }
    }
}
