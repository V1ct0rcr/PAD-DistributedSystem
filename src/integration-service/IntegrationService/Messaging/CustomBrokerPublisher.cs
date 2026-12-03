using System.Net.Sockets;
using System.Text.Json;
using Contracts;

namespace IntegrationService.Messaging;

public sealed class CustomBrokerPublisher(IConfiguration configuration,ILogger<CustomBrokerPublisher> logger)
{
    private readonly string _host=configuration["BROKER_HOST"]??"localhost";
    private readonly int _port=int.TryParse(configuration["BROKER_PORT"],out var p) ? p : 9100;

    public async Task PublishAsync(string topic,OrderCreatedMessage message,CancellationToken cancellationToken)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));

        using var client=new TcpClient();
        await client.ConnectAsync(_host,_port,timeout.Token);
        await using var stream=client.GetStream();
        using var reader=new StreamReader(stream);
        await using var writer=new StreamWriter(stream){AutoFlush=true};

        var frame=new BrokerFrame
        {
            Type="PUBLISH",
            Topic=topic,
            MessageId=message.MessageId,
            CorrelationId=message.CorrelationId,
            Payload=JsonSerializer.Serialize(message),
            SchemaVersion=message.SchemaVersion,
            OccurredAt=message.OccurredAt
        };

        await writer.WriteLineAsync(JsonSerializer.Serialize(frame));
        var line=await reader.ReadLineAsync(timeout.Token);
        var ack=string.IsNullOrWhiteSpace(line) ? null : JsonSerializer.Deserialize<BrokerFrame>(line);
        if(ack?.Type!="PUBACK")
            throw new IOException($"Custom broker rejected publish: {ack?.Reason ?? "empty response"}");

        logger.LogInformation("Custom broker PUBACK for {MessageId} on topic {Topic}: {Reason}",message.MessageId,topic,ack.Reason);
    }

    public async Task<bool> PingAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(1));
            using var client=new TcpClient();
            await client.ConnectAsync(_host,_port,timeout.Token);
            await using var stream=client.GetStream();
            using var reader=new StreamReader(stream);
            await using var writer=new StreamWriter(stream){AutoFlush=true};
            await writer.WriteLineAsync(JsonSerializer.Serialize(new BrokerFrame{Type="STATS"}));
            var line=await reader.ReadLineAsync(timeout.Token);
            return !string.IsNullOrWhiteSpace(line) && JsonSerializer.Deserialize<BrokerFrame>(line)?.Type=="STATS";
        }
        catch { return false; }
    }
}
