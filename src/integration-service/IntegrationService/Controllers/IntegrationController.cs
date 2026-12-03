using System.Net.Http.Json;
using Contracts;
using Grpc.Core;
using IntegrationService.Grpc;
using IntegrationService.Messaging;
using Microsoft.AspNetCore.Mvc;

namespace IntegrationService.Controllers;

[ApiController]
[Route("api/v1/integration")]
public sealed class IntegrationController(
    CustomBrokerPublisher publisher,
    IHttpClientFactory clients,
    IntegrationService.Socket.ExternalSocketClient socketClient,
    OrderGrpcClient grpcClient,
    ILogger<IntegrationController> logger) : ControllerBase
{
    private string CorrelationId => Request.Headers["X-Correlation-Id"].First();

    [HttpPost("publish")]
    public async Task<IActionResult> Publish(PublishOrderRequest request,CancellationToken ct)
    {
        var msg=new OrderCreatedMessage(
            Guid.NewGuid().ToString("N"),
            CorrelationId,
            "OrderCreated",
            "1.0",
            DateTimeOffset.UtcNow,
            request.OrderId,
            request.Product,
            request.Quantity,
            request.SequenceNumber);

        await publisher.PublishAsync("orders.created",msg,ct);
        logger.LogInformation("Published {MessageType} {MessageId} to custom broker, correlation {CorrelationId}",msg.MessageType,msg.MessageId,msg.CorrelationId);
        return Accepted(msg);
    }

    [HttpGet("socket-order/{orderId:int}")]
    public async Task<IActionResult> SocketOrder(int orderId,CancellationToken ct)
    {
        try
        {
            var response=await socketClient.GetOrderStatusAsync(orderId,CorrelationId,ct);
            if(response.StartsWith("ERROR|NOT_FOUND",StringComparison.Ordinal))
                return NotFound(new{error="Order not found",correlationId=CorrelationId});
            if(response.StartsWith("ERROR|",StringComparison.Ordinal))
                return StatusCode(502,new{error=response,correlationId=CorrelationId});

            return Ok(new
            {
                transport="tcp-socket",
                orderId,
                correlationId=CorrelationId,
                response
            });
        }
        catch(OperationCanceledException)
        {
            return StatusCode(504,new{error="TCP socket deadline exceeded",correlationId=CorrelationId});
        }
        catch(Exception ex)
        {
            logger.LogError(ex,"TCP socket call failed for correlation {CorrelationId}",CorrelationId);
            return StatusCode(503,new{error="TCP socket service unavailable",correlationId=CorrelationId});
        }
    }

    [HttpPost("remote-order-grpc")]
    public async Task<IActionResult> RemoteOrderGrpc(
        RemoteOrderRequest request,
        [FromHeader(Name="Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(idempotencyKey))
            return BadRequest(new{error="Idempotency-Key header is required.",correlationId=CorrelationId});

        var deadlineMs=int.TryParse(Request.Headers["X-Request-Deadline-Ms"].FirstOrDefault(),out var supplied)
            ? Math.Clamp(supplied,100,10000)
            : 2500;

        try
        {
            var reply=await grpcClient.CreateAsync(
                request.Product,request.Quantity,CorrelationId,idempotencyKey,
                TimeSpan.FromMilliseconds(deadlineMs),ct);

            return Ok(new
            {
                transport="grpc",
                reply.Id,
                reply.Product,
                reply.Quantity,
                reply.CreatedAtUtc,
                reply.SchemaVersion,
                reply.IdempotentReplay,
                correlationId=CorrelationId
            });
        }
        catch(RpcException ex) when(ex.StatusCode==global::Grpc.Core.StatusCode.DeadlineExceeded)
        {
            return StatusCode(504,new{error="gRPC deadline exceeded",correlationId=CorrelationId});
        }
        catch(RpcException ex) when(ex.StatusCode==global::Grpc.Core.StatusCode.Unavailable)
        {
            return StatusCode(503,new{error="gRPC service unavailable",correlationId=CorrelationId});
        }
        catch(RpcException ex) when(ex.StatusCode==global::Grpc.Core.StatusCode.AlreadyExists)
        {
            return Conflict(new{error=ex.Status.Detail,correlationId=CorrelationId});
        }
    }

    [HttpPost("remote-order")]
    public async Task<IActionResult> RemoteOrder(
        RemoteOrderRequest request,
        [FromHeader(Name="Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(idempotencyKey))
            return BadRequest(new{error="Idempotency-Key header is required.",correlationId=CorrelationId});

        var correlation=CorrelationId;
        var url=(Environment.GetEnvironmentVariable("ORDER_API_URL")??"http://localhost:8080").TrimEnd('/')+"/api/v1/orders";
        var attempts=int.TryParse(Environment.GetEnvironmentVariable("REMOTE_HTTP_RETRIES"),out var configured) ? Math.Max(1,configured) : 3;
        var totalDeadlineMs=int.TryParse(Request.Headers["X-Request-Deadline-Ms"].FirstOrDefault(),out var incomingDeadline) ? incomingDeadline : 4000;
        var started=DateTimeOffset.UtcNow;

        for(var attempt=1;attempt<=attempts;attempt++)
        {
            var elapsed=(int)(DateTimeOffset.UtcNow-started).TotalMilliseconds;
            var remaining=Math.Max(1,totalDeadlineMs-elapsed);
            if(remaining<=1) break;

            using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(TimeSpan.FromMilliseconds(Math.Min(1000,remaining)));
            using var msg=new HttpRequestMessage(HttpMethod.Post,url)
            {
                Content=JsonContent.Create(new CreateOrderRequest(request.Product,request.Quantity))
            };
            msg.Headers.TryAddWithoutValidation("Idempotency-Key",idempotencyKey);
            msg.Headers.TryAddWithoutValidation("X-Correlation-Id",correlation);
            msg.Headers.TryAddWithoutValidation("X-Client-Id","integration-service");
            msg.Headers.TryAddWithoutValidation("X-Request-Deadline-Ms",remaining.ToString());
            if(request.SimulateLostResponse && attempt==1)
                msg.Headers.TryAddWithoutValidation("X-Simulate-Lost-Response","true");

            try
            {
                var resp=await clients.CreateClient("orders").SendAsync(msg,linked.Token);
                var body=await resp.Content.ReadAsStringAsync(ct);
                return new ContentResult
                {
                    StatusCode=(int)resp.StatusCode,
                    Content=body,
                    ContentType=resp.Content.Headers.ContentType?.ToString()??"application/json"
                };
            }
            catch(Exception ex) when((ex is TaskCanceledException && !ct.IsCancellationRequested)||ex is HttpRequestException)
            {
                logger.LogWarning(ex,"Remote attempt {Attempt}/{Attempts} failed for correlation {CorrelationId}, key {Key}",attempt,attempts,correlation,idempotencyKey);
                if(attempt<attempts)
                {
                    var delay=100*(1<<(attempt-1))+Random.Shared.Next(0,100);
                    await Task.Delay(delay,ct);
                }
            }
        }

        return StatusCode(504,new{error="Deadline exceeded after bounded retry",correlationId=correlation});
    }
}
