using System.Net;
using System.Text;
using Lab.Creds.Core.Signing;
using Microsoft.Playwright;

namespace Lab.Creds.Tests.Support;

public sealed record IssuedCredential(
    string KeyId,
    string Algorithm,
    string Credential,
    string? PublicKeyPem = null);

public sealed class ScenarioState
{
    public HttpClient AdminClient { get; set; } = null!;
    public HttpClient WebApiClient { get; set; } = null!;

    public Guid SystemId { get; set; }
    public Dictionary<string, Guid> Scopes { get; } = new(StringComparer.Ordinal);
    public IssuedCredential? PrimaryKey { get; set; }
    public IssuedCredential? SecondaryKey { get; set; }

    public HttpResponseMessage? LastResponse { get; set; }
    public string? LastResponseBody { get; set; }
    public string? LastNonce { get; set; }
    public string? LastTimestamp { get; set; }

    public IBrowser? Browser { get; set; }
    public IPage? Page { get; set; }
    public string? AdminBaseUrl { get; set; }

    public async Task<HttpResponseMessage> SendSignedRequestAsync(
        IssuedCredential cred,
        HttpMethod method,
        string pathAndQuery,
        string? jsonBody = null,
        string? overrideTimestamp = null,
        string? overrideNonce = null,
        string? overrideSignature = null,
        DateTimeOffset? nowOverride = null)
    {
        var uriParts = pathAndQuery.Split('?', 2);
        var path = uriParts[0];
        var query = uriParts.Length > 1 ? uriParts[1] : null;

        var timestamp = overrideTimestamp
            ?? (nowOverride ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds().ToString();
        var nonce = overrideNonce ?? Guid.NewGuid().ToString("N");

        var bodyBytes = string.IsNullOrEmpty(jsonBody)
            ? []
            : Encoding.UTF8.GetBytes(jsonBody);

        var canonical = CanonicalRequestBuilder.Build(
            method.Method,
            path,
            query,
            timestamp,
            nonce,
            bodyBytes);

        var signature = overrideSignature ?? RequestSigner.Sign(cred.Algorithm, cred.Credential, canonical);

        using var req = new HttpRequestMessage(method, pathAndQuery);
        req.Headers.Add("X-Key-Id", cred.KeyId);
        req.Headers.Add("X-Timestamp", timestamp);
        req.Headers.Add("X-Nonce", nonce);
        req.Headers.Add("X-Signature", signature);

        if (jsonBody is not null)
        {
            req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        }

        LastTimestamp = timestamp;
        LastNonce = nonce;
        LastResponse = await WebApiClient.SendAsync(req);
        LastResponseBody = await LastResponse.Content.ReadAsStringAsync();
        return LastResponse;
    }
}
