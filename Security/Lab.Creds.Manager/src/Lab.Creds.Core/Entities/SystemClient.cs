namespace Lab.Creds.Core.Entities;

/// <summary>
/// 呼叫端系統（Client / Application）實體。
/// </summary>
public class SystemClient
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public ICollection<ApiKey> ApiKeys { get; set; } = new List<ApiKey>();
    public ICollection<Scope> Scopes { get; set; } = new List<Scope>();
}
