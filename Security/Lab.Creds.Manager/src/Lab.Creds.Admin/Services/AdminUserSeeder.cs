using Lab.Creds.Core.Data;
using Lab.Creds.Core.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lab.Creds.Admin.Services;

/// <summary>
/// 啟動時若資料庫尚無任何後台帳號，依設定檔自動建立初始管理員。
/// </summary>
public static class AdminUserSeeder
{
    public static async Task EnsureSeedAdminAsync(
        CredsDbContext db,
        IPasswordHasher<AdminUser> passwordHasher,
        string? username,
        string? password,
        TimeProvider timeProvider,
        bool mustChangePassword = true,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return;
        }

        if (await db.AdminUsers.AnyAsync(ct))
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        var user = new AdminUser
        {
            Id = Guid.NewGuid(),
            Username = username.Trim(),
            DisplayName = username.Trim(),
            Role = AdminRoles.SuperAdmin,
            IsEnabled = true,
            MustChangePassword = mustChangePassword,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            PasswordChangedAt = now,
            CreatedAt = now,
            UpdatedAt = now
        };
        user.PasswordHash = passwordHasher.HashPassword(user, password);

        db.AdminUsers.Add(user);
        await db.SaveChangesAsync(ct);
    }
}
