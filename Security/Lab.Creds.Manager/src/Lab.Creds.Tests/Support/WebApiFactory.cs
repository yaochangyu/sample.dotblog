using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Lab.Creds.Tests.Support;

public sealed class WebApiFactory(ContainersFixture containers)
    : WebApplicationFactory<Lab.Creds.WebApi.Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", containers.PostgresConnectionString);
        builder.UseSetting("Redis:ConnectionString", containers.RedisConnectionString);
        builder.UseSetting("Security:MasterKeyBase64", ContainersFixture.MasterKeyBase64);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(containers.TimeProvider);
        });
    }
}
