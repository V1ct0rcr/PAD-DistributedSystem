using IntegrationService.Socket;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IntegrationService.Health;

public sealed class SocketReadinessHealthCheck(ExternalSocketClient client) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        return await client.PingAsync(cancellationToken)
            ? HealthCheckResult.Healthy("TCP socket service is reachable.")
            : HealthCheckResult.Unhealthy("TCP socket service is unavailable.");
    }
}
