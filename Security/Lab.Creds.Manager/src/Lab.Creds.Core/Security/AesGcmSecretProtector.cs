using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Lab.Creds.Core.Security;

/// <summary>
/// 使用 AES-256-GCM 加解密 HMAC Secret。
/// 輸出格式為 Base64(12-byte Nonce || Ciphertext || 16-byte Tag)。
/// </summary>
public sealed class AesGcmSecretProtector : ISecretProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly byte[] _masterKey;

    public AesGcmSecretProtector(IOptions<SecurityOptions> options)
    {
        var raw = options.Value.MasterKeyBase64;
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException("Security:MasterKeyBase64 未設定。");
        }

        _masterKey = Convert.FromBase64String(raw);
        if (_masterKey.Length != 32)
        {
            throw new InvalidOperationException("Security:MasterKeyBase64 解碼後必須為 32 bytes (256-bit)。");
        }
    }

    public string Protect(string plaintext)
    {
        ArgumentException.ThrowIfNullOrEmpty(plaintext);

        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(_masterKey, TagSize);
        aes.Encrypt(nonce, plaintextBytes, ciphertext, tag);

        var combined = new byte[NonceSize + ciphertext.Length + TagSize];
        Buffer.BlockCopy(nonce, 0, combined, 0, NonceSize);
        Buffer.BlockCopy(ciphertext, 0, combined, NonceSize, ciphertext.Length);
        Buffer.BlockCopy(tag, 0, combined, NonceSize + ciphertext.Length, TagSize);

        return Convert.ToBase64String(combined);
    }

    public string Unprotect(string ciphertextBase64)
    {
        ArgumentException.ThrowIfNullOrEmpty(ciphertextBase64);

        var combined = Convert.FromBase64String(ciphertextBase64);
        if (combined.Length <= NonceSize + TagSize)
        {
            throw new CryptographicException("密文格式不正確。");
        }

        var cipherLen = combined.Length - NonceSize - TagSize;
        var nonce = combined.AsSpan(0, NonceSize);
        var ciphertext = combined.AsSpan(NonceSize, cipherLen);
        var tag = combined.AsSpan(NonceSize + cipherLen, TagSize);
        var plaintextBytes = new byte[cipherLen];

        using var aes = new AesGcm(_masterKey, TagSize);
        aes.Decrypt(nonce, ciphertext, tag, plaintextBytes);

        return Encoding.UTF8.GetString(plaintextBytes);
    }
}
