using Microsoft.Extensions.Diagnostics.HealthChecks;
using RabbitMQ.Client;

namespace IntegrationService.Health;

public sealed class RabbitMqReadinessHealthCheck(IConfiguration configuration) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var factory=new ConnectionFactory
        {
            HostName=configuration["RABBITMQ_HOST"]??"localhost",
            UserName=configuration["RABBITMQ_USER"]??"guest",
            Password=configuration["RABBITMQ_PASSWORD"]??"guest"
        };

        try
        {
            await using var connection=await factory.CreateConnectionAsync(cancellationToken);
            return connection.IsOpen
                ? HealthCheckResult.Healthy("RabbitMQ connection is available.")
                : HealthCheckResult.Unhealthy("RabbitMQ connection is not open.");
        }
        catch(Exception ex)
        {
            return HealthCheckResult.Unhealthy("RabbitMQ is unavailable.",ex);
        }
    }
}
