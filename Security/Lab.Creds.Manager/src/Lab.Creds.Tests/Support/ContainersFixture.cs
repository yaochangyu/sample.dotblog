using Lab.Creds.Admin.Services;
using Lab.Creds.Core.Data;
using Lab.Creds.Core.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

namespace Lab.Creds.Tests.Support;

/// <summary>
/// 全測試共用 PostgreSQL 與 Redis Testcontainers。
/// </summary>
public sealed class ContainersFixture : IAsyncLifetime
{
    public const string MasterKeyBase64 = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=";
    public const string AdminUsername = "admin";
    public const string AdminPassword = "admin-test-password";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("lab_creds_test")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private readonly RedisContainer _redis = new RedisBuilder("redis:7-alpine")
        .Build();

    public string PostgresConnectionString => _postgres.GetConnectionString();
    public string RedisConnectionString => _redis.GetConnectionString();
    public MutableTimeProvider TimeProvider { get; } = new();

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync());

        var options = new DbContextOptionsBuilder<CredsDbContext>()
            .UseNpgsql(PostgresConnectionString)
            .Options;

        await using var db = new CredsDbContext(options);
        await db.Database.MigrateAsync();
    }

    public async Task ResetStateAsync()
    {
        TimeProvider.ResetToNow();

        var options = new DbContextOptionsBuilder<CredsDbContext>()
            .UseNpgsql(PostgresConnectionString)
            .Options;

        await using var db = new CredsDbContext(options);
        await db.Database.ExecuteSqlRawAsync(
            """TRUNCATE TABLE "AuditLogs", "ApiKeyScopes", "ApiKeys", "Scopes", "Systems", "AdminUsers" RESTART IDENTITY CASCADE;""");

        await AdminUserSeeder.EnsureSeedAdminAsync(
            db,
            new PasswordHasher<AdminUser>(),
            AdminUsername,
            AdminPassword,
            TimeProvider,
            mustChangePassword: false);

        await using var mux = await ConnectionMultiplexer.ConnectAsync($"{RedisConnectionString},allowAdmin=true");
        foreach (var endpoint in mux.GetEndPoints())
        {
            await mux.GetServer(endpoint).FlushAllDatabasesAsync();
        }
    }

    public async Task DisposeAsync()
    {
        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _redis.DisposeAsync().AsTask());
    }
}
