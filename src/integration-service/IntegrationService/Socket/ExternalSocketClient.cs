using System.Net.Sockets;

namespace IntegrationService.Socket;

public sealed class ExternalSocketClient(IConfiguration configuration,ILogger<ExternalSocketClient> logger)
{
    private readonly string _host=configuration["SOCKET_HOST"]??"localhost";
    private readonly int _port=int.TryParse(configuration["SOCKET_PORT"],out var port) ? port : 9000;

    public async Task<string> GetOrderStatusAsync(int orderId,string correlationId,CancellationToken cancellationToken)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));

        using var client=new TcpClient();
        await client.ConnectAsync(_host,_port,timeout.Token);

        await using var stream=client.GetStream();
        using var reader=new StreamReader(stream);
        await using var writer=new StreamWriter(stream){AutoFlush=true};

        var request=$"ORDER_STATUS|{orderId}|{correlationId}";
        logger.LogInformation(
            "Sending TCP socket request for order {OrderId}, correlation {CorrelationId}",
            orderId,correlationId);

        await writer.WriteLineAsync(request);
        var response=await reader.ReadLineAsync(timeout.Token);

        if(string.IsNullOrWhiteSpace(response))
            throw new IOException("Socket service returned an empty response.");

        logger.LogInformation(
            "Received TCP socket response for order {OrderId}, correlation {CorrelationId}",
            orderId,correlationId);

        return response;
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

            await writer.WriteLineAsync("PING");
            return string.Equals(await reader.ReadLineAsync(timeout.Token),"PONG",StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }
}
