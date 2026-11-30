using System.Text;
using System.Text.Json;
using Contracts;
using RabbitMQ.Client;

namespace IntegrationService.Messaging;

public sealed class RabbitPublisher : IAsyncDisposable
{
    private IConnection? _connection;
    private IChannel? _channel;
    private readonly string _host;
    private readonly string _user;
    private readonly string _pass;

    public RabbitPublisher(IConfiguration c)
    {
        _host=c["RABBITMQ_HOST"]??"localhost";
        _user=c["RABBITMQ_USER"]??"guest";
        _pass=c["RABBITMQ_PASSWORD"]??"guest";
    }

    private async Task EnsureAsync()
    {
        if(_channel is not null) return;
        var factory=new ConnectionFactory{HostName=_host,UserName=_user,Password=_pass};
        _connection=await factory.CreateConnectionAsync();
        _channel=await _connection.CreateChannelAsync();
        await _channel.ExchangeDeclareAsync("orders_exchange",ExchangeType.Fanout,durable:true);
    }

    public async Task PublishAsync(OrderCreatedMessage message,CancellationToken ct)
    {
        await EnsureAsync();
        var bytes=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
        var props=new BasicProperties
        {
            Persistent=true,
            MessageId=message.MessageId,
            CorrelationId=message.CorrelationId,
            ContentType="application/json",
            Type=$"{message.MessageType}.v{message.SchemaVersion}"
        };
        await _channel!.BasicPublishAsync("orders_exchange","",true,props,bytes,ct);
    }

    public async ValueTask DisposeAsync()
    {
        if(_channel is not null) await _channel.DisposeAsync();
        if(_connection is not null) await _connection.DisposeAsync();
    }
}
