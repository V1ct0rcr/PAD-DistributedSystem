using System.Diagnostics;
using System.Net;

namespace ApiGateway.Services;

public sealed class ResilientForwarder(
    IHttpClientFactory clients,
    RoundRobinLoadBalancer loadBalancer,
    CircuitBreakerRegistry circuits,
    BackendHealthRegistry health,
    LatencyMetrics metrics,
    ILogger<ResilientForwarder> logger)
{
    private readonly SemaphoreSlim _concurrency=new(20,20);
    private readonly TimeSpan _totalDeadline=TimeSpan.FromMilliseconds(
        int.TryParse(Environment.GetEnvironmentVariable("PROXY_DEADLINE_MS"),out var totalMs)?Math.Max(200,totalMs):2000);
    private readonly TimeSpan _attemptTimeout=TimeSpan.FromMilliseconds(
        int.TryParse(Environment.GetEnvironmentVariable("PROXY_ATTEMPT_TIMEOUT_MS"),out var attemptMs)?Math.Max(100,attemptMs):750);
    private readonly int _attemptsPerBackend=
        int.TryParse(Environment.GetEnvironmentVariable("PROXY_RETRIES_PER_BACKEND"),out var attempts)?Math.Clamp(attempts,1,3):2;

    public async Task<(HttpResponseMessage Response,string Backend)> SendAsync(
        HttpMethod method,
        string relativePath,
        HttpContent? content,
        string? accept,
        string? clientId,
        ClientAffinityRegistry affinity,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string,string>? extraHeaders=null)
    {
        await _concurrency.WaitAsync(cancellationToken);
        var sw=Stopwatch.StartNew();
        byte[]? body=null;
        Dictionary<string,IEnumerable<string>>? contentHeaders=null;
        if(content is not null)
        {
            body=await content.ReadAsByteArrayAsync(cancellationToken);
            contentHeaders=content.Headers.ToDictionary(x=>x.Key,x=>x.Value);
        }

        var correlationId=extraHeaders is not null&&extraHeaders.TryGetValue("X-Correlation-Id",out var supplied)&&!string.IsNullOrWhiteSpace(supplied)
            ? supplied : Guid.NewGuid().ToString("N");

        var effectiveDeadline=_totalDeadline;
        if(extraHeaders is not null
           && extraHeaders.TryGetValue("X-Request-Deadline-Ms",out var callerBudgetRaw)
           && int.TryParse(callerBudgetRaw,out var callerBudgetMs))
        {
            // Keep the gateway budget below the caller budget so the caller still has
            // time to receive and handle our response.
            var downstreamBudget=TimeSpan.FromMilliseconds(Math.Max(100,callerBudgetMs-100));
            if(downstreamBudget<effectiveDeadline)
                effectiveDeadline=downstreamBudget;
        }

        using var total=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        total.CancelAfter(effectiveDeadline);

        try
        {
            var available=loadBalancer.Servers.Where(health.IsHealthy).ToArray();
            if(available.Length==0) available=loadBalancer.Servers.ToArray();
            if(available.Length==0) throw new HttpRequestException("No backends configured.");

            string PickRoundRobin()
            {
                for(var i=0;i<loadBalancer.Servers.Count;i++)
                {
                    var candidate=loadBalancer.Next();
                    if(available.Contains(candidate)) return candidate;
                }
                return available[0];
            }

            var preferred=string.IsNullOrWhiteSpace(clientId)
                ? PickRoundRobin()
                : affinity.GetOrAssign(clientId,PickRoundRobin);

            var candidates=new[]{preferred}.Concat(available.Where(x=>x!=preferred)).Distinct().ToArray();
            Exception? last=null;

            foreach(var backend in candidates)
            {
                if(total.IsCancellationRequested) break;
                if(!health.IsHealthy(backend)||!circuits.CanExecute(backend)) continue;

                var backendFailed=false;

                for(var attempt=1;attempt<=_attemptsPerBackend;attempt++)
                {
                    if(total.IsCancellationRequested) break;
                    try
                    {
                        var remaining=effectiveDeadline-sw.Elapsed;
                        if(remaining<=TimeSpan.Zero) throw new TimeoutException("Gateway total deadline exceeded.");

                        using var linked=CancellationTokenSource.CreateLinkedTokenSource(total.Token);
                        linked.CancelAfter(remaining<_attemptTimeout?remaining:_attemptTimeout);
                        using var req=new HttpRequestMessage(method,$"{backend.TrimEnd('/')}/{relativePath.TrimStart('/')}");

                        if(body is not null)
                        {
                            req.Content=new ByteArrayContent(body);
                            if(contentHeaders is not null)
                                foreach(var h in contentHeaders)
                                    req.Content.Headers.TryAddWithoutValidation(h.Key,h.Value);
                        }

                        if(!string.IsNullOrWhiteSpace(accept))
                            req.Headers.TryAddWithoutValidation("Accept",accept);
                        req.Headers.TryAddWithoutValidation("X-Correlation-Id",correlationId);
                        req.Headers.TryAddWithoutValidation("X-Request-Deadline-Ms",Math.Max(1,(int)remaining.TotalMilliseconds).ToString());

                        if(extraHeaders is not null)
                            foreach(var h in extraHeaders)
                                if(!h.Key.Equals("X-Correlation-Id",StringComparison.OrdinalIgnoreCase)
                                   &&!h.Key.Equals("X-Request-Deadline-Ms",StringComparison.OrdinalIgnoreCase))
                                    req.Headers.TryAddWithoutValidation(h.Key,h.Value);

                        var resp=await clients.CreateClient("backend")
                            .SendAsync(req,HttpCompletionOption.ResponseHeadersRead,linked.Token);

                        if(IsTransient(resp.StatusCode))
                        {
                            last=new HttpRequestException($"Transient backend status {(int)resp.StatusCode}");
                            resp.Dispose();
                            backendFailed=true;
                        }
                        else
                        {
                            circuits.Success(backend);
                            return (resp,backend);
                        }
                    }
                    catch(OperationCanceledException ex) when(!cancellationToken.IsCancellationRequested)
                    {
                        last=ex;
                        backendFailed=true;
                    }
                    catch(HttpRequestException ex)
                    {
                        last=ex;
                        backendFailed=true;
                    }

                    logger.LogWarning(last,
                        "Backend {Backend} attempt {Attempt}/{Attempts} failed for correlation {CorrelationId}",
                        backend,attempt,_attemptsPerBackend,correlationId);

                    if(attempt<_attemptsPerBackend&&!total.IsCancellationRequested)
                    {
                        var delay=50*(1<<(attempt-1))+Random.Shared.Next(0,50);
                        await Task.Delay(delay,total.Token);
                    }
                }

                if(backendFailed) circuits.Failure(backend);
            }

            if(total.IsCancellationRequested&&!cancellationToken.IsCancellationRequested)
                throw new TimeoutException("Gateway total deadline exceeded.",last);
            throw new HttpRequestException("All healthy backends are unavailable.",last);
        }
        finally
        {
            sw.Stop();
            metrics.Record(sw.Elapsed);
            _concurrency.Release();
        }
    }

    private static bool IsTransient(HttpStatusCode code) =>
        code is HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
}
