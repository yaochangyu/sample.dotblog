using System.Security.Claims;
using Lab.Creds.Admin.Services;
using Lab.Creds.Core;
using Lab.Creds.Core.Caching;
using Lab.Creds.Core.Data;
using Lab.Creds.Core.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lab.Creds.Admin.Endpoints;

public static class AdminCatalogEndpoints
{
    public sealed record LoginRequest(string Username, string Password);
    public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
    public sealed record CreateSystemRequest(string Code, string Name, string? Description);
    public sealed record UpdateSystemRequest(string? Code, string? Name, string? Description, bool? IsEnabled);
    public sealed record CreateScopeRequest(Guid SystemId, string Name, string? Description);
    public sealed record UpdateScopeRequest(string? Name, string? Description, bool? IsEnabled);

    public static void MapAdminCatalogEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/admin/auth");

        auth.MapPost("/login", async (
            LoginRequest req,
            CredsDbContext db,
            IPasswordHasher<AdminUser> passwordHasher,
            TimeProvider timeProvider,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var username = req.Username?.Trim() ?? string.Empty;
            var password = req.Password ?? string.Empty;
            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                AuditLogger.Add(db, timeProvider, "LoginFailed", "Account", username,
                    string.IsNullOrEmpty(username) ? "anonymous" : username,
                    new { reason = "missing_credentials" });
                await db.SaveChangesAsync(ct);
                return Results.Unauthorized();
            }

            var account = await db.AdminUsers.FirstOrDefaultAsync(u => u.Username == username, ct);
            if (account is null || !account.IsEnabled)
            {
                AuditLogger.Add(db, timeProvider, "LoginFailed", "Account", username,
                    username,
                    new { reason = account is null ? "unknown_user" : "account_disabled" });
                await db.SaveChangesAsync(ct);
                return Results.Unauthorized();
            }

            var verifyResult = passwordHasher.VerifyHashedPassword(account, account.PasswordHash, password);
            if (verifyResult == PasswordVerificationResult.Failed)
            {
                AuditLogger.Add(db, timeProvider, "LoginFailed", "Account", account.Username,
                    account.Username,
                    new { reason = "invalid_password" });
                await db.SaveChangesAsync(ct);
                return Results.Unauthorized();
            }

            if (verifyResult == PasswordVerificationResult.SuccessRehashNeeded)
            {
                account.PasswordHash = passwordHasher.HashPassword(account, password);
                account.UpdatedAt = timeProvider.GetUtcNow();
                await db.SaveChangesAsync(ct);
            }

            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, account.Id.ToString()),
                new Claim(ClaimTypes.Name, account.Username),
                new Claim(ClaimTypes.Role, account.Role),
                new Claim(AdminClaims.SecurityStamp, account.SecurityStamp)
            };
            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            await httpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity));

            var now = timeProvider.GetUtcNow();
            var expired = PasswordPolicy.IsExpired(account.PasswordChangedAt, now);
            return Results.Ok(new
            {
                id = account.Id,
                username = account.Username,
                displayName = account.DisplayName,
                role = account.Role,
                mustChangePassword = account.MustChangePassword,
                passwordExpiresAt = PasswordPolicy.GetExpiresAt(account.PasswordChangedAt),
                daysUntilPasswordExpiry = PasswordPolicy.DaysUntilExpiry(account.PasswordChangedAt, now),
                passwordExpiryWarning = !account.MustChangePassword && PasswordPolicy.IsInWarningWindow(account.PasswordChangedAt, now),
                passwordExpired = expired,
                passwordChangeRequired = account.MustChangePassword || expired
            });
        });

        auth.MapPost("/logout", async (HttpContext httpContext) =>
        {
            await httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Ok();
        });

        auth.MapPost("/change-password", async (
            ChangePasswordRequest req,
            ClaimsPrincipal user,
            CredsDbContext db,
            IPasswordHasher<AdminUser> passwordHasher,
            TimeProvider timeProvider,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (string.IsNullOrEmpty(req.CurrentPassword) || string.IsNullOrEmpty(req.NewPassword))
            {
                return Results.BadRequest(new { error = "舊密碼與新密碼為必填。" });
            }

            if (req.NewPassword.Length < 8)
            {
                return Results.BadRequest(new { error = "新密碼長度至少需 8 個字元。" });
            }

            if (string.Equals(req.CurrentPassword, req.NewPassword, StringComparison.Ordinal))
            {
                return Results.BadRequest(new { error = "新密碼不可與舊密碼相同。" });
            }

            var username = user.Identity?.Name ?? string.Empty;
            var account = await db.AdminUsers.FirstOrDefaultAsync(u => u.Username == username, ct);
            if (account is null || !account.IsEnabled)
            {
                return Results.Unauthorized();
            }

            var verify = passwordHasher.VerifyHashedPassword(account, account.PasswordHash, req.CurrentPassword);
            if (verify == PasswordVerificationResult.Failed)
            {
                return Results.BadRequest(new { error = "目前密碼不正確。" });
            }

            var now = timeProvider.GetUtcNow();
            account.PasswordHash = passwordHasher.HashPassword(account, req.NewPassword);
            account.MustChangePassword = false;
            account.SecurityStamp = Guid.NewGuid().ToString("N");
            account.PasswordChangedAt = now;
            account.UpdatedAt = now;

            AuditLogger.Add(db, timeProvider, "AccountPasswordChanged", "Account", account.Id.ToString(),
                account.Username, new { account.Username });

            await db.SaveChangesAsync(ct);

            var newClaims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, account.Id.ToString()),
                new Claim(ClaimTypes.Name, account.Username),
                new Claim(ClaimTypes.Role, account.Role),
                new Claim(AdminClaims.SecurityStamp, account.SecurityStamp)
            };
            var newIdentity = new ClaimsIdentity(newClaims, CookieAuthenticationDefaults.AuthenticationScheme);
            await httpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(newIdentity));

            return Results.Ok(new
            {
                message = "密碼已更新。",
                mustChangePassword = false,
                passwordExpiresAt = PasswordPolicy.GetExpiresAt(account.PasswordChangedAt),
                daysUntilPasswordExpiry = PasswordPolicy.DaysUntilExpiry(account.PasswordChangedAt, now),
                passwordExpiryWarning = false,
                passwordExpired = false,
                passwordChangeRequired = false
            });
        }).RequireAuthorization();

        auth.MapGet("/me", async (ClaimsPrincipal user, CredsDbContext db, TimeProvider timeProvider, CancellationToken ct) =>
        {
            var username = user.Identity?.Name ?? string.Empty;
            var account = await db.AdminUsers.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Username == username, ct);
            if (account is null || !account.IsEnabled)
            {
                return Results.Unauthorized();
            }

            var now = timeProvider.GetUtcNow();
            var expired = PasswordPolicy.IsExpired(account.PasswordChangedAt, now);
            return Results.Ok(new
            {
                id = account.Id,
                username = account.Username,
                displayName = account.DisplayName,
                role = account.Role,
                mustChangePassword = account.MustChangePassword,
                passwordExpiresAt = PasswordPolicy.GetExpiresAt(account.PasswordChangedAt),
                daysUntilPasswordExpiry = PasswordPolicy.DaysUntilExpiry(account.PasswordChangedAt, now),
                passwordExpiryWarning = !account.MustChangePassword && PasswordPolicy.IsInWarningWindow(account.PasswordChangedAt, now),
                passwordExpired = expired,
                passwordChangeRequired = account.MustChangePassword || expired
            });
        }).RequireAuthorization();

        var admin = app.MapGroup("/api/admin").RequireAuthorization();

        admin.MapGet("/systems", async (CredsDbContext db, CancellationToken ct) =>
        {
            var items = await db.Systems
                .AsNoTracking()
                .OrderByDescending(s => s.CreatedAt)
                .Select(s => new
                {
                    s.Id,
                    s.Code,
                    s.Name,
                    s.Description,
                    s.IsEnabled,
                    s.CreatedAt,
                    s.UpdatedAt,
                    keyCount = s.ApiKeys.Count
                })
                .ToListAsync(ct);

            return Results.Ok(items);
        });

        admin.MapPost("/systems", async (
            CreateSystemRequest req,
            CredsDbContext db,
            TimeProvider timeProvider,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Code) || string.IsNullOrWhiteSpace(req.Name))
            {
                return Results.BadRequest(new { error = "code 與 name 為必填。" });
            }

            var exists = await db.Systems.AnyAsync(s => s.Code == req.Code, ct);
            if (exists)
            {
                return Results.Conflict(new { error = $"系統代碼 '{req.Code}' 已存在。" });
            }

            var now = timeProvider.GetUtcNow();
            var system = new SystemClient
            {
                Id = Guid.NewGuid(),
                Code = req.Code.Trim(),
                Name = req.Name.Trim(),
                Description = req.Description?.Trim() ?? string.Empty,
                IsEnabled = true,
                CreatedAt = now,
                UpdatedAt = now
            };

            db.Systems.Add(system);
            AuditLogger.Add(db, timeProvider, "SystemCreated", "System", system.Id.ToString(),
                user.Identity?.Name ?? "admin", new { system.Code, system.Name });

            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/admin/systems/{system.Id}", new
            {
                system.Id,
                system.Code,
                system.Name,
                system.Description,
                system.IsEnabled,
                system.CreatedAt,
                system.UpdatedAt
            });
        }).RequireAuthorization(AdminPolicies.AdminOnly);

        admin.MapPatch("/systems/{systemId:guid}", async (
            Guid systemId,
            UpdateSystemRequest req,
            CredsDbContext db,
            IApiKeyCache cache,
            TimeProvider timeProvider,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var system = await db.Systems.FirstOrDefaultAsync(s => s.Id == systemId, ct);
            if (system is null)
            {
                return Results.NotFound();
            }

            if (req.Code is not null)
            {
                var trimmedCode = req.Code.Trim();
                if (string.IsNullOrWhiteSpace(trimmedCode))
                {
                    return Results.BadRequest(new { error = "系統代碼不可為空。" });
                }

                if (!string.Equals(trimmedCode, system.Code, StringComparison.Ordinal))
                {
                    var codeExists = await db.Systems.AnyAsync(
                        s => s.Code == trimmedCode && s.Id != systemId, ct);
                    if (codeExists)
                    {
                        return Results.Conflict(new { error = $"系統代碼 '{trimmedCode}' 已存在。" });
                    }
                    system.Code = trimmedCode;
                }
            }

            if (req.Name is not null) system.Name = req.Name.Trim();
            if (req.Description is not null) system.Description = req.Description.Trim();
            var enabledChanged = req.IsEnabled.HasValue && req.IsEnabled.Value != system.IsEnabled;
            if (req.IsEnabled.HasValue) system.IsEnabled = req.IsEnabled.Value;
            system.UpdatedAt = timeProvider.GetUtcNow();

            AuditLogger.Add(db, timeProvider, "SystemUpdated", "System", system.Id.ToString(),
                user.Identity?.Name ?? "admin", new { system.Code, system.IsEnabled, system.Name });

            await db.SaveChangesAsync(ct);

            if (enabledChanged)
            {
                var keyIds = await db.ApiKeys
                    .Where(k => k.SystemId == systemId)
                    .Select(k => k.KeyId)
                    .ToListAsync(ct);
                await cache.InvalidateManyAsync(keyIds, ct);
            }

            return Results.Ok(new
            {
                system.Id,
                system.Code,
                system.Name,
                system.Description,
                system.IsEnabled,
                system.UpdatedAt
            });
        }).RequireAuthorization(AdminPolicies.AdminOnly);

        admin.MapDelete("/systems/{systemId:guid}", async (
            Guid systemId,
            CredsDbContext db,
            IApiKeyCache cache,
            TimeProvider timeProvider,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var system = await db.Systems.FirstOrDefaultAsync(s => s.Id == systemId, ct);
            if (system is null)
            {
                return Results.NotFound();
            }

            var keyIds = await db.ApiKeys
                .Where(k => k.SystemId == systemId)
                .Select(k => k.KeyId)
                .ToListAsync(ct);

            db.Systems.Remove(system);
            AuditLogger.Add(db, timeProvider, "SystemDeleted", "System", system.Id.ToString(),
                user.Identity?.Name ?? "admin",
                new { system.Code, system.Name, deletedKeyCount = keyIds.Count });

            await db.SaveChangesAsync(ct);
            await cache.InvalidateManyAsync(keyIds, ct);

            return Results.NoContent();
        }).RequireAuthorization(AdminPolicies.AdminOnly);

        admin.MapGet("/scopes", async (Guid? systemId, CredsDbContext db, CancellationToken ct) =>
        {
            var query = db.Scopes.AsNoTracking();
            if (systemId.HasValue)
            {
                query = query.Where(s => s.SystemId == systemId.Value);
            }

            var scopes = await query
                .OrderBy(s => s.System.Name)
                .ThenBy(s => s.Name)
                .Select(s => new
                {
                    s.Id,
                    s.SystemId,
                    systemCode = s.System.Code,
                    systemName = s.System.Name,
                    s.Name,
                    s.Description,
                    s.IsEnabled,
                    s.CreatedAt
                })
                .ToListAsync(ct);
            return Results.Ok(scopes);
        });

        admin.MapPost("/scopes", async (
            CreateScopeRequest req,
            CredsDbContext db,
            TimeProvider timeProvider,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            if (req.SystemId == Guid.Empty || string.IsNullOrWhiteSpace(req.Name))
            {
                return Results.BadRequest(new { error = "systemId 與 Scope name 為必填。" });
            }

            var system = await db.Systems.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == req.SystemId, ct);
            if (system is null)
            {
                return Results.NotFound(new { error = "找不到指定系統。" });
            }

            var name = req.Name.Trim();
            if (await db.Scopes.AnyAsync(s => s.SystemId == req.SystemId && s.Name == name, ct))
            {
                return Results.Conflict(new { error = $"系統 '{system.Name}' 底下已存在 Scope '{name}'。" });
            }

            var scope = new Scope
            {
                Id = Guid.NewGuid(),
                SystemId = req.SystemId,
                Name = name,
                Description = req.Description?.Trim() ?? string.Empty,
                IsEnabled = true,
                CreatedAt = timeProvider.GetUtcNow()
            };

            db.Scopes.Add(scope);
            AuditLogger.Add(db, timeProvider, "ScopeCreated", "Scope", scope.Id.ToString(),
                user.Identity?.Name ?? "admin", new { scope.SystemId, scope.Name });

            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/admin/scopes/{scope.Id}", new
            {
                scope.Id,
                scope.SystemId,
                systemCode = system.Code,
                systemName = system.Name,
                scope.Name,
                scope.Description,
                scope.IsEnabled,
                scope.CreatedAt
            });
        }).RequireAuthorization(AdminPolicies.AdminOnly);

        admin.MapPatch("/scopes/{scopeId:guid}", async (
            Guid scopeId,
            UpdateScopeRequest req,
            CredsDbContext db,
            IApiKeyCache cache,
            TimeProvider timeProvider,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var scope = await db.Scopes.FirstOrDefaultAsync(s => s.Id == scopeId, ct);
            if (scope is null)
            {
                return Results.NotFound();
            }

            var nameChanged = false;
            if (!string.IsNullOrWhiteSpace(req.Name))
            {
                var trimmedName = req.Name.Trim();
                if (!string.Equals(trimmedName, scope.Name, StringComparison.Ordinal))
                {
                    var dup = await db.Scopes.AnyAsync(
                        s => s.SystemId == scope.SystemId && s.Name == trimmedName && s.Id != scopeId, ct);
                    if (dup)
                    {
                        return Results.Conflict(new { error = $"系統底下已存在 Scope '{trimmedName}'。" });
                    }
                    scope.Name = trimmedName;
                    nameChanged = true;
                }
            }

            if (req.Description is not null) scope.Description = req.Description.Trim();
            var enabledChanged = req.IsEnabled.HasValue && req.IsEnabled.Value != scope.IsEnabled;
            if (req.IsEnabled.HasValue) scope.IsEnabled = req.IsEnabled.Value;

            AuditLogger.Add(db, timeProvider, "ScopeUpdated", "Scope", scope.Id.ToString(),
                user.Identity?.Name ?? "admin", new { scope.Name, scope.IsEnabled });

            await db.SaveChangesAsync(ct);

            if (enabledChanged || nameChanged)
            {
                var keyIds = await db.ApiKeyScopes
                    .Where(aks => aks.ScopeId == scopeId)
                    .Select(aks => aks.ApiKey.KeyId)
                    .ToListAsync(ct);
                await cache.InvalidateManyAsync(keyIds, ct);
            }

            return Results.Ok(new { scope.Id, scope.Name, scope.Description, scope.IsEnabled });
        }).RequireAuthorization(AdminPolicies.AdminOnly);

        admin.MapDelete("/scopes/{scopeId:guid}", async (
            Guid scopeId,
            CredsDbContext db,
            IApiKeyCache cache,
            TimeProvider timeProvider,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var scope = await db.Scopes.FirstOrDefaultAsync(s => s.Id == scopeId, ct);
            if (scope is null)
            {
                return Results.NotFound();
            }

            var keyIds = await db.ApiKeyScopes
                .Where(aks => aks.ScopeId == scopeId)
                .Select(aks => aks.ApiKey.KeyId)
                .ToListAsync(ct);

            db.Scopes.Remove(scope);
            AuditLogger.Add(db, timeProvider, "ScopeDeleted", "Scope", scope.Id.ToString(),
                user.Identity?.Name ?? "admin", new { scope.SystemId, scope.Name });

            await db.SaveChangesAsync(ct);
            await cache.InvalidateManyAsync(keyIds, ct);

            return Results.NoContent();
        }).RequireAuthorization(AdminPolicies.AdminOnly);
    }
}
