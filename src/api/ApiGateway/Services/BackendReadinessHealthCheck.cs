using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ApiGateway.Services;

public sealed class BackendReadinessHealthCheck(string[] backends) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        using var client=new HttpClient{Timeout=TimeSpan.FromSeconds(1)};
        foreach(var backend in backends)
        {
            try
            {
                using var response=await client.GetAsync($"{backend.TrimEnd('/')}/health",cancellationToken);
                if(response.IsSuccessStatusCode)
                    return HealthCheckResult.Healthy("At least one backend is ready.");
            }
            catch
            {
                // Try the next replica.
            }
        }

        return HealthCheckResult.Unhealthy("No backend is currently reachable.");
    }
}
