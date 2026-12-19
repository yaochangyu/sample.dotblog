using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Lab.Creds.Admin.Endpoints;
using Lab.Creds.Admin.Services;
using Lab.Creds.Core;
using Lab.Creds.Core.Caching;
using Lab.Creds.Core.Data;
using Lab.Creds.Core.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace Lab.Creds.Admin.Endpoints;

public static class AdminCatalogEndpoints
{
    public sealed record LoginRequest(string Username, string Password);
    public sealed record CreateSystemRequest(string Code, string Name, string? Description);
    public sealed record UpdateSystemRequest(string? Code, string? Name, string? Description, bool? IsEnabled);
    public sealed record CreateScopeRequest(Guid SystemId, string Name, string? Description);
    public sealed record UpdateScopeRequest(string? Name, string? Description, bool? IsEnabled);

    public static void MapAdminCatalogEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/admin/auth");

        auth.MapPost("/login", async (
            LoginRequest req,
            IConfiguration config,
            HttpContext httpContext) =>
        {
            var expectedUser = config["AdminAuth:Username"] ?? string.Empty;
            var expectedPass = config["AdminAuth:Password"] ?? string.Empty;

            var userOk = CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(req.Username ?? string.Empty),
                Encoding.UTF8.GetBytes(expectedUser));
            var passOk = CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(req.Password ?? string.Empty),
                Encoding.UTF8.GetBytes(expectedPass));

            if (!userOk || !passOk || string.IsNullOrEmpty(expectedPass))
            {
                return Results.Unauthorized();
            }

            var claims = new[]
            {
                new Claim(ClaimTypes.Name, expectedUser),
                new Claim(ClaimTypes.Role, "Admin")
            };
            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            await httpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity));

            return Results.Ok(new { username = expectedUser });
        });

        auth.MapPost("/logout", async (HttpContext httpContext) =>
        {
            await httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Ok();
        });

        auth.MapGet("/me", (ClaimsPrincipal user) =>
            Results.Ok(new { username = user.Identity?.Name ?? "admin" }))
            .RequireAuthorization();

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
        });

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
        });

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
        });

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
        });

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
        });
    }
}
