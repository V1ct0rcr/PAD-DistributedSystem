using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OrderService.Data;
using OrderService.Models;
using OrderService.Messaging;

namespace OrderService.Controllers;

[ApiController]
[Route("api/v1/orders")]
public sealed class OrdersController(OrderDbContext db, CustomBrokerPublisher broker, ILogger<OrdersController> logger) : ControllerBase
{
    [HttpGet]
    [Produces("application/json","application/xml")]
    public async Task<ActionResult<IReadOnlyList<OrderResponse>>> GetAll(CancellationToken cancellationToken)
    {
        var entities=await db.Orders.AsNoTracking().OrderBy(x=>x.Id).ToListAsync(cancellationToken);
        var items=entities.Select(ToResponse).ToList();
        var lastModified=entities.Count==0 ? DateTimeOffset.UnixEpoch : entities.Max(x=>x.UpdatedAt);
        var etag=MakeEtag($"orders:{entities.Count}:{lastModified.UtcTicks}:{string.Join(',',entities.Select(x=>$"{x.Id}:{x.Quantity}:{x.Product}"))}");
        ApplyValidators(etag,lastModified);
        if(IsNotModified(etag,lastModified)) return StatusCode(StatusCodes.Status304NotModified);

        Response.Headers["X-Schema-Version"]="1.0";
        return Ok(items);
    }

    [HttpGet("{id:int}")]
    [Produces("application/json","application/xml")]
    public async Task<ActionResult<OrderResponse>> GetById(int id,CancellationToken cancellationToken)
    {
        var item=await db.Orders.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id,cancellationToken);
        if(item is null) return NotFound();

        var etag=MakeEtag($"order:{item.Id}:{item.Product}:{item.Quantity}:{item.UpdatedAt.UtcTicks}");
        ApplyValidators(etag,item.UpdatedAt);
        if(IsNotModified(etag,item.UpdatedAt)) return StatusCode(StatusCodes.Status304NotModified);

        Response.Headers["X-Schema-Version"]="1.0";
        return Ok(ToResponse(item));
    }

    [HttpPost]
    [Consumes("application/json","application/xml")]
    [Produces("application/json","application/xml")]
    public async Task<ActionResult<OrderResponse>> Create(
        [FromBody] CreateOrderRequest request,
        [FromHeader(Name="Idempotency-Key")] string? idempotencyKey,
        [FromHeader(Name="X-Correlation-Id")] string? correlationId,
        [FromHeader(Name="X-Simulate-Lost-Response")] bool simulateLostResponse,
        CancellationToken cancellationToken)
    {
        if(string.IsNullOrWhiteSpace(idempotencyKey))
            return BadRequest("Idempotency-Key is required.");

        correlationId??=Guid.NewGuid().ToString("N");
        using var scope=logger.BeginScope(new Dictionary<string,object>{{"CorrelationId",correlationId}});

        var existing=await db.IdempotencyRecords.AsNoTracking()
            .FirstOrDefaultAsync(x=>x.Key==idempotencyKey,cancellationToken);
        if(existing is not null) return await ReplayAsync(existing,request,correlationId,cancellationToken);

        await using var tx=await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var now=DateTimeOffset.UtcNow;
            var order=new Order{Product=request.Product,Quantity=request.Quantity,CreatedAt=now,UpdatedAt=now};
            db.Orders.Add(order);
            await db.SaveChangesAsync(cancellationToken);

            var response=ToResponse(order);
            db.IdempotencyRecords.Add(new IdempotencyRecord
            {
                Key=idempotencyKey,
                OrderId=order.Id,
                ResponseJson=JsonSerializer.Serialize(response)
            });
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            logger.LogInformation("Order {OrderId} committed for idempotency key {IdempotencyKey}",order.Id,idempotencyKey);

            if(!await TryPublishAsync(response,correlationId,cancellationToken))
                return StatusCode(503,new{error="Order committed, but broker is temporarily unavailable.",correlationId});

            if(simulateLostResponse)
            {
                logger.LogWarning("Simulating lost response after commit for order {OrderId}",order.Id);
                await Task.Delay(TimeSpan.FromSeconds(5),CancellationToken.None);
            }

            Response.Headers["X-Schema-Version"]="1.0";
            return CreatedAtAction(nameof(GetById),new{id=order.Id},response);
        }
        catch(DbUpdateException ex) when(ex.InnerException is PostgresException pg && pg.SqlState==PostgresErrorCodes.UniqueViolation)
        {
            await tx.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            var winner=await db.IdempotencyRecords.AsNoTracking()
                .FirstAsync(x=>x.Key==idempotencyKey,cancellationToken);
            return await ReplayAsync(winner,request,correlationId,cancellationToken);
        }
    }

    [HttpPut("{id:int}")]
    [Consumes("application/json","application/xml")]
    [Produces("application/json","application/xml")]
    public async Task<ActionResult<OrderResponse>> Update(int id,UpdateOrderRequest request,CancellationToken cancellationToken)
    {
        var order=await db.Orders.FirstOrDefaultAsync(x=>x.Id==id,cancellationToken);
        if(order is null) return NotFound();
        order.Product=request.Product;
        order.Quantity=request.Quantity;
        order.UpdatedAt=DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(order));
    }

    private async Task<ActionResult<OrderResponse>> ReplayAsync(
        IdempotencyRecord existing,
        CreateOrderRequest request,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var saved=JsonSerializer.Deserialize<OrderResponse>(existing.ResponseJson);
        if(saved is null) return StatusCode(500,"Stored idempotency response is invalid.");
        if(!string.Equals(saved.Product,request.Product,StringComparison.Ordinal)||saved.Quantity!=request.Quantity)
            return Conflict(new{error="Idempotency-Key is already associated with a different request."});

        // Re-publish the deterministic event on a replay. If the first response was
        // lost after DB commit but before broker publish, the same client retry can
        // restore the DB -> broker part of the flow. Consumers deduplicate by messageId.
        if(!await TryPublishAsync(saved,correlationId,cancellationToken))
            return StatusCode(503,new{error="Order exists, but broker is temporarily unavailable.",correlationId});

        Response.Headers["X-Idempotent-Replay"]="true";
        return Ok(saved);
    }

    private async Task<bool> TryPublishAsync(
        OrderResponse order,
        string correlationId,
        CancellationToken cancellationToken)
    {
        try
        {
            await broker.PublishOrderCreatedAsync(
                order.Id,order.Product,order.Quantity,order.CreatedAt,correlationId,cancellationToken);
            return true;
        }
        catch(OperationCanceledException) when(cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch(Exception ex)
        {
            logger.LogError(ex,
                "Could not publish OrderCreated for order {OrderId}, correlation {CorrelationId}",
                order.Id,correlationId);
            return false;
        }
    }

    private bool IsNotModified(string etag,DateTimeOffset lastModified)
    {
        var ifNoneMatch=Request.Headers.IfNoneMatch.ToString();
        if(!string.IsNullOrWhiteSpace(ifNoneMatch) && ifNoneMatch.Split(',').Select(x=>x.Trim()).Contains(etag))
            return true;

        var sinceRaw=Request.Headers.IfModifiedSince.ToString();
        return DateTimeOffset.TryParse(sinceRaw,out var since)
            && lastModified.ToUniversalTime()<=since.ToUniversalTime().AddSeconds(1);
    }

    private void ApplyValidators(string etag,DateTimeOffset lastModified)
    {
        Response.Headers.ETag=etag;
        Response.Headers.LastModified=lastModified.UtcDateTime.ToString("R");
    }

    private static string MakeEtag(string source)
    {
        var bytes=SHA256.HashData(Encoding.UTF8.GetBytes(source));
        return $"\"{Convert.ToHexString(bytes[..8]).ToLowerInvariant()}\"";
    }

    private static OrderResponse ToResponse(Order x)=>new(x.Id,x.Product,x.Quantity,x.CreatedAt,"1.0");
}
