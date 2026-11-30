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
    string? error=null)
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

var host=Environment.GetEnvironmentVariable("RABBITMQ_HOST")??"localhost";
var user=Environment.GetEnvironmentVariable("RABBITMQ_USER")??"guest";
var pass=Environment.GetEnvironmentVariable("RABBITMQ_PASSWORD")??"guest";
var pg=Environment.GetEnvironmentVariable("POSTGRES_CONNECTION")
    ?? throw new InvalidOperationException("POSTGRES_CONNECTION required");

var factory=new ConnectionFactory{HostName=host,UserName=user,Password=pass};
await using var conn=await factory.CreateConnectionAsync();
await using var ch=await conn.CreateChannelAsync();

await ch.ExchangeDeclareAsync("orders_exchange",ExchangeType.Fanout,true);
await ch.QueueDeclareAsync("notifications_queue",true,false,false);
await ch.QueueBindAsync("notifications_queue","orders_exchange","");
await ch.BasicQosAsync(0,1,false);

var consumer=new AsyncEventingBasicConsumer(ch);
consumer.ReceivedAsync+=async(sender,ea)=>
{
    var sw=Stopwatch.StartNew();
    OrderCreatedMessage? message=null;

    try
    {
        message=JsonSerializer.Deserialize<OrderCreatedMessage>(Encoding.UTF8.GetString(ea.Body.Span));
        if(message is null) throw new JsonException("Message body is empty.");

        await using var db=new NpgsqlConnection(pg);
        await db.OpenAsync();
        await using var cmd=new NpgsqlCommand(
            "insert into processed_messages(consumer_name,message_id,processed_at) values('notification',@id,now()) on conflict do nothing",db);
        cmd.Parameters.AddWithValue("id",message.MessageId);

        var inserted=await cmd.ExecuteNonQueryAsync();
        await ch.BasicAckAsync(ea.DeliveryTag,false);
        sw.Stop();

        LogEvent("info",inserted==1 ? "notification_sent" : "duplicate",
            message.CorrelationId,message.MessageId,
            inserted==1 ? "success" : "acknowledged_without_duplicate_effect",
            sw.ElapsedMilliseconds);
    }
    catch(Exception ex)
    {
        sw.Stop();
        LogEvent("error","processing_failed",
            message?.CorrelationId ?? ea.BasicProperties.CorrelationId,
            message?.MessageId ?? ea.BasicProperties.MessageId,
            "dead_lettered",
            sw.ElapsedMilliseconds,
            ex.Message);
        await ch.BasicNackAsync(ea.DeliveryTag,false,false);
    }
};

await ch.BasicConsumeAsync("notifications_queue",false,consumer);
LogEvent("info","consumer_started",null,null,"running",0);
await Task.Delay(Timeout.Infinite);
