using System.Net.Http.Headers;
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

        foreach(var name in new[]{"Idempotency-Key","X-Simulate-Lost-Response","If-None-Match","If-Modified-Since","X-Request-Deadline-Ms"})
            if(Request.Headers.TryGetValue(name,out var value)&&!string.IsNullOrWhiteSpace(value))
                headers[name]=value.ToString();

        return headers;
    }

    [HttpGet]
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var clientId=Request.Headers["X-Client-Id"].FirstOrDefault();
        var accept=Request.Headers["Accept"].FirstOrDefault()??"application/json";
        var path=(Request.Path.Value!+Request.QueryString.Value).TrimStart('/');
        var key=$"{path}|{accept}";
        var generation=cache.CaptureGeneration();

        if(cache.TryGet(key,out var hit)&&hit is not null)
        {
            ApplyCachedHeaders(hit);

            var ifNoneMatch=Request.Headers.IfNoneMatch.ToString();
            if(!string.IsNullOrWhiteSpace(ifNoneMatch))
            {
                if(!string.IsNullOrWhiteSpace(hit.ETag)
                   && ifNoneMatch.Split(',').Select(x=>x.Trim()).Contains(hit.ETag))
                    return StatusCode(StatusCodes.Status304NotModified);
            }
            else
            {
                var ifModifiedSince=Request.Headers.IfModifiedSince.ToString();
                if(!string.IsNullOrWhiteSpace(ifModifiedSince)
                   && !string.IsNullOrWhiteSpace(hit.LastModified)
                   && DateTimeOffset.TryParse(ifModifiedSince,out var since)
                   && DateTimeOffset.TryParse(hit.LastModified,out var cachedLastModified)
                   && cachedLastModified.ToUniversalTime()<=since.ToUniversalTime().AddSeconds(1))
                    return StatusCode(StatusCodes.Status304NotModified);
            }

            Response.Headers["X-Cache"]="HIT";
            return Content(hit.Body,hit.ContentType);
        }

        try
        {
            var (resp,backend)=await forwarder.SendAsync(
                HttpMethod.Get,path,null,accept,clientId,affinity,cancellationToken,ForwardHeaders());

            var body=await resp.Content.ReadAsStringAsync(cancellationToken);
            var type=resp.Content.Headers.ContentType?.ToString()??"application/json";
            var etag=resp.Headers.ETag?.ToString();
            var lastModified=resp.Content.Headers.LastModified.HasValue
                ? resp.Content.Headers.LastModified.Value.UtcDateTime.ToString("R")
                : null;
            if(string.IsNullOrWhiteSpace(lastModified) && resp.Headers.TryGetValues("Last-Modified",out var lm))
                lastModified=lm.FirstOrDefault();

            Response.Headers["X-Cache"]="MISS";
            Response.Headers["X-Served-By"]=backend;
            if(!string.IsNullOrWhiteSpace(etag)) Response.Headers.ETag=etag;
            if(!string.IsNullOrWhiteSpace(lastModified)) Response.Headers.LastModified=lastModified;

            if(resp.IsSuccessStatusCode)
                cache.SetIfGeneration(key,new CachedResponse(body,type,DateTimeOffset.UtcNow.Add(CacheTtl),backend,etag,lastModified),generation);

            return new ContentResult{StatusCode=(int)resp.StatusCode,Content=body,ContentType=type};
        }
        catch(TimeoutException ex)
        {
            return StatusCode(504,new{error="Gateway deadline exceeded",detail=ex.Message});
        }
        catch(HttpRequestException ex)
        {
            return StatusCode(503,new{error="All backends unavailable",detail=ex.Message});
        }
    }

    [HttpPost]
    public async Task<IActionResult> Post(CancellationToken cancellationToken)
    {
        var clientId=Request.Headers["X-Client-Id"].FirstOrDefault();
        using var reader=new StreamReader(Request.Body,Encoding.UTF8);
        var body=await reader.ReadToEndAsync(cancellationToken);
        using var content=CreateForwardContent(body);

        try
        {
            var (resp,backend)=await forwarder.SendAsync(
                HttpMethod.Post,"api/v1/orders",content,Request.Headers["Accept"].FirstOrDefault(),
                clientId,affinity,cancellationToken,ForwardHeaders());

            var result=await resp.Content.ReadAsStringAsync(cancellationToken);
            if(resp.IsSuccessStatusCode) cache.Clear();
            Response.Headers["X-Served-By"]=backend;

            return new ContentResult
            {
                StatusCode=(int)resp.StatusCode,
                Content=result,
                ContentType=resp.Content.Headers.ContentType?.ToString()??"application/json"
            };
        }
        catch(TimeoutException ex){return StatusCode(504,new{error="Gateway deadline exceeded",detail=ex.Message});}
        catch(HttpRequestException ex){return StatusCode(503,new{error="All backends unavailable",detail=ex.Message});}
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Put(int id,CancellationToken cancellationToken)
    {
        var clientId=Request.Headers["X-Client-Id"].FirstOrDefault();
        using var reader=new StreamReader(Request.Body,Encoding.UTF8);
        var body=await reader.ReadToEndAsync(cancellationToken);
        using var content=CreateForwardContent(body);

        try
        {
            var (resp,backend)=await forwarder.SendAsync(
                HttpMethod.Put,$"api/v1/orders/{id}",content,Request.Headers["Accept"].FirstOrDefault(),
                clientId,affinity,cancellationToken,ForwardHeaders());

            var result=await resp.Content.ReadAsStringAsync(cancellationToken);
            if(resp.IsSuccessStatusCode) cache.Clear();
            Response.Headers["X-Served-By"]=backend;

            return new ContentResult
            {
                StatusCode=(int)resp.StatusCode,
                Content=result,
                ContentType=resp.Content.Headers.ContentType?.ToString()??"application/json"
            };
        }
        catch(TimeoutException ex){return StatusCode(504,new{error="Gateway deadline exceeded",detail=ex.Message});}
        catch(HttpRequestException ex){return StatusCode(503,new{error="All backends unavailable",detail=ex.Message});}
    }

    private HttpContent CreateForwardContent(string body)
    {
        var content=new StringContent(body,Encoding.UTF8);
        content.Headers.ContentType=MediaTypeHeaderValue.Parse(Request.ContentType??"application/json");
        return content;
    }

    private void ApplyCachedHeaders(CachedResponse hit)
    {
        Response.Headers["X-Served-By"]=hit.ServedBy;
        if(!string.IsNullOrWhiteSpace(hit.ETag)) Response.Headers.ETag=hit.ETag;
        if(!string.IsNullOrWhiteSpace(hit.LastModified)) Response.Headers.LastModified=hit.LastModified;
    }
}
