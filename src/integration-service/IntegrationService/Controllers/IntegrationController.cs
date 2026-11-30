using System.Net.Http.Json;
using Contracts;
using IntegrationService.Messaging;
using Microsoft.AspNetCore.Mvc;

namespace IntegrationService.Controllers;
[ApiController]
[Route("api/v1/integration")]
public sealed class IntegrationController(RabbitPublisher publisher,IHttpClientFactory clients,ILogger<IntegrationController> logger) : ControllerBase
{
    [HttpPost("publish")]
    public async Task<IActionResult> Publish(PublishOrderRequest request,CancellationToken ct)
    {
        var msg=new OrderCreatedMessage(Guid.NewGuid().ToString("N"),DateTimeOffset.UtcNow,Guid.NewGuid().ToString("N"),"1.0",request.OrderId,request.Product,request.Quantity,request.SequenceNumber);
        await publisher.PublishAsync(msg,ct); return Accepted(msg);
    }

    [HttpPost("remote-order")]
    public async Task<IActionResult> RemoteOrder(RemoteOrderRequest request,CancellationToken ct)
    {
        var key=Guid.NewGuid().ToString("N"); var correlation=Guid.NewGuid().ToString("N");
        var url=(Environment.GetEnvironmentVariable("ORDER_API_URL")??"http://localhost:6000").TrimEnd('/')+"/api/v1/orders";
        for(var attempt=1;attempt<=2;attempt++)
        {
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct); linked.CancelAfter(TimeSpan.FromSeconds(1));
            using var msg=new HttpRequestMessage(HttpMethod.Post,url){Content=JsonContent.Create(new CreateOrderRequest(request.Product,request.Quantity))};
            msg.Headers.TryAddWithoutValidation("Idempotency-Key",key); msg.Headers.TryAddWithoutValidation("X-Correlation-Id",correlation); msg.Headers.TryAddWithoutValidation("X-Client-Id","integration-service");
            if(request.SimulateLostResponse && attempt==1) msg.Headers.TryAddWithoutValidation("X-Simulate-Lost-Response","true");
            try
            {
                var resp=await clients.CreateClient("orders").SendAsync(msg,linked.Token); var body=await resp.Content.ReadAsStringAsync(ct);
                return new ContentResult{StatusCode=(int)resp.StatusCode,Content=body,ContentType=resp.Content.Headers.ContentType?.ToString()??"application/json"};
            }
            catch(TaskCanceledException) when(!ct.IsCancellationRequested)
            {
                logger.LogWarning("Remote result ambiguous for key {Key}; retrying with same idempotency key",key);
            }
        }
        return StatusCode(504,new{error="Deadline exceeded after retry"});
    }
}
