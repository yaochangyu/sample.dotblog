namespace Lab.Creds.Core.Entities;

/// <summary>
/// 支援的請求簽章演算法。
/// </summary>
public static class KeyAlgorithms
{
    public const string HmacSha256 = "HMAC-SHA256";
    public const string EcdsaP256 = "ECDSA-P256";
    public const string Ed25519 = "ED25519";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        HmacSha256,
        EcdsaP256,
        Ed25519
    };
}

/// <summary>
/// API Key 狀態。
/// </summary>
public static class ApiKeyStatuses
{
    public const string Active = "Active";
    public const string Rotating = "Rotating";
    public const string Revoked = "Revoked";
}

/// <summary>
/// 頒發給系統的 API Key 實體。
/// </summary>
public class ApiKey
{
    public Guid Id { get; set; }
    public Guid SystemId { get; set; }
    public string KeyId { get; set; } = string.Empty;
    public string Algorithm { get; set; } = KeyAlgorithms.HmacSha256;
    public string? EncryptedSecret { get; set; }
    public string? SecretHint { get; set; }
    public string? PublicKeyPem { get; set; }
    public string Status { get; set; } = ApiKeyStatuses.Active;
    public string? Owner { get; set; }
    public string? Contact { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public string? ReplacedByKeyId { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevokeReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public SystemClient System { get; set; } = null!;
    public ICollection<ApiKeyScope> ApiKeyScopes { get; set; } = new List<ApiKeyScope>();
}
