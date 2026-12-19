namespace Lab.Creds.Core.Entities;

/// <summary>
/// 後台管理操作稽核紀錄。
/// </summary>
public class AuditLog
{
    public Guid Id { get; set; }
    public string Action { get; set; } = string.Empty;
    public string TargetType { get; set; } = string.Empty;
    public string TargetId { get; set; } = string.Empty;
    public string Actor { get; set; } = string.Empty;
    public string DetailJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
}
