using System.Security.Claims;
using Lab.Creds.Admin.Services;
using Lab.Creds.Core.Data;
using Lab.Creds.Core.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lab.Creds.Admin.Endpoints;

public static class AdminAccountEndpoints
{
    public sealed record CreateAccountRequest(string Username, string DisplayName, string Role);
    public sealed record UpdateAccountRequest(string? DisplayName, string? Role, bool? IsEnabled);

    public static void MapAdminAccountEndpoints(this WebApplication app)
    {
        var accounts = app.MapGroup("/api/admin/accounts").RequireAuthorization(AdminPolicies.SuperAdminOnly);

        accounts.MapGet("/", async (CredsDbContext db, TimeProvider timeProvider, CancellationToken ct) =>
        {
            var now = timeProvider.GetUtcNow();
            var rawItems = await db.AdminUsers
                .AsNoTracking()
                .OrderBy(u => u.Username)
                .ToListAsync(ct);

            var items = rawItems.Select(u => new
            {
                u.Id,
                u.Username,
                u.DisplayName,
                u.Role,
                u.IsEnabled,
                u.MustChangePassword,
                u.PasswordChangedAt,
                passwordExpiresAt = PasswordPolicy.GetExpiresAt(u.PasswordChangedAt),
                passwordExpired = PasswordPolicy.IsExpired(u.PasswordChangedAt, now),
                passwordChangeRequired = u.MustChangePassword || PasswordPolicy.IsExpired(u.PasswordChangedAt, now),
                passwordExpiryWarning = !u.MustChangePassword && PasswordPolicy.IsInWarningWindow(u.PasswordChangedAt, now),
                daysUntilPasswordExpiry = PasswordPolicy.DaysUntilExpiry(u.PasswordChangedAt, now),
                u.CreatedAt,
                u.UpdatedAt
            });

            return Results.Ok(items);
        });

        accounts.MapPost("/", async (
            CreateAccountRequest req,
            CredsDbContext db,
            IPasswordHasher<AdminUser> passwordHasher,
            TimeProvider timeProvider,
            ClaimsPrincipal currentUser,
            CancellationToken ct) =>
        {
            var username = req.Username?.Trim() ?? string.Empty;
            var displayName = req.DisplayName?.Trim() ?? string.Empty;
            var role = req.Role?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(displayName))
            {
                return Results.BadRequest(new { error = "帳號與顯示名稱為必填。" });
            }

            if (!AdminRoles.All.Contains(role))
            {
                return Results.BadRequest(new { error = $"不支援的角色：{role}。" });
            }

            if (await db.AdminUsers.AnyAsync(u => u.Username == username, ct))
            {
                return Results.Conflict(new { error = $"帳號 '{username}' 已存在。" });
            }

            var temporaryPassword = PasswordPolicy.GenerateTemporaryPassword();
            var now = timeProvider.GetUtcNow();
            var account = new AdminUser
            {
                Id = Guid.NewGuid(),
                Username = username,
                DisplayName = displayName,
                Role = role,
                IsEnabled = true,
                MustChangePassword = true,
                SecurityStamp = Guid.NewGuid().ToString("N"),
                PasswordChangedAt = now,
                CreatedAt = now,
                UpdatedAt = now
            };
            account.PasswordHash = passwordHasher.HashPassword(account, temporaryPassword);

            db.AdminUsers.Add(account);
            AuditLogger.Add(db, timeProvider, "AccountCreated", "Account", account.Id.ToString(),
                currentUser.Identity?.Name ?? "admin",
                new { account.Username, account.DisplayName, account.Role, account.MustChangePassword });

            await db.SaveChangesAsync(ct);

            return Results.Created($"/api/admin/accounts/{account.Id}", new
            {
                account.Id,
                account.Username,
                account.DisplayName,
                account.Role,
                account.IsEnabled,
                account.MustChangePassword,
                temporaryPassword,
                account.CreatedAt,
                account.UpdatedAt
            });
        });

        accounts.MapPatch("/{accountId:guid}", async (
            Guid accountId,
            UpdateAccountRequest req,
            CredsDbContext db,
            TimeProvider timeProvider,
            ClaimsPrincipal currentUser,
            CancellationToken ct) =>
        {
            var account = await db.AdminUsers.FirstOrDefaultAsync(u => u.Id == accountId, ct);
            if (account is null)
            {
                return Results.NotFound();
            }

            var currentUsername = currentUser.Identity?.Name;
            var isSelf = string.Equals(account.Username, currentUsername, StringComparison.Ordinal);

            if (req.DisplayName is not null)
            {
                var trimmed = req.DisplayName.Trim();
                if (string.IsNullOrWhiteSpace(trimmed))
                {
                    return Results.BadRequest(new { error = "顯示名稱不可為空。" });
                }
                account.DisplayName = trimmed;
            }

            var targetRole = req.Role is not null ? req.Role.Trim() : account.Role;
            if (!AdminRoles.All.Contains(targetRole))
            {
                return Results.BadRequest(new { error = $"不支援的角色：{targetRole}。" });
            }

            var targetEnabled = req.IsEnabled ?? account.IsEnabled;

            if (isSelf && !targetEnabled)
            {
                return Results.BadRequest(new { error = "不可停用目前登入中的自己。" });
            }

            if (isSelf && targetRole != AdminRoles.SuperAdmin && account.Role == AdminRoles.SuperAdmin)
            {
                return Results.BadRequest(new { error = "不可將自己從 SuperAdmin 降級。" });
            }

            var wasActiveSuperAdmin = account.Role == AdminRoles.SuperAdmin && account.IsEnabled;
            var willBeActiveSuperAdmin = targetRole == AdminRoles.SuperAdmin && targetEnabled;
            if (wasActiveSuperAdmin && !willBeActiveSuperAdmin)
            {
                var otherActiveSuperAdminExists = await db.AdminUsers.AnyAsync(
                    u => u.Id != accountId && u.Role == AdminRoles.SuperAdmin && u.IsEnabled, ct);
                if (!otherActiveSuperAdminExists)
                {
                    return Results.BadRequest(new { error = "系統至少需保留一位啟用中的 SuperAdmin（超級管理員）帳號。" });
                }
            }

            account.Role = targetRole;
            account.IsEnabled = targetEnabled;
            account.UpdatedAt = timeProvider.GetUtcNow();
            if (!targetEnabled)
            {
                account.SecurityStamp = Guid.NewGuid().ToString("N");
            }

            AuditLogger.Add(db, timeProvider, "AccountUpdated", "Account", account.Id.ToString(),
                currentUsername ?? "admin",
                new { account.Username, account.DisplayName, account.Role, account.IsEnabled });

            await db.SaveChangesAsync(ct);

            return Results.Ok(new
            {
                account.Id,
                account.Username,
                account.DisplayName,
                account.Role,
                account.IsEnabled,
                account.CreatedAt,
                account.UpdatedAt
            });
        });

        accounts.MapPost("/{accountId:guid}/reset-password", async (
            Guid accountId,
            CredsDbContext db,
            IPasswordHasher<AdminUser> passwordHasher,
            TimeProvider timeProvider,
            ClaimsPrincipal currentUser,
            CancellationToken ct) =>
        {
            var account = await db.AdminUsers.FirstOrDefaultAsync(u => u.Id == accountId, ct);
            if (account is null)
            {
                return Results.NotFound();
            }

            var temporaryPassword = PasswordPolicy.GenerateTemporaryPassword();
            var now = timeProvider.GetUtcNow();
            account.PasswordHash = passwordHasher.HashPassword(account, temporaryPassword);
            account.MustChangePassword = true;
            account.SecurityStamp = Guid.NewGuid().ToString("N");
            account.PasswordChangedAt = now;
            account.UpdatedAt = now;

            AuditLogger.Add(db, timeProvider, "AccountPasswordReset", "Account", account.Id.ToString(),
                currentUser.Identity?.Name ?? "admin",
                new { account.Username, account.MustChangePassword });

            await db.SaveChangesAsync(ct);
            return Results.Ok(new
            {
                message = "已產生一次性臨時密碼，並踢出該帳號既有登入狀態。",
                username = account.Username,
                temporaryPassword,
                mustChangePassword = true
            });
        });
    }
}

public static class AdminPolicies
{
    public const string SuperAdminOnly = "SuperAdminOnly";
    public const string AdminOnly = "AdminOnly";
}

public static class AdminClaims
{
    public const string SecurityStamp = "sec_stamp";
}
