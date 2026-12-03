using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;
using Contracts;
using Npgsql;

static void LogEvent(
    string level,string eventName,string? correlationId,string? messageId,
    string result,long durationMs,string? error=null)
{
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        timestamp=DateTimeOffset.UtcNow,
        level,
        component="NotificationConsumer",
        eventName,
        correlationId,
        messageId,
        result,
        durationMs,
        error
    }));
}

var brokerHost=Environment.GetEnvironmentVariable("BROKER_HOST")??"localhost";
var brokerPort=int.TryParse(Environment.GetEnvironmentVariable("BROKER_PORT"),out var configuredPort)?configuredPort:9100;
var pg=Environment.GetEnvironmentVariable("POSTGRES_CONNECTION")
    ?? throw new InvalidOperationException("POSTGRES_CONNECTION required");

while(true)
{
    try
    {
        using var client=new TcpClient();
        await client.ConnectAsync(brokerHost,brokerPort);
        await using var stream=client.GetStream();
        using var reader=new StreamReader(stream);
        await using var writer=new StreamWriter(stream){AutoFlush=true};

        await writer.WriteLineAsync(JsonSerializer.Serialize(new BrokerFrame
        {
            Type="SUBSCRIBE",Topic="orders.created",SubscriberId="notification-consumer"
        }));

        var suback=await reader.ReadLineAsync();
        if(string.IsNullOrWhiteSpace(suback)||JsonSerializer.Deserialize<BrokerFrame>(suback)?.Type!="SUBACK")
            throw new IOException("Custom broker did not acknowledge subscription.");

        LogEvent("info","consumer_started",null,null,"running",0);

        while(true)
        {
            var line=await reader.ReadLineAsync();
            if(string.IsNullOrWhiteSpace(line)) throw new IOException("Broker disconnected.");
            var frame=JsonSerializer.Deserialize<BrokerFrame>(line);
            if(frame?.Type!="MESSAGE"||string.IsNullOrWhiteSpace(frame.DeliveryId)) continue;

            var sw=Stopwatch.StartNew();
            OrderCreatedMessage? message=null;
            try
            {
                message=JsonSerializer.Deserialize<OrderCreatedMessage>(frame.Payload??"");
                if(message is null) throw new JsonException("Message payload is empty.");

                await using var db=new NpgsqlConnection(pg);
                await db.OpenAsync();
                await using var cmd=new NpgsqlCommand(
                    "insert into processed_messages(consumer_name,message_id,processed_at) values('notification',@id,now()) on conflict do nothing",db);
                cmd.Parameters.AddWithValue("id",message.MessageId);

                var inserted=await cmd.ExecuteNonQueryAsync();
                await writer.WriteLineAsync(JsonSerializer.Serialize(new BrokerFrame{Type="ACK",DeliveryId=frame.DeliveryId}));
                sw.Stop();

                LogEvent("info",inserted==1?"notification_sent":"duplicate",
                    message.CorrelationId,message.MessageId,
                    inserted==1?"success":"acknowledged_without_duplicate_effect",
                    sw.ElapsedMilliseconds);
            }
            catch(Exception ex)
            {
                sw.Stop();
                await writer.WriteLineAsync(JsonSerializer.Serialize(new BrokerFrame
                {
                    Type="NACK",DeliveryId=frame.DeliveryId,Reason=ex.Message
                }));
                LogEvent("error","processing_failed",
                    message?.CorrelationId??frame.CorrelationId,
                    message?.MessageId??frame.MessageId,
                    "nack_sent_to_broker",sw.ElapsedMilliseconds,ex.Message);
            }
        }
    }
    catch(Exception ex)
    {
        LogEvent("error","broker_connection_failed",null,null,"reconnecting",0,ex.Message);
        await Task.Delay(500);
    }
}
