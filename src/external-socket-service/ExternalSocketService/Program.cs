using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;

var port=int.TryParse(Environment.GetEnvironmentVariable("SOCKET_PORT"),out var configuredPort) ? configuredPort : 9000;
var maxConnections=int.TryParse(Environment.GetEnvironmentVariable("SOCKET_MAX_CONNECTIONS"),out var configuredMax) ? Math.Max(1,configuredMax) : 50;
var readTimeoutMs=int.TryParse(Environment.GetEnvironmentVariable("SOCKET_READ_TIMEOUT_MS"),out var configuredRead) ? Math.Max(100,configuredRead) : 2000;
var orderApi=(Environment.GetEnvironmentVariable("ORDER_API_URL")??"http://localhost:8080").TrimEnd('/');

using var http=new HttpClient{Timeout=TimeSpan.FromSeconds(2)};
var slots=new SemaphoreSlim(maxConnections,maxConnections);
var listener=new TcpListener(IPAddress.Any,port);
listener.Start();

Log("socket_server_started","running",new{port,maxConnections,readTimeoutMs,orderApi});

while(true)
{
    var client=await listener.AcceptTcpClientAsync();
    await slots.WaitAsync();
    _=Task.Run(async()=>
    {
        try { await HandleClientAsync(client,http,orderApi,readTimeoutMs); }
        finally { slots.Release(); }
    });
}

static async Task HandleClientAsync(TcpClient client,HttpClient http,string orderApi,int readTimeoutMs)
{
    var started=DateTimeOffset.UtcNow;
    try
    {
        using(client)
        {
            client.NoDelay=true;
            using var stream=client.GetStream();
            using var reader=new StreamReader(stream);
            using var writer=new StreamWriter(stream){AutoFlush=true};

            using var timeout=new CancellationTokenSource(TimeSpan.FromMilliseconds(readTimeoutMs));
            string? request;
            try { request=await reader.ReadLineAsync(timeout.Token); }
            catch(OperationCanceledException)
            {
                await writer.WriteLineAsync("ERROR|READ_TIMEOUT");
                return;
            }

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

            if(command=="ORDER_STATUS" && parts.Length==3 && int.TryParse(parts[1],out var orderId))
            {
                var correlationId=parts[2];
                if(!Regex.IsMatch(correlationId,"^[A-Za-z0-9-]{8,64}$"))
                {
                    await writer.WriteLineAsync("ERROR|INVALID_CORRELATION_ID");
                    return;
                }

                using var req=new HttpRequestMessage(HttpMethod.Get,$"{orderApi}/api/v1/orders/{orderId}");
                req.Headers.TryAddWithoutValidation("X-Correlation-Id",correlationId);
                req.Headers.TryAddWithoutValidation("X-Client-Id","external-socket-service");
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                using var resp=await http.SendAsync(req);
                if(resp.StatusCode==HttpStatusCode.NotFound)
                {
                    await writer.WriteLineAsync($"ERROR|NOT_FOUND|{correlationId}");
                    Log("socket_request","not_found",new{command,orderId,correlationId});
                    return;
                }

                if(!resp.IsSuccessStatusCode)
                {
                    await writer.WriteLineAsync($"ERROR|UPSTREAM_{(int)resp.StatusCode}|{correlationId}");
                    return;
                }

                await writer.WriteLineAsync($"ORDER_STATUS|{orderId}|FOUND|{correlationId}");
                Log("socket_request","success",new{command,orderId,correlationId,source="real-order-api"});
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
