namespace Lab.Signature.WebApi.Models;

/// <summary>
/// 訂單 API 的 Scope 常數與授權 Policy 名稱定義。
/// 每個受保護端點都必須對應到其中一個 Scope。
/// </summary>
public static class OrderScopes
{
    public const string ClaimType = "scope";

    public const string Read = "orders:read";
    public const string Write = "orders:write";
    public const string Cancel = "orders:cancel";
    public const string Refund = "orders:refund";

    public static readonly string[] All = [Read, Write, Cancel, Refund];
}
