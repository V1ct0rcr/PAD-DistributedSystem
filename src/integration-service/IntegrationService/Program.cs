using IntegrationService.Grpc;
using IntegrationService.Health;
using IntegrationService.Messaging;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder=WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Services.AddControllers();
builder.Services.AddSingleton<CustomBrokerPublisher>();
builder.Services.AddSingleton<IntegrationService.Socket.ExternalSocketClient>();
builder.Services.AddSingleton<OrderGrpcClient>();
builder.Services.AddHttpClient("orders");
builder.Services.AddHealthChecks()
    .AddCheck<CustomBrokerReadinessHealthCheck>("custom-broker",tags:["ready"]);

var app=builder.Build();

app.Use(async (context,next)=>
{
    var correlationId=context.Request.Headers["X-Correlation-Id"].FirstOrDefault();
    if(string.IsNullOrWhiteSpace(correlationId))
        correlationId=Guid.NewGuid().ToString("N");

    context.Request.Headers["X-Correlation-Id"]=correlationId;
    context.Response.Headers["X-Correlation-Id"]=correlationId;

    using var scope=app.Logger.BeginScope(new Dictionary<string,object>
    {
        ["CorrelationId"]=correlationId,
        ["Component"]="IntegrationService"
    });
    await next();
});

app.MapControllers();
app.MapHealthChecks("/health",new HealthCheckOptions{Predicate=_=>false});
app.MapHealthChecks("/ready",new HealthCheckOptions{Predicate=x=>x.Tags.Contains("ready")});
app.Run();
