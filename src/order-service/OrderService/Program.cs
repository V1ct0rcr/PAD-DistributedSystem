using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using OrderService.Data;
using OrderService.Grpc;
using OrderService.Messaging;

var builder=WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();

builder.WebHost.ConfigureKestrel(options=>
{
    options.ListenAnyIP(8080,o=>o.Protocols=HttpProtocols.Http1);
    options.ListenAnyIP(8081,o=>o.Protocols=HttpProtocols.Http2);
});

var connectionString=builder.Configuration.GetConnectionString("Postgres")
    ?? Environment.GetEnvironmentVariable("POSTGRES_CONNECTION")
    ?? throw new InvalidOperationException("POSTGRES_CONNECTION is required.");

builder.Services.AddControllers(options=>options.ReturnHttpNotAcceptable=true)
    .AddXmlSerializerFormatters();
builder.Services.AddGrpc();
builder.Services.AddSingleton<CustomBrokerPublisher>();
builder.Services.AddDbContext<OrderDbContext>(o=>o.UseNpgsql(connectionString));
builder.Services.AddHealthChecks()
    .AddDbContextCheck<OrderDbContext>(tags:["ready"]);

var app=builder.Build();

var nodeRole=Environment.GetEnvironmentVariable("NODE_ROLE") ?? "OrderService";
var nodeName=Environment.GetEnvironmentVariable("NODE_NAME") ?? Environment.MachineName;

app.Use(async (context,next)=>
{
    var correlationId=context.Request.Headers["X-Correlation-Id"].FirstOrDefault();
    if(string.IsNullOrWhiteSpace(correlationId))
        correlationId=Guid.NewGuid().ToString("N");

    context.Request.Headers["X-Correlation-Id"]=correlationId;
    context.Response.Headers["X-Correlation-Id"]=correlationId;
    context.Response.Headers["X-Node-Role"]=nodeRole;
    context.Response.Headers["X-Node-Name"]=nodeName;

    using var scope=app.Logger.BeginScope(new Dictionary<string,object>
    {
        ["CorrelationId"]=correlationId,
        ["Component"]="OrderService",
        ["NodeRole"]=nodeRole,
        ["NodeName"]=nodeName
    });
    await next();
});

app.MapControllers();
app.MapGrpcService<OrderGrpcService>();
app.MapHealthChecks("/health",new HealthCheckOptions{Predicate=_=>false});
app.MapHealthChecks("/ready",new HealthCheckOptions{Predicate=x=>x.Tags.Contains("ready")});
app.Run();

public partial class Program { }
