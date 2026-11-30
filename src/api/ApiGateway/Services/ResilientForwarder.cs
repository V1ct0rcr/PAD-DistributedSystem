using System.Diagnostics;
using System.Net;

namespace ApiGateway.Services;

public sealed class ResilientForwarder(
    IHttpClientFactory clients,
    RoundRobinLoadBalancer loadBalancer,
    CircuitBreakerRegistry circuits,
    LatencyMetrics metrics,
    ILogger<ResilientForwarder> logger)
{
    private readonly SemaphoreSlim _concurrency = new(20,20);

    public async Task<(HttpResponseMessage Response,string Backend)> SendAsync(
        HttpMethod method, string relativePath, HttpContent? content, string? accept,
        string clientId, ClientAffinityRegistry affinity, CancellationToken cancellationToken, IReadOnlyDictionary<string,string>? extraHeaders = null)
    {
        await _concurrency.WaitAsync(cancellationToken);
        var sw=Stopwatch.StartNew();
        try
        {
            var preferred=affinity.GetOrAssign(clientId, loadBalancer.Next);
            var candidates=new[]{preferred}.Concat(loadBalancer.Servers.Where(x=>x!=preferred)).Distinct().ToArray();
            Exception? last=null;
            foreach(var backend in candidates)
            {
                if(!circuits.CanExecute(backend)) continue;
                for(var attempt=1; attempt<=3; attempt++)
                {
                    try
                    {
                        using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        linked.CancelAfter(TimeSpan.FromSeconds(2));
                        using var req=new HttpRequestMessage(method,$"{backend.TrimEnd('/')}/{relativePath.TrimStart('/')}");
                        if(content is not null)
                        {
                            var body=await content.ReadAsByteArrayAsync(cancellationToken);
                            req.Content=new ByteArrayContent(body);
                            foreach(var h in content.Headers) req.Content.Headers.TryAddWithoutValidation(h.Key,h.Value);
                        }
                        if(!string.IsNullOrWhiteSpace(accept)) req.Headers.TryAddWithoutValidation("Accept",accept);
                        req.Headers.TryAddWithoutValidation("X-Correlation-Id", Guid.NewGuid().ToString("N"));
                        if(extraHeaders is not null) foreach(var h in extraHeaders) req.Headers.TryAddWithoutValidation(h.Key,h.Value);
                        var resp=await clients.CreateClient("backend").SendAsync(req,HttpCompletionOption.ResponseHeadersRead,linked.Token);
                        if((int)resp.StatusCode>=500) throw new HttpRequestException($"Backend returned {(int)resp.StatusCode}");
                        circuits.Success(backend); return (resp,backend);
                    }
                    catch(Exception ex) when(ex is HttpRequestException or TaskCanceledException)
                    {
                        last=ex; circuits.Failure(backend);
                        logger.LogWarning(ex,"Backend {Backend} attempt {Attempt} failed",backend,attempt);
                        if(attempt<3)
                        {
                            var baseMs=100*(1<<(attempt-1));
                            var jitter=Random.Shared.Next(0,100);
                            await Task.Delay(baseMs+jitter,cancellationToken);
                        }
                    }
                }
            }
            throw new HttpRequestException("All backends are unavailable.",last);
        }
        finally { sw.Stop(); metrics.Record(sw.Elapsed); _concurrency.Release(); }
    }
}
