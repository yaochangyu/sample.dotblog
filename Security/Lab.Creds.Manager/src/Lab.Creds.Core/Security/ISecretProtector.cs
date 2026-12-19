namespace Lab.Creds.Core.Security;

/// <summary>
/// 負責加密與解密 HMAC Secret 的介面。
/// </summary>
public interface ISecretProtector
{
    string Protect(string plaintext);
    string Unprotect(string ciphertextBase64);
}

/// <summary>
/// 安全性組態選項。
/// </summary>
public class SecurityOptions
{
    public const string SectionName = "Security";
    public string MasterKeyBase64 { get; set; } = string.Empty;
}
