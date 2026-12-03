using ApiGateway.Services;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder=WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();

var backends=(Environment.GetEnvironmentVariable("BACKENDS")??"http://localhost:5001,http://localhost:5002")
    .Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHttpClient("backend")
    .ConfigurePrimaryHttpMessageHandler(()=>new SocketsHttpHandler{PooledConnectionLifetime=TimeSpan.FromMinutes(5)});
builder.Services.AddHttpClient("backend-health")
    .ConfigurePrimaryHttpMessageHandler(()=>new SocketsHttpHandler{PooledConnectionLifetime=TimeSpan.FromMinutes(1)});

builder.Services.AddSingleton(new RoundRobinLoadBalancer(backends));
builder.Services.AddSingleton<ClientAffinityRegistry>();
builder.Services.AddSingleton<ProxyCache>();
builder.Services.AddSingleton<CircuitBreakerRegistry>();
builder.Services.AddSingleton(new BackendHealthRegistry(backends));
builder.Services.AddSingleton<LatencyMetrics>();
builder.Services.AddSingleton<ResilientForwarder>();
builder.Services.AddHostedService<BackendHealthProbeService>();
builder.Services.AddHealthChecks()
    .AddCheck<BackendReadinessHealthCheck>("backends",tags:["ready"]);
builder.Services.AddSingleton(new BackendReadinessHealthCheck(backends));

var app=builder.Build();

app.Use(async(context,next)=>
{
    var correlationId=context.Request.Headers["X-Correlation-Id"].FirstOrDefault();
    if(string.IsNullOrWhiteSpace(correlationId)) correlationId=Guid.NewGuid().ToString("N");

    context.Request.Headers["X-Correlation-Id"]=correlationId;
    context.Response.Headers["X-Correlation-Id"]=correlationId;

    using var scope=app.Logger.BeginScope(new Dictionary<string,object>
    {
        ["CorrelationId"]=correlationId,
        ["Component"]="ApiGateway"
    });
    await next();
});

app.UseSwagger();
app.UseSwaggerUI();
app.MapControllers();
app.MapHealthChecks("/health",new HealthCheckOptions{Predicate=_=>false});
app.MapHealthChecks("/ready",new HealthCheckOptions{Predicate=x=>x.Tags.Contains("ready")});
app.Run();

public partial class Program { }
