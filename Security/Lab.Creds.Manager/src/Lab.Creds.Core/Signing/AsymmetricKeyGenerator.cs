using System.Security.Cryptography;
using System.Text;
using Lab.Creds.Core.Entities;
using NSec.Cryptography;

namespace Lab.Creds.Core.Signing;

public sealed record GeneratedKeyPair(string PublicKeyPem, string PrivateKeyPem);

/// <summary>
/// 產生 ECDSA-P256 與 ED25519 非對稱金鑰對（SPKI 公鑰 PEM / PKCS#8 私鑰 PEM）。
/// </summary>
public static class AsymmetricKeyGenerator
{
    public static GeneratedKeyPair Generate(string algorithm)
    {
        return algorithm switch
        {
            KeyAlgorithms.EcdsaP256 => GenerateEcdsaP256(),
            KeyAlgorithms.Ed25519 => GenerateEd25519(),
            _ => throw new ArgumentException($"不支援的非對稱演算法：{algorithm}", nameof(algorithm))
        };
    }

    private static GeneratedKeyPair GenerateEcdsaP256()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new GeneratedKeyPair(
            ecdsa.ExportSubjectPublicKeyInfoPem(),
            ecdsa.ExportPkcs8PrivateKeyPem());
    }

    private static GeneratedKeyPair GenerateEd25519()
    {
        var creationParams = new KeyCreationParameters
        {
            ExportPolicy = KeyExportPolicies.AllowPlaintextExport
        };
        using var key = Key.Create(SignatureAlgorithm.Ed25519, creationParams);
        var publicPem = Encoding.ASCII.GetString(key.PublicKey.Export(KeyBlobFormat.PkixPublicKeyText));
        var privatePem = Encoding.ASCII.GetString(key.Export(KeyBlobFormat.PkixPrivateKeyText));
        return new GeneratedKeyPair(publicPem, privatePem);
    }
}
