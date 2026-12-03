using System.Text.Json;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OrderService.Data;
using OrderService.Models;
using Pad.Ordering.V1;
using Contracts;

namespace OrderService.Grpc;

public sealed class OrderGrpcService(OrderDbContext db,ILogger<OrderGrpcService> logger) : OrderRpc.OrderRpcBase
{
    public override async Task<OrderReply> GetOrder(GetOrderRequest request,ServerCallContext context)
    {
        var order=await db.Orders.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==request.Id,context.CancellationToken);
        if(order is null) throw new RpcException(new Status(StatusCode.NotFound,"Order not found."));
        return ToReply(order,false);
    }

    public override async Task<OrderReply> CreateOrder(Pad.Ordering.V1.CreateOrderRequest request,ServerCallContext context)
    {
        if(string.IsNullOrWhiteSpace(request.IdempotencyKey))
            throw new RpcException(new Status(StatusCode.InvalidArgument,"idempotency_key is required."));

        var existing=await db.IdempotencyRecords.AsNoTracking()
            .FirstOrDefaultAsync(x=>x.Key==request.IdempotencyKey,context.CancellationToken);

        if(existing is not null)
            return ExistingReply(existing,request);

        await using var tx=await db.Database.BeginTransactionAsync(context.CancellationToken);
        try
        {
            var order=new Order{Product=request.Product,Quantity=request.Quantity};
            db.Orders.Add(order);
            await db.SaveChangesAsync(context.CancellationToken);

            var response=new OrderResponse(order.Id,order.Product,order.Quantity,order.CreatedAt,"1.0");
            db.IdempotencyRecords.Add(new IdempotencyRecord
            {
                Key=request.IdempotencyKey,
                OrderId=order.Id,
                ResponseJson=JsonSerializer.Serialize(response)
            });
            await db.SaveChangesAsync(context.CancellationToken);
            await tx.CommitAsync(context.CancellationToken);

            logger.LogInformation("gRPC order {OrderId} committed, key {Key}, correlation {CorrelationId}",order.Id,request.IdempotencyKey,request.CorrelationId);
            return ToReply(order,false);
        }
        catch(DbUpdateException ex) when(ex.InnerException is PostgresException pg && pg.SqlState==PostgresErrorCodes.UniqueViolation)
        {
            await tx.RollbackAsync(context.CancellationToken);
            db.ChangeTracker.Clear();
            var winner=await db.IdempotencyRecords.AsNoTracking()
                .FirstAsync(x=>x.Key==request.IdempotencyKey,context.CancellationToken);
            return ExistingReply(winner,request);
        }
    }

    private static OrderReply ExistingReply(IdempotencyRecord record,Pad.Ordering.V1.CreateOrderRequest request)
    {
        var existing=JsonSerializer.Deserialize<OrderResponse>(record.ResponseJson)
            ?? throw new RpcException(new Status(StatusCode.Internal,"Stored idempotency result is invalid."));

        if(!string.Equals(existing.Product,request.Product,StringComparison.Ordinal)||existing.Quantity!=request.Quantity)
            throw new RpcException(new Status(StatusCode.AlreadyExists,"Idempotency key is already bound to a different request."));

        return new OrderReply
        {
            Id=existing.Id,
            Product=existing.Product,
            Quantity=existing.Quantity,
            CreatedAtUtc=existing.CreatedAt.UtcDateTime.ToString("O"),
            SchemaVersion=existing.SchemaVersion,
            IdempotentReplay=true
        };
    }

    private static OrderReply ToReply(Order order,bool replay) => new()
    {
        Id=order.Id,
        Product=order.Product,
        Quantity=order.Quantity,
        CreatedAtUtc=order.CreatedAt.UtcDateTime.ToString("O"),
        SchemaVersion="1.0",
        IdempotentReplay=replay
    };
}
