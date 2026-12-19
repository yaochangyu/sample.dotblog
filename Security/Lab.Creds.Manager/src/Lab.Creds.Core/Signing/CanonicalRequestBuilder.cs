using System.Security.Cryptography;
using System.Text;

namespace Lab.Creds.Core.Signing;

/// <summary>
/// 建構符合規格的 Canonical Request 字串。
/// 格式：{METHOD}\n{PATH}\n{SORTED_QUERY}\n{TIMESTAMP}\n{NONCE}\n{BODY_SHA256_BASE64}
/// </summary>
public static class CanonicalRequestBuilder
{
    public static string Build(
        string method,
        string path,
        string? queryString,
        string timestamp,
        string nonce,
        ReadOnlySpan<byte> bodyBytes)
    {
        var normalizedMethod = method.Trim().ToUpperInvariant();
        var normalizedPath = string.IsNullOrEmpty(path) ? "/" : (path.StartsWith('/') ? path : "/" + path);
        var sortedQuery = NormalizeAndSortQuery(queryString);
        var bodyHash = ComputeSha256Base64(bodyBytes);

        return $"{normalizedMethod}\n{normalizedPath}\n{sortedQuery}\n{timestamp}\n{nonce}\n{bodyHash}";
    }

    public static string ComputeSha256Base64(ReadOnlySpan<byte> bodyBytes)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(bodyBytes, hash);
        return Convert.ToBase64String(hash);
    }

    public static string NormalizeAndSortQuery(string? queryString)
    {
        if (string.IsNullOrWhiteSpace(queryString))
        {
            return string.Empty;
        }

        var trimmed = queryString.StartsWith('?') ? queryString[1..] : queryString;
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        var pairs = trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(segment =>
            {
                var idx = segment.IndexOf('=');
                if (idx < 0)
                {
                    return (
                        Key: Uri.UnescapeDataString(segment.Replace('+', ' ')),
                        Value: string.Empty
                    );
                }

                var rawKey = segment[..idx];
                var rawVal = segment[(idx + 1)..];
                return (
                    Key: Uri.UnescapeDataString(rawKey.Replace('+', ' ')),
                    Value: Uri.UnescapeDataString(rawVal.Replace('+', ' '))
                );
            })
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .ThenBy(p => p.Value, StringComparer.Ordinal)
            .Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}");

        return string.Join('&', pairs);
    }
}
