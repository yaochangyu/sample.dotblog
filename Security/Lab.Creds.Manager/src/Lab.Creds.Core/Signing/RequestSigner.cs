using System.Security.Cryptography;
using System.Text;
using Lab.Creds.Core.Entities;
using NSec.Cryptography;

namespace Lab.Creds.Core.Signing;

/// <summary>
/// 請求簽章產生器（供 Client 端或整合測試使用）。
/// </summary>
public static class RequestSigner
{
    public static string Sign(
        string algorithm,
        string credential,
        string canonicalRequest)
    {
        var data = Encoding.UTF8.GetBytes(canonicalRequest);

        return algorithm switch
        {
            KeyAlgorithms.HmacSha256 => SignHmac(credential, data),
            KeyAlgorithms.EcdsaP256 => SignEcdsaP256(credential, data),
            KeyAlgorithms.Ed25519 => SignEd25519(credential, data),
            _ => throw new ArgumentException($"不支援的演算法：{algorithm}", nameof(algorithm))
        };
    }

    private static string SignHmac(string secret, byte[] data)
    {
        var keyBytes = Encoding.UTF8.GetBytes(secret);
        var hash = HMACSHA256.HashData(keyBytes, data);
        return Convert.ToBase64String(hash);
    }

    private static string SignEcdsaP256(string privateKeyPem, byte[] data)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(privateKeyPem);
        var sig = ecdsa.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return Convert.ToBase64String(sig);
    }

    private static string SignEd25519(string privateKeyPem, byte[] data)
    {
        var keyBytes = Encoding.ASCII.GetBytes(privateKeyPem);
        using var key = Key.Import(SignatureAlgorithm.Ed25519, keyBytes, KeyBlobFormat.PkixPrivateKeyText);
        var sig = SignatureAlgorithm.Ed25519.Sign(key, data);
        return Convert.ToBase64String(sig);
    }
}
