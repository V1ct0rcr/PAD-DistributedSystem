using System.Text;
using ApiGateway.Services;
using Microsoft.AspNetCore.Mvc;

namespace ApiGateway.Controllers;

[ApiController]
[Route("api/v1/orders")]
public sealed class OrdersProxyController(ResilientForwarder forwarder,ProxyCache cache,ClientAffinityRegistry affinity) : ControllerBase
{
    private static readonly TimeSpan CacheTtl=TimeSpan.FromSeconds(15);

    private Dictionary<string,string> ForwardHeaders()
    {
        var headers=new Dictionary<string,string>
        {
            ["X-Correlation-Id"]=Request.Headers["X-Correlation-Id"].First()
        };
        foreach(var name in new[]{"Idempotency-Key","X-Simulate-Lost-Response"})
            if(Request.Headers.TryGetValue(name,out var value))
                headers[name]=value.ToString();
        return headers;
    }

    [HttpGet]
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var clientId=Request.Headers["X-Client-Id"].FirstOrDefault() ?? "anonymous";
        var accept=Request.Headers["Accept"].FirstOrDefault() ?? "application/json";
        var path=Request.Path.Value!.TrimStart('/');
        var key=$"{clientId}|{path}|{accept}";

        if(cache.TryGet(key,out var hit) && hit is not null)
        {
            Response.Headers["X-Cache"]="HIT";
            Response.Headers["X-Served-By"]=hit.ServedBy;
            return Content(hit.Body,hit.ContentType);
        }

        try
        {
            var (resp,backend)=await forwarder.SendAsync(
                HttpMethod.Get,path,null,accept,clientId,affinity,cancellationToken,ForwardHeaders());

            var body=await resp.Content.ReadAsStringAsync(cancellationToken);
            var type=resp.Content.Headers.ContentType?.ToString() ?? "application/json";
            Response.Headers["X-Cache"]="MISS";
            Response.Headers["X-Served-By"]=backend;

            if(resp.IsSuccessStatusCode)
                cache.Set(key,new CachedResponse(body,type,DateTimeOffset.UtcNow.Add(CacheTtl),backend));

            return new ContentResult{StatusCode=(int)resp.StatusCode,Content=body,ContentType=type};
        }
        catch(HttpRequestException ex)
        {
            return StatusCode(503,new{error="All backends unavailable",detail=ex.Message});
        }
    }

    [HttpPost]
    public async Task<IActionResult> Post(CancellationToken cancellationToken)
    {
        var clientId=Request.Headers["X-Client-Id"].FirstOrDefault() ?? "anonymous";
        using var reader=new StreamReader(Request.Body,Encoding.UTF8);
        var body=await reader.ReadToEndAsync(cancellationToken);
        using var content=new StringContent(body,Encoding.UTF8,"application/json");

        var (resp,backend)=await forwarder.SendAsync(
            HttpMethod.Post,"api/v1/orders",content,Request.Headers["Accept"].FirstOrDefault(),
            clientId,affinity,cancellationToken,ForwardHeaders());

        var result=await resp.Content.ReadAsStringAsync(cancellationToken);
        cache.Clear();
        Response.Headers["X-Served-By"]=backend;

        return new ContentResult
        {
            StatusCode=(int)resp.StatusCode,
            Content=result,
            ContentType=resp.Content.Headers.ContentType?.ToString() ?? "application/json"
        };
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Put(int id,CancellationToken cancellationToken)
    {
        var clientId=Request.Headers["X-Client-Id"].FirstOrDefault() ?? "anonymous";
        using var reader=new StreamReader(Request.Body,Encoding.UTF8);
        var body=await reader.ReadToEndAsync(cancellationToken);
        using var content=new StringContent(body,Encoding.UTF8,"application/json");

        var (resp,backend)=await forwarder.SendAsync(
            HttpMethod.Put,$"api/v1/orders/{id}",content,Request.Headers["Accept"].FirstOrDefault(),
            clientId,affinity,cancellationToken,ForwardHeaders());

        var result=await resp.Content.ReadAsStringAsync(cancellationToken);
        cache.Clear();
        Response.Headers["X-Served-By"]=backend;

        return new ContentResult
        {
            StatusCode=(int)resp.StatusCode,
            Content=result,
            ContentType=resp.Content.Headers.ContentType?.ToString() ?? "application/json"
        };
    }
}
