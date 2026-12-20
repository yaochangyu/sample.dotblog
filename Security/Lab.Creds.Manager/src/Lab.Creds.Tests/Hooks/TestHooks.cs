using Lab.Creds.Tests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Playwright;
using Reqnroll;

[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly, DisableTestParallelization = true)]

namespace Lab.Creds.Tests.Hooks;

[Binding]
public sealed class TestHooks(ScenarioContext scenarioContext, ScenarioState state)
{
    private static ContainersFixture? _containers;
    private static AdminApiFactory? _adminFactory;
    private static WebApiFactory? _webApiFactory;
    private static AdminApiFactory? _kestrelAdminFactory;
    private static IPlaywright? _playwright;
    private static IBrowser? _browser;
    private static string? _kestrelBaseUrl;

    [BeforeTestRun]
    public static async Task BeforeTestRun()
    {
        _containers = new ContainersFixture();
        await _containers.InitializeAsync();

        _adminFactory = new AdminApiFactory(_containers);
        _webApiFactory = new WebApiFactory(_containers);
    }

    [AfterTestRun]
    public static async Task AfterTestRun()
    {
        if (_browser is not null) await _browser.DisposeAsync();
        _playwright?.Dispose();
        if (_kestrelAdminFactory is not null) await _kestrelAdminFactory.DisposeAsync();
        if (_webApiFactory is not null) await _webApiFactory.DisposeAsync();
        if (_adminFactory is not null) await _adminFactory.DisposeAsync();
        if (_containers is not null) await _containers.DisposeAsync();
    }

    [BeforeScenario]
    public async Task BeforeScenario()
    {
        await _containers!.ResetStateAsync();

        state.AdminClient = _adminFactory!.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        state.WebApiClient = _webApiFactory!.CreateClient();

        if (scenarioContext.ScenarioInfo.CombinedTags.Contains("ui"))
        {
            await EnsurePlaywrightAndKestrelAsync();
            state.Browser = _browser;
            state.AdminBaseUrl = _kestrelBaseUrl;
            var context = await _browser!.NewContextAsync();
            state.Page = await context.NewPageAsync();
        }
    }

    [AfterScenario]
    public async Task AfterScenario()
    {
        if (state.Page is not null)
        {
            await state.Page.Context.DisposeAsync();
        }
    }

    public static MutableTimeProvider TimeProvider => _containers!.TimeProvider;
    public static string PostgresConnectionString => _containers!.PostgresConnectionString;

    public static HttpClient CreateAdminClient() => _adminFactory!.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        HandleCookies = true
    });

    private static async Task EnsurePlaywrightAndKestrelAsync()
    {
        if (_kestrelAdminFactory is null)
        {
            _kestrelAdminFactory = new AdminApiFactory(_containers!);
            _kestrelAdminFactory.UseKestrel(0);
            _kestrelAdminFactory.StartServer();
            _kestrelBaseUrl = _kestrelAdminFactory.ClientOptions.BaseAddress.ToString().TrimEnd('/');
        }

        if (_playwright is null)
        {
            _playwright = await Playwright.CreateAsync();
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = true
            });
        }
    }
}
