namespace ApiGateway.Services;

public sealed class BackendHealthProbeService(
    IHttpClientFactory clients,
    RoundRobinLoadBalancer loadBalancer,
    BackendHealthRegistry health,
    ILogger<BackendHealthProbeService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested)
        {
            foreach(var backend in loadBalancer.Servers)
            {
                var healthy=false;
                try
                {
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    timeout.CancelAfter(TimeSpan.FromMilliseconds(500));
                    using var response=await clients.CreateClient("backend-health")
                        .GetAsync($"{backend.TrimEnd('/')}/health",timeout.Token);
                    healthy=response.IsSuccessStatusCode;
                }
                catch(Exception ex) when(ex is HttpRequestException or TaskCanceledException)
                {
                    logger.LogDebug(ex,"Active health probe failed for {Backend}",backend);
                }
                health.Set(backend,healthy);
            }

            await Task.Delay(TimeSpan.FromSeconds(1),stoppingToken);
        }
    }
}
