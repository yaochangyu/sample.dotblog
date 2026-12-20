using Lab.Creds.Admin.Endpoints;
using Lab.Creds.Admin.Services;
using Lab.Creds.Core;
using Lab.Creds.Core.Data;
using Lab.Creds.Core.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCredsCore(builder.Configuration);
builder.Services.AddSingleton<IPasswordHasher<AdminUser>, PasswordHasher<AdminUser>>();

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
        options.Events.OnRedirectToAccessDenied = ctx =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api"))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            }

            ctx.Response.Redirect("/systems");
            return Task.CompletedTask;
        };
        options.Events.OnValidatePrincipal = async ctx =>
        {
            var username = ctx.Principal?.Identity?.Name;
            var stamp = ctx.Principal?.FindFirst(AdminClaims.SecurityStamp)?.Value;
            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(stamp))
            {
                ctx.RejectPrincipal();
                return;
            }

            var db = ctx.HttpContext.RequestServices.GetRequiredService<CredsDbContext>();
            var user = await db.AdminUsers
                .AsNoTracking()
                .Where(u => u.Username == username)
                .Select(u => new { u.Id, u.Username, u.Role, u.IsEnabled, u.SecurityStamp })
                .FirstOrDefaultAsync(ctx.HttpContext.RequestAborted);

            if (user is null || !user.IsEnabled
                || !string.Equals(stamp, user.SecurityStamp, StringComparison.Ordinal))
            {
                ctx.RejectPrincipal();
                await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return;
            }

            var currentRole = ctx.Principal?.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value;
            if (!string.Equals(currentRole, user.Role, StringComparison.Ordinal))
            {
                var claims = new[]
                {
                    new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, user.Id.ToString()),
                    new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, user.Username),
                    new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, user.Role),
                    new System.Security.Claims.Claim(AdminClaims.SecurityStamp, user.SecurityStamp)
                };
                var identity = new System.Security.Claims.ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
                ctx.ReplacePrincipal(new System.Security.Claims.ClaimsPrincipal(identity));
                ctx.ShouldRenew = true;
            }
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(AdminPolicies.SuperAdminOnly, policy => policy.RequireRole(AdminRoles.SuperAdmin))
    .AddPolicy(AdminPolicies.AdminOnly, policy => policy.RequireRole(AdminRoles.SuperAdmin, AdminRoles.Admin));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<CredsDbContext>();
    var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<AdminUser>>();
    var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();
    await AdminUserSeeder.EnsureSeedAdminAsync(
        db,
        hasher,
        app.Configuration["AdminAuth:Username"],
        app.Configuration["AdminAuth:Password"],
        timeProvider);
}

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

// 強制密碼 180 天到期檢查：未完成變更前停留在 /change-password
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path;
    var isStatic = path.StartsWithSegments("/styles.css")
        || path.StartsWithSegments("/app.js")
        || path.Value?.EndsWith(".css", StringComparison.OrdinalIgnoreCase) == true
        || path.Value?.EndsWith(".js", StringComparison.OrdinalIgnoreCase) == true;

    if (!isStatic && ctx.User.Identity?.IsAuthenticated == true)
    {
        var isAllowedPath =
            path.Equals("/change-password", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/change-password.html", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/login", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/api/admin/auth/me", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/api/admin/auth/change-password", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/api/admin/auth/logout", StringComparison.OrdinalIgnoreCase);

        if (!isAllowedPath)
        {
            var username = ctx.User.Identity.Name;
            if (!string.IsNullOrEmpty(username))
            {
                var db = ctx.RequestServices.GetRequiredService<CredsDbContext>();
                var timeProvider = ctx.RequestServices.GetRequiredService<TimeProvider>();
                var status = await db.AdminUsers
                    .AsNoTracking()
                    .Where(u => u.Username == username && u.IsEnabled)
                    .Select(u => new { u.MustChangePassword, u.PasswordChangedAt })
                    .FirstOrDefaultAsync(ctx.RequestAborted);

                if (status is not null)
                {
                    var expired = PasswordPolicy.IsExpired(status.PasswordChangedAt, timeProvider.GetUtcNow());
                    if (status.MustChangePassword || expired)
                    {
                        if (path.StartsWithSegments("/api"))
                        {
                            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                            await ctx.Response.WriteAsJsonAsync(new
                            {
                                error = status.MustChangePassword
                                    ? "首次登入或密碼已被重設，請先變更密碼。"
                                    : "密碼已超過 180 天未變更，請先變更密碼。",
                                code = status.MustChangePassword ? "PASSWORD_CHANGE_REQUIRED" : "PASSWORD_EXPIRED"
                            });
                            return;
                        }

                        ctx.Response.Redirect("/change-password");
                        return;
                    }
                }
            }
        }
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
app.MapGet("/accounts", (HttpContext ctx) => ServeHtml(ctx, "index.html")).RequireAuthorization(AdminPolicies.SuperAdminOnly);
app.MapGet("/change-password", (HttpContext ctx) => ServeHtml(ctx, "change-password.html")).RequireAuthorization();

app.MapAdminCatalogEndpoints();
app.MapAdminKeyEndpoints();
app.MapAdminAccountEndpoints();

app.Run();
