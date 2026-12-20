using System.Text.Json;
using Lab.Signature.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Authorization.Policy;

namespace Lab.Signature.WebApi.Middleware;

/// <summary>
/// 統一處理 Scope 授權失敗的回應格式（403 JSON），與簽章驗證失敗格式保持一致。
/// </summary>
public class ScopeAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Succeeded)
        {
            await next(context);
            return;
        }

        context.Response.ContentType = "application/json";

        if (authorizeResult.Forbidden)
        {
            var requiredScopes = policy.Requirements
                .OfType<ClaimsAuthorizationRequirement>()
                .Where(r => r.ClaimType == OrderScopes.ClaimType && r.AllowedValues is not null)
                .SelectMany(r => r.AllowedValues!)
                .Distinct()
                .ToArray();

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            var payload = new
            {
                reason = "InsufficientScope",
                message = requiredScopes.Length > 0
                    ? $"缺少必要權限 Scope：{string.Join(", ", requiredScopes)}"
                    : "缺少必要權限 Scope",
                requiredScopes
            };
            await context.Response.WriteAsync(JsonSerializer.Serialize(payload));
            return;
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            reason = "Unauthorized",
            message = "未通過簽章驗證"
        }));
    }
}
