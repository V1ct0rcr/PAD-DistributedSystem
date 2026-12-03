using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;
using Contracts;
using Npgsql;

static void LogEvent(
    string level,string eventName,string? correlationId,string? messageId,
    string result,long durationMs,string? error=null,object? details=null)
{
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        timestamp=DateTimeOffset.UtcNow,
        level,
        component="OrderConsumer",
        eventName,
        correlationId,
        messageId,
        result,
        durationMs,
        error,
        details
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
            Type="SUBSCRIBE",Topic="orders.created",SubscriberId="order-consumer"
        }));

        var suback=await reader.ReadLineAsync();
        if(string.IsNullOrWhiteSpace(suback)||JsonSerializer.Deserialize<BrokerFrame>(suback)?.Type!="SUBACK")
            throw new IOException("Custom broker did not acknowledge subscription.");

        LogEvent("info","consumer_started",null,null,"running",0,details:new{brokerHost,brokerPort,topic="orders.created"});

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

                LogEvent("info","received",message.CorrelationId,message.MessageId,"received",sw.ElapsedMilliseconds,
                    details:new{message.MessageType,message.SchemaVersion,message.OrderId,message.SequenceNumber,frame.Attempt,frame.MaxAttempts});

                if(message.OrderId==9001)
                    throw new InvalidOperationException("Injected poison-message failure.");

                await using var db=new NpgsqlConnection(pg);
                await db.OpenAsync();
                await using var tx=await db.BeginTransactionAsync();

                await using(var check=new NpgsqlCommand(
                    "select 1 from processed_messages where consumer_name='order' and message_id=@id",db,tx))
                {
                    check.Parameters.AddWithValue("id",message.MessageId);
                    if(await check.ExecuteScalarAsync() is not null)
                    {
                        await tx.RollbackAsync();
                        await AckAsync(writer,frame.DeliveryId);
                        sw.Stop();
                        LogEvent("info","duplicate",message.CorrelationId,message.MessageId,
                            "acknowledged_without_duplicate_effect",sw.ElapsedMilliseconds);
                        continue;
                    }
                }

                await using(var upsert=new NpgsqlCommand(
                    "insert into orders(id,product,quantity,created_at) values(@id,@p,@q,now()) on conflict(id) do update set product=excluded.product, quantity=excluded.quantity",db,tx))
                {
                    upsert.Parameters.AddWithValue("id",message.OrderId);
                    upsert.Parameters.AddWithValue("p",message.Product);
                    upsert.Parameters.AddWithValue("q",message.Quantity);
                    await upsert.ExecuteNonQueryAsync();
                }

                await using(var mark=new NpgsqlCommand(
                    "insert into processed_messages(consumer_name,message_id,processed_at) values('order',@id,now())",db,tx))
                {
                    mark.Parameters.AddWithValue("id",message.MessageId);
                    await mark.ExecuteNonQueryAsync();
                }

                await tx.CommitAsync();

                LogEvent("info","local_effect_committed",message.CorrelationId,message.MessageId,
                    "committed",sw.ElapsedMilliseconds,details:new{message.OrderId});

                if(message.OrderId==9002)
                {
                    LogEvent("warning","crash_window",message.CorrelationId,message.MessageId,
                        "crashing_before_ack",sw.ElapsedMilliseconds);
                    Environment.FailFast("Injected crash after local effect and before ACK.");
                }

                await AckAsync(writer,frame.DeliveryId);
                sw.Stop();
                LogEvent("info","acknowledged",message.CorrelationId,message.MessageId,"success",sw.ElapsedMilliseconds);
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
                    "nack_sent_to_broker",sw.ElapsedMilliseconds,ex.Message,
                    new{frame.Attempt,frame.MaxAttempts});
            }
        }
    }
    catch(Exception ex)
    {
        LogEvent("error","broker_connection_failed",null,null,"reconnecting",0,ex.Message);
        await Task.Delay(500);
    }
}

static Task AckAsync(StreamWriter writer,string deliveryId) =>
    writer.WriteLineAsync(JsonSerializer.Serialize(new BrokerFrame{Type="ACK",DeliveryId=deliveryId}));
