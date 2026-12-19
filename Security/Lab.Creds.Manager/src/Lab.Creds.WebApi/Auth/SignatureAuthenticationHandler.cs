using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Lab.Creds.Core.Caching;
using Lab.Creds.Core.Data;
using Lab.Creds.Core.Entities;
using Lab.Creds.Core.Security;
using Lab.Creds.Core.Signing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Lab.Creds.WebApi.Auth;

public sealed class SignatureAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IApiKeyCache apiKeyCache,
    IReplayProtector replayProtector,
    ISignatureVerifier signatureVerifier,
    CredsDbContext db,
    TimeProvider timeProvider)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Signature";
    private const string FailureCodeItemKey = "__SignatureAuthErrorCode";
    private const string FailureDetailItemKey = "__SignatureAuthErrorDetail";
    private const string ValidKeyIdItemKey = "__SignatureValidKeyId";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!TryGetRequiredHeaders(out var keyId, out var timestamp, out var nonce, out var signature))
        {
            return Fail("missing_headers", "缺少必要的簽章驗證 Header。");
        }

        var apiKey = await apiKeyCache.GetAsync(keyId, Context.RequestAborted);
        if (apiKey is null)
        {
            return Fail("invalid_key", "無效的 X-Key-Id。");
        }

        Context.Items[ValidKeyIdItemKey] = apiKey.KeyId;

        if (!apiKey.SystemIsEnabled)
        {
            return Fail("system_disabled", "所屬系統已停用。");
        }

        if (apiKey.Status == ApiKeyStatuses.Revoked)
        {
            return Fail("key_revoked", "API Key 已被註銷。");
        }

        var now = timeProvider.GetUtcNow();
        if (apiKey.ExpiresAt.HasValue && apiKey.ExpiresAt.Value <= now)
        {
            return Fail("key_expired", "API Key 已過期。");
        }

        var replayResult = await replayProtector.ValidateAndConsumeAsync(
            keyId, timestamp, nonce, Context.RequestAborted);
        if (!replayResult.IsValid)
        {
            return Fail(replayResult.ErrorCode ?? "replay_detected", replayResult.Reason ?? "防重放檢查失敗。");
        }

        Request.EnableBuffering();
        byte[] bodyBytes;
        using (var ms = new MemoryStream())
        {
            await Request.Body.CopyToAsync(ms, Context.RequestAborted);
            bodyBytes = ms.ToArray();
        }
        Request.Body.Position = 0;

        var canonical = CanonicalRequestBuilder.Build(
            Request.Method,
            Request.Path.Value ?? "/",
            Request.QueryString.Value,
            timestamp,
            nonce,
            bodyBytes);

        if (!signatureVerifier.Verify(apiKey.Algorithm, apiKey.EncryptedSecret, apiKey.PublicKeyPem, canonical, signature))
        {
            return Fail("invalid_signature", "請求簽章驗證失敗。");
        }

        var claims = new List<Claim>
        {
            new("system_id", apiKey.SystemId.ToString()),
            new("key_id", apiKey.KeyId)
        };
        foreach (var scope in apiKey.EnabledScopes)
        {
            claims.Add(new Claim("scope", scope));
        }

        var identity = new ClaimsIdentity(claims, SchemeName);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
        return AuthenticateResult.Success(ticket);
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.ContentType = "application/problem+json";

        var errorCode = Context.Items[FailureCodeItemKey] as string ?? "unauthorized";
        var detail = Context.Items[FailureDetailItemKey] as string ?? "未授權的請求。";

        await TryWriteFailureAuditAsync("AuthFailed", errorCode, detail);

        await Response.WriteAsJsonAsync(new
        {
            status = 401,
            title = "Unauthorized",
            errorCode,
            detail
        });
    }

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        Response.ContentType = "application/problem+json";

        const string errorCode = "insufficient_scope";
        const string detail = "該 API Key 缺乏此端點所需的 Scope 權限。";

        await TryWriteFailureAuditAsync("ScopeDenied", errorCode, detail);

        await Response.WriteAsJsonAsync(new
        {
            status = 403,
            title = "Forbidden",
            errorCode,
            detail
        });
    }

    private async Task TryWriteFailureAuditAsync(string action, string errorCode, string detail)
    {
        if (Context.Items[ValidKeyIdItemKey] is not string validKeyId)
        {
            return;
        }

        try
        {
            db.AuditLogs.Add(new AuditLog
            {
                Id = Guid.NewGuid(),
                Action = action,
                TargetType = "ApiKey",
                TargetId = validKeyId,
                Actor = validKeyId,
                DetailJson = JsonSerializer.Serialize(new
                {
                    errorCode,
                    method = Request.Method,
                    path = Request.Path.Value ?? "/",
                    detail
                }),
                CreatedAt = timeProvider.GetUtcNow()
            });
            await db.SaveChangesAsync(Context.RequestAborted);
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "寫入授權失敗稽核紀錄時發生錯誤（KeyId: {KeyId}）。", validKeyId);
        }
    }

    private AuthenticateResult Fail(string errorCode, string detail)
    {
        Context.Items[FailureCodeItemKey] = errorCode;
        Context.Items[FailureDetailItemKey] = detail;
        return AuthenticateResult.Fail(detail);
    }

    private bool TryGetRequiredHeaders(
        out string keyId,
        out string timestamp,
        out string nonce,
        out string signature)
    {
        keyId = Request.Headers["X-Key-Id"].ToString();
        timestamp = Request.Headers["X-Timestamp"].ToString();
        nonce = Request.Headers["X-Nonce"].ToString();
        signature = Request.Headers["X-Signature"].ToString();

        return !string.IsNullOrWhiteSpace(keyId)
            && !string.IsNullOrWhiteSpace(timestamp)
            && !string.IsNullOrWhiteSpace(nonce)
            && !string.IsNullOrWhiteSpace(signature);
    }
}
