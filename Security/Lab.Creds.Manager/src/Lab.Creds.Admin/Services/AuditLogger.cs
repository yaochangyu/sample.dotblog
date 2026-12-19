using System.Text.Json;
using Lab.Creds.Core.Data;
using Lab.Creds.Core.Entities;

namespace Lab.Creds.Admin.Services;

public static class AuditLogger
{
    public static void Add(
        CredsDbContext db,
        TimeProvider timeProvider,
        string action,
        string targetType,
        string targetId,
        string actor,
        object detail)
    {
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Actor = actor,
            DetailJson = JsonSerializer.Serialize(detail),
            CreatedAt = timeProvider.GetUtcNow()
        });
    }
}
