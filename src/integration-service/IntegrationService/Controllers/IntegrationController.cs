using System.Net.Http.Json;
using Contracts;
using IntegrationService.Messaging;
using Microsoft.AspNetCore.Mvc;

namespace IntegrationService.Controllers;

[ApiController]
[Route("api/v1/integration")]
public sealed class IntegrationController(RabbitPublisher publisher,IHttpClientFactory clients,IntegrationService.Socket.ExternalSocketClient socketClient,ILogger<IntegrationController> logger) : ControllerBase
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

        await publisher.PublishAsync(msg,ct);
        logger.LogInformation("Published {MessageType} {MessageId} correlation {CorrelationId}",msg.MessageType,msg.MessageId,msg.CorrelationId);
        return Accepted(msg);
    }

    [HttpGet("socket-order/{orderId:int}")]
    public async Task<IActionResult> SocketOrder(int orderId,CancellationToken ct)
    {
        try
        {
            var response=await socketClient.GetOrderStatusAsync(orderId,CorrelationId,ct);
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

    [HttpPost("remote-order")]
    public async Task<IActionResult> RemoteOrder(RemoteOrderRequest request,CancellationToken ct)
    {
        var key=Guid.NewGuid().ToString("N");
        var correlation=CorrelationId;
        var url=(Environment.GetEnvironmentVariable("ORDER_API_URL")??"http://localhost:8080").TrimEnd('/')+"/api/v1/orders";

        for(var attempt=1;attempt<=2;attempt++)
        {
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(TimeSpan.FromSeconds(1));
            using var msg=new HttpRequestMessage(HttpMethod.Post,url)
            {
                Content=JsonContent.Create(new CreateOrderRequest(request.Product,request.Quantity))
            };
            msg.Headers.TryAddWithoutValidation("Idempotency-Key",key);
            msg.Headers.TryAddWithoutValidation("X-Correlation-Id",correlation);
            msg.Headers.TryAddWithoutValidation("X-Client-Id","integration-service");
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
            catch(TaskCanceledException) when(!ct.IsCancellationRequested)
            {
                logger.LogWarning("Remote result ambiguous for correlation {CorrelationId}, key {Key}; retrying with the same idempotency key",correlation,key);
            }
        }

        return StatusCode(504,new{error="Deadline exceeded after retry",correlationId=correlation});
    }
}
