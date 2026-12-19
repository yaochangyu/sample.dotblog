namespace Lab.Creds.Core.Entities;

/// <summary>
/// Scope Catalog 定義實體。
/// </summary>
public class Scope
{
    public Guid Id { get; set; }
    public Guid SystemId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }

    public SystemClient System { get; set; } = null!;
    public ICollection<ApiKeyScope> ApiKeyScopes { get; set; } = new List<ApiKeyScope>();
}

/// <summary>
/// ApiKey 與 Scope 的多對多關聯實體。
/// </summary>
public class ApiKeyScope
{
    public Guid ApiKeyId { get; set; }
    public Guid ScopeId { get; set; }
    public DateTimeOffset GrantedAt { get; set; }

    public ApiKey ApiKey { get; set; } = null!;
    public Scope Scope { get; set; } = null!;
}
