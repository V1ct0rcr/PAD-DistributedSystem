using System.Net.Sockets;
using System.Text.Json;
using Contracts;

namespace OrderService.Messaging;

public sealed class CustomBrokerPublisher(IConfiguration configuration,ILogger<CustomBrokerPublisher> logger)
{
    private readonly string _host=configuration["BROKER_HOST"]??"custom-broker";
    private readonly int _port=int.TryParse(configuration["BROKER_PORT"],out var p)?p:9100;

    public async Task PublishOrderCreatedAsync(
        int orderId,
        string product,
        int quantity,
        DateTimeOffset occurredAt,
        string correlationId,
        CancellationToken cancellationToken)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));

        using var client=new TcpClient();
        await client.ConnectAsync(_host,_port,timeout.Token);
        await using var stream=client.GetStream();
        using var reader=new StreamReader(stream);
        await using var writer=new StreamWriter(stream){AutoFlush=true};

        var message=new OrderCreatedMessage(
            $"order-created-{orderId}",
            correlationId,
            "OrderCreated",
            "1.0",
            occurredAt.ToUniversalTime(),
            orderId,
            product,
            quantity,
            1);

        var frame=new BrokerFrame
        {
            Type="PUBLISH",
            Topic="orders.created",
            MessageId=message.MessageId,
            CorrelationId=correlationId,
            Payload=JsonSerializer.Serialize(message),
            SchemaVersion=message.SchemaVersion,
            OccurredAt=message.OccurredAt
        };

        await writer.WriteLineAsync(JsonSerializer.Serialize(frame));
        var line=await reader.ReadLineAsync(timeout.Token);
        var ack=string.IsNullOrWhiteSpace(line)?null:JsonSerializer.Deserialize<BrokerFrame>(line);
        if(ack?.Type!="PUBACK")
            throw new IOException($"Custom broker rejected order event: {ack?.Reason ?? "empty response"}");

        logger.LogInformation(
            "Published OrderCreated for order {OrderId} to custom broker, correlation {CorrelationId}",
            orderId,correlationId);
    }
}
