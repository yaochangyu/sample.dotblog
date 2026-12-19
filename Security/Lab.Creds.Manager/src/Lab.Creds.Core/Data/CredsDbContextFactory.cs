using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Lab.Creds.Core.Data;

/// <summary>
/// 供 dotnet ef CLI 在設計時期產生 Migration 使用的工廠。
/// </summary>
public class CredsDbContextFactory : IDesignTimeDbContextFactory<CredsDbContext>
{
    public CredsDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<CredsDbContext>();
        var connStr = Environment.GetEnvironmentVariable("CREDS_DB_CONNECTION")
            ?? "Host=localhost;Port=5432;Database=lab_creds_manager;Username=postgres;Password=postgres";
        optionsBuilder.UseNpgsql(connStr);
        return new CredsDbContext(optionsBuilder.Options);
    }
}
