namespace Lab.Creds.Core.Caching;

public sealed record CachedApiKey(
    Guid Id,
    Guid SystemId,
    bool SystemIsEnabled,
    string KeyId,
    string Algorithm,
    string? EncryptedSecret,
    string? PublicKeyPem,
    string Status,
    DateTimeOffset? ExpiresAt,
    IReadOnlyList<string> EnabledScopes);

public interface IApiKeyCache
{
    Task<CachedApiKey?> GetAsync(string keyId, CancellationToken ct = default);
    Task InvalidateAsync(string keyId, CancellationToken ct = default);
    Task InvalidateManyAsync(IEnumerable<string> keyIds, CancellationToken ct = default);
}
