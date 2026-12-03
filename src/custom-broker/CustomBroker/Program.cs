using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Contracts;

var port=int.TryParse(Environment.GetEnvironmentVariable("BROKER_PORT"),out var configuredPort) ? configuredPort : 9100;
var statePath=Environment.GetEnvironmentVariable("BROKER_STATE_PATH") ?? "/data/broker-state.json";
var maxAttempts=int.TryParse(Environment.GetEnvironmentVariable("BROKER_MAX_ATTEMPTS"),out var configuredAttempts) ? configuredAttempts : 3;
var baseBackoffMs=int.TryParse(Environment.GetEnvironmentVariable("BROKER_BACKOFF_MS"),out var configuredBackoff) ? configuredBackoff : 250;
var configuredSubscriptions=(Environment.GetEnvironmentVariable("BROKER_SUBSCRIPTIONS") ?? "orders.created:order-consumer,notification-consumer")
    .Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);

var store=new BrokerStore(statePath,maxAttempts,baseBackoffMs);
await store.LoadAsync();

foreach(var spec in configuredSubscriptions)
{
    var pair=spec.Split(':',2);
    if(pair.Length!=2) continue;
    foreach(var subscriber in pair[1].Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        await store.EnsureSubscriptionAsync(pair[0],subscriber);
}

var listener=new TcpListener(IPAddress.Any,port);
listener.Start();
Log("broker_started","running",new{port,statePath,maxAttempts,baseBackoffMs,transport="TCP",protocol="JSON-lines-v1"});

while(true)
{
    var client=await listener.AcceptTcpClientAsync();
    _=Task.Run(()=>HandleClientAsync(client,store));
}

static async Task HandleClientAsync(TcpClient client,BrokerStore store)
{
    try
    {
        using(client)
        {
            client.NoDelay=true;
            await using var stream=client.GetStream();
            using var reader=new StreamReader(stream);
            await using var writer=new StreamWriter(stream){AutoFlush=true};

            using var helloTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var firstLine=await reader.ReadLineAsync(helloTimeout.Token);
            if(string.IsNullOrWhiteSpace(firstLine)) return;

            var first=JsonSerializer.Deserialize<BrokerFrame>(firstLine);
            if(first is null)
            {
                await WriteAsync(writer,new BrokerFrame{Type="ERROR",Reason="INVALID_JSON"});
                return;
            }

            if(first.Type.Equals("PUBLISH",StringComparison.OrdinalIgnoreCase))
            {
                if(string.IsNullOrWhiteSpace(first.Topic)||string.IsNullOrWhiteSpace(first.MessageId)||
                   string.IsNullOrWhiteSpace(first.CorrelationId)||string.IsNullOrWhiteSpace(first.Payload))
                {
                    await WriteAsync(writer,new BrokerFrame{Type="ERROR",Reason="INVALID_PUBLISH"});
                    return;
                }

                var count=await store.PublishAsync(first);
                await WriteAsync(writer,new BrokerFrame
                {
                    Type="PUBACK",Topic=first.Topic,MessageId=first.MessageId,
                    CorrelationId=first.CorrelationId,Reason=$"routed:{count}"
                });
                Log("publish","accepted",new{first.Topic,first.MessageId,first.CorrelationId,subscriberCount=count});
                return;
            }

            if(first.Type.Equals("SUBSCRIBE",StringComparison.OrdinalIgnoreCase))
            {
                if(string.IsNullOrWhiteSpace(first.Topic)||string.IsNullOrWhiteSpace(first.SubscriberId))
                {
                    await WriteAsync(writer,new BrokerFrame{Type="ERROR",Reason="INVALID_SUBSCRIBE"});
                    return;
                }

                await store.EnsureSubscriptionAsync(first.Topic,first.SubscriberId);
                await WriteAsync(writer,new BrokerFrame{Type="SUBACK",Topic=first.Topic,SubscriberId=first.SubscriberId});
                Log("subscribe","accepted",new{first.Topic,first.SubscriberId});

                while(client.Connected)
                {
                    var delivery=await store.GetNextDueAsync(first.Topic,first.SubscriberId);
                    if(delivery is null)
                    {
                        await Task.Delay(100);
                        continue;
                    }

                    var attempt=await store.MarkAttemptAsync(delivery.DeliveryId);
                    if(attempt>store.MaxAttempts)
                    {
                        await store.MoveToDlqAsync(delivery.DeliveryId,"retry_limit_exceeded");
                        continue;
                    }

                    await WriteAsync(writer,new BrokerFrame
                    {
                        Type="MESSAGE",Topic=delivery.Topic,SubscriberId=delivery.SubscriberId,
                        DeliveryId=delivery.DeliveryId,MessageId=delivery.MessageId,
                        CorrelationId=delivery.CorrelationId,Payload=delivery.Payload,
                        Attempt=attempt,MaxAttempts=store.MaxAttempts,SchemaVersion=delivery.SchemaVersion,
                        OccurredAt=delivery.OccurredAt
                    });

                    try
                    {
                        using var ackTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                        var ackLine=await reader.ReadLineAsync(ackTimeout.Token);
                        if(string.IsNullOrWhiteSpace(ackLine))
                            throw new IOException("Subscriber disconnected before ACK.");

                        var ack=JsonSerializer.Deserialize<BrokerFrame>(ackLine);
                        if(ack?.DeliveryId!=delivery.DeliveryId)
                            throw new IOException("ACK deliveryId mismatch.");

                        if(ack.Type.Equals("ACK",StringComparison.OrdinalIgnoreCase))
                        {
                            await store.AckAsync(delivery.DeliveryId);
                            Log("delivery_ack","success",new{delivery.DeliveryId,delivery.MessageId,delivery.SubscriberId,attempt});
                        }
                        else
                        {
                            await store.NackAsync(delivery.DeliveryId,ack?.Reason ?? "consumer_nack");
                            Log("delivery_nack","retry_scheduled",new{delivery.DeliveryId,delivery.MessageId,delivery.SubscriberId,attempt,ack?.Reason});
                        }
                    }
                    catch(Exception ex)
                    {
                        await store.NackAsync(delivery.DeliveryId,ex.Message);
                        Log("delivery_interrupted","retry_scheduled",new{delivery.DeliveryId,delivery.MessageId,delivery.SubscriberId,attempt,error=ex.Message});
                        return;
                    }
                }

                return;
            }

            if(first.Type.Equals("STATS",StringComparison.OrdinalIgnoreCase))
            {
                await WriteAsync(writer,new BrokerFrame{Type="STATS",Payload=JsonSerializer.Serialize(store.Snapshot())});
                return;
            }

            await WriteAsync(writer,new BrokerFrame{Type="ERROR",Reason="UNKNOWN_COMMAND"});
        }
    }
    catch(Exception ex)
    {
        Log("connection","error",new{error=ex.Message});
    }
}

static Task WriteAsync(StreamWriter writer,BrokerFrame frame) =>
    writer.WriteLineAsync(JsonSerializer.Serialize(frame));

static void Log(string eventName,string result,object? details=null) =>
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        timestamp=DateTimeOffset.UtcNow,
        level=result=="error" ? "error" : "info",
        component="CustomBroker",
        eventName,
        result,
        details
    }));

sealed class BrokerStore
{
    private readonly string _path;
    private readonly int _baseBackoffMs;
    private readonly SemaphoreSlim _gate=new(1,1);
    private readonly ConcurrentDictionary<string,SubscriptionRecord> _subscriptions=new();
    private readonly ConcurrentDictionary<string,DeliveryRecord> _deliveries=new();

    public BrokerStore(string path,int maxAttempts,int baseBackoffMs)
    {
        _path=path;
        MaxAttempts=maxAttempts;
        _baseBackoffMs=baseBackoffMs;
    }

    public int MaxAttempts { get; }

    public async Task LoadAsync()
    {
        var candidates=new[]{_path,_path+".bak"};
        foreach(var candidate in candidates)
        {
            if(!File.Exists(candidate)) continue;
            try
            {
                var json=await File.ReadAllTextAsync(candidate);
                var state=JsonSerializer.Deserialize<PersistedState>(json);
                if(state is null) continue;
                foreach(var item in state.Subscriptions) _subscriptions[item.Key]=item;
                foreach(var item in state.Deliveries.Where(x=>!x.Acked&&!x.DeadLettered))
                    _deliveries[item.DeliveryId]=item;
                BrokerLog.Write("state_recovered","success",new
                {
                    source=candidate==_path ? "primary" : "backup",
                    subscriptions=_subscriptions.Count,
                    pending=_deliveries.Count
                });
                return;
            }
            catch(Exception ex)
            {
                BrokerLog.Write("state_recovery_candidate_failed","error",new{candidate,error=ex.Message});
            }
        }

        BrokerLog.Write("state_recovered","empty",new{reason="no_valid_state_file"});
    }

    public async Task EnsureSubscriptionAsync(string topic,string subscriberId)
    {
        var key=$"{topic}|{subscriberId}";
        if(_subscriptions.TryAdd(key,new SubscriptionRecord{Key=key,Topic=topic,SubscriberId=subscriberId}))
            await PersistAsync();
    }

    public async Task<int> PublishAsync(BrokerFrame frame)
    {
        var subscribers=_subscriptions.Values.Where(x=>x.Topic==frame.Topic).ToArray();
        foreach(var sub in subscribers)
        {
            var delivery=new DeliveryRecord
            {
                DeliveryId=Guid.NewGuid().ToString("N"),
                Topic=frame.Topic!,
                SubscriberId=sub.SubscriberId,
                MessageId=frame.MessageId!,
                CorrelationId=frame.CorrelationId!,
                Payload=frame.Payload!,
                SchemaVersion=frame.SchemaVersion,
                OccurredAt=frame.OccurredAt,
                NextAttemptAt=DateTimeOffset.UtcNow
            };
            _deliveries[delivery.DeliveryId]=delivery;
        }
        await PersistAsync();
        return subscribers.Length;
    }

    public Task<DeliveryRecord?> GetNextDueAsync(string topic,string subscriberId)
    {
        var now=DateTimeOffset.UtcNow;
        var item=_deliveries.Values
            .Where(x=>x.Topic==topic&&x.SubscriberId==subscriberId&&!x.Acked&&!x.DeadLettered&&x.NextAttemptAt<=now)
            .OrderBy(x=>x.OccurredAt)
            .ThenBy(x=>x.DeliveryId)
            .FirstOrDefault();
        return Task.FromResult(item);
    }

    public async Task<int> MarkAttemptAsync(string deliveryId)
    {
        if(!_deliveries.TryGetValue(deliveryId,out var item)) return int.MaxValue;
        item.Attempt++;
        await PersistAsync();
        return item.Attempt;
    }

    public async Task AckAsync(string deliveryId)
    {
        if(_deliveries.TryRemove(deliveryId,out var item))
        {
            item.Acked=true;
            await PersistAsync();
        }
    }

    public async Task NackAsync(string deliveryId,string reason)
    {
        if(!_deliveries.TryGetValue(deliveryId,out var item)) return;
        item.LastError=reason;
        if(item.Attempt>=MaxAttempts)
        {
            await MoveToDlqAsync(deliveryId,reason);
            return;
        }
        var delayMs=_baseBackoffMs*(1<<(Math.Max(1,item.Attempt)-1))+Random.Shared.Next(0,100);
        item.NextAttemptAt=DateTimeOffset.UtcNow.AddMilliseconds(delayMs);
        await PersistAsync();
    }

    public async Task MoveToDlqAsync(string deliveryId,string reason)
    {
        if(_deliveries.TryRemove(deliveryId,out var item))
        {
            item.DeadLettered=true;
            item.LastError=reason;
            var dlqPath=_path+".dlq";
            Directory.CreateDirectory(Path.GetDirectoryName(_path) ?? ".");
            await File.AppendAllTextAsync(dlqPath,JsonSerializer.Serialize(item)+Environment.NewLine);
            await PersistAsync();
            BrokerLog.Write("dead_letter","stored",new{item.DeliveryId,item.MessageId,item.CorrelationId,item.SubscriberId,item.Attempt,reason});
        }
    }

    public object Snapshot() => new
    {
        subscriptions=_subscriptions.Count,
        pending=_deliveries.Count,
        deliveries=_deliveries.Values.Select(x=>new{x.DeliveryId,x.Topic,x.SubscriberId,x.MessageId,x.Attempt,x.NextAttemptAt})
    };

    private async Task PersistAsync()
    {
        await _gate.WaitAsync();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path) ?? ".");
            var state=new PersistedState
            {
                Subscriptions=_subscriptions.Values.OrderBy(x=>x.Key).ToList(),
                Deliveries=_deliveries.Values.OrderBy(x=>x.DeliveryId).ToList()
            };
            var temp=_path+".tmp";
            var backup=_path+".bak";
            await File.WriteAllTextAsync(temp,JsonSerializer.Serialize(state,new JsonSerializerOptions{WriteIndented=true}));
            if(File.Exists(_path))
                File.Copy(_path,backup,true);
            File.Move(temp,_path,true);
        }
        finally
        {
            _gate.Release();
        }
    }
}

sealed class PersistedState
{
    public List<SubscriptionRecord> Subscriptions { get; set; }=[];
    public List<DeliveryRecord> Deliveries { get; set; }=[];
}

sealed class SubscriptionRecord
{
    public string Key { get; set; }=string.Empty;
    public string Topic { get; set; }=string.Empty;
    public string SubscriberId { get; set; }=string.Empty;
}

sealed class DeliveryRecord
{
    public string DeliveryId { get; set; }=string.Empty;
    public string Topic { get; set; }=string.Empty;
    public string SubscriberId { get; set; }=string.Empty;
    public string MessageId { get; set; }=string.Empty;
    public string CorrelationId { get; set; }=string.Empty;
    public string Payload { get; set; }=string.Empty;
    public string SchemaVersion { get; set; }="1.0";
    public DateTimeOffset OccurredAt { get; set; }
    public int Attempt { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public bool Acked { get; set; }
    public bool DeadLettered { get; set; }
    public string? LastError { get; set; }
}


static class BrokerLog
{
    public static void Write(string eventName,string result,object? details=null)
    {
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            timestamp=DateTimeOffset.UtcNow,
            level=result=="error" ? "error" : "info",
            component="CustomBroker",
            eventName,
            result,
            details
        }));
    }
}
