using Lab.Creds.Admin.Endpoints;
using Lab.Creds.Core;
using Microsoft.AspNetCore.Authentication.Cookies;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCredsCore(builder.Configuration);

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        var forceHttpsCookie = builder.Configuration.GetValue<bool?>("AdminAuth:RequireHttpsCookie")
            ?? !(builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"));

        options.Cookie.Name = "LabCredsAdmin";
        options.Cookie.HttpOnly = true;
        options.Cookie.IsEssential = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = forceHttpsCookie
            ? CookieSecurePolicy.Always
            : CookieSecurePolicy.SameAsRequest;
        options.LoginPath = "/login";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Events.OnRedirectToLogin = ctx =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api"))
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            }

            ctx.Response.Redirect("/login");
            return Task.CompletedTask;
        };
    });

builder.Services.AddAuthorization();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

// 防止匿名直接存取 /index.html 取得後台工作區 HTML
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.Equals("/index.html", StringComparison.OrdinalIgnoreCase)
        && ctx.User.Identity?.IsAuthenticated != true)
    {
        ctx.Response.Redirect("/login");
        return;
    }

    await next();
});

app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        if (app.Environment.IsDevelopment())
        {
            ctx.Context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        }
    }
});

var webRoot = app.Environment.WebRootPath
    ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");

IResult ServeHtml(HttpContext ctx, string fileName)
{
    if (app.Environment.IsDevelopment())
    {
        ctx.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
    }
    return Results.File(Path.Combine(webRoot, fileName), "text/html; charset=utf-8");
}

app.MapGet("/login", (HttpContext ctx) =>
    ctx.User.Identity?.IsAuthenticated == true
        ? Results.Redirect("/systems")
        : ServeHtml(ctx, "login.html"));

app.MapGet("/", (HttpContext ctx) => ServeHtml(ctx, "index.html")).RequireAuthorization();
app.MapGet("/systems", (HttpContext ctx) => ServeHtml(ctx, "index.html")).RequireAuthorization();
app.MapGet("/scopes", (HttpContext ctx) => ServeHtml(ctx, "index.html")).RequireAuthorization();
app.MapGet("/audit", (HttpContext ctx) => ServeHtml(ctx, "index.html")).RequireAuthorization();

app.MapAdminCatalogEndpoints();
app.MapAdminKeyEndpoints();

app.Run();
