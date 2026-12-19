using Lab.Creds.Core.Caching;
using Lab.Creds.Core.Data;
using Lab.Creds.Core.Security;
using Lab.Creds.Core.Signing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Lab.Creds.Core;

public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddCredsCore(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<SecurityOptions>(opt =>
        {
            opt.MasterKeyBase64 = configuration[$"{SecurityOptions.SectionName}:MasterKeyBase64"] ?? string.Empty;
        });

        var dbConn = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection 未設定。");
        services.AddDbContext<CredsDbContext>(options => options.UseNpgsql(dbConn));

        var redisConn = configuration["Redis:ConnectionString"]
            ?? throw new InvalidOperationException("Redis:ConnectionString 未設定。");
        services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConn));

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ISecretProtector, AesGcmSecretProtector>();
        services.AddSingleton<ISignatureVerifier, SignatureVerifier>();
        services.AddScoped<IApiKeyCache, RedisApiKeyCache>();
        services.AddScoped<IReplayProtector, RedisReplayProtector>();

        return services;
    }
}
