using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Lab.Creds.Tests.Support;

public sealed class AdminApiFactory(ContainersFixture containers)
    : WebApplicationFactory<Lab.Creds.Admin.Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", containers.PostgresConnectionString);
        builder.UseSetting("Redis:ConnectionString", containers.RedisConnectionString);
        builder.UseSetting("Security:MasterKeyBase64", ContainersFixture.MasterKeyBase64);
        builder.UseSetting("AdminAuth:Username", ContainersFixture.AdminUsername);
        builder.UseSetting("AdminAuth:Password", ContainersFixture.AdminPassword);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(containers.TimeProvider);
        });
    }
}
