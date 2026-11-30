using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Contracts;
using Npgsql;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

static void LogEvent(
    string level,
    string eventName,
    string? correlationId,
    string? messageId,
    string result,
    long durationMs,
    string? error=null,
    object? details=null)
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

var rabbitHost=Environment.GetEnvironmentVariable("RABBITMQ_HOST")??"localhost";
var rabbitUser=Environment.GetEnvironmentVariable("RABBITMQ_USER")??"guest";
var rabbitPass=Environment.GetEnvironmentVariable("RABBITMQ_PASSWORD")??"guest";
var pg=Environment.GetEnvironmentVariable("POSTGRES_CONNECTION")
    ?? throw new InvalidOperationException("POSTGRES_CONNECTION required");

var factory=new ConnectionFactory{HostName=rabbitHost,UserName=rabbitUser,Password=rabbitPass};
await using var conn=await factory.CreateConnectionAsync();
await using var ch=await conn.CreateChannelAsync();

await ch.ExchangeDeclareAsync("orders_exchange",ExchangeType.Fanout,true);
await ch.ExchangeDeclareAsync("orders_dlx",ExchangeType.Fanout,true);
await ch.QueueDeclareAsync("orders_dlq",true,false,false);
await ch.QueueBindAsync("orders_dlq","orders_dlx","");

var queueArgs=new Dictionary<string,object?>{{"x-dead-letter-exchange","orders_dlx"}};
await ch.QueueDeclareAsync("orders_queue",true,false,false,queueArgs);
await ch.QueueBindAsync("orders_queue","orders_exchange","");
await ch.BasicQosAsync(0,1,false);

var retries=new ConcurrentDictionary<string,int>();
const int maxRetries=3;

var consumer=new AsyncEventingBasicConsumer(ch);
consumer.ReceivedAsync+=async(sender,ea)=>
{
    var sw=Stopwatch.StartNew();
    OrderCreatedMessage? message=null;

    try
    {
        try
        {
            message=JsonSerializer.Deserialize<OrderCreatedMessage>(Encoding.UTF8.GetString(ea.Body.Span));
            if(message is null) throw new JsonException("Message body is empty.");
        }
        catch(Exception ex)
        {
            sw.Stop();
            LogEvent("error","invalid_message",ea.BasicProperties.CorrelationId,ea.BasicProperties.MessageId,
                "dead_lettered",sw.ElapsedMilliseconds,ex.Message);
            await ch.BasicNackAsync(ea.DeliveryTag,false,false);
            return;
        }

        LogEvent("info","received",message.CorrelationId,message.MessageId,"received",
            sw.ElapsedMilliseconds,details:new{message.MessageType,message.SchemaVersion,message.OrderId,message.SequenceNumber,ea.Redelivered});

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
                sw.Stop();
                LogEvent("info","duplicate",message.CorrelationId,message.MessageId,
                    "acknowledged_without_duplicate_effect",sw.ElapsedMilliseconds);
                await ch.BasicAckAsync(ea.DeliveryTag,false);
                return;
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
                "waiting_before_ack",sw.ElapsedMilliseconds,details:new{windowSeconds=10});
            await Task.Delay(10000);
        }

        await ch.BasicAckAsync(ea.DeliveryTag,false);
        retries.TryRemove(message.MessageId,out _);
        sw.Stop();
        LogEvent("info","acknowledged",message.CorrelationId,message.MessageId,
            "success",sw.ElapsedMilliseconds);
    }
    catch(Exception ex)
    {
        sw.Stop();
        var id=message?.MessageId ?? ea.BasicProperties.MessageId ?? "unknown";
        var correlation=message?.CorrelationId ?? ea.BasicProperties.CorrelationId;
        var attempt=retries.AddOrUpdate(id,1,(_,value)=>value+1);
        var requeue=attempt<maxRetries;

        LogEvent("error","processing_failed",correlation,id,
            requeue ? "retry_scheduled" : "dead_lettered",
            sw.ElapsedMilliseconds,ex.Message,
            new{attempt,maxRetries});

        if(!requeue) retries.TryRemove(id,out _);
        await ch.BasicNackAsync(ea.DeliveryTag,false,requeue);
    }
};

await ch.BasicConsumeAsync("orders_queue",false,consumer);
LogEvent("info","consumer_started",null,null,"running",0);
await Task.Delay(Timeout.Infinite);
