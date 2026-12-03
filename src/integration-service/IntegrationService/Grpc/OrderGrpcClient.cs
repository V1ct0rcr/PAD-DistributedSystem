using Grpc.Core;
using Grpc.Net.Client;
using Pad.Ordering.V1;

namespace IntegrationService.Grpc;

public sealed class OrderGrpcClient(IConfiguration configuration,ILogger<OrderGrpcClient> logger)
{
    private readonly string _address=configuration["ORDER_GRPC_URL"]??"http://localhost:8081";

    public async Task<OrderReply> CreateAsync(string product,int quantity,string correlationId,string idempotencyKey,TimeSpan remaining,CancellationToken cancellationToken)
    {
        using var channel=GrpcChannel.ForAddress(_address);
        var client=new OrderRpc.OrderRpcClient(channel);
        var deadline=DateTime.UtcNow.Add(remaining);
        var request=new CreateOrderRequest
        {
            Product=product,
            Quantity=quantity,
            CorrelationId=correlationId,
            IdempotencyKey=idempotencyKey,
            SchemaVersion="1.0"
        };

        logger.LogInformation("Calling gRPC CreateOrder with deadline {Deadline:o}, correlation {CorrelationId}",deadline,correlationId);
        return await client.CreateOrderAsync(request,deadline:deadline,cancellationToken:cancellationToken);
    }

    public async Task<OrderReply> GetAsync(int id,string correlationId,TimeSpan remaining,CancellationToken cancellationToken)
    {
        using var channel=GrpcChannel.ForAddress(_address);
        var client=new OrderRpc.OrderRpcClient(channel);
        return await client.GetOrderAsync(new GetOrderRequest
        {
            Id=id,
            CorrelationId=correlationId,
            SchemaVersion="1.0"
        },deadline:DateTime.UtcNow.Add(remaining),cancellationToken:cancellationToken);
    }
}
