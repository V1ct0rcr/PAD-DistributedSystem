using Microsoft.Extensions.Diagnostics.HealthChecks;
using IntegrationService.Messaging;

namespace IntegrationService.Health;

public sealed class CustomBrokerReadinessHealthCheck(CustomBrokerPublisher broker) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context,CancellationToken cancellationToken=default) =>
        await broker.PingAsync(cancellationToken)
            ? HealthCheckResult.Healthy("Custom TCP broker reachable.")
            : HealthCheckResult.Unhealthy("Custom TCP broker unavailable.");
}
