using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Contracts;
using Npgsql;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

var rabbitHost=Environment.GetEnvironmentVariable("RABBITMQ_HOST")??"localhost";
var rabbitUser=Environment.GetEnvironmentVariable("RABBITMQ_USER")??"guest";
var rabbitPass=Environment.GetEnvironmentVariable("RABBITMQ_PASSWORD")??"guest";
var pg=Environment.GetEnvironmentVariable("POSTGRES_CONNECTION")??throw new InvalidOperationException("POSTGRES_CONNECTION required");
var f=new ConnectionFactory{HostName=rabbitHost,UserName=rabbitUser,Password=rabbitPass};
await using var conn=await f.CreateConnectionAsync(); await using var ch=await conn.CreateChannelAsync();
await ch.ExchangeDeclareAsync("orders_exchange",ExchangeType.Fanout,true);
await ch.ExchangeDeclareAsync("orders_dlx",ExchangeType.Fanout,true);
await ch.QueueDeclareAsync("orders_dlq",true,false,false); await ch.QueueBindAsync("orders_dlq","orders_dlx","");
var queueArgs=new Dictionary<string,object?>{{"x-dead-letter-exchange","orders_dlx"}};
await ch.QueueDeclareAsync("orders_queue",true,false,false,queueArgs); await ch.QueueBindAsync("orders_queue","orders_exchange","");
await ch.BasicQosAsync(0,1,false);
var retries=new ConcurrentDictionary<string,int>(); const int maxRetries=3;
var consumer=new AsyncEventingBasicConsumer(ch);
consumer.ReceivedAsync+=async(sender,ea)=>
{
    OrderCreatedMessage? m=null;
    try { m=JsonSerializer.Deserialize<OrderCreatedMessage>(Encoding.UTF8.GetString(ea.Body.Span)); if(m is null) throw new JsonException(); }
    catch { await ch.BasicNackAsync(ea.DeliveryTag,false,false); return; }
    Console.WriteLine(JsonSerializer.Serialize(new{level="info",eventName="received",consumer="order",m.MessageId,m.CorrelationId,m.OrderId,m.SequenceNumber,ea.Redelivered}));
    if(m.OrderId==9001)
    {
        var n=retries.AddOrUpdate(m.MessageId,1,(_,v)=>v+1); if(n<maxRetries){await ch.BasicNackAsync(ea.DeliveryTag,false,true);return;} retries.TryRemove(m.MessageId,out _); await ch.BasicNackAsync(ea.DeliveryTag,false,false); return;
    }
    await using var db=new NpgsqlConnection(pg); await db.OpenAsync(); await using var tx=await db.BeginTransactionAsync();
    await using(var check=new NpgsqlCommand("select 1 from processed_messages where consumer_name='order' and message_id=@id",db,tx)){check.Parameters.AddWithValue("id",m.MessageId); if(await check.ExecuteScalarAsync() is not null){await tx.RollbackAsync(); await ch.BasicAckAsync(ea.DeliveryTag,false); Console.WriteLine(JsonSerializer.Serialize(new{level="info",eventName="duplicate",m.MessageId,m.CorrelationId}));return;}}
    await using(var upsert=new NpgsqlCommand("insert into orders(id,product,quantity,created_at) values(@id,@p,@q,now()) on conflict(id) do update set product=excluded.product, quantity=excluded.quantity",db,tx)){upsert.Parameters.AddWithValue("id",m.OrderId);upsert.Parameters.AddWithValue("p",m.Product);upsert.Parameters.AddWithValue("q",m.Quantity);await upsert.ExecuteNonQueryAsync();}
    await using(var mark=new NpgsqlCommand("insert into processed_messages(consumer_name,message_id,processed_at) values('order',@id,now())",db,tx)){mark.Parameters.AddWithValue("id",m.MessageId);await mark.ExecuteNonQueryAsync();}
    await tx.CommitAsync();
    Console.WriteLine(JsonSerializer.Serialize(new{level="info",eventName="local_effect_committed",m.MessageId,m.CorrelationId,m.OrderId}));
    if(m.OrderId==9002){Console.WriteLine("CRASH WINDOW: stop this consumer now, before ACK (10 seconds).");await Task.Delay(10000);}
    await ch.BasicAckAsync(ea.DeliveryTag,false);
};
await ch.BasicConsumeAsync("orders_queue",false,consumer); Console.WriteLine("OrderConsumer running"); await Task.Delay(Timeout.Infinite);
