using System.Collections.Concurrent;
using System.Text.Json;
using Lab.Creds.Core;
using Lab.Creds.WebApi.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCredsCore(builder.Configuration);

builder.Services.AddAuthentication(SignatureAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SignatureAuthenticationHandler>(
        SignatureAuthenticationHandler.SchemeName, _ => { });

builder.Services.AddSingleton<IAuthorizationPolicyProvider, ScopePolicyProvider>();
builder.Services.AddSingleton<IAuthorizationHandler, ScopeAuthorizationHandler>();
builder.Services.AddAuthorization();

var orders = new ConcurrentDictionary<string, OrderRecord>(StringComparer.OrdinalIgnoreCase);
orders["ORD-001"] = new OrderRecord("ORD-001", 100m, "initial", null);

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/api/orders", (HttpContext ctx) =>
{
    var keyId = ctx.User.FindFirst("key_id")?.Value;
    var scopes = ctx.User.FindAll("scope").Select(c => c.Value).ToArray();
    return Results.Ok(new
    {
        keyId,
        scopes,
        orders = orders.Values.ToArray()
    });
}).RequireAuthorization($"{ScopePolicyProvider.PolicyPrefix}orders:read");

app.MapGet("/api/orders/{orderId}", (string orderId) =>
    orders.TryGetValue(orderId, out var order)
        ? Results.Ok(order)
        : Results.NotFound())
    .RequireAuthorization($"{ScopePolicyProvider.PolicyPrefix}orders:read");

app.MapPost("/api/orders", (CreateOrderRequest req, HttpContext ctx) =>
{
    var systemId = ctx.User.FindFirst("system_id")?.Value;
    var order = new OrderRecord(req.OrderId, req.Amount, req.Note ?? string.Empty, systemId);
    orders[order.OrderId] = order;
    return Results.Ok(new { created = true, order });
}).RequireAuthorization($"{ScopePolicyProvider.PolicyPrefix}orders:write");

app.MapPut("/api/orders/{orderId}", (string orderId, PutOrderRequest req, HttpContext ctx) =>
{
    var systemId = ctx.User.FindFirst("system_id")?.Value;
    if (orders.TryGetValue(orderId, out var existing)
        && existing.OwnerSystemId is not null
        && existing.OwnerSystemId != systemId)
    {
        return Results.Forbid();
    }

    var updated = new OrderRecord(orderId, req.Amount, req.Note ?? string.Empty, systemId);
    orders[orderId] = updated;
    return Results.Ok(new { replaced = true, order = updated });
}).RequireAuthorization($"{ScopePolicyProvider.PolicyPrefix}orders:write");

app.MapPatch("/api/orders/{orderId}", (string orderId, JsonElement patchBody, HttpContext ctx) =>
{
    if (!orders.TryGetValue(orderId, out var existing))
    {
        return Results.NotFound();
    }

    var systemId = ctx.User.FindFirst("system_id")?.Value;
    if (existing.OwnerSystemId is not null && existing.OwnerSystemId != systemId)
    {
        return Results.Forbid();
    }

    // 僅允許白名單欄位（amount、note）進行部分更新
    var amount = patchBody.TryGetProperty("amount", out var a) ? a.GetDecimal() : existing.Amount;
    var note = patchBody.TryGetProperty("note", out var n) ? (n.GetString() ?? existing.Note) : existing.Note;

    var updated = existing with { Amount = amount, Note = note };
    orders[orderId] = updated;
    return Results.Ok(new { patched = true, order = updated });
}).RequireAuthorization($"{ScopePolicyProvider.PolicyPrefix}orders:write");

app.MapDelete("/api/orders/{orderId}", (string orderId, HttpContext ctx) =>
{
    if (!orders.TryGetValue(orderId, out var existing))
    {
        return Results.NotFound();
    }

    var systemId = ctx.User.FindFirst("system_id")?.Value;
    if (existing.OwnerSystemId is not null && existing.OwnerSystemId != systemId)
    {
        return Results.Forbid();
    }

    orders.TryRemove(orderId, out _);
    return Results.Ok(new { deleted = true, orderId });
}).RequireAuthorization($"{ScopePolicyProvider.PolicyPrefix}orders:delete");

app.Run();

public sealed record OrderRecord(string OrderId, decimal Amount, string Note, string? OwnerSystemId);
public sealed record CreateOrderRequest(string OrderId, decimal Amount, string? Note);
public sealed record PutOrderRequest(decimal Amount, string? Note);
