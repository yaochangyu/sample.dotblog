using Lab.Signature.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Lab.Signature.WebApi.Controllers;

/// <summary>
/// 示範被 <see cref="Middleware.SignatureAuthenticationMiddleware"/> 與 Scope Policy 保護的訂單端點。
/// 純教學展示，回傳假資料，不接 EF Core 訂單資料表。
/// </summary>
[ApiController]
[Route("api/protected/orders")]
public class OrdersController : ControllerBase
{
    /// <summary>查詢訂單清單（需要 orders:read）。</summary>
    [HttpGet]
    [Authorize(Policy = OrderScopes.Read)]
    public IActionResult GetOrders()
    {
        var orders = new[]
        {
            new { id = "1", productName = "Demo Product A", status = "Paid", amount = 1000 },
            new { id = "2", productName = "Demo Product B", status = "Created", amount = 500 }
        };

        return Ok(orders);
    }

    /// <summary>查詢單筆訂單明細（需要 orders:read）。</summary>
    [HttpGet("{id}")]
    [Authorize(Policy = OrderScopes.Read)]
    public IActionResult GetOrder(string id)
    {
        var order = new
        {
            id,
            status = "Paid",
            amount = 1000
        };

        return Ok(order);
    }

    /// <summary>建立新訂單（需要 orders:write）。</summary>
    [HttpPost]
    [Authorize(Policy = OrderScopes.Write)]
    public IActionResult CreateOrder([FromBody] CreateOrderRequest request)
    {
        var order = new
        {
            orderId = Guid.NewGuid().ToString("N"),
            request.ProductName,
            request.Amount,
            status = "Created"
        };

        return Ok(order);
    }

    /// <summary>修改訂單內容（需要 orders:write）。</summary>
    [HttpPut("{id}")]
    [Authorize(Policy = OrderScopes.Write)]
    public IActionResult UpdateOrder(string id, [FromBody] UpdateOrderRequest request)
    {
        var order = new
        {
            id,
            request.ProductName,
            request.Amount,
            status = "Updated"
        };

        return Ok(order);
    }

    /// <summary>取消訂單（需要 orders:cancel）。</summary>
    [HttpPost("{id}/cancel")]
    [Authorize(Policy = OrderScopes.Cancel)]
    public IActionResult CancelOrder(string id, [FromBody] CancelOrderRequest? request = null)
    {
        var order = new
        {
            id,
            status = "Cancelled",
            reason = request?.Reason ?? "Client requested cancellation"
        };

        return Ok(order);
    }

    /// <summary>申請／執行訂單退款（需要 orders:refund）。</summary>
    [HttpPost("{id}/refund")]
    [Authorize(Policy = OrderScopes.Refund)]
    public IActionResult RefundOrder(string id, [FromBody] RefundOrderRequest request)
    {
        var refund = new
        {
            orderId = id,
            refundId = Guid.NewGuid().ToString("N"),
            request.Amount,
            reason = request.Reason ?? "Client requested refund",
            status = "Refunded"
        };

        return Ok(refund);
    }
}

public record CreateOrderRequest(string ProductName, decimal Amount);

public record UpdateOrderRequest(string ProductName, decimal Amount);

public record CancelOrderRequest(string? Reason = null);

public record RefundOrderRequest(decimal Amount, string? Reason = null);
