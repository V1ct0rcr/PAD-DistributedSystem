using System.Net;
using System.Net.Sockets;
using System.Text.Json;

var port=int.TryParse(Environment.GetEnvironmentVariable("SOCKET_PORT"),out var configuredPort)
    ? configuredPort
    : 9000;

var listener=new TcpListener(IPAddress.Any,port);
listener.Start();

Log("socket_server_started","running",new{port});

while(true)
{
    var client=await listener.AcceptTcpClientAsync();
    _=Task.Run(()=>HandleClientAsync(client));
}

static async Task HandleClientAsync(TcpClient client)
{
    var started=DateTimeOffset.UtcNow;
    try
    {
        using(client)
        {
            using var stream=client.GetStream();
            using var reader=new StreamReader(stream);
            using var writer=new StreamWriter(stream){AutoFlush=true};

            var request=await reader.ReadLineAsync();
        if(string.IsNullOrWhiteSpace(request))
        {
            await writer.WriteLineAsync("ERROR|EMPTY_REQUEST");
            return;
        }

        var parts=request.Split('|');
        var command=parts[0];

        if(command=="PING")
        {
            await writer.WriteLineAsync("PONG");
            Log("socket_request","success",new{command});
            return;
        }

        if(command=="ORDER_STATUS" && parts.Length>=3 && int.TryParse(parts[1],out var orderId))
        {
            var correlationId=parts[2];
            await writer.WriteLineAsync($"ORDER_STATUS|{orderId}|ACCEPTED|{correlationId}");
            Log("socket_request","success",new{command,orderId,correlationId});
            return;
        }

            await writer.WriteLineAsync("ERROR|UNKNOWN_COMMAND");
            Log("socket_request","rejected",new{request});
        }
    }
    catch(Exception ex)
    {
        Log("socket_request","error",new{error=ex.Message});
    }
    finally
    {
        var durationMs=(long)(DateTimeOffset.UtcNow-started).TotalMilliseconds;
        Log("socket_connection_closed","completed",new{durationMs});
    }
}

static void Log(string eventName,string result,object? details=null)
{
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        timestamp=DateTimeOffset.UtcNow,
        level=result=="error" ? "error" : "info",
        component="ExternalSocketService",
        eventName,
        result,
        details
    }));
}
