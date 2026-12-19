using System.Security.Cryptography;
using System.Text;
using Lab.Creds.Core.Entities;
using Lab.Creds.Core.Security;
using NSec.Cryptography;

namespace Lab.Creds.Core.Signing;

public interface ISignatureVerifier
{
    bool Verify(
        string algorithm,
        string? encryptedSecret,
        string? publicKeyPem,
        string canonicalRequest,
        string signatureBase64);
}

/// <summary>
/// 依資料庫記錄的演算法驗證請求簽章（不信任 Client 端指定演算法）。
/// </summary>
public sealed class SignatureVerifier(ISecretProtector secretProtector) : ISignatureVerifier
{
    public bool Verify(
        string algorithm,
        string? encryptedSecret,
        string? publicKeyPem,
        string canonicalRequest,
        string signatureBase64)
    {
        if (string.IsNullOrWhiteSpace(signatureBase64))
        {
            return false;
        }

        byte[] signatureBytes;
        try
        {
            signatureBytes = Convert.FromBase64String(signatureBase64);
        }
        catch (FormatException)
        {
            return false;
        }

        var data = Encoding.UTF8.GetBytes(canonicalRequest);

        return algorithm switch
        {
            KeyAlgorithms.HmacSha256 => VerifyHmac(encryptedSecret, data, signatureBytes),
            KeyAlgorithms.EcdsaP256 => VerifyEcdsaP256(publicKeyPem, data, signatureBytes),
            KeyAlgorithms.Ed25519 => VerifyEd25519(publicKeyPem, data, signatureBytes),
            _ => false
        };
    }

    private bool VerifyHmac(string? encryptedSecret, byte[] data, byte[] signatureBytes)
    {
        if (string.IsNullOrWhiteSpace(encryptedSecret))
        {
            return false;
        }

        string secret;
        try
        {
            secret = secretProtector.Unprotect(encryptedSecret);
        }
        catch (CryptographicException)
        {
            return false;
        }

        var keyBytes = Encoding.UTF8.GetBytes(secret);
        var expected = HMACSHA256.HashData(keyBytes, data);
        return CryptographicOperations.FixedTimeEquals(expected, signatureBytes);
    }

    private static bool VerifyEcdsaP256(string? publicKeyPem, byte[] data, byte[] signatureBytes)
    {
        if (string.IsNullOrWhiteSpace(publicKeyPem))
        {
            return false;
        }

        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(publicKeyPem);
            return ecdsa.VerifyData(data, signatureBytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool VerifyEd25519(string? publicKeyPem, byte[] data, byte[] signatureBytes)
    {
        if (string.IsNullOrWhiteSpace(publicKeyPem))
        {
            return false;
        }

        try
        {
            var pemBytes = Encoding.ASCII.GetBytes(publicKeyPem);
            if (!PublicKey.TryImport(SignatureAlgorithm.Ed25519, pemBytes, KeyBlobFormat.PkixPublicKeyText, out var publicKey)
                || publicKey is null)
            {
                return false;
            }

            return SignatureAlgorithm.Ed25519.Verify(publicKey, data, signatureBytes);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
