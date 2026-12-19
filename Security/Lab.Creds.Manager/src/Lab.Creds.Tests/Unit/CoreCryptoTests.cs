using System.Security.Cryptography;
using Lab.Creds.Core.Entities;
using Lab.Creds.Core.Security;
using Lab.Creds.Core.Signing;
using Microsoft.Extensions.Options;

namespace Lab.Creds.Tests.Unit;

public sealed class CoreCryptoTests
{
    [Fact]
    public void CanonicalRequestBuilder_ShouldSortQueryParamsAndHashEmptyBody()
    {
        var result = CanonicalRequestBuilder.Build(
            "get",
            "/api/orders",
            "?z=2&a=hello+world&a=1",
            "1766132508",
            "nonce-1",
            []);

        var expected =
            "GET\n/api/orders\na=1&a=hello%20world&z=2\n1766132508\nnonce-1\n47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=";
        Assert.Equal(expected, result);
    }

    [Fact]
    public void AesGcmSecretProtector_ShouldRoundTripAndDetectTampering()
    {
        var opts = Options.Create(new SecurityOptions
        {
            MasterKeyBase64 = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY="
        });
        var protector = new AesGcmSecretProtector(opts);

        var encrypted = protector.Protect("sk_live_secret_123");
        Assert.Equal("sk_live_secret_123", protector.Unprotect(encrypted));

        var bytes = Convert.FromBase64String(encrypted);
        bytes[^1] ^= 0xFF;
        var tampered = Convert.ToBase64String(bytes);

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(tampered));
    }

    [Theory]
    [InlineData(KeyAlgorithms.EcdsaP256)]
    [InlineData(KeyAlgorithms.Ed25519)]
    public void AsymmetricKeyGenerator_ShouldProduceUsableKeyPairs(string algorithm)
    {
        var pair = AsymmetricKeyGenerator.Generate(algorithm);
        var verifier = new SignatureVerifier(new AesGcmSecretProtector(Options.Create(new SecurityOptions
        {
            MasterKeyBase64 = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY="
        })));

        var canonical = "GET\n/api/orders\n\n1766132508\nn1\n47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=";
        var sig = RequestSigner.Sign(algorithm, pair.PrivateKeyPem, canonical);

        Assert.True(verifier.Verify(algorithm, null, pair.PublicKeyPem, canonical, sig));
    }
}
