using Lab.Creds.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Lab.Creds.Core.Data;

/// <summary>
/// 憑證與簽章系統共用資料庫上下文。
/// </summary>
public class CredsDbContext(DbContextOptions<CredsDbContext> options) : DbContext(options)
{
    public DbSet<SystemClient> Systems => Set<SystemClient>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<Scope> Scopes => Set<Scope>();
    public DbSet<ApiKeyScope> ApiKeyScopes => Set<ApiKeyScope>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<AdminUser> AdminUsers => Set<AdminUser>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SystemClient>(entity =>
        {
            entity.ToTable("Systems");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(512);
            entity.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<ApiKey>(entity =>
        {
            entity.ToTable("ApiKeys");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.KeyId).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Algorithm).HasMaxLength(32).IsRequired();
            entity.Property(x => x.SecretHint).HasMaxLength(16);
            entity.Property(x => x.Status).HasMaxLength(24).IsRequired();
            entity.Property(x => x.Owner).HasMaxLength(128);
            entity.Property(x => x.Contact).HasMaxLength(256);
            entity.Property(x => x.ReplacedByKeyId).HasMaxLength(64);
            entity.Property(x => x.RevokeReason).HasMaxLength(256);
            entity.HasIndex(x => x.KeyId).IsUnique();

            entity.HasOne(x => x.System)
                .WithMany(x => x.ApiKeys)
                .HasForeignKey(x => x.SystemId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Scope>(entity =>
        {
            entity.ToTable("Scopes");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(256);
            entity.HasIndex(x => new { x.SystemId, x.Name }).IsUnique();

            entity.HasOne(x => x.System)
                .WithMany(x => x.Scopes)
                .HasForeignKey(x => x.SystemId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApiKeyScope>(entity =>
        {
            entity.ToTable("ApiKeyScopes");
            entity.HasKey(x => new { x.ApiKeyId, x.ScopeId });

            entity.HasOne(x => x.ApiKey)
                .WithMany(x => x.ApiKeyScopes)
                .HasForeignKey(x => x.ApiKeyId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Scope)
                .WithMany(x => x.ApiKeyScopes)
                .HasForeignKey(x => x.ScopeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("AuditLogs");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Action).HasMaxLength(64).IsRequired();
            entity.Property(x => x.TargetType).HasMaxLength(32).IsRequired();
            entity.Property(x => x.TargetId).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Actor).HasMaxLength(64).IsRequired();
            entity.Property(x => x.DetailJson).HasColumnType("jsonb").IsRequired();
            entity.HasIndex(x => new { x.CreatedAt, x.Id });
        });

        modelBuilder.Entity<AdminUser>(entity =>
        {
            entity.ToTable("AdminUsers");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Username).HasMaxLength(64).IsRequired();
            entity.Property(x => x.DisplayName).HasMaxLength(128).IsRequired();
            entity.Property(x => x.PasswordHash).HasMaxLength(512).IsRequired();
            entity.Property(x => x.SecurityStamp).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Role).HasMaxLength(24).IsRequired();
            entity.HasIndex(x => x.Username).IsUnique();
        });
    }
}
