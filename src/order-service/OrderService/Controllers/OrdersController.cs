using System.Text.Json;
using Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OrderService.Data;
using OrderService.Models;

namespace OrderService.Controllers;

[ApiController]
[Route("api/v1/orders")]
public sealed class OrdersController(OrderDbContext db, ILogger<OrdersController> logger) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<OrderResponse>>> GetAll(CancellationToken cancellationToken)
    {
        var items = await db.Orders.AsNoTracking().OrderBy(x => x.Id)
            .Select(x => new OrderResponse(x.Id, x.Product, x.Quantity, x.CreatedAt, "1.0"))
            .ToListAsync(cancellationToken);
        Response.Headers["X-Schema-Version"] = "1.0";
        return Ok(items);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<OrderResponse>> GetById(int id, CancellationToken cancellationToken)
    {
        var item = await db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (item is null) return NotFound();
        Response.Headers["X-Schema-Version"] = "1.0";
        return Ok(ToResponse(item));
    }

    [HttpPost]
    public async Task<ActionResult<OrderResponse>> Create(
        [FromBody] CreateOrderRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromHeader(Name = "X-Correlation-Id")] string? correlationId,
        [FromHeader(Name = "X-Simulate-Lost-Response")] bool simulateLostResponse,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            return BadRequest("Idempotency-Key is required.");

        correlationId ??= Guid.NewGuid().ToString("N");
        using var scope = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId });

        var existing = await db.IdempotencyRecords.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == idempotencyKey, cancellationToken);
        if (existing is not null)
        {
            Response.Headers["X-Idempotent-Replay"] = "true";
            return Ok(JsonSerializer.Deserialize<OrderResponse>(existing.ResponseJson));
        }

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var order = new Order { Product = request.Product, Quantity = request.Quantity };
        db.Orders.Add(order);
        await db.SaveChangesAsync(cancellationToken);
        var response = ToResponse(order);
        db.IdempotencyRecords.Add(new IdempotencyRecord
        {
            Key = idempotencyKey,
            OrderId = order.Id,
            ResponseJson = JsonSerializer.Serialize(response)
        });
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        logger.LogInformation("Order {OrderId} committed for idempotency key {IdempotencyKey}", order.Id, idempotencyKey);

        if (simulateLostResponse)
        {
            logger.LogWarning("Simulating lost response after commit for order {OrderId}", order.Id);
            await Task.Delay(TimeSpan.FromSeconds(5));
        }

        Response.Headers["X-Schema-Version"] = "1.0";
        return CreatedAtAction(nameof(GetById), new { id = order.Id }, response);
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<OrderResponse>> Update(int id, UpdateOrderRequest request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (order is null) return NotFound();
        order.Product = request.Product;
        order.Quantity = request.Quantity;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(order));
    }

    private static OrderResponse ToResponse(Order x) => new(x.Id, x.Product, x.Quantity, x.CreatedAt, "1.0");
}
