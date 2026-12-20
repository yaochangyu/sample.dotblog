using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Lab.Creds.Admin.Services;
using Lab.Creds.Core.Caching;
using Lab.Creds.Core.Data;
using Lab.Creds.Core.Entities;
using Lab.Creds.Core.Security;
using Lab.Creds.Core.Signing;
using Microsoft.EntityFrameworkCore;
using NSec.Cryptography;

namespace Lab.Creds.Admin.Endpoints;

public static class AdminKeyEndpoints
{
    public sealed record IssueKeyRequest(
        string Algorithm,
        Guid[]? ScopeIds,
        string? PublicKeyPem = null,
        DateTimeOffset? ExpiresAt = null,
        string? Owner = null,
        string? Contact = null);

    public sealed record RotateKeyRequest(
        int GracePeriodSeconds = 86400,
        string? PublicKeyPem = null,
        Guid[]? ScopeIds = null,
        string? Owner = null,
        string? Contact = null);

    public sealed record RevokeKeyRequest(string? Reason);
    public sealed record UpdateKeyScopesRequest(Guid[] ScopeIds);
    public sealed record UpdateKeyMetadataRequest(string? Owner, string? Contact, Guid[]? ScopeIds = null);

    public static void MapAdminKeyEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup("/api/admin").RequireAuthorization();

        admin.MapGet("/systems/{systemId:guid}/keys", async (
            Guid systemId,
            CredsDbContext db,
            CancellationToken ct) =>
        {
            var keys = await db.ApiKeys
                .AsNoTracking()
                .Where(k => k.SystemId == systemId)
                .OrderByDescending(k => k.CreatedAt)
                .Select(k => new
                {
                    k.Id,
                    k.KeyId,
                    k.Algorithm,
                    k.SecretHint,
                    hasPublicKey = k.PublicKeyPem != null,
                    k.Status,
                    k.Owner,
                    k.Contact,
                    k.ExpiresAt,
                    k.ReplacedByKeyId,
                    k.RevokedAt,
                    k.RevokeReason,
                    k.CreatedAt,
                    scopes = k.ApiKeyScopes.Select(aks => new
                    {
                        aks.Scope.Id,
                        aks.Scope.Name,
                        aks.Scope.IsEnabled
                    })
                })
                .ToListAsync(ct);

            return Results.Ok(keys);
        });

        admin.MapPost("/systems/{systemId:guid}/keys", async (
            Guid systemId,
            IssueKeyRequest req,
            CredsDbContext db,
            ISecretProtector secretProtector,
            TimeProvider timeProvider,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var systemExists = await db.Systems.AnyAsync(s => s.Id == systemId, ct);
            if (!systemExists)
            {
                return Results.NotFound(new { error = "找不到指定系統。" });
            }

            if (!KeyAlgorithms.All.Contains(req.Algorithm))
            {
                return Results.BadRequest(new { error = $"不支援的演算法：{req.Algorithm}" });
            }

            var scopeIds = (req.ScopeIds ?? []).Distinct().ToArray();
            if (scopeIds.Length > 0)
            {
                var validCount = await db.Scopes.CountAsync(
                    s => s.SystemId == systemId && scopeIds.Contains(s.Id), ct);
                if (validCount != scopeIds.Length)
                {
                    return Results.BadRequest(new { error = "包含無效或不屬於該系統的 ScopeId。" });
                }
            }

            var now = timeProvider.GetUtcNow();
            var (apiKey, oneTimeSecret, oneTimePrivatePem, validationError) = CreateApiKeyEntity(
                systemId,
                req.Algorithm,
                req.PublicKeyPem,
                req.ExpiresAt,
                scopeIds,
                secretProtector,
                now,
                req.Owner,
                req.Contact);

            if (validationError is not null)
            {
                return Results.BadRequest(new { error = validationError });
            }

            db.ApiKeys.Add(apiKey!);
            AuditLogger.Add(db, timeProvider, "KeyIssued", "ApiKey", apiKey!.KeyId,
                user.Identity?.Name ?? "admin",
                new { apiKey.SystemId, apiKey.Algorithm, apiKey.Owner, apiKey.Contact, scopeCount = scopeIds.Length });

            await db.SaveChangesAsync(ct);

            return Results.Created($"/api/admin/keys/{apiKey.KeyId}", new
            {
                apiKey.Id,
                apiKey.KeyId,
                apiKey.Algorithm,
                apiKey.SecretHint,
                apiKey.Status,
                apiKey.Owner,
                apiKey.Contact,
                apiKey.ExpiresAt,
                apiKey.CreatedAt,
                secret = oneTimeSecret,
                privateKeyPem = oneTimePrivatePem
            });
        }).RequireAuthorization(AdminPolicies.AdminOnly);

        admin.MapPost("/keys/{keyId}/rotate", async (
            string keyId,
            RotateKeyRequest req,
            CredsDbContext db,
            ISecretProtector secretProtector,
            IApiKeyCache cache,
            TimeProvider timeProvider,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            if (req.GracePeriodSeconds < 0)
            {
                return Results.BadRequest(new { error = "gracePeriodSeconds 不可為負數。" });
            }

            var oldKey = await db.ApiKeys
                .Include(k => k.ApiKeyScopes)
                .FirstOrDefaultAsync(k => k.KeyId == keyId, ct);

            if (oldKey is null)
            {
                return Results.NotFound();
            }

            if (oldKey.Status == ApiKeyStatuses.Revoked)
            {
                return Results.Conflict(new { error = "已註銷的 Key 無法重發。" });
            }

            var now = timeProvider.GetUtcNow();
            var scopeIds = req.ScopeIds is not null
                ? req.ScopeIds.Distinct().ToArray()
                : oldKey.ApiKeyScopes.Select(s => s.ScopeId).ToArray();

            var (newKey, oneTimeSecret, oneTimePrivatePem, validationError) = CreateApiKeyEntity(
                oldKey.SystemId,
                oldKey.Algorithm,
                req.PublicKeyPem,
                null,
                scopeIds,
                secretProtector,
                now,
                req.Owner ?? oldKey.Owner,
                req.Contact ?? oldKey.Contact);

            if (validationError is not null)
            {
                return Results.BadRequest(new { error = validationError });
            }

            oldKey.ReplacedByKeyId = newKey!.KeyId;
            if (req.GracePeriodSeconds == 0)
            {
                oldKey.Status = ApiKeyStatuses.Revoked;
                oldKey.RevokedAt = now;
                oldKey.RevokeReason = "Rotated immediately";
            }
            else
            {
                oldKey.Status = ApiKeyStatuses.Rotating;
                oldKey.ExpiresAt = now.AddSeconds(req.GracePeriodSeconds);
            }

            db.ApiKeys.Add(newKey);
            AuditLogger.Add(db, timeProvider, "KeyRotated", "ApiKey", oldKey.KeyId,
                user.Identity?.Name ?? "admin",
                new
                {
                    oldKeyId = oldKey.KeyId,
                    newKeyId = newKey.KeyId,
                    req.GracePeriodSeconds,
                    oldKeyExpiresAt = oldKey.ExpiresAt
                });

            await db.SaveChangesAsync(ct);
            await cache.InvalidateAsync(oldKey.KeyId, ct);

            return Results.Ok(new
            {
                newKey.Id,
                newKey.KeyId,
                newKey.Algorithm,
                newKey.SecretHint,
                newKey.Status,
                newKey.Owner,
                newKey.Contact,
                newKey.CreatedAt,
                secret = oneTimeSecret,
                privateKeyPem = oneTimePrivatePem,
                replacedKeyId = oldKey.KeyId,
                replacedKeyStatus = oldKey.Status,
                replacedKeyExpiresAt = oldKey.ExpiresAt
            });
        }).RequireAuthorization(AdminPolicies.AdminOnly);

        admin.MapPost("/keys/{keyId}/revoke", async (
            string keyId,
            RevokeKeyRequest? req,
            CredsDbContext db,
            IApiKeyCache cache,
            TimeProvider timeProvider,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var apiKey = await db.ApiKeys.FirstOrDefaultAsync(k => k.KeyId == keyId, ct);
            if (apiKey is null)
            {
                return Results.NotFound();
            }

            if (apiKey.Status != ApiKeyStatuses.Revoked)
            {
                apiKey.Status = ApiKeyStatuses.Revoked;
                apiKey.RevokedAt = timeProvider.GetUtcNow();
                apiKey.RevokeReason = string.IsNullOrWhiteSpace(req?.Reason) ? "Revoked by admin" : req!.Reason.Trim();

                AuditLogger.Add(db, timeProvider, "KeyRevoked", "ApiKey", apiKey.KeyId,
                    user.Identity?.Name ?? "admin",
                    new { apiKey.RevokeReason });

                await db.SaveChangesAsync(ct);
            }

            await cache.InvalidateAsync(apiKey.KeyId, ct);

            return Results.Ok(new
            {
                apiKey.KeyId,
                apiKey.Status,
                apiKey.RevokedAt,
                apiKey.RevokeReason
            });
        }).RequireAuthorization(AdminPolicies.AdminOnly);

        admin.MapPost("/keys/{keyId}/activate", async (
            string keyId,
            CredsDbContext db,
            IApiKeyCache cache,
            ISecretProtector secretProtector,
            TimeProvider timeProvider,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var apiKey = await db.ApiKeys.FirstOrDefaultAsync(k => k.KeyId == keyId, ct);
            if (apiKey is null)
            {
                return Results.NotFound();
            }

            if (apiKey.Status != ApiKeyStatuses.Active)
            {
                var previousStatus = apiKey.Status;
                apiKey.Status = ApiKeyStatuses.Active;
                apiKey.RevokedAt = null;
                apiKey.RevokeReason = null;
                apiKey.ExpiresAt = null;
                apiKey.ReplacedByKeyId = null;

                AuditLogger.Add(db, timeProvider, "KeyActivated", "ApiKey", apiKey.KeyId,
                    user.Identity?.Name ?? "admin",
                    new { previousStatus });
            }

            string? secret = null;
            if (apiKey.Algorithm == KeyAlgorithms.HmacSha256 && apiKey.EncryptedSecret is not null)
            {
                secret = secretProtector.Unprotect(apiKey.EncryptedSecret);
                AuditLogger.Add(db, timeProvider, "KeySecretRevealed", "ApiKey", apiKey.KeyId,
                    user.Identity?.Name ?? "admin",
                    new { reason = "activate", apiKey.Algorithm });
            }

            await db.SaveChangesAsync(ct);
            await cache.InvalidateAsync(apiKey.KeyId, ct);

            return Results.Ok(new
            {
                apiKey.KeyId,
                apiKey.Algorithm,
                apiKey.Status,
                secret,
                publicKeyPem = apiKey.PublicKeyPem
            });
        }).RequireAuthorization(AdminPolicies.AdminOnly);

        admin.MapPatch("/keys/{keyId}", async (
            string keyId,
            UpdateKeyMetadataRequest req,
            CredsDbContext db,
            IApiKeyCache cache,
            TimeProvider timeProvider,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var apiKey = await db.ApiKeys
                .Include(k => k.ApiKeyScopes)
                .FirstOrDefaultAsync(k => k.KeyId == keyId, ct);
            if (apiKey is null)
            {
                return Results.NotFound();
            }

            apiKey.Owner = string.IsNullOrWhiteSpace(req.Owner) ? null : req.Owner.Trim();
            apiKey.Contact = string.IsNullOrWhiteSpace(req.Contact) ? null : req.Contact.Trim();

            var scopesChanged = false;
            if (req.ScopeIds is not null)
            {
                var scopeIds = req.ScopeIds.Distinct().ToArray();
                if (scopeIds.Length > 0)
                {
                    var validCount = await db.Scopes.CountAsync(
                        s => s.SystemId == apiKey.SystemId && scopeIds.Contains(s.Id), ct);
                    if (validCount != scopeIds.Length)
                    {
                        return Results.BadRequest(new { error = "包含無效或不屬於該系統的 ScopeId。" });
                    }
                }

                var now = timeProvider.GetUtcNow();
                db.ApiKeyScopes.RemoveRange(apiKey.ApiKeyScopes);
                foreach (var sid in scopeIds)
                {
                    db.ApiKeyScopes.Add(new ApiKeyScope
                    {
                        ApiKeyId = apiKey.Id,
                        ScopeId = sid,
                        GrantedAt = now
                    });
                }
                scopesChanged = true;
            }

            AuditLogger.Add(db, timeProvider, "KeyMetadataUpdated", "ApiKey", apiKey.KeyId,
                user.Identity?.Name ?? "admin",
                new
                {
                    apiKey.Owner,
                    apiKey.Contact,
                    scopeCount = req.ScopeIds?.Distinct().Count()
                });

            await db.SaveChangesAsync(ct);
            if (scopesChanged)
            {
                await cache.InvalidateAsync(apiKey.KeyId, ct);
            }

            return Results.Ok(new
            {
                apiKey.Id,
                apiKey.KeyId,
                apiKey.Owner,
                apiKey.Contact
            });
        }).RequireAuthorization(AdminPolicies.AdminOnly);

        admin.MapDelete("/keys/{keyId}", async (
            string keyId,
            CredsDbContext db,
            IApiKeyCache cache,
            TimeProvider timeProvider,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var apiKey = await db.ApiKeys.FirstOrDefaultAsync(k => k.KeyId == keyId, ct);
            if (apiKey is null)
            {
                return Results.NotFound();
            }

            db.ApiKeys.Remove(apiKey);
            AuditLogger.Add(db, timeProvider, "KeyDeleted", "ApiKey", apiKey.KeyId,
                user.Identity?.Name ?? "admin",
                new { apiKey.SystemId, apiKey.Algorithm, previousStatus = apiKey.Status });

            await db.SaveChangesAsync(ct);
            await cache.InvalidateAsync(apiKey.KeyId, ct);

            return Results.NoContent();
        }).RequireAuthorization(AdminPolicies.AdminOnly);

        admin.MapPut("/keys/{keyId}/scopes", async (
            string keyId,
            UpdateKeyScopesRequest req,
            CredsDbContext db,
            IApiKeyCache cache,
            TimeProvider timeProvider,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var apiKey = await db.ApiKeys
                .Include(k => k.ApiKeyScopes)
                .FirstOrDefaultAsync(k => k.KeyId == keyId, ct);

            if (apiKey is null)
            {
                return Results.NotFound();
            }

            var scopeIds = (req.ScopeIds ?? []).Distinct().ToArray();
            var scopes = await db.Scopes
                .Where(s => s.SystemId == apiKey.SystemId && scopeIds.Contains(s.Id))
                .ToListAsync(ct);

            if (scopes.Count != scopeIds.Length)
            {
                return Results.BadRequest(new { error = "包含無效或不屬於該系統的 ScopeId。" });
            }

            var now = timeProvider.GetUtcNow();
            db.ApiKeyScopes.RemoveRange(apiKey.ApiKeyScopes);
            foreach (var scopeId in scopeIds)
            {
                db.ApiKeyScopes.Add(new ApiKeyScope
                {
                    ApiKeyId = apiKey.Id,
                    ScopeId = scopeId,
                    GrantedAt = now
                });
            }

            AuditLogger.Add(db, timeProvider, "KeyScopesUpdated", "ApiKey", apiKey.KeyId,
                user.Identity?.Name ?? "admin",
                new { scopes = scopes.Select(s => s.Name).ToArray() });

            await db.SaveChangesAsync(ct);
            await cache.InvalidateAsync(apiKey.KeyId, ct);

            return Results.Ok(new
            {
                apiKey.KeyId,
                scopes = scopes.Select(s => new { s.Id, s.Name, s.IsEnabled })
            });
        }).RequireAuthorization(AdminPolicies.AdminOnly);

        admin.MapGet("/audit-logs", async (
            CredsDbContext db,
            string? action,
            string? targetId,
            string? cursor,
            string direction = "next",
            int pageSize = 20,
            CancellationToken ct = default) =>
        {
            pageSize = Math.Clamp(pageSize, 1, 100);
            var dir = direction.Trim().ToLowerInvariant();
            if (dir is not ("next" or "prev"))
            {
                return Results.BadRequest(new { error = "direction 僅支援 next 或 prev。" });
            }

            var hasCursor = !string.IsNullOrWhiteSpace(cursor);
            DateTimeOffset cursorTime = default;
            Guid cursorId = default;
            if (hasCursor && !TryDecodeAuditCursor(cursor!, out cursorTime, out cursorId))
            {
                return Results.BadRequest(new { error = "無效的分頁游標 cursor。" });
            }

            var baseQuery = db.AuditLogs.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(action))
            {
                baseQuery = baseQuery.Where(a => a.Action == action);
            }
            if (!string.IsNullOrWhiteSpace(targetId))
            {
                baseQuery = baseQuery.Where(a => a.TargetId == targetId);
            }

            var isPrev = hasCursor && dir == "prev";
            var query = hasCursor
                ? ApplyCursor(baseQuery, cursorTime, cursorId, newer: isPrev)
                : baseQuery;

            var ordered = isPrev
                ? query.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
                : query.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id);

            var fetched = await ordered
                .Take(pageSize + 1)
                .Select(a => new AuditLogDto(
                    a.Id, a.Action, a.TargetType, a.TargetId, a.Actor, a.DetailJson, a.CreatedAt))
                .ToListAsync(ct);

            var hasMoreInDirection = fetched.Count > pageSize;
            var items = hasMoreInDirection ? fetched.Take(pageSize).ToList() : fetched;
            if (isPrev)
            {
                items.Reverse();
            }

            var hasPrev = isPrev
                ? hasMoreInDirection
                : hasCursor && items.Count > 0 && await ApplyCursor(baseQuery, items[0].CreatedAt, items[0].Id, newer: true).AnyAsync(ct);

            var hasNext = isPrev
                ? items.Count > 0 && await ApplyCursor(baseQuery, items[^1].CreatedAt, items[^1].Id, newer: false).AnyAsync(ct)
                : hasMoreInDirection;

            return Results.Ok(new
            {
                items,
                pageSize,
                hasPrev,
                prevCursor = hasPrev && items.Count > 0 ? EncodeAuditCursor(items[0].CreatedAt, items[0].Id) : null,
                hasNext,
                nextCursor = hasNext && items.Count > 0 ? EncodeAuditCursor(items[^1].CreatedAt, items[^1].Id) : null
            });
        });
    }

    private static IQueryable<AuditLog> ApplyCursor(
        IQueryable<AuditLog> query,
        DateTimeOffset cursorTime,
        Guid cursorId,
        bool newer) =>
        newer
            ? query.Where(a => a.CreatedAt > cursorTime || (a.CreatedAt == cursorTime && a.Id.CompareTo(cursorId) > 0))
            : query.Where(a => a.CreatedAt < cursorTime || (a.CreatedAt == cursorTime && a.Id.CompareTo(cursorId) < 0));

    private sealed record AuditLogDto(
        Guid Id,
        string Action,
        string TargetType,
        string TargetId,
        string Actor,
        string DetailJson,
        DateTimeOffset CreatedAt);

    private static (ApiKey? Entity, string? Secret, string? PrivatePem, string? Error) CreateApiKeyEntity(
        Guid systemId,
        string algorithm,
        string? suppliedPublicKeyPem,
        DateTimeOffset? expiresAt,
        Guid[] scopeIds,
        ISecretProtector secretProtector,
        DateTimeOffset now,
        string? owner = null,
        string? contact = null)
    {
        var keyId = $"ak_live_{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}";
        string? encryptedSecret = null;
        string? secretHint = null;
        string? publicKeyPem = null;
        string? oneTimeSecret = null;
        string? oneTimePrivatePem = null;

        if (algorithm == KeyAlgorithms.HmacSha256)
        {
            oneTimeSecret = $"sk_live_{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}";
            encryptedSecret = secretProtector.Protect(oneTimeSecret);
            secretHint = $"****{oneTimeSecret[^4..]}";
        }
        else
        {
            if (string.IsNullOrWhiteSpace(suppliedPublicKeyPem))
            {
                var pair = AsymmetricKeyGenerator.Generate(algorithm);
                publicKeyPem = pair.PublicKeyPem;
                oneTimePrivatePem = pair.PrivateKeyPem;
            }
            else
            {
                if (!ValidatePublicKeyPem(algorithm, suppliedPublicKeyPem))
                {
                    return (null, null, null, $"提供的 {algorithm} 公鑰 PEM 格式無效。");
                }
                publicKeyPem = suppliedPublicKeyPem.Trim();
            }
        }

        var apiKey = new ApiKey
        {
            Id = Guid.NewGuid(),
            SystemId = systemId,
            KeyId = keyId,
            Algorithm = algorithm,
            EncryptedSecret = encryptedSecret,
            SecretHint = secretHint,
            PublicKeyPem = publicKeyPem,
            Status = ApiKeyStatuses.Active,
            Owner = string.IsNullOrWhiteSpace(owner) ? null : owner.Trim(),
            Contact = string.IsNullOrWhiteSpace(contact) ? null : contact.Trim(),
            ExpiresAt = expiresAt,
            CreatedAt = now,
            ApiKeyScopes = scopeIds.Select(sid => new ApiKeyScope
            {
                ScopeId = sid,
                GrantedAt = now
            }).ToList()
        };

        return (apiKey, oneTimeSecret, oneTimePrivatePem, null);
    }

    private static string EncodeAuditCursor(DateTimeOffset createdAt, Guid id)
    {
        var raw = $"{createdAt.UtcTicks}:{id:N}";
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(raw))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static bool TryDecodeAuditCursor(string cursor, out DateTimeOffset createdAt, out Guid id)
    {
        createdAt = default;
        id = default;
        try
        {
            var base64 = cursor.Replace('-', '+').Replace('_', '/');
            var padded = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
            var raw = Encoding.UTF8.GetString(Convert.FromBase64String(padded));
            var parts = raw.Split(':', 2);
            if (parts.Length != 2 || !long.TryParse(parts[0], out var ticks) || !Guid.TryParse(parts[1], out id))
            {
                return false;
            }

            createdAt = new DateTimeOffset(ticks, TimeSpan.Zero);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool ValidatePublicKeyPem(string algorithm, string pem)
    {
        try
        {
            if (algorithm == KeyAlgorithms.EcdsaP256)
            {
                using var ecdsa = ECDsa.Create();
                ecdsa.ImportFromPem(pem);
                return ecdsa.KeySize == 256;
            }

            if (algorithm == KeyAlgorithms.Ed25519)
            {
                var bytes = Encoding.ASCII.GetBytes(pem.Trim());
                return PublicKey.TryImport(SignatureAlgorithm.Ed25519, bytes, KeyBlobFormat.PkixPublicKeyText, out _);
            }

            return false;
        }
        catch
        {
            return false;
        }
    }
}
