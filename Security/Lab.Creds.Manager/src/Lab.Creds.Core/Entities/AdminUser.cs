namespace Lab.Creds.Core.Entities;

/// <summary>
/// 後台帳號角色常數。
/// </summary>
public static class AdminRoles
{
    public const string SuperAdmin = "SuperAdmin";
    public const string Admin = "Admin";
    public const string Viewer = "Viewer";

    public static readonly HashSet<string> All = new(StringComparer.Ordinal)
    {
        SuperAdmin,
        Admin,
        Viewer
    };
}

/// <summary>
/// 後台密碼效期政策常數與計算。
/// </summary>
public static class PasswordPolicy
{
    public const int MaxAgeDays = 180;
    public const int WarningBeforeDays = 14;

    public static DateTimeOffset GetExpiresAt(DateTimeOffset passwordChangedAt)
        => passwordChangedAt.AddDays(MaxAgeDays);

    public static bool IsExpired(DateTimeOffset passwordChangedAt, DateTimeOffset now)
        => now >= GetExpiresAt(passwordChangedAt);

    public static int DaysUntilExpiry(DateTimeOffset passwordChangedAt, DateTimeOffset now)
    {
        var remaining = GetExpiresAt(passwordChangedAt) - now;
        return remaining <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(remaining.TotalDays);
    }

    public static bool IsInWarningWindow(DateTimeOffset passwordChangedAt, DateTimeOffset now)
    {
        if (IsExpired(passwordChangedAt, now)) return false;
        return DaysUntilExpiry(passwordChangedAt, now) <= WarningBeforeDays;
    }

    /// <summary>
    /// 使用密碼學安全亂數產生一次性臨時密碼（保證含大小寫、數字與符號）。
    /// </summary>
    public static string GenerateTemporaryPassword(int length = 16)
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "!@#$%&*-_";
        const string all = upper + lower + digits + symbols;

        if (length < 12) length = 12;
        var chars = new char[length];
        chars[0] = upper[System.Security.Cryptography.RandomNumberGenerator.GetInt32(upper.Length)];
        chars[1] = lower[System.Security.Cryptography.RandomNumberGenerator.GetInt32(lower.Length)];
        chars[2] = digits[System.Security.Cryptography.RandomNumberGenerator.GetInt32(digits.Length)];
        chars[3] = symbols[System.Security.Cryptography.RandomNumberGenerator.GetInt32(symbols.Length)];
        for (var i = 4; i < length; i++)
        {
            chars[i] = all[System.Security.Cryptography.RandomNumberGenerator.GetInt32(all.Length)];
        }

        System.Security.Cryptography.RandomNumberGenerator.Shuffle(chars.AsSpan());
        return new string(chars);
    }
}

/// <summary>
/// 管理後台使用者帳號。
/// </summary>
public class AdminUser
{
    public Guid Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Role { get; set; } = AdminRoles.Viewer;
    public bool IsEnabled { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    public DateTimeOffset PasswordChangedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
